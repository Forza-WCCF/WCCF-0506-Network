#!/usr/bin/env python3
"""Compare compression methods on a record_proxy.py recording of match.exe -> guest.

Frame format on the wire:
each frame is {u32 LE total length including this 8-byte header, u32 LE step}
followed by (length - 8) payload bytes; frames are back to back.

Methods:
  lz4-pack       pack.rs framing: recorded reads <=16 KiB, 64 KiB history dict,
                 5-byte [kind, raw u16, stored u16] header, RAW when not smaller
  zstd-1-chunk   zstd level 1, one independent frame per chunk (same chunking)
  zstd-3-chunk   zstd level 3, one independent frame per chunk
  zstd-3-run     zstd level 3, one running context/stream, flushed per chunk
  diff+zstd-3    XOR each frame with the previous frame, zstd level 3 per frame
  dict-zstd-3    zstd level 3 with a dictionary trained on the first half of the
                 frames, measured on the second half (plus lz4 on the same half)

Every method is decompressed and checked against the original stream.
"""
import argparse
import io
import socket
import struct
import sys
import time
from pathlib import Path

import lz4.block
import zstandard as zstd

from recfmt import MAGIC, END, HDR, REC, TRL

MAX_RAW = 16384
HISTORY = 65536
RAW = 0
LZ4 = 1


def load_recording(path):
    blob = Path(path).read_bytes()
    if len(blob) < HDR.size or blob[:8] != MAGIC:
        raise ValueError(f"{path}: not a WCCFMR01 recording")
    magic, port, ipb, wall_ns, mono0 = HDR.unpack_from(blob, 0)
    pos = HDR.size
    chunks = []
    while pos < len(blob):
        if blob[pos:pos + 8] == END:
            break
        if pos + REC.size > len(blob):
            raise ValueError(f"truncated record header at offset {pos}")
        d, t, n = REC.unpack_from(blob, pos)
        pos += REC.size
        if d != 0:
            raise ValueError(f"unsupported direction {d} at offset {pos}")
        if pos + n > len(blob):
            raise ValueError(f"truncated record body at offset {pos}")
        chunks.append((t, blob[pos:pos + n]))
        pos += n
    trailer = None
    if pos + TRL.size <= len(blob) and blob[pos:pos + 8] == END:
        em, close_ns, down, up, clean = TRL.unpack_from(blob, pos)
        pos += TRL.size
        if down != sum(len(c) for _, c in chunks):
            raise ValueError("trailer down_bytes does not match the records")
        trailer = {"close_ns": close_ns, "down": down, "up": up, "clean": bool(clean)}
    if pos != len(blob):
        raise ValueError(f"{len(blob) - pos} bytes after the records")
    if not chunks:
        raise ValueError("recording has no chunks")
    stream = b"".join(c for _, c in chunks)
    return {
        "port": port,
        "peer": socket.inet_ntoa(ipb),
        "wall_ns": wall_ns,
        "mono0": mono0,
        "chunks": chunks,
        "stream": stream,
        "trailer": trailer,
    }


def parse_frames(stream):
    frames = []
    steps = []
    pos = 0
    n = len(stream)
    while pos < n:
        if pos + 8 > n:
            raise ValueError(f"frame header cut at offset {pos}")
        length, step = struct.unpack_from("<II", stream, pos)
        if length < 8:
            raise ValueError(f"frame at offset {pos}: length {length} < 8")
        if pos + length > n:
            raise ValueError(f"frame at offset {pos}: length {length} past stream end ({n - pos} left)")
        frames.append(stream[pos:pos + length])
        steps.append(step)
        pos += length
    if not frames:
        raise ValueError("no frames")
    return frames, steps


def split_chunks(chunks):
    out = []
    for t, c in chunks:
        if len(c) <= MAX_RAW:
            out.append((t, c))
        else:
            for i in range(0, len(c), MAX_RAW):
                out.append((t, c[i:i + MAX_RAW]))
    return out


def test_half_chunks(chunks, split_offset):
    """Recorded chunks from split_offset on (first chunk cut at the frame boundary)."""
    out = []
    off = 0
    for t, c in chunks:
        end = off + len(c)
        if end > split_offset:
            start = max(0, split_offset - off)
            out.append((t, c[start:]))
        off = end
        if off >= split_offset:
            out.extend([])
    return out


