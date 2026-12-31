using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

[assembly: AssemblyTitle("DevYar Setup")]

namespace DevYar
{
    /// <summary>Installs DevYar for the current user; no administrator rights needed.</summary>
    static class Setup
    {
        private static TextBox folder;
        private static CheckBox desktop, autostart;
        private static Button install, browse;
        private static ProgressBar progress;
        private static TextBlock status;
        private static Window window;

        [STAThread]
        static void Main(string[] args)
        {
            // DevYar-Setup.exe /silent [folder]: used by scripts and tests, no shortcuts, nothing is started.
            if (args.Length > 0 && args[0] == "/silent")
            {
                Environment.ExitCode = Silent(args.Length > 1 ? args[1] : DefaultFolder);
                return;
            }
            new Application().Run(Build());
        }

        private static string DefaultFolder { get { return Path.Combine(Path.GetPathRoot(Environment.SystemDirectory), "DevYar"); } }

        private static int Silent(string target)
        {
            try
            {
                Check(target);
                Extract(target, percent => { });
                WriteSettings(target);
                return 0;
            }
            catch (Exception e)
            {
                Console.Error.WriteLine(e.Message);
                return 1;
            }
        }

        private static Window Build()
        {
            var back = Brush("#0E0F14");
            var panel = new StackPanel { Margin = new Thickness(28) };
            window = new Window
            {
                Title = "DevYar Setup", Width = 520, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.CanMinimize,
                WindowStartupLocation = WindowStartupLocation.CenterScreen, Background = back, Foreground = Brush("#F3F4F8"),
                FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"), FontSize = 13, Content = panel
            };

            panel.Children.Add(new TextBlock { Text = "DevYar", FontSize = 24, FontWeight = FontWeights.SemiBold });
            panel.Children.Add(new TextBlock { Text = "Apache, PHP, MySQL and phpMyAdmin, ready to use.", Foreground = Brush("#9A9DAF"), Margin = new Thickness(0, 2, 0, 20) });
            panel.Children.Add(new TextBlock { Text = "Install in", Margin = new Thickness(0, 0, 0, 6) });

            var row = new DockPanel();
            browse = new Button { Content = "Browse...", Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(8, 0, 0, 0) };
            browse.Click += (s, e) =>
            {
                var chosen = FolderPicker.Pick(new WindowInteropHelper(window).Handle, "Choose where to install DevYar", folder.Text);
                if (chosen != null) folder.Text = chosen.TrimEnd('\\').EndsWith("DevYar", StringComparison.OrdinalIgnoreCase) ? chosen : Path.Combine(chosen, "DevYar");
            };
            DockPanel.SetDock(browse, Dock.Right);
            row.Children.Add(browse);
            folder = new TextBox { Text = Installed() ?? DefaultFolder, Padding = new Thickness(8, 6, 8, 6), FlowDirection = FlowDirection.LeftToRight };
            row.Children.Add(folder);
            panel.Children.Add(row);

            desktop = new CheckBox { Content = "Shortcut on the desktop", IsChecked = true, Foreground = window.Foreground, Margin = new Thickness(0, 14, 0, 0) };
            autostart = new CheckBox { Content = "Start with Windows", Foreground = window.Foreground, Margin = new Thickness(0, 8, 0, 0) };
            panel.Children.Add(desktop);
            panel.Children.Add(autostart);

            progress = new ProgressBar { Height = 6, Maximum = 100, Margin = new Thickness(0, 20, 0, 0), BorderThickness = new Thickness(0), Background = Brush("#22232D"), Foreground = Brush("#7C6CFF") };
            status = new TextBlock { Foreground = Brush("#9A9DAF"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };
            install = new Button { Content = "Install", Padding = new Thickness(28, 8, 28, 8), HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0), IsDefault = true };
            install.Click += async (s, e) => await Install();
            panel.Children.Add(progress);
            panel.Children.Add(status);
            panel.Children.Add(install);

            if (!RuntimeInstalled())
                status.Text = "Note: install the latest Microsoft Visual C++ Redistributable (x64); the servers need it: https://aka.ms/vc14/vc_redist.x64.exe";
            return window;
        }

