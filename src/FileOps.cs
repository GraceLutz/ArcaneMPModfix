using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;

namespace ModFixer
{
    public struct FolderSize { public long Bytes; public int Files; }

    public sealed class AttributeResult { public int Changed; public int Denied; }

    public static class FileOps
    {
        public static FolderSize Measure(string dir)
        {
            var s = new FolderSize();
            foreach (var f in new DirectoryInfo(dir).GetFiles("*", SearchOption.AllDirectories)) { s.Bytes += f.Length; s.Files++; }
            return s;
        }

        public static string HumanSize(long bytes)
        {
            if (bytes >= 1L << 30) return (bytes / (double)(1L << 30)).ToString("0.0") + " GB";
            if (bytes >= 1L << 20) return (bytes / (double)(1L << 20)).ToString("0.0") + " MB";
            return Math.Max(bytes > 0 ? 1 : 0, bytes / 1024) + " KB";
        }

        /// <summary>
        /// Moves a folder (to a backup or to its right place). On the same drive this is a single rename;
        /// across drives it deletes only after a complete, verified copy.
        /// </summary>
        public static void MoveFolder(string source, string target)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            bool sameVolume = string.Equals(Path.GetPathRoot(Path.GetFullPath(source)), Path.GetPathRoot(Path.GetFullPath(target)), StringComparison.OrdinalIgnoreCase);
            if (sameVolume) { Directory.Move(source, target); return; }

