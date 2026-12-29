using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ModFixer
{
    /// <summary>Turns the installed mods off and on by moving them between Phoenix\Mods and a folder beside it. Deletes nothing.</summary>
    public static class ModSwitch
    {
        const string OldCopies = "_old";

        public static string OffDir(GameInstall game) { return Path.Combine(game.Phoenix, "ModFixer-DisabledMods"); } // same name in both language versions of this program

        internal static string OldDir(GameInstall game) { return Path.Combine(OffDir(game), OldCopies); }

        public static List<string> On(GameInstall game) { return Names(game.Mods); }

        /// <summary>Turned-off mods that are not in Phoenix\Mods right now.</summary>
        public static List<string> Off(GameInstall game) { return Names(OffDir(game)).Except(On(game), StringComparer.OrdinalIgnoreCase).ToList(); }

        public static int TurnOff(GameInstall game)
        {
            string off = OffDir(game);
            Prepare(game);
            List<string> names = On(game);
            string old = Path.Combine(off, OldCopies, DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss"));
            foreach (string name in names)
            {
                string target = Path.Combine(off, name);
                if (Exists(target)) Move(target, Path.Combine(old, name)); // the newest copy stays usable, the older one is set aside
                Move(Path.Combine(game.Mods, name), target);
            }
            return names.Count;
        }

        public static int TurnOn(GameInstall game)
        {
            string off = OffDir(game);
            FileOps.EnsureModsFolder(game);
            Prepare(game);
            List<string> names = Off(game);
            foreach (string name in names) Move(Path.Combine(off, name), Path.Combine(game.Mods, name));
            if (!Directory.EnumerateFileSystemEntries(off).Any()) Directory.Delete(off);
            return names.Count;
        }

        /// <summary>Sets mods aside for good, so that ArcaneMP can install them from scratch.</summary>
        public static int SetAside(GameInstall game, IEnumerable<string> names)
        {
            List<string> present = names.Where(n => Exists(Path.Combine(game.Mods, n))).ToList();
            string old = Path.Combine(OffDir(game), OldCopies, DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss"));
            foreach (string name in present) Move(Path.Combine(game.Mods, name), Path.Combine(old, name));
            return present.Count;
        }

        /// <summary>Turned-off copies that stayed because the game already had these mods.</summary>
        public static int LeftOver(GameInstall game) { return Names(OffDir(game)).Count; }

        public static void Prepare(GameInstall game)
        {
            Directory.CreateDirectory(OffDir(game));
            FileOps.ProbeWrite(OffDir(game)); // a missing write permission has to show up here, before anything is moved
            FileOps.ProbeWrite(game.Mods);
        }

        static List<string> Names(string dir)
        {
            if (!Directory.Exists(dir)) return new List<string>();
            return Directory.GetFileSystemEntries(dir).Select(Path.GetFileName).Where(n => n != OldCopies).ToList();
        }

        static bool Exists(string path) { return Directory.Exists(path) || File.Exists(path); }

        static void Move(string from, string to)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(to));
            if (Directory.Exists(from)) Directory.Move(from, to); else File.Move(from, to);
        }
    }
}