def time_at(chunks, offset):
    off = 0
    for t, c in chunks:
        if offset < off + len(c):
            return t
        off += len(c)
    return chunks[-1][0]


def lz4_pack(chunks, stream, verify=True):
    hist = bytearray()
    wire = bytearray()
    t0 = time.perf_counter()
    for _, c in split_chunks(chunks):
        d = bytes(hist) if hist else b""
        blk = lz4.block.compress(c, mode="default", compression=0, dict=d, store_size=False)
        if len(blk) < len(c):
            kind, stored = LZ4, blk
        else:
            kind, stored = RAW, c
        wire += struct.pack("<BHH", kind, len(c), len(stored))
        wire += stored
        hist += c
        if len(hist) > 2 * HISTORY:
            del hist[:len(hist) - HISTORY]
    enc = time.perf_counter() - t0
    if verify:
        hist = bytearray()
        out = bytearray()
        w = bytes(wire)
        pos = 0
        while pos < len(w):
            kind, rl, sl = struct.unpack_from("<BHH", w, pos)
            pos += 5
            stored = w[pos:pos + sl]
            pos += sl
            if kind == RAW:
                if sl != rl:
                    raise AssertionError("RAW frame length mismatch")
                raw = stored
            elif kind == LZ4:
                d = bytes(hist) if hist else b""
                raw = lz4.block.decompress(stored, uncompressed_size=rl, dict=d)
            else:
                raise AssertionError(f"bad frame kind {kind}")
            if len(raw) != rl:
                raise AssertionError("lz4 frame raw length mismatch")
            out += raw
            hist += raw
            if len(hist) > 2 * HISTORY:
                del hist[:len(hist) - HISTORY]
        if bytes(out) != stream:
            raise AssertionError("lz4-pack decompressed bytes differ from the original")
    return len(wire), enc


def zstd_chunks(chunks, level, stream, verify=True):
    comp = zstd.ZstdCompressor(level=level)
    dctx = zstd.ZstdDecompressor()
    parts = []
    t0 = time.perf_counter()
    for _, c in split_chunks(chunks):
        parts.append(comp.compress(c))
    enc = time.perf_counter() - t0
    if verify:
        if b"".join(dctx.decompress(p) for p in parts) != stream:
            raise AssertionError(f"zstd-{level}-chunk decompressed bytes differ from the original")
    return sum(len(p) for p in parts), enc


def zstd_running(chunks, level, stream, verify=True):
    comp = zstd.ZstdCompressor(level=level).compressobj()
    wire = bytearray()
    t0 = time.perf_counter()
    for _, c in split_chunks(chunks):
        out = comp.compress(c)
        if out:
            wire += out
        wire += comp.flush(zstd.COMPRESSOBJ_FLUSH_BLOCK)
    wire += comp.flush(zstd.COMPRESSOBJ_FLUSH_FINISH)
    enc = time.perf_counter() - t0
    if verify:
        d = zstd.ZstdDecompressor().decompressobj()
        out = d.decompress(bytes(wire)) + d.flush()
        if out != stream:
            raise AssertionError("zstd running decompressed bytes differ from the original")
    return len(wire), enc


def xor_delta(a, b):
    n = max(len(a), len(b))
    x = int.from_bytes(a, "little") ^ int.from_bytes(b, "little")
    return x.to_bytes(n, "little")[:len(a)]


def diff_zstd(frames, level, stream, verify=True):
    comp = zstd.ZstdCompressor(level=level)
    parts = []
    t0 = time.perf_counter()
    prev = b""
    for fr in frames:
        parts.append(comp.compress(xor_delta(fr, prev)))
        prev = fr
    enc = time.perf_counter() - t0
    if verify:
        dctx = zstd.ZstdDecompressor()
        prev = b""
        out = bytearray()
        for fr, part in zip(frames, parts):
            delta = dctx.decompress(part)
            if len(delta) != len(fr):
                raise AssertionError("diff frame length mismatch")
            raw = xor_delta(delta, prev)
            out += raw
            prev = raw
        if bytes(out) != stream:
            raise AssertionError("diff+zstd decompressed bytes differ from the original")
    return sum(len(p) for p in parts), enc


