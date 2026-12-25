#!/usr/bin/env python3
"""Loopback TCP proxy + recorder for the WCCF 2005-06 match stream (stdlib only).

Sits between the vslink host tunnel and the real match.exe listeners:
- listens on --proxy-ip:59000-59008 (SO_REUSEADDR, so match.exe may keep 0.0.0.0)
- accepts only connections from guest addresses 127.0.0.11-18
- forwards each connection to --server-ip:same-port from a socket bound to the
  guest's own address, so match.exe sees the same peer as it does directly
- records the match.exe -> guest direction of each connection (arrival time and
  bytes per recv) to --out-dir/mrec-<port>-<ip>-<time>-<n>.bin
- one blocking recv/sendall loop per direction, 16 KiB user buffer, small socket
  buffers, TCP_NODELAY: it reads the next chunk only after the other side took
  the previous one, so a slow guest fills match.exe's socket and match drops
  frames as it already does..
"""
import argparse
import itertools
import os
import socket
import sys
import threading
import time

from recfmt import MAGIC, END, HDR, REC, TRL

BUF = 16384          # same read size as pack.rs MAX_RAW
SOCKBUF = 8192       # small socket buffers per direction
_seq = itertools.count(1)


def parse_range(text, what):
    text = text.strip()
    if "-" in text:
        a, b = text.split("-", 1)
        a = a.strip()
        b = b.strip()
        if "." in b:
            return range(int(a.rsplit(".", 1)[1]), int(b.rsplit(".", 1)[1]) + 1)
        return range(int(a), int(b) + 1)
    return [int(text)]


def parse_ports(text):
    ports = []
    for part in text.split(","):
        part = part.strip()
        if not part:
            continue
        if "-" in part:
            a, b = part.split("-", 1)
            ports.extend(range(int(a), int(b) + 1))
        else:
            ports.append(int(part))
    if not ports:
        raise ValueError("no ports")
    return ports


def parse_guests(text):
    text = text.strip()
    if "/" in text:
        base, count = text.split("/", 1)
        prefix, last = base.rsplit(".", 1)
        return {f"{prefix}.{int(last) + i}" for i in range(int(count))}
    if "-" in text:
        a, b = text.split("-", 1)
        prefix, last_a = a.strip().rsplit(".", 1)
        last_b = b.strip().rsplit(".", 1)[-1]
        return {f"{prefix}.{i}" for i in range(int(last_a), int(last_b) + 1)}
    return {text.strip()}


def log(msg):
    print(msg, flush=True)


