using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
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
        readonly Button gameBrowse, arcaneBrowse, readButton, fixButton, fullButton, modsButton, restoreButton, copyButton, backupButton;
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

        public MainForm()
        {
            Text = Title;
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
            modsButton = MakeButton(ModsOffText, false);
            fullButton = MakeButton("Full repair (5 steps)", false);
            readButton = MakeButton("Read mod error", false);
            copyButton = MakeButton("Copy report", false);
            restoreButton = MakeButton("Restore saves", false);
            backupButton = MakeButton("Backup folder", false);
            buttons.Controls.AddRange(new Control[] { fixButton, fullButton, readButton, copyButton, modsButton, restoreButton, backupButton });
            buttons.SetFlowBreak(copyButton, true);
            layout.Controls.Add(buttons, 0, 6); layout.SetColumnSpan(buttons, 3);

            for (int i = 0; i < 7; i++) layout.RowStyles.Add(i == 5 ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));

            gameBrowse.Click += (s, e) => BrowseGame();
            arcaneBrowse.Click += (s, e) => BrowseArcane();
            readButton.Click += async (s, e) => await Guard(() => { output.Clear(); return ReadReport(); });
            fixButton.Click += async (s, e) => { if (busy) stopWaiting = true; else await Guard(AutoFix); };
            fullButton.Click += async (s, e) => await Guard(() => FullFix(""));
            modsButton.Click += async (s, e) => await Guard(ToggleMods);
            restoreButton.Click += async (s, e) => await Guard(Restore);
            copyButton.Click += (s, e) => CopyReport();
            backupButton.Click += (s, e) => { Directory.CreateDirectory(user.BackupRoot); Process.Start("explorer.exe", "\"" + user.BackupRoot + "\""); };
            Shown += async (s, e) => await Guard(Detect);
            FormClosing += (s, e) =>
            {
                // Block closing during file operations, but allow it while waiting for the game.
                if (busy && !waitingForGame) { e.Cancel = true; Say("An operation is still running, please wait for it to finish.", Bad); }
            };
        }

        bool waitingForGame;

        // ---- Detection and reading ----

        async Task Detect()
        {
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
        /// If the mods were downloaded but never reached the game, copies them in: nothing is deleted or downloaded again.
        /// For other errors, or if that has already been done, offers the full 5-step repair.
        /// </summary>
        async Task AutoFix()
        {
            if (game == null) { Info(NoGameText, MessageBoxIcon.Warning); return; }
            if (!WaitUntilClosed()) return;

            int off = ModSwitch.Off(game).Count;
            if (off > 0)
            {
                if (MessageBox.Show(this, off + " mod(s) are turned off. ArcaneMP needs them, so they have to be turned back on first.\n\nTurn them back on now?", Title, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                output.Clear();
                await SwitchMods(true);
                return;
            }

            StagePlan plan = await Task.Run(() => ModStager.Plan(ModReader.ReadLogs(arcaneDir), user, game));
            List<string> strays = await Task.Run(() => GameLocator.StrayModsFolders(game));
            if (plan.ToCopy.Count == 0)
            {
                await FullFix(plan.AlreadyInPlace > 0
                    ? "The mods listed in the log are already in place. If joining still fails, the full repair may help.\n\n"
                    : "There are no downloaded mods to copy, so the full repair is next.\n\n");
                return;
            }

            string question = plan.ToCopy.Count + " mod(s) were downloaded but never reached the game. The automatic fix will:\n\n"
                + "• Create this folder if missing and make it writable: " + game.Mods + "\n"
                + (strays.Count == 0 ? "" : "• Move misplaced mods there from:\n   " + string.Join("\n   ", strays) + "\n")
                + "• Clear the read-only flag in: " + game.Root + "\n"
                + "• Copy the downloaded mods into the game (" + FileOps.HumanSize(plan.Bytes) + ").\n\n"
                + "Nothing is deleted, your saves are not touched, and the mods do not have to be downloaded again.\n\nContinue?";
            if (MessageBox.Show(this, question, Title, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;

            for (int i = 1; i < steps.Length; i++) SetStep(i, State.Waiting);
            output.Clear();
            Say("=== AUTOMATIC FIX ===", Gold);
            var backup = BackupSet.New(user);
            if (!await Step(2, () => PrepareMods(strays, Path.Combine(backup.Dir, "Mods_conflicts")))) return;
            if (!await Step(4, () => ClearAttributes())) return;
            if (!await Step(StageStep, () => StageMods(plan, Path.Combine(backup.Dir, "Mods_replaced")))) return;

            if (plan.NotDownloaded.Count > 0) Say(plan.NotDownloaded.Count + " mod(s) are not downloaded yet, ArcaneMP will download them when you join.", Gold);
            Say("Now start ArcaneMP and join the server.", Good);
            Say("If you get an error again, press \"Automatic fix\" once more.", Light);
            Say("To load a character without mods in the base game, press \"Turn mods off\" first.", Light);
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
            if (!WaitUntilClosed()) return;

            var backup = BackupSet.New(user);
            List<string> strays = await Task.Run(() => GameLocator.StrayModsFolders(game));
            string question = intro + "The full repair will:\n\n"
                + "• Move these folders to a backup:\n   " + user.AppDataGame + "\n   " + user.DocumentsGame + "\n"
                + "• Create this folder if missing: " + game.Mods + "\n"
                + (strays.Count == 0 ? "" : "• Move misplaced mods there from:\n   " + string.Join("\n   ", strays) + "\n")
                + "• Clear the read-only flag in: " + game.Root + "\n"
                + "• Start the base game.\n\n"
                + "Your story saves and settings are in these folders too. They are not deleted, they go here:\n   " + backup.Dir + "\n\n"
                + "The downloaded mods also go to the backup, so ArcaneMP will download them again.\n\n"
                + "You can put your saves back at the end with \"Restore saves\".\n\nContinue?";
            if (MessageBox.Show(this, question, Title, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;

            output.Clear();
            for (int i = 1; i < steps.Length; i++) SetStep(i, State.Waiting);
            await ReadReport(); // must be read before AppData is removed, some of it would be gone afterwards
            string report = lastReport;
            output.Clear(); // the report is saved to the backup and "Copy report" still includes it
            Say("=== FULL REPAIR ===", Gold);

            if (!await Step(1, () => MoveAway(user.AppDataGame, backup.AppData))) return;
            if (!await Step(2, () => PrepareMods(strays, Path.Combine(backup.Dir, "Mods_conflicts")))) return;
            if (!await Step(3, () => MoveAway(user.DocumentsGame, backup.Documents))) return;
            if (!await Step(4, () => ClearAttributes())) return;
            if (Directory.Exists(backup.Dir)) File.WriteAllText(Path.Combine(backup.Dir, "mod-error-report.txt"), report, new System.Text.UTF8Encoding(true));
            await FirstLaunch();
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

        void RunElevated(string action)
        {
            BeginInvoke((Action)(() => Say("This needs administrator rights, Windows will ask you now.", Gold)));
            var info = new ProcessStartInfo(Application.ExecutablePath, action + " \"" + game.Root.TrimEnd('\\') + "\" " + WindowsIdentity.GetCurrent().User.Value) { Verb = "runas", UseShellExecute = true };
            using (Process p = Process.Start(info))
            {
                p.WaitForExit();
                if (p.ExitCode != 0) throw new UnauthorizedAccessException("The administrator step failed (code: " + p.ExitCode + ").");
            }
            elevatedDone = true;
        }

        async Task FirstLaunch()
        {
            SetStep(5, State.Running);
            Say("", Light);
            Say("Do NOT join the server yet!", Gold);
            if (game.LaunchUri != null)
            {
                Say("Starting the base game (" + game.Source + ")...", Light);
                // Through Explorer the game starts with normal rights even if this program runs as administrator.
                Process.Start("explorer.exe", "\"" + game.LaunchUri + "\"");
            }
            else Say("Start the base game yourself now (NOT ArcaneMP).", Light);
            Say("Wait for the main menu and the shaders to load, then quit the game. Do not load a character yet. This program notices when you are done.", Light);

            waitingForGame = true;
            stopWaiting = false;
            fixButton.Text = "Skip";
            fixButton.Enabled = true;
            try
            {
                var waited = Stopwatch.StartNew();
                bool warned = false;
                while (!IsRunning("HogwartsLegacy") && !stopWaiting)
                {
                    if (!warned && waited.Elapsed > TimeSpan.FromMinutes(3)) { warned = true; Say("The game has not started yet. Start it yourself from Steam / Epic.", Gold); }
                    await Task.Delay(1500);
                }
                if (!stopWaiting) Say("The game is running. Quit it once the shaders have loaded.", Light);
                var ran = Stopwatch.StartNew();
                int gone = 0; // there can be a short gap between the bootstrapper and the actual game process
                while (gone < 8 && !stopWaiting)
                {
                    await Task.Delay(1500);
                    gone = IsRunning("HogwartsLegacy") ? 0 : gone + 1;
                }

                if (stopWaiting) { SetStep(5, State.Waiting); Say("You skipped the wait. Before joining, start the base game once and let the shaders load.", Gold); return; }
                SetStep(5, State.Done);
                Say("✔ Step 5: the game ran for " + Math.Max(1, (int)ran.Elapsed.TotalMinutes) + " min.", Good);
                if (ran.Elapsed < TimeSpan.FromMinutes(1)) Say("That was very short. If you did not reach the main menu, start the base game once more.", Gold);
                Say("Now start ArcaneMP and join the server.", Good);
                Say("If the error is still there, press \"Read mod error\", then \"Copy report\", and send it to your server's support channel.", Light);
            }
            finally { waitingForGame = false; fixButton.Text = FixText; }
        }

        // ---- Turn mods off / Turn mods back on ----

        async Task ToggleMods()
        {
            if (game == null) { Info(NoGameText, MessageBoxIcon.Warning); return; }
            if (!WaitUntilClosed()) return;
            int on = ModSwitch.On(game).Count, off = ModSwitch.Off(game).Count;
            if (on == 0 && off == 0) { Info("There are no mods in this folder, so there is nothing to turn off:\n" + game.Mods, MessageBoxIcon.Information); return; }

            string question = on > 0
                ? on + " mod(s) are in the game folder. Turning them off moves them here:\n   " + ModSwitch.OffDir(game) + "\n\nUse this if the game says \"Your mods were unable to be deactivated\", or if you want to load a character without mods. Nothing is deleted.\n\nBefore you join the ArcaneMP server again, press \"Turn mods back on\".\n\nContinue?"
                : "This puts " + off + " turned-off mod(s) back into the game folder:\n   " + game.Mods + "\n\nContinue?";
            if (MessageBox.Show(this, question, Title, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            output.Clear();
            await SwitchMods(on == 0);
        }

        async Task SwitchMods(bool turnOn)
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
                int left = turnOn && Directory.Exists(ModSwitch.OffDir(game)) ? Directory.GetFileSystemEntries(ModSwitch.OffDir(game)).Length : 0;
                if (left > 0) Say(left + " mod(s) were already in the game, so their other copies stayed here: " + ModSwitch.OffDir(game), Gold);
                Say(turnOn ? "Now start ArcaneMP and join the server." : "Now start the base game and load your character.", Light);
                if (!turnOn) Say("Before you join the ArcaneMP server again, close the game and press \"Turn mods back on\".", Gold);
            }
            catch (Exception e) when (GameLocator.IsFileError(e) || e is Win32Exception)
            {
                Say("✖ Moving the mods failed: " + ModReader.Anonymize(e.Message, user), Bad);
                Say("Close every program that may be using the folder (game, ArcaneMP, antivirus), then press the button again. Mods that were already moved are not lost.", Bad);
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
            if (!WaitUntilClosed()) return;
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

        bool WaitUntilClosed()
        {
            while (true)
            {
                string[] running = BlockingProcesses.Where(IsRunning).ToArray();
                if (running.Length == 0) return true;
                if (MessageBox.Show(this, "Close this first: " + string.Join(", ", running) + "\n\nPress Retry once it is closed.", Title, MessageBoxButtons.RetryCancel, MessageBoxIcon.Warning) != DialogResult.Retry) return false;
            }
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
            Button[] all = { gameBrowse, arcaneBrowse, readButton, fixButton, fullButton, modsButton, restoreButton };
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
