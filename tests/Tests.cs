// Tests for DevYar core. Build and run with: build.bat test
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;

namespace DevYar
{
    static class Tests
    {
        static string temp;

        static int Main(string[] args)
        {
            int failed = 0, passed = 0;
            foreach (var test in typeof(Tests).GetMethods(BindingFlags.NonPublic | BindingFlags.Static)
                .Where(m => m.Name.StartsWith("Test")))
            {
                temp = Path.Combine(Path.GetTempPath(), "devyar-test-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(temp);
                try { test.Invoke(null, null); passed++; }
                catch (TargetInvocationException e)
                {
                    failed++;
                    Console.WriteLine("FAIL " + test.Name + ": " + e.InnerException.Message);
                }
                finally { Directory.Delete(temp, true); }
            }
            Console.WriteLine(passed + " passed, " + failed + " failed");
            return failed == 0 ? 0 : 1;
        }

        static void True(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }

        static void Equal(object expected, object actual)
        {
            True(Equals(expected, actual), "expected <" + expected + "> got <" + actual + ">");
        }

        static void Throws(Action action, string message)
        {
            try { action(); }
            catch (Exception) { return; }
            throw new Exception(message);
        }

        static string Dir(params string[] parts)
        {
            var path = Path.Combine(temp, Path.Combine(parts));
            Directory.CreateDirectory(path);
            return path;
        }

        // ---- settings ----

        static void TestSettingsDefaultsAreRelativeToRoot()
        {
            var s = Settings.Load(temp);
            Equal(Path.Combine(temp, "www"), s.Www);
            Equal(443, s.HttpsPort);
        }

        static void TestSettingsRoundTripKeepsPathsPortable()
        {
            var s = Settings.Load(temp);
            s.Set("php", "php-8.4.26");
            s.Set("mysql_data", Path.Combine(temp, "data", "mysql"));
            s.Save();
            var text = File.ReadAllText(Path.Combine(temp, "devyar.ini"));
            True(!text.Contains(temp), "paths inside the root must be stored relative");
            var again = Settings.Load(temp);
            Equal(Path.Combine(temp, "bin", "php", "php-8.4.26"), again.PhpDir);
            Equal(Path.Combine(temp, "data", "mysql"), again.MysqlData);
        }

        // ---- sites ----

        static void TestEveryFolderBecomesALocalhostSite()
        {
            Dir("www", "MyShop", "public");
            Dir("www", "My Shop_2");
            Dir("www", ".hidden");
            Dir("www", "pma");
            var sites = Sites.Scan(Path.Combine(temp, "www"));
            Equal("my-shop-2.localhost,myshop.localhost", string.Join(",", sites.Select(x => x.Host)));
            True(sites[1].DocRoot.EndsWith("public"), "public/ is the document root when present");
            True(sites[0].DocRoot.EndsWith("My Shop_2"), "otherwise the folder itself");
        }

        static void TestMissingWwwFolderGivesNoSites()
        {
            Equal(0, Sites.Scan(Path.Combine(temp, "nope")).Count);
        }

        // ---- ports ----

        static void TestNetstatGivesTheProcessesListeningOnAPort()
        {
            var netstat = "  TCP    0.0.0.0:80      0.0.0.0:0       LISTENING    2916\r\n"
                + "  TCP    [::]:80         [::]:0          ABH\u00d6REN      2916\r\n"
                + "  TCP    127.0.0.1:80    0.0.0.0:0       LISTENING    77\r\n"
                + "  TCP    127.0.0.1:8080  0.0.0.0:0       LISTENING    11\r\n"
                + "  TCP    127.0.0.1:80    127.0.0.1:5000  ESTABLISHED  99\r\n"
                + "  UDP    0.0.0.0:80      *:*                          55\r\n";
            Equal("2916,77", string.Join(",", Ports.Listeners(netstat, 80)));
        }

        static void TestThePortMessageNamesTheProgram()
        {
            var e = new PortBusyException(80, new List<PortOwner> { new PortOwner(2916, "httpd") });
            True(e.Message.Contains("Port 80") && e.Message.Contains("httpd (PID 2916)"), e.Message);
        }

        static void TestWindowsItselfCannotBeClosed()
        {
            var windows = new PortOwner(4, "System");
            True(!windows.CanClose, "PID 4 is Windows (IIS, http.sys)");
            True(windows.ToString().Contains("Windows"), windows.ToString());
        }

        static int FreePort()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            return port;
        }

        static void TestOwnersFindsARealListener()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            try
            {
                var owners = Ports.Owners(((IPEndPoint)listener.LocalEndpoint).Port);
                True(owners.Any(o => o.Pid == Process.GetCurrentProcess().Id), "this process holds the port");
            }
            finally { listener.Stop(); }
        }

        static void TestClosingEndsTheProgramThatHoldsThePort()
        {
            var port = FreePort();
            var child = Process.Start(Tools.Hidden("powershell.exe",
                "-NoProfile -Command \"$l = New-Object Net.Sockets.TcpListener([Net.IPAddress]::Loopback, " + port + "); $l.Start(); Start-Sleep 60\"", null));
            try
            {
                for (var i = 0; i < 80 && Ports.Owners(port).Count == 0; i++) Thread.Sleep(250);
                var owner = Ports.Owners(port).Single();
                Equal(child.Id, owner.Pid);
                Ports.Close(owner, port, null);
                True(child.WaitForExit(5000), "the program is still running");
                Equal(0, Ports.Owners(port).Count);
            }
            finally { if (!child.HasExited) child.Kill(); }
        }

