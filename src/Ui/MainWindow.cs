using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace DevYar
{
    /// <summary>A project tile as Main.xaml shows it.</summary>
    public class ProjectItem
    {
        public string Name { get; set; }
        public string Host { get; set; }
        public string Initial { get; set; }
        public Brush Color { get; set; }
        public string Url { get; set; }
        public string Folder { get; set; }
        public string Root { get; set; }
        public string Note { get; set; }
        public string Action { get; set; }
        public string ActionTag { get; set; }
        public Visibility RunIcon { get; set; }
        public string RunCommand { get; set; }
        public string Requires { get; set; }
    }

    /// <summary>Behaviour of the window; the look is in Main.xaml.</summary>
    public partial class MainWindow
    {
        private static readonly string[] Palette = { "#6D5DF6", "#0D9488", "#D97706", "#DB2777", "#0284C7", "#65A30D" };

        private readonly string root;
        private readonly Window window;
        private App app;
        private FileSystemWatcher watcher;
        private readonly System.Windows.Forms.NotifyIcon tray = new System.Windows.Forms.NotifyIcon();
        private readonly DispatcherTimer refresh = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        private readonly DispatcherTimer folderChanged = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        private bool busy;
        private bool exiting;
        private bool dark;
        private Action errorAction;

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

        private bool startHidden;

        public MainWindow(string root) : this(root, false) { }

        /// <summary>startHidden: only the icon next to the clock (start with Windows).</summary>
        public MainWindow(string root, bool startHidden)
        {
            this.startHidden = startHidden;
            this.root = root;
            using (var xaml = Assembly.GetExecutingAssembly().GetManifestResourceStream("DevYar.Main.xaml"))
                window = (Window)XamlReader.Load(xaml);

            var saved = Settings.Load(root).Get("theme", "");
            ApplyTheme(saved.Length > 0 ? saved == "dark" : SystemPrefersDark());
            window.Icon = BuildIcon();
            window.SourceInitialized += (s, e) => PaintTitleBar();
            window.Closing += (s, e) =>
            {
                if (exiting) return;
                e.Cancel = true;
                window.Hide();
                tray.ShowBalloonTip(2000, "DevYar", "Still running here. Right-click the icon to exit.", System.Windows.Forms.ToolTipIcon.Info);
            };

            Wire();
            BuildTray();
            refresh.Tick += (s, e) => RefreshStatus();
            folderChanged.Tick += async (s, e) => await OnFoldersChanged();
        }

        public void Run()
        {
            var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            if (!startHidden) window.Show();
            window.Dispatcher.BeginInvoke(new Action(async () => await Initialize()));
            application.Run();
        }

        private T Find<T>(string name) where T : class { return (T)window.FindName(name); }

        // ---- wiring ----

        private void Wire()
        {
            OnClick("AllButton", async () => await Work("Please wait...", a =>
            {
                if (a.ApacheRunning && a.MysqlRunning) a.Stop();
                else { a.Sync(); a.Trust(); a.Start(); }
            }));
            OnClick("ApacheToggle", async () => await Work("Apache...", a =>
            {
                if (a.ApacheRunning) a.StopApache(); else { a.Sync(); a.Trust(); a.StartApache(); }
            }));
            OnClick("MysqlToggle", async () => await Work("MySQL...", a =>
            {
                if (a.MysqlRunning) a.StopMysql(); else { a.Sync(); a.StartMysql(); }
            }));
            OnClick("PhpButton", ShowInstalledPhp);
            OnClick("TerminalButton", () => OpenTerminal(app.Settings.Www, null));
            OnClick("FreeButton", FreePorts);
            foreach (var tab in new[] { "TabHome", "TabPhp", "TabServer", "TabTools" })
            {
                var name = tab;
                Find<RadioButton>(name).Checked += (s, e) => ShowPage(name);
            }
            OnClick("PmaOpen", () => Open("https://pma.localhost" + Port + "/"));
            OnClick("PmaUpdate", async () => await Work("Checking phpMyAdmin...", a => a.UpdatePma()));
            OnClick("FolderButton", () => Open(app.Settings.Www));
            OnClick("ChangeFolder", ChooseFolder);
            OnClick("ErrorAction", () =>
            {
                var action = errorAction;
                HideError();
                if (action != null) action();
            });
            OnClick("ThemeButton", ToggleTheme);
            OnClick("ErrorClose", HideError);
            OnClick("SheetClose", CloseSheet);
            OnClick("SheetMore", ShowDownloadablePhp);
            Find<Border>("Shade").MouseLeftButtonUp += (s, e) => CloseSheet();
            window.KeyDown += (s, e) => { if (e.Key == Key.Escape) CloseSheet(); };

            Find<TextBox>("Search").TextChanged += (s, e) => ShowProjects();
            Find<ItemsControl>("Projects").AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((s, e) =>
            {
                var button = e.OriginalSource as Button;
                var item = button == null ? null : button.DataContext as ProjectItem;
                if (item == null) return;
                if ((string)button.Tag == "terminal") OpenTerminal(item.Root, null);
                else if ((string)button.Tag == "run") RunProject(item);
                else Open((string)button.Tag == "folder" ? item.Folder : item.Url);
            }));
        }

        private void OnClick(string name, Action action)
        {
            Find<ButtonBase>(name).Click += (s, e) =>
            {
                if (app == null) return;
                action();
                RefreshStatus(); // a toggle shows the real state, not the click
            };
        }

        private void BuildTray()
        {
            using (var bitmap = new MemoryStream())
            {
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create((BitmapSource)BuildIcon()));
                encoder.Save(bitmap);
                bitmap.Position = 0;
                using (var image = new System.Drawing.Bitmap(bitmap))
                    tray.Icon = System.Drawing.Icon.FromHandle(image.GetHicon());
            }
            tray.Text = "DevYar";
            tray.Visible = true;
            tray.DoubleClick += (s, e) => ShowWindow();
            var menu = new System.Windows.Forms.ContextMenuStrip();
            menu.Items.Add("Open DevYar", null, (s, e) => ShowWindow());
            menu.Items.Add("Start all", null, async (s, e) => await Work("Starting...", a => { a.Sync(); a.Trust(); a.Start(); }));
            menu.Items.Add("Stop all", null, async (s, e) => await Work("Stopping...", a => a.Stop()));
            menu.Items.Add("Exit (servers keep running)", null, (s, e) =>
            {
                exiting = true;
                tray.Visible = false;
                Application.Current.Shutdown();
            });
            tray.ContextMenuStrip = menu;
        }

        private void ShowWindow()
        {
            window.Show();
            window.WindowState = WindowState.Normal;
            window.Activate();
        }

        // ---- work ----

        private async Task Initialize()
        {
            try
            {
                app = await Task.Run(() => new App(root, Say));
                Watch();
                refresh.Start();
                RefreshAll();
                Say("Projects folder: " + app.Settings.Www);
            }
            catch (Exception e)
            {
                ShowError(e.Message);
                return;
            }
            // Folders added while DevYar was closed (or still starting) have to be served too.
            await OnFoldersChanged();
            if (app.Settings.Get("autostart_servers", "") == "1")
                await Work("Starting...", a => { a.Sync(); a.Trust(); a.Start(); });
        }

        /// <summary>Follows the projects folder that is set now.</summary>
        private void Watch()
        {
            if (watcher != null) watcher.Dispose();
            watcher = null;
            if (!Directory.Exists(app.Settings.Www)) return;

            watcher = new FileSystemWatcher(app.Settings.Www) { NotifyFilter = NotifyFilters.DirectoryName };
            FileSystemEventHandler changed = (s, e) => window.Dispatcher.BeginInvoke(new Action(() => { folderChanged.Stop(); folderChanged.Start(); }));
            watcher.Created += changed;
            watcher.Deleted += changed;
            watcher.Renamed += (s, e) => changed(s, e);
            watcher.EnableRaisingEvents = true;
        }

        private async void ChooseFolder()
        {
            var folder = FolderPicker.Pick(new WindowInteropHelper(window).Handle, "Choose the folder that holds your projects", app.Settings.Www);
            if (folder == null) return;
            await Work("Reading projects...", a => a.UseWww(folder));
            Watch();
        }

        private async Task OnFoldersChanged()
        {
            if (busy) return; // the timer fires again
            folderChanged.Stop();
            await Work("Updating projects...", a => { if (a.Sync()) a.RestartApacheIfRunning(); });
        }

        /// <summary>One operation at a time, off the window thread.</summary>
        private async Task<bool> Work(string what, Action<App> action)
        {
            if (busy || app == null) return false;
            SetBusy(true);
            Say(what);
            try
            {
                await Task.Run(() => action(app));
                Say("Ready");
                return true;
            }
            catch (PortBusyException e)
            {
                Say("Port " + e.Port + " is busy.");
                ShowPortError(e, what, action);
            }
            catch (Exception e)
            {
                Say("Something went wrong.");
                ShowError(e.Message);
            }
            finally
            {
                SetBusy(false);
                RefreshAll();
            }
            return false;
        }

        /// <summary>Names the program in the way, offers to close it and then does what was asked.</summary>
        private void ShowPortError(PortBusyException error, string what, Action<App> action)
        {
            ShowError(error.Message);
            var closable = error.Owners.Where(o => o.CanClose).ToList();
            if (closable.Count == 0) return;

            var button = Find<Button>("ErrorAction");
            button.Content = "Close " + string.Join(", ", closable.Select(o => o.Name).Distinct()) + " and retry";
            button.Visibility = Visibility.Visible;
            errorAction = async () =>
            {
                if (await Work("Closing...", a => a.ClosePort(error.Port))) await Work(what, action);
            };
        }

        private void SetBusy(bool value)
        {
            busy = value;
            Find<ProgressBar>("Busy").Visibility = value ? Visibility.Visible : Visibility.Hidden;
            foreach (var name in new[] { "AllButton", "ApacheToggle", "MysqlToggle", "PhpButton", "PmaUpdate", "SheetMore", "ChangeFolder", "ErrorAction", "FreeButton" })
                Find<Control>(name).IsEnabled = !value;
            Find<StackPanel>("PageBody").IsEnabled = !value;
        }

        private void Say(string text)
        {
            window.Dispatcher.BeginInvoke(new Action(() => Find<TextBlock>("Message").Text = text.Replace("\n", " ")));
        }

        private void ShowError(string text)
        {
            Find<TextBox>("ErrorText").Text = text;
            Find<Button>("ErrorAction").Visibility = Visibility.Collapsed;
            errorAction = null;
            Find<Border>("Error").Visibility = Visibility.Visible;
        }

        private void HideError() { Find<Border>("Error").Visibility = Visibility.Collapsed; }

        private void Open(string target)
        {
            try { Process.Start(target); }
            catch (Exception e) { ShowError(e.Message); }
        }

        // ---- showing the state ----

        private string Port { get { return app.Settings.HttpsPort == 443 ? "" : ":" + app.Settings.HttpsPort; } }

        private void RefreshAll()
        {
            var php = app.Settings.Get("php", "");
            Find<TextBlock>("PhpVersion").Text = php.Length > 0 ? Packages.VersionOf(php).ToString() : "None";
            var pma = app.Settings.Get("phpmyadmin", "");
            Find<TextBlock>("PmaVersion").Text = pma.Length > 0 ? pma.Replace("phpMyAdmin-", "") : "None";
            Find<TextBlock>("ApacheNote").Text = "Ports " + app.Settings.HttpPort + " / " + app.Settings.HttpsPort;
            Find<TextBlock>("MysqlNote").Text = "Port " + app.Settings.MysqlPort;
            var path = Find<TextBlock>("WwwPath");
            path.Text = app.Settings.Www;
            path.ToolTip = app.Settings.Www;
            ShowProjects();
            RefreshStatus();
            BuildPage();
        }

        private void ShowProjects()
        {
            if (app == null) return;
            var search = Find<TextBox>("Search").Text.Trim();
            Find<TextBlock>("SearchHint").Visibility = search.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

            var items = app.Sites
                .Where(s => s.Name.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0)
                .Select(s => new ProjectItem
                {
                    Name = s.Name,
                    Host = s.Host + Port,
                    Initial = s.Name.Substring(0, 1).ToUpperInvariant(),
                    Color = Brush(Palette[s.Host.Sum(c => (int)c) % Palette.Length]),
                    Url = "https://" + s.Host + Port + "/",
                    Folder = s.DocRoot,
                    Root = System.IO.Path.Combine(app.Settings.Www, s.Name),
                    Note = s.Kind,
                    Action = s.NeedsDevServer ? "Run" : "Open",
                    ActionTag = s.NeedsDevServer ? "run" : "open",
                    RunIcon = s.RunCommand != null && !s.NeedsDevServer ? Visibility.Visible : Visibility.Collapsed,
                    RunCommand = s.RunCommand,
                    Requires = s.Requires
                }).ToList();
            Find<ItemsControl>("Projects").ItemsSource = items;
            Find<TextBlock>("Count").Text = app.Sites.Count.ToString();
            Find<StackPanel>("Empty").Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            Find<TextBlock>("EmptyText").Text = search.Length > 0 ? "No project matches." : "Put a folder in " + app.Settings.Www + " and it shows up here.";
        }

        private void RefreshStatus()
        {
            if (app == null) return;
            var apache = app.ApacheRunning;
            var mysql = app.MysqlRunning;
            Service("Apache", apache);
            Service("Mysql", mysql);
            Find<Button>("AllButton").Content = apache && mysql ? "Stop all" : "Start all";
            Find<TextBlock>("StateText").Text = apache && mysql ? "Everything is running"
                : apache || mysql ? "Partly running" : "Servers are stopped";
            Find<Ellipse>("StateDot").SetResourceReference(Shape.FillProperty, apache && mysql ? "Good" : apache || mysql ? "Warn" : "Muted");
        }

        private void Service(string name, bool running)
        {
            Find<CheckBox>(name + "Toggle").IsChecked = running;
            Find<TextBlock>(name + "State").Text = running ? "Running" : "Stopped";
        }

        // ---- projects with a server of their own ----

        /// <summary>The project's server in a window of its own; it prints the address the project answers on.</summary>
        private void RunProject(ProjectItem item)
        {
            if (item.Requires == "") // the project's own command (devyar.run): show it before it runs
                Confirm("Run " + item.Name + "?", item.RunCommand, "Run", () => OpenTerminal(item.Root, item.RunCommand));
            else if (Ready(item.Requires))
                OpenTerminal(item.Root, item.RunCommand);
        }

        private bool Ready(string tool)
        {
            if (Tooling.Available(app.Settings, tool, Environment.GetEnvironmentVariable("PATH"))) return true;
            var addon = tool == "node" || tool == "python";
            ShowError("This project needs " + tool + ". " + (addon ? "Install it on the Tools tab (Add-ons)." : "Install it on this computer, then restart DevYar."));
            return false;
        }

        // ---- PHP versions ----

        private void ShowInstalledPhp()
        {
            var current = app.Settings.Get("php", "");
            var list = OpenSheet("PHP version");
            foreach (var folder in Installed.Folders(app.Settings, "bin\\php"))
            {
                var name = folder;
                list.Children.Add(Option("PHP " + Packages.VersionOf(name), name == current ? "In use" : "", name == current,
                    async () => { CloseSheet(); await Work("Switching PHP...", a => a.UsePhp(name)); }));
            }
            Find<Button>("SheetMore").Visibility = Visibility.Visible;
        }

        private async void ShowDownloadablePhp()
        {
            List<Package> releases = null;
            CloseSheet();
            await Work("Reading the version list from php.net...", a => releases = a.AvailablePhp());
            if (releases == null) return;

            var list = OpenSheet("Download PHP");
            Find<Button>("SheetMore").Visibility = Visibility.Collapsed;
            foreach (var release in releases)
            {
                var package = release;
                var installed = Directory.Exists(System.IO.Path.Combine(root, "bin\\php", package.Folder));
                list.Children.Add(Option("PHP " + package.Version, installed ? "Installed" : "Download", installed,
                    async () => { if (installed) return; CloseSheet(); await Work("Downloading PHP " + package.Version + "...", a => a.InstallPhp(package)); }));
            }
        }

        private StackPanel OpenSheet(string title)
        {
            Find<TextBlock>("SheetTitle").Text = title;
            var list = Find<StackPanel>("SheetList");
            list.Children.Clear();
            Find<Grid>("Sheet").Visibility = Visibility.Visible;
            return list;
        }

        private void CloseSheet() { Find<Grid>("Sheet").Visibility = Visibility.Collapsed; }

        private Button Option(string text, string note, bool current, Action click)
        {
            var row = new DockPanel { Width = 336 };
            var hint = new TextBlock { Text = note, FontWeight = FontWeights.Normal };
            hint.SetResourceReference(TextBlock.ForegroundProperty, current ? "Good" : "Muted");
            DockPanel.SetDock(hint, Dock.Right);
            row.Children.Add(hint);
            row.Children.Add(new TextBlock { Text = text });
            var button = new Button { Content = row, Style = (Style)window.FindResource("Btn"), Margin = new Thickness(0, 0, 0, 8) };
            button.Click += (s, e) => click();
            return button;
        }

        // ---- theme ----

        private static bool SystemPrefersDark()
        {
            var value = Microsoft.Win32.Registry.GetValue(
                @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1);
            return value is int && (int)value == 0;
        }

        private void ApplyTheme(bool useDark)
        {
            dark = useDark;
            var names = new[] { "Bg", "Surface", "Surface2", "Line", "Text", "Muted", "Accent", "Hover", "Good", "Warn", "Bad" };
            var colors = useDark
                ? new[] { "#0E0F14", "#171820", "#22232D", "#2C2E3A", "#F3F4F8", "#9A9DAF", "#7C6CFF", "#14FFFFFF", "#2FCB8A", "#F5B544", "#F4716F" }
                : new[] { "#F4F4F8", "#FFFFFF", "#EEEEF4", "#E3E3EC", "#15161D", "#666A7A", "#5B4CF0", "#0F000000", "#12A150", "#C77700", "#D93A40" };
            for (var i = 0; i < names.Length; i++) window.Resources[names[i]] = Brush(colors[i]);
        }

        private void ToggleTheme()
        {
            ApplyTheme(!dark);
            app.Settings.Set("theme", dark ? "dark" : "light");
            app.Settings.Save();
            PaintTitleBar();
        }

        /// <summary>Makes the Windows title bar follow the theme (Windows 10 2004 and later).</summary>
        private void PaintTitleBar()
        {
            var handle = new WindowInteropHelper(window).Handle;
            var value = dark ? 1 : 0;
            if (handle != IntPtr.Zero) DwmSetWindowAttribute(handle, 20, ref value, sizeof(int));
        }

        private static Brush Brush(string color)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
            brush.Freeze();
            return brush;
        }

        private static ImageSource BuildIcon()
        {
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                var gradient = new LinearGradientBrush(Color.FromRgb(124, 108, 255), Color.FromRgb(192, 92, 245), 45);
                dc.DrawRoundedRectangle(gradient, null, new Rect(2, 2, 60, 60), 18, 18);
                var letter = new FormattedText("D", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal), 38, Brushes.White, 1.0);
                dc.DrawText(letter, new Point((64 - letter.Width) / 2, (64 - letter.Height) / 2));
            }
            var bitmap = new RenderTargetBitmap(64, 64, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            return bitmap;
        }
    }
}
