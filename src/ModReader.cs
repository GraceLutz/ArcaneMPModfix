using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace ModFixer
{
    public sealed class LogResult
    {
        public string File;
        public string ErrorCode;                                  // pl. Error_ModStageFailed (3)
        public List<string> Problems = new List<string>();        // mod lines with errors or warnings
        public List<string> Info = new List<string>();            // other mod lines
        public List<string> ModIds = new List<string>();          // CurseForge project IDs from the log
        public List<MissingMod> Missing = new List<MissingMod>(); // downloaded mods missing from Phoenix/Mods
        public List<string> Blocked = new List<string>();         // mod folders ArcaneMP could not replace
        public List<string> CacheRoots = new List<string>();      // path of the cache, if the log mentions it
        public bool DiskFull;                                     // set when the last attempt ran out of disk space
        public string LibraryError;                               // set when the mod library did not load in the last attempt, e.g. CF Error 3 (FailedToInitialize)
        public string NetworkError;                               // set when CurseForge could not be reached in the last attempt
        public string AccessError;                                // set when CurseForge could not use the download folder in the last attempt
        public List<SpaceNeed> NoSpace = new List<SpaceNeed>();   // downloads that did not fit
    }

    public sealed class SpaceNeed { public string Name, Dir, Id; public long Bytes; public decimal FileId; }

    /// <summary>Reads the mod error from ArcaneMP's log and lists the installed mods. Changes nothing.</summary>
    public static class ModReader
    {
        static readonly Regex ModLine = new Regex(@"ModSync|ModLiveMount|ApplyModConfig|Error_Mod|CurseForge|required mod|blessed mod|staging|disk space|Phoenix[\\/]+Mods", RegexOptions.IgnoreCase);
        static readonly Regex ProblemLine = new Regex(@"\[(error|critical|warning|warn)\]|fail|couldn't|could not|cannot|can't|Error_|denied|timed out", RegexOptions.IgnoreCase);
        static readonly Regex Code = new Regex(@"returned\s+(Error_\w+(?:\s*\(\d+\))?)|(Error_Mod\w+(?:\s*\(\d+\))?)");
        // A 5-8 digit number that is not part of a path, decimal, size or duration.
        static readonly Regex ModId = new Regex(@"(?<![\w.\\/:-])(\d{5,8})(?![\w\\/:-]|\.\d|\s*(?:bytes?|[KMG]i?B|B|ms|s|sec)\b)", RegexOptions.IgnoreCase);

        // Casual Professor Attire (1341446): Phoenix/Mods/CasualProfessorAttire is missing for installed file 6986408: ...
        static readonly Regex MissingLine = new Regex(@"(?<name>\S.*?)\s*\((?<id>\d+)\):\s*Phoenix[\\/]Mods[\\/](?<folder>[^\\/:;]+?) is (?:(?!installed file).)*installed file (?<file>\d+)", RegexOptions.IgnoreCase);
        // Couldn't copy Casual Professor Attire into C:\...\Phoenix\Mods\CasualProfessorAttire: ... is open in ArcaneMP Launcher.
        static readonly Regex BlockedCopy = new Regex(@"couldn't copy [^;]*?[\\/]Phoenix[\\/]+Mods[\\/]+(?<folder>[^\\/:;]+):", RegexOptions.IgnoreCase);
        // Not enough disk space for Female Face 1 Edit: needs 305 MB, 237 MB free in C:/Users/.../Mods/87986
        static readonly Regex NoRoom = new Regex(@"not enough disk space for (?<name>.+?): needs (?<size>\d+(?:[.,]\d+)?) (?<unit>[KMGT])i?B.*? free in (?<dir>[A-Za-z]:[\\/][^;""<>|*?]*)", RegexOptions.IgnoreCase);
        // Female Face 1 Edit (1229345): failed, latest file 6352540, installed none, not enough disk space, ...
        static readonly Regex NoRoomId = new Regex(@"\((?<id>\d+)\): failed, latest file (?<file>\d+),[^;]*?not enough disk space", RegexOptions.IgnoreCase);
        static readonly Regex Prefix = new Regex(@"^(\s*\[[^\]]*\])+\s*");
        static readonly Regex CacheRoot = new Regex(@"[A-Za-z]:[\\/][^'""<>|*?\r\n]*?[\\/]87986(?=[\\/'""\s]|$)");

        public static LogResult ReadLogs(string arcaneDir)
        {
            if (arcaneDir == null) return null;
            string main = ArcaneLocator.LogPath(arcaneDir);
            LogResult first = null;
            // The log rotates at 10 MB, so the error may be in the previous file.
            foreach (string f in new[] { main, Path.Combine(Path.GetDirectoryName(main), "ArcaneMP.1.log") })
            {
                if (!File.Exists(f)) continue;
                LogResult r = Parse(ReadShared(f));
                r.File = f;
                if (r.Problems.Count > 0) return r;
                first = first ?? r;
            }
            return first;
        }

        public static LogResult Parse(IEnumerable<string> lines)
        {
            var r = new LogResult();
            // A log can reach 10 MB, so the expensive expressions only run on lines that may match.
            var problems = new LatestLines(); var info = new LatestLines(); var ids = new LatestLines();
            var missingById = new Dictionary<string, MissingMod>();
            foreach (string raw in lines)
            {
                string line = raw.Trim();
                if (line.Contains(ModStager.CurseForgeGameId))
                {
                    Match cache = CacheRoot.Match(line);
                    if (cache.Success && !r.CacheRoots.Contains(cache.Value)) r.CacheRoots.Add(cache.Value);
                }
                if (!ModLine.IsMatch(line)) continue;

                if (line.IndexOf("copy", StringComparison.OrdinalIgnoreCase) >= 0)
                    foreach (Match m in BlockedCopy.Matches(line))
                        if (!r.Blocked.Contains(m.Groups["folder"].Value)) r.Blocked.Add(m.Groups["folder"].Value);

                List<Match> missing = line.IndexOf("installed file", StringComparison.OrdinalIgnoreCase) < 0 ? new List<Match>() : MissingLine.Matches(Prefix.Replace(line, "")).Cast<Match>().ToList();
                foreach (Match m in missing)
                {
                    missingById[m.Groups["id"].Value] = new MissingMod { Name = Regex.Replace(m.Groups["name"].Value, @"^.*(?:;|mod\(s\):?)\s*", ""), Id = m.Groups["id"].Value, Folder = m.Groups["folder"].Value, FileId = m.Groups["file"].Value };
                }
                if (missing.Count > 0 && !Code.IsMatch(line)) continue; // these are summarised separately
                bool problem = ProblemLine.IsMatch(line) || line.IndexOf("not enough disk space", StringComparison.OrdinalIgnoreCase) >= 0;
                (problem ? problems : info).Add(ModNumbers.Replace(Stamp.Replace(line, ""), "#"), line);

                Match code = Code.Match(line);
                if (code.Success) r.ErrorCode = code.Groups[1].Success ? code.Groups[1].Value : code.Groups[2].Value;
                ReadAttempt(line, r);
                foreach (Match id in ModId.Matches(line)) ids.Add(id.Groups[1].Value, id.Groups[1].Value);
            }
            r.Problems = problems.Last(MaxLines);
            r.Info = info.Last(5);
            r.ModIds = ids.Last(200);
            r.Missing = missingById.Values.ToList();
            return r;
        }

        static void ReadAttempt(string line, LogResult r)
        {
            bool full = Regex.IsMatch(line, @"disk space|not enough space|no space", RegexOptions.IgnoreCase);
            if (!full && Regex.IsMatch(line, @"mod-sync begin|ApplyModConfig returned", RegexOptions.IgnoreCase)) { r.DiskFull = false; r.NoSpace.Clear(); r.LibraryError = null; r.NetworkError = null; r.AccessError = null; } // a new attempt starts, or this one got past the downloads
            if (Regex.IsMatch(line, @"FailedToInitialize|mod library|GetInstalledMods", RegexOptions.IgnoreCase))
            {
                Match code = Regex.Match(line, @"CF Error \d+ \(\w+\)");
                r.LibraryError = code.Success ? code.Value : r.LibraryError ?? "GetInstalledMods";
            }
            if (Regex.IsMatch(line, @"server ?unreachable|did not answer|no download progress", RegexOptions.IgnoreCase))
            {
                Match code = Regex.Match(line, @"CF Error \d+ \(\w+\)");
                r.NetworkError = code.Success ? code.Value + ", serverUnreachable" : r.NetworkError ?? "serverUnreachable";
            }
            if (Regex.IsMatch(line, @"free-space check failed|\(FileSystemError\)", RegexOptions.IgnoreCase)) r.AccessError = "CF Error 2 (FileSystemError)";
            if (!full) return;
            r.DiskFull = true;
            foreach (Match m in NoRoom.Matches(line))
            {
                string name = m.Groups["name"].Value;
                double size = double.Parse(m.Groups["size"].Value.Replace(',', '.'), CultureInfo.InvariantCulture);
                r.NoSpace.RemoveAll(n => n.Name == name);
                r.NoSpace.Add(new SpaceNeed { Name = name, Dir = m.Groups["dir"].Value.Trim(), Bytes = (long)(size * Math.Pow(1024, "KMGT".IndexOf(char.ToUpperInvariant(m.Groups["unit"].Value[0])) + 1)) });
            }
            foreach (Match m in NoRoomId.Matches(line))
            {
                SpaceNeed need = r.NoSpace.LastOrDefault(n => n.Id == null && line.Substring(0, m.Index).TrimEnd().EndsWith(n.Name, StringComparison.Ordinal));
                if (need != null) { need.Id = m.Groups["id"].Value; need.FileId = decimal.Parse(m.Groups["file"].Value); }
            }
        }

        static readonly Regex ModNumbers = new Regex(@"(?:(?:Mod )?#\d+[,\s]*)+"); // the same line for a hundred mods counts once
        static readonly Regex Stamp = new Regex(@"^(\[[\d:., \-T]+\]\s*)+");

        /// <summary>Keeps only the last of repeated lines (ignoring the timestamp), in order of appearance.</summary>
        sealed class LatestLines
        {
            readonly Dictionary<string, KeyValuePair<int, string>> items = new Dictionary<string, KeyValuePair<int, string>>();
            int count;

            public void Add(string key, string line) { items[key] = new KeyValuePair<int, string>(count++, line); }

            public List<string> Last(int max) { return items.Values.OrderByDescending(v => v.Key).Take(max).OrderBy(v => v.Key).Select(v => v.Value).ToList(); }
        }

        internal static IEnumerable<string> ReadShared(string file)
        {
            using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var sr = new StreamReader(fs, Encoding.UTF8))
                for (string l; (l = sr.ReadLine()) != null;) yield return l;
        }

        /// <summary>Name, version and size of the mods in the Mods folder.</summary>
        public static List<string> ListMods(string modsDir)
        {
            var result = new List<string>();
            if (!Directory.Exists(modsDir)) return result;
            foreach (string dir in Directory.GetDirectories(modsDir).OrderBy(d => d))
            {
                string name = Path.GetFileName(dir);
                try
                {
                    if (name == ModStager.CurseForgeGameId)
                    {
                        result.Add(name + "  -  cache of downloaded mods: " + Directory.GetDirectories(dir).Length + " mod(s)  (" + FileOps.HumanSize(FileOps.Measure(dir).Bytes) + ")");
                        continue;
                    }
                    string plugin = Directory.GetFiles(dir, "*.uplugin", SearchOption.AllDirectories).FirstOrDefault();
                    string size = FileOps.HumanSize(FileOps.Measure(dir).Bytes);
                    if (plugin == null) { result.Add(name + "  (" + size + ", no .uplugin file inside, may be incomplete)"); continue; }
                    string json = File.ReadAllText(plugin);
                    string friendly = Field(json, "FriendlyName") ?? Path.GetFileNameWithoutExtension(plugin);
                    string version = Field(json, "VersionName");
                    result.Add(name + "  -  " + friendly + (string.IsNullOrEmpty(version) ? "" : " " + version) + "  (" + size + ")");
                }
                catch (Exception e) when (GameLocator.IsFileError(e)) { result.Add(name + "  (cannot be read: " + e.Message + ")"); }
            }
            return result;
        }

        static string Field(string json, string key)
        {
            Match m = Regex.Match(json, "\"" + key + "\"\\s*:\\s*\"([^\"]*)\"");
            return m.Success && m.Groups[1].Value.Length > 0 ? m.Groups[1].Value : null;
        }

        /// <summary>The full report that can be sent in. It does not contain the user name.</summary>
        public static string BuildReport(UserFolders user, GameInstall game, string arcaneDir)
        {
            var sb = new StringBuilder();
            sb.AppendLine("=== MOD ERROR REPORT (" + DateTime.Now.ToString("yyyy-MM-dd HH:mm") + ") ===");
            sb.AppendLine("Program version: " + Updater.Current);

            List<string> blocked = FolderProtection.Blocked(game, arcaneDir);
            LogResult log = null;
            string logError = null;
            try { log = ReadLogs(arcaneDir); }
            catch (Exception e) when (GameLocator.IsFileError(e)) { logError = e.Message; }

            if (ArcaneLocator.GarbledPath(arcaneDir, Encoding.Default)) sb.AppendLine("WARNING: ArcaneMP does not start from this folder because of a letter in its path (such as ő or ű): " + arcaneDir + ". The automatic fix moves it to C:\\ArcaneMP.");
            List<string> denied = user.MustBeWritable.Select(FileOps.Unwritable).Where(x => x != null).Distinct().ToList();
            if (denied.Count > 0) sb.AppendLine("WARNING: Windows or an antivirus does not let this program write here: " + string.Join(", ", denied) + ". The automatic fix tries to repair it.");
            List<string> broken = new List<string>();
            try { broken = ArcaneLocator.BrokenConfigs(arcaneDir); }
            catch (Exception e) when (GameLocator.IsFileError(e)) { }
            if (broken.Count > 0) sb.AppendLine("WARNING: ArcaneMP's settings file is damaged, so ArcaneMP does not start: " + string.Join(", ", broken.Select(Path.GetFileName)) + ". The automatic fix repairs it.");

            if (logError != null) sb.AppendLine("The log cannot be read: " + logError);
            else if (arcaneDir == null) sb.AppendLine("The ArcaneMP folder was not found, so the log cannot be read. Use the Browse button above to select the folder that contains ArcaneMPLauncher.exe.");
            else if (log == null) sb.AppendLine("There is no log file here: " + ArcaneLocator.LogPath(arcaneDir));
            else
            {
                sb.AppendLine("Log: " + log.File);
                sb.AppendLine("Last error code: " + (log.DiskFull ? "no free disk space" : log.LibraryError ?? log.AccessError ?? log.NetworkError ?? log.ErrorCode ?? "none in the log"));
                string hint = Explain(log, blocked.Count > 0);
                if (hint != null) sb.AppendLine("Meaning: " + hint);
                sb.AppendLine();
                if (log.Missing.Count > 0) AppendMissing(sb, log, user, game);
                else sb.AppendLine("Mod IDs in the log (CurseForge): " + (log.ModIds.Count == 0 ? "none found" : string.Join(", ", log.ModIds.Take(MaxLines)) + (log.ModIds.Count > MaxLines ? " and " + (log.ModIds.Count - MaxLines) + " more" : "")));
                Section(sb, "Mod errors in the log", log.Problems, "no mod errors in the log");
                if (log.Info.Count > 0) Section(sb, "Other mod lines", log.Info, "");
            }

            if (game != null)
            {
                Section(sb, "Mods in " + game.Mods, ListMods(game.Mods), Directory.Exists(game.Mods) ? "the folder is empty" : "the folder does not exist");
                int off = ModSwitch.Off(game).Count;
                if (off > 0) sb.AppendLine("Turned-off mods: " + off + " (" + ModSwitch.OffDir(game) + ")");
                List<string> foreign = GameLocator.ForeignFiles(game);
                if (foreign.Count > 0) sb.AppendLine("Files of other tools beside the game's exe (they can keep ArcaneMP from starting): " + string.Join(", ", foreign.Select(Path.GetFileName)));
                string parked = Path.Combine(game.Phoenix, "ArcaneMP-ParkedMods");
                if (Directory.Exists(parked)) sb.AppendLine("Moved aside by ArcaneMP: " + Directory.GetDirectories(parked).Length + " (" + parked + ")");
                foreach (string stray in GameLocator.StrayModsFolders(game))
                    Section(sb, "MISPLACED mods (the fix moves them to the game): " + stray, ListMods(stray), "");
                sb.AppendLine();
                AppendSpace(sb, "game", game.Root);
                List<string> old = OldMods.Find(log, user, game);
                if (old.Count > 0) sb.AppendLine("Old mod copies the automatic fix can delete: " + old.Count + " (" + FileOps.HumanSize(old.Sum(o => FileOps.Measure(o).Bytes)) + ")");
            }
            string docMods = Path.Combine(user.DocumentsGame, "Mods");
            if (Directory.Exists(docMods)) Section(sb, "Mods in " + docMods, ListMods(docMods), "the folder is empty");
            AppendSpace(sb, "Documents", user.Documents);

            if (FolderProtection.OnOneDrive(user)) sb.AppendLine("Documents is on OneDrive. OneDrive is running: " + (FolderProtection.OneDriveRunning() ? "yes" : "NO"));

            if (blocked.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("WARNING: Windows \"Controlled folder access\" (ransomware protection) is ON.");
                sb.AppendLine("The automatic fix can add these programs to the allowed ones: " + string.Join(", ", blocked.Select(Path.GetFileName).Distinct()));
            }
            else if (FolderProtection.On()) sb.AppendLine("Windows ransomware protection is on, ArcaneMP is allowed in it.");
            return Anonymize(sb.ToString(), user);
        }

        static void AppendMissing(StringBuilder sb, LogResult log, UserFolders user, GameInstall game)
        {
            const int shown = 8;
            sb.AppendLine("Missing or incomplete mods according to the log: " + log.Missing.Count);
            foreach (MissingMod m in log.Missing.Take(shown)) sb.AppendLine("  " + m.Name + " (" + m.Id + ")  ->  Phoenix\\Mods\\" + m.Folder);
            if (log.Missing.Count > shown) sb.AppendLine("  ... and " + (log.Missing.Count - shown) + " more");
            if (game == null) return;

            StagePlan plan = ModStager.Plan(log, user, game);
            sb.AppendLine("Downloaded, only need to be copied: " + plan.ToCopy.Count + " (" + FileOps.HumanSize(plan.Bytes) + ")");
            sb.AppendLine("Already in place: " + plan.AlreadyInPlace + ", not downloaded: " + plan.NotDownloaded.Count);
        }

        public static string Explain(LogResult log, bool blocked)
        {
            string all = string.Join("\n", log.Problems);
            Func<string, bool> has = p => Regex.IsMatch(all, p, RegexOptions.IgnoreCase);
            if (log.DiskFull) return "the drive is full, so a mod could not be downloaded. The automatic fix deletes the old mod copies to make room.";
            if (log.LibraryError != null) return blocked ? "the mod library did not load, most likely because Windows ransomware protection keeps ArcaneMP from writing to the Documents folder. The automatic fix adds ArcaneMP to the allowed programs." : "the mod library did not load, so ArcaneMP could not check any mod. The automatic fix restarts ArcaneMP. If the error comes back, the full repair resets the mod manager.";
            if (log.AccessError != null) return "ArcaneMP cannot use the folder the mods are downloaded to (Documents\\Hogwarts Legacy\\Mods). This is a permission problem, not a lack of space. The automatic fix creates the folder and repairs the permission.";
            if (log.NetworkError != null) return "CurseForge did not answer, so the download stopped. The mods downloaded so far are kept: join again, and only the missing ones are downloaded.";
            if (has(@"unstage queue|mods to remove on the next start")) return "ArcaneMP could not write the list of mods to remove.";
            if (log.Blocked.Count > 0 && has(@"is open in")) return "ArcaneMP still had the mod files open, so replacing them stopped halfway. The automatic fix closes ArcaneMP and completes these mods.";
            if (log.ErrorCode != null && log.ErrorCode.StartsWith("Error_ModStageFailed")) return "the downloaded mods never reached the game's Phoenix\\Mods folder. The automatic fix puts them there.";
            if (has(@"timed out")) return "CurseForge did not answer, so the download stopped. The mods downloaded so far are kept: join again, and only the missing ones are downloaded.";
            return null;
        }

        const int MaxLines = 10; // so the report fits into a chat message

        static void Section(StringBuilder sb, string title, List<string> lines, string empty)
        {
            sb.AppendLine();
            sb.AppendLine(title + ":");
            if (lines.Count == 0) sb.AppendLine("  " + empty);
            foreach (string l in lines.Take(MaxLines)) sb.AppendLine("  " + (l.Length > 400 ? l.Substring(0, 400) + "..." : l));
            if (lines.Count > MaxLines) sb.AppendLine("  ... and " + (lines.Count - MaxLines) + " more");
        }

        static void AppendSpace(StringBuilder sb, string what, string path)
        {
            try { sb.AppendLine("Free space (" + what + "): " + FileOps.HumanSize(new DriveInfo(Path.GetPathRoot(path)).AvailableFreeSpace)); }
            catch (Exception e) when (GameLocator.IsFileError(e)) { }
        }

        public static string Anonymize(string text, UserFolders user)
        {
            foreach (string sep in new[] { @"\", @"\\", "/" })
                text = Regex.Replace(text, Regex.Escape(user.Profile.Replace(@"\", sep)), "%USERPROFILE%", RegexOptions.IgnoreCase);
            return text;
        }
    }
}