        static void TestADatabaseServerIsNeverKilled()
        {
            // without mysqladmin there is no clean way to stop it, so nothing happens to the process
            Throws(() => Ports.Close(new PortOwner(Process.GetCurrentProcess().Id, "mysqld"), 3306, null), "must not be killed");
        }

        // ---- the projects folder ----

        static void TestHiddenAndSystemFoldersAreNotSites()
        {
            Dir("www", "shop");
            File.SetAttributes(Dir("www", "secret"), FileAttributes.Directory | FileAttributes.Hidden);
            File.SetAttributes(Dir("www", "recycle"), FileAttributes.Directory | FileAttributes.System);
            Equal("shop.localhost", string.Join(",", Sites.Scan(Path.Combine(temp, "www")).Select(x => x.Host)));
        }

        static void TestAMissingProjectsFolderDoesNotStopTheProgram()
        {
            var drive = "QRSTUVWXYZ".First(c => !Directory.Exists(c + ":\\"));
            File.WriteAllText(Path.Combine(temp, "devyar.ini"), "www=" + drive + ":\\gone");
            Equal(0, new App(temp, text => { }).Sites.Count);
        }

        static void TestAFolderThatCannotBeServedKeepsTheOldOne()
        {
            var app = new App(temp, text => { });
            var other = Dir("other");
            Throws(() => app.UseWww(Path.Combine(temp, "nope")), "a folder that does not exist");
            // no Apache in this root, so serving the new folder fails
            Throws(() => app.UseWww(other), "cannot be served");
            Equal(Path.Combine(temp, "www"), app.Settings.Www);
            Equal(Path.Combine(temp, "www"), Settings.Load(temp).Www);
        }

        // ---- php extensions and settings ----

        static string PhpWith(params string[] extensions)
        {
            var dir = Dir("bin", "php", "php-8.4.0-Win32-vs17-x64");
            Dir("bin", "php", "php-8.4.0-Win32-vs17-x64", "ext");
            foreach (var name in extensions) File.WriteAllText(Path.Combine(dir, "ext", "php_" + name + ".dll"), "");
            return dir;
        }

        static void TestEveryExtensionDllCanBeListed()
        {
            Equal("curl,redis,xdebug", string.Join(",", Php.Available(PhpWith("redis", "curl", "xdebug"))));
        }

        static void TestEnabledExtensionsComeFromTheVersionsOwnIni()
        {
            var dir = PhpWith("curl", "exif", "opcache", "zip");
            var ini = "extension=curl\n;extension=zip\nextension=php_exif.dll ; note\nzend_extension=opcache\n";
            Equal("curl,exif,opcache", string.Join(",", Php.Enabled(ini, dir)));
        }

        static void TestAChosenExtensionListReplacesTheIniLines()
        {
            var dir = PhpWith("curl", "zip", "xdebug");
            var s = Settings.Load(temp);
            s.Set("ext.php-8.4.0-Win32-vs17-x64", "zip,xdebug");
            var ini = Configs.PhpIni("extension=curl\n", s, dir);
            True(!Regex.IsMatch(ini, @"(?m)^extension=curl"), "curl was switched off");
            True(Regex.IsMatch(ini, @"(?m)^extension=zip"), "zip is on");
            True(Regex.IsMatch(ini, @"(?m)^zend_extension=xdebug"), "xdebug is a zend extension");
        }

        static void TestSwitchingEveryExtensionOffStaysOff()
        {
            var dir = PhpWith("curl");
            var s = Settings.Load(temp);
            s.Set("ext.php-8.4.0-Win32-vs17-x64", Php.Join(new List<string>()));
            True(!Regex.IsMatch(Configs.PhpIni("extension=curl\n", s, dir), @"(?m)^extension="), "nothing is loaded");
        }

        static void TestQuickSettingsAndTheUsersOwnIniComeLast()
        {
            var s = Settings.Load(temp);
            s.Set("php_memory_limit", "1G");
            Dir("etc");
            File.WriteAllText(Path.Combine(temp, "etc", "php.user.ini"), "date.timezone=Asia/Tehran\n");
            var ini = Configs.PhpIni("memory_limit=128M\nextension=curl\n", s, PhpWith("curl"));
            True(ini.IndexOf("memory_limit=1G") > ini.IndexOf("memory_limit=128M"), "the chosen value wins");
            True(ini.IndexOf("date.timezone=Asia/Tehran") > ini.IndexOf("memory_limit=1G"), "the user's file wins over everything");
        }

        static void TestSettingValuesCannotSmuggleIniLines()
        {
            True(Php.ValidSetting("php_memory_limit", "512M"), "a size");
            True(!Php.ValidSetting("php_memory_limit", "1G\nextension=evil"), "a second line");
            True(Php.ValidSetting("php_timezone", "Asia/Tehran"), "a zone");
            True(!Php.ValidSetting("php_timezone", "x\"y"), "a quote");
            True(!Php.ValidSetting("anything_else", "1"), "an unknown key");
        }

        static void TestAnExtensionThatDoesNotLoadIsSwitchedOffAgain()
        {
            var php = Environment.GetEnvironmentVariable("DEVYAR_PHP");
            var output = "PHP Warning:  PHP Startup: Unable to load dynamic library 'broken' (tried: x) in Unknown on line 0";
            True(Php.LoadError(output, "broken") != null, "the warning names it");
            True(Php.LoadError(output, "curl") == null, "another extension is fine");
            True(Php.LoadError("Failed loading Zend extension 'xdebug' (tried: y)", "xdebug") != null, "zend extensions");
        }

