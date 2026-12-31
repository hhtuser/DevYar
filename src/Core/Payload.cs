using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace DevYar
{
    /// <summary>What goes into the installer: the program and its components, never anything personal.</summary>
    public static class Payload
    {
        /// <summary>Whether a file (path relative to the DevYar folder) may be shared with other people.</summary>
        public static bool Shareable(string relative)
        {
            var parts = relative.Replace('/', '\\').ToLowerInvariant().Split('\\');
            var name = parts[parts.Length - 1];
            if (parts.Length == 1) return name == "devyar.exe" || name == "readme.md" || name == "license" || name == "third-party.md";
            if (parts[0] == "docs") return name.EndsWith(".md");
            if (parts[0] == "etc") return parts.Length == 2 && name == "cacert.pem";
            if (parts[0] != "bin" && parts[0] != "apps") return false; // data, www, ssl, logs, tmp, backups, sources

            if (name.EndsWith(".log") || name.EndsWith(".pid") || name.EndsWith(".key") || name.EndsWith(".partial")) return false;
            // machine or person specific: ini files edited by hand, and phpMyAdmin's config with its secret
            if (name == "php.ini" || name == "my.ini" || name == "config.inc.php") return false;
            if (parts.Any(p => p.EndsWith(".partial"))) return false;
            if (parts[0] == "bin" && parts.Length > 3 && (parts[3] == "logs" || parts[3] == "data")) return false;
            // the MySQL archive carries debug symbols, headers and test suites a server does not need
            if (parts[0] == "bin" && parts.Length > 3 && parts[1] == "mysql")
            {
                if (name.EndsWith(".pdb") || name.EndsWith(".lib") || name.EndsWith("-debug.dll")) return false;
                if (parts.Length > 5 && parts[3] == "lib" && parts[4] == "mecab") return false; // Japanese dictionaries for an optional plugin
                if (parts[3] == "include" || parts[3] == "mysql-test" || parts[3] == "docs") return false;
                if (parts.Skip(3).Take(parts.Length - 4).Contains("debug")) return false;
            }
            return true;
        }

        /// <summary>A new or empty folder, or one that already holds DevYar or what its uninstall left.</summary>
        public static bool CanInstallInto(string folder)
        {
            return !Directory.Exists(folder) || !Directory.EnumerateFileSystemEntries(folder).Any()
                || File.Exists(Path.Combine(folder, "DevYar.exe")) || File.Exists(Path.Combine(folder, "devyar.ini"));
        }

        /// <summary>One version of each server, and the newest PHP of each wanted branch ("8.4").</summary>
        public static List<string> Components(Settings s, IList<string> phpBranches)
        {
            var folders = new List<string>();
            foreach (var group in new[] { "bin\\apache:apache", "bin\\mysql:mysql", "apps\\phpmyadmin:phpmyadmin" })
            {
                var parts = group.Split(':');
                var installed = Installed.Folders(s, parts[0]);
                if (installed.Count > 0) folders.Add(parts[0] + "\\" + installed[0]);
            }
            var php = Installed.Folders(s, "bin\\php");
            foreach (var branch in phpBranches)
            {
                var found = php.FirstOrDefault(f => Packages.VersionOf(f).ToString(2) == branch);
                if (found == null) throw new InvalidOperationException("PHP " + branch + " is not installed, so it cannot be packed.");
                folders.Add("bin\\php\\" + found);
            }
            return folders;
        }

        public static void Pack(Settings s, IList<string> phpBranches, string zipFile, Action<string> log)
        {
            var root = s.Root + "\\";
            var files = new[] { "DevYar.exe", "README.md", "LICENSE", "THIRD-PARTY.md", "etc\\cacert.pem", "docs\\ADDING-VERSIONS.md" }
                .Select(f => Path.Combine(s.Root, f)).ToList();
            foreach (var folder in Components(s, phpBranches))
            {
                log("Adding " + folder);
                files.AddRange(Directory.GetFiles(Path.Combine(s.Root, folder), "*", SearchOption.AllDirectories));
            }

            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(zipFile)));
            if (File.Exists(zipFile)) File.Delete(zipFile);
            var count = 0;
            using (var zip = ZipFile.Open(zipFile, ZipArchiveMode.Create))
            {
                foreach (var file in files.Where(File.Exists))
                {
                    var relative = file.Substring(root.Length);
                    if (!Shareable(relative)) continue;
                    zip.CreateEntryFromFile(file, relative.Replace('\\', '/'), CompressionLevel.Optimal);
                    count++;
                }
            }
            log(count + " files packed.");
        }
    }

    /// <summary>Removes the program. The user's projects, databases and backups stay.</summary>
    public static class Uninstall
    {
        /// <summary>Whether a registry value or shortcut target points into this installation.</summary>
        public static bool Owns(string value, string root)
        {
            return value != null && (value.Trim('"').TrimEnd('\\') + "\\").Replace("\"", "")
                .StartsWith(root.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>The folders that may be deleted: never one that holds the projects or the databases.</summary>
        public static List<string> Folders(Settings s)
        {
            var keep = new[] { s.Www, s.MysqlData, Path.Combine(s.Root, "backups") }.Select(p => p.TrimEnd('\\') + "\\").ToList();
            return new[] { "bin", "apps", "etc", "logs", "tmp", "ssl" }.Select(n => Path.Combine(s.Root, n))
                .Where(Directory.Exists)
                .Where(folder => !keep.Any(k => k.StartsWith(folder + "\\", StringComparison.OrdinalIgnoreCase))).ToList();
        }
    }
}
