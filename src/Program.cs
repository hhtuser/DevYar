using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace DevYar
{
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            var root = Path.GetDirectoryName(System.Reflection.Assembly.GetExecutingAssembly().Location);
            var tray = args.Length == 1 && args[0] == "tray";
            if (args.Length > 0 && !tray) return Command(root, args);

            bool first;
            using (new Mutex(true, "DevYar-window", out first))
            {
                if (!first)
                {
                    if (tray) return 0;
                    MessageBox.Show("DevYar is already open (see the icon next to the clock).", "DevYar");
                    return 0;
                }
                System.Windows.Forms.Application.EnableVisualStyles();
                new MainWindow(root, tray).Run();
            }
            return 0;
        }

        /// <summary>DevYar.exe start|stop|sync|trust|import dir|use-php name|update-pma - output goes to logs\devyar.log.</summary>
        static int Command(string root, string[] args)
        {
            Directory.CreateDirectory(Path.Combine(root, "logs"));
            var file = Path.Combine(root, "logs", "devyar.log");
            Action<string> log = text => File.AppendAllText(file, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + text + "\r\n");
            try
            {
                log("> " + string.Join(" ", args));
                if (args[0] == "import" && args.Length == 2)
                {
                    Directory.CreateDirectory(Path.Combine(root, "etc"));
                    Laragon.Import(args[1], Settings.Load(root), log);
                    log("Import finished.");
                    return 0;
                }

                if (args[0] == "pack" && args.Length >= 2)
                {
                    var branches = args.Length > 2 ? args.Skip(2).ToArray() : new[] { "8.5" };
                    Payload.Pack(Settings.Load(root), branches, args[1], log);
                    return 0;
                }
                if (args[0] == "uninstall") return Remove(root, log);

                var app = new App(root, log);
                switch (args[0])
                {
                    case "start": app.Start(); break;
                    case "stop": app.Stop(); break;
                    case "sync": if (app.Sync()) app.RestartApacheIfRunning(); break;
                    case "trust": app.Sync(); app.Trust(); break;
                    case "use-php": app.UsePhp(args.Last()); break;
                    case "update-pma": app.UpdatePma(); break;
                    default: log("Unknown command: " + args[0]); return 2;
                }
                log("OK");
                return 0;
            }
            catch (Exception e)
            {
                log("ERROR: " + e.Message);
                if (args[0] == "uninstall") MessageBox.Show(e.Message, "DevYar");
                return 1;
            }
        }

        static string ShortcutTarget(string link)
        {
            var shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            var shortcut = shell.GetType().InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, shell, new object[] { link });
            return (string)shortcut.GetType().InvokeMember("TargetPath", System.Reflection.BindingFlags.GetProperty, null, shortcut, null);
        }

        /// <summary>Removes the program after asking; projects, databases and backups stay.</summary>
        static int Remove(string root, Action<string> log)
        {
            var question = "Remove DevYar from " + root + "?\n\nYour projects, databases and backups stay where they are.";
            if (MessageBox.Show(question, "DevYar", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return 0;

            foreach (var other in System.Diagnostics.Process.GetProcessesByName("DevYar"))
                if (other.Id != System.Diagnostics.Process.GetCurrentProcess().Id)
                {
                    try { if (App.IsUnder(other.MainModule.FileName, root)) { other.Kill(); other.WaitForExit(5000); } }
                    catch (Exception) { } // another installation, or already gone
                }

            var app = new App(root, log);
            app.Stop(); // throws, and nothing is removed, when MySQL does not stop
            foreach (var service in new[] { "mailpit", "redis" })
                if (app.ServiceRunning(service)) app.SetService(service, false);

            var exe = Path.Combine(root, "DevYar.exe");
            // another copy of DevYar may own these: only remove what points here
            if (Uninstall.Owns(Startup.Command(), root)) Startup.Set(false, exe);
            foreach (var place in new[] { Environment.SpecialFolder.Programs, Environment.SpecialFolder.DesktopDirectory })
            {
                var link = Path.Combine(Environment.GetFolderPath(place), "DevYar.lnk");
                if (File.Exists(link) && Uninstall.Owns(ShortcutTarget(link), root)) File.Delete(link);
            }
            const string key = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\DevYar";
            string location;
            using (var entry = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(key))
                location = entry == null ? null : entry.GetValue("InstallLocation") as string;
            if (Uninstall.Owns(location, root)) Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(key, false);
            if (File.Exists(Path.Combine(root, "ssl", "ca.crt"))) Certificates.Untrust(Path.Combine(root, "ssl"));
            foreach (var folder in Uninstall.Folders(app.Settings)) Directory.Delete(folder, true);

            MessageBox.Show("DevYar is removed. What is left in " + root + " is yours.", "DevYar");
            // the running program cannot delete itself; a hidden command does it a moment later
            var cleanup = "/c ping 127.0.0.1 -n 4 >nul & del \"" + exe + "\"";
            System.Diagnostics.Process.Start(Tools.Hidden(Path.Combine(Environment.SystemDirectory, "cmd.exe"), cleanup, null));
            return 0;
        }
    }
}
