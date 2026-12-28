using System;
using System.IO;
using System.Security.Principal;
using System.Windows.Forms;

namespace ModFixer
{
    static class Program
    {
        public const string ElevatedSwitch = "--elevated-fix", ElevatedModsSwitch = "--elevated-mods";

        [STAThread]
        static int Main(string[] args)
        {
            if (args.Length == 3 && (args[0] == ElevatedSwitch || args[0] == ElevatedModsSwitch)) return RunElevated(args[0], args[1], args[2]);

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
            return 0;
        }

        /// <summary>Steps 2 and 4 as administrator. Only touches the game folder, never the user's folders.</summary>
        static int RunElevated(string action, string root, string sid)
        {
            try
            {
                if (!GameLocator.IsGameRoot(root)) return 2;
                var game = new GameInstall { Root = root };
                FileOps.EnsureModsFolder(game);
                FileOps.GrantModify(game.Mods, new SecurityIdentifier(sid));
                if (action == ElevatedModsSwitch)
                {
                    // Lets the user move mods without administrator rights from now on.
                    Directory.CreateDirectory(ModSwitch.OffDir(game));
                    FileOps.GrantModify(ModSwitch.OffDir(game), new SecurityIdentifier(sid));
                    return 0;
                }
                return FileOps.ClearReadOnly(root).Denied == 0 ? 0 : 3;
            }
            catch (Exception e) when (GameLocator.IsFileError(e))
            {
                MessageBox.Show(e.Message, "Hogwarts Legacy Mod Fixer", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
        }
    }
}
