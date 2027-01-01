using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Principal;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ModFixer
{
    public sealed class MainForm : Form
    {
        const string Title = "Hogwarts Legacy Mod Fixer", FixText = "Automatic fix",
            ModsOffText = "Turn mods off", ModsOnText = "Turn mods back on",
            NoGameText = "Set the game folder with the Browse button first.";
        static readonly Color Bg = Color.FromArgb(23, 21, 32), Panel = Color.FromArgb(34, 31, 47), Gold = Color.FromArgb(222, 184, 92),
            Light = Color.FromArgb(236, 232, 222), Dim = Color.FromArgb(160, 154, 172), Good = Color.FromArgb(120, 205, 130), Bad = Color.FromArgb(240, 120, 110);
        static readonly string[] BlockingProcesses = { "HogwartsLegacy", "ArcaneMPLauncher" };

        enum State { Waiting, Running, Done, Failed }

        readonly UserFolders user = UserFolders.Current();
        List<GameInstall> installs = new List<GameInstall>();
        GameInstall game;
        string arcaneDir;
        bool busy, stopWaiting;

        readonly TextBox gameBox, arcaneBox;
        readonly RichTextBox output;
        readonly Button gameBrowse, arcaneBrowse, readButton, fixButton, fullButton, modsButton, deleteButton, restoreButton, copyButton, backupButton, moreButton;
        readonly Label[] steps;
        readonly string[] stepNames =
        {
            "Read the mod error from the log",
            "1. Remove the AppData folder (with backup)",
            "2. Create the Phoenix\\Mods folder",
            "3. Remove the Documents folder (with backup)",
            "4. Clear the read-only flag",
            "5. First launch, shader loading",
            "Copy the downloaded mods into the game"
        };
        const int StageStep = 6;
        static readonly int[] StepOrder = { 0, StageStep, 1, 2, 3, 4, 5 };

        public MainForm(bool justUpdated)
        {
            this.justUpdated = justUpdated;
            Text = Title + " " + Updater.Current;
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            Font = new Font("Segoe UI", 9.75f);
            BackColor = Bg;
            ForeColor = Light;
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96, 96);
            ClientSize = new Size(1040, 660);
            MinimumSize = new Size(1040, 600);
            StartPosition = FormStartPosition.CenterScreen;

            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, Padding = new Padding(18, 14, 18, 14) };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            Controls.Add(layout);

            var head = new Label { Text = Title, AutoSize = true, Font = new Font("Segoe UI Semibold", 17f), ForeColor = Gold, Margin = new Padding(0) };
            var sub = new Label { Text = "For ArcaneMP servers: fixes Error_ModStageFailed and similar mod install errors", AutoSize = true, ForeColor = Dim, Margin = new Padding(2, 0, 0, 12) };
            layout.Controls.Add(head, 0, 0); layout.SetColumnSpan(head, 3);
            layout.Controls.Add(sub, 0, 1); layout.SetColumnSpan(sub, 3);

            gameBox = PathRow(layout, 2, "Game folder", out gameBrowse);
            arcaneBox = PathRow(layout, 3, "ArcaneMP folder", out arcaneBrowse);

            var list = new TableLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, BackColor = Panel, Padding = new Padding(10, 8, 10, 8), Margin = new Padding(0, 10, 0, 10), ColumnCount = 2 };
            list.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            list.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            steps = new Label[stepNames.Length];
            for (int i = 0; i < steps.Length; i++)
            {
                steps[i] = new Label { AutoSize = true, Margin = new Padding(3, 4, 3, 4) };
                int place = Array.IndexOf(StepOrder, i);
                list.Controls.Add(steps[i], place / 4, place % 4);
                SetStep(i, State.Waiting);
            }
            layout.Controls.Add(list, 0, 4); layout.SetColumnSpan(list, 3);

            output = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BackColor = Panel, ForeColor = Light, BorderStyle = BorderStyle.None, Font = new Font("Consolas", 9.5f), Margin = new Padding(0), DetectUrls = false, HideSelection = false };
            layout.Controls.Add(output, 0, 5); layout.SetColumnSpan(output, 3);

            var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 12, 0, 0) };
            fixButton = MakeButton(FixText, true);
            fixButton.Font = new Font("Segoe UI Semibold", 11f);
            modsButton = MakeButton(ModsOffText, false);
            deleteButton = MakeButton("Delete all mods", false);
            fullButton = MakeButton("Full repair (5 steps)", false);
            readButton = MakeButton("Read mod error", false);
            copyButton = MakeButton("Copy report", false);
            restoreButton = MakeButton("Restore saves", false);
            backupButton = MakeButton("Backup folder", false);
            moreButton = MakeButton("More options", false);
            buttons.Controls.AddRange(new Control[] { fixButton, copyButton, moreButton, fullButton, readButton, modsButton, deleteButton, restoreButton, backupButton });
            buttons.SetFlowBreak(moreButton, true);
            Button[] extra = { fullButton, readButton, modsButton, deleteButton, restoreButton, backupButton };
            foreach (Button b in extra) b.Visible = false;
            moreButton.Click += (s, e) =>
            {
                bool show = !fullButton.Visible;
                foreach (Button b in extra) b.Visible = show;
                moreButton.Text = show ? "Fewer options" : "More options";
            };
            layout.Controls.Add(buttons, 0, 6); layout.SetColumnSpan(buttons, 3);

            for (int i = 0; i < 7; i++) layout.RowStyles.Add(i == 5 ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));

            gameBrowse.Click += (s, e) => BrowseGame();
            arcaneBrowse.Click += (s, e) => BrowseArcane();
            readButton.Click += async (s, e) => await Guard(() => { output.Clear(); return ReadReport(); });
            fixButton.Click += async (s, e) => { if (busy) stopWaiting = true; else await Guard(AutoFix); };
            fullButton.Click += async (s, e) => await Guard(() => FullFix(""));
            modsButton.Click += async (s, e) => await Guard(ToggleMods);
            deleteButton.Click += async (s, e) => await Guard(DeleteMods);
            restoreButton.Click += async (s, e) => await Guard(Restore);
            copyButton.Click += (s, e) => CopyReport();
            backupButton.Click += (s, e) => { Directory.CreateDirectory(user.BackupRoot); Process.Start("explorer.exe", "\"" + user.BackupRoot + "\""); };
            Shown += async (s, e) => await Guard(Detect);
            FormClosing += (s, e) =>
            {
                // Block closing during file operations, but allow it while waiting for the game.
                if (busy && !waitingForGame) { e.Cancel = true; Say("An operation is still running, please wait for it to finish.", Bad); }
                else if (playingBaseGame && !PutModsBackBeforeClosing(e.CloseReason)) e.Cancel = true;
            };
        }

        bool waitingForGame;

        // ---- Detection and reading ----

        readonly bool justUpdated;
        string updateNote;

        /// <summary>True if the new version has been started and this one has to exit.</summary>
        async Task<bool> UpdateSelf()
        {
            Task cleanup = Task.Run(() => Updater.DeleteOld());
            if (justUpdated) { updateNote = "✔ The program has been updated to version " + Updater.Current; return false; }

            Say("Looking for a newer version of this program...", Dim);
            string newer = null;
            try
            {
                Task<byte[]> download = Task.Run(() => Updater.Fetch());
                if (await Task.WhenAny(download, Task.Delay(8000)) != download) return false; // offline or GitHub is slow: the program works without the update as well
                byte[] program = await download;
                newer = await Task.Run(() => Updater.NewerVersion(program));
                if (newer == null) return false;
                Say("Updating to version " + newer + "...", Gold);
                await cleanup;
                await Task.Run(() => Updater.ReplaceAndStart(program));
                return true;
            }
            catch (Exception e) when (GameLocator.IsFileError(e) || e is WebException || e is BadImageFormatException || e is Win32Exception)
            {
                if (newer != null) updateNote = "Version " + newer + " of this program is available, but it could not be installed. Download it here: " + Updater.Page;
                return false;
            }
        }

        async Task Detect()
        {
            if (await UpdateSelf()) Environment.Exit(0);
            Say("Looking for ArcaneMP and the game (Steam, Epic, Xbox)...", Dim);
            SetArcane(await Task.Run(() => ArcaneLocator.Find(user, TimeSpan.FromSeconds(20))));
            installs = await Task.Run(() => GameLocator.FindAll(arcaneDir));
            if (installs.Count == 0)
            {
                Say("Not in the usual places. Searching all drives, this takes up to 1 minute...", Gold);
                GameInstall scanned = await Task.Run(() => GameLocator.ScanDrives(TimeSpan.FromSeconds(60)));
                if (scanned != null) installs.Add(scanned);
            }
            SetGame(installs.FirstOrDefault());
            output.Clear();
            await ReadReport();
        }

        async Task ReadReport()
        {
            SetStep(0, State.Running);
            Say("Reading the log and the mods...", Dim);
            string report = await Task.Run(() => ModReader.BuildReport(user, game, arcaneDir));
            output.Clear();
            if (updateNote != null) { Say(updateNote, justUpdated ? Good : Gold); Say("", Light); updateNote = null; }
            foreach (string line in report.TrimEnd().Split('\n'))
            {
                string l = line.TrimEnd('\r');
                Say(l, l.StartsWith("===") ? Gold : l.StartsWith("Last error code") || l.StartsWith("WARNING") ? Bad : Light);
            }
            Say("", Light);
            if (installs.Count > 1) Say("Found more than one install: " + string.Join("; ", installs.Select(i => i.Root + " (" + i.Source + ")")) + ". If the one shown above is not the right one, pick it with Browse.", Gold);
            if (game == null) Say("Could not find the Hogwarts Legacy folder. Set it above with the Browse button.", Bad);
            SetStep(0, arcaneDir == null ? State.Failed : State.Done);
            lastReport = report;
            output.SelectionStart = 0; // show the error code, not the end of the list
            output.ScrollToCaret();
        }

        string lastReport = "";

        /// <summary>Copies the error report even when the repair output has already replaced it on screen.</summary>
        void CopyReport()
        {
            string shown = output.Text.Replace("\r\n", "\n");
            string text = shown.Contains("=== MOD ERROR") ? shown : lastReport.Replace("\r\n", "\n") + "\n" + shown;
            if (text.Trim().Length > 0) Clipboard.SetText(text.Replace("\n", "\r\n"));
        }

        // ---- Repair ----

        /// <summary>
        /// The single main button. Asks only where the error came from, then does everything by itself: repairs or sets aside the mods,
        /// starts the right program, and puts the mods back when they are needed again. Only old, redundant mod copies are deleted.
        /// </summary>
        async Task AutoFix()
        {
            if (game == null) { Info(NoGameText, MessageBoxIcon.Warning); return; }
            DialogResult where = AskWhere();
            if (where == DialogResult.Cancel || !await CloseRunning()) return;
            if (where == DialogResult.Yes) await FixForServer(); else if (where == DialogResult.Retry) await CheckGameFiles(); else await PlayBaseGame();
        }

        bool serverFixed;

        async Task FixForServer()
        {
            LogResult log = await Task.Run(() => ModReader.ReadLogs(arcaneDir));
            bool network = log != null && log.NetworkError != null; // a full repair would only download every mod again
            if (serverFixed && !network && OldMods.Shortage(log, user, game) == null && (protectionAsked || FolderProtection.Blocked(game, arcaneDir).Count == 0)) { serverFixed = false; await FullFix("The automatic fix has already run. If you still get an error, the full repair is next.\n\n"); return; }

            for (int i = 1; i < steps.Length; i++) SetStep(i, State.Waiting);
            output.Clear();
            Say("=== AUTOMATIC FIX: SERVER ===", Gold);
            if (ModSwitch.Off(game).Count > 0 && !await SwitchMods(true)) return;

            await AllowInProtection();
            StartOneDrive();
            await EnsureAccess("");
            await DeleteOldMods(log);
            StagePlan plan = await Task.Run(() => ModStager.Plan(log, user, game));
            List<string> strays = await Task.Run(() => GameLocator.StrayModsFolders(game));
            var backup = BackupSet.New(user);
            if (!await Step(2, () => PrepareMods(strays, Path.Combine(backup.Dir, "Mods_conflicts")))) return;
            if (!await Step(4, () => ClearAttributes())) return;
            if (!await Step(StageStep, () => plan.ToCopy.Count > 0 ? StageMods(plan, Path.Combine(backup.Dir, "Mods_replaced"))
                : ModSwitch.On(game).Count > 0 ? "the downloaded mods are already in place" : "no downloaded mods to copy, ArcaneMP will download them")) return;

            if (plan.NotDownloaded.Count > 0) Say(plan.NotDownloaded.Count + " mod(s) are not downloaded yet, ArcaneMP will download them when you join.", Gold);
            if (OldMods.Shortage(log, user, game) != null) await DeleteOldMods(log);
            string shortage = OldMods.Shortage(log, user, game);
            if (shortage != null)
            {
                Say("Not enough free space: " + shortage, Bad);
                Info("There is still not enough free space for the mods.\n\n" + shortage + "\n\nDelete or move something from this drive (Windows Settings > System > Storage shows what takes up the space), then press \"Automatic fix\" again.", MessageBoxIcon.Warning);
                return;
            }
            if (network && !await CurseForgeAnswers()) return;
            serverFixed = true;
            StartArcane();
            if (network) Say("The mods downloaded so far are kept, only the missing ones are downloaded. If CurseForge stops answering again, press \"Try again\" in ArcaneMP.", Light);
            else Say("If you get an error again, press \"Automatic fix\" once more.", Light);
        }

        bool protectionAsked;

        /// <summary>Lets ArcaneMP write to Documents if the ransomware protection is on. Asks first.</summary>
        async Task<bool> EnsureAccess(string nothingChanged)
        {
            Func<List<string>> check = () => user.MustBeWritable.Select(FileOps.Unwritable).Where(d => d != null).Distinct().ToList();
            List<string> denied = await Task.Run(check);
            if (denied.Count > 0)
            {
                Say("Writing is not allowed here, repairing the permission: " + ModReader.Anonymize(string.Join(", ", denied), user), Gold);
                try { await Task.Run(() => RunElevated(Program.ElevatedAccessSwitch, WindowsIdentity.GetCurrent().User.Value + "|" + user.ModCache + "|" + user.BackupRoot)); }
                catch (Exception e) when (GameLocator.IsFileError(e) || e is Win32Exception) { }
                denied = await Task.Run(check);
            }
            if (denied.Count == 0)
                try { Directory.CreateDirectory(user.ModCache); Say("✔ The download folder is ready and writable.", Good); return true; }
                catch (Exception e) when (GameLocator.IsFileError(e)) { denied.Add(user.ModCache); }
            Say("✖ Writing is still not allowed here: " + ModReader.Anonymize(string.Join(", ", denied), user), Bad);
            Info(nothingChanged + "Something still blocks writing here:\n   " + string.Join("\n   ", denied) + "\n\n1. Close this program, start it again, and repeat the fix. A new permission only counts for programs started after it was given.\n2. If this message comes back, open Windows Security > Protection history. It shows which program was blocked, and you can allow it there.\n3. If you use another antivirus, look for its ransomware or folder protection and allow ArcaneMP and this program.", MessageBoxIcon.Warning);
            return false;
        }

        async Task AllowInProtection()
        {
            List<string> blocked = FolderProtection.Blocked(game, arcaneDir);
            if (blocked.Count == 0) return;
            protectionAsked = true;
            bool done = false;
            if (MessageBox.Show(this, "Windows ransomware protection is on. It can keep ArcaneMP from writing to the Documents folder, where the mods are downloaded.\n\nAdd these to the allowed programs?\n   " + string.Join("\n   ", blocked.Select(Path.GetFileName).Distinct()) + "\n\nThe protection stays on. Windows will ask for administrator rights.", Title, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
            {
                try { await Task.Run(() => RunElevated(Program.ElevatedAllowSwitch, (arcaneDir ?? "").TrimEnd('\\'))); done = true; }
                catch (Exception e) when (GameLocator.IsFileError(e) || e is Win32Exception) { }
            }
            if (done) { FolderProtection.Remember(blocked); Say("✔ ArcaneMP is now allowed in the Windows ransomware protection.", Good); return; }
            Say("ArcaneMP was not allowed in the ransomware protection. If you still get the error, allow it by hand: Windows Security > Virus & threat protection > Manage ransomware protection > Allow an app through Controlled folder access. Add these:", Gold);
            foreach (string exe in blocked) Say("   " + ModReader.Anonymize(exe, user), Gold);
        }

        /// <summary>If Documents is on OneDrive, the mods folder only works while OneDrive is running.</summary>
        void StartOneDrive()
        {
            if (!FolderProtection.OnOneDrive(user) || FolderProtection.OneDriveRunning()) return;
            string exe = FolderProtection.OneDriveExe(user);
            if (exe == null) return;
            try { Process.Start(new ProcessStartInfo(exe, "/background") { UseShellExecute = true }); Say("✔ OneDrive has been started, the Documents folder needs it.", Good); }
            catch (Exception e) when (GameLocator.IsFileError(e) || e is Win32Exception) { }
        }

        async Task<bool> CurseForgeAnswers()
        {
            Say("Checking the connection to CurseForge...", Dim);
            List<string> silent = await Task.Run(() => CurseForge.NotAnswering());
            if (silent.Count == 0) { Say("✔ CurseForge answers this computer.", Good); return true; }
            Say("CurseForge does not answer this computer: " + string.Join(", ", silent), Bad);
            Info("The mods are downloaded from CurseForge, and it does not answer this computer now:\n   " + string.Join("\n   ", silent) + "\n\nCheck the internet connection, turn off the VPN if you use one, and restart the router. An antivirus or firewall can also block it. If everything else works, CurseForge may be down: wait a few minutes.\n\nThen press \"Automatic fix\" again. The mods downloaded so far are kept.", MessageBoxIcon.Warning);
            return false;
        }

        async Task CheckGameFiles()
        {
            output.Clear();
            for (int i = 1; i < steps.Length; i++) SetStep(i, State.Waiting);
            if (ArcaneLocator.GarbledPath(arcaneDir, System.Text.Encoding.Default) || await Task.Run(() => ArcaneLocator.BrokenConfigs(arcaneDir).Count) > 0) { StartArcane(); return; } // the settings file explains the error, no need to check the game
            Say("=== CHECKING THE GAME FILES ===", Gold);
            Say("ArcaneMP did not recognise the game's HogwartsLegacy.exe. This is not a mod error.", Light);
            List<string> foreign = await Task.Run(() => GameLocator.ForeignFiles(game));
            if (foreign.Count > 0 && MessageBox.Show(this, "Another tool (such as ReShade, UE4SS or a stutter fix) put these files beside the game's exe. They can keep ArcaneMP from starting:\n   " + string.Join("\n   ", foreign) + "\n\nMove them aside? They are not deleted, they go here:\n   " + GameLocator.ForeignDir(game) + "\n\nThe tool they belong to will not work in the game until you put them back.", Title, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
            {
                try
                {
                    string dir = await Task.Run(() =>
                    {
                        try { return GameLocator.SetAsideForeign(game); }
                        catch (UnauthorizedAccessException) { RunElevated(Program.ElevatedForeignSwitch); return GameLocator.ForeignDir(game); }
                    });
                    Say("✔ Moved aside: " + string.Join(", ", foreign.Select(Path.GetFileName)), Good);
                    StartArcane();
                    Say("If ArcaneMP starts now, these files were the problem. If you get the same error, choose this again: the game files are checked next. To put the files back, move them from here to Phoenix\\Binaries\\Win64: " + dir, Light);
                }
                catch (Exception e) when (GameLocator.IsFileError(e) || e is Win32Exception) { Say("✖ The files could not be moved: " + ModReader.Anonymize(e.Message, user), Bad); }
                return;
            }

            string store = GameLocator.Store(game), what = store == "Steam" ? "Steam is checking and repairing the game files now." : store == "Epic" ? "The Epic Games Launcher opens now. Do this in the Library:\n\n1. Click the three dots (...) at Hogwarts Legacy.\n2. Manage\n3. Verify" : store == "Xbox" ? "Do this in the Xbox app:\n\n1. Right-click Hogwarts Legacy, then Manage.\n2. Files\n3. Verify and repair" : "Check the game files in the launcher you got the game from (Steam: Properties > Installed Files > Verify; Epic: ... > Manage > Verify).";
            if (store == "Steam" || store == "Epic") Process.Start("explorer.exe", "\"" + (store == "Steam" ? GameLocator.SteamVerifyUri : GameLocator.EpicLibraryUri) + "\"");
            if (MessageBox.Show(this, what + "\n\nIf others on your server get this error now too, ArcaneMP itself needs an update: press Cancel and try again later.\n\nYour saves and mods are kept. Wait until it has finished, then press OK. The program then starts ArcaneMP, which updates itself.", Title, MessageBoxButtons.OKCancel, MessageBoxIcon.Information) != DialogResult.OK) return;
            StartArcane();
            Say("Let ArcaneMP update itself. If the same error comes back, ArcaneMP needs an update for your game version: try again later, and ask on your server whether others with the same store have it too.", Light);
        }

        async Task DeleteMods()
        {
            if (game == null) { Info(NoGameText, MessageBoxIcon.Warning); return; }
            if (!await CloseRunning()) return;
            if (!protectionAsked) await AllowInProtection();
            LogResult log = await Task.Run(() => ModReader.ReadLogs(arcaneDir));
            List<string> mods = await Task.Run(() => OldMods.All(log, user, game, GameLocator.StrayModsFolders(game)));
            if (mods.Count == 0) { Info("There are no mods to delete.", MessageBoxIcon.Information); return; }

            string size = FileOps.HumanSize(await Task.Run(() => OldMods.Size(mods))), warning = await OfflineWarning();
            string places = string.Join("\n   ", mods.Select(m => m == ModSwitch.OffDir(game) ? m : Path.GetDirectoryName(m)).Where(m => !m.StartsWith(user.BackupRoot, StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase));
            if (places == "") places = user.BackupRoot;
            if (MessageBox.Show(this, "This DELETES every mod (" + size + ") from here:\n   " + places + "\n\nMods you copied there by hand, turned-off mods and the mods in this program's backups are deleted too. This cannot be undone. Your saves are kept.\n\nWhen you join the server, ArcaneMP downloads the mods it needs again.\n\n" + warning + "Delete them?", Title, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;

            output.Clear();
            Say("=== DELETE ALL MODS ===", Gold);
            await Task.Run(() => BackupSet.New(user).TakeModState(user));
            OldMods.Result r = await DeleteAllMods(mods);
            if (r == null || r.Failed > 0) return;
            serverFixed = false;
            StartArcane();
            Say("Join the server. The mods it needs are downloaded again, this can take a while.", Light);
        }

        async Task<string> OfflineWarning()
        {
            Say("Checking the connection to CurseForge...", Dim);
            return await Task.Run(() => CurseForge.NotAnswering().Count) == 0 ? "" : "WARNING: CurseForge does not answer this computer now, so the mods may not download again. It is better to do this later.\n\n";
        }

        async Task<OldMods.Result> DeleteAllMods(List<string> mods)
        {
            Say("Deleting all mods...", Dim);
            try
            {
                OldMods.Result r = await Task.Run(() =>
                {
                    try { foreach (string dir in new[] { game.Mods, ModSwitch.OffDir(game) }.Where(Directory.Exists)) FileOps.ProbeWrite(dir); }
                    catch (UnauthorizedAccessException) { RunElevated(Program.ElevatedModsSwitch); }
                    return OldMods.Delete(mods);
                });
                if (r.Failed == 0) Say("✔ All mods deleted (" + FileOps.HumanSize(r.Bytes) + " freed).", Good);
                else Say(r.Failed + " item(s) could not be deleted, a program is using them. Close every program that may be using the folder (OneDrive, antivirus), then press \"Delete all mods\" again.", Bad);
                return r;
            }
            catch (Exception e) when (GameLocator.IsFileError(e) || e is Win32Exception) { Say("✖ The mods could not be deleted: " + ModReader.Anonymize(e.Message, user), Bad); return null; }
        }

        async Task DeleteOldMods(LogResult log)
        {
            Say("Deleting old mod copies...", Dim);
            OldMods.Result r;
            try { r = await Task.Run(() => OldMods.Delete(OldMods.Find(log, user, game))); }
            catch (Exception e) when (GameLocator.IsFileError(e)) { Say("The old mod copies could not be checked: " + ModReader.Anonymize(e.Message, user), Gold); return; }
            if (r.Deleted > 0) Say("✔ Old mod copies deleted: " + r.Deleted + " (" + FileOps.HumanSize(r.Bytes) + " freed)", Good);
            if (r.Failed > 0) Say(r.Failed + " old mod copies could not be deleted, a program is using them.", Gold);
        }

        bool playingBaseGame;

        async Task PlayBaseGame()
        {
            serverFixed = false;
            output.Clear();
            Say("=== AUTOMATIC FIX: BASE GAME ===", Gold);
            if (ModSwitch.On(game).Count > 0 && !await SwitchMods(false)) return;
            playingBaseGame = true;
            try
            {
                StartGame();
                Say("Load your character and play. Keep this program open: when you quit the game, it puts the mods back.", Light);
                await WaitForGame("Cancel", false, "The game is running. The mods come back when you quit.");
            }
            finally { playingBaseGame = false; }
            if (ModSwitch.Off(game).Count > 0 && !await SwitchMods(true)) return;
            Say("To play on the server, press \"Automatic fix\" and choose the server.", Light);
        }

        DialogResult AskWhere()
        {
            using (var f = new Form { Text = Title, Font = Font, BackColor = Bg, ForeColor = Light, AutoScaleMode = AutoScaleMode.Dpi, AutoScaleDimensions = new SizeF(96, 96), ClientSize = new Size(520, 312), StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false, ShowIcon = false })
            {
                Button server = BigChoice("On the ArcaneMP server\nFixes the mods and starts ArcaneMP.", DialogResult.Yes, 62), story = BigChoice("In the base game (story)\nSets the mods aside, starts the game, and puts them back when you quit.", DialogResult.No, 142), noStart = BigChoice("ArcaneMP does not start\n\"can't run on this copy\" or \"Failed to load JSON launcher config\" error.", DialogResult.Retry, 222);
                f.Controls.Add(new Label { Text = "Where did you get the error?", AutoSize = true, Font = new Font("Segoe UI Semibold", 14f), ForeColor = Gold, Location = new Point(18, 16) });
                f.Controls.Add(server); f.Controls.Add(story); f.Controls.Add(noStart);
                f.AcceptButton = server;
                return f.ShowDialog(this);
            }
        }

        static Button BigChoice(string text, DialogResult result, int top)
        {
            Button b = MakeButton(text, false);
            b.AutoSize = false;
            b.Bounds = new Rectangle(20, top, 480, 68);
            b.TextAlign = ContentAlignment.MiddleLeft;
            b.DialogResult = result;
            return b;
        }

        void RepairConfig()
        {
            try
            {
                List<string> broken = ArcaneLocator.SetAsideBrokenConfigs(arcaneDir);
                if (broken.Count > 0) Say("✔ ArcaneMP's settings file was damaged, so it was set aside: " + string.Join(", ", broken) + ". ArcaneMP creates a new one. If it asks for the game folder, choose this: " + game.Root, Good);
            }
            catch (Exception e) when (GameLocator.IsFileError(e)) { Say("✖ ArcaneMP's damaged settings file could not be moved, delete it by hand: " + Path.Combine(arcaneDir, "ArcaneMP_launcher.json"), Bad); }
        }

        void LeaveGarbledPath()
        {
            if (!ArcaneLocator.GarbledPath(arcaneDir, System.Text.Encoding.Default)) return;
            string target = ArcaneLocator.NewHome(new[] { Path.GetPathRoot(Environment.SystemDirectory) });
            if (target == null || MessageBox.Show(this, "ArcaneMP cannot start from this folder, because it cannot handle a letter in the path (such as ő or ű):\n   " + arcaneDir + "\n\nMove it to a folder with a simple name?\n   " + target + "\n\nNothing is deleted. You get an ArcaneMP icon on the desktop, start it from there from now on.", Title, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            try { SetArcane(ArcaneLocator.MoveClient(arcaneDir, target)); }
            catch (Exception e) when (GameLocator.IsFileError(e))
            {
                Say("✖ ArcaneMP could not be moved: " + ModReader.Anonymize(e.Message, user), Bad);
                Say("Close ArcaneMP, move this folder by hand to C:\\ArcaneMP, and start ArcaneMPLauncher.exe there: " + arcaneDir, Bad);
                return;
            }
            try { ArcaneLocator.DesktopIcon(target); Say("✔ ArcaneMP moved here: " + target + ". From now on, start it with the ArcaneMP icon on the desktop.", Good); }
            catch (Exception) { Say("✔ ArcaneMP moved here: " + Path.Combine(target, "ArcaneMPLauncher.exe"), Good); }
        }

        void StartArcane()
        {
            RepairConfig();
            LeaveGarbledPath();
            try
            {
                if (arcaneDir == null) { Say("Now start ArcaneMP and join the server.", Good); return; }
                Process.Start(new ProcessStartInfo(Path.Combine(arcaneDir, "ArcaneMPLauncher.exe")) { UseShellExecute = true, WorkingDirectory = arcaneDir });
                Say("✔ ArcaneMP has been started. Join the server.", Good);
            }
            catch (Exception e) when (GameLocator.IsFileError(e) || e is Win32Exception) { Say("Now start ArcaneMP and join the server.", Good); }
        }

        void StartGame()
        {
            string exe = Path.Combine(game.Root, "HogwartsLegacy.exe"), target = game.LaunchUri ?? (File.Exists(exe) ? exe : null);
            if (target == null) { Say("Start the base game yourself now (NOT ArcaneMP).", Gold); return; }
            Say("Starting the base game...", Light);
            // Through Explorer the game starts with normal rights even if this program runs as administrator.
            Process.Start("explorer.exe", "\"" + target + "\"");
        }

        /// <returns>null: Skip / Cancel</returns>
        async Task<TimeSpan?> WaitForGame(string stopText, bool canStopWhileRunning, string runningText)
        {
            waitingForGame = true;
            stopWaiting = false;
            fixButton.Text = stopText;
            fixButton.Enabled = true;
            try
            {
                var waited = Stopwatch.StartNew();
                bool warned = false;
                while (!IsRunning("HogwartsLegacy"))
                {
                    if (stopWaiting || (playingBaseGame && IsRunning("ArcaneMPLauncher"))) return null;
                    if (!warned && waited.Elapsed > TimeSpan.FromMinutes(1.5)) { warned = true; Say("The game has not started yet. Start it yourself from Steam / Epic.", Gold); }
                    await Task.Delay(1500);
                }
                Say(runningText, Light);
                fixButton.Enabled = canStopWhileRunning;
                var ran = Stopwatch.StartNew();
                int gone = 0; // there can be a short gap between the bootstrapper and the actual game process
                while (gone < 8)
                {
                    if (stopWaiting) return null;
                    await Task.Delay(1500);
                    gone = IsRunning("HogwartsLegacy") ? 0 : gone + 1;
                }
                return ran.Elapsed;
            }
            finally { waitingForGame = false; fixButton.Text = FixText; fixButton.Enabled = false; }
        }

        /// <summary>Mods set aside for the base game go back before closing, unless the game is still running.</summary>
        bool PutModsBackBeforeClosing(CloseReason reason)
        {
            if (IsRunning("HogwartsLegacy"))
                return reason != CloseReason.UserClosing || MessageBox.Show(this, "The game is still running. If you close this program now, the mods stay turned off until you press \"Automatic fix\" again.\n\nClose it anyway?", Title, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes;
            try { ModSwitch.TurnOn(game); }
            catch (Exception e) when (GameLocator.IsFileError(e)) { }
            return true;
        }

        string StageMods(StagePlan plan, string replacedDir)
        {
            int count = plan.ToCopy.Count;
            ModStager.Copy(plan, game, replacedDir, n =>
            {
                if (n % 10 == 0 && n < count) BeginInvoke((Action)(() => Say("   " + n + " / " + count + " mods copied...", Dim)));
            });
            return count + " mod(s) copied to " + game.Mods + " (" + FileOps.HumanSize(plan.Bytes) + ")";
        }

        async Task FullFix(string intro)
        {
            if (game == null) { Info(NoGameText, MessageBoxIcon.Warning); return; }
            if (!await CloseRunning()) return;
            if (!protectionAsked) await AllowInProtection();
            if (!await EnsureAccess("Nothing was changed.\n\n")) return;

            var backup = BackupSet.New(user);
            List<string> strays = await Task.Run(() => GameLocator.StrayModsFolders(game));
            LogResult log = await Task.Run(() => ModReader.ReadLogs(arcaneDir));
            List<string> mods = await Task.Run(() => OldMods.All(log, user, game, strays));
            string size = FileOps.HumanSize(await Task.Run(() => OldMods.Size(mods))), warning = await OfflineWarning();
            string question = intro + "The full repair will:\n\n"
                + "• Move these folders to a backup:\n   " + user.AppDataGame + "\n   " + user.DocumentsGame + "\n"
                + "• Create this folder if missing: " + game.Mods + "\n"
                + (mods.Count == 0 ? "" : "• DELETE every mod, including the ones you copied there by hand (" + size + "). ArcaneMP downloads the ones the server needs again.\n")
                + "• Clear the read-only flag in: " + game.Root + "\n"
                + "• Start the base game.\n\n"
                + "Your story saves and settings are in these folders too. They are not deleted, they go here:\n   " + backup.Dir + "\n\n"
                + (mods.Count == 0 ? "" : warning)
                + "At the end the program puts your saves back by itself.\n\nContinue?";
            if (MessageBox.Show(this, question, Title, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;

            output.Clear();
            for (int i = 1; i < steps.Length; i++) SetStep(i, State.Waiting);
            await ReadReport(); // must be read before AppData is removed, some of it would be gone afterwards
            string report = lastReport;
            output.Clear(); // the report is saved to the backup and "Copy report" still includes it
            Say("=== FULL REPAIR ===", Gold);

            if (mods.Count > 0 && await DeleteAllMods(mods) == null) return;
            if (!await Step(1, () => MoveAway(user.AppDataGame, backup.AppData))) return;
            if (!await Step(2, () => PrepareMods(new List<string>(), null))) return;
            if (!await Step(3, () => MoveAway(user.DocumentsGame, backup.Documents))) return;
            await EnsureAccess("");
            if (!await Step(4, () => ClearAttributes())) return;
            if (Directory.Exists(backup.Dir)) File.WriteAllText(Path.Combine(backup.Dir, "mod-error-report.txt"), report, new System.Text.UTF8Encoding(true));
            await FirstLaunch(backup);
        }

        async Task<bool> Step(int i, Func<string> work)
        {
            SetStep(i, State.Running);
            try
            {
                string result = await Task.Run(work);
                SetStep(i, State.Done);
                Say("✔ " + StepLabel(i) + ": " + result, Good);
                return true;
            }
            catch (Exception e) when (GameLocator.IsFileError(e) || e is Win32Exception || e is OperationCanceledException)
            {
                SetStep(i, State.Failed);
                Say("✖ " + StepLabel(i) + " failed: " + ModReader.Anonymize(e.Message, user), Bad);
                Say("The repair stopped here. Close every program that may be using the folder (game, ArcaneMP, OneDrive, antivirus), then start the repair again.", Bad);
                return false;
            }
        }

        static string StepLabel(int i) { return i == StageStep ? "Copying mods" : "Step " + i; }

        string MoveAway(string source, string target)
        {
            string shown = ModReader.Anonymize(source, user);
            if (!Directory.Exists(source)) return "no such folder, nothing to do (" + shown + ")";
            string size;
            try { size = FileOps.HumanSize(FileOps.Measure(source).Bytes); }
            catch (Exception e) when (GameLocator.IsFileError(e)) { size = "unknown size"; }
            FileOps.MoveFolder(source, target);
            if (Directory.Exists(source)) throw new IOException("The folder is still there after moving it: " + source);
            return shown + " removed, backed up to " + ModReader.Anonymize(target, user) + " (" + size + ")";
        }

        bool elevatedDone;

        string PrepareMods(List<string> strays, string conflictDir)
        {
            elevatedDone = false;
            string how;
            try
            {
                how = FileOps.EnsureModsFolder(game);
                FileOps.ProbeWrite(game.Mods);
            }
            catch (UnauthorizedAccessException)
            {
                RunElevated(Program.ElevatedSwitch);
                how = "set up with administrator rights";
                FileOps.ProbeWrite(game.Mods);
            }
            int moved = strays.Sum(s => FileOps.MoveStrayMods(s, game.Mods, conflictDir));
            return "Mods folder " + how + ", writable (" + game.Mods + ")" + (strays.Count > 0 ? ". Moved from the wrong place: " + moved + " mod(s)" : "");
        }

        string ClearAttributes()
        {
            AttributeResult r = FileOps.ClearReadOnly(game.Root);
            if (r.Denied > 0 && !elevatedDone)
            {
                RunElevated(Program.ElevatedSwitch);
                AttributeResult again = FileOps.ClearReadOnly(game.Root);
                return "read-only flag cleared with administrator rights" + (again.Denied > 0 ? ", failed for " + again.Denied + " item(s)" : "");
            }
            if (r.Denied > 0) throw new UnauthorizedAccessException("Could not clear the read-only flag on " + r.Denied + " item(s).");
            return r.Changed == 0 && !elevatedDone ? "no file or folder was read-only" : "read-only flag cleared (" + r.Changed + " item(s))";
        }

        void RunElevated(string action) { RunElevated(action, WindowsIdentity.GetCurrent().User.Value); elevatedDone = true; }

        void RunElevated(string action, string last)
        {
            BeginInvoke((Action)(() => Say("This needs administrator rights, Windows will ask you now.", Gold)));
            var info = new ProcessStartInfo(Application.ExecutablePath, action + " \"" + game.Root.TrimEnd('\\') + "\" \"" + last + "\"") { Verb = "runas", UseShellExecute = true };
            using (Process p = Process.Start(info))
            {
                p.WaitForExit();
                if (p.ExitCode != 0) throw new UnauthorizedAccessException("The administrator step failed (code: " + p.ExitCode + ").");
            }
        }

        async Task FirstLaunch(BackupSet backup)
        {
            SetStep(5, State.Running);
            Say("", Light);
            Say("Do NOT join the server yet!", Gold);
            StartGame();
            Say("Wait for the main menu and the shaders to load, then quit the game. Do not load a character yet. This program notices when you are done.", Light);
            TimeSpan? ran = await WaitForGame("Skip", true, "The game is running. Quit it once the shaders have loaded.");
            if (ran == null) { SetStep(5, State.Waiting); Say("You skipped the wait. Before joining, start the base game once and let the shaders load.", Gold); }
            else
            {
                SetStep(5, State.Done);
                Say("✔ Step 5: the game ran for " + Math.Max(1, (int)ran.Value.TotalMinutes) + " min.", Good);
                if (ran.Value < TimeSpan.FromMinutes(1)) Say("That was very short. If you did not reach the main menu, start the base game once more.", Gold);
            }
            if (!await PutSavesBack(backup)) return;
            if (ran != null) StartArcane();
            Say("If the error is still there, press \"Copy report\" and send it to your server's support channel.", Light);
        }

        async Task<bool> PutSavesBack(BackupSet backup)
        {
            if (IsRunning("HogwartsLegacy")) { Say("The game is still running, so your saves were not put back yet. Quit it, then press \"Restore saves\" under \"More options\".", Gold); return false; }
            try
            {
                if (backup.SaveFiles().Count > 0) Say("✔ Saves put back: " + await Task.Run(() => backup.RestoreSaves(user)) + " file(s).", Good);
                return true;
            }
            catch (Exception e) when (GameLocator.IsFileError(e)) { Say("✖ Putting the saves back failed: " + ModReader.Anonymize(e.Message, user), Bad); return false; }
        }

        // ---- Turn mods off / Turn mods back on ----

        async Task ToggleMods()
        {
            if (game == null) { Info(NoGameText, MessageBoxIcon.Warning); return; }
            if (!await CloseRunning()) return;
            int on = ModSwitch.On(game).Count, off = ModSwitch.Off(game).Count;
            if (on == 0 && off == 0) { Info("There are no mods in this folder, so there is nothing to turn off:\n" + game.Mods, MessageBoxIcon.Information); return; }

            string question = on > 0
                ? on + " mod(s) are in the game folder. Turning them off moves them here:\n   " + ModSwitch.OffDir(game) + "\n\nUse this if the game says \"Your mods were unable to be deactivated\", or if you want to load a character without mods. Nothing is deleted.\n\nBefore you join the ArcaneMP server again, press \"Turn mods back on\".\n\nContinue?"
                : "This puts " + off + " turned-off mod(s) back into the game folder:\n   " + game.Mods + "\n\nContinue?";
            if (MessageBox.Show(this, question, Title, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            output.Clear();
            if (!await SwitchMods(on == 0)) return;
            Say(on == 0 ? "Now start ArcaneMP and join the server." : "Now start the base game and load your character.", Light);
            if (on > 0) Say("Before you join the ArcaneMP server again, close the game and press \"Turn mods back on\".", Gold);
        }

        async Task<bool> SwitchMods(bool turnOn)
        {
            Func<int> work = () => turnOn ? ModSwitch.TurnOn(game) : ModSwitch.TurnOff(game);
            try
            {
                int n = await Task.Run(() =>
                {
                    try { return work(); }
                    catch (UnauthorizedAccessException) { RunElevated(Program.ElevatedModsSwitch); return work(); }
                });
                Say("✔ " + n + (turnOn ? " mod(s) turned back on." : " mod(s) turned off."), Good);
                int left = turnOn ? ModSwitch.LeftOver(game) : 0;
                if (left > 0) Say(left + " mod(s) were already in the game, so their other copies stayed here: " + ModSwitch.OffDir(game), Gold);
                return true;
            }
            catch (Exception e) when (GameLocator.IsFileError(e) || e is Win32Exception)
            {
                Say("✖ Moving the mods failed: " + ModReader.Anonymize(e.Message, user), Bad);
                Say("Close every program that may be using the folder (game, ArcaneMP, antivirus), then press the button again. Mods that were already moved are not lost.", Bad);
                return false;
            }
        }

        void UpdateModsButton()
        {
            try { modsButton.Text = game != null && ModSwitch.On(game).Count == 0 && ModSwitch.Off(game).Count > 0 ? ModsOnText : ModsOffText; }
            catch (Exception e) when (GameLocator.IsFileError(e)) { modsButton.Text = ModsOffText; }
        }

        // ---- Saves ----

        async Task Restore()
        {
            List<BackupSet> sets = await Task.Run(() => BackupSet.WithSaves(user));
            if (sets.Count == 0) { Info("There are no saves to restore in the backups.", MessageBoxIcon.Information); return; }
            if (!await CloseRunning()) return;
            BackupSet chosen = ChooseBackup(sets);
            if (chosen == null) return;
            try
            {
                int n = await Task.Run(() => chosen.RestoreSaves(user));
                Say("✔ Saves restored: " + n + " file(s). The backup was kept.", Good);
                Say("If Steam reports a cloud conflict, choose the local files.", Light);
            }
            catch (Exception e) when (GameLocator.IsFileError(e)) { Say("✖ Restoring failed: " + ModReader.Anonymize(e.Message, user), Bad); }
        }

        BackupSet ChooseBackup(List<BackupSet> sets)
        {
            using (var f = new Form { Text = "Which backup should be restored?", Font = Font, AutoScaleMode = AutoScaleMode.Dpi, AutoScaleDimensions = new SizeF(96, 96), ClientSize = new Size(520, 280), StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false, ShowIcon = false })
            {
                var box = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false };
                foreach (BackupSet s in sets)
                {
                    List<FileInfo> files = s.SaveFiles();
                    box.Items.Add(Path.GetFileName(s.Dir) + "   " + files.Count + " save(s), latest: " + files.Max(x => x.LastWriteTime).ToString("yyyy-MM-dd HH:mm"));
                }
                box.SelectedIndex = 0;
                var row = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(6) };
                var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
                var ok = new Button { Text = "Restore", DialogResult = DialogResult.OK, AutoSize = true };
                row.Controls.Add(cancel); row.Controls.Add(ok);
                f.Controls.Add(box); f.Controls.Add(row);
                f.AcceptButton = ok; f.CancelButton = cancel;
                return f.ShowDialog(this) == DialogResult.OK && box.SelectedIndex >= 0 ? sets[box.SelectedIndex] : null;
            }
        }

        // ---- Helpers ----

        /// <summary>Closes the game and ArcaneMP after asking. Politely first, by force if they do not react.</summary>
        async Task<bool> CloseRunning()
        {
            string[] running = BlockingProcesses.Where(IsRunning).ToArray();
            if (running.Length == 0) return true;
            if (MessageBox.Show(this, "This is still running: " + string.Join(", ", running) + "\n\nIt keeps the mod files open, so it has to be closed. Anything not saved in the game is lost.\n\nClose it now?", Title, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return false;

            Say("Closing the game and ArcaneMP...", Light);
            await Task.Run(() => { foreach (string name in running) Close(name); });
            while (true)
            {
                running = BlockingProcesses.Where(IsRunning).ToArray();
                if (running.Length == 0) return true;
                if (MessageBox.Show(this, "Could not close it: " + string.Join(", ", running) + "\n\nClose it yourself (in Task Manager if needed), then press Retry.", Title, MessageBoxButtons.RetryCancel, MessageBoxIcon.Warning) != DialogResult.Retry) return false;
            }
        }

        static void Close(string name)
        {
            foreach (Process p in Process.GetProcessesByName(name))
                using (p)
                    try
                    {
                        if (p.CloseMainWindow() && p.WaitForExit(8000)) continue;
                        p.Kill();
                        p.WaitForExit(5000);
                    }
                    catch (Exception e) when (e is Win32Exception || e is InvalidOperationException) { }
        }

        static bool IsRunning(string name)
        {
            Process[] ps = Process.GetProcessesByName(name);
            foreach (Process p in ps) p.Dispose();
            return ps.Length > 0;
        }

        async Task Guard(Func<Task> action)
        {
            if (busy) return;
            busy = true;
            Button[] all = { gameBrowse, arcaneBrowse, readButton, fixButton, fullButton, modsButton, deleteButton, restoreButton };
            foreach (Button b in all) b.Enabled = false;
            try { await action(); }
            catch (Exception e) when (GameLocator.IsFileError(e) || e is Win32Exception) { Say("✖ Error: " + ModReader.Anonymize(e.Message, user), Bad); }
            finally { busy = false; foreach (Button b in all) b.Enabled = true; UpdateModsButton(); }
        }

        void BrowseGame()
        {
            string dir = PickFolder("Select the Hogwarts Legacy folder (the one that contains the Phoenix folder)", game == null ? null : game.Root);
            if (dir == null) return;
            GameInstall g = GameLocator.FromUserChoice(dir, installs);
            if (g == null) Info("The game is not in this folder. Select the folder that contains the Phoenix folder.", MessageBoxIcon.Warning);
            else SetGame(g);
        }

        async void BrowseArcane()
        {
            string dir = PickFolder("Select the folder that contains ArcaneMPLauncher.exe", arcaneDir);
            if (dir == null) return;
            string hit = new[] { dir, Path.Combine(dir, "client"), Path.GetDirectoryName(dir) }.FirstOrDefault(ArcaneLocator.IsClientDir);
            if (hit == null) { Info("There is no ArcaneMPLauncher.exe in this folder.", MessageBoxIcon.Warning); return; }
            SetArcane(hit);
            await Guard(() => { output.Clear(); return ReadReport(); });
        }

        string PickFolder(string text, string start)
        {
            using (var d = new FolderBrowserDialog { Description = text, ShowNewFolderButton = false, SelectedPath = start ?? "" })
                return d.ShowDialog(this) == DialogResult.OK ? d.SelectedPath : null;
        }

        void SetGame(GameInstall g) { game = g; gameBox.Text = g == null ? "not found, please set it with Browse" : g.Root + "   (" + g.Source + ")"; UpdateModsButton(); }
        void SetArcane(string dir) { arcaneDir = dir; arcaneBox.Text = dir ?? "not found, please set it with Browse"; }

        void SetStep(int i, State s)
        {
            steps[i].Text = (s == State.Done ? "✔ " : s == State.Failed ? "✖ " : s == State.Running ? "► " : "○ ") + stepNames[i];
            steps[i].ForeColor = s == State.Done ? Good : s == State.Failed ? Bad : s == State.Running ? Gold : Dim;
        }

        void Say(string text, Color color)
        {
            output.SelectionStart = output.TextLength;
            output.SelectionColor = color;
            output.AppendText(text + "\n");
            output.ScrollToCaret();
        }

        void Info(string text, MessageBoxIcon icon) { MessageBox.Show(this, text, Title, MessageBoxButtons.OK, icon); }

        TextBox PathRow(TableLayoutPanel t, int row, string label, out Button browse)
        {
            t.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 10, 0) }, 0, row);
            var box = new TextBox { ReadOnly = true, BackColor = Panel, ForeColor = Light, BorderStyle = BorderStyle.FixedSingle, Anchor = AnchorStyles.Left | AnchorStyles.Right, Text = "searching...", TabStop = false };
            t.Controls.Add(box, 1, row);
            browse = MakeButton("Browse...", false);
            browse.Margin = new Padding(8, 3, 0, 3);
            t.Controls.Add(browse, 2, row);
            return box;
        }

        static Button MakeButton(string text, bool primary)
        {
            var b = new Button { Text = text, AutoSize = true, FlatStyle = FlatStyle.Flat, Padding = new Padding(8, 3, 8, 3), Margin = new Padding(0, 0, 8, 8), BackColor = primary ? Gold : Panel, ForeColor = primary ? Color.Black : Light, UseVisualStyleBackColor = false };
            b.FlatAppearance.BorderColor = primary ? Gold : Color.FromArgb(84, 78, 104);
            return b;
        }
    }
}
