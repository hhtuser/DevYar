using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace DevYar
{
    public static class Terminal
    {
        /// <summary>A PowerShell window in which php, mysql, composer and node are the versions DevYar uses.</summary>
        public static ProcessStartInfo Info(Settings s, string folder, string command)
        {
            var paths = new List<string> { s.PhpDir };
            if (s.MysqlDir.Length > 0) paths.Add(Path.Combine(s.MysqlDir, "bin"));
            if (s.ApacheDir.Length > 0) paths.Add(Path.Combine(s.ApacheDir, "bin"));
            paths.Add(Path.Combine(s.Root, "bin", "composer"));
            foreach (var group in new[] { "bin\\node", "bin\\redis", "bin\\mailpit" })
            {
                var newest = Installed.Folders(s, group).FirstOrDefault();
                if (newest != null) paths.Add(Path.Combine(s.Root, group, newest));
            }

            var python = Installed.Folders(s, "bin\\python").FirstOrDefault();
            if (python != null) paths.InsertRange(0, new[] { Path.Combine(s.Root, "bin", "python", python), Path.Combine(s.Root, "bin", "python", python, "Scripts") });

            var shell = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell\\v1.0\\powershell.exe");
            var arguments = "-NoExit -NoLogo" + (command == null ? "" : " -Command " + Regex.Replace(command, "(\\\\*)\"", "$1$1\\\"")); // quotes survive the command line
            var info = new ProcessStartInfo(shell, arguments) { UseShellExecute = false, WorkingDirectory = folder };
            info.EnvironmentVariables["PATH"] = string.Join(";", paths) + ";" + Environment.GetEnvironmentVariable("PATH");
            info.EnvironmentVariables["PHPRC"] = Path.Combine(s.Root, "etc", "php");
            info.EnvironmentVariables["OPENSSL_CONF"] = Path.Combine(s.PhpDir, "extras", "ssl", "openssl.cnf");
            info.EnvironmentVariables["MYSQL_HOST"] = "127.0.0.1";
            info.EnvironmentVariables["MYSQL_TCP_PORT"] = s.MysqlPort.ToString();
            return info;
        }
    }

    public static class Projects
    {
        public static bool ValidName(string name)
        {
            return Regex.IsMatch(name ?? "", @"\A[A-Za-z0-9][A-Za-z0-9._\-]{0,62}\z") && !name.EndsWith(".");
        }

        /// <summary>The folder for a new project; throws when the name is unusable or taken.</summary>
        public static string NewFolder(string www, string name)
        {
            if (!ValidName(name)) throw new InvalidOperationException("Use letters, digits, dot, dash or underscore for the name.");
            var folder = Path.Combine(www, name);
            if (Directory.Exists(folder) || File.Exists(folder)) throw new InvalidOperationException(name + " already exists.");
            return folder;
        }

        public static void Create(string www, string name)
        {
            var folder = NewFolder(www, name);
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "index.php"),
                "<?php\r\necho '<h1>" + name + "</h1><p>PHP ' . PHP_VERSION . '</p>';\r\n");
        }
    }

    /// <summary>Backup and restore of the local databases (user root without password, as DevYar creates it).</summary>
    public static class Database
    {
        private static readonly string[] System_ = { "information_schema", "mysql", "performance_schema", "sys" };

        public static bool ValidName(string name) { return Regex.IsMatch(name ?? "", @"\A[A-Za-z0-9_$\-]{1,64}\z"); }

        private static string Tool(Settings s, string name) { return Path.Combine(s.MysqlDir, "bin", name); }

        private static string Connect(Settings s)
        {
            return "--protocol=tcp --host=127.0.0.1 --port=" + s.MysqlPort + " --user=root ";
        }

        public static List<string> List(Settings s)
        {
            return Tools.Run(Tool(s, "mysql.exe"), Connect(s) + "--skip-column-names --execute=\"show databases\"")
                .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Where(n => ValidName(n) && !System_.Contains(n)).ToList();
        }

        /// <summary>Writes backups\name-date.sql and returns its path.</summary>
        public static string Backup(Settings s, string name)
        {
            if (!ValidName(name)) throw new InvalidOperationException("Unusual database name: " + name);
            var folder = Path.Combine(s.Root, "backups");
            Directory.CreateDirectory(folder);
            var file = Path.Combine(folder, name + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".sql");
            try
            {
                Tools.Run(Tool(s, "mysqldump.exe"), Connect(s) + "--single-transaction --routines --triggers --result-file=\""
                    + file + "\" --databases " + name);
            }
            catch (Exception)
            {
                if (File.Exists(file)) File.Delete(file); // half a backup would look like a whole one
                throw;
            }
            return file;
        }

        /// <summary>Runs a .sql file. It replaces whatever the file says it replaces.</summary>
        public static void Restore(Settings s, string sqlFile)
        {
            var info = Tools.Hidden(Tool(s, "mysql.exe"), Connect(s) + "--default-character-set=utf8mb4", null);
            info.RedirectStandardInput = true;
            info.RedirectStandardError = true;
            using (var process = Process.Start(info))
            {
                var error = process.StandardError.ReadToEndAsync();
                try
                {
                    using (var source = File.OpenRead(sqlFile)) source.CopyTo(process.StandardInput.BaseStream);
                    process.StandardInput.Close();
                }
                catch (IOException) { } // mysql stopped reading; its error says why
                process.WaitForExit();
                if (process.ExitCode != 0) throw new InvalidOperationException("Restore failed: " + error.Result.Trim());
            }
        }
    }

    /// <summary>Start DevYar (hidden, next to the clock) when the user signs in.</summary>
    public static class Startup
    {
        private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";

        public static bool IsOn()
        {
            using (var key = Registry.CurrentUser.OpenSubKey(Key))
                return key != null && key.GetValue("DevYar") != null;
        }

        /// <summary>The command Windows runs at sign-in, or null.</summary>
        public static string Command()
        {
            using (var key = Registry.CurrentUser.OpenSubKey(Key))
                return key == null ? null : key.GetValue("DevYar") as string;
        }

        public static void Set(bool on, string exe)
        {
            using (var key = Registry.CurrentUser.CreateSubKey(Key))
            {
                if (on) key.SetValue("DevYar", "\"" + exe + "\" tray");
                else key.DeleteValue("DevYar", false);
            }
        }
    }

    /// <summary>Files where the user adds settings of their own; DevYar never overwrites them.</summary>
    public static class UserFiles
    {
        public static string Path_(Settings s, string kind)
        {
            string name, header;
            if (kind == "php") { name = "php.user.ini"; header = "; Your own php.ini lines. They win over everything DevYar writes.\r\n"; }
            else if (kind == "apache") { name = "httpd.user.conf"; header = "# Your own Apache directives.\r\n"; }
            else { name = "my.user.ini"; header = "# Your own MySQL options.\r\n[mysqld]\r\n"; }

            var file = Path.Combine(s.Root, "etc", name);
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            if (!File.Exists(file)) File.WriteAllText(file, header);
            return file;
        }
    }
}