def dict_zstd(frames, level, verify=True):
    mid = len(frames) // 2
    if mid < 2 or len(frames) - mid < 2:
        raise ValueError("need at least 4 frames for the train/test dictionary split")
    train, test = frames[:mid], frames[mid:]
    train_bytes = sum(len(f) for f in train)
    sizes = []
    ds = min(65536, max(1024, train_bytes // 8))
    while ds >= 1024:
        sizes.append(ds)
        ds //= 2
    t0 = time.perf_counter()
    dic = None
    err = None
    for ds in sizes:
        try:
            dic = zstd.train_dictionary(ds, train)
            break
        except zstd.ZstdError as e:
            err = e
    train_s = time.perf_counter() - t0
    if dic is None:
        raise RuntimeError(f"dictionary training failed: {err}")
    comp = zstd.ZstdCompressor(level=level, dict_data=dic)
    parts = []
    t0 = time.perf_counter()
    for fr in test:
        parts.append(comp.compress(fr))
    enc = time.perf_counter() - t0
    if verify:
        dctx = zstd.ZstdDecompressor(dict_data=dic)
        out = b"".join(dctx.decompress(p) for p in parts)
        if out != b"".join(test):
            raise AssertionError("dict+zstd decompressed bytes differ from the original")
    return {
        "wire": sum(len(p) for p in parts),
        "enc_s": enc,
        "train_s": train_s,
        "dict_size": len(dic),
        "train_bytes": train_bytes,
        "test_bytes": sum(len(f) for f in test),
        "split_offset": sum(len(f) for f in train),
        "test_frames": len(test),
    }


def analyze(path):
    rec = load_recording(path)
    stream = rec["stream"]
    chunks = rec["chunks"]
    frames, steps = parse_frames(stream)
    span_s = (chunks[-1][0] - chunks[0][0]) / 1e9
    if span_s <= 0:
        raise ValueError("recording has no time span (all chunks share one timestamp)")
    trailer = rec["trailer"]
    conn_s = trailer["close_ns"] / 1e9 if trailer else None
    skipped = sum(max(0, steps[i] - steps[i - 1] - 1) for i in range(1, len(steps)))
    raw = len(stream)

    res = {
        "path": str(path),
        "port": rec["port"],
        "peer": rec["peer"],
        "raw": raw,
        "span_s": span_s,
        "conn_s": conn_s,
        "frames": len(frames),
        "steps": len(steps),
        "first_step": steps[0],
        "last_step": steps[-1],
        "skipped": skipped,
        "chunks": len(chunks),
        "clean": bool(trailer and trailer["clean"]),
        "trailer": trailer,
        "methods": {},
    }

    def add(name, wire, enc_s):
        res["methods"][name] = {"wire": wire, "enc_s": enc_s, "verified": True}

    w, e = lz4_pack(chunks, stream)
    add("lz4-pack", w, e)
    ref_wire = w

    w, e = zstd_chunks(chunks, 1, stream)
    add("zstd-1-chunk", w, e)
    w, e = zstd_chunks(chunks, 3, stream)
    add("zstd-3-chunk", w, e)
    w, e = zstd_running(chunks, 3, stream)
    add("zstd-3-running", w, e)
    w, e = diff_zstd(frames, 3, stream)
    add("diff+zstd-3", w, e)

    dres = dict_zstd(frames, 3)
    split = dres["split_offset"]
    t_split = time_at(chunks, split)
    test_span_s = (chunks[-1][0] - t_split) / 1e9
    if test_span_s <= 0:
        raise ValueError("test half has no time span")
    test_chunks = test_half_chunks(chunks, split)
    test_stream = stream[split:]
    lz4_test_wire, lz4_test_enc = lz4_pack(test_chunks, test_stream)
    dres["span_s"] = test_span_s
    dres["lz4_test_wire"] = lz4_test_wire
    dres["lz4_test_enc_s"] = lz4_test_enc
    dres["verified"] = True
    res["dict"] = dres

    res["decisions"] = {}
    for name, m in res["methods"].items():
        m["bps"] = m["wire"] / span_s
        m["ratio"] = m["wire"] / raw
        m["vs_lz4"] = (ref_wire - m["wire"]) / ref_wire
        m["cpu_ms_s"] = m["enc_s"] * 1000.0 / span_s
    dres["bps"] = dres["wire"] / test_span_s
    dres["ratio"] = dres["wire"] / dres["test_bytes"]
    dres["test_raw_bps"] = dres["test_bytes"] / test_span_s
    dres["lz4_test_bps"] = lz4_test_wire / test_span_s
    dres["lz4_test_ratio"] = lz4_test_wire / dres["test_bytes"]
    dres["vs_lz4_test"] = (lz4_test_wire - dres["wire"]) / lz4_test_wire
    dres["cpu_ms_s"] = dres["enc_s"] * 1000.0 / test_span_s
    return res


def fmt_kb_s(bps):
    return f"{bps / 1000.0:9.1f}"


def report(res):
    raw = res["raw"]
    span = res["span_s"]
    tr = res["trailer"]
    print(f"recording: {res['path']}")
    print(f"  port {res['port']}, peer {res['peer']}, {res['chunks']} chunks, "
          f"{len(res['methods']) + 1} methods verified decompress == original")
    conn = f", connection {res['conn_s']:.1f} s" if res["conn_s"] is not None else ""
    print(f"  raw {raw} B in {span:.3f} s = {raw / span / 1000.0:.1f} KB/s{conn}")
    print(f"  frames {res['frames']}, steps {res['first_step']}..{res['last_step']}, "
          f"skipped {res['skipped']}, {res['frames'] / span:.2f} steps/s")
    if tr:
        print(f"  clean close: {'yes' if tr['clean'] else 'no'}, "
              f"up {tr['up']} B (guest->match, not recorded)")
    else:
        print("  clean close: NO (no trailer: connection reset or recorder killed)")
    print()
    print(f"{'method':<16}{'KB/s':>10}{'ratio':>8}{'vs lz4':>9}{'CPU ms/s':>10}  delay")
    for name in ("lz4-pack", "zstd-1-chunk", "zstd-3-chunk", "zstd-3-running", "diff+zstd-3"):
        m = res["methods"][name]
        print(f"{name:<16}{fmt_kb_s(m['bps']):>10}{m['ratio']:>8.3f}"
              f"{m['vs_lz4'] * 100:>8.1f}%{m['cpu_ms_s']:>10.2f}  0 ms")
    d = res["dict"]
    print(f"{'dict-zstd-3*':<16}{fmt_kb_s(d['bps']):>10}{d['ratio']:>8.3f}"
          f"{d['vs_lz4_test'] * 100:>8.1f}%{d['cpu_ms_s']:>10.2f}  0 ms")
    print(f"  * dict {d['dict_size']} B trained on first half ({d['train_bytes']} B, "
          f"{d['train_s'] * 1000:.0f} ms once), measured on test half "
          f"({d['test_bytes']} B in {d['span_s']:.3f} s = {d['test_raw_bps'] / 1000:.1f} KB/s raw)")
    print(f"    test-half lz4-pack: {d['lz4_test_bps'] / 1000:.1f} KB/s "
          f"(ratio {d['lz4_test_ratio']:.3f})")
    print("  added delay: 0 ms for every method (each chunk/frame is encoded and emitted "
          "on arrival; diff uses only the previous frame)")
    print()
    full_best = max(("lz4-pack", "zstd-1-chunk", "zstd-3-chunk", "zstd-3-running", "diff+zstd-3"),
                    key=lambda n: res["methods"][n]["vs_lz4"])
    best = res["methods"][full_best]
    take = best["vs_lz4"] >= 0.30
    print(f"decision (rule: take only >= 30% smaller than lz4-pack): best full-stream "
          f"{full_best} is {best['vs_lz4'] * 100:.1f}% vs lz4 -> {'TAKE' if take else 'NO'}")
    dtake = d["vs_lz4_test"] >= 0.30
    print(f"decision (dictionary, test half vs lz4 test half): {d['vs_lz4_test'] * 100:.1f}% "
          f"-> {'TAKE' if dtake else 'NO'}")


def main(argv=None):
    p = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    p.add_argument("recording", nargs="+")
    args = p.parse_args(argv)
    rc = 0
    for i, path in enumerate(args.recording):
        if i:
            print()
        try:
            report(analyze(path))
        except (ValueError, AssertionError, RuntimeError, OSError, zstd.ZstdError,
                lz4.block.LZ4BlockError) as e:
            print(f"error: {path}: {e}", file=sys.stderr)
            rc = 1
    return rc


if __name__ == "__main__":
    sys.exit(main())
