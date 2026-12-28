# Flycast changes for WCCF 2005–06

These two source patches apply independently to [Flycast at fca27f0a](https://github.com/flyinghead/flycast/tree/fca27f0acddac84e997ecf4bfb2e6e12a8df8ecc). They use the existing Flycast WCCF and NetDIMM code. The card field, game files, server programs and network link are separate components.

## Apply from a clean Flycast checkout

Save the path to this patch directory before changing into the Flycast source directory. In PowerShell, with the two repositories side by side, start in this directory.

```powershell
$patches = (Get-Location).Path
Set-Location ..\..\flycast
git rev-parse HEAD
git apply --check "$patches\online-fast-forward.patch" "$patches\netdimm-timing.patch"
```

Check that the revision is `fca27f0acddac84e997ecf4bfb2e6e12a8df8ecc` and that the check succeeds. Apply either patch or both, then build Flycast with its own build instructions.

```powershell
git apply "$patches\online-fast-forward.patch"
git apply "$patches\netdimm-timing.patch"
```

## Changes by the Forza-WCCF contributors

- **22 December 2026** · `online-fast-forward.patch` changes the fast-forward button in `core/input/gamepad_device.cpp`. Launching Flycast with `-config naomi:WCCFOnline=yes` prevents that button from enabling fast-forward. Omit the option for normal offline behavior.
- **25 December 2026** · `netdimm-timing.patch` changes `core/hw/naomi/netdimm.cpp`. For WCCF, the scheduler waits for a pending interrupt to clear before popping a server request and polls again sooner while idle. The timing change also affects offline WCCF sessions. The diagnostic startup message changes for all NetDIMM titles.

The timing patch is experimental. A successful patch check verifies the source context only. The online trial used a customized emulator with an integrated card field. These patches alone do not provide that interface or establish that a match can finish on a stock build.

## License

The upstream files credit flyinghead, copyright 2019 for the input code and 2023 for NetDIMM. The patches follow those files' [GNU General Public License, version 2 or later](LICENSE). Keep the upstream notices when applying them.
