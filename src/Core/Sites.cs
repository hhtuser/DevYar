using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace DevYar
{
    public class Site
    {
        public Site(string name, string host, string docRoot)
        {
            Name = name;
            Host = host;
            DocRoot = docRoot;
        }

        public string Name { get; private set; }
        public string Host { get; private set; }
        public string DocRoot { get; private set; }
        /// <summary>"Laravel", "React", "PHP"...; empty when unknown.</summary>
        public string Kind { get; set; }
        /// <summary>Where Apache sends addresses that are no file, or null.</summary>
        public string Fallback { get; set; }
        /// <summary>The PowerShell command that runs the project's own server, or null.</summary>
        public string RunCommand { get; set; }
        /// <summary>The tool that command needs ("node", "python"...); "" for the project's own command.</summary>
        public string Requires { get; set; }
        /// <summary>Nothing to serve until the development server runs or the project is built.</summary>
        public bool NeedsDevServer { get; set; }
    }

    public static class Sites
    {
        public static string Slug(string folder)
        {
            var slug = Regex.Replace(folder.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
            return slug.Length > 63 ? slug.Substring(0, 63).Trim('-') : slug;
        }

        /// <summary>Every folder of www is a site; Frameworks decides which of its folders is served.</summary>
        public static List<Site> Scan(string www)
        {
            var sites = new Dictionary<string, Site>();
            if (!Directory.Exists(www)) return new List<Site>();

            var system = FileAttributes.Hidden | FileAttributes.System; // $RECYCLE.BIN and the like
            foreach (var dir in Directory.GetDirectories(www).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
            {
                if ((new DirectoryInfo(dir).Attributes & system) != 0) continue;
                var name = Path.GetFileName(dir);
                var slug = Slug(name);
                if (name.StartsWith(".") || slug.Length == 0 || slug == "pma" || slug == "localhost") continue;

                var host = slug + ".localhost";
                if (sites.ContainsKey(host)) continue;

                sites.Add(host, Frameworks.Describe(name, host, dir));
            }
            return sites.Values.OrderBy(s => s.Host, StringComparer.Ordinal).ToList();
        }
    }
}
