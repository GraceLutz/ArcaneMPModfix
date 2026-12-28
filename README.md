# Hogwarts Legacy Mod Fixer (ArcaneMP)

A Windows program for mod install errors when joining an ArcaneMP server, for example:

```text
ApplyModConfig returned Error_ModStageFailed (3) staging 153 required mod(s)
```

**Download:** [HogwartsLegacy-ModFixer.exe](https://github.com/GraceLutz/ArcaneMPModfix/raw/main/HogwartsLegacy-ModFixer.exe). No installation needed. Requires Windows 10 or 11.

> The exe is not signed, so Windows may show a warning: click "More info", then "Run anyway".

Magyar változat: [ArcaneMPModsfixer](https://github.com/GraceLutz/ArcaneMPModsfixer)

## How to use it

1. Close the game and ArcaneMP, then start the program.
2. It looks for the game (Steam, Epic, Xbox, on any drive) and for ArcaneMP. If it cannot find one of them, set its folder with **Browse**.
3. Press **Automatic fix**. The program first shows what it is going to do and asks for confirmation.
4. Start ArcaneMP and join the server.

If you still get an error, press the button again: the program then offers the full repair.

## What it does

### Automatic fix

With `Error_ModStageFailed`, the mods are downloaded but never reach the game. The program reads the missing mods from `ArcaneMP.log` and copies them from:

```text
Documents\Hogwarts Legacy\Mods\87986\<mod id>_<file id>
```

to:

```text
...\Hogwarts Legacy\Phoenix\Mods\<mod name>
```

It also creates the `Mods` folder if it is missing and clears the read-only flag. Nothing is deleted, and the mods do not have to be downloaded again. It works when the game is not on drive C: too; a misplaced `Phoenix\Mods` left on C: is moved to the game.

### Full repair (5 steps)

1. Removes the `Hogwarts Legacy` folder from AppData\Local.
2. Creates the `Phoenix\Mods` folder.
3. Removes the `Hogwarts Legacy` folder from Documents. This includes the downloaded mods, so ArcaneMP downloads them again.
4. Clears the read-only flag on the game folder.
5. Starts the base game. Wait for the shaders to load, then quit.

### Turn mods off and back on

Use this if the base game shows this message when you load a character:

```text
Your mods were unable to be deactivated. Please manually delete your mods in the Hogwarts Legacy game folder before trying to load the character.
```

1. Quit the game and press **Turn mods off**. The program moves the content of `Phoenix\Mods` to `Phoenix\ModFixer-DisabledMods` beside it. Nothing is deleted.
2. Start the base game and load the character.
3. Before you join the ArcaneMP server again, press **Turn mods back on**.

### Read mod error

Shows the error code and the missing mods. Changes nothing. Use **Copy report** to send it to your server's support channel.

## Saves

Your story saves are in the AppData folder (`Saved\SaveGames`). That is why the full repair does not delete the folders but moves them here:

```text
C:\Users\NAME\HogwartsLegacy_Backup
```

**Restore saves** puts the saves back from there. Once everything works, you can delete this folder by hand.

## Status

The repair has been tested in a simulated Windows environment (Wine), but not yet with the real game and an ArcaneMP server.

## Building from source

Requires .NET SDK 8:

```bash
dotnet build -c Release -o out
```

This is an unofficial tool. It is not made by ArcaneMP or Warner Bros. Games.
