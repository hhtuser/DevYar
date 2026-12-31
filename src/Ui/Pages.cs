using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace DevYar
{
    /// <summary>The PHP, Server and Tools tabs, built from the same few pieces.</summary>
    public partial class MainWindow
    {
        private string page = "TabHome";
        private string extensionSearch = "";
        private string moduleSearch = "";

        private void ShowPage(string tab)
        {
            page = tab;
            Find<Grid>("HomePage").Visibility = tab == "TabHome" ? Visibility.Visible : Visibility.Collapsed;
            Find<ScrollViewer>("Page").Visibility = tab == "TabHome" ? Visibility.Collapsed : Visibility.Visible;
            Find<ScrollViewer>("Page").ScrollToTop();
            BuildPage();
        }

        private void BuildPage()
        {
            if (app == null || page == "TabHome") return;
            var body = Find<StackPanel>("PageBody");
            body.Children.Clear();
            try
            {
                if (page == "TabPhp") PhpPage(body);
                else if (page == "TabServer") ServerPage(body);
                else ToolsPage(body);
            }
            catch (Exception e) { ShowError(e.Message); }
        }

        // ---- PHP ----

        private void PhpPage(StackPanel body)
        {
            var current = app.Settings.Get("php", "");
            var versions = Card(body, "Version");
            var row = new WrapPanel();
            foreach (var folder in Installed.Folders(app.Settings, "bin\\php"))
            {
                var name = folder;
                var button = Button("PHP " + Packages.VersionOf(name), async () => await Work("Switching PHP...", a => a.UsePhp(name)), name == current);
                button.Margin = new Thickness(0, 0, 8, 8);
                row.Children.Add(button);
            }
            var more = Button("Download a new version", ShowDownloadablePhp, false);
            more.Margin = new Thickness(0, 0, 8, 8);
            row.Children.Add(more);
            versions.Children.Add(row);

            var settings = Card(body, "Settings (empty = the version's own value)");
            var memory = Field(settings, "Memory limit", "memory_limit, for example 512M", app.Settings.Get("php_memory_limit", ""));
            var upload = Field(settings, "Upload size", "upload_max_filesize and post_max_size", app.Settings.Get("php_upload_max", ""));
            var time = Field(settings, "Run time (seconds)", "max_execution_time", app.Settings.Get("php_max_time", ""));
            var zone = Field(settings, "Time zone", "for example Asia/Tehran", app.Settings.Get("php_timezone", ""));
            var errors = Toggle(app.Settings.Get("php_display_errors", "") == "On", "Show errors", null);
            Line(settings, "Show errors on the page", "display_errors", errors);
            Line(settings, "Your own php.ini lines", "They win over everything above",
                Button("Edit", () => Edit(UserFiles.Path_(app.Settings, "php")), false),
                Button("Apply", async () => await Work("Applying...", a => a.ApplyUserFiles()), false));
            var save = Button("Save settings", async () =>
            {
                var values = new Dictionary<string, string>
                {
                    { "php_memory_limit", memory.Text.Trim() }, { "php_upload_max", upload.Text.Trim() },
                    { "php_max_time", time.Text.Trim() }, { "php_timezone", zone.Text.Trim() },
                    { "php_display_errors", errors.IsChecked == true ? "On" : "Off" }
                };
                await Work("Saving...", a =>
                {
                    foreach (var pair in values)
                        if (a.Settings.Get(pair.Key, "") != pair.Value) a.SetPhpSetting(pair.Key, pair.Value);
                });
            }, true);
            save.HorizontalAlignment = HorizontalAlignment.Left;
            save.Margin = new Thickness(0, 10, 0, 0);
            settings.Children.Add(save);

            var extensions = Card(body, "Extensions of PHP " + Packages.VersionOf(current));
            var enabled = app.EnabledExtensions();
            var available = Php.Available(app.Settings.PhpDir);
            SearchableToggles(extensions, available, extensionSearch, v => extensionSearch = v,
                name => enabled.Contains(name),
                async (name, on) => await Work((on ? "Switching on " : "Switching off ") + name + "...", a => a.SetExtension(name, on)),
                Button("Add from file...", AddExtensionFile, false),
                Button("Get more from php.net...", ShowPecl, false));
        }

        private async void AddExtensionFile()
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "PHP extension (*.dll;*.zip)|*.dll;*.zip" };
            if (dialog.ShowDialog(window) != true) return;
            await Work("Adding the extension...", a => a.AddExtension(dialog.FileName));
        }

        private async void ShowPecl()
        {
            List<string> names = null;
            await Work("Reading the extension list from php.net...", a => names = a.PeclCatalog());
            if (names == null) return;

            var list = OpenSheet("Extensions on php.net");
            Find<Button>("SheetMore").Visibility = Visibility.Collapsed;
            var search = Input("", 376);
            list.Children.Add(search);
            var results = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
            list.Children.Add(results);
            Action fill = () =>
            {
                results.Children.Clear();
                foreach (var found in names.Where(n => n.IndexOf(search.Text.Trim(), StringComparison.OrdinalIgnoreCase) >= 0).Take(60))
                {
                    var name = found;
                    results.Children.Add(Option(name, "Download", false,
                        async () => { CloseSheet(); await Work("Downloading " + name + "...", a => a.InstallPecl(name)); }));
                }
            };
            search.TextChanged += (s, e) => fill();
            fill();
            search.Focus();
        }

        // ---- server ----

        private void ServerPage(StackPanel body)
        {
            var versions = Card(body, "Versions");
            foreach (var server in new[] { new[] { "Apache", "apache" }, new[] { "MySQL", "mysql" } })
            {
                var key = server[1];
                var buttons = Installed.Folders(app.Settings, "bin\\" + key).Select(folder =>
                {
                    var current = folder == app.Settings.Get(key, "");
                    return (FrameworkElement)Button(Packages.VersionOf(folder).ToString(), () => ChooseServer(key, folder), current);
                }).ToArray();
                Line(versions, server[0], "Add more by unpacking them into bin\\" + key, buttons);
            }

            var ports = Card(body, "Ports");
            var http = Field(ports, "HTTP", "usually 80", app.Settings.HttpPort.ToString());
            var https = Field(ports, "HTTPS", "usually 443", app.Settings.HttpsPort.ToString());
            var mysql = Field(ports, "MySQL", "usually 3306", app.Settings.MysqlPort.ToString());
            var save = Button("Save ports", async () =>
            {
                int a1, a2, a3;
                if (!int.TryParse(http.Text, out a1) || !int.TryParse(https.Text, out a2) || !int.TryParse(mysql.Text, out a3))
                {
                    ShowError("Ports are numbers.");
                    return;
                }
                await Work("Changing ports...", a => a.SetPorts(a1, a2, a3));
            }, true);
            save.HorizontalAlignment = HorizontalAlignment.Left;
            save.Margin = new Thickness(0, 10, 0, 0);
            ports.Children.Add(save);

            var files = Card(body, "Configuration");
            foreach (var item in new[] { new[] { "Apache", "apache", "etc\\httpd.conf" }, new[] { "MySQL", "mysql", "etc\\my.ini" }, new[] { "PHP", "php", "etc\\php\\php.ini" } })
            {
                var kind = item[1];
                var generated = System.IO.Path.Combine(root, item[2]);
                Line(files, item[0], "Your own lines are kept; the generated file is rewritten",
                    Button("Edit yours", () => Edit(UserFiles.Path_(app.Settings, kind)), false),
                    Button("View generated", () => Edit(generated), false));
            }
            var apply = Button("Apply and restart Apache", async () => await Work("Applying...", a => a.ApplyUserFiles()), false);
            apply.HorizontalAlignment = HorizontalAlignment.Left;
            apply.Margin = new Thickness(0, 10, 0, 0);
            files.Children.Add(apply);

            var logs = Card(body, "Logs");
            var row = new WrapPanel();
            foreach (var item in new[] { new[] { "Apache errors", "apache_error.log" }, new[] { "Apache requests", "apache_access.log" }, new[] { "PHP errors", "php_errors.log" }, new[] { "MySQL", "mysql.log" }, new[] { "DevYar", "devyar.log" } })
            {
                var file = System.IO.Path.Combine(root, "logs", item[1]);
                var button = Button(item[0], () =>
                {
                    if (File.Exists(file)) Edit(file); else ShowError("There is no " + System.IO.Path.GetFileName(file) + " yet.");
                }, false);
                button.Margin = new Thickness(0, 0, 8, 8);
                row.Children.Add(button);
            }
            logs.Children.Add(row);

            var modules = Card(body, "Apache modules");
            var on = Configs.ExtraModules(app.Settings);
            SearchableToggles(modules, Configs.AvailableModules(app.Settings.ApacheDir), moduleSearch, v => moduleSearch = v,
                name => on.Contains(name),
                async (name, value) => await Work("Changing Apache modules...", a => a.SetModule(name, value)));
        }

        private void ChooseServer(string key, string folder)
        {
            if (folder == app.Settings.Get(key, "")) return;
            Action use = async () => await Work("Switching to " + folder + "...", a => a.UseServer(key, folder));
            if (key != "mysql") { use(); return; }
            Confirm("Use " + folder + "?",
                "A newer MySQL upgrades the database files for good: the old version may not open them again. Back up your databases first.",
                "Use it", use);
        }

        // ---- tools ----

        private void ToolsPage(StackPanel body)
        {
            var project = Card(body, "New project in " + app.Settings.Www);
            var name = Input("", 260);
            name.HorizontalAlignment = HorizontalAlignment.Left;
            AutomationProperties.SetName(name, "Project name");
            project.Children.Add(name);
            var kinds = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            foreach (var kind in new[] { "Empty PHP", "Laravel", "Symfony", "WordPress", "React", "Django" })
            {
                var chosen = kind;
                var button = Button(chosen, () => NewProject(chosen, name.Text.Trim()), chosen == "Empty PHP");
                button.Margin = new Thickness(0, 0, 8, 0);
                kinds.Children.Add(button);
            }
            project.Children.Add(kinds);

            var database = Card(body, "Databases");
            var names = new StackPanel();
            database.Children.Add(names);
            var tools = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            tools.Children.Add(Button("Restore a .sql file...", RestoreDatabase, false));
            var backups = Button("Open backups", () =>
            {
                var folder = System.IO.Path.Combine(root, "backups");
                Directory.CreateDirectory(folder);
                Open(folder);
            }, false);
            backups.Margin = new Thickness(8, 0, 0, 0);
            tools.Children.Add(backups);
            database.Children.Add(tools);
            ListDatabases(names);

            var addons = Card(body, "Add-ons");
            Addon(addons, "composer", "Composer", "PHP packages, in the terminal", Installed.Folders(app.Settings, "bin").Contains("composer"));
            Addon(addons, "python", "Python", "python and pip, for Django, Flask and FastAPI", Installed.Folders(app.Settings, "bin\\python").Count > 0);
            Addon(addons, "node", "Node.js", "node and npm, in the terminal", Installed.Folders(app.Settings, "bin\\node").Count > 0);
            Service(addons, "mailpit", "Mailpit", "Catches the mail your sites send");
            Service(addons, "redis", "Redis", "Community Windows build, on 127.0.0.1:6379");

            var windows = Card(body, "Windows");
            Line(windows, "Start with Windows", "Only the icon next to the clock", Toggle(Startup.IsOn(), "Start with Windows", value =>
            {
                Startup.Set(value, System.IO.Path.Combine(root, "DevYar.exe"));
                BuildPage();
            }));
            Line(windows, "Start the servers when DevYar opens", "", Toggle(app.Settings.Get("autostart_servers", "") == "1", "Start servers", value =>
            {
                app.Settings.Set("autostart_servers", value ? "1" : "0");
                app.Settings.Save();
            }));
            var link = Button("Open phpinfo", () => Open("https://localhost" + Port + "/phpinfo.php"), false);
            Line(windows, "PHP information", "phpinfo() of the version in use", link);
            Line(windows, "Ports", "Close programs that hold the ports DevYar needs", Button("Free ports", FreePorts, false));
            var guide = System.IO.Path.Combine(root, "docs", "ADDING-VERSIONS.md");
            if (File.Exists(guide))
                Line(windows, "Guide", "How to add new PHP, MySQL and Apache versions", Button("Read the guide", () => Edit(guide), false));
            Line(windows, "DevYar " + About.Version, About.Url == "" ? "Open source, MIT license" : About.Url.Replace("https://", ""),
                About.Url == "" ? new FrameworkElement[0] : new FrameworkElement[] { Button("Project page", () => System.Diagnostics.Process.Start(About.Url), false) });
        }

        private async void NewProject(string kind, string name)
        {
            try
            {
                if (kind == "Empty PHP")
                {
                    Projects.Create(app.Settings.Www, name);
                    Say(name + " is created.");
                    Find<RadioButton>("TabHome").IsChecked = true;
                }
                else if (kind == "WordPress")
                {
                    await Work("Installing WordPress...", a => a.InstallWordPress(name));
                }
                else if (kind == "React")
                {
                    Projects.NewFolder(app.Settings.Www, name); // checks the name before it reaches the shell
                    if (Ready("node")) OpenTerminal(app.Settings.Www, "npm.cmd create vite@latest " + name + " -- --template react");
                }
                else if (kind == "Django")
                {
                    Projects.NewFolder(app.Settings.Www, name); // checks the name before it reaches the shell
                    var python = ".\\" + name + "\\.venv\\Scripts\\python.exe";
                    if (Ready("python")) OpenTerminal(app.Settings.Www, "python -m venv " + name + "\\.venv; " + python + " -m pip install django; "
                        + python + " -m django startproject config " + name + "; Set-Content -Encoding ascii " + name + "\\requirements.txt django");
                }
                else
                {
                    Projects.NewFolder(app.Settings.Www, name); // checks the name before it reaches the shell
                    if (!File.Exists(System.IO.Path.Combine(root, "bin", "composer", "composer.phar")))
                    {
                        ShowError("Install Composer first (Add-ons, below).");
                        return;
                    }
                    var package = kind == "Laravel" ? "laravel/laravel" : "symfony/skeleton";
                    OpenTerminal(app.Settings.Www, "composer create-project " + package + " " + name);
                }
            }
            catch (Exception e) { ShowError(e.Message); }
        }

        private void OpenTerminal(string folder, string command)
        {
            try { Process.Start(Terminal.Info(app.Settings, folder, command)); }
            catch (Exception e) { ShowError(e.Message); }
        }

        private async void ListDatabases(StackPanel into)
        {
            if (!app.MysqlRunning)
            {
                into.Children.Add(Muted("Start MySQL to see and back up the databases."));
                return;
            }
            List<string> names = null;
            var settings = app.Settings;
            try { names = await Task.Run(() => Database.List(settings)); }
            catch (Exception e) { into.Children.Add(Muted(e.Message)); return; }

            if (names.Count == 0) into.Children.Add(Muted("No databases yet."));
            foreach (var database in names)
            {
                var name = database;
                Line(into, name, "", Button("Back up", async () =>
                {
                    string file = null;
                    await Work("Backing up " + name + "...", a => file = Database.Backup(a.Settings, name));
                    if (file != null) Say("Saved " + file);
                }, false));
            }
        }

        private void RestoreDatabase()
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "SQL file (*.sql)|*.sql" };
            if (dialog.ShowDialog(window) != true) return;
            Confirm("Restore " + System.IO.Path.GetFileName(dialog.FileName) + "?",
                "Databases named in the file are overwritten with its content. This cannot be undone.",
                "Restore", async () => await Work("Restoring...", a => Database.Restore(a.Settings, dialog.FileName)));
        }

        private async void FreePorts()
        {
            List<KeyValuePair<int, PortOwner>> blocked = null;
            await Work("Checking the ports...", a => blocked = a.BlockedPorts());
            if (blocked == null) return;
            if (blocked.Count == 0)
            {
                Say("All the ports DevYar needs are free.");
                return;
            }
            var text = string.Join("\n", blocked.Select(b => "Port " + b.Key + ":  " + b.Value).Distinct());
            Confirm("Close these programs?", text + "\n\nWork they have not saved is lost. A database server is only asked to shut down.",
                "Close them", async () => await Work("Freeing ports...", a => a.FreePorts()));
        }

        private void Addon(StackPanel card, string key, string title, string note, bool installed)
        {
            var button = Button(installed ? "Update" : "Install", async () => await Work("Installing " + title + "...", a => a.InstallAddon(key)), !installed);
            if (installed && key != "composer") button.IsEnabled = false; // a newer version installs next to it from the command line
            Line(card, title, note + (installed ? " (installed)" : ""), button);
        }

        private void Service(StackPanel card, string key, string title, string note)
        {
            if (app.ServiceExe(key) == null)
            {
                Line(card, title, note, Button("Install", async () => await Work("Installing " + title + "...", a => a.InstallAddon(key)), true));
                return;
            }
            var controls = new List<FrameworkElement>();
            if (key == "mailpit") controls.Add(Button("Inbox", () => Open("http://127.0.0.1:8025/"), false));
            controls.Add(Toggle(app.ServiceRunning(key), title,
                async value => await Work(title + "...", a => a.SetService(key, value))));
            Line(card, title, note, controls.ToArray());
        }

        // ---- pieces ----

        private void Edit(string file)
        {
            try { Process.Start(System.IO.Path.Combine(Environment.SystemDirectory, "notepad.exe"), "\"" + file + "\""); }
            catch (Exception e) { ShowError(e.Message); }
        }

        private StackPanel Card(StackPanel body, string title)
        {
            var content = new StackPanel();
            content.Children.Add(new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 10), TextTrimming = TextTrimming.CharacterEllipsis });
            body.Children.Add(new Border { Style = (Style)window.FindResource("Card"), Child = content, Margin = new Thickness(0, 0, 0, 12) });
            return content;
        }

        private TextBlock Muted(string text)
        {
            var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
            block.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            return block;
        }

        private void Line(StackPanel card, string title, string note, params FrameworkElement[] controls)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var right = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var control in controls)
            {
                control.Margin = new Thickness(8, 0, 0, 0);
                control.VerticalAlignment = VerticalAlignment.Center;
                right.Children.Add(control);
            }
            DockPanel.SetDock(right, Dock.Right);
            row.Children.Add(right);
            var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            left.Children.Add(new TextBlock { Text = title, TextTrimming = TextTrimming.CharacterEllipsis });
            if (note.Length > 0)
            {
                var small = Muted(note);
                small.FontSize = 12;
                left.Children.Add(small);
            }
            row.Children.Add(left);
            card.Children.Add(row);
        }

        private Button Button(string text, Action click, bool primary)
        {
            var button = new Button { Content = text, Style = (Style)window.FindResource(primary ? "Primary" : "Btn"), Padding = new Thickness(14, 6, 14, 6) };
            button.Click += (s, e) => click();
            return button;
        }

        private TextBox Input(string value, double width)
        {
            return new TextBox { Text = value, Width = width, Style = (Style)window.FindResource("Input") };
        }

        private TextBox Field(StackPanel card, string title, string note, string value)
        {
            var box = Input(value, 160);
            AutomationProperties.SetName(box, title);
            Line(card, title, note, box);
            return box;
        }

        private CheckBox Toggle(bool isOn, string name, Action<bool> changed)
        {
            var box = new CheckBox { IsChecked = isOn, Style = (Style)window.FindResource("Toggle") };
            AutomationProperties.SetName(box, name);
            if (changed != null) box.Click += (s, e) => changed(box.IsChecked == true);
            return box;
        }

        private void SearchableToggles(StackPanel card, List<string> names, string search, Action<string> remember,
            Func<string, bool> isOn, Action<string, bool> changed, params Button[] actions)
        {
            var top = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            foreach (var action in actions)
            {
                DockPanel.SetDock(action, Dock.Right);
                action.Margin = new Thickness(8, 0, 0, 0);
                top.Children.Add(action);
            }
            var box = Input(search, 240);
            box.HorizontalAlignment = HorizontalAlignment.Left;
            box.ToolTip = "Search";
            AutomationProperties.SetName(box, "Search");
            top.Children.Add(box);
            card.Children.Add(top);

            var grid = new UniformGrid { Columns = 3 };
            card.Children.Add(grid);
            Action fill = () =>
            {
                grid.Children.Clear();
                foreach (var found in names.Where(n => n.IndexOf(box.Text.Trim(), StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    var name = found;
                    var cell = new DockPanel { Margin = new Thickness(0, 0, 18, 8) };
                    var toggle = Toggle(isOn(name), name, value => changed(name, value));
                    DockPanel.SetDock(toggle, Dock.Right);
                    cell.Children.Add(toggle);
                    cell.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
                    grid.Children.Add(cell);
                }
            };
            box.TextChanged += (s, e) => { remember(box.Text); fill(); };
            fill();
        }

        private void Confirm(string title, string text, string yes, Action action)
        {
            var list = OpenSheet(title);
            Find<Button>("SheetMore").Visibility = Visibility.Collapsed;
            var body = Muted(text);
            body.Width = 370;
            list.Children.Add(body);
            var ok = Button(yes, () => { CloseSheet(); action(); }, true);
            ok.Margin = new Thickness(0, 16, 0, 0);
            list.Children.Add(ok);
        }
    }
}
