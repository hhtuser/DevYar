using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace DevYar
{
    public class Package
    {
        public Package(string version, string url, string sha256, string folder)
        {
            Version = version;
            Url = url;
            Sha256 = sha256;
            Folder = folder;
        }

        public string Version { get; private set; }
        public string Url { get; private set; }
        public string Sha256 { get; private set; }
        public string Folder { get; private set; }
    }

    /// <summary>New PHP and phpMyAdmin versions from the official sites, installed only after their checksum matches.</summary>
    public static class Packages
    {
        public const string PhpList = "https://downloads.php.net/~windows/releases/releases.json";
        public const string PmaList = "https://www.phpmyadmin.net/home_page/version.json";
        private const string PhpBase = "https://downloads.php.net/~windows/releases/";

        private static Dictionary<string, object> Json(string text)
        {
            return new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(text);
        }

        /// <summary>Thread-safe 64-bit builds (the Apache module needs them), newest first.</summary>
        public static List<Package> PhpReleases(string json)
        {
            var list = new List<Package>();
            foreach (var branch in Json(json).Values.OfType<Dictionary<string, object>>())
            {
                var build = branch.Where(k => Regex.IsMatch(k.Key, @"^ts-vs\d+-x64$")).Select(k => k.Value).FirstOrDefault()
                    as Dictionary<string, object>;
                if (build == null) continue;

                var zip = (Dictionary<string, object>)build["zip"];
                var file = (string)zip["path"];
                if (!Regex.IsMatch(file, @"^php-[A-Za-z0-9.\-]+\.zip$")) continue;

                list.Add(new Package((string)branch["version"], PhpBase + file, (string)zip["sha256"], Path.GetFileNameWithoutExtension(file)));
            }
            return list.OrderByDescending(p => VersionOf(p.Version)).ToList();
        }

        public static Version VersionOf(string text)
        {
            var match = Regex.Match(text, @"\d+\.\d+(\.\d+)?");
            return match.Success ? new Version(match.Value) : new Version(0, 0);
        }

        public static string PmaVersion(string versionJson)
        {
            var version = Convert.ToString(Json(versionJson)["version"]);
            if (!Regex.IsMatch(version, @"^\d+(\.\d+)+$"))
                throw new InvalidDataException("Unexpected phpMyAdmin version: " + version);
            return version;
        }

        public static string PmaUrl(string version)
        {
            return "https://files.phpmyadmin.net/phpMyAdmin/" + version + "/phpMyAdmin-" + version + "-all-languages.zip";
        }

        public static Package PmaRelease(string versionJson, string sha256File)
        {
            var version = PmaVersion(versionJson);
            var hash = sha256File.Split(new[] { ' ', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)[0];
            return new Package(version, PmaUrl(version), hash, "phpMyAdmin-" + version);
        }

        public static string Sha256(string file)
        {
            using (var sha = SHA256.Create())
            using (var stream = File.OpenRead(file))
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
        }

        public static WebClient Client()
        {
            var client = new WebClient();
            client.Headers[HttpRequestHeader.UserAgent] = "DevYar";
            return client;
        }

        public static void Download(string url, string file)
        {
            using (var client = Client()) client.DownloadFile(url, file);
        }

        /// <summary>Downloads into tmpDir, checks the SHA-256 and unpacks into targetRoot\Folder. Never overwrites.</summary>
        public static string Install(Package package, string targetRoot, string tmpDir, Action<string, string> fetch)
        {
            var target = Path.Combine(targetRoot, package.Folder);
            if (Directory.Exists(target)) throw new InvalidOperationException(package.Folder + " is already installed.");

            Directory.CreateDirectory(tmpDir);
            var zip = Path.Combine(tmpDir, package.Folder + ".zip");
            try
            {
                fetch(package.Url, zip);
                if (!Sha256(zip).Equals(package.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Checksum mismatch for " + package.Url + " - nothing was installed.");
                Directory.CreateDirectory(targetRoot);
                Extract(zip, target);
                return target;
            }
            finally
            {
                if (File.Exists(zip)) File.Delete(zip);
            }
        }

        /// <summary>Unpacks a zip into a new folder, dropping a single top folder and refusing paths that leave it.</summary>
        public static void Extract(string zipFile, string destination)
        {
            if (Directory.Exists(destination)) throw new InvalidOperationException(destination + " already exists.");
            var partial = Path.GetFullPath(destination) + ".partial";
            using (var zip = ZipFile.OpenRead(zipFile))
            {
                var names = zip.Entries.Select(e => e.FullName.Replace('\\', '/')).ToList();
                var first = names.Count > 0 ? names[0].Split('/')[0] + "/" : "";
                var strip = names.Count > 0 && first != "../" && names.All(n => n.StartsWith(first, StringComparison.Ordinal)) ? first.Length : 0;

                var files = new List<KeyValuePair<ZipArchiveEntry, string>>();
                for (var i = 0; i < names.Count; i++)
                {
                    var relative = names[i].Substring(strip);
                    if (relative.Length == 0 || relative.EndsWith("/")) continue;
                    var path = Path.GetFullPath(Path.Combine(partial, relative));
                    if (!path.StartsWith(partial + "\\", StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Unsafe path in archive: " + names[i]);
                    files.Add(new KeyValuePair<ZipArchiveEntry, string>(zip.Entries[i], path));
                }

                if (Directory.Exists(partial)) Directory.Delete(partial, true);
                Directory.CreateDirectory(partial);
                foreach (var file in files)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(file.Value));
                    file.Key.ExtractToFile(file.Value);
                }
            }
            Directory.Move(partial, destination);
        }
    }
}
