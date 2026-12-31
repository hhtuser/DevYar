using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace DevYar
{
    public static class Tools
    {
        public static ProcessStartInfo Hidden(string exe, string arguments, IDictionary<string, string> environment)
        {
            var info = new ProcessStartInfo(exe, arguments) { UseShellExecute = false, CreateNoWindow = true };
            if (environment != null)
                foreach (var pair in environment) info.EnvironmentVariables[pair.Key] = pair.Value;
            return info;
        }

        /// <summary>Runs a tool to the end. Throws with its output when it fails.</summary>
        public static string Run(string exe, string arguments, IDictionary<string, string> environment = null)
        {
            var info = Hidden(exe, arguments, environment);
            info.RedirectStandardOutput = true;
            info.RedirectStandardError = true;
            using (var process = Process.Start(info))
            {
                var error = process.StandardError.ReadToEndAsync();
                var output = process.StandardOutput.ReadToEnd();
                process.WaitForExit();
                var all = output + error.Result;
                if (process.ExitCode != 0)
                    throw new InvalidOperationException(System.IO.Path.GetFileName(exe) + " failed (" + process.ExitCode + "): " + all.Trim());
                return all;
            }
        }
    }
}
