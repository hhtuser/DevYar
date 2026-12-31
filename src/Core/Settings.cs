using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace DevYar
{
    /// <summary>devyar.ini next to the program. Paths inside the root are stored relative, so the folder can move.</summary>
    public class Settings
    {
        private readonly Dictionary<string, string> values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public string Root { get; private set; }

        public static Settings Load(string root)
        {
            var s = new Settings { Root = Path.GetFullPath(root).TrimEnd('\\') };
            var file = Path.Combine(s.Root, "devyar.ini");
            if (File.Exists(file))
            {
                foreach (var line in File.ReadAllLines(file))
                {
                    var at = line.IndexOf('=');
                    if (at > 0 && !line.TrimStart().StartsWith(";"))
                        s.values[line.Substring(0, at).Trim()] = line.Substring(at + 1).Trim();
                }
            }
            return s;
        }

        public void Save()
        {
            File.WriteAllLines(Path.Combine(Root, "devyar.ini"),
                values.OrderBy(v => v.Key).Select(v => v.Key + "=" + v.Value).ToArray());
        }

        public string Get(string key, string fallback)
        {
            string value;
            return values.TryGetValue(key, out value) && value.Length > 0 ? value : fallback;
        }

        public void Set(string key, string value)
        {
            if (value.StartsWith(Root + "\\", StringComparison.OrdinalIgnoreCase))
                value = value.Substring(Root.Length + 1);
            values[key] = value;
        }

        private string Abs(string path) { return Path.GetFullPath(Path.Combine(Root, path)); }

        private int Number(string key, int fallback)
        {
            int n;
            return int.TryParse(Get(key, ""), out n) && n > 0 && n < 65536 ? n : fallback;
        }

        private string Component(string group, string key)
        {
            var name = Get(key, "");
            return name.Length == 0 ? "" : Path.Combine(Root, group, name);
        }

        public string Www { get { return Abs(Get("www", "www")); } }
        public string ApacheDir { get { return Component("bin\\apache", "apache"); } }
        public string PhpDir { get { return Component("bin\\php", "php"); } }
        public string MysqlDir { get { return Component("bin\\mysql", "mysql"); } }
        public string PmaDir { get { return Component("apps\\phpmyadmin", "phpmyadmin"); } }
        public string MysqlData { get { return Abs(Get("mysql_data", "data\\mysql")); } }
        public int HttpPort { get { return Number("http_port", 80); } }
        public int HttpsPort { get { return Number("https_port", 443); } }
        public int MysqlPort { get { return Number("mysql_port", 3306); } }
    }
}
