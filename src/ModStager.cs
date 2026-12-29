using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace ModFixer
{
    /// <summary>A mod that ArcaneMP's log reports as missing from Phoenix\Mods.</summary>
    public sealed class MissingMod
    {
        public string Name, Id, Folder, FileId;
    }

    public sealed class CachedMod { public decimal FileId; public string Source, Folder; }

    public sealed class StageItem { public string Name, Folder, Source; public long Bytes; }

    public sealed class StagePlan
    {
        public List<StageItem> ToCopy = new List<StageItem>();
        public List<string> NotDownloaded = new List<string>();
        public int AlreadyInPlace;
        public long Bytes { get { return ToCopy.Sum(i => i.Bytes); } }
        public int Total { get { return ToCopy.Count + NotDownloaded.Count + AlreadyInPlace; } }
    }

    /// <summary>
    /// The direct fix for Error_ModStageFailed: copies the downloaded mods from the CurseForge cache
    /// (...\Mods\87986\modid_fileid) into the game's Phoenix\Mods\modname folder.
    /// </summary>
    public static class ModStager
    {
        public const string CurseForgeGameId = "87986";
        static readonly Regex CacheDirName = new Regex(@"^(\d+)_(\d+)$");
        static readonly Regex SafeFolder = new Regex(@"^\w[\w \-+&'().]*$");

        /// <summary>Possible cache locations; the backup of an earlier full repair comes last.</summary>
        public static List<string> CacheRoots(UserFolders user, GameInstall game, IEnumerable<string> fromLog)
        {
            var bases = new List<string>
            {
                user.DocumentsGame,
                Path.Combine(user.Profile, "Documents", UserFolders.GameFolderName),
                Path.Combine(user.Profile, "OneDrive", "Documents", UserFolders.GameFolderName),
                Path.Combine(user.Profile, "OneDrive", "Dokumentumok", UserFolders.GameFolderName),
                user.AppDataGame,
                Path.Combine(user.AppDataGame, "Saved"),
                game.Root,
                game.Phoenix
            };
            if (Directory.Exists(user.BackupRoot))
                bases.AddRange(Directory.GetDirectories(user.BackupRoot).OrderByDescending(d => d).Select(d => new BackupSet { Dir = d }.Documents));

            return fromLog.Select(Path.GetFullPath).Concat(bases.Select(b => Path.Combine(b, "Mods", CurseForgeGameId)))
                .Distinct(StringComparer.OrdinalIgnoreCase).Where(Directory.Exists).ToList();
        }

        public static StagePlan Plan(LogResult log, UserFolders user, GameInstall game)
        {
            var plan = new StagePlan();
            if (log == null) return plan;

            Dictionary<string, CachedMod> cached = Cached(CacheRoots(user, game, log.CacheRoots));
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (log.ErrorCode != null && log.ErrorCode.StartsWith("Error_ModStageFailed"))
            {
                // If the log does not list the mods, every downloaded mod in the cache counts.
                IEnumerable<MissingMod> mods = log.Missing.Count > 0 ? log.Missing : cached.Select(c => new MissingMod { Id = c.Key, Name = c.Value.Folder, FileId = "0" });
                foreach (MissingMod mod in mods)
                {
                    CachedMod copy;
                    // A mod may have been updated since the error was logged, so the newest downloaded copy counts.
                    string source = cached.TryGetValue(mod.Id, out copy) && copy.FileId >= decimal.Parse(mod.FileId) ? copy.Source : null;
                    string folder = mod.Folder ?? (source == null ? null : copy.Folder);
                    if (folder != null && !SafeFolder.IsMatch(folder)) folder = null; // the name comes from the log and must not contain a path
                    if (folder != null) seen.Add(folder);

                    string target = folder == null ? null : Path.Combine(game.Mods, folder);
                    if (target != null && Directory.Exists(target) && (source == null ? PluginDir(target) != null : SameContent(source, target))) plan.AlreadyInPlace++;
                    else if (source == null || folder == null) plan.NotDownloaded.Add(mod.Name + " (" + mod.Id + ")");
                    else plan.ToCopy.Add(Item(mod.Name, folder, source));
                }
            }

            // Half-copied leftovers, and folders ArcaneMP could not replace because it had them open itself.
            foreach (string folder in Suspects(log, game).Where(f => !seen.Contains(f)))
            {
                CachedMod copy = cached.Values.FirstOrDefault(c => string.Equals(c.Folder, folder, StringComparison.OrdinalIgnoreCase));
                string target = Path.Combine(game.Mods, folder);
                if (copy == null) continue;
                if (Directory.Exists(target) && SameContent(copy.Source, target)) plan.AlreadyInPlace++;
                else plan.ToCopy.Add(Item(folder, folder, copy.Source));
            }
            return plan;
        }

        /// <summary>Folders in Phoenix\Mods that are incomplete or that ArcaneMP could not replace.</summary>
        public static List<string> Suspects(LogResult log, GameInstall game)
        {
            IEnumerable<string> incomplete = Directory.Exists(game.Mods) ? Directory.GetDirectories(game.Mods).Where(d => PluginDir(d) == null).Select(Path.GetFileName) : new string[0];
            return (log == null ? incomplete : log.Blocked.Concat(incomplete)).Where(f => SafeFolder.IsMatch(f)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        static StageItem Item(string name, string folder, string source) { return new StageItem { Name = name, Folder = folder, Source = source, Bytes = FileOps.Measure(source).Bytes }; }

        /// <summary>
        /// Copies to a temporary folder first and puts only complete, verified copies into Mods.
        /// A different or incomplete copy that is already there goes to the backup.
        /// </summary>
        public static void Copy(StagePlan plan, GameInstall game, string replacedDir, Action<int> progress)
        {
            var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(game.Root)));
            if (drive.AvailableFreeSpace < plan.Bytes + (200L << 20))
                throw new IOException("Not enough space for the mods on drive " + drive.Name + ". Needed: " + FileOps.HumanSize(plan.Bytes) + ", free: " + FileOps.HumanSize(drive.AvailableFreeSpace) + ". This is probably what causes the error, free up some space.");

            string temp = Path.Combine(game.Phoenix, "ModFixer_temp");
            if (Directory.Exists(temp)) Directory.Delete(temp, true);
            try
            {
                for (int i = 0; i < plan.ToCopy.Count; i++)
                {
                    StageItem item = plan.ToCopy[i];
                    string part = Path.Combine(temp, item.Folder), target = Path.Combine(game.Mods, item.Folder);
                    FileOps.CopyTree(item.Source, part, null);
                    if (!SameContent(item.Source, part)) throw new IOException("Bad copy: " + item.Name);
                    FileOps.ClearReadOnly(part);
                    if (Directory.Exists(target)) FileOps.MoveFolder(target, Path.Combine(replacedDir, item.Folder));
                    Directory.Move(part, target);
                    progress(i + 1);
                }
            }
            finally { if (Directory.Exists(temp)) Directory.Delete(temp, true); }
        }

        internal static bool SplitCacheName(string dir, out string id, out decimal file)
        {
            Match m = CacheDirName.Match(Path.GetFileName(dir));
            id = m.Groups[1].Value;
            file = 0;
            return m.Success && decimal.TryParse(m.Groups[2].Value, out file);
        }

        internal static Dictionary<string, CachedMod> Cached(IEnumerable<string> roots)
        {
            var newest = new Dictionary<string, CachedMod>();
            foreach (string dir in roots.SelectMany(Directory.GetDirectories))
            {
                string id; decimal file; CachedMod known;
                if (!SplitCacheName(dir, out id, out file) || newest.TryGetValue(id, out known) && known.FileId >= file) continue;
                string source = PluginDir(dir);
                if (source != null) newest[id] = new CachedMod { FileId = file, Source = source, Folder = PluginName(source) };
            }
            return newest;
        }

        /// <summary>The folder that holds the .uplugin: the folder itself or a direct subfolder.</summary>
        internal static string PluginDir(string dir)
        {
            if (!Directory.Exists(dir)) return null;
            return new[] { dir }.Concat(Directory.GetDirectories(dir)).FirstOrDefault(d => Directory.GetFiles(d, "*.uplugin").Length > 0);
        }

        static string PluginName(string dir) { return Path.GetFileNameWithoutExtension(Directory.GetFiles(dir, "*.uplugin")[0]); }

        static bool SameContent(string a, string b) { return Listing(a).SetEquals(Listing(b)); }

        static HashSet<string> Listing(string dir)
        {
            int skip = new DirectoryInfo(dir).FullName.Length;
            return new HashSet<string>(new DirectoryInfo(dir).GetFiles("*", SearchOption.AllDirectories).Select(f => f.FullName.Substring(skip) + "|" + f.Length), StringComparer.OrdinalIgnoreCase);
        }
    }
}
