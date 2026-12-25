// Tests of OnlineLink.cs and OnlineSample.exe against FakeLink.exe. No network, no game.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

internal static class SampleTests
{
    private static readonly string Here = AppDomain.CurrentDomain.BaseDirectory;
    private static readonly string Fake = Path.Combine(Here, "FakeLink.exe");
    // a space, an accent and a trailing backslash
    private static readonly string Work = Path.Combine(Path.GetTempPath(), "wccf link test " + Guid.NewGuid().ToString("N"));
    private static readonly string Game = Path.Combine(Work, "Città 05 06") + "\\";
    private static readonly string Log = Path.Combine(Work, "args.txt");

    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool AttachConsole(int process);
    [DllImport("kernel32.dll")] private static extern bool FreeConsole();
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetConsoleCtrlHandler(IntPtr handler, bool add);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GenerateConsoleCtrlEvent(int what, int group);

    private static void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }

    private static void Same(string expected, string actual)
    {
        Assert(expected == actual, "\n  expected: " + expected + "\n  actual:   " + actual);
    }

    // One command from start to Stopped; its events as text.
    private sealed class Session
    {
        internal readonly OnlineLink Link = new OnlineLink(Fake, Game, Path.Combine(Game, @"online\link.key"));
        private readonly List<string> events = new List<string>();
        internal readonly ManualResetEvent Ended = new ManualResetEvent(false);
        internal string Detail;

        internal Session(string mode)
        {
            Environment.SetEnvironmentVariable("FAKELINK_MODE", mode);
            File.Delete(Log);
            Link.Rooms += rooms => { foreach (OnlineRoom r in rooms) Add("rooms " + r.Id + " " + r.Name + " " + r.Players + "/" + r.Max); };
            Link.Ready += r => Add("ready " + r.Node + " " + r.Server + " " + (r.Room ?? "-") + " " + (r.Code ?? "-"));
            Link.Guest += (seat, joined) => Add("guest " + seat + " " + joined);
            Link.Room += (room, code) => Add("room " + room + " " + code);
            Link.Error += (code, detail) => { Detail = detail; Add("error " + code); };
            Link.Stopped += exit => { Add("stopped " + exit); Ended.Set(); };
        }
        private void Add(string text) { lock (events) events.Add(text); }
        internal string Events { get { lock (events) return string.Join("; ", events.ToArray()); } }
        internal void WaitFor(string text) { Until(() => Events.Contains(text), "no \"" + text + "\" in: " + Events); }
        internal string End() { Assert(Ended.WaitOne(15000), "no Stopped after: " + Events); return Events; }
    }

    private static void Until(Func<bool> condition, string message)
    {
        for (int i = 0; i < 150; i++) { if (condition()) return; Thread.Sleep(100); }
        throw new Exception(message);
    }

    private static string[] Logged(string path)
    {
        string[] lines = null;
        Until(() => {
            try { lines = File.ReadAllText(path).Split('\n'); return lines.Length > 1; }
            catch (IOException) { return false; }
        }, "no log " + path);
        return lines;
    }

    private static bool Alive(int id)
    {
        try { using (Process p = Process.GetProcessById(id)) return !p.HasExited; }
        catch (ArgumentException) { return false; }
    }

    private const string HostEvents = "ready 10 127.0.0.1 r1 TESTCODE; guest 1 True; guest 1 False; room r9 NEWCODE2";

    private static void RoomsWithJapaneseName()
    {
        var s = new Session("");
        s.Link.ListRooms();
        Same("rooms r1 サッカー部屋 1/4; rooms r2 Città 2/2; stopped 0", s.End());
    }

    private static void HostEventsUnknownLinesAndStop()
    {
        var s = new Session("");
        s.Link.Host(3, " 日本 \"A\\\" ", true);
        s.WaitFor("room r9");
        Assert(s.Link.Running, "running");
        bool refused = false;
        try { s.Link.ListRooms(); } catch (InvalidOperationException) { refused = true; }
        Assert(refused, "a second command must be refused");
        s.Link.Stop();
        s.Link.Stop();
        Same(HostEvents + "; stopped 0", s.End());
        string[] log = Logged(Log);
        Same("host|--game|" + Game + "|--key|" + Game + "online\\link.key|--players|3|--name|日本 \"A\\\"|--public",
            string.Join("|", log, 1, log.Length - 1));
    }

    private static void JoinByRoomAndCode()
    {
        foreach (bool byCode in new[] { false, true })
        {
            var s = new Session("");
            if (byCode) s.Link.JoinCode(" TESTCODE "); else s.Link.JoinRoom("r1");
            s.WaitFor("ready");
            s.Link.Stop();
            Same("ready 11 127.0.0.1 - -; stopped 0", s.End());
            string[] log = Logged(Log);
            Same(byCode ? "--code|TESTCODE" : "--room|r1", string.Join("|", log, log.Length - 2, 2));
        }
    }

    private static void OtherLobby()
    {
        foreach (string command in new[] { "rooms", "host", "join" })
        {
            var s = new Session("");
            s.Link.Lobby = " 127.0.0.1:20099 ";
            if (command == "rooms") s.Link.ListRooms();
            else if (command == "host") s.Link.Host(2, null, false);
            else s.Link.JoinCode("TESTCODE");
            if (command != "rooms") { s.WaitFor("ready"); s.Link.Stop(); }
            Assert(s.End().EndsWith("stopped 0"), s.Events);
            string[] log = Logged(Log);
            Same(command + "|--lobby|127.0.0.1:20099", log[1] + "|" + string.Join("|", log, log.Length - 2, 2));
        }
    }

    private static void ErrorsKeepTheirCode()
    {
        foreach (string code in new[] { "seat_taken", "from_the_future" })
        {
            var s = new Session("error " + code);
            s.Link.JoinRoom("r1");
            Same("error " + code + "; stopped 2", s.End());
            Same("detail", s.Detail);
        }
        var host = new Session("later server_stopped");
        host.Link.Host(2, null, false);
        Same(HostEvents + "; error server_stopped; stopped 2", host.End());
        var guest = new Session("later host_lost");
        guest.Link.JoinRoom("r1");
        Same("ready 11 127.0.0.1 - -; error host_lost; stopped 2", guest.End());
        // crates/vslink/src/error_code.rs
        foreach (string code in ("usage missing_file edited_server already_running already_hosting config io server_start server_stopped tunnel seat_taken"
            + " host_unreachable host_lost not_in_room lobby_unreachable lobby_busy lobby_old lobby room_full room_closed").Split(' '))
            Assert(OnlineLink.Texts.ContainsKey(code), "no text for " + code);
        Assert(OnlineLink.ErrorText("edited_server", false).Contains("not the original"), "edited_server text");
        Same("Quella stanza è piena.", OnlineLink.ErrorText("room_full", true));
        Assert(OnlineLink.ErrorText("from_the_future", false).Contains("from_the_future"), "an unknown code must be shown");
    }

    private static void ProgramDies()
    {
        var s = new Session("die");
        s.Link.JoinRoom("r1");
        Same("ready 11 127.0.0.1 - -; error link_died; stopped 3", s.End());
        Assert(s.Detail.Contains("last words"), "stderr must be in the detail: " + s.Detail);

        s = new Session("exit0");
        s.Link.ListRooms();
        Same("error link_died; stopped 0", s.End());
    }

    private static void ProgramKilledThenStartedAgain()
    {
        var s = new Session("");
        s.Link.Host(2, null, false);
        s.WaitFor("room r9");
        using (Process p = Process.GetProcessById(int.Parse(Logged(Log)[0]))) p.Kill();
        Same(HostEvents + "; error link_died; stopped -1", s.End());
        s.Ended.Reset();
        s.Link.ListRooms();
        Assert(s.End().EndsWith("Città 2/2; stopped 0"), "the object must work again: " + s.Events);
    }

    private static void OrphanHoldingThePipe()
    {
        var s = new Session("orphan");
        Stopwatch time = Stopwatch.StartNew();
        s.Link.JoinRoom("r1");
        Same("ready 11 127.0.0.1 - -; error link_died; stopped 3", s.End());
        Assert(time.Elapsed.TotalSeconds < 5.5, "waited for the orphan: " + time.Elapsed);
    }

    private static void DeafProgramIsKilled()
    {
        var s = new Session("deaf");
        s.Link.StopSeconds = 1;
        s.Link.JoinRoom("r1");
        s.WaitFor("ready");
        int id = int.Parse(Logged(Log)[0]);
        s.Link.Stop();
        Same("ready 11 127.0.0.1 - -; stopped -1", s.End());
        Assert(!Alive(id), "still running");
    }

    private static void StopBeforeTheProgramRuns()
    {
        var s = new Session("");
        s.Link.JoinRoom("r1");
        s.Link.Stop();
        Assert(s.End().EndsWith("stopped 0"), s.Events);
    }

    private static void BadReadyAndMissingProgram()
    {
        var s = new Session("bad");
        s.Link.JoinRoom("r1");
        Same("error bad_answer; stopped 0", s.End());

        string events = "";
        var ended = new ManualResetEvent(false);
        var link = new OnlineLink(Path.Combine(Work, "none.exe"), null, null);
        link.Error += (code, detail) => events += code;
        link.Stopped += exit => { events += " " + exit; ended.Set(); };
        link.ListRooms();
        Assert(ended.WaitOne(15000), "no Stopped");
        Same("cannot_start -1", events);
    }

    private static void QuotingAndFlycastLine()
    {
        Same("C:\\Games\\", OnlineLink.Quote("C:\\Games\\"));
        Same("\"C:\\My Games\\\\\"", OnlineLink.Quote("C:\\My Games\\"));
        Same("\"a \\\"b\\\" \\\\\\\"\"", OnlineLink.Quote("a \"b\" \\\""));
        Same("\"\"", OnlineLink.Quote(""));
        Same("-config window:IntegratedPitch=yes,naomi:WCCFOnline=yes -config network:MultiboardSlaves=1,naomi:WCCFNode=12,naomi:WCCFServer=127.0.0.1 rom/wccf420e.zip",
            OnlineLink.FlycastArguments(new OnlineReady { Node = 12, Server = "127.0.0.1" }));
        Assert(OnlineLink.FlycastArguments(new OnlineReady { Node = 12, Server = "127.0.0.1" }, " config:rend.vsync=no ")
            .EndsWith(",naomi:WCCFServer=127.0.0.1 -config config:rend.vsync=no rom/wccf420e.zip"), "extra settings");
    }

    private static void EventsOnTheWindowThread()
    {
        int window = 0, wrong = 0, count = 0;
        var thread = new Thread(() => {
            window = Thread.CurrentThread.ManagedThreadId;
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
            var s = new Session("");
            Action check = () => { count++; if (Thread.CurrentThread.ManagedThreadId != window) wrong++; };
            s.Link.Ready += r => check();
            s.Link.Room += (room, code) => { check(); s.Link.Stop(); };
            s.Link.Stopped += exit => { check(); Application.ExitThread(); };
            s.Link.Host(2, null, false);
            Application.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert(thread.Join(15000), "the window thread hangs");
        Assert(count == 3 && wrong == 0, count + " events, " + wrong + " on another thread");
    }

    private static Process Sample(string arguments, StringBuilder output)
    {
        Environment.SetEnvironmentVariable("FAKELINK_MODE", "");
        File.Delete(Log);
        File.Delete(Log + ".flycast");
        Process p = Process.Start(new ProcessStartInfo(Path.Combine(Here, "OnlineSample.exe"), arguments + " --link " + OnlineLink.Quote(Fake)) {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true,
            StandardOutputEncoding = Encoding.UTF8 });
        p.OutputDataReceived += (sender, e) => { if (e.Data != null) lock (output) output.AppendLine(e.Data); };
        p.BeginOutputReadLine();
        return p;
    }

    // stop: "enter", "ctrl-c" or "kill" (the Hub dies)
    private static void SampleStops(string stop)
    {
        var output = new StringBuilder();
        using (Process p = Sample("host --start-game --name \"部屋 1\" --game " + OnlineLink.Quote(Game), output))
        {
            string[] flycast = Logged(Log + ".flycast");
            string[] link = Logged(Log);
            Same("-config|window:IntegratedPitch=yes,naomi:WCCFOnline=yes|-config|network:MultiboardSlaves=1,naomi:WCCFNode=10,naomi:WCCFServer=127.0.0.1|rom/wccf420e.zip",
                string.Join("|", flycast, 1, flycast.Length - 1));
            Assert(string.Join("|", link).Contains("--name|部屋 1"), "room name: " + string.Join("|", link));
            Assert(!string.Join("|", link).Contains("--public"), "private by default: " + string.Join("|", link));
            int linkId = int.Parse(link[0]), flycastId = int.Parse(flycast[0]);
            if (stop == "enter") p.StandardInput.WriteLine();
            else if (stop == "kill") p.Kill();
            else
                using (Process helper = Process.Start(new ProcessStartInfo(Path.Combine(Here, "SampleTests.exe"), "ctrl-c " + p.Id) {
                    UseShellExecute = false, CreateNoWindow = true }))
                {
                    Assert(helper.WaitForExit(15000) && helper.ExitCode == 0, "Ctrl+C was not sent");
                }
            Assert(p.WaitForExit(30000), "the sample hangs: " + output);
            if (stop == "kill")
            {
                Until(() => !Alive(linkId), "the link outlives the Hub");
                using (Process f = Process.GetProcessById(flycastId)) { f.Kill(); f.WaitForExit(); } // the fake window
                return;
            }
            p.WaitForExit();
            Assert(p.ExitCode == 0, "exit " + p.ExitCode + ": " + output);
            Assert(!Alive(linkId) && !Alive(flycastId), "a process is left");
            Assert(output.ToString().Contains("Flycast closed") && output.ToString().Contains("Stopped, exit code 0"), output.ToString());
        }
    }

    private static void SamplePassesTestOptions()
    {
        var output = new StringBuilder();
        using (Process p = Sample("join --start-game --code TESTCODE --lobby 127.0.0.1:20099 --flycast-config config:rend.vsync=no,config:aica.BufferSize=5644 --game "
            + OnlineLink.Quote(Game), output))
        {
            string flycast = string.Join("|", Logged(Log + ".flycast")), link = string.Join("|", Logged(Log));
            p.StandardInput.WriteLine();
            Assert(p.WaitForExit(30000), "the sample hangs: " + output);
            Assert(link.EndsWith("--code|TESTCODE|--lobby|127.0.0.1:20099"), link);
            Assert(flycast.EndsWith("|-config|config:rend.vsync=no,config:aica.BufferSize=5644|rom/wccf420e.zip"), flycast);
        }
    }

    private static void SampleListsRooms()
    {
        var output = new StringBuilder();
        using (Process p = Sample("rooms", output))
        {
            Assert(p.WaitForExit(15000), "the sample hangs");
            p.WaitForExit();
            Assert(p.ExitCode == 0 && output.ToString().Contains("r1  1/4  サッカー部屋"), output.ToString());
        }
    }

    // --public passes --public to the program; --private (still accepted) does not make the room public.
    private static void SampleHostPublicOption()
    {
        foreach (string option in new[] { "--public", "--private" })
        {
            var output = new StringBuilder();
            using (Process p = Sample("host " + option + " --game " + OnlineLink.Quote(Game), output))
            {
                string link = string.Join("|", Logged(Log));
                Assert(link.Contains("--public") == (option == "--public"), "sample " + option + ": " + link);
                p.StandardInput.WriteLine();
                Assert(p.WaitForExit(30000), "the sample hangs: " + output);
            }
        }
    }

    private static int SendCtrlC(int process)
    {
        FreeConsole();
        if (!AttachConsole(process)) return 1;
        SetConsoleCtrlHandler(IntPtr.Zero, true); // not for this helper
        bool sent = GenerateConsoleCtrlEvent(0, 0);
        Thread.Sleep(500);
        return sent ? 0 : 1;
    }

    private static int Main(string[] args)
    {
        if (args.Length == 2 && args[0] == "ctrl-c") return SendCtrlC(int.Parse(args[1]));
        Directory.CreateDirectory(Path.Combine(Game, "rom"));
        File.WriteAllText(Path.Combine(Game, @"rom\wccf420e.zip"), "");
        File.Copy(Fake, Path.Combine(Game, "flycast_online.exe"));
        Environment.SetEnvironmentVariable("FAKELINK_LOG", Log);
        SetConsoleCtrlHandler(IntPtr.Zero, false); // the sample inherits this: Ctrl+C on, whoever started the tests

        var tests = new List<KeyValuePair<string, Action>>();
        Action<string, Action> add = (name, test) => tests.Add(new KeyValuePair<string, Action>(name, test));
        add("rooms, Japanese and Italian names", RoomsWithJapaneseName);
        add("host: ready, guest, room, unknown lines ignored, stop by stdin, arguments", HostEventsUnknownLinesAndStop);
        add("join by room and by code", JoinByRoomAndCode);
        add("another room server", OtherLobby);
        add("error codes and texts", ErrorsKeepTheirCode);
        add("program dies without a word", ProgramDies);
        add("program killed, then started again", ProgramKilledThenStartedAgain);
        add("program dead, its child holds the pipe", OrphanHoldingThePipe);
        add("program ignores the stop and is killed", DeafProgramIsKilled);
        add("stop before the program runs", StopBeforeTheProgramRuns);
        add("ready without a node; program missing", BadReadyAndMissingProgram);
        add("quoting and Flycast line", QuotingAndFlycastLine);
        add("events on the window thread", EventsOnTheWindowThread);
        add("sample: rooms", SampleListsRooms);
        add("sample: --public and --private", SampleHostPublicOption);
        add("sample: room server and extra Flycast settings", SamplePassesTestOptions);
        add("sample: Enter stops link and Flycast", () => SampleStops("enter"));
        add("sample: Ctrl+C stops link and Flycast", () => SampleStops("ctrl-c"));
        add("sample killed: the link ends by itself", () => SampleStops("kill"));

        int failures = 0;
        foreach (KeyValuePair<string, Action> test in tests)
        {
            try { test.Value(); Console.WriteLine("PASS  " + test.Key); }
            catch (Exception error) { failures++; Console.WriteLine("FAIL  " + test.Key + ": " + error.Message); }
        }
        Console.WriteLine((tests.Count - failures) + " passed, " + failures + " failed");
        try { Directory.Delete(Work, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        return failures == 0 ? 0 : 1;
    }
}
