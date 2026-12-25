#!/usr/bin/env python3
"""Self-test: stand-in sockets + a made-up framed stream through record_proxy.py.

Checks: the proxy connects out from the guest's address (server sees 127.0.0.11),
the recording is byte-identical to what the server sent, both ends close cleanly,
and every compare.py method decompresses to the original. The stream is made-up:
this proves the tools, NOT any compression saving, so no size/timing is printed.
"""
import os
import queue
import socket
import struct
import subprocess
import sys
import tempfile
import threading
import time

import compare


def make_stream():
    import random
    rnd = random.Random(20261223)
    base = rnd.randbytes(4096)
    frames = []
    steps = []
    step = 10
    for i in range(200):
        step += 1 if i % 9 else 4     # skipped step numbers = dropped whole frames
        size = rnd.choice([1400, 1800, 2200, 2600, 3000])
        payload = bytearray(base[:size] if size <= len(base) else (base + base)[:size])
        for k in range(24):
            payload[(i * 53 + k * 17) % size] = (i * 11 + k * 7) & 0xFF
        frames.append(struct.pack("<II", 8 + len(payload), step) + bytes(payload))
        steps.append(step)
    return b"".join(frames), steps


def recording_fails():
    """The recordings folder is gone (or the disk is full): the bytes still arrive, and the log says so."""
    here = os.path.dirname(os.path.abspath(__file__))
    outdir = tempfile.mkdtemp(prefix=".selftest-", dir=here)
    srv = socket.create_server(("127.0.0.1", 0))
    port = srv.getsockname()[1]
    proc = subprocess.Popen([sys.executable, "-u", os.path.join(here, "record_proxy.py"), "--ports", str(port),
                             "--out-dir", outdir, "--max-connections", "1"], stdout=subprocess.PIPE, text=True)
    assert proc.stdout.readline().startswith("listening")
    os.rmdir(outdir)
    client = socket.create_connection(("127.0.0.2", port), 10, ("127.0.0.11", 0))
    conn, _ = srv.accept()
    conn.sendall(b"frame" * 1000)
    conn.close()
    with client.makefile("rb") as f:
        assert f.read() == b"frame" * 1000, "a failed recording broke the connection"
    client.close()
    assert "RECORDING FAILED" in proc.communicate(timeout=10)[0]


def main():
    recording_fails()
    here = os.path.dirname(os.path.abspath(__file__))
    outdir = tempfile.mkdtemp(prefix=".selftest-", dir=here)
    stream, steps = make_stream()
    upstream = b"guest-input-" * 137

    srv = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
    srv.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
    srv.bind(("127.0.0.1", 0))
    port = srv.getsockname()[1]
    srv.listen(1)

    server_result = {}

    def server():
        conn, peer = srv.accept()
        server_result["peer"] = peer[0]
        piece = 42000
        for i in range(0, len(stream), piece):
            conn.sendall(stream[i:i + piece])
            time.sleep(0.004)
        conn.shutdown(socket.SHUT_WR)
        got = bytearray()
        while True:
            d = conn.recv(4096)
            if not d:
                break
            got += d
        server_result["upstream"] = bytes(got)
        conn.close()
        srv.close()

    srv_thread = threading.Thread(target=server, daemon=True)
    srv_thread.start()

    proc = subprocess.Popen(
        [sys.executable, os.path.join(here, "record_proxy.py"),
         "--ports", str(port), "--out-dir", outdir, "--max-connections", "1"],
        stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True,
    )
    lines = queue.Queue()

    def read_lines():
        for line in proc.stdout:
            lines.put(line.rstrip("\n"))
        lines.put(None)

    threading.Thread(target=read_lines, daemon=True).start()
    deadline = time.time() + 10
    proxy_lines = []
    ready = False
    while time.time() < deadline:
        try:
            line = lines.get(timeout=0.2)
        except queue.Empty:
            continue
        if line is None:
            break
        proxy_lines.append(line)
        if line.startswith("listening"):
            ready = True
            break
    if not ready:
        proc.kill()
        raise AssertionError("proxy did not start: " + "\n".join(proxy_lines))

    client = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
    client.bind(("127.0.0.11", 0))
    client.connect(("127.0.0.2", port))
    client.sendall(upstream)
    client.shutdown(socket.SHUT_WR)
    received = bytearray()
    while True:
        d = client.recv(16384)
        if not d:
            break
        received += d
    client.close()

    srv_thread.join(timeout=10)
    rc = proc.wait(timeout=10)
    time.sleep(0.1)
    while True:
        try:
            line = lines.get_nowait()
        except queue.Empty:
            break
        if line is None:
            break
        proxy_lines.append(line)

    assert rc == 0, f"proxy exit {rc}: " + "\n".join(proxy_lines)
    assert not srv_thread.is_alive(), "stand-in server did not finish"
    assert server_result.get("peer") == "127.0.0.11", \
        f"server saw peer {server_result.get('peer')}, wanted 127.0.0.11"
    assert bytes(received) == stream, "client did not receive the sent stream"
    assert server_result.get("upstream") == upstream, "server did not receive the upstream data"

    files = [f for f in os.listdir(outdir) if f.endswith(".bin")]
    assert len(files) == 1, f"expected one recording, got {files}"
    path = os.path.join(outdir, files[0])
    rec = compare.load_recording(path)
    assert rec["stream"] == stream, "recording bytes differ from what was sent"
    assert rec["port"] == port and rec["peer"] == "127.0.0.11"
    assert rec["trailer"] is not None and rec["trailer"]["clean"] is True, \
        "recording was not closed cleanly"
    assert rec["trailer"]["down"] == len(stream)
    assert rec["trailer"]["up"] == len(upstream)
    ts = [t for t, _ in rec["chunks"]]
    assert all(b >= a for a, b in zip(ts, ts[1:])), "timestamps go backwards"
    assert ts[-1] > ts[0], "no arrival time span"

    res = compare.analyze(path)
    assert res["raw"] == len(stream)
    assert res["frames"] == len(steps), f"frames {res['frames']} != {len(steps)}"
    assert res["first_step"] == steps[0] and res["last_step"] == steps[-1]
    assert res["skipped"] == sum(max(0, steps[i] - steps[i - 1] - 1)
                                 for i in range(1, len(steps)))
    assert res["skipped"] > 0, "made-up stream should include step gaps"
    methods = list(res["methods"]) + ["dict-zstd-3"]
    for name in res["methods"]:
        assert res["methods"][name]["verified"]
    assert res["dict"]["verified"]

    print("selftest: OK")
    print(f"  proxy: server saw peer 127.0.0.11; upstream {len(upstream)} B arrived; "
          f"both ends closed cleanly (trailer clean=1)")
    print(f"  recording: {len(stream)} B, byte-identical to the sent stream; "
          f"arrival timestamps monotonic")
    print(f"  frames: {res['frames']}, steps {res['first_step']}..{res['last_step']} "
          f"({res['skipped']} skipped), parse OK")
    print("  every method decompresses to the original: " + ", ".join(methods))
    print("  made-up stream: proves the tools only; no savings figure shown")
    try:
        for f in files:
            os.remove(os.path.join(outdir, f))
        os.rmdir(outdir)
    except OSError:
        pass
    return 0


if __name__ == "__main__":
    sys.exit(main())
