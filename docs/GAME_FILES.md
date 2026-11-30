# The player's game files: full version or shareware

The port is an engine. It ships none of Mordor's data and reads the files of the player's own
copy of *Mordor: The Depths of Dejenol* - installed, or unpacked by the port from the installer the
player bought (below, "The installers"). Without that copy there is nothing to play -
that is what keeps it to players who have the game, not a check in the code. This is the first step
towards an open-source engine that players run against a copy they have.

It plays either release:

- the **full** (commercial) release, as the full MORDOR.EXE plays;
- the **shareware** ("PUBLIC Limited Version"), as the limited MORDOR.EXE plays - its three
  levels, its dead chutes, its caption and boxes (below).

The only thing that keeps the game from starting is the files it needs being missing or unreadable.

Code: `src/Mordor.Core/GameFiles.cs` (`GameFiles.Check`, `GameFolder`), `src/Mordor.Core/LimitedVersion.cs`
(the limited build's behaviour), `src/Mordor.Core/Saves.cs` (the saves folder),
`src/Mordor.App/GameFolderWindow.cs` (the first-run window), the start-up in `src/Mordor.App/App.axaml.cs`,
`src/Mordor.Core/InstallerUnpack.cs` and `src/Mordor.Core/Extraction/Lzma.cs` (the installers).
Checks: `selfcheck` ("the game files and the limited build", "the installers, unpacked") and
`Mordor.UiCheck` ("the first-run window", "the first-run window, given an installer").

## How the original tells its two releases apart

It does not, at run time. The shareware is the same source compiled with its "limited" constants
switched on. In the full `MORDOR.EXE` each is a constant False, or 15, or a variable nothing sets:

| constant | what it does | where | in the full build |
|---|---|---|---|
| `m009C` | title bar " (Limited Version)" | FRMMAIN.BAS:148-152, `If m009C = True` | `Const m009C = 0` (FRMMAIN.BAS:34) |
| `m009C` | goodbye box asking players to pass on the shareware | FRMMAIN.BAS:240-248, `If m009C = False` | shown |
| `mc015E` | "LIMITED VERSION: Request to go to Level n is Denied.", and the level clamped to it | MAZEMOD.BAS:409-422 (fn0A0B, which every change of level goes through) | `mc015E = 15`, the same as the deepest level `mc015C = 15`: never fires |
| `m0622`, `mc0624` | TAKE on a chute on the last level: "You cannot take this Chute in the Limited Version." | MAINMOD2.BAS:3997-3998, `If m0622 = True And DungeonLevel = mc0624` | `Const m0622 = 0`, `Const mc0624 = 15` (MAINMOD2.BAS:224-225) |
| `m0622` | "This is the PUBLIC version of Mordor" box, captioned "Public Version", at start | MAINMOD2.BAS:6339-6345 (sub10F8), called from Sub Main at 6455 `If m0622 Then`, before the frame is shown | never called |
| `m02A6` | a teleporter to past the last level: "..but it doesn't go anywhere in the limited version..." | MAZEMOD.BAS:1794-1796, `If m02A6 = True And Z2 > mc015E` | a Static (1535) nothing sets |
| `m02A6` | a chute walked onto on the last level: "There is a chute here, but it doesn't do anything in the Limited Version." | MAZEMOD.BAS:1840-1841, `If m02A6 = True And DungeonLevel = mc015E` | the same |
| `m0032` | About's "Ordering Info" button (FRMABOUT.FRM: at 90,1080, 1425x285, hidden), which opens frmOrderInfo (FRMORDER.BAS) | FRMABOUT.BAS:24, `If m0032 = True Then cmdInfo.Visible = True` | a Dim nothing sets |
| `m00A8` | the main menu's About button captioned "Ordering/&About" | FRMMENU.BAS:162, at the end of Form_Load | a Static never set |
| `gv0180` | "Limitation Notice": "PUBLIC BETA ... only n dungeon levels", then `Limited=True` written to MORDOR.INI, shown until that key holds a "T" (the shareware sets it, with n = 3: observed in the original shareware 2026-10-26) | MODULE1.BAS:932-940, sub03E3, called from Sub Main at 6437 before the data is read | never set (and `gc0182` = 15) |
| `m002E` | "Limited " before the version on the splash | FRMWELCO.BAS:14-16, a Static | never set |

Every one of those strings is still in the full MORDOR.EXE (checked with `strings`): the VB3
compiler kept both branches. So there is no string in the program that marks a release, and the
constants live in p-code that only the decompiler reads. The program is not a usable test.

`[Loading Information] Limited` in MORDOR.INI is not one either: only the `gv0180` branch above -
the shareware's Limitation Notice - ever writes it (and only `True`), the full build never clears it,
so a player who once ran the shareware keeps `Limited=True` in the Windows folder's MORDOR.INI for good. (The user's own copy has
`Limited=False` in its folder's MORDOR.INI - not a file MordorSetup.exe holds.)

## What the shareware lacks

The developers say it in three places:

- MORDOR.WRI (in the install, "Mordor 1.1 Information"): "For those of you who have the PUBLIC
  Limited Version (or Shareware) version of MORDOR, the only difference between the version you are
  playing and the FULL version of MORDOR is that the Shareware version is limited to 3 dungeon
  levels. Of course because of that limitation, you're missing out on over 90% of the game - more
  levels, more monsters, more items". And: "All characters created with the Shareware version of
  Mordor are 100% compatible with the commercial version!"
- FRMORDER.BAS:17: "The full commercial version of MORDOR has so many more Monsters, Items and
  Dungeon Levels than the PUBLIC version".
- MAINMOD2.BAS:6342: "hundreds of additional monsters, items and over a dozen more levels".

The full release's data, measured on the user's copy (Mordor 1.1, unpacked from MordorSetup.exe,
the Tarma InstallMate 9 installer Decklin's Domain sells - not installed by it, which Windows 10 and
11 refuse; below, "The installers"):

| file | holds | full 1.1 |
|---|---|---|
| MDATA11.MDR (339,606 bytes) | dungeon; first word = number of levels | **15** levels |
| MDATA5.MDR (64,623) | monsters; `LevelFound` per monster | deepest 16 |
| MDATA3.MDR (46,103) | items; `Floor` per item | deepest 16 |
| MDATA1/2/3/5 | open with a version string | "1.171" |

### The shareware, measured (2026-10-25)

The real shareware: `MORDOR11.ZIP` from the Internet Archive,
<https://archive.org/details/MordorTheDepthsofDejenol_1020>, 106 files dated 10 June to 6 July
1995 (MORDOR.EXE 6 July 1995, 14:40). Against the full 1.1 above, by SHA-256:

| file | shareware | full 1.1 |
|---|---|---|
| MDATA1.MDR, MDATA2.MDR, MDATA3.MDR, MDATA5.MDR, MG11.DLL, CMDIALOG/MCI/MSGBLAST/THREED/VSVBX.VBX, WAVMIX16.DLL, all 71 WAVs and 16 MIDs | **identical** - e.g. MDATA5 `c26ebd92...5b1c8739`, MDATA3 `babf9ede...7988d7c7`, MDATA1 `b8086bf8...bc2d032f`, MDATA2 `cd811db2...001908dd`, MG11.DLL `b0a9dbd5...6c661680` | the same files |
| MDATA11.MDR | 68,166 bytes, **3** levels, `f2498923...f8373c14` | 339,606 bytes, 15 levels, `866551e7...6dfadc16` |
| MORDOR.EXE | 1,199,121 bytes, `bde2daac...d9356d14` | 1,199,377 bytes, `5284a6a7...0ba7d197` |
| MORDOR.HLP | 861,890 bytes, `00db3697...df1889e0`, titled "Mordor HelpLesson" | 842,686 bytes, `631126a5...b988b6d8`, "M1: Depths of Dejenol Help Lesson" (the 2015 edition's, "1994 to 2015 Decklin's Domain") |
| MORDOR.WRI | 8,320 bytes, "Mordor 1.1 Information (7/5/95)", `0f23e4d2...a107c58c` | 9,216 bytes, `d41ef39f...9dbefd66` |
| only in one | SETUP.EXE, FH_BMP.DLL, MMSYSTEM.DLL, WAVEMIX.INI | VBRUN300.DLL, VBCTL3D.VBX, MORDOR.INI, SUPPORT.WRI (and the user's install has the 2015 edition's extras: cityw1.png, dmainw1.png, MORDOR.chm ...) |

So **the shareware does not lack monsters or items in its data**: its bestiary (MDATA5) and its
treasure (MDATA3) are the full game's byte for byte - the deepest monster found on level 16, the
deepest item on 16 - and so are its races, guilds and spells (MDATA1, MDATA2), its pictures
(MG11.DLL) and its sounds and music. Only the dungeon stops: MDATA11 holds three levels. The "more
monsters, more items" of MORDOR.WRI and the order form are what a shareware player never meets
below level 3, not what the files leave out. Its three levels have the same squares, secret doors
(1, 12, 18) and teleporters (4, 4, 6) as the full game's first three, but MDATA11 is not cut from
the full file byte for byte (no 64-byte run of it is in the full one). The level-3 teleporters with a fixed destination below (three) and its two chutes that
drop past level 3 are all on level 3, where the limited build makes them do nothing.

**The shareware's MORDOR.EXE is an earlier build**, not the full one with its switches flipped. It
is dated 6 July 1995; About's date `gc0196` in it is "7/6/95", where the full build has "7/20/95";
its order form says "$39.95", where the full build's (never shown) says "$39.99" - as its
MORDOR.WRI does ("You can now order the full version of MORDOR for only $39.95 + S&H!"). Its other
strings differ too: it has no "Please use the Mordor EXIT buttons to leave the game." or "Exit
Mordor" (the full build's refusal of the close box), no "THANK YOU FOR PLAYING MORDOR!" box text but
a "Thank you for playing MORDOR!", "If you would like to distribute the Shareware version of Mordor,
you can find it on most game FTP sites, ...", "See MORDOR.WRI for more Information!", "PLEASE DO NOT
DISTRIBUTE!" and "This is the Commercial version of Mordor, NOT the Shareware version.", and an
older piracy line. Its p-code has not been decompiled, so what those do in it is not known; the
port keeps to the full build's decompiled branches (below) and takes from the shareware's program
only the two strings the limited build shows that differ: the price and the date. Every other line
the limited build shows - the caption, the Public Version box, the LIMITED VERSION line, the dead
chute and teleporter lines, the rest of the order form - is in the shareware's MORDOR.EXE word for
word.

`tools/check.sh` passes against this folder: the checks that hold figures of the full game's
dungeon or help print "full game only (this folder is the shareware)" and are skipped, and what
can be held to the shareware is checked instead.

## The check (`GameFiles.Check`)

In order; the first that fails is the answer, and the player is told which:

1. The folder exists.
2. **Required files**: `MORDOR.EXE`, `MDATA1.MDR`, `MDATA2.MDR`, `MDATA3.MDR`, `MDATA5.MDR`,
   `MDATA11.MDR` - what the port reads (sounds and music are optional, as they are now). The MDR
   files may be in the game folder or its `DATA` subfolder. Optional `.MID` and `.WAV` files may be
   in the game folder or its `MUSIC` subfolder. Missing required files: refused.
3. `MORDOR.EXE` is a Windows 3.1 program (MZ, then NE), as Mordor 1.x is. Not: refused.
4. MDATA1, 2, 3 and 5 open with a data version string (`digit.digit...`); the number itself is not
   checked, so a 1.0 or another 1.1 pressing reads too. Not: refused.
5. Every data file parses with the port's own loaders. Not: refused as damaged.
6. **Which release**: MDATA11 holds at least **15** levels (fn0A0B's own limit), some monster is
   found on level 15 or below, and some item likewise: the full game (`Full`). Less is the
   shareware (`Limited`) - **played**, as the limited build. The real shareware is told by the
   first of the three alone: its monsters and items reach level 16 as the full game's do (they
   are the same files); the other two are for a copy cut down some other way.

No whole-file hash is required: other full releases (1.0, CD against download) need not match
byte for byte, but they will hold fifteen levels. The SHA-256 of the 1.1 MORDOR.EXE is kept
only to *name* a recognised copy ("Mordor 1.1 (full release)") in the log.

Step 6 only chooses behaviour, as the original's two builds differ; it never refuses. A copy that
has been edited to look full is simply played as the full game.

## The shareware, played as the limited build (`LimitedVersion`)

With the shareware's data, `LimitedVersion.On` is set at start (and when the first-run window
accepts a folder), and the port takes the limited build's branches:

| behaviour | port |
|---|---|
| the city and dungeon frames are captioned "Mordor 1.1 (Limited Version)" | `CityWindow`, `DungeonWindow` constructors |
| the main menu too is captioned "Mordor 1.1 (Limited Version)": frmMain's caption, set by MDIForm_Load before the menu comes up (FRMMAIN.BAS:148-152), observed over the shareware's menu 2026-10-26. The port's menu stands in for the frame there, and with the full game's data takes the full build's "Mordor 1.1" (the Else branch, FRMMAIN.BAS:150-151) | `TitleWindow` constructor |
| the help window is captioned "Mordor HelpLesson", the shareware help's own title (the TITLE in the help file's internal SYSTEM file, as WinHelp captioned it; observed in the original shareware 2026-10-26). Not a switch: the help window takes the title of whichever MORDOR.HLP it reads - the full 1.1's is "M1: Depths of Dejenol Help Lesson" | `HelpWindow`, `GameArt.HelpTitle` |
| no "THANK YOU FOR PLAYING MORDOR!" box on the way out | `OriginalBox.ThankYou` (the menu's Exit, a session end) |
| the main menu's close box asks "Exit Mordor?" (Yes and No, captioned "EXIT") and a Yes quits, with no goodbye box - the full build refuses it with "Please use the Mordor EXIT buttons to leave the game." (FRMMAIN.BAS:171-175). Observed in the original shareware 2026-10-26, at the menu only: the city's and the dungeon's close box were not tried there, so they keep the full build's refusal | `TitleWindow`, `OriginalBox.RefuseCloseBox`, `LimitedVersion.CloseBoxAsksToExit` |
| the "Limitation Notice" (MsgBox 48): "NOTICE!", "Because this is a PUBLIC BETA version of MORDOR, only 3 dungeon levels are currently available.", "This message will not appear again." - first of all, before the Public Version box, and then never again | `TitleWindow` on opening. The original writes `Limited=True` to the Windows folder's MORDOR.INI after it; the port writes the same key to the saves folder's `settings.ini`, as it does `NotFirstTime`. Seen in the original shareware 2026-10-26 first thing on every run, because under OTVDM the INI write did not last
| the "Public Version" box (MsgBox 64) once a run, before the menu's own welcome | `TitleWindow` on opening. The original shows it before its frame comes up; the port has no frame apart from the menu, so it comes over the menu |
| a level past 3 asked for: "LIMITED VERSION: Request to go to Level n is Denied." in the message list, and level 3 instead. Levels past 15, or below nought, are left alone as fn0A0B leaves them | `DungeonWindow.ChangeLevel` (stairs, teleporters, Sanctuary); a chute's landing, a line for each member who goes down, as sub08F5 calls fn0A0B for each (MAZEMOD.BAS:114-115); the Teleport spell clamps before its fall and rock tests, as fn0A0B comes before them (MAINMOD2.BAS:5823). Stairs down on level 3 still go to fn0A0B, which denies them |
| TAKE on a chute on level 3: "You cannot take this Chute in the Limited Version." | `DungeonWindow`'s TAKE |
| a chute walked onto on level 3: "There is a chute here, but it doesn't do anything in the Limited Version.", and the square routine goes on | the square routine |
| a teleporter record whose Z2 is past 3: "..but it doesn't go anywhere in the limited version...", nobody moves, and the square routine goes on | the square routine |
| the main menu's About button reads "Ordering/&About" (frmMenu's Form_Load, FRMMENU.BAS:162, `If m00A8 = True`, a Static the full build never sets; observed in the original shareware 2026-10-26), and opens frmAbout as ever (117) | `TitleWindow`, `LimitedVersion.AboutReadsOrdering` |
| About shows "Ordering Info", which opens "Mordor Ordering Information" (frmOrderInfo, laid out from FRMORDER.FRM, text from FRMORDER.BAS), at the price the player's MORDOR.EXE says: "$39.95" in the 1995 shareware's, "$39.99" in the demo's, as in the full build's FRMORDER.BAS:18 (Known follow-ups, below) | `AboutWindow`, `OrderInfoWindow`, `LimitedVersion.OrderInfo`, `LimitedVersion.ReadProgram` |
| About's "Version 1.1 (Last Edited ...)", the player's MORDOR.EXE's `gc0196`: 7/6/95 in the 1995 shareware's, 7/20/95 in the demo's, as in the full build's (MAIN.TXT:36) | `AboutWindow`, `LimitedVersion.LastEdited`, `LimitedVersion.ReadProgram` |

