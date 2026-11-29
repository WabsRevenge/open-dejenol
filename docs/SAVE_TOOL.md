# The Save Tool and odj-save

OpenDejenol 0.2 keeps its saves in a new form (each character an append-only log,
[CHARACTER_LOG.md](CHARACTER_LOG.md); the world's other files binary, [SAVE_FORMAT.md](SAVE_FORMAT.md)).
Two programs come with the game to look after them, in the game's own folder:

- **OpenDejenol Save Tool** (`OpenDejenol.SaveTool`), a window: open a world, see its characters,
  rename one, clear a review, read a character's history, check the world, convert saves; make,
  choose and edit copies of the game data.
- **odj-save**, its command line: `convert`, `check`, `inspect`, `history`.

**Status: step 10a of the 0.2 saves work.** What is here: opening a world (with its lock), the
character list, Rename, Clear Review, History, Check, `inspect`, and the conversion's checks and
rename prompts; and (step 12) the Game data page and its editors (below, "Game data"). The
conversions themselves plug in with the later steps (below, "Plug points"); until
they land the tool says plainly that this build cannot make that conversion yet, and writes nothing.

## Starting it

- **From the game**: the main menu's **Save Tool...** button. The game asks, then closes, and the
  tool opens on the game's saves folder. It closes because the game holds the world while it runs
  (`world.lock`); the tool waits for the game to end before it reads the lock. A character loaded at
  the menu is left as it was last saved, as with Exit.
- **On its own**: `OpenDejenol.SaveTool` beside `OpenDejenol` (Windows `OpenDejenol.SaveTool.exe`;
  macOS inside the app, `OpenDejenol.app/Contents/MacOS/OpenDejenol.SaveTool`). With no world named it
  opens the saves folder the game uses, when there is one.

      OpenDejenol.SaveTool [--world <saves folder or zip>] [--wait-for <process id>]

- **Linux AppImage**: the AppImage has one entry point, the game, which hands over on an argument:

      ./OpenDejenol.Game.AppImage --save-tool [--world <saves folder>]
      ./OpenDejenol.Game.AppImage --odj-save check ~/saves

  The game's own Save Tool button starts the tool through the AppImage this way, so the tool keeps a
  mount of its own after the game has closed (`SaveToolLaunch` in Mordor.Core). Not yet tried on a
  Linux machine.

## The window

The world open, what it is (a 0.2 world and the version that last wrote it; 0.1 saves; a newer
version's), and its characters: **id, name, status, records, last saved**. The statuses are the
game's (design 7.4): anything but OK keeps the game from loading or writing the character.

| Status | Means | Put right by |
|---|---|---|
| OK | | |
| needs rename | the name breaks the name rules (an invisible character, a `"`, more than 30 characters...), is not stored cleaned, or is another character's ignoring case (both of a pair are listed) | Rename |
| review | the converter set `Review`: the character's 0.1 file was shared with a world or mod file | look it over, then Clear Review |
| unreadable | a file in `characters/` that is not a character's log | (by hand) |
| corrupted log | the log does not replay: a hash, a `seq` gap, a bad line (CHARACTER_LOG.md, "Reading") | History shows where; the remedies come with step 10c |

**Read-only.** A zip, 0.1 saves, a newer version's world, and a world another program has open open
read-only, with a banner saying why. While the tool has a world open read-write it holds
`world.lock` itself, so a game started meanwhile is refused (the same box as two games on one world).

**Rename.** The new name is checked as it is typed: the name rules with the game's own refusal boxes
(`NameRules`), and every name in the world ignoring case, the held-back characters' too (a corrupted
log keeps its name reserved). An option gives the new name to the old one's **exact** matches in the
Hall of Records and the Library's finders, and to the guildmasters the character holds by its id
(their stored name is only for display; a name-only master of the same name, someone long gone, is
left alone). The rename is one record appended to the character's log, cause `edited in Save Tool`,
detail `renamed`, after an event backup of the world (`backups/before-edit-<stamp>.zip`). A log that
changed since the world was opened is not written: open it again.

**Clear Review**: one record removing `Review`, detail `review cleared`, after the same backup.

**History.** Every record of a character's log, newest first: seq, time (UTC), cause, detail, and for
the one chosen each field it changed, old value and new (`Stats[Int]: 11 -> 12`; for an array of the
same length only the elements that differ, `Pack[2]: null -> {"ItemId":9}`). **Show the character
as at this record** shows the whole character after it. **Save for a bug report** writes a zip of the
log as it is on disk and a note of what the tool read of it. A corrupted log is shown up to the
record before the failing one, with where and why.

**Check**: the same as `odj-save check`, in a window. **Convert**: the same as `odj-save convert`; for
0.1 saves, each character the 0.2 world cannot hold under its name asks for a new name for the
converted copy, checked as it is typed.

**Theme**: the world's own (`config/settings.ini`, `[Appearance] Theme`: Light, Dark or System, Dark
when unset), in the game's colour roles. The tool does not reference the game, so `ToolPalette` holds
a copy of the roles it draws with; its checks read `src/Mordor.App/Palette.cs` and fail when a value
differs, so a role's colour is changed in both together.

