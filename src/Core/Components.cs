using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace DevYar
{
    /// <summary>What is installed under bin\ and apps\: every version is its own folder.</summary>
    public static class Installed
    {
        public static List<string> Folders(Settings s, string group)
        {
            var path = Path.Combine(s.Root, group);
            if (!Directory.Exists(path)) return new List<string>();
            return Directory.GetDirectories(path).Select(Path.GetFileName)
                .Where(n => !n.EndsWith(".partial"))
                .OrderByDescending(n => Packages.VersionOf(n)).ThenByDescending(n => n).ToList();
        }

        /// <summary>Picks the newest version for anything not chosen yet (or chosen but removed).</summary>
        public static void SelectMissing(Settings s)
        {
            var groups = new[] { "apache:bin\\apache", "php:bin\\php", "mysql:bin\\mysql", "phpmyadmin:apps\\phpmyadmin" };
            var changed = false;
            foreach (var group in groups)
            {
                var key = group.Split(':')[0];
                var folders = Folders(s, group.Split(':')[1]);
                if (folders.Count == 0 || folders.Contains(s.Get(key, ""))) continue;
                s.Set(key, folders[0]);
                changed = true;
            }
            if (changed) s.Save();
        }
    }

    /// <summary>Copies the binaries of an existing Laragon. The database files are used where they are.</summary>
    public static class Laragon
    {
        private static readonly Version OldestPhp = new Version(8, 2);

        public static void Import(string laragon, Settings s, Action<string> log)
        {
            var apache = Newest(Path.Combine(laragon, "bin", "apache"), v => true);
            var php = Newest(Path.Combine(laragon, "bin", "php"), v => v >= OldestPhp);
            var mysql = Newest(Path.Combine(laragon, "bin", "mysql"), v => true);
            if (apache.Count == 0 || php.Count == 0 || mysql.Count == 0)
                throw new InvalidOperationException(laragon + " has no Apache, PHP 8.2+ and MySQL under bin.");

            // php*.dll next to httpd.exe would be loaded instead of the chosen PHP version's own files.
            Copy(apache[0], Path.Combine(s.Root, "bin", "apache"), Path.GetFileName(apache[0]), log,
                file => !Regex.IsMatch(Path.GetFileName(file), @"(?i)^php.*\.dll$"));
            foreach (var version in php)
                Copy(version, Path.Combine(s.Root, "bin", "php"), Path.GetFileName(version), log);
            Copy(mysql[0], Path.Combine(s.Root, "bin", "mysql"), Path.GetFileName(mysql[0]), log);

            var pma = Path.Combine(laragon, "etc", "apps", "phpMyAdmin");
            if (Directory.Exists(pma))
            {
                var package = Path.Combine(pma, "package.json");
                var version = File.Exists(package)
                    ? Regex.Match(File.ReadAllText(package), "\"version\"\\s*:\\s*\"([0-9.]+)").Groups[1].Value : "";
                Copy(pma, Path.Combine(s.Root, "apps", "phpmyadmin"), "phpMyAdmin-" + (version.Length > 0 ? version : "imported"), log);
            }

            var etc = Directory.CreateDirectory(Path.Combine(s.Root, "etc")).FullName;
            var cacert = Path.Combine(laragon, "etc", "ssl", "cacert.pem");
            if (File.Exists(cacert)) File.Copy(cacert, Path.Combine(etc, "cacert.pem"), true);

            var myIni = Path.Combine(mysql[0], "my.ini");
            if (File.Exists(myIni))
            {
                File.Copy(myIni, Path.Combine(etc, "my.base.ini"), true);
                var data = Regex.Match(File.ReadAllText(myIni), "(?m)^\\s*datadir\\s*=\\s*\"?([^\"\\r\\n]+)");
                if (data.Success) s.Set("mysql_data", Path.GetFullPath(data.Groups[1].Value.Trim()));
            }

            s.Set("apache", Path.GetFileName(apache[0]));
            s.Set("php", Path.GetFileName(php[0]));
            s.Set("mysql", Path.GetFileName(mysql[0]));
            var copiedPma = Installed.Folders(s, "apps\\phpmyadmin").FirstOrDefault();
            if (copiedPma != null) s.Set("phpmyadmin", copiedPma);
            s.Save();
        }

        private static List<string> Newest(string folder, Func<Version, bool> wanted)
        {
            if (!Directory.Exists(folder)) return new List<string>();
            return Directory.GetDirectories(folder)
                .Where(d => !Regex.IsMatch(Path.GetFileName(d), "(?i)(rc|alpha|beta)\\d*"))
                .Where(d => wanted(Packages.VersionOf(Path.GetFileName(d))))
                .OrderByDescending(d => Packages.VersionOf(Path.GetFileName(d))).ToList();
        }

        private static void Copy(string source, string targetRoot, string name, Action<string> log, Func<string, bool> wanted = null)
        {
            var target = Path.Combine(targetRoot, name);
            if (Directory.Exists(target)) return;
            log("Copying " + name + " ...");

            // Copy next to the target first, so an interrupted copy is never taken for an installed version.
            var partial = target + ".partial";
            if (Directory.Exists(partial)) Directory.Delete(partial, true);
            Directory.CreateDirectory(partial);
            foreach (var dir in Directory.GetDirectories(source, "*", SearchOption.AllDirectories))
                Directory.CreateDirectory(partial + dir.Substring(source.Length));
            foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
                if (wanted == null || wanted(file)) File.Copy(file, partial + file.Substring(source.Length));
            Directory.Move(partial, target);
        }
    }
}