        // ---- apache ----

        static void TestExtraApacheModulesAndTheUsersConfAreLoaded()
        {
            var s = Sample();
            s.Set("apache_modules", "proxy,expires");
            var conf = Configs.Httpd(s, new List<Site>(), Path.Combine(temp, "pma"), Path.Combine(temp, "dash"));
            True(conf.Contains("LoadModule proxy_module modules/mod_proxy.so"), "chosen module");
            True(conf.Contains("LoadModule expires_module modules/mod_expires.so"), "chosen module");
            True(conf.Contains("IncludeOptional \"" + Configs.Slashes(temp) + "/etc/httpd.user.conf\""), "the user's own directives");
        }

        // ---- tools ----

        static void TestTerminalPutsTheChosenVersionsFirst()
        {
            var s = Sample();
            var info = Terminal.Info(s, temp, null);
            var path = info.EnvironmentVariables["PATH"];
            True(path.StartsWith(s.PhpDir + ";" + Path.Combine(s.MysqlDir, "bin") + ";"), path);
            Equal(Path.Combine(temp, "etc", "php"), info.EnvironmentVariables["PHPRC"]);
            Equal(temp, info.WorkingDirectory);
        }

        static void TestANewProjectIsAFolderWithAStartPage()
        {
            var www = Dir("www");
            Projects.Create(www, "my-shop");
            True(File.Exists(Path.Combine(www, "my-shop", "index.php")), "start page");
            Throws(() => Projects.Create(www, "my-shop"), "it exists");
            Throws(() => Projects.Create(www, "..\\outside"), "a name, not a path");
            Throws(() => Projects.Create(www, "a b; rm"), "letters, digits, dot, dash");
        }

        static void TestDatabaseNamesAreChecked()
        {
            True(Database.ValidName("my_shop_test-1"), "usual names");
            True(!Database.ValidName("x\" --all-databases"), "no quotes or spaces");
        }

        static void TestOurOwnServersAreNotPortBlockers()
        {
            True(App.IsUnder(Path.Combine(temp, "bin", "apache", "httpd.exe"), temp), "ours");
            True(!App.IsUnder(temp + "-other\\httpd.exe", temp), "a neighbour folder");
            True(!App.IsUnder(null, temp), "unreadable path: not ours");
        }

        // ---- downloads ----

        static void TestGitHubAssetsNeedAChecksum()
        {
            var json = "{\"tag_name\":\"v1.2.3\",\"assets\":[{\"name\":\"mailpit-windows-amd64.zip\",\"browser_download_url\":\"https://github.com/x/y.zip\",\"digest\":\"sha256:ab12\"}]}";
            var package = Addons.GitHubAsset(json, "^mailpit-windows-amd64\\.zip$", "mailpit");
            Equal("ab12", package.Sha256);
            Equal("mailpit-1.2.3", package.Folder);
            Throws(() => Addons.GitHubAsset(json.Replace("sha256:ab12", ""), "windows", "mailpit"), "no checksum, no install");
        }

        static void TestNodeTakesTheNewestLongTermVersion()
        {
            var index = "[{\"version\":\"v25.1.0\",\"lts\":false},{\"version\":\"v24.2.0\",\"lts\":\"Krypton\"},{\"version\":\"v22.9.0\",\"lts\":\"Jod\"}]";
            Equal("v24.2.0", Addons.NodeVersion(index));
            Equal("ff00", Addons.Checksum("aa  node-v24.2.0-linux.tar.gz\nff00  node-v24.2.0-win-x64.zip\n", "node-v24.2.0-win-x64.zip"));
        }

        static void TestPeclListingsAreRead()
        {
            var top = "<a href=\"/~windows/pecl/\">Parent</a><a href=\"apcu/\">apcu/</a><a href=\"redis/\">redis/</a><a href=\"x.zip\">x</a>";
            Equal("apcu,redis", string.Join(",", Addons.PeclNames(top)));
            var versions = "<a href=\"5.3.7/\">5.3.7/</a><a href=\"6.4.0/\">6.4.0/</a><a href=\"6.4.0RC1/\">rc</a><a href=\"10.0.0/\">ten</a><a href=\"logs/\">logs</a>";
            Equal("10.0.0,6.4.0,5.3.7,6.4.0RC1", string.Join(",", Addons.PeclVersions(versions)));
            var files = "<a href=\"php_redis-6.4.0-8.4-nts-vs17-x64.zip\">a</a><a href=\"php_redis-6.4.0-8.4-ts-vs17-x64.zip\">b</a>";
            Equal("php_redis-6.4.0-8.4-ts-vs17-x64.zip", Addons.PeclFile(files, "redis", "php-8.4.26-Win32-vs17-x64"));
            True(Addons.PeclFile(files, "redis", "php-8.3.1-Win32-vs16-x64") == null, "no build for this PHP");
        }

