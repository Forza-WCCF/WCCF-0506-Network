// FakeLink: stands in for wccf0506-link.exe in the tests. Prints the contract's lines and opens no connection.
// FAKELINK_MODE: empty = normal, "error CODE", "later CODE" (after ready), "die", "deaf" (ignores the stop), "orphan", "bad", "exit0".
// FAKELINK_LOG: a file that gets the process id and the arguments, one per line.
// A copy named flycast_*.exe stands in for Flycast: a window off the screen that waits to be closed.
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;

internal static class FakeLink
{
    private static void Print(string line)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(line + "\n"); // no BOM, one \n, as the real program
        using (Stream output = Console.OpenStandardOutput()) output.Write(bytes, 0, bytes.Length);
    }

    [STAThread]
    private static int Main(string[] args)
    {
        string self = Assembly.GetExecutingAssembly().Location;
        string log = Environment.GetEnvironmentVariable("FAKELINK_LOG");
        bool emulator = Path.GetFileName(self).StartsWith("flycast");
        if (args.Length == 1 && args[0] == "sleep") { Thread.Sleep(6000); return 0; }
        if (!string.IsNullOrEmpty(log))
            File.WriteAllText(log + (emulator ? ".flycast" : ""), Process.GetCurrentProcess().Id + "\n" + string.Join("\n", args));
        if (emulator)
        {
            Application.Run(new Form { StartPosition = FormStartPosition.Manual, Location = new Point(-5000, -5000), Text = "Fake Flycast" });
            return 0;
        }

        string mode = Environment.GetEnvironmentVariable("FAKELINK_MODE") ?? "";
        if (mode.StartsWith("error "))
        {
            Print("{\"event\":\"error\",\"code\":\"" + mode.Substring(6) + "\",\"message\":\"detail\"}");
            Console.Error.WriteLine("wccf0506-link: detail");
            return 2;
        }
        if (mode == "exit0") return 0;
        if (args[0] == "rooms")
        {
            Print("{\"event\":\"rooms\",\"rooms\":[{\"id\":\"r1\",\"name\":\"サッカー部屋\",\"players\":1,\"max\":4,\"new\":{\"x\":[1]}},{\"id\":\"r2\",\"name\":\"Città\",\"players\":2,\"max\":2}]}");
            return 0;
        }
        if (mode == "bad") Print("{\"event\":\"ready\",\"server\":\"127.0.0.1\"}");
        else if (args[0] == "host")
        {
            Print("{\"event\":\"weather\",\"sky\":\"blue\"}");
            Print("not json {");
            Print("[1,2]");
            Print("{\"event\":\"ready\",\"node\":10,\"server\":\"127.0.0.1\",\"room\":\"r1\",\"code\":\"TESTCODE\",\"extra\":true}");
            Print("{\"event\":\"guest\",\"seat\":1,\"state\":\"joined\"}");
            Print("{\"event\":\"guest\",\"seat\":1,\"state\":\"waving\"}");
            Print("{\"event\":\"guest\",\"seat\":1,\"state\":\"left\"}");
            Print("{\"event\":\"room\",\"room\":\"r9\",\"code\":\"NEWCODE2\"}");
        }
        else Print("{\"event\":\"ready\",\"node\":11,\"server\":\"127.0.0.1\"}");

        if (mode.StartsWith("later "))
        {
            Print("{\"event\":\"error\",\"code\":\"" + mode.Substring(6) + "\",\"message\":\"detail\"}");
            return 2;
        }
        if (mode == "die" || mode == "orphan")
        {
            // the child inherits stdout and keeps the pipe open after this process is gone
            if (mode == "orphan") Process.Start(new ProcessStartInfo(self, "sleep") { UseShellExecute = false }).Dispose();
            Console.Error.WriteLine("last words");
            return 3;
        }
        if (mode == "deaf") Thread.Sleep(60000);
        using (Stream input = Console.OpenStandardInput()) while (input.Read(new byte[256], 0, 256) > 0) { }
        Print("{\"event\":\"stopped\"}");
        return 0;
    }
}
