# WCCF 2005–06 network contributions

Public source contributions for WCCF 2005–06 network play. The network link backend lives in
[Forza-WCCF](https://github.com/Forza-WCCF/Forza-WCCF) (`crates/vslink`). This repository holds the C#
launcher sample, two Flycast source patches, a local link recovery patch, and independent network
experiments and test tools.

Nothing here is a complete game or emulator package. No game files, ROMs, card data, server
programs, emulator binaries, keys, logs, saves, recordings or captures are included.

## Contents

| Path | What it is |
|---|---|
| `sample/` | C# launcher sample: `OnlineLink.cs` runs `wccf0506-link.exe` and turns its JSON lines into events; `OnlineSample.cs` hosts or joins from a console; `FakeLink.cs` and 19 offline tests. See `sample/README.md`. |
| `sample/events-EN.md`, `sample/events-IT.md` | Event and error text guides for a launcher, in English and Italian. |
| `flycast/` | Two source patches for Flycast at `fca27f0acddac84e997ecf4bfb2e6e12a8df8ecc`, plus `test_pending.py`; GPL-2.0-or-later, see `flycast/LICENSE` and `flycast/README.md`. |
| `link/recovery.patch` | Local Forza-WCCF change for the 2005–06 match-stall mitigation: queue-space backpressure before reading another TCP chunk, once-per-second match traffic logs, and opt-in `VSLINK_RELAY_ONLY=1` guest relay with a 16 KiB stream window. |
| `experiments/congestion/` | Simulated UDP line experiment (Cubic against BBR3) and its 54 result rows: `matrix48.tsv` and `fine48.tsv`. No game run. |
| `experiments/compression/` | Loopback TCP recording proxy, recording format, compression comparison tool and a synthetic self-test. |

## Dependency pins

Each Forza-WCCF patch is an independent experiment or change and expects the commit below:

| Patch | Base commit |
|---|---|
| `link/recovery.patch` | `7dd51162b5c61328923050716f4ff1ae9396fd9e` |
| `experiments/congestion/simulator.patch` | `c3c4d8e5ff762243f37f3cf516b2e0923611154c` |
| `experiments/compression/loopback.patch` | `8e8d349825193cae2c4724aee93b139b905a9def` |

The Flycast patches apply to Flycast at
`fca27f0acddac84e997ecf4bfb2e6e12a8df8ecc`
([tree](https://github.com/flyinghead/flycast/tree/fca27f0acddac84e997ecf4bfb2e6e12a8df8ecc)).

Check a patch before applying it:

```sh
git apply --check path/to.patch
```

## Launcher sample

Build and test `.NET Framework 4.x` with the 64-bit `csc.exe`, from `sample/` in Windows PowerShell:

```powershell
.\Build-Sample.ps1
```

The script builds `FakeLink.exe`, `OnlineSample.exe` and `SampleTests.exe` into `sample\build\`
and runs the 19 offline tests. No game, network access or developer kit is needed. The last run
here was 19 passed, 0 failed.

Hosting or joining a private room needs a trusted `wccf0506-link.exe`, a compatible integrated-field
`flycast_online.exe` (see `flycast/online-fast-forward.patch`), and a game installation with
`rom\wccf420e.zip` and its game data; the host also needs the original server files under `wccf\`.
`sample/README.md` covers private rooms, the console sample and integrating `OnlineLink.cs` into a
launcher. `sample/events-EN.md` and `sample/events-IT.md` list the events and error texts.

## Flycast patches

From a clean Flycast checkout at `fca27f0acddac84e997ecf4bfb2e6e12a8df8ecc`, with the patch
directory saved beforehand:

```powershell
git rev-parse HEAD
git apply --check "$patches\online-fast-forward.patch" "$patches\netdimm-timing.patch"
git apply "$patches\online-fast-forward.patch"
git apply "$patches\netdimm-timing.patch"
```

- `online-fast-forward.patch`: launching Flycast with `-config naomi:WCCFOnline=yes` stops the
  fast-forward button from enabling fast-forward. Omit the option for normal offline behavior.
- `netdimm-timing.patch`: for WCCF, the NetDIMM scheduler waits for a pending interrupt to clear
  before popping a server request and polls again sooner while idle. It also affects offline WCCF
  sessions and changes a diagnostic startup message for all NetDIMM titles. This patch is
  experimental.

`flycast/test_pending.py` checks the scheduler fragment compiled from two copies of
`core/hw/naomi/netdimm.cpp` (an unpatched file and a patched one):

```sh
python3 flycast/test_pending.py <unpatched netdimm.cpp> <patched netdimm.cpp>
```

It needs Python 3 and `g++`. It expects exit code 1 for the unpatched source and exit code 0 for
the patched source. A successful `git apply --check` verifies source context only. The online
trial used a customized emulator with an integrated card field; these patches do not provide that
interface and do not establish that a match can finish on a stock build. The patches follow the
upstream files' GPL-2.0-or-later license; keep the upstream notices.

## Link recovery patch

`link/recovery.patch` applies to Forza-WCCF at
`7dd51162b5c61328923050716f4ff1ae9396fd9e`. Run these commands in the Forza-WCCF checkout, with
this repository's patch file in place of the path shown:

```sh
git apply --check path/to/link/recovery.patch
git apply path/to/link/recovery.patch
cargo build --release -p vslink --bin wccf0506-link
cargo test -p vslink
```

It changes `crates/vslink/src/naomi.rs`, `crates/vslink/src/bin/wccf0506-link.rs` and the vslink
tests. After an interruption, a guest can keep receiving old match updates while the host moves
ahead: the tunnel now reserves queue space before reading another chunk from TCP, and match logs
record byte counts, pending writes and path statistics once per second. Setting
`VSLINK_RELAY_ONLY=1` on a game join disables direct paths and reduces the per-stream receive
window from 48 KiB to 16 KiB. This may limit throughput on high-latency connections; the default
window and path selection stay unchanged.

The patch has not been merged into Forza-WCCF. Windows loopback tests ran in a local checkout;
a complete three-player Internet session through the final save is not verified.

## Experiments: congestion simulator

`experiments/congestion/simulator.patch` applies to Forza-WCCF at
`c3c4d8e5ff762243f37f3cf516b2e0923611154c`. It adds
`crates/vslink/examples/congestion.rs` and a test-only `Lab` configuration in `naomi.rs`, so the
tunnel carries all traffic over a simulated UDP line on loopback. Nothing touches a real game
server, a real network or a relay.

```sh
git apply --check experiments/congestion/simulator.patch
git apply experiments/congestion/simulator.patch
cargo build --release -p vslink --example congestion
```

The parent process spawns itself as the host side, so copy the program out of the build folder
first:

```powershell
target\release\examples\congestion.exe copy C:\dev\congestion.exe
C:\dev\congestion.exe run a cubic 48 1 60 1
C:\dev\congestion.exe run a bbr3 48 1 60 1
C:\dev\congestion.exe proof cubic 1
```

`run <cell> <cubic|bbr3> <window KB|default> <seed> <seconds> <slot> [queue ms]` prints one row per
run. `proof` drops all traffic and checks that the tunnel dies. Cells: `a` 400 ms round trip;
`b` 60 KB/s; `c` 100 ms with 2 % loss; `d` 100 ms with a 0.5 s stall every 5 s; `e` 8 guests on a
shared 3 Mbit/s host upload; `f` 8 guests on 8 Mbit/s with 100 ms and 0.5 % loss. The stand-in
match sends whole frames and makes the numbers artificial.

Results at a 48 KB stream window are in `experiments/congestion/matrix48.tsv` (36 rows: cells
`a`–`f`, both controllers, seeds 1–3, 60 s each) and `experiments/congestion/fine48.tsv` (18 rows:
cells `c`, `d`, `f` repeated with 1 ms process timers via `LAB_FINE_TIMER=1`). Columns are: cell,
controller, window KB, seed, queue ms (`-` = default), mean and least frames/s, frame age median,
p95 and worst ms, longest gap ms, recovery median and worst ms after a stall, down/up KB/s, queue
drop %, loss %, skipped frame %, host CPU % of one core, and maximum datagram bytes.

Summary of those 54 rows:

- Keep Cubic, the default. BBR3 (with `noq-proto` 1.7.0) was not clearly better in any cell: on
  `a`, `b`, `c` and `f` it was worse in all 3 runs, on `d` in 1 of 3, and on `e` about equal.
- An 8-guest room fits in 8 Mbit/s of host upload (30 frames/s, about 5.6 Mbit/s with headers).
  It does not fit in 3 Mbit/s: about 16 frames/s, about 2 s behind.
- The simulator does not model bursty loss or rate changes, jitter and reordering, other traffic,
  a limited guest upload, the relay path, hole punching or real network cards. These are
  simulator results only, not a gameplay test.

## Experiments: compression tools

`experiments/compression/loopback.patch` applies to Forza-WCCF at
`8e8d349825193cae2c4724aee93b139b905a9def`. It adds the test-only `VSLINK_TEST_SERVER_IP` knob so
a host's tunnel reaches a loopback recording proxy instead of a real server.

- `record_proxy.py` sits between the host tunnel and local match listeners on loopback and records
  the match stream. It accepts only IPv4 loopback addresses. It is a diagnostic proxy for
  synthetic testing only; do not use it against a real match and do not publish recordings.
- `recfmt.py` defines the recording format.
- `compare.py <recording...>` compares compression methods on a recording (lz4-pack, zstd chunked
  and running, diff+zstd, dictionary zstd) and verifies every method decompresses to the original.
- `selftest.py` exercises the proxy and all comparison methods with a made-up 200-frame stream. It
  proves the tools, not any compression saving.

Dependencies: Python 3 and the `lz4` and `zstandard` modules (`python3 -m pip install lz4 zstandard`).
Run the self-test with:

```sh
python3 -B experiments/compression/selftest.py
```

Recordings contain match traffic. Keep them, and the `online\` folder with `link.key` and
`wccf0506-link.log`, private. Console output and error details can contain room codes, identifiers
and local paths.

## What is not included

- No game, kit, ROM (`rom\wccf420e.zip`), card field, server program, emulator binary or launcher.
- A compatible integrated-field Flycast build is external work; see `flycast/README.md`.
- Running patches, `test_pending.py` and the self-test are source and tool checks only. No emulator
  build, no gameplay test and no full-Internet match are claimed here.

## Contributing and privacy

Issues and pull requests are welcome in English, Italian or Japanese. Keep public reports
synthetic: describe the observed behavior, use made-up names, addresses, room codes and short
synthetic excerpts. Never attach or commit game files or data derived from them, ROMs, card
catalogues, extracted pictures, decompiled code, binaries, logs, saves, screenshots, keys,
tickets, room codes, player identifiers, recordings or proxy captures. Before a change to a
public patch, check that it still applies to its pinned base commit and keeps the upstream
notices.

## License

Forza-WCCF contributions in this repository are available under either the MIT license
(`LICENSE-MIT`) or the Apache License 2.0 (`LICENSE-APACHE`). The Flycast patches and their
upstream context follow the GNU General Public License, version 2 or later; see `flycast/LICENSE`.