        static void TestAnExtensionZipGivesItsDllToExtAndItsLibrariesToPhp()
        {
            var php = PhpWith();
            var work = Dir("zip-source");
            File.WriteAllText(Path.Combine(work, "php_demo.dll"), "a");
            File.WriteAllText(Path.Combine(work, "libdemo.dll"), "b");
            File.WriteAllText(Path.Combine(work, "README.md"), "c");
            var zip = Path.Combine(temp, "demo.zip");
            ZipFile.CreateFromDirectory(work, zip);
            Equal("demo", string.Join(",", Addons.AddExtension(zip, php, Path.Combine(temp, "tmp"))));
            True(File.Exists(Path.Combine(php, "ext", "php_demo.dll")), "extension");
            True(File.Exists(Path.Combine(php, "libdemo.dll")), "its library");
            True(!File.Exists(Path.Combine(php, "README.md")), "nothing else");
        }

        // ---- the installer ----

        static void TestNothingPersonalGoesIntoTheInstaller()
        {
            foreach (var shared in new[] { "DevYar.exe", "README.md", "etc\\cacert.pem", "bin\\php\\php-8.4\\php.exe",
                "apps\\phpmyadmin\\x\\index.php", "bin\\mysql\\m\\bin\\mysqld.exe" })
                True(Payload.Shareable(shared), shared + " belongs to the program");
            foreach (var personal in new[] { "devyar.ini", "ssl\\ca.key", "data\\mysql\\x.ibd", "www\\a\\index.php", "logs\\a.log",
                "backups\\db.sql", "etc\\my.base.ini", "etc\\php.user.ini", "bin\\php\\php-8.4\\php.ini",
                "apps\\phpmyadmin\\x\\config.inc.php", "bin\\apache\\a\\logs\\access.log", "bin\\apache\\a\\conf\\ssl\\server.key",
                "bin\\mysql\\m\\data\\ibdata1" })
                True(!Payload.Shareable(personal), personal + " must stay on this computer");
        }

        static void TestDeveloperFilesOfMysqlStayOut()
        {
            foreach (var needed in new[] { "bin\\mysql\\m\\bin\\mysqld.exe", "bin\\mysql\\m\\lib\\plugin\\auth.dll", "bin\\mysql\\m\\share\\english\\errmsg.sys", "bin\\mysql\\m\\LICENSE" })
                True(Payload.Shareable(needed), needed + " is needed");
            foreach (var extra in new[] { "bin\\mysql\\m\\bin\\mysqld.pdb", "bin\\mysql\\m\\lib\\debug\\mysqld.lib", "bin\\mysql\\m\\lib\\plugin\\debug\\auth.dll",
                "bin\\mysql\\m\\include\\mysql.h", "bin\\mysql\\m\\mysql-test\\t\\a.test", "bin\\mysql\\m\\lib\\mysqlclient.lib",
                "bin\\mysql\\m\\bin\\libprotobuf-debug.dll", "bin\\mysql\\m\\lib\\mecab\\dic\\ipadic_sjis\\sys.dic" })
                True(!Payload.Shareable(extra), extra + " is only for developers of MySQL clients");
        }

        static void TestTheInstallerTakesTheNewestOfEachWantedPhp()
        {
            foreach (var name in new[] { "php-8.2.36", "php-8.4.26", "php-8.4.29", "php-8.6.1" }) Dir("bin", "php", name);
            Dir("bin", "apache", "httpd-2.4.66");
            var chosen = Payload.Components(Settings.Load(temp), new[] { "8.4", "8.6" });
            Equal("bin\\apache\\httpd-2.4.66,bin\\php\\php-8.4.29,bin\\php\\php-8.6.1", string.Join(",", chosen));
            Throws(() => Payload.Components(Settings.Load(temp), new[] { "8.5" }), "a version that is not there");
        }

        static void TestUninstallKeepsProjectsAndDatabases()
        {
            foreach (var name in new[] { "bin", "apps", "etc", "data", "www", "backups" }) Dir(name);
            var s = Settings.Load(temp);
            s.Set("www", Path.Combine(temp, "apps", "projects"));
            var names = string.Join(",", Uninstall.Folders(s).Select(Path.GetFileName));
            Equal("bin,etc", names);
        }

        static void TestUninstallOnlyTouchesItsOwnShortcutsAndEntries()
        {
            True(Uninstall.Owns("\"C:\\DevYar\\DevYar.exe\" tray", "C:\\DevYar"), "its own start entry");
            True(Uninstall.Owns("c:\\devyar\\DevYar.exe", "C:\\DevYar\\"), "letter case does not matter");
            True(Uninstall.Owns("C:\\DevYar", "C:\\DevYar"), "its own install location");
            True(!Uninstall.Owns("C:\\DevYar-other\\DevYar.exe", "C:\\DevYar"), "a neighbour folder");
            True(!Uninstall.Owns(null, "C:\\DevYar"), "nothing there");
        }

        // ---- kinds of projects ----

        static void Write(string relative, string text)
        {
            var file = Path.Combine(temp, "www", relative);
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllText(file, text);
        }

        static Site Only()
        {
            return Sites.Scan(Path.Combine(temp, "www")).Single();
        }

        static void TestALaravelProjectIsRecognised()
        {
            Write("shop\\artisan", "");
            Write("shop\\public\\index.php", "");
            Write("shop\\public\\.htaccess", "");
            Write("shop\\package.json", "{\"scripts\":{\"dev\":\"vite\"}}");
            var site = Only();
            Equal("Laravel", site.Kind);
            True(site.DocRoot.EndsWith("public"), "public/ is served");
            Equal(null, site.Fallback); // its own .htaccess does the routing
            True(site.RunCommand.EndsWith("npm.cmd run dev"), "its assets can be built");
            Equal("node", site.Requires);
            True(!site.NeedsDevServer, "PHP serves it without Node");
        }

