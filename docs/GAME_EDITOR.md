| Name clash |  | the editor's Name box |# The game editor and odj-save

OpenDejenol 0.2 keeps its saves in a new form (each character an append-only log,
[CHARACTER_LOG.md](CHARACTER_LOG.md); the world's other files binary, [SAVE_FORMAT.md](SAVE_FORMAT.md)).
Two programs come with the game to look after them, in the game's own folder:

- **OpenDejenol Game Editor** (`OpenDejenol.GameEditor`), a window: open a world, see its characters,
  rename one, upgrade a 0.1 character's file, read a character's history, check the world, convert saves,
  import the original game's saves into an empty saves folder; edit it:
  a character's fields, the parties, the world's files, with the mods' files and the backups shown;
  edit the game data in the game folder.
- **odj-save**, its command line: `convert`, `check`, `inspect`, `history`.

**Status: steps 10a, 12 and 13 of the 0.2 saves work.** What is here: opening a world (with its
lock), the character list and the check's findings above it, Upgrade, History, Import, `inspect`, the conversion's checks
and rename prompts; the editor (below, "The editor"): a character's fields and raw JSON, Delete,
and the Parties, World, Mods and Backups pages; and the Game data page and its editors
(below, "Game data"). Every conversion of docs/design/SAVES-0.2.md 10.3 is here (below, "Plug
points"): 0.1 to 0.2, the original's DATA to 0.2 and to 0.1, and 0.2 to 0.1 and to the original -
the last said plainly, each time, to be not yet tried in the original game itself.

## Starting it

- **From the game** (the owner's call, 2026-11-30): Options, **Open game editor** (the main menu only,
  where the original's File Backups stood) asks, starts the tool on this world told to wait for the
  game (`--world`, `--wait-for`) and closes the game, so the tool finds the world free; and the box
  that stops the game starting on a character it cannot play offers **Open game editor** beside
  **Close**, so nobody is locked out (`GameEditorLaunch` in Mordor.App). The main menu has no button
  for it.
- **On its own**: `OpenDejenol.GameEditor` beside `OpenDejenol` (Windows `OpenDejenol.GameEditor.exe`;
  macOS inside the app, `OpenDejenol.app/Contents/MacOS/OpenDejenol.GameEditor`). With no world named it
  opens the saves folder the game uses, when there is one.

      OpenDejenol.GameEditor [--world <saves folder>] [--wait-for <process id>]

  The window opens folders only: a zip (a backup, saves sent by someone) is extracted to a folder
  first (the owner's call, 2026-11-29). `odj-save` still reads zips.

- **Linux AppImage**: the AppImage has one entry point, the game, which hands over on an argument:

      ./OpenDejenol.Game.AppImage --game-editor [--world <saves folder>]
      ./OpenDejenol.Game.AppImage --odj-save check ~/saves

  (`SaveToolLaunch.Dispatch` in Mordor.Core). Not yet tried on a Linux machine.

## The window

The top row: **Open folder...**, **Convert...**, **Import...**, **Game folder...**. The
world open, what it is (a 0.2 world and the version that last wrote it; 0.1 saves; a newer
version's), and the files of its `characters/`: **id, name, version, status, records, last saved**,
with **Upgrade**, **Delete**, **History** and **Show file** (the character's file in the system's file manager - chosen in Explorer and Finder, its folder on Linux - to open in a text editor or attach to a bug report) for the one chosen, and a double-click to edit it. The version
is `v0.2` for a character's log (`<id>.jsonl`) and `v0.1`, in red, for a 0.1 character's file
(`<name>.json`). The statuses are the game's (the owner's call, 2026-11-29): while any character is
not OK the game does not start, and says which in one box (docs/GAME_FILES.md, "Saves"). Every
status but OK is in red; beside the list, a character that is not OK shows why, one line a reason,
and an OK one shows nothing. A hidden file (a name starting with `.`, as macOS's Finder leaves in a
folder it shows) and a write's `.tmp` are not listed.

| Status | Means | Put right by |
|---|---|---|
| OK | | |
| v0.1 | a 0.1 character's file: one the conversion could not convert cleanly (design 7.4), or one copied in | Upgrade |
| Name clash | a 0.2 character whose name breaks the name rules (an invisible character, a `"`, more than 30 characters...), is not stored cleaned, or is another 0.2 character's ignoring case (both of a pair are listed) | the editor's Name box |
| Corrupt | a log that does not replay (a hash, a `seq` gap, a bad line; CHARACTER_LOG.md, "Reading"), or a file in `characters/` that is not a character | Delete (History shows where a log broke) |

A log whose only fault is a torn last line is OK: the game sets the line aside (CHARACTER_LOG.md).

**Read-only.** A zip, 0.1 saves, a newer version's world, and a world another program has open open
read-only, with a banner saying why. While the tool has a world open read-write it holds
`world.lock` itself, so a game started meanwhile is refused (the same box as two games on one world).

**Renaming** is the editor's **Name** box (Stats and gold). The new name is checked as it is typed:
the name rules with the game's own refusal boxes (`NameRules`), and every name in the world ignoring
case, the held-back characters' too (a corrupted log keeps its name reserved). Nothing is said while
the name is the character's own. The new name always goes to the old one's **exact** matches in the
Hall of Records and the Library's finders, and to the guildmasters the character holds by its id
(their stored name is only for display; a name-only master of the same name, someone long gone, is
left alone). The rename is one record appended to the character's log, cause `edited in Save Tool`,
detail `renamed`. A log that
changed since the world was opened is not written: open it again.

**Upgrade** (a v0.1 character, the world open read-write, the game folder chosen): its 0.1 file made
a 0.2 log in place. The box asks for a new name only when its own will not do - the rename box's
name check, a 0.1 character's own name counting as new to the world - and says, when its file is named as
a world or bundled mod file (`kaizen.json`), that "its file was shared with the Kaizen mod's file;
its progress may have been overwritten". The character is read as 0.1 reads one and loaded by the
game's loader; it is written as a new log under a new id,
whose one record has cause `converted from 0.1` and its 0.1 file's name as detail. A body it carries
is carried by the id of the character of that name here, else put down. Once the new log reads back
through the game's loader as the character, it takes the first blank roster slot (or one at the
end, as a new character does, fn04ED), a guildmaster kept as a name only that is its name is its by
id again, a new name goes to the old one's exact matches in the Hall of Records and the Library's
finders, and only then is the 0.1 file removed. A party it was in is not made again. There is no
"upgrade all".

**Import...** (the folder open has no world yet: no character, nothing in `world/` or `mods/`; its
marker, settings, logs and backups may be there; the game folder chosen): the original game's saves,
a `DATA` folder with `MDATA4.MDR` (or the Mordor folder holding it), brought in whole. The convert box
does it, the names the 0.2 world cannot hold asked for in it as for a conversion; the original-to-0.2
converter (below, "Plug points"; each first record `imported from the original`) writes into
`.importing/` inside the folder and reads it back there, then `world/`, `mods/`, `characters/`, the
report (into `logs/`) and `saves-format.json`, last, are moved in. The DATA folder is only read. No
backup is taken: there is no world to keep. In a folder that has a world, Import... is off.

**History.** Every record of a character's log, newest first: seq, time (UTC), cause, detail, and for
the one chosen each field it changed, old value and new (`Stats[Int]: 11 -> 12`; for an array of the
same length only the elements that differ, `Pack[2]: null -> {"ItemId":9}`). **Show the character
as-of this record** shows the whole character after it. The log file itself is shown by **Show file**
beside the list. After a daily compaction the file is one line naming the backup that holds the older records.
**Restore to this record...** (off on the newest record, a corrupted log, a world open read-only) puts
this one character back as the chosen record holds it, after a box with the owner's warning (one
character, not the world: items and guild crests can vanish, guildmasters disagree; the whole-world
backup and restore is advised) and every field it changes. It is one record appended, detail
`restored to record <seq>`, so the later records stay; its name, id and format stay as they are. No
backup is taken.
A corrupted log is shown up to the
record before the failing one, with where and why.

**The check** (`odj-save check`'s) runs whenever the world is read - opened, or read again after a change - and what it finds is shown above the list: a heading counting the problems (and notes), then one line each, the problems first, in a box of its own that scrolls when long. A world it finds nothing in shows nothing there. It works on the snapshot the list was read from, in memory: no file is read again, but the logs are replayed a second time and the world files decoded, which on a world of a few dozen characters is a blink. **Convert**: the same as `odj-save convert`; for
0.1 saves, each character the 0.2 world cannot hold under its name asks for a new name for the
converted copy, checked as it is typed.

**Theme**: the world's own (`config/settings.ini`, `[Appearance] Theme`: Light, Dark or System, Dark
when unset), in the game's colour roles. The tool does not reference the game, so `ToolPalette` holds
a copy of the roles it draws with; its checks read `src/Mordor.App/Palette.cs` and fail when a value
differs, so a role's colour is changed in both together.

## The editor

Every change the editor makes follows the same rules (docs/design/SAVES-0.2.md 10.2):

- **The world open read-write**, its `world.lock` held by the tool. A zip, 0.1 saves, a newer
  version's world, one opened read-only and one a game has open refuse every change.
- **No backup is taken** by any change (the owner's call, 2026-11-29). The tool says so when it opens:
  "This editor allows you to make changes to the world, including changes that would be contradictory
  or not normally allowed by the game. It is highly recommended to make a backup of the world before
  making any changes." **Backup** on the Backups page takes one.
- **A character's edit is one record** appended to its log by `CharacterLog` (never a rewrite), cause
  `edited in Save Tool` (the phrase from before the tool was named the Game Editor, kept so every log agrees; History
  shows it as "edited in Game Editor"), detail the parts edited in this order: `stats, gold, guilds, pack, bank,
  location, ailments, companions`; the raw view's detail is `raw JSON: ` and the fields changed. A log
  changed since the world was opened is not written (open it again).
- **A world file's edit** goes through its codec and `WorldFiles.Write` (temp, flush, the old file kept
  as `.prev`), as the game writes it. A file changed on disk since the world was opened, or one that
  does not read, is not changed (and, unlike the game, the tool never sets a file aside).
- **Only what changed is written and checked.** The character is read by the game's own loader
  (`Character.FromSaveText`), changed, and serialized by the game's serializer; only the members of the
  parts that changed go into the record, so nothing else moves. Each changed value is held to the
  game's rule for it (below); a value the game itself left outside a rule does not block an edit of
  something else. The result must load through the game's loader again before it is written.
- **A v0.1 or Corrupt character** is not edited: Upgrade comes first, and either can be deleted. A
  Name clash is edited: its Name box is where it is put right.
- **The game data**: items, monsters, guilds and levels are picked by name from the game's own tables,
  read from the game folder chosen with **Game folder...** (remembered in `gameeditor.ini` beside the
  per-user saves folder, never in a world; else the folder the game would find). With none, nothing is
  edited.

### Characters

A double-click on the character opens the character's pages. **Save** first lists every change,
one a line ("These changes will be applied to Mira (id): - Strength: 12 → 24 ..."), for **Save** or
**Cancel**; then it writes the fields as one record and a new name as its own (Renaming, above), and
stays open with the refusal when one is refused. **Cancel** closes without saving. The raw JSON's
own save lists its changed fields the same way.

The editor is a powerful one: the game world's own rules (a race's stats, a guild's door, an item's
alignments, a worn item, solid rock, the Confinement's binding) are the player's to break. It refuses
only what the game could not load or the save cannot hold: a race, guild, item or creature the game
data does not have, a square off its level, a slot the character does not have.

| Part | What can change | Refused |
|---|---|---|
| Stats and gold | race (any of MDATA1's) and alignment; the six stats, each shown with the chosen race's usual range (its least to its most and five, `ItemUse.ApplyStatMods`); gold on hand and in the bank | a race not in MDATA1; gold that is not a whole number (a fraction the game left stays while the box is untouched), or past Currency |
| Guilds | every guild in MDATA1's order, each active, member or not joined; a member's level and experience; **Join** a guild not joined; **Make active** or **Leave** a member guild (the active one is left by making another active first) | no guild at all; a guild not in MDATA1, or twice; a level outside 1 to the guild's highest |
| Pack | a slot chosen shows its item, alignment, identification (Completely, Mostly, Partially or Barely, the game's words) and charges; **Set** writes them back, **Empty** empties it. The same item set again keeps its curse and stays worn if it was; another item goes in unworn, completely identified, with its MDATA3 charges, its curse and the first alignment MDATA3 gives it, as a chest leaves it (sub0F01), before the boxes change it | slot 0, the hands; an item not in MDATA3 |
| Bank | the same, forty slots; an emptied slot stays as an empty slot (item 0), as a withdrawal leaves it | more than forty; an item not in MDATA3 |
| Location | town or a level, X and Y (from 0), facing. The character's area (`Area`, M59BB) becomes the square's, or -1 in town, as the game keeps it | a level not in MDATA11; a square outside the level; a facing other than 1 to 4 |
| Ailments | poison and disease (on or off, and their level); the paralysis level (0 is none); the **State**: Alive, Dead or Stone. Raised, a character is as the Morgue leaves one (not dead, not stone, the cause of death cleared, every hit back; no Constitution roll, no ageing), and whoever carries the body puts it down (a record in the carrier's own log, under the raise's backup); killed, no hits and an ordinary death, the body where the character stands; stoned, the same with the cause Stoned | - |
| Companions | hits and binding; let one go; add one, as the Confinement sells it (its creature's place in MDATA5 and Id, its hits, bound at 5 and its floor up to 10) | a creature not in MDATA5 |
| Raw JSON | any field of the replayed state | not one JSON object; `Name` but by the Name box; `Id` and `Format`; what the game's loader does not take (a field of the wrong kind, a race or guild not in MDATA1); each part above that changed refused as there |

**Delete...**: as the game's Delete Character (sub2D18, `TitleWindow.OnDelete`): every guild the character holds by id loses its master and the seeded master is put back
(`Guildmasters.Seed`, which writes the guild log's line); the log removed; its roster slot blanked, not
removed; the party it leads forgotten. A party it is only a member of keeps naming it, as in the game
(the autoload says it cannot find it). Mods are not told (the game's `CharacterDeleted`). A Corrupt
file or a v0.1 one is deleted the same way: its file removed, and what the world holds by its id let
go of as above; nothing is read from it.

### Parties, World, Mods, Backups

- **Parties**: each leader's remembered party. **Save party** sets a leader's members (characters of
  this world, at most three, none twice, not the leader: what the parties file holds); **Forget
  party** removes it, as unticking "remember" does.
- **World**:
  - *Automap*: each level as a grid, north up, as large as the window allows, explored squares filled
    and recorded walls and doors drawn; a square chosen says, in words, what is mapped and worked out
    there ("mapped: wall north, stairs up"). **Clear square** forgets one square (explored, the flags recorded, what was worked out);
    **Clear level** empties the level, keeping its file and size, as the game writes a level it has
    nothing for.
  - *Rooms*: each level as MDATA11 lays it out, on the automap's grid (every wall and door, rock
    filled), the rooms the game holds something for shaded; a square chosen lights its room and says
    what it holds (who stands there, gold, a chest) or "nothing here now". **Clear room** removes the
    record, so the room reads as never visited and the game fills it afresh when it is next entered;
    the level's tally is left as it is.
  - *Store*: the shelves by item and alignment. **Set** a count: an item of MDATA3, any alignment (an
    item chosen starts on the first MDATA3 gives it), any count from 0, which empties the shelf. Past
    nine (where a sale stops adding, FRMCTYS.BAS:263) the game's prices read the shelf as nine.
  - *Library*: its records. **Forget** removes one.
  - *Hall of Records*: the twelve records. **Restore to default** returns one to the record a new game starts
    with (`HallRecords.Fresh`).
  - *Guildmasters*: who holds each guild, by id, by name only, or the seeded master. **Restore to default** gives
    the guild its seeded master again, with the guild log's line, as a deleted master's seat gets.
  - *Pens*: the Confinement's pens, a line a creature with its Good, Neutral and Evil counts. **Set** a count: a creature of MDATA5, Good, Neutral or Evil (any
    of the three, whatever the creature's own), any count from 0. Unaligned is refused: the game moves
    such a pen to the creature's own alignment when it loads (`Confinement.RepairUnaligned`).
  - *Guild log*: its lines. **Remove line** removes one.
- **Mods**: each `mods/<id>/` folder's files and the chosen one's text. Read only.
- **Backups**: the zips in `backups/`, newest first, and what the chosen one holds (its files, and its
  characters with each log replayed from the zip). **Backup** takes one now, as the game takes
  its own: step 8's daily backup (`WorldBackups.TakeDaily`, through `ToolWorld.TakeBackup`) - the world
  packed and checked whole as `daily-<stamp>.zip` (or the newest daily's time refreshed when the world
  is the same), each character log then compacted against it, and the dailies past the game's number
  removed. **Restore...** (pressed twice) puts the world back
  as the chosen backup holds it, through step 8's `WorldBackups.Restore`: the zip checked whole, no
  backup of the world first (the owner's call: Backup is the player's), its files written and the world files it lacks
  removed; refused on a world open read-only, and for the conversion's backup of 0.1's files (not a
  world). To look inside a backup without restoring it, extract it to a folder and open that. A character's **History** reads the
  records before a compaction from the daily backup its compacted line names.

## Game data

The **Game data** page (beside Characters, for a 0.2 world) names the game folder - the one the tool
was given or finds, as for 0.1 saves, or the one chosen with **Game folder...** - and holds the editor
of its files right on the page (the owner's call, 2026-11-30: no window of its own), on six tabs:
**Items, Monsters, Spells, Races, Guilds** and **Dungeon**. They are edited in place in the game folder
(docs/GAME_FILES.md, "Game data"); there are no copies of the game data any more (the owner's call,
2026-11-29), so there is no list and nothing to choose.

**The editor** lists a table's records,
searchable by a part of the name in any case or by the number they are known by (the `Id` of items,
monsters and spells; the place in the table of races and guilds), and shows the record chosen as a
grid built from the field model (`GameDataFields`): each field's label, its value, and what it may
hold ("integer [lo, hi]" for a whole number, "float" for a Single; a name's box takes no more
characters than the record holds). A field the model does not let be edited - the `Id`, a race's or
guild's name - is greyed. A value is checked as it is typed (`GameDataTable.SetText`): one that is
taken goes into the file's bytes in memory; one that is refused (out of range, a fraction where a
whole number is read, not a number, a character the game's files cannot keep) stays in its box,
outlined, with the reason beside it, also when another record is shown and back, and **Save** is
off while any box holds one. The names of items, monsters and spells can be edited; the list shows a
new one at once.

**The Dungeon tab** (beside the five) edits MDATA11 through
`DungeonTable`, over the file's bytes as the other tables are. A level is drawn on the automap's grid
as the file lays it out; a square chosen shows its features as boxes to tick (wall, door and secret
door east and north, face north/east/south/west, extinguisher, pit, stairs up and down, teleporter,
water, quicksand, rotator, anti-magic, rock, fog, chute, stud, rescue: `Floor`'s bits) and its room
(`integer [0, 200]`: a level holds 201 room records, and a room past them is refused), whose spawn
kinds (`MonsterKind`, a box each) and lair (a monster of MDATA5 by name, or none) follow. The level's
teleporters and chutes are listed, squares counted from 0 as the map counts them (the file keeps them
from 1); a row chosen goes into its boxes and **Set** writes them back; **Remove** empties its record;
**Add here** fills an empty record at the chosen square. Nothing moves: the levels, their sizes and
their record counts are the file's, so a level whose teleporter or chute records are all used takes
no more (the shipped file leaves empty ones; the loader drops a record with an X or Y of 0). A
square's flags are a Currency in the file: an edit moves it by the difference, so a fraction the
loader drops stays as it was. Dungeon edits never change the number of levels, so the game reads the
same game (full or shareware) after them.

**Save** (at the page's foot, beside **Discard edits**, which lets the edits go and reads the files
again) writes every changed file whole, in place, through `GameDataTable.Save`; every byte the port
does not read stays as it was. No backup is taken (the game folder is not the world: copy its files
aside first to keep them). The races and guilds are one file (MDATA1): edited in one editor they are
saved together. A file that changed since the editor read it - saved by a second editor, or by
another program - is not written: the editor says so in a box ("has changed since this editor read
it ... Discard edits to read it again"), and keeps the edits shown but unsaved. Edits not saved (or a
refused value still in a box) are kept while the window is filled again after a change elsewhere, and
leaving them - another page chosen, another folder or game folder opened, the tool closed - asks first:
**Save**, **Discard** or **Cancel** ("The game data edits have not been saved. Save them, or discard
them?", `ToolMainWindow.MayLeaveGameData`).

**Read-only.** What cannot be written is read once with read access only and shown with every box
read-only and no Save or Discard edits (`GameDataTable.FromBytes`); a banner on the page says
"Read-only" and why:

| Case | The banner |
|---|---|
| OpenDejenol or another game editor has the world open (`world.lock`) | Read-only: OpenDejenol (or another game editor) has this world open; close it first. |
| the world is open read-only (asked for, or a zip, or a newer version's) | Read-only: and the world's reason |
| the game folder cannot be written (found by trying: a file marked read-only, a file that will not open for writing, a folder that takes no new file) | Read-only: the game folder cannot be written (and why) |

The game itself never writes the game folder's files.

## odj-save

    odj-save convert --to 0.2|0.1|original <source> <dest> [--game <game folder>]
                     [--rename <id, 0.1 file or MDATA4.MDR record N>=<name> ...] [--report <report.json>]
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
  to the converter for the direction (below). The source may be a 0.1 folder or zip, a 0.2 world
  (folder or zip) or the original's `DATA` folder (told by its `MDATA4.MDR`); `--game` gives the
  Mordor folder whose MDATA1 (0.1's and the original's races and guilds) and MDATA3 and MDATA5 (the
  original's items and monsters) the characters are read and written against. A character the
  target cannot hold under its name stops it with exit 3, listed by its id (a 0.2 source) or its
  source file (`Bob.json`, `MDATA4.MDR record 5`), until `--rename` gives each one a name; the
  rename also follows into the copy's Hall of Records, Library finders and guildmasters. Converting
  to `original` prints `WARNING: Not yet verified against the original game ...` first: the DATA
  written reads back in the port, but the original Mordor itself has not had it yet.

## Plug points

The tool's library is `src/Mordor.Core/Storage/Tool/` (Mordor.Core, so the game can use it too); the
later steps plug in there:

| Step | What | Where |
|---|---|---|
| 6b | characters as `characters/<id>.jsonl` | already what the tool reads and writes (`CharacterLog`); a `characters/<name>.json` file is a 0.1 character's (v0.1, for Upgrade) |
| 7 | 0.1 to 0.2 (and in place, with a null `Destination`) | in: `BuiltInConverters`, step 7's `Converter` (new names by 0.1 file through `ConverterOptions.Renames`) |
| 8 | backups (and the older history from the daily backups) | no write takes one; the Backups page's Backup button runs step 8's own daily, `Storage.WorldBackups.TakeDaily`; the history reads the records before a compaction from the daily backup its compacted line names (`CharacterHistory.WithBackups`) |
| 10b | the original's DATA to 0.2 and to 0.1 | in: `BuiltInConverters`, step 11's `OriginalReader` then step 7's `Converter.ConvertWorld` (first lines "imported from the original") or `V01Writer`; a DATA folder told by `WorldKind.Original` |
| 10c | the two remedies for a corrupted log | the History window |
| 11 | 0.2 to 0.1 and to the original | in: `BuiltInConverters`, step 7's `V02Reader` then step 11's `V01Writer` or `OriginalWriter` (the latter with `BuiltInConverters.OriginalUnverified` said, until a run of the original on a converted folder) |
| 12 | game data (in: the Game data page, `GameDataPage` and `GameDataEditor`, added by `GameDataPages.Register` from `ToolApp`) | a page added to `ToolPages.Extra` in the tool |
| 13 | the editor (fields, parties, world, mods, backups) | here: `ToolWorld.Characters.cs` and `ToolWorld.WorldEdits.cs`, `CharacterDraft`, `ToolGameData`; the pages in `EditorPages` (registered in `ToolPages.Extra`) |

```csharp
public interface IWorldConverter
{
    string From { get; }   // SaveForms.V01 "0.1", V02 "0.2", Original "original"
    string To { get; }
    ConvertOutcome Convert(ConvertRequest request);   // Source, Destination (null: in place), GameDir, Renames, By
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
- `tools/publish-game-editor.sh <runtime> <game publish folder> [publish options]` publishes both with
  the game's publish options and merges them in: every file of theirs that is not their own must be
  in the game's folder already, byte for byte, and their .NET the game's, or it stops with FAIL and
  copies nothing. The package scripts run it right after publishing the game.

A Windows Start-menu shortcut for the tool is not made (Velopack's packaging has not been checked for
a second one); the game's menu starts it.

## The checks

`tests/OpenDejenol.SaveTool.Check`, run by `tools/check.sh` and under `dotnet test`; it needs no game
folder. It makes a 0.2 world with the game's own writers and checks the library (the statuses, the
rename's refusals, uniqueness across case and NFC, the record it appends, the references, no backup,
the torn tail kept, the four statuses, the lock both ways, the check's findings, the history and Show
file), checks the editor on a world of characters made by `Character.Create` and every world file
(each edit read back through the game's own loaders: the value changed and nothing else, one record
with its cause and detail, no backup taken; each of the editor's refusals with nothing written;
Backup; held-back characters, read-only, the lock, no game data; delete
a corrupt file deleted; Upgrade with and without a new name, the shared file's warning; Import into
a folder with no world and its refusal), the Game data page and its editors on the FixtureGame in a game folder of its own (no list, Play on this
or name box; a field of each table edited in place, saved and read back by the game's own `MdrLoader` with every
other byte the same; the refusals; races and guilds saved together; a save over a file saved
meanwhile refused; no backup taken; each Read-only case with its banner; the shared fixture never written; `--only gamedata` alone),
runs odj-save on both 0.1 fixtures and on 0.2 worlds with every exit code; on compacted logs
(`--only compaction`) each kind of edit, History through one and two daily backups and with them
gone, and Restore to a record only a backup holds; and the converters (`--only conversion`) on a world
with compacted logs, on characters the editor bent past the game's limits (kept by 0.1 and the original,
a value past the original's Integer refused by name), and the round trips 0.1 to 0.2 to 0.1 and the
original's DATA to 0.2 to the original, field by field; drives the windows
headless in Light and Dark (the editor's every page among them) (`--shots <folder>` saves their
pictures), and runs the packaging
merge on made-up publish folders.
