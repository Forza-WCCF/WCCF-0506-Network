// OnlineLink: runs wccf0506-link.exe for the Hub and turns its JSON lines into events.
// Needs only the .NET Framework 4.x compiler (csc.exe), no package.
//
// One object runs one command at a time: use one for the room list and another for HOST / JOIN.
// Events arrive on the thread that called ListRooms / Host / Join when it is a window's thread (WinForms, WPF);
// in a console program they arrive on a background thread.
// Every command ends with exactly one Stopped event, whatever happened. An Error event comes before it.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

internal sealed class OnlineRoom
{
    internal string Id, Name;
    internal int Players, Max; // as the program prints them; -1 when it does not say
}

internal sealed class OnlineReady
{
    internal int Node;            // 10 on the host, 11-18 on a guest
    internal string Server;       // for Flycast's WCCFServer
    internal string Room, Code;   // null when the program does not say
}

internal sealed class OnlineLink : IDisposable
{
    internal event Action<List<OnlineRoom>> Rooms;
    internal event Action<OnlineReady> Ready;       // start Flycast now, with FlycastArguments(ready)
    internal event Action<int, bool> Guest;         // seat, true = joined / false = left
    internal event Action<string, string> Room;     // room id, code: show the new code
    internal event Action<string, string> Error;    // code for ErrorText, English detail for a log
    internal event Action<int> Stopped;             // exit code: 0 normal stop, 2 error, other = killed or not started

    internal string Lobby;         // HOST:PORT of another room server, for tests; null = the program's own
    internal int StopSeconds = 20; // after Stop: how long the program gets before it is killed

    private readonly string program, game, key;
    private readonly object gate = new object();
    private Process process;
    private SynchronizationContext context;
    private bool running;
    private volatile bool stopping, explained;

    // game and key may be null for an object that only lists rooms.
    internal OnlineLink(string program, string game, string key)
    {
        this.program = Path.GetFullPath(program);
        this.game = game == null ? null : Path.GetFullPath(game);
        this.key = key == null ? null : Path.GetFullPath(key);
    }

    internal bool Running { get { lock (gate) return running; } }

    internal void ListRooms() { Start(new List<string> { "rooms" }); }

    // players: 2-9, the host included. name: may be null. isPublic: false keeps the room private (the default);
    // true lists it for everyone. Show a short warning beside the public option.
    internal void Host(int players, string name, bool isPublic)
    {
        if (players < 2 || players > 9) throw new ArgumentOutOfRangeException("players");
        List<string> args = GameArguments("host");
        args.Add("--players"); args.Add(players.ToString());
        if (!string.IsNullOrWhiteSpace(name)) { args.Add("--name"); args.Add(name.Trim()); }
        if (isPublic) args.Add("--public");
        Start(args);
    }

    internal void JoinRoom(string id) { Join("--room", id); }
    internal void JoinCode(string code) { Join("--code", code); }

    // Returns at once; Stopped follows. The program ends the tunnel and the game server it started.
    internal void Stop()
    {
        lock (gate)
        {
            if (!running || stopping) return;
            stopping = true;
            CloseInput();
        }
    }

    public void Dispose() { Stop(); }

    // Start Flycast in the game folder. Its online build must support naomi:WCCFOnline.
    // extra: more Flycast settings, "section:name=value,section:name=value"; may be null.
    internal static string FlycastArguments(OnlineReady ready, string extra = null)
    {
        return "-config window:IntegratedPitch=yes,naomi:WCCFOnline=yes"
            + " -config network:MultiboardSlaves=1,naomi:WCCFNode=" + ready.Node + ",naomi:WCCFServer=" + ready.Server
            + (string.IsNullOrWhiteSpace(extra) ? "" : " -config " + Quote(extra.Trim())) + " rom/wccf420e.zip";
    }

    private void Join(string option, string value)
    {
        if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException("Room id or code missing.", "value");
        List<string> args = GameArguments("join");
        args.Add(option); args.Add(value.Trim());
        Start(args);
    }

    private List<string> GameArguments(string command)
    {
        if (game == null || key == null) throw new InvalidOperationException("Game folder or key file not set.");
        return new List<string> { command, "--game", game, "--key", key };
    }

    // Windows command-line rule: backslashes count only before a quote, so C:\My Games\ needs its last one doubled.
    internal static string Quote(string value)
    {
        if (value.Length > 0 && value.IndexOfAny(new[] { ' ', '\t', '\n', '\v', '"' }) < 0) return value;
        var text = new StringBuilder("\"");
        int slashes = 0;
        foreach (char c in value)
        {
            if (c == '\\') { slashes++; continue; }
            text.Append('\\', c == '"' ? slashes * 2 + 1 : slashes).Append(c);
            slashes = 0;
        }
        return text.Append('\\', slashes * 2).Append('"').ToString();
    }