        static void TestSymfonyWithoutHtaccessStillRoutes()
        {
            Write("api\\bin\\console", "");
            Write("api\\composer.json", "{\"require\":{\"symfony/framework-bundle\":\"^7\"}}");
            Write("api\\public\\index.php", "");
            var site = Only();
            Equal("Symfony", site.Kind);
            Equal("/index.php", site.Fallback);
        }

        static void TestAReactProjectRunsItsDevServer()
        {
            Write("app\\package.json", "{\"scripts\":{\"start\":\"react-scripts start\"},\"dependencies\":{\"react\":\"^19\"}}");
            Write("app\\public\\index.html", "<div id=root></div>"); // a template, not a site
            var site = Only();
            Equal("React", site.Kind);
            True(site.RunCommand.EndsWith("npm.cmd run start"), "its own start script");
            True(site.NeedsDevServer, "nothing to serve until it runs or is built");
            True(site.DocRoot.EndsWith("app"), "the template folder is not the site");
        }

        static void TestABuiltReactProjectIsServedByApache()
        {
            Write("app\\package.json", "{\"scripts\":{\"dev\":\"vite\"},\"dependencies\":{\"react\":\"^19\"}}");
            Write("app\\dist\\index.html", "built");
            var site = Only();
            True(site.DocRoot.EndsWith("dist"), "the build is served");
            Equal("/index.html", site.Fallback);
            True(!site.NeedsDevServer, "Open shows the build");
        }

        static void TestABrokenPackageFileDoesNoHarm()
        {
            Write("x\\package.json", "{ not json");
            var site = Only();
            Equal("Node.js", site.Kind);
            Equal(null, site.RunCommand);
        }

        static void TestAPlainPhpProjectIsServedAsBefore()
        {
            Write("p\\public\\index.php", "");
            var site = Only();
            Equal("PHP", site.Kind);
            True(site.DocRoot.EndsWith("public"), "public/ when present");
            Equal(null, site.Fallback);
        }

        static void TestOnlyProjectsThatNeedItGetAFallback()
        {
            var s = Sample();
            Write("api\\bin\\console", "");
            Write("api\\composer.json", "{\"require\":{\"symfony/framework-bundle\":\"^7\"}}");
            Write("api\\public\\index.php", "");
            Write("plain\\index.php", "");
            var conf = Configs.Httpd(s, Sites.Scan(Path.Combine(temp, "www")), Dir("pma"), Dir("dash"));
            Equal(1, conf.Split(new[] { "FallbackResource" }, StringSplitOptions.None).Length - 1);
            True(conf.Contains("FallbackResource /index.php"), "Symfony routes reach index.php");
        }

        // ---- Python and other servers ----

        static void TestADjangoProjectRunsInItsOwnEnvironment()
        {
            Write("site\\manage.py", "os.environ.setdefault('DJANGO_SETTINGS_MODULE', 'x')");
            Write("site\\requirements.txt", "Django>=6\n");
            var site = Only();
            Equal("Django", site.Kind);
            Equal("python", site.Requires);
            True(site.NeedsDevServer, "Apache cannot serve it");
            True(site.RunCommand.Contains("python -m venv .venv"), "an environment of its own");
            True(site.RunCommand.Contains("pip install -r requirements.txt"), "its packages");
            True(site.RunCommand.EndsWith(".\\.venv\\Scripts\\python.exe manage.py runserver"), "started from that environment");
        }

        static void TestFastApiAndFlaskAreStartedTheirWay()
        {
            Write("api\\requirements.txt", "fastapi\nuvicorn\n");
            Write("api\\main.py", "");
            True(Only().RunCommand.EndsWith("-m uvicorn main:app --reload"), "FastAPI");
            Directory.Delete(Path.Combine(temp, "www"), true);
            Write("web\\requirements.txt", "Flask==3\n");
            Write("web\\app.py", "");
            Equal("Flask", Only().Kind);
            True(Only().RunCommand.EndsWith("-m flask --app app run --debug"), "Flask");
        }

        static void TestAnExistingEnvironmentIsUsed()
        {
            Write("p\\main.py", "");
            Write("p\\venv\\pyvenv.cfg", "");
            var site = Only();
            Equal("Python", site.Kind);
            True(site.RunCommand.EndsWith(".\\venv\\Scripts\\python.exe main.py"), "venv is reused");
        }

        static void TestOtherSiteServersAreRecognised()
        {
            var cases = new[] { "go.mod|Go|go|go run .", "Shop.csproj|.NET|dotnet|dotnet run",
                "compose.yaml|Docker|docker|docker compose up", "bin\\rails|Rails|ruby|ruby bin\\rails server" };
            foreach (var text in cases)
            {
                var parts = text.Split('|');
                Write("x\\" + parts[0], "");
                var site = Only();
                Equal(parts[1], site.Kind);
                Equal(parts[2], site.Requires);
                True(site.RunCommand.EndsWith(parts[3]), parts[1]);
                Directory.Delete(Path.Combine(temp, "www"), true);
            }
        }

        static void TestAProjectMaySayHowItRuns()
        {
            Write("x\\devyar.run", "# start it\r\njava -jar app.jar\r\n");
            var site = Only();
            Equal("java -jar app.jar", site.RunCommand);
            Equal("", site.Requires);
            True(site.NeedsDevServer, "nothing else to serve");
        }

