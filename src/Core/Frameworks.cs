using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

namespace DevYar
{
    /// <summary>What kind of project a folder holds, and so how it is served and run.</summary>
    public static class Frameworks
    {
        /// <summary>A project's own one-line command; it wins over what DevYar would guess.</summary>
        public const string RunFile = "devyar.run";

        private class Runtime
        {
            public string Kind, Command, Requires;
        }

        public static Site Describe(string name, string host, string folder)
        {
            var publicDir = Path.Combine(folder, "public");
            var web = Directory.Exists(publicDir) ? publicDir : folder;
            var package = Path.Combine(folder, "package.json");
            var kind = PhpKind(folder, web);
            var node = Node(package);
            var needsServer = false;
            string fallback = null;
            Runtime run = null;

            if (kind != null)
            {
                run = node; // the assets of a PHP project
                if ((kind == "Laravel" || kind == "Symfony" || kind == "WordPress") && File.Exists(Path.Combine(web, "index.php")))
                    fallback = "/index.php";
            }
            else
            {
                run = Python(folder) ?? Other(folder);
                if (run != null)
                {
                    web = folder;
                    kind = run.Kind;
                    needsServer = run.Command != null;
                }
                else if (File.Exists(package))
                {
                    run = node;
                    kind = NodeKind(package);
                    var built = Built(folder);
                    if (built != null)
                    {
                        web = built;
                        fallback = "/index.html"; // the app routes its own addresses
                    }
                    else if (node != null)
                    {
                        web = folder; // public/ only holds the page template
                        needsServer = true;
                    }
                }
            }

            var own = OwnCommand(Path.Combine(folder, RunFile));
            if (own != null)
            {
                run = new Runtime { Command = own, Requires = "" };
                if (kind == null) needsServer = !File.Exists(Path.Combine(web, "index.html"));
            }
            if (kind == null) kind = File.Exists(Path.Combine(web, "index.html")) ? "Static" : "";
            if (File.Exists(Path.Combine(web, ".htaccess"))) fallback = null; // the project decides itself

            return new Site(name, host, web)
            {
                Kind = kind,
                Fallback = fallback,
                RunCommand = run == null ? null : run.Command,
                Requires = run == null ? null : run.Requires,
                NeedsDevServer = needsServer
            };
        }

        private static string PhpKind(string folder, string web)
        {
            if (File.Exists(Path.Combine(folder, "artisan"))) return "Laravel";
            var composer = Path.Combine(folder, "composer.json");
            if (File.Exists(composer) && Read(composer).Contains("symfony/framework-bundle")) return "Symfony";
            if (File.Exists(Path.Combine(web, "wp-load.php"))) return "WordPress";
            if (File.Exists(composer) || File.Exists(Path.Combine(folder, "index.php")) || File.Exists(Path.Combine(web, "index.php"))) return "PHP";
            return null;
        }

        // ---- Node ----

        /// <summary>The "dev" or "start" script, or null.</summary>
        private static Runtime Node(string package)
        {
            var scripts = Keys(package, "scripts");
            var script = scripts.Contains("dev") ? "dev" : scripts.Contains("start") ? "start" : null;
            if (script == null) return null;
            return new Runtime
            {
                Kind = NodeKind(package),
                Command = "if (!(Test-Path node_modules)) { npm.cmd install }; npm.cmd run " + script,
                Requires = "node"
            };
        }

        private static string NodeKind(string package)
        {
            var all = Keys(package, "dependencies").Concat(Keys(package, "devDependencies")).ToList();
            foreach (var known in new[] { "next:Next.js", "nuxt:Nuxt", "@angular/core:Angular", "react:React", "vue:Vue", "svelte:Svelte" })
            {
                var parts = known.Split(':');
                if (all.Contains(parts[0])) return parts[1];
            }
            return "Node.js";
        }

        // ---- Python ----