            FolderSize a = Measure(source);
            var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(target)));
            if (drive.AvailableFreeSpace < a.Bytes + (100L << 20))
                throw new IOException("Not enough space on " + drive.Name + " (needed: " + HumanSize(a.Bytes) + "). The original folder was not touched: " + source);
            CopyTree(source, target, null);
            FolderSize b = Measure(target);
            if (a.Bytes != b.Bytes || a.Files != b.Files)
                throw new IOException("The copy does not match the original, so the original folder was not deleted: " + source);
            ClearReadOnly(source);
            Directory.Delete(source, true);
        }

        /// <summary>Copies and overwrites existing files. Skips the file names in skip.</summary>
        public static int CopyTree(string source, string target, ICollection<string> skip)
        {
            int count = 0;
            Directory.CreateDirectory(target);
            foreach (string f in Directory.GetFiles(source))
            {
                string name = Path.GetFileName(f);
                if (skip != null && skip.Contains(name)) continue;
                File.Copy(f, Path.Combine(target, name), true);
                count++;
            }
            foreach (string d in Directory.GetDirectories(source)) count += CopyTree(d, Path.Combine(target, Path.GetFileName(d)), skip);
            return count;
        }

        /// <summary>Creates the Phoenix\Mods folder with exactly this spelling. Existing content is not touched.</summary>
        public static string EnsureModsFolder(GameInstall game)
        {
            string existing = Directory.GetDirectories(game.Phoenix).FirstOrDefault(d => string.Equals(Path.GetFileName(d), "Mods", StringComparison.OrdinalIgnoreCase));
            if (existing == null) { Directory.CreateDirectory(game.Mods); return "created"; }
            if (Path.GetFileName(existing) == "Mods") return "already existed, content kept";

            string temp = Path.Combine(game.Phoenix, "Mods_" + Guid.NewGuid().ToString("N"));
            Directory.Move(existing, temp);
            Directory.Move(temp, game.Mods);
            return "renamed from " + Path.GetFileName(existing);
        }

        /// <summary>
        /// Moves the content of a misplaced Mods folder into the game's real one. What already exists there
        /// is not overwritten but goes to the backup. Returns the number of items moved.
        /// </summary>
        public static int MoveStrayMods(string strayMods, string realMods, string conflictDir)
        {
            int moved = 0;
            foreach (string item in Directory.GetFileSystemEntries(strayMods))
            {
                string name = Path.GetFileName(item), target = Path.Combine(realMods, name);
                bool conflict = Directory.Exists(target) || File.Exists(target);
                if (conflict) target = Path.Combine(conflictDir, name);
                if (Directory.Exists(item)) MoveFolder(item, target);
                else { Directory.CreateDirectory(Path.GetDirectoryName(target)); File.Move(item, target); }
                if (!conflict) moved++;
            }
            if (!Directory.EnumerateFileSystemEntries(strayMods).Any()) Directory.Delete(strayMods);
            return moved;
        }

        /// <summary>Tries to write. Returns null if it works, otherwise the nearest existing folder, which refused it.</summary>
        public static string Unwritable(string dir)
        {
            string at = dir;
            while (!Directory.Exists(at) && Path.GetDirectoryName(at) != null) at = Path.GetDirectoryName(at);
            string probe = Path.Combine(at, "writetest_" + Guid.NewGuid().ToString("N"));
            try { Directory.CreateDirectory(probe); ProbeWrite(probe); Directory.Delete(probe, true); return null; }
            catch (Exception e) when (GameLocator.IsFileError(e))
            {
                try { if (Directory.Exists(probe)) Directory.Delete(probe, true); } catch (Exception x) when (GameLocator.IsFileError(x)) { }
                return at;
            }
        }

        /// <summary>As administrator: creates the download and backup folders and gives the user the right to write there.</summary>
        public static void GiveAccess(string modCache, string backupRoot, SecurityIdentifier user)
        {
            if (!modCache.EndsWith(@"\" + UserFolders.GameFolderName + @"\Mods\" + ModStager.CurseForgeGameId, StringComparison.OrdinalIgnoreCase) || Path.GetFileName(backupRoot) != "HogwartsLegacy_Backup") throw new UnauthorizedAccessException(modCache);
            string documentsGame = Path.GetDirectoryName(Path.GetDirectoryName(modCache));
            foreach (string dir in new[] { documentsGame, backupRoot })
            {
                Directory.CreateDirectory(dir);
                if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0) throw new UnauthorizedAccessException(dir);
                GrantModify(dir, user);
            }
            Directory.CreateDirectory(modCache);
        }

        public static void ProbeWrite(string dir)
        {
            string f = Path.Combine(dir, "writetest_" + Guid.NewGuid().ToString("N") + ".tmp");
            File.WriteAllText(f, "test");
            File.Delete(f);
        }

        /// <summary>Clears the read-only flag on the folder and everything in it. Does not follow junctions.</summary>
        public static AttributeResult ClearReadOnly(string root)
        {
            var r = new AttributeResult();
            var stack = new Stack<DirectoryInfo>();
            stack.Push(new DirectoryInfo(root));
            while (stack.Count > 0)
            {
                DirectoryInfo dir = stack.Pop();
                ClearOne(dir, r);
                FileSystemInfo[] children;
                try { children = dir.GetFileSystemInfos(); }
                catch (UnauthorizedAccessException) { r.Denied++; continue; }
                foreach (FileSystemInfo c in children)
                {
                    var sub = c as DirectoryInfo;
                    if (sub == null) ClearOne(c, r);
                    else if ((sub.Attributes & FileAttributes.ReparsePoint) == 0) stack.Push(sub);
                }
            }
            return r;
        }

        static void ClearOne(FileSystemInfo item, AttributeResult r)
        {
            if ((item.Attributes & FileAttributes.ReadOnly) == 0) return;
            try { item.Attributes &= ~FileAttributes.ReadOnly; r.Changed++; }
            catch (UnauthorizedAccessException) { r.Denied++; }
        }

        /// <summary>Gives the user modify rights on the Mods folder (only needed when run as administrator).</summary>
        public static void GrantModify(string dir, SecurityIdentifier user)
        {
            DirectorySecurity acl = Directory.GetAccessControl(dir);
            acl.AddAccessRule(new FileSystemAccessRule(user, FileSystemRights.Modify, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            Directory.SetAccessControl(dir, acl);
        }
    }

    public sealed class BackupSet
    {
        public string Dir;
        public string AppData { get { return Path.Combine(Dir, "AppData"); } }
        public string Documents { get { return Path.Combine(Dir, "Documents"); } }

        // These files hold the mod manager's state; restoring them would bring the error back.
        static readonly HashSet<string> ModState = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "ModOperations.sav", "ModTutorial.sav" };

        public static BackupSet New(UserFolders user)
        {
            return new BackupSet { Dir = Path.Combine(user.BackupRoot, DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss")) };
        }

        /// <summary>Moves the mod manager's records to this backup, so the game does not take deleted mods for installed ones.</summary>
        public int TakeModState(UserFolders user)
        {
            var records = new[] { new { Dir = Path.Combine(user.AppDataGame, "Mods", "UserData"), Name = "library.json" }, new { Dir = Path.Combine(user.AppDataGame, "Saved"), Name = "ModOperations.sav" } };
            List<string> files = records.Where(r => Directory.Exists(r.Dir)).SelectMany(r => Directory.GetFiles(r.Dir, r.Name, SearchOption.AllDirectories)).ToList();
            foreach (string file in files)
            {
                string target = Path.Combine(AppData, file.Substring(user.AppDataGame.Length + 1));
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                File.Move(file, target);
            }
            return files.Count;
        }

        /// <summary>Backups that contain saves to restore, newest first.</summary>
        public static List<BackupSet> WithSaves(UserFolders user)
        {
            if (!Directory.Exists(user.BackupRoot)) return new List<BackupSet>();
            return Directory.GetDirectories(user.BackupRoot).OrderByDescending(d => Path.GetFileName(d))
                .Select(d => new BackupSet { Dir = d }).Where(b => b.SaveFiles().Count > 0).ToList();
        }

        public List<FileInfo> SaveFiles()
        {
            return SaveDirs().SelectMany(d => new DirectoryInfo(d).GetFiles("*.sav", SearchOption.AllDirectories)).Where(f => !ModState.Contains(f.Name)).ToList();
        }

        List<string> SaveDirs()
        {
            return new[] { AppData, Documents }.Where(Directory.Exists).SelectMany(p => Directory.GetDirectories(p, "SaveGames", SearchOption.AllDirectories)).ToList();
        }

        /// <summary>Copies the saves back. The current ones are set aside first, and the backup is kept.</summary>
        public int RestoreSaves(UserFolders user)
        {
            int count = 0;
            string safety = Path.Combine(user.BackupRoot, DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss") + "_before_restore");
            foreach (string dir in SaveDirs())
            {
                bool fromAppData = dir.StartsWith(AppData + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
                string rel = dir.Substring((fromAppData ? AppData : Documents).Length + 1);
                string target = Path.Combine(fromAppData ? user.AppDataGame : user.DocumentsGame, rel);
                if (Directory.Exists(target)) FileOps.CopyTree(target, Path.Combine(safety, fromAppData ? "AppData" : "Documents", rel), null);
                count += FileOps.CopyTree(dir, target, ModState);
            }
            return count;
        }
    }
}