        static void TestAToolIsFoundInDevYarOrOnThePath()
        {
            var s = Settings.Load(temp);
            var system = Dir("system");
            File.WriteAllText(Path.Combine(system, "go.exe"), "");
            var store = Dir("Microsoft", "WindowsApps");
            File.WriteAllText(Path.Combine(store, "python.exe"), "");
            True(Tooling.Available(s, "go", system), "on the PATH");
            True(!Tooling.Available(s, "python", store), "the Microsoft Store placeholder is not Python");
            Dir("bin", "python", "python-3.15.3");
            True(Tooling.Available(s, "python", ""), "installed by DevYar");
        }

        static void TestTheNewestStablePythonIsChosen()
        {
            Equal("3.15.3", Addons.PythonVersion("{\"versions\":[\"3.9.13\",\"3.15.3\",\"3.14.1\",\"3.16.0-a3\"]}"));
            Equal("abc=", Addons.PythonHash("{\"packageHash\":\"abc=\",\"packageHashAlgorithm\":\"SHA512\"}"));
            Throws(() => Addons.PythonHash("{\"packageHash\":\"abc=\",\"packageHashAlgorithm\":\"MD5\"}"), "only SHA-512 is accepted");
        }

        static void TestQuotesInACommandReachTheShell()
        {
            var info = Terminal.Info(Sample(), temp, "echo \"a b\"");
            True(info.Arguments.EndsWith("-Command echo \\\"a b\\\""), info.Arguments);
        }

        static void TestTheNewerOpenSslIsTheOneApacheLoadsFirst()
        {
            True(Configs.PhpOpenSslFirst(new Version(3, 5, 10), new Version(3, 0, 22)), "PHP 8.5 on an older Apache");
            True(!Configs.PhpOpenSslFirst(new Version(3, 0, 22), new Version(3, 0, 22)), "the same version");
            True(!Configs.PhpOpenSslFirst(new Version(3, 0, 22), new Version(3, 6, 0)), "Apache's newer one serves PHP");
            True(!Configs.PhpOpenSslFirst(null, new Version(3, 0, 22)), "PHP without its own OpenSSL");
        }

        static void TestDevYarCanBeInstalledAgainAfterUninstalling()
        {
            True(Payload.CanInstallInto(Path.Combine(temp, "new")), "a folder that is not there yet");
            True(Payload.CanInstallInto(Dir("empty")), "an empty folder");
            var installed = Dir("installed");
            File.WriteAllText(Path.Combine(installed, "DevYar.exe"), "");
            True(Payload.CanInstallInto(installed), "an update");
            var removed = Dir("removed");
            Dir("removed", "data");
            File.WriteAllText(Path.Combine(removed, "devyar.ini"), "");
            True(Payload.CanInstallInto(removed), "what an uninstall left behind");
            var other = Dir("other");
            File.WriteAllText(Path.Combine(other, "photo.jpg"), "");
            True(!Payload.CanInstallInto(other), "somebody else's folder");
        }

        // ---- config files ----

        static Settings Sample()
        {
            var s = Settings.Load(temp);
            s.Set("apache", "httpd");
            s.Set("php", "php-8.4");
            s.Set("mysql", "mysql-8.4");
            return s;
        }

        static void TestHttpdListensOnThisComputerOnly()
        {
            var conf = Configs.Httpd(Sample(), new List<Site>(), Dir("pma"), Dir("dash"));
            True(conf.Contains("Listen 127.0.0.1:443"), "IPv4 loopback");
            True(conf.Contains("Listen [::1]:443"), "IPv6 loopback");
            True(!conf.Split('\n').Any(l => l.Trim() == "Listen 443" || l.Trim() == "Listen 80"), "never all interfaces");
        }

        static void TestHttpdHasOneVirtualHostPerSiteAndPhpMyAdmin()
        {
            var site = new Site("shop", "shop.localhost", Dir("www", "shop"));
            var conf = Configs.Httpd(Sample(), new List<Site> { site }, Dir("pma"), Dir("dash"));
            True(conf.Contains("ServerName shop.localhost"), "site vhost");
            True(conf.Contains("ServerName pma.localhost"), "phpMyAdmin vhost");
            True(conf.Contains("ServerName localhost"), "dashboard vhost");
            True(!conf.Contains("\\"), "Apache paths use forward slashes");
            True(conf.Contains("php8apache2_4.dll"), "PHP module");
        }

        static void TestPhpIniOverridesMachinePaths()
        {
            var ini = Configs.PhpIni("extension_dir = \"D:/laragon/ext\"\nextension=curl\n", Sample(), Path.Combine(temp, "bin", "php", "php-8.4"));
            var last = ini.Split('\n').Last(l => l.StartsWith("extension_dir"));
            True(last.Contains("/bin/php/php-8.4/ext"), "the appended value wins: " + last);
            True(ini.Contains("extension=curl"), "keeps the original settings");
        }

        static void TestPhpIniWithoutOriginalEnablesTheUsualExtensions()
        {
            var ini = Configs.PhpIni(null, Sample(), Path.Combine(temp, "bin", "php", "php-8.4"));
            foreach (var name in new[] { "curl", "mbstring", "openssl", "pdo_mysql", "intl", "zip", "gd" })
                True(ini.Contains("\nextension=" + name), "missing " + name);
        }

