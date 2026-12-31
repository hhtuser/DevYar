using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

namespace DevYar
{
    /// <summary>A program that listens on a port DevYar needs.</summary>
    public class PortOwner
    {
        public PortOwner(int pid, string name)
        {
            Pid = pid;
            Name = name;
        }

        public int Pid { get; private set; }
        public string Name { get; private set; }

        /// <summary>PID 0 and 4 are Windows itself (IIS and http.sys listen as PID 4).</summary>
        public bool CanClose { get { return Pid > 4; } }

        public bool IsDatabase
        {
            get { return Name.Equals("mysqld", StringComparison.OrdinalIgnoreCase) || Name.Equals("mariadbd", StringComparison.OrdinalIgnoreCase); }
        }

        public override string ToString()
        {
            return CanClose ? Name + " (PID " + Pid + ")" : "Windows itself (IIS or another web service, PID " + Pid + ")";
        }
    }

    public class PortBusyException : InvalidOperationException
    {
        public PortBusyException(int port, List<PortOwner> owners)
            : base("Port " + port + " is used by " + (owners.Count == 0 ? "another program" : string.Join(", ", owners)) + ". Close it, or change the port in devyar.ini.")
        {
            Port = port;
            Owners = owners;
        }

        public int Port { get; private set; }
        public List<PortOwner> Owners { get; private set; }
    }

    public static class Ports
    {
        /// <summary>
        /// Process ids listening on a port, from "netstat -ano". A listening line is the one whose other side
        /// is port 0: the state word itself is translated on some Windows languages.
        /// </summary>
        public static List<int> Listeners(string netstat, int port)
        {
            var found = new List<int>();
            foreach (var line in netstat.Split('\n'))
            {
                var parts = line.Split(new[] { ' ', '\t', '\r' }, StringSplitOptions.RemoveEmptyEntries);
                int pid;
                if (parts.Length < 5 || parts[0] != "TCP" || !parts[2].EndsWith(":0") || !parts[1].EndsWith(":" + port)) continue;
                if (int.TryParse(parts[parts.Length - 1], out pid) && !found.Contains(pid)) found.Add(pid);
            }
            return found;
        }

        public static List<PortOwner> Owners(int port)
        {
            return Listeners(Tools.Run(Windows("netstat.exe"), "-ano"), port).Select(pid => new PortOwner(pid, NameOf(pid) ?? "a program that just closed")).ToList();
        }

        /// <summary>Ends the program holding the port. A database server is only asked to shut down, never killed.</summary>
        public static void Close(PortOwner owner, int port, string mysqladmin)
        {
            if (!owner.CanClose)
                throw new InvalidOperationException(owner + " cannot be closed from here. Stop that service, or change the port in devyar.ini.");

            var seconds = 10;
            if (owner.IsDatabase)
            {
                if (mysqladmin == null || !File.Exists(mysqladmin))
                    throw new InvalidOperationException(owner + " is a database server: close it from the program that started it.");
                Tools.Run(mysqladmin, "--protocol=tcp --host=127.0.0.1 --port=" + port + " --user=root shutdown");
                seconds = 60;
            }
            else
            {
                Kill(owner.Pid);
            }

            for (var i = 0; i < seconds * 2; i++)
            {
                if (Owners(port).All(o => o.Pid != owner.Pid)) return;
                Thread.Sleep(500);
            }
            throw new InvalidOperationException(owner + " is still running.");
        }

        private static void Kill(int pid)
        {
            if (NameOf(pid) == null) return; // it left already, for example together with its parent

            var taskkill = Windows("taskkill.exe");
            var arguments = "/PID " + pid + " /T /F";
            try { Tools.Run(taskkill, arguments); }
            catch (InvalidOperationException)
            {
                // An administrator's program: Windows asks the user for permission.
                try
                {
                    var elevated = new ProcessStartInfo(taskkill, arguments) { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden };
                    using (var process = Process.Start(elevated)) process.WaitForExit(30000);
                }
                catch (Win32Exception)
                {
                    throw new InvalidOperationException("Nothing was closed: the Windows permission question was not accepted.");
                }
            }
        }

        private static string Windows(string tool) { return Path.Combine(Environment.SystemDirectory, tool); }

        /// <summary>Null when no such process runs.</summary>
        private static string NameOf(int pid)
        {
            try { using (var process = Process.GetProcessById(pid)) return process.ProcessName; }
            catch (ArgumentException) { return null; }
            catch (InvalidOperationException) { return null; }
        }
    }
}
