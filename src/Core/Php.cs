using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace DevYar
{
    /// <summary>PHP extensions and the few settings the window offers.</summary>
    public static class Php
    {
        private static readonly string[] UsualExtensions =
        {
            "curl", "fileinfo", "gd", "intl", "mbstring", "exif", "mysqli", "openssl", "pdo_mysql",
            "sockets", "xsl", "sodium", "zip", "soap"
        };

        private static readonly string[] ZendExtensions = { "opcache", "xdebug" };

        /// <summary>An active extension line naming a module (lines with a full path are left alone).</summary>
        private static readonly Regex Line = new Regex(@"(?m)^[ \t]*(?:zend_)?extension[ \t]*=[ \t]*""?(?:php_)?([A-Za-z0-9_]+)(?:\.dll)?""?[ \t]*(?:;[^\r\n]*)?\r?$");

        public static bool IsZend(string name) { return ZendExtensions.Contains(name); }

        public static List<string> Available(string phpDir)
        {
            var ext = Path.Combine(phpDir, "ext");
            if (!Directory.Exists(ext)) return new List<string>();
            return Directory.GetFiles(ext, "php_*.dll").Select(f => Path.GetFileNameWithoutExtension(f).Substring(4))
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>What this version loads when nobody has chosen: its own ini's lines, else the usual set.</summary>
        public static List<string> Enabled(string originalIni, string phpDir)
        {
            var found = Line.Matches(originalIni ?? "").Cast<Match>().Select(m => m.Groups[1].Value.ToLowerInvariant()).ToList();
            if (found.Count == 0)
            {
                found = UsualExtensions.ToList();
                if (File.Exists(Path.Combine(phpDir, "ext", "php_opcache.dll"))) found.Add("opcache");
            }
            if (Directory.Exists(Path.Combine(phpDir, "ext")))
            {
                var available = Available(phpDir);
                found = found.Where(n => available.Contains(n, StringComparer.OrdinalIgnoreCase)).ToList();
            }
            return found.Distinct().ToList();
        }

        /// <summary>The user's choice for this version, when there is one.</summary>
        public static List<string> Enabled(Settings s, string originalIni, string phpDir)
        {
            var chosen = s.Get(Key(phpDir), "");
            if (chosen.Length == 0) return Enabled(originalIni, phpDir);
            var list = chosen.Split(',').Where(n => Regex.IsMatch(n, "^[A-Za-z0-9_]+$") && n != "none").ToList();
            if (!Directory.Exists(Path.Combine(phpDir, "ext"))) return list;
            var available = Available(phpDir);
            return list.Where(n => available.Contains(n, StringComparer.OrdinalIgnoreCase)).ToList();
        }

        public static string Key(string phpDir) { return "ext." + Path.GetFileName(phpDir); }

        /// <summary>"none" keeps "everything off" apart from "not chosen yet".</summary>
        public static string Join(List<string> names) { return names.Count == 0 ? "none" : string.Join(",", names); }

        public static string WithoutExtensionLines(string ini) { return Line.Replace(ini, m => ";" + m.Value.TrimEnd('\r')); }

        public static bool HasExtensionLines(string ini) { return Line.IsMatch(ini ?? ""); }

        public static bool ValidSetting(string key, string value)
        {
            switch (key)
            {
                case "php_memory_limit": return Regex.IsMatch(value, @"\A(-1|\d{1,6}[KMG]?)\z");
                case "php_upload_max": return Regex.IsMatch(value, @"\A\d{1,6}[KMG]?\z");
                case "php_max_time": return Regex.IsMatch(value, @"\A\d{1,6}\z");
                case "php_display_errors": return value == "On" || value == "Off";
                case "php_timezone": return Regex.IsMatch(value, @"\A[A-Za-z0-9_+\-/]{1,60}\z");
                default: return false;
            }
        }

        /// <summary>The ini lines of the settings the user chose.</summary>
        public static string SettingLines(Settings s)
        {
            var names = new[]
            {
                new[] { "php_memory_limit", "memory_limit" }, new[] { "php_upload_max", "upload_max_filesize" },
                new[] { "php_upload_max", "post_max_size" }, new[] { "php_max_time", "max_execution_time" },
                new[] { "php_display_errors", "display_errors" }, new[] { "php_timezone", "date.timezone" }
            };
            var lines = "";
            foreach (var pair in names)
            {
                var value = s.Get(pair[0], "");
                if (value.Length > 0 && ValidSetting(pair[0], value)) lines += pair[1] + "=" + value + "\n";
            }
            return lines;
        }

        /// <summary>The startup warning about this extension in PHP's output, or null.</summary>
        public static string LoadError(string output, string name)
        {
            return output.Split('\n').Select(l => l.Trim()).FirstOrDefault(l =>
                Regex.IsMatch(l, "(Unable to load|Failed loading|Unable to initialize|cannot be loaded)", RegexOptions.IgnoreCase)
                && Regex.IsMatch(l, "(?i)(?<![a-z0-9_])(php_)?" + Regex.Escape(name) + "(?![a-z0-9_])"));
        }
    }
}
