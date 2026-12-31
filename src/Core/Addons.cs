using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace DevYar
{
    /// <summary>Extras installed on request: Composer, Node.js, Mailpit, Redis and PHP extensions.</summary>
    public static class Addons
    {
        public const string ComposerUrl = "https://getcomposer.org/download/latest-stable/composer.phar";
        public const string NodeIndex = "https://nodejs.org/dist/index.json";
        public const string MailpitRelease = "https://api.github.com/repos/axllent/mailpit/releases/latest";
        public const string RedisRelease = "https://api.github.com/repos/redis-windows/redis-windows/releases/latest";
        public const string Pecl = "https://downloads.php.net/~windows/pecl/releases/";

        /// <summary>The download of a GitHub release whose name matches; GitHub's SHA-256 is required.</summary>
        public static Package GitHubAsset(string json, string namePattern, string folderName)
        {
            var release = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
            var version = Convert.ToString(release["tag_name"]).TrimStart('v');
            if (!Regex.IsMatch(version, @"\A[0-9A-Za-z.\-]+\z")) throw new InvalidDataException("Unexpected version: " + version);

            foreach (Dictionary<string, object> asset in (System.Collections.IEnumerable)release["assets"])
            {
                if (!Regex.IsMatch(Convert.ToString(asset["name"]), namePattern)) continue;
                object digest;
                asset.TryGetValue("digest", out digest);
                var text = Convert.ToString(digest);
                var url = Convert.ToString(asset["browser_download_url"]);
                if (!text.StartsWith("sha256:") || !url.StartsWith("https://github.com/"))
                    throw new InvalidDataException("No checksum is published for " + asset["name"] + " - nothing was installed.");
                return new Package(version, url, text.Substring(7), folderName + "-" + version);
            }
            throw new InvalidDataException("No Windows download in the newest release of " + folderName + ".");
        }

        public static string NodeVersion(string indexJson)
        {
            var list = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<List<Dictionary<string, object>>>(indexJson);
            var lts = list.Where(v => v["lts"] is string).Select(v => (string)v["version"])
                .Where(v => Regex.IsMatch(v, @"\Av\d+\.\d+\.\d+\z")).OrderByDescending(v => Packages.VersionOf(v)).FirstOrDefault();
            if (lts == null) throw new InvalidDataException("No long-term Node.js version in the list.");
            return lts;
        }

        /// <summary>The checksum of one file in a "hash  name" list.</summary>
        public static string Checksum(string list, string file)
        {
            var parts = list.Split('\n').Select(l => l.Split(new[] { ' ', '*', '\r' }, StringSplitOptions.RemoveEmptyEntries))
                .FirstOrDefault(p => p.Length >= 2 && p[1] == file);
            if (parts == null) throw new InvalidDataException("No checksum for " + file + " - nothing was installed.");
            return parts[0];
        }

        // ---- Python (the full build the Python Software Foundation publishes on NuGet) ----

        public const string PythonIndex = "https://api.nuget.org/v3-flatcontainer/python/index.json";

        public static string PythonVersion(string indexJson)
        {
            var list = new JavaScriptSerializer().Deserialize<Dictionary<string, string[]>>(indexJson)["versions"];
            var newest = list.Where(v => Regex.IsMatch(v, @"\A3\.\d+\.\d+\z")).OrderByDescending(v => new Version(v)).FirstOrDefault();
            if (newest == null) throw new InvalidDataException("No stable Python 3 in the list.");
            return newest;
        }

        /// <summary>The address of the catalog entry that holds the checksum of a version.</summary>
        public static string PythonCatalog(string registrationJson)
        {
            var url = Convert.ToString(new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(registrationJson)["catalogEntry"]);
            if (!url.StartsWith("https://api.nuget.org/", StringComparison.Ordinal)) throw new InvalidDataException("Unexpected address: " + url);
            return url;
        }

        /// <summary>The SHA-512 (base64) NuGet publishes for the package.</summary>
        public static string PythonHash(string catalogJson)
        {
            var entry = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<Dictionary<string, object>>(catalogJson);
            if (Convert.ToString(entry["packageHashAlgorithm"]) != "SHA512") throw new InvalidDataException("Unexpected checksum type - nothing was installed.");
            return Convert.ToString(entry["packageHash"]);
        }

        /// <summary>Unpacks the tools/ folder of the package into a new folder.</summary>
        public static void UnpackPython(string nupkg, string destination)
        {
            if (Directory.Exists(destination)) throw new InvalidOperationException(destination + " already exists.");
            var partial = Path.GetFullPath(destination) + ".partial";
            if (Directory.Exists(partial)) Directory.Delete(partial, true);
            using (var zip = System.IO.Compression.ZipFile.OpenRead(nupkg))
                foreach (var entry in zip.Entries)
                {
                    var name = Uri.UnescapeDataString(entry.FullName);
                    if (!name.StartsWith("tools/", StringComparison.Ordinal) || name.EndsWith("/")) continue;
                    var path = Path.GetFullPath(Path.Combine(partial, name.Substring("tools/".Length)));
                    if (!path.StartsWith(partial + "\\", StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Unsafe path in archive: " + name);
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    System.IO.Compression.ZipFileExtensions.ExtractToFile(entry, path);
                }
            if (!File.Exists(Path.Combine(partial, "python.exe"))) throw new InvalidDataException("No python.exe in the package.");
            Directory.Move(partial, destination);
        }

        // ---- PECL (php.net publishes no checksums there; HTTPS from php.net is what protects these) ----

        private static IEnumerable<string> Links(string html)
        {
            return Regex.Matches(html, "href=\"([^\"/?:]+/?)\"").Cast<Match>().Select(m => m.Groups[1].Value);
        }

        public static List<string> PeclNames(string html)
        {
            return Links(html).Where(l => Regex.IsMatch(l, @"\A[A-Za-z][A-Za-z0-9_]*/\z")).Select(l => l.TrimEnd('/')).ToList();
        }

        /// <summary>Released versions newest first, then pre-releases.</summary>
        public static List<string> PeclVersions(string html)
        {
            return Links(html).Where(l => Regex.IsMatch(l, @"\A\d[0-9A-Za-z.\-]*/\z")).Select(l => l.TrimEnd('/'))
                .OrderBy(v => Regex.IsMatch(v, @"\A[\d.]+\z") ? 0 : 1)
                .ThenByDescending(v => Packages.VersionOf(v)).ThenByDescending(v => v).ToList();
        }

        /// <summary>The build for this PHP: same branch, same compiler, thread safe, 64-bit. Null when there is none.</summary>
        public static string PeclFile(string html, string name, string phpFolder)
        {
            var php = Regex.Match(phpFolder, @"php-(\d+\.\d+).*-(v[cs]\d+)-x64", RegexOptions.IgnoreCase);
            if (!php.Success) return null;
            var wanted = "(?i)\\Aphp_" + Regex.Escape(name) + "-[0-9A-Za-z.]+-" + Regex.Escape(php.Groups[1].Value)
                + "-ts-" + php.Groups[2].Value + "-x64\\.zip\\z";
            return Links(html).FirstOrDefault(l => Regex.IsMatch(l, wanted));
        }

        /// <summary>
        /// Adds an extension from a php_x.dll or a zip of one: the extension goes to ext\, the libraries it
        /// brings go next to php.exe (existing files are kept). Returns the extension names.
        /// </summary>
        public static List<string> AddExtension(string file, string phpDir, string tmpDir)
        {
            var extDir = Path.Combine(phpDir, "ext");
            Directory.CreateDirectory(extDir);
            var work = Path.Combine(tmpDir, "ext-" + Guid.NewGuid().ToString("N"));
            try
            {
                List<string> files;
                if (file.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    Directory.CreateDirectory(tmpDir);
                    Packages.Extract(file, work);
                    files = Directory.GetFiles(work, "*.dll", SearchOption.AllDirectories).ToList();
                }
                else
                {
                    files = new List<string> { file };
                }

                var extensions = files.Where(f => Regex.IsMatch(Path.GetFileName(f), @"(?i)\Aphp_[a-z0-9_]+\.dll\z")).ToList();
                if (extensions.Count == 0) throw new InvalidDataException("There is no php_....dll in " + Path.GetFileName(file) + ".");

                var names = new List<string>();
                foreach (var dll in extensions)
                {
                    var target = Path.Combine(extDir, Path.GetFileName(dll).ToLowerInvariant());
                    if (!File.Exists(target)) File.Copy(dll, target);
                    names.Add(Path.GetFileNameWithoutExtension(target).Substring(4));
                }
                foreach (var library in files.Except(extensions))
                {
                    var target = Path.Combine(phpDir, Path.GetFileName(library));
                    if (!File.Exists(target)) File.Copy(library, target);
                }
                return names;
            }
            finally
            {
                if (Directory.Exists(work)) Directory.Delete(work, true);
            }
        }
    }
}