        static void TestEveryInstallAndPhpVersionHasItsOwnOpcache()
        {
            // Without this a second PHP on the same PC (Laragon, another copy) crashes Apache on Windows.
            var a = Configs.PhpIni(null, Sample(), Path.Combine(temp, "bin", "php", "php-8.4"));
            var b = Configs.PhpIni(null, Sample(), Path.Combine(temp, "bin", "php", "php-8.3"));
            var id = a.Split('\n').Single(l => l.StartsWith("opcache.cache_id="));
            True(id.Contains("devyar"), id);
            True(!b.Contains(id), "another version gets another id");
        }

        static void TestMyIniKeepsTuningAndMovesPaths()
        {
            var ini = Configs.MyIni("[mysqld]\ndatadir=\"D:/x\"\nport=3306\ninnodb_buffer_pool_size=3G\n[mysqldump]\nquick\n", Sample(), Path.Combine(temp, "bin", "mysql", "mysql-8.4"));
            True(ini.Contains("innodb_buffer_pool_size=3G"), "tuning kept");
            True(!ini.Contains("D:/x"), "old data dir removed");
            True(ini.IndexOf("bind-address=127.0.0.1") < ini.IndexOf("[mysqldump]"), "local only, inside [mysqld]");
            True(ini.Contains("datadir=\"" + Sample().MysqlData.Replace('\\', '/') + "\""), "new data dir");
        }

        static void TestPmaConfigUsesGivenSecret()
        {
            var php = Configs.PmaConfig("00112233445566778899aabbccddeeff00112233445566778899aabbccddeeff", 3306);
            True(php.Contains("sodium_hex2bin('00112233"), "secret");
            True(php.Contains("'127.0.0.1'"), "local server");
        }

        static void TestDashboardEscapesFolderNames()
        {
            var html = Configs.Dashboard(new List<Site> { new Site("<b>x", "bx.localhost", temp) }, 443);
            True(!html.Contains("<b>x"), "escaped");
            True(html.Contains("https://bx.localhost/"), "link");
        }

        // ---- packages ----

        const string PhpJson = "{\"8.4\":{\"version\":\"8.4.29\",\"ts-vs17-x64\":{\"zip\":{\"path\":\"php-8.4.29-Win32-vs17-x64.zip\",\"sha256\":\"abc\"}},\"nts-vs17-x64\":{\"zip\":{\"path\":\"no.zip\",\"sha256\":\"x\"}}},"
            + "\"8.6\":{\"version\":\"8.6.0\",\"ts-vs18-x64\":{\"zip\":{\"path\":\"php-8.6.0-Win32-vs18-x64.zip\",\"sha256\":\"def\"}}}}";

        static void TestPhpReleasesPicksThreadSafe64Bit()
        {
            var list = Packages.PhpReleases(PhpJson);
            Equal("8.6.0,8.4.29", string.Join(",", list.Select(p => p.Version)));
            Equal("https://downloads.php.net/~windows/releases/php-8.4.29-Win32-vs17-x64.zip", list[1].Url);
            Equal("php-8.4.29-Win32-vs17-x64", list[1].Folder);
            Equal("abc", list[1].Sha256);
        }

        static void TestPmaReleaseUsesOfficialFileAndChecksum()
        {
            var p = Packages.PmaRelease("{\"version\":\"5.2.3\"}", "aa11  phpMyAdmin-5.2.3-all-languages.zip\n");
            Equal("https://files.phpmyadmin.net/phpMyAdmin/5.2.3/phpMyAdmin-5.2.3-all-languages.zip", p.Url);
            Equal("aa11", p.Sha256);
        }

        static void TestPmaVersionWithPathCharactersIsRejected()
        {
            Throws(() => Packages.PmaRelease("{\"version\":\"../../x\"}", "aa"), "version must be digits and dots");
        }

        static string Zip(params string[] entries)
        {
            var path = Path.Combine(temp, Guid.NewGuid().ToString("N") + ".zip");
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
                foreach (var name in entries)
                    using (var w = new StreamWriter(zip.CreateEntry(name).Open()))
                        w.Write("x");
            return path;
        }

        static void TestExtractDropsTheSingleTopFolder()
        {
            var dest = Path.Combine(temp, "out");
            Packages.Extract(Zip("pma-5/index.php", "pma-5/a/b.txt"), dest);
            True(File.Exists(Path.Combine(dest, "index.php")), "top folder removed");
            True(File.Exists(Path.Combine(dest, "a", "b.txt")), "nested kept");
        }

        static void TestExtractRefusesPathsOutsideTheTarget()
        {
            Throws(() => Packages.Extract(Zip("ok.txt", "../evil.txt"), Path.Combine(temp, "out")), "zip slip");
            True(!File.Exists(Path.Combine(temp, "evil.txt")), "nothing written outside");
            True(!Directory.Exists(Path.Combine(temp, "out")), "no half installed folder");
        }

        static void TestInstallRejectsAWrongChecksum()
        {
            var zip = Zip("php.exe");
            var package = new Package("1.0", "https://example.invalid/x.zip", new string('0', 64), "x");
            var target = Dir("bin");
            Throws(() => Packages.Install(package, target, Dir("tmp"), (url, file) => File.Copy(zip, file, true)), "checksum");
            True(!Directory.Exists(Path.Combine(target, "x")), "nothing installed");
        }

        static void TestInstallExtractsAVerifiedFile()
        {
            var zip = Zip("php.exe");
            var package = new Package("1.0", "https://example.invalid/x.zip", Packages.Sha256(zip), "x");
            var target = Dir("bin");
            Packages.Install(package, target, Dir("tmp"), (url, file) => File.Copy(zip, file, true));
            True(File.Exists(Path.Combine(target, "x", "php.exe")), "installed");
        }

