using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

namespace ModFixer
{
    /// <summary>Replaces this program with the newest version from GitHub and restarts it. Runs once at startup, before anything else.</summary>
    public static class Updater
    {
        public const string Page = "https://github.com/GraceLutz/ArcaneMPModfix";
        const string Download = "https://raw.githubusercontent.com/GraceLutz/ArcaneMPModfix/main/HogwartsLegacy-ModFixer.exe";
        public const string UpdatedSwitch = "--updated";

        static readonly AssemblyName Self = Assembly.GetExecutingAssembly().GetName();

        public static string Current { get { return Self.Version.ToString(3); } }

        public static byte[] Fetch()
        {
            using (var web = new WebClient()) return web.DownloadData(Download);
        }

        /// <summary>The downloaded version if it is this program and newer than the running one, otherwise null.</summary>
        public static string NewerVersion(byte[] program)
        {
            string temp = Path.Combine(Path.GetTempPath(), "ModFixer_" + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                File.WriteAllBytes(temp, program);
                AssemblyName found = AssemblyName.GetAssemblyName(temp);
                return found.Name == Self.Name && found.Version > Self.Version ? found.Version.ToString(3) : null;
            }
            finally { File.Delete(temp); }
        }

        /// <summary>A running program can be renamed but not overwritten. If the new one does not start, the old one is put back.</summary>
        public static void ReplaceAndStart(byte[] program)
        {
            string exe = Application.ExecutablePath, fresh = exe + ".new", old = exe + ".old";
            try
            {
                File.WriteAllBytes(fresh, program);
                File.Delete(old);
                File.Move(exe, old);
                try
                {
                    File.Move(fresh, exe);
                    Process.Start(new ProcessStartInfo(exe, UpdatedSwitch) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe) });
                }
                catch
                {
                    File.Delete(exe);
                    File.Move(old, exe);
                    throw;
                }
            }
            finally { File.Delete(fresh); }
        }

        /// <summary>Deletes the previous version once it has exited.</summary>
        public static void DeleteOld()
        {
            string old = Application.ExecutablePath + ".old";
            for (int i = 0; i < 20 && File.Exists(old); i++)
            {
                try { File.Delete(old); }
                catch (Exception e) when (GameLocator.IsFileError(e)) { Thread.Sleep(500); }
            }
        }
    }
}