        private static Runtime Python(string folder)
        {
            var manage = Path.Combine(folder, "manage.py");
            var requirements = Path.Combine(folder, "requirements.txt");
            var project = Path.Combine(folder, "pyproject.toml");
            var main = File.Exists(Path.Combine(folder, "app.py")) ? "app" : File.Exists(Path.Combine(folder, "main.py")) ? "main" : null;
            if (!File.Exists(manage) && !File.Exists(requirements) && !File.Exists(project) && main == null) return null;

            var packages = (Read(requirements) + "\n" + Read(project)).ToLowerInvariant();
            string kind = "Python", start = main == null ? null : main + ".py";
            if (File.Exists(manage)) { kind = "Django"; start = "manage.py runserver"; }
            else if (packages.Contains("fastapi") && main != null) { kind = "FastAPI"; start = "-m uvicorn " + main + ":app --reload"; }
            else if (packages.Contains("flask") && main != null) { kind = "Flask"; start = "-m flask --app " + main + " run --debug"; }
            if (start == null) return new Runtime { Kind = kind }; // nothing to start it with

            // the project's own environment; made and filled the first time
            var environment = Directory.Exists(Path.Combine(folder, "venv")) && !Directory.Exists(Path.Combine(folder, ".venv")) ? "venv" : ".venv";
            var python = ".\\" + environment + "\\Scripts\\python.exe";
            var install = File.Exists(requirements) ? "; " + python + " -m pip install -r requirements.txt"
                : File.Exists(project) ? "; " + python + " -m pip install -e ." : "";
            return new Runtime
            {
                Kind = kind,
                Command = "if (!(Test-Path " + environment + ")) { python -m venv " + environment + install + " }; " + python + " " + start,
                Requires = "python"
            };
        }

        // ---- others: they use what is installed on this computer ----

        private static Runtime Other(string folder)
        {
            if (File.Exists(Path.Combine(folder, "bin", "rails")))
                return new Runtime { Kind = "Rails", Command = "bundle install; ruby bin\\rails server", Requires = "ruby" };
            if (File.Exists(Path.Combine(folder, "go.mod"))) return new Runtime { Kind = "Go", Command = "go run .", Requires = "go" };
            if (Directory.GetFiles(folder, "*.csproj").Length > 0) return new Runtime { Kind = ".NET", Command = "dotnet run", Requires = "dotnet" };
            if (!File.Exists(Path.Combine(folder, "package.json"))
                && new[] { "compose.yaml", "compose.yml", "docker-compose.yml" }.Any(f => File.Exists(Path.Combine(folder, f))))
                return new Runtime { Kind = "Docker", Command = "docker compose up", Requires = "docker" };
            return null;
        }

        /// <summary>The first line of devyar.run that is not empty or a comment.</summary>
        private static string OwnCommand(string file)
        {
            return Read(file).Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0 && !l.StartsWith("#"));
        }

        /// <summary>The folder of a finished build (Vite, Create React App, Angular), or null.</summary>
        private static string Built(string folder)
        {
            var dist = Path.Combine(folder, "dist");
            var candidates = new List<string> { dist, Path.Combine(folder, "build") };
            if (Directory.Exists(dist))
                foreach (var app in Directory.GetDirectories(dist))
                {
                    candidates.Add(Path.Combine(app, "browser"));
                    candidates.Add(app);
                }
            return candidates.FirstOrDefault(c => File.Exists(Path.Combine(c, "index.html")));
        }

        private static ICollection<string> Keys(string package, string section)
        {
            try
            {
                var json = new JavaScriptSerializer().DeserializeObject(Read(package)) as Dictionary<string, object>;
                object value;
                if (json == null || !json.TryGetValue(section, out value)) return new string[0];
                var map = value as Dictionary<string, object>;
                return map == null ? (ICollection<string>)new string[0] : map.Keys;
            }
            catch (ArgumentException) { return new string[0]; } // not valid JSON
            catch (InvalidOperationException) { return new string[0]; }
        }

        private static string Read(string file)
        {
            try { return File.Exists(file) ? File.ReadAllText(file) : ""; }
            catch (IOException) { return ""; }
            catch (UnauthorizedAccessException) { return ""; }
        }
    }

    public static class Tooling
    {
        /// <summary>Whether a tool was installed by DevYar or is on the PATH.</summary>
        public static bool Available(Settings s, string tool, string path)
        {
            if (Installed.Folders(s, "bin\\" + tool).Count > 0) return true;
            return (path ?? "").Split(';').Select(p => p.Trim().Trim('"')).Any(p => p.Length > 0
                && p.IndexOf("WindowsApps", StringComparison.OrdinalIgnoreCase) < 0 // the Microsoft Store placeholders
                && new[] { ".exe", ".cmd" }.Any(e => File.Exists(p.TrimEnd('\\') + "\\" + tool + e)));
        }
    }
}