**Values, and which are inference.** The full build's `mc015E` and `mc0624` are 15; the limited
build's are taken as **3**, the shareware's depth in MORDOR.WRI ("limited to 3 dungeon levels") and
in its MDATA11 (measured, above) - in the full build both equal the deepest level, and the
shareware's deepest is 3. The shareware's own program has not been decompiled, so its constants
themselves are not read; the price and the About date are, from its strings. `m009C` and
`m0622` are constants that are 0 in the full build and so True (-1) in the limited one. `m02A6` and
`m0032` are variables nothing assigns in the full build's decompile; they are taken as on in the
limited build, since their only effects are lines that say "limited version" and the order form.

**Not switched**, on purpose: frmWelcome's "Limited " - the port has no splash screen. The `gv0180`
"PUBLIC BETA" notice was left out too until 2026-10-26, as a beta build's flag whose text named
`gc0182` = 15 levels; the real shareware shows it, saying 3 (observed in the original shareware
2026-10-26), so it is switched with the rest.

## Where the port looks (`GameFolder.Resolve`)

1. `MORDOR_GAMEDIR` (test hooks, check.sh's start-up smoke, or anyone who wants to say it outright).
2. `[Loading Information] GameDir=` in the launch settings,
   `%APPDATA%\OpenDejenol\settings.ini` (`MORDOR_LAUNCH_INI` replaces the path, for tests).
   This cannot be the saves folder's `settings.ini`, where the port keeps its other settings:
   the saves folder can depend on the game folder (below).
3. Found:
   - a `game_files` folder beside the port or beside any folder above it - as
     `Desktop\mordor\game_files` sits beside `Desktop\mordor\port` - or the port's folder itself;
   - the games the port unpacked from the installers, `%LOCALAPPDATA%\OpenDejenol\game\full` and
     then `\shareware` (`MORDOR_UNPACK_DIR` replaces `...\game`; below, "The installers");
   - `[File Information] BasePath` in MORDOR.INI in the Windows folder, which is how the original
     finds its own data (MAINMOD.BAS:1193-1196);
   - an uninstall registry entry whose DisplayName contains "Mordor" (its InstallLocation, else
     the folder of its icon or uninstaller);
   - `Mordor`, `Mordor v1.1`, `Mordor v1.1 The Depths of Dejenol` ... under Program Files (both)
     and `%LOCALAPPDATA%\Programs`, `C:\MORDOR`, `C:\GAMES\MORDOR`. (MordorSetup.exe's own
     default, read out of its project, is `INSTALLDIR` = "Mordor v1.1 The Depths of Dejenol" in
     Program Files (32-bit); the others are guesses, and the pickers cover the rest.)

1 and 2 are the player's word: a folder named there that cannot be played is reported on the
first-run window, not silently passed over; a shareware one is played. Found folders are tried in
order; the first full one wins, and with none the first shareware one.

## First run

With no Mordor to play, the menu is never made. A small window comes up instead, headed "Mordor
game files not found", saying that the port plays the player's own copy, that it needs Mordor's
own files (MORDOR.EXE and the MDATA files), that the shareware plays as the shareware did with its
three levels, that Decklin's Domain's packages (M1FULL.zip, MordorSetup.exe, and the free MordorDemoSetup.exe)
do not run on Windows 10 or 11 and the port unpacks them instead, and what was wrong with the
folder found.

- When M1FULL.zip, MordorSetup.exe or MordorDemoSetup.exe is in the player's Downloads folder (the Downloads
  known folder, wherever it has been moved; `MORDOR_DOWNLOADS` replaces it for the checks), the
  window says so - "Found MordorSetup.exe in Downloads." - with an "Unpack it" button. It is
  offered, never unpacked unasked.
- "Use the installer..." opens a file picker (`*.zip` and `*.exe`, starting in Downloads) for the package.
- Either unpacks it (`InstallerUnpack.Unpack`, below) off the window's thread, the buttons off and
  "Unpacking MordorSetup.exe ..." shown meanwhile. A file that is not one of the installers keeps
  the window up with "This file isn't a Mordor installer OpenDejenol can read. Choose
  M1FULL.zip, MordorSetup.exe or MordorDemoSetup.exe, as downloaded from Decklin's Domain."; what was wrong
  with the file goes to the crash log.
- "Locate Mordor..." opens a folder picker, for a Mordor installed some other way; the folder
  picked is checked again (its `game_files` too, if the folder above was picked by mistake).

A folder whose files are there and read - full or shareware, picked or unpacked - has its pictures
and help read out (below; off the window's thread, "Preparing the game files ..." shown and the
buttons off until the menu is up), is written to the launch settings and the menu comes up;
anything else keeps the window up with the reason. "Exit" quits. A start with a Mordor already
known whose pictures and help are not yet in the cache (the first, or after the game files change)
shows a small window saying "Preparing the game files ..." meanwhile; one that finds them shows
nothing before the menu.

With the developer's layout (`Desktop\mordor\port` beside `Desktop\mordor\game_files`) nothing of
this is seen: the folder is found beside the port and nothing is written.

## Saves (`Saves.DirFor`, `SaveFolder`)

Where the saves folder is, in order:

1. `MORDOR_SAVES`, for the smoke tests' throwaway characters.
2. `<game folder>\..\saves` - where the port has always kept them, as `Desktop\mordor\saves` sits
   beside `Desktop\mordor\game_files` - **when that folder exists and has anything in it**. An
   existing setup goes on exactly as before.
3. Otherwise `%APPDATA%\OpenDejenol\saves`, the player's own: a Mordor installed under Program
   Files has no writable folder beside it. It is named, not made, until the first save writes
   into it (every save makes its folder if need be).

Nothing is ever moved or copied from one to the other.

`%APPDATA%` here and below is .NET's ApplicationData: `~/.config` on Linux. On macOS, where .NET
gives `~/.config` too, the per-user folder is `~/Library/Application Support/OpenDejenol` instead,
the Mac's place for an app's own files (`UserFolders.RoamingParentFor`) - unless the Mac ran one of
the first macOS builds and already has `~/.config/OpenDejenol`: that folder, with its launch
settings and per-user saves, goes on being used where it is. Nothing is moved, so nothing can be
lost or split between the two. Checked with given inputs in `selfcheck` (the game files section).

### What is in it (the 0.2 layout)

From 0.2 the saves folder `S` holds a tree in which every kind of file has its own place
(docs/design/SAVES-0.2.md, section 3). `SaveFolder` is the one owner of every path in it: no other
code puts a saves-folder path together (a `selfcheck` scan of `src/` fails if any does).

```
S/saves-format.json          the marker: {"Format":2,"WrittenBy":"<version>"} (SaveFormat)
S/world.lock                 present while a game has the world open (below)
S/characters/<id>.jsonl      one character each: its append-only log (below)
S/world/roster.bin           the record order (MDATA4's), each slot a character's id or blank
S/world/parties.bin          the remembered parties (MDATA12), by the leader's id
S/world/world.bin            the deepest level anyone has reached (MDATA8 record 2)
S/world/automap/01.bin ...   the automap (MDATA8), one file a level
S/world/dungeon/01.bin ...   the rooms and respawn tally (MDATA10), one file a level
S/world/library.bin          the Library (MDATA13)
S/world/records.bin          the Hall of Records (MDATA14)
S/world/store.bin            the General Store's shelves (MDATA6)
S/world/confinement.bin      the Confinement's pens (MDATA15)
S/world/guildmasters.bin     the guildmasters (MDATA7), by character id
S/world/guildlog.bin         the guild log (MDATA9); guildlog-before-clean.bin, its copy before a clean
S/mods/<mod id>/             each mod's own files (IModContext.DataDirectory)
S/config/settings.ini        the Options, window places, mods switched on: this machine's
S/config/mods/<mod id>/      each mod's machine-only files (IModContext.LocalDirectory): iCloud Saves' record
S/logs/                      saves-journal.log, mods.log, crash.log
S/recovery/damaged/          world files that would not read, and character logs' torn last lines
S/backups/                   the world's backups: daily-<stamp>.zip (20 kept), before-<what>-<stamp>.zip (below); Options' Backup starts here
S/exports/GUILDLOG.TXT       the guild log clean's print
S/0.1-files/                 after a conversion from 0.1: the files 0.1 wrote, unchanged (below; IModContext.LegacyDataDirectory)
S/gamedata/<name>/           a copy of game data files the player made (below, "Game data copies")
```