        private static async Task Install()
        {
            var target = folder.Text.Trim();
            var wantDesktop = desktop.IsChecked == true;
            var wantStartup = autostart.IsChecked == true;
            install.IsEnabled = browse.IsEnabled = false;
            try
            {
                Check(target);
                status.Text = "Copying files...";
                await Task.Run(() => Extract(target, percent => window.Dispatcher.BeginInvoke(new Action(() => progress.Value = percent))));
                WriteSettings(target);
                var exe = Path.Combine(target, "DevYar.exe");
                Shortcut(Environment.GetFolderPath(Environment.SpecialFolder.Programs), exe);
                if (wantDesktop) Shortcut(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), exe);
                if (wantStartup) Startup.Set(true, exe);
                Register(target, exe);

                status.Text = "Installed. DevYar opens and starts the servers. When Windows asks about the certificate, choose Yes.";
                Process.Start(exe);
                install.Content = "Close";
                install.IsEnabled = true;
                install.Click += (s, e) => window.Close();
            }
            catch (Exception e)
            {
                status.Text = e.Message;
                install.IsEnabled = browse.IsEnabled = true;
            }
        }

        /// <summary>Only a new, empty or earlier DevYar folder; and the earlier one must be closed.</summary>
        private static void Check(string target)
        {
            if (!Path.IsPathRooted(target) || Path.GetPathRoot(target).TrimEnd('\\') == target.TrimEnd('\\'))
                throw new InvalidOperationException("Choose a folder, for example " + DefaultFolder + ".");
            if (target.Any(c => c > 127))
                throw new InvalidOperationException("Use a folder whose path has only English characters: MySQL needs that.");
            if (!Payload.CanInstallInto(target))
                throw new InvalidOperationException("That folder is not empty. Choose an empty or new folder.");
            foreach (var process in new[] { "DevYar", "httpd", "mysqld", "mailpit", "redis-server" }.SelectMany(Process.GetProcessesByName))
            {
                string path;
                try { path = process.MainModule.FileName; }
                catch (Exception) { continue; }
                if (path.StartsWith(target.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("DevYar is running from that folder. Stop the servers and exit it, then try again.");
            }
        }

        private static void Extract(string target, Action<double> report)
        {
            var root = Path.GetFullPath(target).TrimEnd('\\') + "\\";
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip"))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Read))
            {
                double total = zip.Entries.Sum(e => e.Length), done = 0;
                var last = -1;
                foreach (var entry in zip.Entries)
                {
                    var file = Path.GetFullPath(Path.Combine(root, entry.FullName));
                    if (!file.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Unsafe path: " + entry.FullName);
                    Directory.CreateDirectory(Path.GetDirectoryName(file));
                    entry.ExtractToFile(file, true);
                    done += entry.Length;
                    var percent = (int)(done * 100 / Math.Max(total, 1));
                    if (percent != last) report(last = percent);
                }
            }
        }

        /// <summary>A first installation starts its servers by itself with the newest PHP; an existing devyar.ini is kept.</summary>
        private static void WriteSettings(string target)
        {
            var ini = Path.Combine(target, "devyar.ini");
            if (File.Exists(ini)) return;
            var php = Path.Combine(target, "bin", "php");
            var preferred = Directory.Exists(php) ? Directory.GetDirectories(php, "php-*").Select(Path.GetFileName).OrderByDescending(Packages.VersionOf).FirstOrDefault() : null;
            File.WriteAllText(ini, "autostart_servers=1\r\n" + (preferred == null ? "" : "php=" + preferred + "\r\n"));
        }

        private static void Shortcut(string where, string exe)
        {
            var shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            dynamic link = ((dynamic)shell).CreateShortcut(Path.Combine(where, "DevYar.lnk"));
            link.TargetPath = exe;
            link.WorkingDirectory = Path.GetDirectoryName(exe);
            link.Description = "DevYar";
            link.Save();
        }

        private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\DevYar";

        private static void Register(string target, string exe)
        {
            using (var key = Registry.CurrentUser.CreateSubKey(UninstallKey))
            {
                key.SetValue("DisplayName", "DevYar");
                key.SetValue("DisplayVersion", About.Version);
                key.SetValue("Publisher", About.Author);
                if (About.Url != "") key.SetValue("URLInfoAbout", About.Url);
                key.SetValue("DisplayIcon", exe);
                key.SetValue("InstallLocation", target);
                key.SetValue("UninstallString", "\"" + exe + "\" uninstall");
                key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            }
        }

        private static string Installed()
        {
            using (var key = Registry.CurrentUser.OpenSubKey(UninstallKey))
                return key == null ? null : key.GetValue("InstallLocation") as string;
        }

        private static bool RuntimeInstalled()
        {
            var runtime = Path.Combine(Environment.SystemDirectory, "vcruntime140.dll");
            if (!File.Exists(runtime) || !File.Exists(Path.Combine(Environment.SystemDirectory, "msvcp140.dll"))) return false;
            var version = FileVersionInfo.GetVersionInfo(runtime);
            return version.FileMinorPart >= 50; // Apache's VS18 build needs the 14.5x runtime
        }

        private static Brush Brush(string color) { return new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)); }
    }
}
