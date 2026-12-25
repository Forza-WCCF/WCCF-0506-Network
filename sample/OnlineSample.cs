// OnlineSample: host or join a WCCF 2005-06 online game from a console, on OnlineLink.cs.
//   OnlineSample rooms
//   OnlineSample host --game DIR [--players 2-9] [--name NAME] [--public] [--start-game]
//   OnlineSample join --game DIR (--room ID | --code CODE) [--start-game]
// --link FILE names wccf0506-link.exe when it is not beside this program. Enter or Ctrl+C stops everything.
// For tests: --lobby HOST:PORT uses another room server; --flycast-config section:name=value,... adds Flycast settings.
// Flycast and wccf0506-link.exe inherit this program's environment.
using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;

internal static class OnlineSample
{
    private static readonly object Gate = new object();
    private static readonly ManualResetEvent StopAsked = new ManualResetEvent(false);
    private static readonly ManualResetEvent Ended = new ManualResetEvent(false);
    private static Process flycast;
    private static bool closing, failed;

    private static int Main(string[] args)
    {
        try { Console.OutputEncoding = new UTF8Encoding(false); } catch (IOException) { } // no console
        try { return Run(args); }
        catch (Exception error)
        {
            Console.Error.WriteLine("Stopped: " + error.Message);
            return 1;
        }
    }

    private static int Run(string[] args)
    {
        string command = args.Length > 0 ? args[0] : "";
        string game = Value(args, "--game");
        if (command != "rooms" && (game == null || command != "host" && command != "join"))
            throw new ArgumentException("usage: OnlineSample rooms | host --game DIR [--players N] [--name NAME] [--public] [--start-game]"
                + " | join --game DIR (--room ID | --code CODE) [--start-game]; all: [--link FILE] [--lobby HOST:PORT]; with --start-game: [--flycast-config SETTINGS]");
        bool startGame = Has(args, "--start-game");
        if (game != null) game = Path.GetFullPath(game);
        string emulator = game == null ? null : Path.Combine(game, "flycast_online.exe");
        if (startGame && command != "rooms")
            foreach (string file in new[] { emulator, Path.Combine(game, @"rom\wccf420e.zip") })
                if (!File.Exists(file)) throw new FileNotFoundException("File missing: " + file);

        string program = Value(args, "--link") ?? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "wccf0506-link.exe");
        var link = new OnlineLink(program, game, game == null ? null : Path.Combine(game, @"online\link.key")) { Lobby = Value(args, "--lobby") };
        link.Rooms += rooms => {
            Console.WriteLine("Rooms: " + rooms.Count);
            foreach (OnlineRoom room in rooms) Console.WriteLine(room.Id + "  " + room.Players + "/" + room.Max + "  " + room.Name);
        };
        link.Ready += ready => {
            Console.WriteLine("Ready: node " + ready.Node + ", server " + ready.Server + ", room " + ready.Room + ", code " + ready.Code);
            string line = OnlineLink.FlycastArguments(ready, Value(args, "--flycast-config"));
            Console.WriteLine("Flycast: " + line);
            if (startGame) StartFlycast(emulator, game, line);
        };
        link.Guest += (seat, joined) => Console.WriteLine("Guest on seat " + seat + (joined ? " joined" : " left"));
        link.Room += (room, code) => Console.WriteLine("New room: " + room + ", code " + code);
        link.Error += (code, detail) => {
            failed = true;
            Console.WriteLine("Error " + code + ": " + OnlineLink.ErrorText(code, false) + " (" + detail + ")");
        };
        link.Stopped += exit => { Console.WriteLine("Stopped, exit code " + exit); Ended.Set(); };
        Console.CancelKeyPress += (sender, e) => { e.Cancel = true; StopAsked.Set(); };

        switch (command)
        {
            case "rooms": link.ListRooms(); break;
            case "host": link.Host(int.Parse(Value(args, "--players") ?? "2"), Value(args, "--name"), Has(args, "--public")); break;
            default:
                if (Value(args, "--room") != null) link.JoinRoom(Value(args, "--room"));
                else link.JoinCode(Value(args, "--code"));
                break;
        }
        if (command != "rooms")
        {
            Console.WriteLine("Press Enter to stop.");
            new Thread(() => { Console.ReadLine(); StopAsked.Set(); }) { IsBackground = true }.Start();
        }

        WaitHandle.WaitAny(new WaitHandle[] { StopAsked, Ended });
        CloseFlycast(); // before the tunnel, so the game does not see its server vanish first
        link.Stop();
        if (!Ended.WaitOne(TimeSpan.FromSeconds(link.StopSeconds + 10)))
        {
            Console.WriteLine("wccf0506-link does not end. Close it in Task Manager.");
            return 2;
        }
        return failed ? 2 : 0;
    }

    private static string Value(string[] args, string name)
    {
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    private static bool Has(string[] args, string name) { return Array.IndexOf(args, name) >= 0; }

    private static void StartFlycast(string file, string folder, string arguments)
    {
        lock (Gate)
        {
            if (closing) return;
            try { flycast = Process.Start(new ProcessStartInfo(file, arguments) { WorkingDirectory = folder, UseShellExecute = false }); }
            catch (System.ComponentModel.Win32Exception error)
            {
                failed = true;
                Console.WriteLine("Flycast did not start: " + error.Message);
                StopAsked.Set();
                return;
            }
            Console.WriteLine("Flycast started, process " + flycast.Id);
            flycast.EnableRaisingEvents = true;
            flycast.Exited += (sender, e) => { if (!closing) Console.WriteLine("Flycast has closed. Press Enter to stop the online game too."); };
        }
    }

    // Asks Flycast to close as its window's X does. It is never killed: it could be writing a card or its settings.
    private static void CloseFlycast()
    {
        lock (Gate)
        {
            closing = true;
            if (flycast == null) return;
            bool asked = false;
            for (int i = 0; i < 30 && !flycast.HasExited; i++)
            {
                flycast.Refresh();
                try { if (!asked) asked = flycast.CloseMainWindow(); } // false until its window is open
                catch (InvalidOperationException) { } // it has just closed
                flycast.WaitForExit(500);
            }
            Console.WriteLine(flycast.HasExited ? "Flycast closed" : "Flycast is still open. Close its window.");
        }
    }
}