    private void Start(List<string> args)
    {
        if (!string.IsNullOrWhiteSpace(Lobby)) { args.Add("--lobby"); args.Add(Lobby.Trim()); }
        lock (gate)
        {
            if (running) throw new InvalidOperationException("wccf0506-link is already running.");
            running = true;
            stopping = explained = false;
            context = SynchronizationContext.Current;
        }
        string line = string.Join(" ", args.ConvertAll(Quote).ToArray());
        new Thread(() => Run(line, args[0] != "rooms")) { IsBackground = true, Name = "wccf0506-link" }.Start();
    }

    private void Run(string arguments, bool needsKey)
    {
        Process child;
        try
        {
            if (needsKey) Directory.CreateDirectory(Path.GetDirectoryName(key)); // the key and the log are made here
            child = Process.Start(new ProcessStartInfo(program, arguments) {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
            });
        }
        catch (Exception error)
        {
            Report("cannot_start", error.Message);
            End(-1);
            return;
        }
        int exit;
        using (child)
        {
            lock (gate)
            {
                process = child;
                if (stopping) CloseInput();
            }
            bool over = false;
            string complaint = "";
            Thread output = ReadLines(child.StandardOutput, line => { if (!over) Handle(line); });
            Thread errors = ReadLines(child.StandardError, line => { if (line.Trim().Length > 0) complaint = line; });
            Stopwatch stopTime = null;
            while (!child.WaitForExit(100))
            {
                if (stopping && stopTime == null) stopTime = Stopwatch.StartNew();
                if (stopTime == null || stopTime.Elapsed.TotalSeconds < StopSeconds) continue;
                try { child.Kill(); }
                catch (InvalidOperationException) { }
                catch (System.ComponentModel.Win32Exception) { }
            }
            // Not until end-of-file: a process left behind by a killed program could hold the pipe open.
            output.Join(2000);
            errors.Join(500);
            over = true;
            exit = child.ExitCode;
            lock (gate) process = null;
            if (!explained && !stopping) Report("link_died", "exit code " + exit + ". " + complaint);
        }
        End(exit);
    }

    private static Thread ReadLines(StreamReader reader, Action<string> use)
    {
        var thread = new Thread(() => {
            try { for (string line; (line = reader.ReadLine()) != null; ) use(line); }
            catch (IOException) { }
            catch (ObjectDisposedException) { }
        }) { IsBackground = true };
        thread.Start();
        return thread;
    }

    private void End(int exit)
    {
        lock (gate) running = false; // before the event, so its handler can start the next command
        Raise(Stopped, exit);
    }

    // The program reads nothing from stdin: closing it is the stop signal. Call with the lock held.
    private void CloseInput()
    {
        if (process == null) return;
        try { process.StandardInput.BaseStream.Close(); }
        catch (IOException) { }
    }

    private void Handle(string line)
    {
        Dictionary<string, object> data;
        try { data = new JavaScriptSerializer().DeserializeObject(line) as Dictionary<string, object>; }
        catch (ArgumentException) { return; }
        catch (InvalidOperationException) { return; }
        if (data == null) return;
        switch (Text(data, "event"))
        {
            case "rooms":
                explained = true;
                var rooms = new List<OnlineRoom>();
                foreach (object item in data.ContainsKey("rooms") ? data["rooms"] as object[] ?? new object[0] : new object[0])
                {
                    var room = item as Dictionary<string, object>;
                    if (room == null || Text(room, "id") == null) continue;
                    rooms.Add(new OnlineRoom { Id = Text(room, "id"), Name = Text(room, "name") ?? "",
                        Players = Number(room, "players"), Max = Number(room, "max") });
                }
                Raise(Rooms, rooms);
                break;
            case "ready":
                var ready = new OnlineReady { Node = Number(data, "node"), Server = Text(data, "server"),
                    Room = Text(data, "room"), Code = Text(data, "code") };
                IPAddress address;
                if (ready.Node < 10 || ready.Node > 18 || !IPAddress.TryParse(ready.Server ?? "", out address))
                {
                    Report("bad_answer", line);
                    Stop();
                }
                else Raise(Ready, ready);
                break;
            case "guest":
                string state = Text(data, "state");
                if (state == "joined" || state == "left") Raise(Guest, Number(data, "seat"), state == "joined");
                break;
            case "room": Raise(Room, Text(data, "room"), Text(data, "code")); break;
            case "error": Report(Text(data, "code") ?? "", Text(data, "message") ?? ""); break;
            case "stopped": explained = true; break; // Stopped is raised when the process has really ended
        } // any other event is from a newer program: ignored
    }

    private void Report(string code, string detail)
    {
        explained = true;
        Raise(Error, code, detail);
    }

    private static string Text(Dictionary<string, object> data, string name)
    {
        object value;
        return data.TryGetValue(name, out value) ? value as string : null;
    }

    private static int Number(Dictionary<string, object> data, string name)
    {
        object value;
        return data.TryGetValue(name, out value) && value is int ? (int)value : -1;
    }