        // ---- certificates (made by the bundled PHP: set DEVYAR_PHP to its folder) ----

        static string PhpDir { get { return Environment.GetEnvironmentVariable("DEVYAR_PHP"); } }

        /// <summary>Asks OpenSSL (through PHP) about the issued certificate.</summary>
        static string Check(string ssl)
        {
            var script = Path.Combine(temp, "check.php");
            File.WriteAllText(script, "<?php $d = $argv[1]; $c = file_get_contents(\"$d/site.crt\"); $p = openssl_x509_parse($c);\n"
                + "echo openssl_x509_checkpurpose($c, X509_PURPOSE_SSL_SERVER, [\"$d/ca.crt\"]) === true ? 'VALID ' : 'INVALID ';\n"
                + "echo $p['extensions']['subjectAltName'], ' ', $p['extensions']['basicConstraints'];\n");
            return Tools.Run(Path.Combine(PhpDir, "php.exe"), "-n -d extension_dir=\"" + Path.Combine(PhpDir, "ext")
                + "\" -d extension=openssl \"" + script + "\" \"" + ssl + "\"");
        }

        static void TestCertificateCoversEverySiteAndIsSignedByTheLocalCa()
        {
            var ssl = Dir("ssl");
            True(Certificates.Ensure(PhpDir, ssl, new[] { "localhost", "shop.localhost" }), "first run creates");
            var text = Check(ssl);
            True(text.StartsWith("VALID "), text);
            True(text.Contains("DNS:shop.localhost"), "SAN: " + text);
            True(text.Contains("CA:FALSE"), "leaf cannot sign: " + text);

            var before = File.ReadAllText(Path.Combine(ssl, "ca.crt"));
            True(!Certificates.Ensure(PhpDir, ssl, new[] { "localhost", "shop.localhost" }), "same hosts: nothing to do");
            True(Certificates.Ensure(PhpDir, ssl, new[] { "localhost", "shop.localhost", "new.localhost" }), "new site: new leaf");
            Equal(before, File.ReadAllText(Path.Combine(ssl, "ca.crt"))); // the trusted CA never changes, so Windows asks only once
        }

        static void TestLocalCaCannotVouchForOtherDomains()
        {
            var ssl = Dir("ssl");
            Certificates.Ensure(PhpDir, ssl, new[] { "example.com" });
            var text = Check(ssl);
            True(text.StartsWith("INVALID "), "name constraints must reject example.com: " + text);
        }

        static void TestHttpdRequiresTls13UnlessAllowed()
        {
            var s = Sample();
            True(Configs.Httpd(s, new List<Site>(), Dir("pma"), Dir("dash")).Contains("SSLProtocol -all +TLSv1.3\r\n"), "1.3 only");
            s.Set("tls12", "1");
            True(Configs.Httpd(s, new List<Site>(), Dir("pma"), Dir("dash")).Contains("SSLProtocol -all +TLSv1.2 +TLSv1.3\r\n"), "1.2 by choice");
        }

        // ---- import from Laragon ----

        static void Touch(params string[] parts)
        {
            var path = Path.Combine(temp, Path.Combine(parts));
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, "x");
        }

        static void TestImportTakesStableSupportedVersionsAndUsesTheDataInPlace()
        {
            Touch("lg", "bin", "apache", "httpd-2.4.54-win64-VS16", "bin", "httpd.exe");
            Touch("lg", "bin", "apache", "httpd-2.4.66-260223-Win64-VS18", "bin", "httpd.exe");
            // Laragon copies PHP files next to httpd.exe; there they would override every other PHP version.
            Touch("lg", "bin", "apache", "httpd-2.4.66-260223-Win64-VS18", "bin", "php8ts.dll");
            foreach (var php in new[] { "php-8.1.10-Win32", "php-8.2.36-Win32", "php-8.4.26-Win32", "php-8.6.1RC1-Win32" })
                Touch("lg", "bin", "php", php, "php.exe");
            Touch("lg", "bin", "mysql", "mysql-8.4.3-winx64", "bin", "mysqld.exe");
            File.WriteAllText(Path.Combine(temp, "lg", "bin", "mysql", "mysql-8.4.3-winx64", "my.ini"),
                "[mysqld]\ndatadir=\"D:/laragon/data/mysql-8.4\"\n");
            Touch("lg", "etc", "apps", "phpMyAdmin", "index.php");

            var root = Dir("app");
            var s = Settings.Load(root);
            Laragon.Import(Path.Combine(temp, "lg"), s, text => { });

            Equal("php-8.4.26-Win32,php-8.2.36-Win32", string.Join(",", Installed.Folders(s, "bin\\php")));
            Equal("php-8.4.26-Win32", s.Get("php", ""));
            Equal("httpd-2.4.66-260223-Win64-VS18", s.Get("apache", ""));
            Equal(Path.GetFullPath("D:\\laragon\\data\\mysql-8.4"), Settings.Load(root).MysqlData);
            True(File.Exists(Path.Combine(root, "etc", "my.base.ini")), "tuning kept");
            True(File.Exists(Path.Combine(s.PmaDir, "index.php")), "phpMyAdmin copied");
            True(File.Exists(Path.Combine(s.ApacheDir, "bin", "httpd.exe")), "Apache copied");
            True(!File.Exists(Path.Combine(s.ApacheDir, "bin", "php8ts.dll")), "PHP files stay out of Apache");
        }
    }
}