class Proxy:
    def __init__(self, args):
        self.args = args
        self.guests = parse_guests(args.guests)
        self.out_dir = os.path.abspath(args.out_dir)
        os.makedirs(self.out_dir, exist_ok=True)
        self.lock = threading.Lock()
        self.cond = threading.Condition(self.lock)
        self.started = 0
        self.finished = 0

    def worker(self, client, addr, port):
        try:
            self.relay(client, addr, port)
        finally:
            with self.cond:
                self.finished += 1
                self.cond.notify_all()

    def relay(self, client, addr, port):
        peer_ip = addr[0]
        if peer_ip not in self.guests:
            log(f"refused {peer_ip}:{addr[1]} on {port}: not a guest address")
            client.close()
            return
        out = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
        try:
            out.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)
            out.setsockopt(socket.SOL_SOCKET, socket.SO_RCVBUF, SOCKBUF)
            out.setsockopt(socket.SOL_SOCKET, socket.SO_SNDBUF, SOCKBUF)
            out.bind((peer_ip, 0))
            out.connect((self.args.server_ip, port))
        except OSError as e:
            log(f"connect {self.args.server_ip}:{port} from {peer_ip} failed: {e}")
            out.close()
            client.close()
            return
        for s in (client, out):
            try:
                s.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)
                s.setsockopt(socket.SOL_SOCKET, socket.SO_RCVBUF, SOCKBUF)
                s.setsockopt(socket.SOL_SOCKET, socket.SO_SNDBUF, SOCKBUF)
            except OSError:
                pass
        mono0 = time.monotonic_ns()
        stamp = time.strftime("%Y%m%d-%H%M%S")
        name = f"mrec-{port}-{peer_ip.replace('.', '_')}-{stamp}-{next(_seq)}.bin"
        path = os.path.join(self.out_dir, name)
        state = {"down": 0, "up": 0, "clean": True, "file": None}

        def record(*parts):
            # the match matters more than its recording: a full disk ends the file, never the connection
            f = state["file"]
            if f is None:
                return
            try:
                for part in parts:
                    f.write(part)
                f.flush()
            except OSError as e:
                state["file"] = None
                log(f"RECORDING FAILED {name}: {e}; the connection goes on")

        try:
            state["file"] = open(path, "wb", buffering=65536)
        except OSError as e:
            log(f"RECORDING FAILED {name}: {e}; the connection goes on")
        record(HDR.pack(MAGIC, port, socket.inet_aton(peer_ip), time.time_ns(), mono0))
        log(f"conn {peer_ip}:{addr[1]} -> {self.args.proxy_ip}:{port} -> "
            f"{self.args.server_ip}:{port}, recording {name}")

        def down():
            # match.exe -> guest, recorded
            while True:
                try:
                    data = out.recv(BUF)
                except OSError:
                    state["clean"] = False
                    break
                if not data:
                    break
                t = time.monotonic_ns()
                record(REC.pack(0, t - mono0, len(data)), data)
                state["down"] += len(data)
                try:
                    client.sendall(data)
                except OSError:
                    state["clean"] = False
                    break
            try:
                client.shutdown(socket.SHUT_WR)
            except OSError:
                pass

        def up():
            # guest -> match, not recorded
            while True:
                try:
                    data = client.recv(BUF)
                except OSError:
                    state["clean"] = False
                    break
                if not data:
                    break
                state["up"] += len(data)
                try:
                    out.sendall(data)
                except OSError:
                    state["clean"] = False
                    break
            try:
                out.shutdown(socket.SHUT_WR)
            except OSError:
                pass

        t1 = threading.Thread(target=down)
        t2 = threading.Thread(target=up)
        t1.start()
        t2.start()
        t1.join()
        t2.join()
        close_ns = time.monotonic_ns() - mono0
        record(TRL.pack(END, close_ns, state["down"], state["up"], 1 if state["clean"] else 0))
        if state["file"]:
            state["file"].close()
        for s in (client, out):
            try:
                s.close()
            except OSError:
                pass
        log(f"closed {peer_ip} port {port}: {state['down']} B match->guest, "
            f"{state['up']} B guest->match, clean={state['clean']}, {name}")

    def run(self):
        a = self.args
        ports = parse_ports(a.ports)
        listeners = []
        for port in ports:
            ls = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
            ls.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
            ls.setsockopt(socket.SOL_SOCKET, socket.SO_RCVBUF, SOCKBUF)
            ls.setsockopt(socket.SOL_SOCKET, socket.SO_SNDBUF, SOCKBUF)
            ls.bind((a.proxy_ip, port))
            ls.listen(16)
            listeners.append((port, ls))
        log(f"listening {a.proxy_ip}:{a.ports} -> {a.server_ip}, guests {a.guests}, "
            f"out {self.out_dir}")

        def acceptor(port, ls):
            while True:
                try:
                    client, addr = ls.accept()
                except OSError:
                    return
                with self.cond:
                    if a.max_connections and self.started >= a.max_connections:
                        client.close()
                        continue
                    self.started += 1
                    t = threading.Thread(target=self.worker, args=(client, addr, port))
                t.start()

        for port, ls in listeners:
            threading.Thread(target=acceptor, args=(port, ls), daemon=True).start()
        if a.max_connections:
            with self.cond:
                while not (self.started >= a.max_connections
                           and self.finished >= self.started):
                    self.cond.wait(timeout=0.5)
            for _, ls in listeners:
                try:
                    ls.close()
                except OSError:
                    pass
            return 0
        try:
            while not (a.stop_file and os.path.exists(a.stop_file)):
                time.sleep(0.5)
        except KeyboardInterrupt:
            pass
        for _, ls in listeners:
            try:
                ls.close()
            except OSError:
                pass
        with self.cond:  # the connections end first, so that each recording gets its trailer
            done = self.cond.wait_for(lambda: self.finished >= self.started, timeout=10)
        log("stopped" if done else "stopped with a connection still open")
        os._exit(0 if done else 1)


def main(argv=None):
    here = os.path.dirname(os.path.abspath(__file__))
    p = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    p.add_argument("--proxy-ip", default="127.0.0.2")
    p.add_argument("--server-ip", default="127.0.0.1")
    p.add_argument("--ports", default="59000-59008")
    p.add_argument("--guests", default="127.0.0.11-127.0.0.18")
    p.add_argument("--out-dir", default=os.path.join(here, "recordings"))
    p.add_argument("--max-connections", type=int, default=0,
                   help="exit after this many connections (self-test)")
    p.add_argument("--stop-file", help="stop when this file appears")
    args = p.parse_args(argv)
    import ipaddress
    for address in (args.proxy_ip, args.server_ip, *parse_guests(args.guests)):
        if not ipaddress.IPv4Address(address).is_loopback:
            p.error("Only IPv4 loopback addresses are supported")
    return Proxy(args).run()


if __name__ == "__main__":
    sys.exit(main())