    private void Raise<T>(Action<T> handler, T value)
    {
        if (handler != null) Post(() => handler(value));
    }

    private void Raise<T, U>(Action<T, U> handler, T first, U second)
    {
        if (handler != null) Post(() => handler(first, second));
    }

    private void Post(Action action)
    {
        if (context == null) action();
        else context.Post(unused => action(), null);
    }

    // The message for the player. For missing_file, edited_server, config and io show the Error event's detail too.
    internal static string ErrorText(string code, bool italian)
    {
        string[] text;
        if (!Texts.TryGetValue(code, out text))
            text = new[] { "Online play stopped: " + code + ".", "Il gioco online si è fermato: " + code + "." };
        return text[italian ? 1 : 0];
    }

    internal static readonly Dictionary<string, string[]> Texts = new Dictionary<string, string[]> {
        // sent by wccf0506-link
        { "usage", new[] { "The Hub and the online program do not match. Install the latest Hub.",
            "L'Hub e il programma online non corrispondono. Installa l'ultima versione dell'Hub." } },
        { "missing_file", new[] { "A game file is missing.", "Manca un file del gioco." } },
        { "edited_server", new[] { "A server file is not the original. Go back to the normal calendar, or restore the original game in Player Studio, then host again.",
            "Un file del server non è l'originale. Torna al calendario normale, oppure ripristina il gioco originale in Player Studio, poi ospita di nuovo." } },
        { "already_running", new[] { "A WCCF 2005-06 server or online game is already open on this PC. Close it, then try again.",
            "Su questo PC c'è già un server o un gioco online di WCCF 2005-06 aperto. Chiudilo, poi riprova." } },
        { "already_hosting", new[] { "The room server still shows an open room for this PC. Wait a minute, then host again.",
            "Per il server delle stanze questo PC ha ancora una stanza aperta. Aspetta un minuto, poi ospita di nuovo." } },
        { "config", new[] { "A game server settings file was not recognised.",
            "Un file di configurazione del server di gioco non è stato riconosciuto." } },
        { "io", new[] { "A file could not be read or written. Check the free disk space and the folder's permissions.",
            "Impossibile leggere o scrivere un file. Controlla lo spazio libero e i permessi della cartella." } },
        { "tunnel", new[] { "The online connection could not start. Check your internet connection.",
            "Impossibile avviare la connessione online. Controlla la connessione a internet." } },
        { "seat_taken", new[] { "The host has no free seat for you. Try again later, or join another room.",
            "L'host non ha un posto libero per te. Riprova più tardi o entra in un'altra stanza." } },
        { "host_unreachable", new[] { "The host does not answer. The host may have closed the game.",
            "L'host non risponde. Potrebbe aver chiuso il gioco." } },
        { "host_lost", new[] { "The connection to the host was lost. The host may have closed the game.",
            "La connessione con l'host si è interrotta. L'host potrebbe aver chiuso il gioco." } },
        { "server_start", new[] { "The game server did not start.", "Il server di gioco non si è avviato." } },
        { "server_stopped", new[] { "The game server has stopped, so the room is closed. Host again to go on.",
            "Il server di gioco si è fermato e la stanza è chiusa. Ospita di nuovo per continuare." } },
        { "lobby_unreachable", new[] { "The room server does not answer. Try again later.",
            "Il server delle stanze non risponde. Riprova più tardi." } },
        { "lobby_old", new[] { "The room server does not support WCCF 2005-06 yet.",
            "Il server delle stanze non supporta ancora WCCF 2005-06." } },
        { "lobby_busy", new[] { "The room server got too many requests from your connection. Try again in a moment; after several wrong codes, in 10 minutes.",
            "Il server delle stanze ha ricevuto troppe richieste dalla tua connessione. Riprova tra poco; dopo vari codici sbagliati, tra 10 minuti." } },
        { "lobby", new[] { "The room server gave an unexpected answer. Try again.",
            "Il server delle stanze ha dato una risposta inattesa. Riprova." } },
        { "not_in_room", new[] { "The host did not find you in the room. Join again from the room list or with the code.",
            "L'host non ti ha trovato nella stanza. Entra di nuovo dall'elenco o con il codice." } },
        { "room_full", new[] { "That room is full.", "Quella stanza è piena." } },
        { "room_closed", new[] { "That room is closed, or the code is wrong.",
            "Quella stanza è chiusa, oppure il codice è sbagliato." } },
        // made by this class
        { "cannot_start", new[] { "The online program could not start. Check that wccf0506-link.exe is installed.",
            "Impossibile avviare il programma online. Controlla che wccf0506-link.exe sia installato." } },
        { "link_died", new[] { "The online program closed unexpectedly.", "Il programma online si è chiuso all'improvviso." } },
        { "bad_answer", new[] { "The online program gave an answer the Hub does not understand. Install the latest Hub.",
            "Il programma online ha dato una risposta che l'Hub non capisce. Installa l'ultima versione dell'Hub." } },
    };
}