The world files are small binary files in one container format ([SAVE_FORMAT.md](SAVE_FORMAT.md)):
the magic `ODJ` 0x1A, the kind and its version, the payload's length and the first 8 bytes of its
SHA-256. Each is written whole, beside itself and moved over it (`SafeFile.WriteKeepingPrevious`),
and the one it replaced stays as `<file>.prev`, so a crash part way through leaves the file whole and
the save before it too. The automap and the dungeon write only the levels that changed since their
files were written.

**Characters: an append-only log each.** A character is `characters/<id>.jsonl`, named by its id
(twelve characters of lower-case Crockford base32, drawn at creation and never changed): its first
line is the whole character, with `"Format":2` and the id, and every save after it appends one line
with only what changed and why - its cause, one of `SaveCause`'s approved phrases ("fight won",
"item used", "level up", ...), and a detail (the item, the spell, who raised them). A save that
changes nothing appends nothing. Every line carries the hash of the whole character after it, so
loading replays and checks the lot ([CHARACTER_LOG.md](CHARACTER_LOG.md); `Storage.CharacterFiles`).
The name lives only in the log; the roster, the parties, a carried body and the guildmasters refer
to characters by id (docs/FIDELITY.md, "Guildmasters by id", "Remembered parties by id"). The Bank
is written at its forty slots, an empty one `null`, as the pack is. The last good copies 0.1 kept
(`recovery/last-good/`) are retired: a crash costs at most the record being written.

- **A torn last line** (the game killed part way through a save) is dropped: its bytes are kept in
  `recovery/damaged/<id>-<stamp>.tail`, crash.log and the journal say so, and the character loads as
  at the record before; the next save cuts the file back. No box: nothing else is lost.
