# C# launcher sample

`OnlineLink.cs` runs the [Forza-WCCF network link](https://github.com/Forza-WCCF/Forza-WCCF/tree/main/crates/vslink) as a child process. `OnlineSample.cs` demonstrates how to list rooms, host a game and join by code.

## Build and test offline

Use a Windows desktop session with Windows PowerShell and the 64-bit .NET Framework 4.x compiler. From this directory run

```powershell
.\Build-Sample.ps1
```

The script compiles into `build\` and runs 19 tests. `FakeLink.cs` simulates both the link and the emulator. These tests run without the game, network access or a developer kit.

## Try a private room

Put a trusted build of `wccf0506-link.exe` beside `build\OnlineSample.exe` or pass its path with `--link`. Each player needs a separate game installation with a compatible integrated-field `flycast_online.exe` supporting [`naomi:WCCFOnline`](../flycast/online-fast-forward.patch), plus `rom\wccf420e.zip` and its game data. The host also needs the original server files under `wccf\`. Back up your save before testing. The console sample doesn't create a backup.

On the host PC, replace the example folder with your game directory. The count of three includes the host and two guests.

```powershell
.\build\OnlineSample.exe host --game 'C:\Games\WCCF' --players 3 --start-game
```

Share only the code from the latest `Ready` or `New room` line privately with your guests. On each guest PC run

```powershell
$code = Read-Host 'Room code'
.\build\OnlineSample.exe join --game 'C:\Games\WCCF' --code $code --start-game
```

The link assigns seats. The game handles fixtures. Leave the consoles open until saves finish and the game returns to the title screen. Press Enter in each guest console first, then in the host console.

`--public` lists a room for everyone. Use `OnlineSample.exe rooms` to list public rooms and `join --room ID` with the game directory to join one. Omitting `--start-game` still connects to the lobby and starts the link.

## Integrate a desktop launcher

Compile `OnlineLink.cs` into your .NET Framework project with a reference to `System.Web.Extensions`. Supply the link executable, game directory and a local key path to the constructor. Call from the UI thread after its synchronization context is installed.

1. Subscribe to events before calling `ListRooms`, `Host`, `JoinCode` or `JoinRoom`. Use a separate instance for concurrent room listings.
2. On `Ready`, launch the compatible emulator with `OnlineLink.FlycastArguments(ready)` from the game directory. Handle `Guest` for seat changes and `Room` for replacement codes.
3. Display `ErrorText` for error codes. Close the emulator after saving, call `Stop()` and wait asynchronously for `Stopped` before restarting the link.

Keep the entire `online\` directory private, including `link.key` and `wccf0506-link.log`. Console output and error details can contain room codes, identifiers and local paths. For public bug reports use synthetic examples and describe the observed behavior.
