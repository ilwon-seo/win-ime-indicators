using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace StreamDeckCurrentChar
{
    internal static class Program
    {
        [DllImport("kernel32.dll")]
        private static extern bool AttachConsole(int dwProcessId);

        [DllImport("kernel32.dll")]
        private static extern bool AllocConsole();

        private const int ATTACH_PARENT_PROCESS = -1;

        [STAThread]
        private static int Main(string[] args)
        {
            // Standalone console test mode: verify UIA + 2-beolsik tracking without Stream Deck hardware.
            if (args.Length > 0 && (args[0] == "--console" || args[0] == "--test"))
            {
                return RunConsoleTest();
            }

            int port = 0;
            string pluginUuid = null;
            string registerEvent = null;

            for (int i = 0; i < args.Length - 1; i++)
            {
                switch (args[i])
                {
                    case "-port":
                        int.TryParse(args[i + 1], out port);
                        break;
                    case "-pluginUUID":
                        pluginUuid = args[i + 1];
                        break;
                    case "-registerEvent":
                        registerEvent = args[i + 1];
                        break;
                }
            }

            if (port <= 0 || string.IsNullOrEmpty(pluginUuid) || string.IsNullOrEmpty(registerEvent))
            {
                // Launched manually without Stream Deck arguments -> fall back to console diagnostic mode.
                return RunConsoleTest();
            }

            var cts = new CancellationTokenSource();
            using (var client = new StreamDeckClient(port, pluginUuid, registerEvent))
            using (var tracker = new HybridCharTracker(delegate (CharDisplayState state)
            {
                client.PublishState(state);
            }))
            {
                tracker.Start();
                try
                {
                    client.RunAsync(cts.Token).GetAwaiter().GetResult();
                }
                catch (Exception ex)
                {
                    WriteErrorLog(ex);
                    return 1;
                }
            }

            return 0;
        }

        private static int RunConsoleTest()
        {
            if (!AttachConsole(ATTACH_PARENT_PROCESS))
            {
                AllocConsole();
            }

            Console.OutputEncoding = Encoding.UTF8;
            Console.WriteLine("=== StreamDeck Current Char (UIA + 2-beolsik Fallback) ===");
            Console.WriteLine("Type in any window (Notepad, Chrome, Terminal, etc.). Press Ctrl+C to exit.");
            Console.WriteLine("Legend: [UIA-Text] = TextPattern | [UIA-Val] = ValuePattern | [Hook-2B] = 2-beolsik fallback");
            Console.WriteLine();

            var exitEvent = new ManualResetEventSlim(false);
            Console.CancelKeyPress += delegate (object sender, ConsoleCancelEventArgs e)
            {
                e.Cancel = true;
                exitEvent.Set();
            };

            using (var tracker = new HybridCharTracker(delegate (CharDisplayState state)
            {
                Console.WriteLine(DateTime.Now.ToString("HH:mm:ss.fff") + "  " + state.Describe());
            }))
            {
                tracker.Start();
                exitEvent.Wait();
            }

            return 0;
        }

        private static void WriteErrorLog(Exception ex)
        {
            try
            {
                string logDir = AppDomain.CurrentDomain.BaseDirectory;
                string path = Path.Combine(logDir, "plugin-error.log");
                File.AppendAllText(
                    path,
                    DateTime.Now.ToString("o") + " " + ex + Environment.NewLine,
                    Encoding.UTF8);
            }
            catch
            {
                // Ignore logging failures.
            }
        }
    }
}