- **A corrupted log** - anything else wrong in it: a record whose hash does not match, a gap in the
  numbering, a first line that will not read, a file changed by hand - is never loaded and never
  written. The player is told in a box at the main menu, crash.log has why, and the menus' lists
  (Load, Exchange, the morgue, Ask to Join, a party's autoload) leave it out.
- **The start stops on a character it cannot play** (the owner's call, 2026-11-29): while
  `characters/` holds a 0.1 character's file (`<name>.json`), a 0.2 character whose stored name the
  name rules (below) would not store as it is or whose name another 0.2 character has ignoring case
  (both of a pair), or a corrupted log or other file that is no character, the game is refused at the
  start like a 0.1 folder (no journal, no mods, no write) and the title shows one box naming each with
  its status in the Save Tool's words - "These characters need to be fixed before OpenDejenol can
  start: Sa"ra (v0.1), Bob (Name clash), bob (Name clash). Open the OpenDejenol Save Tool to fix
  them, then start OpenDejenol again. OpenDejenol will close now." - and closes. A log with only a
  torn last line does not stop it, nor does a hidden file (a name starting with `.`, as macOS's Finder
  leaves). The same listing as the tool's (`CharacterFiles.StartProblems`, `ToolCharacter.ListAll`).
  A name clash found while the game runs (a file copied in meanwhile) is held back, never loaded or
  written, and said in crash.log. Their names stay taken.
- **A character copied in** from another world: a 0.2 log whose name is free here simply plays (it
  goes to the end of the roster, as one the roster has no record of); one whose name is taken is a
  name clash, and a 0.1 file a v0.1 character (above), for the Save Tool. Copying over an existing
  character's own file is the player's to do. A body a character carries whose id is no character of
  this world (one carried in from another world) is not carried: the character loads carrying
  nothing, with no box. A 0.1 file at the top of the saves folder is the "both formats" refusal
  below.
- **Changed under the game** (a sync client, a second copy, a hand edit while it runs): a log not the
  length the game left it is not written again that run; the save is refused and said.

Checked in `selfcheck` (safe saving and the character logs in play; why a character is saved) and
by the scripted playthrough, whose two characters' logs must replay to the characters as the game
last had them, with the causes of what was done.

**A world file that will not read** - its magic, length or checksum wrong, or a payload that does
not parse - is moved to `recovery/damaged/` with a time stamp (`world-library-20261128-120355.bin`;
its `.prev` copied beside it), the player is told in a box at the main menu, as for a corrupted
character log, and crash.log has why. For the rest of the run nothing writes that file: whatever the
game goes on to change in it, the save is not made, so an empty one never replaces what was there
(the 0.1 automap, Hall, guildmasters, roster and pens answered a bad file with an empty one, which
the next save wrote over it). The next start finds no file there and begins it afresh; what it
held is in `recovery/damaged/`. The title reads every world file once, so damage is said before
play. A file held by something else at that moment (a virus scanner, a sync client) is not damage:
it is read-only for that load and left as it is. A file a newer version wrote is left where it is
and not written. (`Storage.WorldFiles`; checked in `selfcheck`, the world's files section, every kind
in turn.)

**One game at a time: `world.lock`.** While a game has the world open, `world.lock` at the top of
the folder holds its process id, the machine, when it started and when it last said it was still
there, refreshed every minute; it goes when the game closes. A second game started on the same
folder is refused at the title with a box naming the first ("These saves are open in another
OpenDejenol (process 1234 on DESKTOP, since ...)"), before it reads or writes anything else. A lock
is stale, and taken over, when its process on this machine is gone (or the id is another
program's now), when another machine's lock has not been refreshed for five minutes, or when it
will not read. (`WorldLock`; `selfcheck` and the window checks.)

**Backups (`Storage.WorldBackups`; docs/design/SAVES-0.2.md 8).** The port keeps zips of the world in
`backups/`, on its own, beside the original's Options Backup and Restore (which stay as they were:
a copy of the world as a folder tree, wherever the player chooses):

- **What:** the world - `saves-format.json`, `characters/`, `world/`, `mods/`, `gamedata/` - each file
  at its path with `/` between the parts, and a `manifest.json`: every file's size and SHA-256, a
  world hash over them (SHA-256 of each path, LF, its SHA-256, LF, in path order), and the characters
  by id and name, with a character log's last `seq` and hash. Never `config/`, `logs/`, `recovery/`,
  `exports/`, `backups/` itself, the lock, a `.tmp` or a `.prev`.
- **Daily:** `daily-yyyyMMdd-HHmmss.zip` (local time), taken at the start and at each save point (back
  in town, the game ending) when the newest daily is more than 24 hours old - so a game left running
  for days still gets one. A world identical to the newest (the same world hash) is not packed again;
  that zip's date is moved on instead, and its name never changes. The 20 newest are kept.
- **Event:** `before-<what>-yyyyMMdd-HHmmss.zip`, before something changes the world wholesale:
  `before-delete` (a character deleted at the main menu), `before-restore` (Options' Restore, and a
  backup put back), `before-import` (Import Original Saves; until 0.2 a `before-import-<time>` folder),
  and the kinds the converter and the iCloud Saves mod take (`before-conversion`,
  `before-icloud-restore`). The Save Tool takes none before its changes; its Backups page's **Take
  backup** takes a daily one, as above, when the player asks. The last 10 of each kind are kept,
  apart from the dailies; they never compact. One that cannot be made stops what it protects.
- **Every zip is checked before it exists:** written as `<name>.zip.tmp`, flushed to disk, read back
  and checked against its manifest (each file's size and SHA-256, the world hash, each character log
  replayed to its last hash), then renamed into place. A `.tmp` a crash left is removed at the next
  start. A character log that does not replay is kept as it is, said damaged in the manifest.
- **Compaction after a daily backup** (4.9): each character log whose bytes on disk are still exactly
  the bytes in that zip is rewritten as one line naming the zip in `history` (CHARACTER_LOG.md); then
  the dailies beyond 20 are deleted. A crash before the rename leaves no backup and nothing compacted;
  after it, logs not yet compacted, done at the next backup; no record is ever lost that is not in a
  checked zip. A log past about 5 MB runs the same sequence out of schedule, checked after each of the game's saves
  (at most once an hour; the log the game has open is compacted through the game's own object).
- **Restore** (`WorldBackups.Restore`, for the Save Tool and the main menu only): the zip checked whole
  (a damaged one changes nothing), a `before-restore` backup of the world as it is, every file of the
  zip written, and only then the world files the zip lacks removed.

A daily backup that cannot be made is said in crash.log and the game goes on. Checked in `selfcheck`
(the world's backups section, scratch folders only, with a crash injected after each step).

**A 0.1 saves folder** is converted at the start, without asking: below. A folder whose marker says a
Format above 2 (a newer version's) is refused at the title, as before.

### Converting 0.1 saves (`Storage.Converter`, from 0.2)

A 0.1 saves folder - 0.1 progress at the top (a character's `*.json`, `roster.json`, `automap.json`,
`dungeon*.json`, `MDATA9.MDR`, `party-*.json`, ...) and no Format 2 marker - is never played or
written by 0.2 as it is. Until it is converted not a line of the journal, the crash log or
a mod's log goes into it (every write under it is refused, `SafeFile.RefuseWritesUnder`; the app
opens no journal and no mods on it). At the title, before anything is read for play, in this order
(docs/design/SAVES-0.2.md 7.1; `Converter.Survey`):

1. **A conversion cut short after its plan** (`.converting/plan.json`): finished without asking, and
   a box says so: "The upgrade of your save files from the OpenDejenol 0.1 format to the 0.2 format
   was cut short last time. It has been finished now."
2. **A conversion cut short before it** (`.converting/` with the converter's `.staging` mark and no
   plan): nothing at the top had moved; the staging folder is removed and the start goes on.
3. **A 0.2 world** (Format 2): played. A newer game's (above 2) is refused. **A 0.2 world with 0.1
   progress files at its top as well** (`SavesState.Mixed`, 7.5): refused - see "0.1 and 0.2 saves
   together" below.
4. **0.1 progress: converted without asking** (the owner's call, 2026-11-29: there is nothing for
   the player to decide, and 0.2 cannot play 0.1 files), then one box: "Your save files have been
   upgraded from the OpenDejenol 0.1 format to the 0.2 format. Your 0.1 files are kept, unchanged,
   in the saves folder's 0.1-files folder." - with what could not be read and what of the player's
   was left in place, when there is any. A conversion that stops says why and closes the game,
   nothing moved; it is tried again at the next start.
5. **Only 0.1's settings and logs** (and the mods' files): nothing to convert. `settings.ini` is
   copied to `config/` and they move into `0.1-files/`; the start goes on with a fresh world.

**The conversion in place** (`Converter.ConvertInPlace`), with the world locked:

1. The top level is sorted into **0.1's own** - the world files' fixed names, `dungeon.json.old`,
   `party-*.json`, any other `*.json` 0.1 takes for a character (one that reads with a name, or will
   not read at all), `settings.ini`, `saves-journal.log`, `mods.log`, the bundled mods' files, the
   leftovers of any of these (`.tmp`, `.bad-<stamp>`, `.good`), the 0.1 marker, `last-good/`,
   `damaged/`, and `BACKUP/` (whole when it holds only the import's `before-import-<stamp>` folders,
   else just those) - and **the player's**, everything else (a `BACKUP-OLD/`, notes, another mod's
   file), which stays where it is. An entry of the player's with a name the 0.2 world needs
   (`config`, `logs`, `characters`, `world`, `mods`, `0.1-files`) stops the conversion before
   anything is done, naming it.
2. 0.1's own entries are zipped into `backups/before-conversion-<stamp>.zip`: written as `.tmp`,
   flushed, opened again and checked against its manifest (each size and SHA-256), then renamed into
   place: one of the event backups above (`WorldBackups.TakeEntries`), kept with the others but never restored as a world.
3. The folder is read by `V01Reader`, which changes nothing; every character gets an id, the roster,
   parties, carried bodies and guildmasters are resolved to ids (`SaveWorld.AssignIds`), and every
   name is held to the name rules (below).
4. The 0.2 world is written into `.converting/` (its `.staging` mark first): each character a
   one-line log `characters/<id>.jsonl`, cause `converted from 0.1`, detail its 0.1 file; the
   world's binary files; an empty `mods/` (each bundled mod brings its own 0.1 file over from
   `0.1-files/`); `config/settings.ini`, the 0.1 one byte for byte; `logs/conversion-<stamp>.txt`,
   the report; and `saves-format.json`,
   `{"Format":2,"WrittenBy":"<version>","ConvertedFrom":{"Kind":"0.1","WrittenBy":"0.1.8","At":"..."}}`
   (a later version's stamp keeps `ConvertedFrom`).
5. It is read back by `V02Reader` - every log replayed and its hashes checked, every character read
   as the game reads one, every world file decoded - and compared with what was read, part by part
   and field by field. A difference removes the staging folder and stops; nothing at the top has
   moved.
6. The plan, `.converting/plan.json` (through SafeFile): 0.1's own entries into `0.1-files/` with
   their relative paths, then the staged entries to the top, `saves-format.json` last.
7. The moves, one rename each. The 0.2 marker's arrival is the commit. Then the plan and the staging
   folder are removed.

A crash before the plan leaves the top level as it was, and the next start removes the staging
folder and offers again; from the plan on, the next start makes each move whose source is still
there and whose destination is not, so none is made twice and none is lost. Nothing is deleted but
the converter's own staging folder and plan. After it a box says what was done: how many
characters, where the 0.1 files and the backup are, the files that could not be read (kept in
`0.1-files/`), and every entry of the player's left where it was. 0.2 never changes `0.1-files/`;
the player may delete it once they no longer want it. The guild log's spare copy (`MDATA9B.MDR`),
its print (`GUILDLOG.TXT`) and `dungeon.json.old` are kept there and not carried into the world.

**Characters not converted cleanly stay 0.1** (7.4; the owner's call, 2026-11-29). They are not
converted: each one's 0.1 file goes into `characters/` as it is, byte for byte (`Sara.json`; a zip's
case twin as `bob-2.json`), for the Save Tool's Upgrade, and the start then stops on them (above).
They have no id in the converted world, so the world's references to them are dropped, each said in
the report: a roster slot left blank, a party they lead dropped and they out of the others, a body
carried put down, a guildmaster kept as a name only (the Upgrade gives that one back by id).

| Case | |
|---|---|
| a name the rules refuse: a `"` pasted in, a control, a zero-width or bidi character | kept as its 0.1 file: "has a character names may not have" |
| a name longer than 30 characters (or 120 bytes) | kept as its 0.1 file: "is longer than 30 characters" |
| two names the same ignoring case (`Bob` and `bob`, from a Linux folder) | both kept as their 0.1 files, named together |
| a character in a world or bundled mod's file (`kaizen.json`) | kept as its 0.1 file: "its file was shared with the Kaizen mod's file; its progress may have been overwritten". If the mod's data won the file, the character's `last-good/` copy is the one kept |
| a file that does not read as a character (cut short, a race or guild the game's tables lack) | not converted; kept in `0.1-files/` and listed |

A name the rules keep is stored as they store it (NFC, trimmed). A character that does not show (a
zero-width space) is written in the boxes and the report as its code (`Ze<U+200B>ro`).

**0.1 and 0.2 saves together** (7.5). A 0.1 game from before 0.1.7, or files copied in by hand, can
put 0.1 progress files beside a 0.2 world. The game cannot tell which the player means to play, so it
plays neither: like a 0.1 folder it is refused at the start (no journal, no mods, no write), and the
title says so and closes (owner's call, 2026-11-29): "Your saves folder has saves in both the 0.1
format and the 0.2 format, and OpenDejenol cannot tell which to play. 0.1 files: ... Saves folder:
... Move the 0.1 files out of the saves folder (or delete them) to keep playing the 0.2 saves, then
start OpenDejenol again. A single character's file goes in the saves folder's characters folder. Nothing has
been changed. OpenDejenol will close now." The files are never read, moved or written. `mods.log`
and `saves-journal.log`, which a refused 0.1 start may still write, are not counted.

**Into an empty folder** (`Converter.Convert(source, destination, options, report)`, for the Save
Tool and its CLI): a 0.1 folder or a zip of one - a zip from Linux may hold `Bob.json` beside
`bob.json` - converted into a folder that is not there or is empty, never over anything: the same
files as above, read back and compared, and removed again if they do not compare. The source is
only read. The report (`ConversionReport`) has the counts, every character and what became of it,
those kept as their 0.1 files with their reasons, what was not converted and why, and the read's
notes.

(`selfcheck`, the converter section: both fixtures converted from their zips and read back equal;
the 0.1.8 fixture in place, every 0.1 file found byte for byte in `0.1-files/` and in the backup; a
crash injected after every step and every move, each folder ending as an uninterrupted conversion
leaves it. The window checks open the title on the 0.1.8 fixture: it is converted without asking,
the one box says so, and the start then stops on the characters kept as 0.1 files, naming them; on a
0.2 folder with a 0.1 character's file in characters/: the box, the game closing, nothing changed; and on a 0.2 folder with a 0.1
file beside it: the box, the game closing, nothing changed.)

### Character names (`NameRules`, from 0.2)

The rules a character's name is held to from 0.2 (docs/design/SAVES-0.2.md, section 6), in
`Mordor.Core.NameRules`, which character creation, the tool's rename, the converter and the
load-time check share. **Live in character creation:** Create cleans the name and refuses it in
its box (`NameRules.Box`) before anything else, the name box swallows a typed `"` as the original's
`txtName_KeyPress` does (a pasted one is refused), and a name is taken when any character in
`characters/` has the same one (below) - a name clash or a corrupted log too. The load-time
check holds back a stored name it would not store as it is, and the start stops on it (above).

`NameRules.Clean(raw)` gives the name to store and, if it is refused, why (`NameProblem`):

1. normalised to Unicode NFC (`string.Normalize`), so an é typed as one character and as e plus
   an accent are the same stored name;
2. trimmed at both ends of every Unicode White_Space character (`string.Trim()`: ordinary and
   no-break spaces, the ideographic space, tabs and line breaks), not only ASCII spaces;
3. refused when nothing is left - the original's "No Name Defined!" (NO NAME!);
4. refused for a `|` - the original's "The character '|' is not allowed in a Character name."
   (Sorry!) - and for a `"`, which the original's box swallows;
5. refused for any control character (General Category Cc), line or paragraph separator (Zl,
   Zp), invisible format character (Cf: zero-width space, soft hyphen, BOM, the bidi embeddings,
   overrides and isolates), lone surrogate (Cs, text that is not valid UTF-16), private-use
   character (Co) or code point this system's Unicode does not know (Cn) - **except** the
   zero-width joiner and non-joiner (U+200D, U+200C), which emoji sequences and some scripts need,
   and the tag characters (U+E0020-E007F), which spell the subdivision flags (England, Scotland, Wales);
6. refused unless at least one character is a letter, number, punctuation or symbol (L, N, P, S):
   a name of joiners, accents and spaces only is not a name;
7. refused when longer than 30 user-perceived characters (grapheme clusters,
   `StringInfo.LengthInTextElements`: an emoji family or a letter with its accents counts once) -
   the original's field is `String * 30` (MAIN.TXT:306) - or than 120 bytes in UTF-8, which bounds
   the save files' strings in any script.

Any other printable character is allowed, inner spaces included, as are mixed scripts and
look-alikes (a Latin `a` and a Cyrillic `а` are two different names): the player's choice.

**One name, one character.** `NameRules.Key(name)` is the name's NFC form, trimmed, in
`ToUpperInvariant` - the simple, culture-invariant case mapping `OrdinalIgnoreCase` uses - and
`NameRules.Same(a, b)` compares two keys. `Bob` and `BOB`, `Ébène` and `ÉBÈNE` are one name (Create refuses the second: "NAME ALREADY EXISTS!"), on
every system and under every culture (a Turkish culture's capital of `i` does not count);
`Straße` and `STRASSE` are two, since ß has no one-letter capital in that mapping - accepted.
The normalisation and the categories are .NET's own, from the system (ICU on Linux and macOS,
Windows' own on Windows) and the .NET version, so a character very recently added to Unicode may be
judged differently on two systems; the letters players type are not. The refusals' boxes are
`NameRules.Box`. Checked by `selfcheck` (the name rules section): a table of names, every refused
kind with an example, the 30-character and 120-byte edges, the keys under two cultures, and the
original's two boxes word for word against CHARCREA.BAS.

### Game data copies (`GameDataCopy`, `GameDataTable`, from 0.2)

The game's own data - the races and guilds (MDATA1), the spells (MDATA2), the items (MDATA3), the
monsters (MDATA5) and the dungeon (MDATA11) - can be copied into the saves folder and edited there,
and the game can be played on the edited copy (docs/design/SAVES-0.2.md 10.2). The editor screens
come with the Save Tool; the game side is here.

- **A copy** is a folder `S/gamedata/<name>/` the player makes, holding any of those five files
  copied from the game folder (or its `DATA` subfolder); neither the game nor the tool makes or
  deletes one (the owner's call, 2026-11-29). Each file it holds is read in place of the game
  folder's; a file it lacks is the game folder's. A `set.json` left in one by an earlier version is
  ignored. A folder is a copy when its name is 1 to 40 letters, digits, spaces and `- _ . ( ) '`, not
  beginning or ending with a space or a dot, and not a Windows device name; another is not listed.
  The game never writes the game folder's files; `selfcheck` compares their hashes, sizes, and
  written and created times before and after a copy is edited and played on. The Save Tool's editor
  writes them when an edit to them is saved (docs/SAVE_TOOL.md, "Game data").
- **Playing on a copy** is a setting in `config/settings.ini`, `[Game data] Copy=<name>` (empty, or
  absent, for the game folder's own files), chosen in Options under *Game Data* from the main menu
  (greyed in a game, as Backup and Restore are). `GameFiles.DataFile`, the one place an MDATA path
  is built for play, answers the chosen copy's file, so every loader - the tables at the title, the
  town, the dungeon, the Hall, the import - reads the copy; a file the copy does not hold, or a
  copy that is not there any more, reads the game folder's own, without a word. Changing the choice
  at the title reads MDATA1's tables again at once. Nothing in play warns that a copy is in use: the
  player chose it. A copy made from another game folder is offered and used like any other. The tool reads the
  same setting to know which copy a world is played on, so the format marker does not repeat it.
- **The full or the shareware** is decided from the game folder alone: `GameFiles.Check` reads
  `GameFiles.RealDataFile`, never a copy, so a copy cannot turn the shareware into the full game.
  `selfcheck` dresses a copy as the full game (fifteen levels, a monster and an item on the fifteenth)
  and finds the folder still the shareware.
- **Editing** patches a field over its own bytes in the copy and changes nothing else, so every byte
  the port does not read - the fields its loaders step over, each record's tail, the version and
  count records - is kept. (`MdrWriter` cannot do this: it writes only what the port reads and zeroes
  the rest.) `GameDataFields` lays each table out field by field in the loaders' own read order, with
  the loaders' names for the values (after libDejenol and Wabbit's Editor), offsets counted from the
  end of the record's name, the stored type (Integer, Long, Single) and its range:

  | Table | File, record length | Editable | Read only |
  |---|---|---|---|
  | Items | MDATA3, 125 | name and 35 numbers | `Id` |
  | Monsters | MDATA5, 160 | name and 60 numbers | `Id` |
  | Spells | MDATA2, 75 | name and 18 numbers | `Id` |
  | Races | MDATA1, 260 | 28 numbers | the name |
  | Guilds | MDATA1, 260 | 64 numbers | the name |

  A value outside its stored type's range, a fraction in a whole-number field, a Single that is not
  a finite number, or a read-only field is refused with the reason, and nothing changes. The game
  reads every one of these fields with a plain `Get` and bounds none of them, so there is no
  narrower rule to hold an edit to. `Id` stays as it is because the saves and the other tables refer
  to records by it; race and guild names because a character keeps its race and guilds by name.
  Records are only edited, never added or removed: the saves refer to table rows too. A name moves
  the rest of its record with it, as VB3's `Put` of a type with a variable-length String does; a
  longer name must fit with every field after it and may only push unused (nought) bytes off the
  record's end. Text is one byte a character: only the characters Windows-1252 (the original's) and
  Latin-1 (the port's loaders') read alike are taken. The two tables of MDATA1 share one file's
  bytes (`GameDataTable.Other`), and a save over a file changed since it was read is refused.

Checked by `selfcheck` (the game data copies section), on the fixture with its unread bytes given
values of their own: every editable field of every table patched alone, saved, read back through the
game's own loader, with only that field's bytes and that value changed; names longer and shorter;
the refusals; the game on a copy (the race, the guild and a character's worn attack as edited) and
back; a copy holding only MDATA3 (its MDATA3, the game folder's others; a `set.json` from before
left alone); the full/shareware check; a copy from another folder. The window checks hold the
Options choice: offered, taken by OK, left by Cancel, greyed in a game.

## Files the port writes (`PortFiles`)

The port never writes into the game folder except CHARSTAT.TXT, as the original does, and only
when it can - and the Save Tool's game data editor, when an edit to the game folder's own files is
saved (docs/SAVE_TOOL.md, "Game data"). Every file it writes lands somewhere writable, and each one's first place is where it
went before, so an existing setup (`Desktop\mordor\game_files` with `Desktop\mordor\saves`) sees
nothing move - but for the saves folder's own files, which 0.2 keeps in its tree (above). A file with a list is appended to the first place that takes it (`PortFiles.Append`:
the folder is made if need be, a place that refuses is passed over, and nothing throws).

| file | where | when that cannot be written |
|---|---|---|
| characters, the world files (automap, rooms, shelves, Library, Hall, guildmasters, pens, guild log, roster, parties), `saves-format.json`, `world.lock` | the saves folder (above): `characters/`, `world/`, the top | - (the per-user saves when nothing is beside the game folder) |
| a mod's data (`dpsmeter.json`, `kaizen.json`, `cartographer.json`) | the saves folder's `mods/<mod id>/` | as above |
| `settings.ini` (the Options, window places, mods switched on) | the saves folder's `config/` | as above |
| `mods.log`, `saves-journal.log` (below) | the saves folder's `logs/` | - (a line that cannot be written is dropped) |
| damaged world files and torn log lines; the backups (daily and event zips); `GUILDLOG.TXT` | the saves folder's `recovery/`; `backups/`; `exports/` | as above |
| `crash.log` | the saves folder's `logs/`, once it is a 0.2 world (its marker says Format 2); before that, and for a folder this version does not write into (a 0.1 one), `%APPDATA%\OpenDejenol` | `%APPDATA%\OpenDejenol`, then `%TEMP%\mordor-crash.log` |
| `CHARSTAT.TXT` (Shift-F6) | beside the saves folder when the saves are not the per-user ones - `Desktop\mordor\CHARSTAT.TXT`, where the port has always put it - else the game folder, the original's "Root Mordor directory" | the game folder, then `%APPDATA%\OpenDejenol` |
| the pictures and the help | `%LOCALAPPDATA%\OpenDejenol\cache` (below) | - |
| the chosen game folder | `%APPDATA%\OpenDejenol\settings.ini` | - |
| the update check's choices (`[Updates] Check=`, `Prereleases=`; docs/RELEASING.md) | `%APPDATA%\OpenDejenol\settings.ini`, only read | - |

**An installed copy.** The installer (docs/RELEASING.md) puts the program in
`%LOCALAPPDATA%\OpenDejenol.Game` (the program itself in its `current\`), a folder of its own,
which an update replaces and an uninstall removes. Nothing above is in it: the saves, the
settings, the crash log, the cache and the mods beside the game folder stay where the table puts
them through updates and an uninstall alike.

**The per-user folders' old name.** Before the program was named OpenDejenol, the per-user
folders were `%APPDATA%\Mordor Port` and `%LOCALAPPDATA%\Mordor Port`. At start (not on a
`MORDOR_TEST` run) `UserFolders.MigrateAll` renames each old folder to `OpenDejenol` when the old
one is there and the new one is not, with everything in it - the launch settings, the per-user
saves, the crash log, the cache. Until that has happened, or when it cannot (a file in it held
open by another copy of the program), the old folder is the one read and written, so the chosen
game folder and the per-user saves are never lost. When both are there the new one is used and
the old one is left alone. The saves beside the game folder are in neither and do not move.
Checked on scratch folders in `selfcheck` (the game files section).

`MORDOR.INI` in the game folder is only read, never written (the original's own was in the WINDOWS
directory). DEVIATION, a port necessity: the original wrote CHARSTAT.TXT only into its own
directory, which under Program Files a player cannot write to; the port then writes it to the
per-user folder rather than lose it. `MORDOR_CRASHLOG` (the smoke test) names the crash log
outright. Checked with read-only scratch folders in `selfcheck` (the game files section).

### The save journal (`SaveJournal`)

`logs/saves-journal.log` in the saves folder is a plain-text log of what the game does with save files,
so that a report of lost progress ("my character lost a level") comes with evidence. It is the
port's own, kept on the player's machine and **never sent anywhere**: the player attaches it to an
issue when asked. One line per event - the time in UTC with the local offset, the process id in
brackets (two copies of the game on one folder show as two ids), then:

- `OPEN`: the version, the system and processor, which kind of saves folder (beside the game
  folder, per-user, `MORDOR_SAVES`), and whether the run before has no `CLOSE` line (it crashed,
  was killed, or is still running).
- `CLOSE`: how the program ended - Exit at the main menu, the session ended, the program shut
  down, SIGTERM (Linux, macOS), a crash (the crash log has it). The last line of a run.
- `LOAD`: a character taken into play and how (Load Character, Preload, Create, Run, Ask to Join,
  with the party); its log (`characters/k7m2q9x4h1za.jsonl`), its id, and the `seq` and hash it
  ends at; the character (guild and level, experience, gold, the six statistics, where); and the log
  against what the journal last knew of it (its last LOAD, UNLOAD or this run's save of it): `as the
  journal last knew it`, `OLDER` (a lower `seq`: an earlier copy put back), `CHANGED` (the same `seq`
  and another hash: something else wrote it), `NEWER` (written on by something else), or `not in the
  journal before`; and a torn last line set aside, if there was one.
- `UNLOAD`: a character let go of and how (Unload Character, Leave, death, separated by a chute,
  the party breaking up at exit), its log's id, `seq` and hash, and whether it was saved as it
  happened.
- A character's save writes **no line**: its log has the record, with its `seq`, time, cause and
  hash. `WRITE-FAILED` and `WRITE-REFUSED` say a character's save that could not be written, or that
  was refused (its log changed by something else, or held back); `TORN` a log's torn last line set
  aside, and where; `HELD-BACK` a log not loaded or written (corrupted, or waiting for the Save Tool).
- `WRITE`, `WRITE-FAILED`, `DELETE`, `SET-ASIDE`: every world file written through `SafeFile` - the
  marker and `world/`; not this machine's (`config/`, `logs/`, `recovery/`, the lock), nor the mods'
  (`mods/`) - with its size, short hash, the reason (the save's cause: fight won, arrival in town,
  exit to main menu, ...) and the calls that saved it; a failed write with its error; a character
  deleted; a world file that would not read, set aside to `recovery/damaged/`.

File names are relative to the saves folder, `/` between the parts (`world/automap/01.bin`), and no
line holds the home folder's path. Over about
1 MB the oldest half is dropped. Nothing in it is ever read back by the game but the journal
itself (the LOAD and UNLOAD lines, for the verdicts), and a journal that cannot be written - read-only, a folder in its
place - loses its lines and nothing else. Checked in `selfcheck` (the save journal section) and at
the end of the playthrough (`Mordor.UiCheck --playthrough`).

### The dungeon's files (`DungeonState`)

The rooms - each area's four Foes() records and its Fight record, what the original keeps in the
level's part of MDATA10 (fn0F88, MONSMOD.BAS:3921-3924) - and each level's respawn tally are kept
**a file per level**, `world/dungeon/01.bin`, `02.bin`, ..., and the deepest level anyone has
reached in `world/world.bin` ([SAVE_FORMAT.md](SAVE_FORMAT.md), "dungeon level" and "world"). A
level that has never been visited has no file. A missing field, record, room or level file reads as
the zeroed records, as the original's file does; a level with no tally has its seed value, the
header's area count, and a tally of 0 is kept as one.

**What is written when.** Every fn0F88 point saves, at once, through `SafeFile`. Each level
remembers whether its rooms or tally changed since its file was written, and a save writes only
those levels' files, and `world.bin` only when the deepest level changed - the original Puts only
the record it changed. A room stored as it already was (leaving a room you only walked through)
changes nothing and writes nothing; a save point with nothing new writes nothing at all. A file
that could not be written stays marked and is written at the next save. The automap
(`world/automap/NN.bin`, `SharedMap`) is written the same way: only the levels whose squares changed.

**0.1's files.** 0.1.8 and before kept every room in one `dungeon.json`; after 0.1.8, 0.1 split it
into `dungeon-NN.json` beside a small `dungeon.json` (and kept the old one as `dungeon.json.old`).
This version reads neither for play: a 0.1 folder is refused at the title (above) until the
conversion of a later step. The 0.1 reader (`Storage.V01Reader`) reads both forms, in memory.

Backup and Restore (`Backups`) carry the level files with the rest of the world. A level file is
never taken for a damaged character: only a file in `characters/` is (`SaveRecovery.MayBeCharacter`).
Checked in `selfcheck` (the dungeon's files section).

### The 0.2 binary world files

The shared files - the automap, the dungeon's levels, the Library, the Hall of Records, the store,
the pens, the guild log, the guildmasters, the roster and the parties - are small binary files in
one container format, the automap and the dungeon a file per level. The format is in
[SAVE_FORMAT.md](SAVE_FORMAT.md): the container, its damage and too-new refusals, and each kind's
payload byte by byte. The game writes them from 0.2 (above); `selfcheck` (the 0.2 binary world
files section) checks each kind's golden bytes, and the scripted playthrough lists the saves folder
after a short game and reads every world file back.

## The installers (`InstallerUnpack`)

### Legacy ZIP package

`M1FULL.zip` is also supported directly (verified 2026-11-09 on the user's purchased copy,
6,576,066 bytes). It contains an installer bundle under `M1FULL/`; `MORDOR.WIP` and `WAVES.WIP`
inside it are ordinary ZIP archives. The former holds the game/data/graphics/music files, the
latter its audio. Their flat files are combined in the usual staging directory and validated
with `GameFiles.Check` before replacing the full edition. The installer helpers and optional
screensaver are skipped. Nothing in the package is executed.

The wrapper folder is optional and names are case-insensitive. One `MORDOR.WIP` is required;
the matching `WAVES.WIP` is optional. ZIP paths, duplicate destinations, entry counts,
cumulative expanded size, actual entry lengths and CRCs are checked. Unsafe paths, malformed
archives and conflicting files fail before installation. Both the picker and Downloads offer
use the same reader. Failed unpacking preserves an existing installed edition.

Synthetic checks cover successful import and malformed archives; `MORDOR_LEGACY_INSTALLER`
optionally names an owned ZIP for real-package checks, including exact core-file comparisons.
The headless first-run checks exercise choosing the ZIP and accepting its Downloads offer.
No original package or game files are included in the source repository.

### Self-contained setup executables

The other supported full-game package is `MordorSetup.exe` (6,041,600 bytes; "Installer for
Mordor v1.1 The Depths of Dejenol"), and the demo is `MordorDemoSetup.exe` (2,761,728 bytes, from
<https://www.decklinsdomain.info/DsD/mordor1/MordorDemoSetup.exe>). Both are Tarma InstallMate 9
setups of 2016, and both refuse to run on Windows 10 and 11 ("Windows 10 (x64) ... not supported";
compatibility modes and version spoofing do not help - tried on a fresh Windows VM). So the port
reads the game out of the installer itself and never runs it. The format, as far as the port
needs it (worked out from MordorSetup.exe on 2026-09-13, and the same in the demo):

1. **The setup program** is a 32-bit Windows PE file. Its section `.tsuarch` (raw data at 0x25E00
   in MordorSetup.exe, to the end of the file) holds the archive: 16 bytes, then a `tiz3` header -
   its length (0x3C, a 16-bit word) at +4, the archive's whole length counted from the section's
   start at +0x10, and at +0x38 the five property bytes of an **LZMA** stream (`5D`, a 16 MB
   dictionary) whose data follows at +0x3D. The stream has no stated size; it ends with LZMA's end
   marker, exactly at the archive's length (5,886,082 bytes of LZMA in MordorSetup.exe, unpacking
   to 14,459,355).
2. **The unpacked archive** is a run of `tzf3` records, back to back to its last byte: a 0x40-byte
   header - the record's 8-byte key at +8, its length (64-bit) at +0x10, two FILETIMEs - then the
   record's bytes, stored whole. Records keyed `FFFF...0002`, `...0003`, `...0006`, `...0011`,
   `...0001` are the setup's own (the `tin9` project and its runtime); every other record is one
   installed file, keyed by an 8-byte hash.
3. **The project** (`tin9`, the first record) names them. A `file` entry: the record's key at +8,
   its folder's key at +0x2C, its size at +0x3C, and at +0x54 its name - a 32-bit length, the
   characters, a 32-bit zero - then the same way the name it was stored under (the name, "_",
   sixteen hex digits, some characters of the name as "_": `DI_ANIM.WAV_25C94EF79CE94451`). A
   `fldr` entry: its own key at +8, its parent's key and then its two names (an internal one -
   `INSTALLDIR`, `System16Folder`, `MUSIC_E1568F666122A428` - and the folder's own) after a run of
   fields that is 0x2C bytes long for the install's folders and shorter for Windows' and
   InstallMate's own. The port finds entries by their tags and takes one only when every field
   reads; the sizes must match the records'.

What MordorSetup.exe installs, read so: 305 files - into `INSTALLDIR` ("Mordor v1.1 The Depths of
Dejenol" in Program Files (32-bit)) MORDOR.EXE, the help (MORDOR.HLP, MORDOR.chm ...), MORDOR.WRI
and SUPPORT.WRI, readme.htm, UNINSTAL.TXT; into `DATA\` the five MDATA files and MG11.DLL; into
`MUSIC\` the 71 WAVs and 16 MIDs; `SSAVER\` the screen saver's 84 pictures; `html\` and `images\`
the 2015 edition's help pages and pictures (cityw1.png among them); the Visual Basic 3 runtime
(VBRUN300.DLL and the VBX controls, WAVMIX16.DLL) into Windows' 16-bit System folder; and
WININIT.INI into the Windows folder. `DATA\` and `MUSIC\` are where the original reads its data and
sounds (`BasePath + gc1C74` = "DATA\", `gc1C78` = "MUSIC\", MAIN.TXT). An empty `BACKUP\` folder is
declared too.

**What the port unpacks, and where.** Everything but WININIT.INI (the installer's instructions to
Windows), into `%LOCALAPPDATA%\OpenDejenol\game\full` for the full game or `...\game\shareware`
for the shareware - one folder per edition, told apart by `GameFiles.Check` on what was unpacked,
not by the installer's name, so the demo never replaces the full game (or the other way round) and
unpacking the same installer again replaces its own folder with the same files. The port reads all
its files from one folder, so `DATA\`, `MUSIC\`, `images\` and the VB3 runtime go into the top
folder - the layout of the developer's `game_files`, which MordorSetup.exe's files match byte for
byte (143 files by SHA-256; `selfcheck`); `html\` and `SSAVER\`, which the port does not read,
keep their folders. The folder is the port's own and holds no saves: they go to
`%APPDATA%\OpenDejenol\saves` as for any game folder with no `saves` beside it (below).

**Read as untrusted.** The installer is a file the player picked. The PE headers and section table,
the archive's length and header, the LZMA stream (the decoder stops at the end of its input and at
128 MB of output, and refuses a distance before the start) and every record are checked before use;
the installer is capped at 64 MB; every file and folder name must be a plain name (no `..`, no
separator, no drive, no character Windows refuses, no device name); the files are written into a
new `.unpacking-...` folder beside the edition folders, which is checked with `GameFiles.Check` and
only then moved into place (an earlier unpacking of that edition moved aside first and put back if
the move fails). Anything wrong is a message - "This file isn't a Mordor installer OpenDejenol can
read." and what to choose, the reason kept apart (`UnpackResult.Detail`) for the crash log - and
nothing is left behind.

**The LZMA decoder** (`Extraction/Lzma.cs`) is the decoding part of Igor Pavlov's LZMA SDK in C#,
public domain, vendored rather than taken as a package: the bounds and the size limit above are
the only changes.

**The demo, measured (2026-10-27).** MordorDemoSetup.exe is the same format and unpacks to 220
files: no `SSAVER\`, otherwise the full installer's files byte for byte but four. Its MDATA11.MDR is
68,166 bytes with **3** levels, as the 1995 shareware's, but not the same bytes (`65ff0d07...b84108d7`
against the 1995 file's `f2498923...f8373c14`); its MORDOR.EXE is 1,199,377 bytes like the full
1.1's but differs from it in 1,200 bytes (`15cd6021...d4ddb1e7`), and is not the 1995 shareware's
either. `GameFiles.Check` reads it as the shareware ("its dungeon has 3 levels"), played as the
limited build. readme.htm and UNINSTAL.TXT are the demo's own.

## Known follow-ups

- The pictures and the help are no longer in the build (below), but git history still holds the
  old `Mordor.App/Assets`, `help.json`, `wallart/` and `docs/original-help/` (last in 498ef89): a
  public repository needs a fresh history. `decompiled*/` (the decompiled program) is still in the
  developer's tree, as are the game's own strings that the port's code reproduces; the public
  tree is made without the decompiled program and with a history of one commit.
- The limited build's About date and order-form price are read from the player's own MORDOR.EXE
  (`LimitedVersion.ReadProgram`, since 0.1.1): "7/20/95" and $39.99 from the 2016 demo's
  (MordorDemoSetup.exe), whose help is the 2015 edition's too ("M1: Depths of Dejenol Help
  Lesson"); "7/6/95" and $39.95 from the 1995 shareware's. The date is found as the length-counted
  string after "Welcome to MORDOR 1.1!" and "Mordor" in the program's string constants, the price in
  the order form's sentence "...at any time for only $NN.NN + S&&H!"; where either is not found,
  the 1995 shareware's is shown. Measured on the demo's and the full 1.1's programs; the 1995
  shareware's MORDOR.EXE was not at hand for 0.1.1 (it is inside MORDOR11.ZIP's 16-bit setup
  archives), so for it the reading rests on the layout measured on 2026-10-25 (above: "7/6/95" at
  byte 623888 after the same two strings, the price at 568050 in the same sentence), and the
  fallback is that file's own pair. `selfcheck` expects each copy's own: its date and price by its
  MORDOR.EXE, its help's title by its MORDOR.HLP.

## The game's pictures and help: read from the player's copy

Since October 2026 the port carries none of the game's pictures or help. On first run - and
whenever the game files change - `src/Mordor.Core/Extraction/GameArt.cs` reads them out of the game
folder into a per-user cache, `%LOCALAPPDATA%\OpenDejenol\cache\<key>` (`MORDOR_ART_CACHE` moves
it; the checks use scratch caches). The key is a hash of the extractor's version and of every
source file present, so a cache is only ever used for the files it came from; it is written to a
temporary folder and renamed into place when complete. `src/Mordor.App/Art.cs` loads every picture
from there (`{app:Art name.png}` in a form); nothing falls back to a copy inside the program.
`Mordor.Tools <game> extract [dir]` writes the same files for a look.

| file in the cache | from | how |
|---|---|---|
| maze_corridor, maze_overlays, maze_backdrop, maze_dark, maze_water, maze_quicksand | MG11.DLL resources MORDOR/MAZE, DOOR, BLNK, FOG, WATR, QSND | NE resource table, the .BMP inside |
| automap-pics, combat-misc, asmodeus, monsters | MG11.DLL MORDOR/PICS, MISC, ASMO, MONS | MONS is RLE8-compressed |
| menu_background, main_background, credits_david, town_exit | MORDOR.EXE: the picture in VB3 form frmMenu, frmMain, frmCredits, frmCityMain (first) | a form is an RCDATA resource followed by its names table; its pictures are whole .BMP files |
| tool_page ... tool_help (9) | MORDOR.EXE: frmMain's nine 20x20 pictures, in form order | page, join, automap, control panel, drop body, pick up, give, experience, help |
| about_icon | MORDOR.EXE RT_ICON 32x32 | the AND mask is the transparency |
| town_store, morgue, guild, dungeon, confinement, seer, bank | 103x75 crops of the City window's screenshot: `cityw1.png` (the 1.1 install), else the identical `CITYW1.BMP` inside MORDOR.HLP | else frmCityMain's own 120x87 pictures, scaled nearest-neighbour |
| help.json | MORDOR.HLP | `WinHelpFile` + `HelpBundle` |

The pictures previously carried by the port are checked pixel for pixel (selfcheck holds their
hashes and compares the files of 498ef89 when git can show them); `main_background` is extracted at
its native size and tiled behind the city frame. The WinHelp reader handles the 3.1
file system, B+ trees, `|SYSTEM`, `|TOPIC` (LZ77 and phrase compression, display and table
records, jumps), `|CONTEXT` and `|TTLBTREE`. `|SYSTEM`'s CONTENTS record (type 3, a topic offset)
names the topic WinHelp opens the file at for HELP_CONTENTS, which is what the original's Help
asked for (FRMMAIN.BAS:75-76); help.json marks that topic (`"Contents":true`) and the help window
opens there when no topic is asked for, the first topic in a file without the record. It is
Welcome in both releases measured: offset 0, the first topic, in the full game's MORDOR.HLP, and
0x26896D, the last of its 73 topics, in the shareware's (whose first is AutoMap). The art cache's
key carries the extractor's version (`GameArt.Version`, now 4 after adding the frmMain background),
so a cache made before it is made again. The help used to be bundled from the CHM that the 2015
edition's help tool generated beside MORDOR.HLP; made from the .HLP it has the same 73 topics,
titles, text, line layout, tab stops and 103 jumps, except:

- **Spells**: the .HLP lists the sixteen spell classes in two tabbed columns (as WinHelp showed
  them); the CHM's export had one list. Same words, same jumps.
- **U+FFFD**: the old bundle had 12 (bytes the CHM held that did not decode). The .HLP has a
  copyright sign for two of them, and nothing at all for the other ten (trap-gauge symbols in
  Encounters: Treasure and the "Nothing Chosen" symbol in Encounters: Combat), so those quotes are
  now empty, as they were in WinHelp.
- Measures: the .HLP stores indents and stops in tens of twips. The export's points are recovered
  with one rule (v -> 10v - 3 twips, truncated) and table column edges with another (half the
  running width-plus-gap, the row's start subtracted from each span as the export did); both
  reproduce every stop of MORDOR.HLP 1.1, but they are fitted to it, and another release's help
  may come out a point off here and there.

**What must be there.** MORDOR.EXE (already required) and MG11.DLL, which may be in the game
folder or its `DATA` subfolder: the original itself stops without MG11.DLL ("Error! Cannot locate
graphics file ... Halting Program", MODULE12.BAS:71-75), and so does the port - the first-run window
comes back with the reason, as it does for an MG11.DLL that holds none of the pictures. Anything
else missing or unreadable becomes a blank
picture of the right size with a note in the crash log, and the game goes on; no MORDOR.HLP means
the help window says the help is unavailable.

**Shareware and other releases.** Measured on the real shareware (above): its MG11.DLL is the full
game's, and every one of the 30 pictures comes out of it and its MORDOR.EXE pixel for pixel the
one the port used to carry (selfcheck), with nothing missing. It has no `cityw1.png`, but its
MORDOR.HLP carries `CITYW1.BMP` as the full game's does, so its city buttons are the same pictures.
Its help is its own MORDOR.HLP: another file from the full game's, titled "Mordor HelpLesson",
with the same 73 topic titles and 103 jumps but its own text, layout and topic order (AutoMap first,
Welcome last, and Welcome its Contents topic, where the help window opens). Another release whose
picture is not where the extractor looks gets the blank-and-note case above, not a failed start;
one with neither `cityw1.png` nor `CITYW1.BMP` gets the program's own city pictures scaled down.

## Importing the original's saves

A player who has played the original can bring the game across: **Options, File Backups, "Import
Original Saves..."** (from the main menu only, as Backup and Restore are). The game no longer offers
it at its first start (the owner's call, 2026-11-29): bringing the original's saves into a new saves
folder whole is the Save Tool's **Import...** ([SAVE_TOOL.md](SAVE_TOOL.md)). It reads the original's
`DATA` folder - or the game's folder with `DATA` inside it, as `BasePath + "DATA\"` (gc1C74) - and
writes the port's JSON into the saves folder in use.

Code: `src/Mordor.Core/Import/VbLayout.cs` (the record types and each file's `Len`),
`src/Mordor.Core/Import/OriginalSaves.cs` (reading, field by field into the port's model),
`src/Mordor.Core/Import/SaveImport.cs` (the plan, the backup, the writing), `src/Mordor.App/ImportWindow.cs`
(the folder picker, the preview, the questions). Checks: `selfcheck`'s "importing the original's
saves" sections, `Mordor.UiCheck`'s "the Import Original Saves preview", and the probe
`Mordor.Tools <game> import [datadir]`, which prints every character and note.

### The safe way round

- The original's files are only read (opened read-only, never written; the checks compare their
  sizes and times before and after).
- Nothing is written until the preview's **Import**. The preview lists every character by name
  with race, guild, hits, gold and where they are, the world files, the remembered parties, and
  what the import has to say (below).
- Before anything is written, the world is kept in an event backup,
  `backups\before-import-yyyyMMdd-HHmmss.zip` (Backups, above), which the Save Tool can put back. A
  backup that cannot be made stops the import before anything is written.
- **Characters** are written one file each. A character whose name the saves folder already has
  is unticked in the preview, and ticking it is asked about again, by name ("Replace
  Character?", No the default), before that one file is replaced. The rest are left alone. New
  characters go into `roster.json` in the original's record order.
- **The shared world** - automap, rooms, store, Library, Hall of Records, guildmasters, pens, guild
  log - is one tick box, ticked only when the saves folder has none of those files yet: importing
  it replaces the port's (the backup keeps them). A fresh saves folder is therefore the simplest
  case: everything is new and ticked.
- A remembered party (MDATA12) is written as `party-<leader>.json` when its leader is imported.

### Which file holds what

The `Open` lines of the decompiled modules (gc1C10 to gc1C44, MAIN.TXT:580-593), checked by
selfcheck against every `Open ... For Random ... Len =`:

| file | Len | holds | the port's file |
|---|---|---|---|
| MDATA4 | 2900 | record 1 the version "1.1", record 2 the count, then a T5810 per character; a deleted one is blanked in place (mdrmazGetChars, fn04ED) | `<name>.json` each, `roster.json` |
| MDATA6 | 16 | version, MDATA3's item-data stamp, count, then a T5755 shelf per item table index: Align(0-3) = U G N E counts | `store.json` (`"itemId:align"`) |
| MDATA7 | 128 | version, then per guild a T564C: a variable-length name and a level | `guildmasters.json` |
| MDATA8 | 10 | version, the deepest level anyone reached, then per level 900 Longs, one flag word per square, `(L-1)*900 + x + 30*(y-1) + 2` (fn0A34) | `automap.json`; the deepest level into `dungeon.json` |
| MDATA9 | Binary | Integer count, then entries: Integer guild, Long day, Integer length, text (sub0578, HALL.BAS:25-50) | `MDATA9.MDR` in the port's own layout |
| MDATA10 | 28 | record 1 = 15 levels, records 2-16 each level's respawn tally (fn0DDC), then per level 200 areas of four T4E8B Foes and a T4F0B Fight (fn0E38) | `dungeon-01.json` ... `dungeon-15.json`, a file per level (its `Tally` and `Rooms`; above, "The dungeon's files") |
| MDATA12 | 35 | an Integer count, then four variable-length names a party, the leader's first (fn179B) | `party-<leader>.json` |
| MDATA13 | 100 | version, monster count, item count, monsters found, items found, then a T5BF1 per monster table index and per item table index (sub0F9A) | `library.json` (`"mr:index"`, `"i:itemId"`) |
| MDATA14 | 45 | a T73E9 per record, record k+1 for record k (fn1C07); sub0595 writes record 1 over the version stamp | `records.json` |
| MDATA15 | 16 | version, MDATA5's stamp, count, then a T5755 pen per monster table index: Align(0-2) = Good, Neutral, Evil | `confinement.json` (`"Ref:align"`, align one more) |

MDATA1, 2, 3, 5 and 11 are the game's tables; the port reads its own game folder's, and the saves
are read against them (item and monster table indexes). A DATA folder whose MDATA3 or MDATA5 count
differs from the game folder's is warned about; the store, pens and Library are then matched by
Id, as the original re-maps them (fn0425, mdrUpdateLibraryFile). `MDATA10.MDR<n>`, which fn0F88
can open for another level, is a path no build of the game takes (gv1AEC is never above nought
there) and is not looked for. Any file stamped with another version than "1.1" is refused, as
fn0326 refuses it.

Two things the port had been said to do and does not: `Roster.cs` does not walk MDATA4 - it
stands in for MDATA4's record order, so the import writes it; and the port's `MDATA9.MDR` is not
the original's layout - same fields, same order, but Int32 counts and lengths, an Int64 day and
UTF-8 text (`GuildLog`), so the import converts the original's log rather than copying it.

### How a record is read

VB3 random files pack a type's fields with nothing between them: Integer 2 bytes, Long and Single
4, Currency 8 (ten-thousandths), `String * n` its length padded with spaces, little endian, arrays
from 0 so `Pack(40)` is 41 slots. Record n is at `(n - 1) * Len` and only as long as its type, so
the last record of a file is short: MDATA4's last is 2887 bytes, the size of T5810, and every
file's last record is checked to be exactly its type's size. Every field name in `VbLayout` is
MAIN.TXT's own, and selfcheck compares each type field for field with MAIN.TXT. Offsets counted
by hand are checked too, among them GuildsJoined at 1678 in a character record, the offset seen
when a copy of MDATA4 was edited.

**Text is Windows-1252.** Names, the guild log, the Library's finders and places and the Hall's
holders are the Windows ANSI code page, decoded by `Storage.Cp1252` (its own table for 0x80-0x9F,
no system code pages, so the browser build reads it too): `€ Œ ’ “ ” – —` and the rest read as
themselves, not as Latin-1's C1 controls (`VbFile.Text`; until 0.2 the import read Latin-1). The five
bytes 1252 leaves undefined (0x81, 0x8D, 0x8F, 0x90, 0x9D) read as the C1 control of their number: a
name holding one is refused by the 0.2 name rules and needs a rename.

### A character, field by field (T5810)

| record | port | notes |
|---|---|---|
| Name (String*30) | `Name` | RTrim |
| RaceIndex, CurrentGuild, GuildsJoined(0-15) | `Race`, `Guilds` | by name; Level > 0 is joined; the current guild first, the rest by index. A race or current guild not in MDATA1 refuses the character |
| GuildsJoined(g).M579B, M55CB, M57A9, M57B2 | `Experience`, `QuestType`, `QuestTarget`, `QuestDone` | the current guild's experience is the character's own M579B, copied into its slot only when the guild changes (FRMCTYG.BAS:148-150) |
| GuildsJoined(g).Att, Def | - | the port works guild A/D out from the level; a record that differs is warned about |
| Alignment, M5829 | `Alignment`, `Sex` | 0 Good 1 Neutral 2 Evil; 0 Male 1 Female |
| Age (Single) | `Age` | whole days |
| Stats(0-5), StatMods | `Stats` | StatMods is worked out from the gear; a difference is warned about |
| Hits, MaxHits, SpellPoints | `CurHits`, `MaxHits`, `CurSpellPoints` | `MaxSpellPoints` is (INT + WIS) * 5 |
| DungeonLevel, X, Y, Facing, M59BB | `DungeonLevel`, `X - 1`, `Y - 1`, `Facing`, `Area` | X and Y are 1-based in the record, 0-based in the port |
| Sanctuary, M59F4(0-2) | `SanctuaryX/Y/Level`, `LostLevel`, `LostPosition`, `LostFacing` | |
| Gold, BankGold (Currency) | `GoldOnHand`, `GoldInBank` | to the ten-thousandth (`VbCurrency`) |
| Pack(1-39) | `Pack` | Ref < 1 is empty; the item is the table's `Items(Ref).Id` (a disagreeing Id is warned about); Equipped, Charges, Alignment (U G N E), Cursed (the slot's own), IdLevel counted down: 0 = All, 3 = Barely |
| M5860(0-39) | `Bank` | holes kept, trailing empties dropped |
| Companions(0-3) | `Companions` | Ref > -1 is a companion; Ref, M57D4 (Id), Name, Hits, MaxHits, Alignment + 1, IdLevel, BindingLevel; an empty slot keeps what its last companion left |
| M5943 | `CarryingCompanion` | 0-3; a carried body (4 and up) is put down, as fn04CD does when the record is next loaded |
| Ailments(0-6) | `PoisonLevel`, `DiseaseLevel`, `ParalysisLevel`, `Levitating`, `InvisibleNow`, `SeeingInvisible`, `Protection` | |
| SpellEffects, SpellResistances(0-10) | `SpellEffects`, `SpellResist` | |
| DeathState | `IsDead`, `CauseOfDeath`, `Stoned` | the port writes 0 for an ordinary death (DeathStates) |
| M58DC, M58E9, M58F9 | `RaiseKind`, `RaiseChance`, `RaisedBy` | a raise waiting for an answer |
| M5906(0-6) | `Kills`, `Deaths`, `Complications`, `MonsterQuestsDone`, `ItemQuestsDone`, `PlaySeconds`, `CreatedOn` | |
| M5914(0, 2-4), M5914(5) | `Options`, `CombatSetting` | |
| M594C | `Password` | RTrim; none is the lone space |
| M5958(0-19) | `Windows` | twips / 15 = pixels |
| M59B0(0-9), M56AF | `Buffers`, `Swings` | |
| Att, Def | `ADShift` | the running totals less base, best guild, stats and gear; kept when Att and Def agree, warned about when not |

Worked out by the port and not imported (a stored figure that differs from the port's is a note):
M5700 and M586D (hands and wear counts), M5997 (weapon slots), M5970 (the experience cap),
M59A1 (the A/D interval cache), M5962 (the record number while loaded), ItemEffects,
ItemResistances and Resistances. Fields nothing reads (M56F7, M587C, M588A, M58A6, M59CB, M59D9,
Stats(6), Ailments(7), M5906(7-8), M59B0(10), M5958(20), Pack(40), M5860(40), Companions(4)) are
noted when not empty. Per companion, the record's Att and Def: the port uses the monster's.

### The world, and what has no place in the port

- **Rooms**: every area with any record written is imported whole (the four Foes and the Fight:
  groups, hits, the Single time stamp, the chest's gold to the ten-thousandth); the respawn
  tallies too.
- **Automap**: a flag word per square. The been-here bit (gc1D50, 23) becomes the port's explored
  squares; the rest of the word its recorded flags, and the same bits its "already worked out"
  set (the original asks one word both questions, mdrmazPerceiveSquare). The row stride is 30,
  every level's width.
- **Library**: each record with anything in it, by monster table index or item Id. Records 4 and
  5, the counts of monsters and items found, have no place in `library.json` (the port does not
  keep them) - a note.
- **Hall of Records**: the twelve records; the thirteenth, "Nothing", is not one.
- **Guildmasters**: name and level per guild; a guild with no name is left to the port's own
  appointment.
- Not in the DATA folder, and not imported: MORDOR.INI (the original's options, in the WINDOWS
  folder) and BACKUP.

### What the import says

Every value it cannot keep as it is, or that does not agree with the game data, is a note:
**Info** (expected - a field the port works out, a stale copy the original also ignores),
**Warning** (kept as said, worth a look) and **Refused** (not imported: a file of another version,
a character whose race or current guild is not in MDATA1). The preview shows them all.

### Tests

- Always: the layouts against hand-counted offsets; a DATA folder built byte by byte at those
  offsets (two characters, a deleted record, one past the count, every world file) read back and
  written into a scratch saves folder, field by field, then loaded by the port's own code;
  importing over it again (the backup, a character not confirmed left alone).
- Always, on the original-Mordor fixture (tests/fixtures/original-data.zip, an invented DATA folder
  its generator builds at those offsets, held to it entry for entry; tests/fixtures/README.md):
  `OriginalReader` (the 1252 names, the blanked record, the record past the count, `Bob` and `bob`,
  every world file) and `OriginalWriter` back (below).
- With the decompiled source: every type against MAIN.TXT, every file's `Len` against every
  `Open`.
- With `MORDOR_ORIGINAL_DATA` naming a copy of an original DATA folder (never committed): sizes,
  an import end to end, nothing refused and no warning, value plausibility for every character, a
  second walk of MDATA4 by hand, the level at offset 1678, each character loaded and saved again
  unchanged, every world file read back. Without it these print "skipped" and are not counted.
- On screen against the original under OTVDM: a written procedure (private:
  `docs/IMPORT-GROUND-TRUTH.md`).

Imported from the developer's own original DATA folder (a copy): one character, Probe (Human Nomad
1, 15/15 hits, 71 gold, in town, a Leather Cap worn), 54 store shelves holding 1,654 items, 10
pens holding 21 creatures, the twelve guildmasters, 13 squares of level 1 walked, 4 rooms with
records, 10 creature and 16 item Library records, the twelve Hall records and 15 guild log
entries - with one note (the Library's found counts) and no warning.

## Converting a world back: to 0.1 and to the original (`V01Writer`, `OriginalWriter`)

A world can always be taken back to an older format (docs/design/SAVES-0.2.md 10.3): every format
is read into one model, `Storage.SaveWorld`, and written out from it. The readers are `V01Reader`
(a 0.1 folder or zip) and `OriginalReader` (an original `DATA` folder, through `OriginalSaves` as
the import reads it); the writers here are `V01Writer` (a 0.1.8 folder) and `OriginalWriter` (an
original `DATA` folder). Nothing in the game calls them yet; the Save Tool and its `odj-save convert`
will.

Code: `src/Mordor.Core/Storage/V01Writer.cs`, `OriginalWriter.cs`, `OriginalReader.cs` (with
`OriginalTables`), `Conversion.cs` (the rules and the result), `Cp1252.cs`.

```
OriginalTables t = OriginalTables.FromGameFolder(gameDir);   // MDATA3, MDATA5 (and their stamps), MDATA11's area counts
SaveWorld w = OriginalReader.Read(dataDir, t);                 // or V01Reader.Read(folderOrZip)
w.AssignIds();                                                 // the writers write from the ids
var options = new ConversionOptions { Ask = need => PromptForName(need) };   // or none
options.AddRename("k7m2q9x4h1za=Robin");                       // the CLI's --rename id=name
ConversionResult r = V01Writer.Write(w, dest, options);        // or OriginalWriter.Write(w, dest, t, options)
// r.Status: Done, RenamesNeeded (nothing written), NotVerified; r.ExitCode 0, 3, 4
// r.Renames (what still needs a name, with why), r.Renamed, r.Notes (what was lost), r.Mismatches, r.Report()
```

**The rules, for both.** The source is only read (the model is read whole first; the writers never
open the source). The output goes into a folder that is not there yet or is empty; any other
throws before a file is written (`Conversion.TakeEmptyDestination`). After writing, the folder is read
back by the reader of its format and compared with what was meant; only then is the status `Done`.
A character the target cannot hold under its name needs a new name **for that copy**: from
`ConversionOptions.Renames` (character id to new name, the CLI's `--rename id=name`) or asked one at a
time through `Ask`; a new name is held to the name rules (above), to every other name in the copy and
to the target's own rules. While any still needs one, nothing is written and the status is
`RenamesNeeded` (exit code 3), each listed with its reason. There is no automatic renaming. A rename
also rewrites the copy's exact references: the roster, parties, guildmasters and a carried body follow
the id; Hall of Records holders and Library finders that are exactly the old name take the new one.

### To 0.1 (`V01Writer`)

Exactly the layout 0.1.7 and 0.1.8 write (tests/fixtures/README.md): everything at the top of the
folder - `<name>.json` per character (`Character.SafeFileName`), `roster.json` (the record order, by
name, `""` a blank slot), `party-<leader>.json` per remembered party (the leader, then the members),
`automap.json`, the **single `dungeon.json`** with every room (0.1.8's own layout: the rooms, then
the deepest level, then the tallies), `library.json`, `records.json`, `store.json`,
`confinement.json`, `guildmasters.json`, `MDATA9.MDR` (the guild log, 0.1's own binary layout) and
`saves-format.json` (`{"Format": 1, "WrittenBy": "0.1.8"}`). Ids become names: guildmasters, parties
and a carried body by the characters' current names. The world files are byte for byte what 0.1.8
writes for the same world; a character is 0.1.8's file without the read-only members 0.1.8 also wrote
and never read back (`V01Writer.ComputedMembers`: `Title`, `RaceDef`, `AilmentText`, ...) and without
0.2's `Id`, `Format` and `CarryingCharacterId`.

**Names 0.1 cannot hold** (one file a name):

| Case | Reason given |
|---|---|
| every character of the name is one a file name may not have (`???`) | its 0.1 file name would be empty |
| the same file name as another's, ignoring case (`Bob`, `bob`; `Who?` and `Who`) | its 0.1 file, Bob.json, is also "bob"'s, ignoring case: 0.1 keeps one file a name (both are listed; renaming one is enough) |
| the name of one of 0.1's own files: `roster`, `automap`, `dungeon`, `store`, `library`, `records`, `confinement`, `guildmasters`, `saves-format`; `dungeon-NN`; `party-*`; `kaizen`, `dpsmeter`, `cartographer`, `icloudsaves` | its 0.1 file, kaizen.json, is a bundled mod's file (or one of the world's files, a dungeon level's file, a remembered party's file) |

Names 0.1 stored as they were need nothing: a pasted `"`, a zero-width space, 31 characters, an emoji.

### To the original (`OriginalWriter`)

The ten files of the original's `DATA` folder, laid out as the original's own `Put`s lay them
(`VbLayout`, "How a record is read" above) - the import's tables read the other way:

| file | written |
|---|---|
| MDATA4 | record 1 the stamp `"1.1"` (exactly: any other makes mdrBetaUpdate convert every character, MAINMOD.BAS:155), record 2 the count of characters, then the roster's slots from record 3: a character's T5810, or a blank slot as the original's delete leaves one (the name thirty spaces, FRMMENU.BAS:191), so the record numbers hold. The count is exactly the characters written - every loader walks the count's worth of names, and VB's `RTrim` takes only spaces off, so a record of NULs would be a character. Trailing blank slots are left off |
| MDATA6, MDATA15 | the stamp, MDATA3's (MDATA5's) record 2 - a different one makes the original re-map the file by Id (MODULE1.BAS:781-787) - the count, then a shelf (pen) per table index: the index and Id when stocked, the counts by alignment |
| MDATA7 | the stamp, then per guild at record guild + 2 a variable-length name and an Integer level; `""` for a guild with no master (the original's own delete writes the masters it re-appoints from record 2 onwards, over guild 0's seat; this writes each at its place) |
| MDATA8 | the stamp, the deepest level reached, then 901 Longs a level as sub0536 makes the file: recorded flags, the squares worked out, the been-here bit (23) |
| MDATA9 | an Integer count, then each entry an Integer guild, a Long day, an Integer length and the text with no prefix (sub0578) |
| MDATA10 | 15, the fifteen tallies (a level with none gets its area count from MDATA11, as sub04A3 starts it), then fifteen levels of 200 areas of four T4E8B and a T4F0B (size 420,436) |
| MDATA12 | an Integer count, then four variable-length names a party, the leader first, `""` for none; parties in the leader's record order |
| MDATA13 | the stamp, the monster and item counts, the monsters and items **found** (the records with a grade, as the game counts them up), then a T5BF1 per monster and per item table index; an empty one as a new file's (the Id, name and place in spaces, M5C14 0 for a creature and -1 for an item) |
| MDATA14 | no stamp (sub0595 writes the first record over it): the twelve records, then "Nothing" |

**A character record, the other way round.** Everything the import reads is written back to its
field (the table "A character, field by field" above, X and Y one more, guild experience into the
character's own M579B and its guild's slot, a companion's Att and Def the monster's, Unaligned as
-1). What the original keeps in the record and the port works out is worked out here as the
original would hold it: Att and Def (base, stats, the best guild, the gear, and `ADShift`), StatMods,
each guild's Att and Def as Singles (`Rules.GuildADSingle`), the experience cap M5970 (fn13ED), the
A/D interval M59A1, the hands in use M5700, worn per class M586D, the weapon slots M5997
(sub0F74's counting), ItemEffects and ItemResistances (gatherItemEffects), Resistances
(recomputeEffects: the race's, 90 for a fitting item's, a spell's if higher) and the record number
M5962. Fixed strings are padded with spaces, as VB pads an assigned one; the raiser's name is left
as NULs when there is none, as a new character's is. M5914(1), which nothing the port knows reads,
is True as creation sets it. Empty companion slots are a new character's (`" "`, Ref -1, M57D4 -1);
Companions(4), Pack(40), M5860(40) and M5958(20) stay zero.

**Names the original cannot hold:**

| Case | Reason given |
|---|---|
| a character Windows-1252 has not (`Жан`, an emoji, a zero-width space) | it has a character the original's code page, Windows-1252, has not: Ж (U+0416) |
| one of the five bytes 1252 leaves undefined (read from the original as a control) | ... has not: U+0081 |
| more than 30 bytes in 1252 | it is 31 bytes in Windows-1252, longer than the original's 30 (Name As String * 30) |
| a vertical bar | it has a \|, which the original refuses in a name (CHARCREA.BAS:129) |
| a `"` | it has a ", which the original's name box does not take (CHARCREA.BAS:420-424) |
| a space at the end | it ends in a space, which the original's fixed-length name drops |
| the same name as another ignoring case (`Bob`, `bob`) | it is the same name as "bob" ignoring case: the original loads a character by its name ignoring case (fn04CD), so only one would load |

**History text** - Hall of Records holders, guildmaster names, Library finders and places, the guild
log, a raiser's name, a companion's name - is written in 1252 with `?` for each character it has
not, and a note naming each field. The five undefined bytes, which the reader gives as controls, go
back to the bytes they were.

### What is lost, each way

| | to 0.1 | to the original |
|---|---|---|
| ids | not carried: 0.1 refers by name | not carried: by name and record |
| mods | their data not carried (0.1 mods start empty) | not carried; the characters' `Mods` tag dropped |
| a 0.1 character's file in `characters/` (not yet upgraded) | not carried (it is not part of the world until the Save Tool upgrades it) | not carried |
| settings, logs, last-good, backups, the player's files | not carried (the source keeps them) | not carried |
| a character that did not read | not written, said | not written, said |
| a carried body | kept when it is a character of the world, by name; else put down | put down (the original keeps it by morgue-list place and puts it down at the next load, fn04CD) |
| the port's own records | - | the creatures and items seen, the character's own explored squares, a bank past forty slots, a password past ten characters |
| the automap | - | squares past fifteen levels of 30 by 30; flags and worked-out squares become one word |
| the rooms | - | room stamps from double to Single (M4EE6); groups past a room's four records; areas past 200 |
| the Library | - | records of nothing in the tables; the found counts are counted afresh |
| the remembered parties | - | a forgotten (blank) group; the count is the groups written |
| a deleted MDATA4 record | - | what it held besides the blank name |
| shelves, pens | - | items or creatures not in the tables |
| guild log | - | entries past the Integer count, 32,767 |

The other direction (original to 0.1 and 0.2) is lossy as the import is: the fields the port works
out, a carried body, the Library's found counts, MORDOR.INI; and `OriginalReader` also leaves out
a character the port cannot read (its race or current guild not in MDATA1) and the record past the
count. Each reader's notes say so.

### The manual check before the original writer is offered

No test runs the original on a written folder: CI has no game, and the original checks its files
in ways only it can show. Before the Save Tool offers "to the original", a written folder is run
in the original under OTVDM (private: docs/RUNNING-THE-ORIGINAL.md), from a copy, never a real
`DATA` folder:

1. Write the original fixture (tests/fixtures/original-data.zip, read with `OriginalReader` and
   renamed as the selfcheck does) and a real world converted from 0.2 or 0.1 into new folders;
   copy each in turn into the OTVDM install's `DATA` with the game's own MDATA1, 2, 3, 5 and 11.
2. **Start.** No "versions are different" box (MDATA6, 7, 15), no "Error reading" and no rebuild
   of MDATA13 (its counts against the tables). mdrBetaUpdate must not run (MDATA4's stamp "1.1"): the
   characters keep their gear equipped and their place in the dungeon.
3. **Character List and Load**: every character, in record order, the deleted slot absent, no
   NUL-named phantom; each loads with its password (none asked when there is none).
4. **Each character's screens** against the port's own Char page on the same world: race, guilds
   and levels, the guild list's A/D, Att and Def, stats and their modifiers, hits, spell points,
   gold and bank, pack and bank items with their charges and ID levels, equipped and cursed marks,
   companions and their hits, resistances on the toolbar, ailments, kills and deaths, age.
5. **Equip and unequip** an item and see Att/Def, the hands count and the resistances move by the
   item's own amounts and come back (the counters M5700, M586D, M5997, ItemEffects and
   ItemResistances were written as the original keeps them).
6. **The world**: the store's stock and the Confinement's pens; the guild halls' masters; the Hall
   of Records; the Library's records and finders (the 1252 names right, `?` where a name had none);
   the guild log's lines and their days; the automap of a level walked; a room with a standing
   group.
7. **Play a little**: leave town, fight, return, save and quit; the files must reload in the
   original and read back with `OriginalReader` with no Refused note.

Anything that differs is a fault of the writer (or of the import's table), not of the original.

### Tests

`selfcheck`, the down-conversion section (`SelfCheckProbe.DownConversion.cs`), on the two fixtures
and the FixtureGame's tables:

- **original -> model -> original**: the rename prompts first (`Bob`, `bob`, the 0x81 name; nothing
  written, exit code 3), then with `--rename`s: written and verified; MDATA6, 7, 8, 9, 10, 13, 14 and
  15 byte for byte the fixture's; MDATA12 the fixture's but for its forgotten group; each MDATA4
  record differing from the fixture's only in the fields the original works out, the renames, M5962
  and a put-down body (named field by field); a deleted record the original's blank; read and written
  again, the same bytes; every field the port keeps equal (`OriginalWriter.Compare`); the source
  untouched. The same world to 0.1, verified.
- **a character record's golden bytes**: a small hand-made character, its fields at their offsets and
  the whole record's hash.
- **0.1.8 -> model -> 0.1**: the rename prompts (`Bob`, `bob`, `kaizen`), then written and verified;
  the folder taken for a 0.1 one by the current game (`SaveFolder.Detect`, `SaveFolder.V01.OwnEntries`);
  the world files byte for byte 0.1.8's own; each character 0.1.8's file but for `ComputedMembers`;
  read back, every character equal by name and the shared world equal; the losses said; the fixture
  untouched.
- **0.1.8 -> original**: the names the original cannot hold, each with its reason, then verified.
- **the rename prompts, rule by rule** for both targets, with the exact reasons; a new name held to
  the name rules, the copy's other names and the target's rules; the prompt asked one at a time.
- **a destination that is not empty** refused by both writers, and left as it was.
