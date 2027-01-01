# Hogwarts Legacy Mod Fixer (ArcaneMP)

A Windows program for mod install errors when joining an ArcaneMP server, for example:

```text
ApplyModConfig returned Error_ModStageFailed (3) staging 153 required mod(s)
Couldn't install required mod(s): ...
Couldn't copy ... into ...\Phoenix\Mods\...: ... is open in ArcaneMP Launcher.
Not enough disk space for ...: needs 305 MB, 237 MB free in ...
CF Error 3 (FailedToInitialize): Not initialized
The local mod library (GetInstalledMods) didn't load in 60 s
CF Error 1 (ApiError) [server unreachable]: Failed (serverUnreachable)
ArcaneMP can't run on this copy of Hogwarts Legacy: 1 game function it needs wasn't found in it.
CF Error 2 (FileSystemError): free-space check failed
Failed to load JSON launcher config
```

**Download:** [HogwartsLegacy-ModFixer.exe](https://github.com/GraceLutz/ArcaneMPModfix/raw/main/HogwartsLegacy-ModFixer.exe). No installation needed. Requires Windows 10 or 11.

> The exe is not signed, so Windows may show a warning: click "More info", then "Run anyway".

Magyar változat: [ArcaneMPModsfixer](https://github.com/GraceLutz/ArcaneMPModsfixer)

## How to use it

1. Start the program. It finds the game (Steam, Epic, Xbox, on any drive) and ArcaneMP by itself. If it cannot find one of them, set its folder with **Browse**.
2. Press **Automatic fix**.
3. Choose where you got the error:
   - **On the ArcaneMP server:** the program fixes the mods and starts ArcaneMP.
   - **In the base game (story):** it sets the mods aside, starts the game, and puts them back when you quit. Keep the program open until then.
   - **ArcaneMP does not start:** it has the game files checked, then starts ArcaneMP.

If you still get an error on the server, press the button again: the program then offers the full repair.

## Updates

From version 1.8 on, the program updates itself: at startup it checks GitHub for a newer version, downloads it and restarts. Without an internet connection the current version simply runs. Version 1.7 and older have to be downloaded by hand one more time.

## What it does

### Automatic fix: server

With `Error_ModStageFailed`, the mods are downloaded but never reach the game. The program reads the missing mods from `ArcaneMP.log` and copies them from:

```text
Documents\Hogwarts Legacy\Mods\87986\<mod id>_<file id>
```

to:

```text
...\Hogwarts Legacy\Phoenix\Mods\<mod name>
```

It also creates the `Mods` folder if it is missing and clears the read-only flag. The mods do not have to be downloaded again. It works when the game is not on drive C: too; a misplaced `Phoenix\Mods` left on C: is moved to the game.

If the game or ArcaneMP is still running (even stuck in the background), the program asks and then closes it, because it keeps the mod files open. Half-copied mod folders are replaced with complete copies.

To make room, it deletes old, redundant mod copies: outdated downloads and mods left in the backups of earlier repairs. It only deletes a copy if the same or a newer one exists. Your saves are not touched. If there is still not enough space, it tells you which drive is full and how much is needed.

The `FailedToInitialize` error is mostly caused by Windows ransomware protection (Controlled folder access), which keeps ArcaneMP from writing to the Documents folder. If it is on, the program asks and then, with administrator rights, adds ArcaneMP, the game and itself to the allowed programs. The protection stays on. If Documents is on OneDrive and OneDrive is not running, the program starts it.

You can take the permission back here: Windows Security > Virus & threat protection > Manage ransomware protection.

With the `FileSystemError` ("free-space check failed") error, ArcaneMP cannot use the download folder `Documents\Hogwarts Legacy\Mods\87986`. This is a permission problem, not a lack of space. The program tries to write there, creates the folder if it is missing, and if needed gives your user the right to write to it, with administrator rights.

With the `serverUnreachable` error, CurseForge did not answer during the download. The program checks whether this computer can reach CurseForge. If it can, ArcaneMP is restarted; if not, the program says what to check. The mods downloaded so far are kept, so it does not offer the full repair in this case.

### Full repair (5 steps)

Before the first step it deletes every mod, the same way as the **Delete all mods** button. ArcaneMP downloads the ones the server needs again.

1. Removes the `Hogwarts Legacy` folder from AppData\Local.
2. Creates the `Phoenix\Mods` folder.
3. Removes the `Hogwarts Legacy` folder from Documents.
4. Clears the read-only flag on the game folder.
5. Starts the base game. Wait for the shaders to load, then quit. The program then puts your saves back and starts ArcaneMP.

### Automatic fix: ArcaneMP does not start

**"Failed to load JSON launcher config":** ArcaneMP's own settings file, `ArcaneMP_launcher.json` beside `ArcaneMPLauncher.exe`, is empty or damaged. Every automatic fix checks it before starting ArcaneMP: a damaged file is renamed (`.broken-…`), and ArcaneMP creates a new one. By hand: delete this file and start ArcaneMP.

The same message appears if ArcaneMP's path contains a letter such as **ő** or **ű** (for example in the Windows user name), because the launcher cannot handle it. The program then asks, moves ArcaneMP to `C:\ArcaneMP` and puts an icon on the desktop.

**"ArcaneMP can't run on this copy of Hogwarts Legacy":** this is not a mod error: ArcaneMP did not recognise the game's `HogwartsLegacy.exe`, because another tool changes the running game, because ArcaneMP or the game is out of date, or because something replaced the file.

First the program looks for files of other tools beside the game's exe, such as `version.dll` (stutter fix), `dwmapi.dll` (UE4SS) or `dxgi.dll` (ReShade). If there are any, it asks, moves them to `Phoenix\ModFixer-SetAside` and starts ArcaneMP. Nothing is deleted; to put them back, move them to `Phoenix\Binaries\Win64`.

If there are none, it has the game files checked. With a Steam copy the program starts the check. With Epic it opens the library and shows where to click: **... > Manage > Verify**. It then starts ArcaneMP, which updates itself. Saves and mods are kept. If many players get this error at the same time, the file check does not help: wait for ArcaneMP's own update.

### Delete all mods

You find this button under **More options**. Use it if old mods the server no longer needs are left on the computer: ArcaneMP only turns those off. It shows what it deletes and asks first. It empties these folders:

```text
Documents\Hogwarts Legacy\Mods\87986
...\Hogwarts Legacy\Phoenix\Mods
```

It also deletes turned-off mods, mods you copied there by hand and the mods in this program's backups. This cannot be undone. Your saves are kept. ArcaneMP's own `Phoenix\ArcaneMP-ParkedMods` folder is not touched.

### Automatic fix: base game

This is for the message the base game shows when you load a character:

```text
Your mods were unable to be deactivated. Please manually delete your mods in the Hogwarts Legacy game folder before trying to load the character.
```

The program moves the content of `Phoenix\Mods` to `Phoenix\ModFixer-DisabledMods` beside it, starts the game, and puts everything back when you quit. Nothing is deleted. You can also do this by hand with **Turn mods off** under **More options**.

### Read mod error

Shows the error code and the missing mods. Changes nothing. Use **Copy report** to send it to your server's support channel.

## Saves

Your story saves are in the AppData folder (`Saved\SaveGames`). That is why the full repair does not delete the folders but moves them here:

```text
C:\Users\NAME\HogwartsLegacy_Backup
```

At the end the program puts your saves back from there by itself. If it was interrupted, use **Restore saves** under **More options**. Once everything works, you can delete this folder by hand.

## Status

The repair has been tested in a simulated Windows environment (Wine), but not yet with the real game and an ArcaneMP server.

## Building from source

Requires .NET SDK 8:

```bash
dotnet build -c Release -o out
```

This is an unofficial tool. It is not made by ArcaneMP or Warner Bros. Games.