## Game data

The **Game data** page (beside Characters, for a 0.2 world in a folder) looks after the editable
copies of the game data in the world's saves folder, `S/gamedata/<name>/` (docs/GAME_FILES.md,
"Game data copies"; design 10.2). Its list has the game folder's own files first, then each copy by
name, when it was made (UTC) and whether from **this game folder** (its `set.json` hashes are this
folder's files as they are now) or **another game folder**, and **played on** beside the one the
game plays on (`config/settings.ini`, `[Game data] Copy=`, as Options chooses it).

- **Make copy**: the game folder's MDATA1, 2, 3, 5 and 11 copied into a new copy (`GameDataCopy.Make`).
  The name is checked as it is typed (1 to 40 letters, digits, spaces and `- _ . ( ) '`; not a
  device name; not a copy's already, in any case). The game folder is the one the tool was given or
  finds, as for 0.1 saves; the page names it, and without one no copy can be made (the copies there
  can still be edited). Its files are only ever opened for reading.
- **Play on this**: the game plays on that copy from now on, or on the game folder's own files
  (`GameDataCopy.Choose`), the same setting Options writes.
- **Delete...**: after asking, and after an event backup of the world
  (`backups/before-gamedata-delete-<stamp>.zip`), the copy's five files and `set.json`, then its
  folder if nothing else is in it (`GameDataCopy.Delete`). A copy the game played on puts the game
  back on the game folder's own files.
- **Items, Monsters, Spells, Races, Guilds** open the editor on that table of the copy chosen, or
  show the game folder's own files read-only.

**The editor** (a window per copy; its five tables on tabs) lists a table's records, searchable by a
part of the name in any case or by the number they are known by (the `Id` of items, monsters and
spells; the place in the table of races and guilds), and shows the record chosen as a grid built
from the field model (`GameDataFields`): each field's label, its value, and what it may hold (its
stored type's range, "a number, fractions allowed" for a Single, the longest name). A field the
model does not let be edited - the `Id`, a race's or guild's name - is greyed with its reason
beside it. A value is checked as it is typed (`GameDataTable.SetText`): one that is taken goes into
the copy's bytes in memory; one that is refused (out of range, a fraction where a whole number is
read, not a number, a name too long or with a character the game's files cannot keep) stays in its
box, outlined, with the reason beside it, also when another record is shown and back, and **Save**
is off while any box holds one. The names of items, monsters and spells can be edited; the list
shows a new one at once.

**Save** writes every changed file of the copy whole through `GameDataTable.Save`, after an event
backup of the world (`backups/before-gamedata-edit-<stamp>.zip`); every byte the port does not read
stays as it was. The races and guilds are one file (MDATA1): edited in one editor they are saved
together. A file that changed since the editor read it - saved by a second editor on the same copy,
or by another program - is not written: the editor says so in a box ("has changed since this editor
read it ... close this editor, open the copy again"), and keeps the edits shown but unsaved. Closing
with edits not saved asks first.

Only a copy is ever opened for writing (`GameDataTable.Open` refuses a game folder or a folder with
no `set.json`). The game folder's own files, and the copies of a world open read-only (a game has it,
or it was opened read-only), are read once with read access only and shown with every box
read-only and no Save (`GameDataTable.FromBytes`); Make, Play on this and Delete are off there.
Making a copy, a copy chosen and a copy edited change nothing in the game folder: the checks hold
its files' hashes, sizes and written and created times the same from start to end.

## odj-save

    odj-save convert --to 0.2|0.1|original <source> <dest> [--game <game folder>]
                     [--rename <id or 0.1 file>=<name> ...] [--report <report.json>]
    odj-save check <folder|zip> [--game <game folder>]
    odj-save inspect <file.bin>
    odj-save history <id.jsonl | id> [--world <folder|zip>] [--from <seq>]
    odj-save --version

| Exit | |
|---|---|
| 0 | done; `check`: no problems |
| 1 | problems found (`check`; `history` of a corrupted log) |
| 2 | the source is unreadable, or the command could not start (no such file, bad arguments, an output folder that is not empty) |
| 3 | renames needed: characters the target cannot hold under their names, none given a new one |
| 4 | the output did not verify |
| 5 | this build cannot make that conversion yet (until steps 7, 10b and 11 land) |

- **check** reads a 0.2 world (folder or zip) or 0.1 saves (folder or zip) and never writes or locks
  anything. For a 0.2 world: every log replayed; every name to the rules and to the others; every
  binary world file's header, checksum and payload; the roster, parties, guildmasters and carried
  bodies pointing at characters that are there. For 0.1 saves (which need the game's MDATA1 for a
  character's race and guilds: `--game`, else the game folder the game itself would find): what the
  conversion would meet. Problems are printed `PROBLEM`, the rest `note`.
- **inspect** prints a binary world file's container header, its sections and its payload decoded
  as the game reads it; a damaged file exits 2 with why (its magic, length or checksum).
- **history** prints a character's records as the History window shows them.
- **convert** never writes over anything and only ever reads the source. For 0.1 saves it first
  checks every name: a character that needs one is listed and the command stops with exit 3 until
  each is given with `--rename <0.1 file>=<name>` (a 0.1 character has no id until the conversion
  draws one, so its 0.1 file name stands for it). There is no automatic renaming. Then it hands over
  to the converter for the direction (below).

## Plug points

The tool's library is `src/Mordor.Core/Storage/Tool/` (Mordor.Core, so the game can use it too); the
later steps plug in there, each where a `TODO(step N)` says:

| Step | What | Where |
|---|---|---|
| 6b | characters as `characters/<id>.jsonl` | already what the tool reads and writes (`CharacterLog`); the 6a interim `characters/<name>.json` files list as unreadable |
| 7 | 0.1 to 0.2 (and in place, with a null `Destination`) | an `IWorldConverter` with `From = "0.1"`, `To = "0.2"`, registered in `WorldConverters` |
| 8 | event backups (and the older history from the daily backups) | an `IWorldBackups` in `WorldBackups.Current`, in place of `InterimEventBackups`; `CharacterHistory.SaveBugReport` |
| 10b | the original's DATA to 0.2 | an `IWorldConverter` `"original"` to `"0.2"`; `odj-save convert` telling a DATA folder |
| 10c | the two remedies for a corrupted log | the History window |
| 11 | 0.2 to 0.1 and to the original | `IWorldConverter`s `"0.2"` to `"0.1"` and to `"original"`, each reading the 0.2 world with step 7's `V02Reader` |
| 12 | game data copies (in: the Game data page, `GameDataPage` and `GameDataEditor`, added by `GameDataPages.Register` from `ToolApp`) | a page added to `ToolPages.Extra` in the tool |
| 13 | the rest of the editor (fields, parties, world, mods, backups) | pages added to `ToolPages.Extra` in the tool |

```csharp
public interface IWorldConverter
{
    string From { get; }   // SaveForms.V01 "0.1", V02 "0.2", Original "original"
    string To { get; }
    ConvertOutcome Convert(ConvertRequest request);   // Source, Destination (null: in place), GameDir, Renames, By
}
public interface IWorldBackups
{
    BackupTaken TakeEventBackup(string savesDir, string reason);   // "edit" -> backups/before-edit-<stamp>.zip
}
```

A converter's `ConvertOutcome.Status` is the CLI's exit code (`Done` 0, `SourceUnreadable` 2,
`RenamesNeeded` 3, `OutputDidNotVerify` 4).

## Packaging

The tool and odj-save ship in the game's own folder, in every package the game ships in, and
nowhere else (win-x64, win-arm64 and linux-x64 from `tools/pack-release.sh`, osx-arm64 from
`tools/pack-macos.sh` inside the app's `Contents/MacOS`). They share the game's runtime files:

- `src/OpenDejenol.SaveTool.Shared.props` gives both the game's version (read from
  `Mordor.App.csproj`, where it is set) and target framework;
- the tool's checks hold its Avalonia packages to the game's versions, and both programs to
  Mordor.Core alone (not the game);
- `tools/publish-savetool.sh <runtime> <game publish folder> [publish options]` publishes both with
  the game's publish options and merges them in: every file of theirs that is not their own must be
  in the game's folder already, byte for byte, and their .NET the game's, or it stops with FAIL and
  copies nothing. The package scripts run it right after publishing the game.

A Windows Start-menu shortcut for the tool is not made (Velopack's packaging has not been checked for
a second one); the game's menu starts it.

## The checks

`tests/OpenDejenol.SaveTool.Check`, run by `tools/check.sh` and under `dotnet test`; it needs no game
folder. It makes a 0.2 world with the game's own writers and checks the library (the statuses, the
rename's refusals, uniqueness across case and NFC, the record it appends, the references, the backup,
the torn tail kept, Clear Review, the lock both ways, the check's findings, the history and its bug
report), the Game data page and its editors on the FixtureGame (copies made, chosen and deleted;
a field of each table edited, saved and read back by the game's own `MdrLoader` with every other
byte the same; the refusals; races and guilds saved together; a save over a file saved meanwhile
refused; the game folder's files the same from start to end; `--only gamedata` alone), runs
odj-save on both 0.1 fixtures and on 0.2 worlds with every exit code, drives the
windows headless in Light and Dark (`--shots <folder>` saves their pictures), and runs the packaging
merge on made-up publish folders.
