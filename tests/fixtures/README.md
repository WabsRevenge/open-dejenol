# Saves fixtures

Permanent 0.1 saves folders for the saves redesign (the 0.2.0 design, sections 7 and 12). They were
made once, on 2026-11-28, by the 0.1.x code itself, and are **never regenerated**: a later change
that reads them differently is a change to the reader, not to the fixtures. The selfcheck reads them
(`SelfCheckProbe.V01Reader.cs`, the V01Reader section).

They are zips, not folders, because `Bob.json` beside `bob.json` cannot be checked out on Windows or
macOS; the reader reads a zip directly. Every name and number in them is invented. No real saves and
no game files were used.

| File | SHA-256 | Entries |
|---|---|---|
| `saves-0.1.8.zip` | `2180bf25c85197667d5d91ec00cd5f9f87a38a6ecf958c230702a666f82c21f4` | 72 |
| `saves-0.1.7.zip` | `f62da81876144c8b2f271f9c2590ff080d9a6a77de88d4cec1e0c80ca9592d3d` | 28 |

## How they were made

1. **The game.** The invented FixtureGame, written by `Mordor.UiCheck --make-fixture <dir>` built
   from `main` at `b9c2970a857c1e4f9d84fe9c420fdf8aead4d048` (neither tag has FixtureGame): three races
   (Plainfolk, Tallkin, Stoutling), three guilds (Nomad, Brawler, Chanter), the fixture's items and
   monsters.
2. **The code.** Two temporary worktrees, outside the repository's folder and with no links in them,
   at the public tags:
   - `v0.1.8` = `4ed2cccd26905c3531898090be631bf84da6e4a8`
   - `v0.1.7` = `073115ecfc271514d83db70d3d3bcf43448fc628`
3. **The generator**, `saves-0.1-generator/` here (kept for the record; it builds only beside a
   worktree at one of the tags, `-p:TagDir=<worktree>`, against that tag's `Mordor.Core` and
   `Mordor.Modding`, net8.0 as the tags are). It points `MORDOR_SAVES` at an empty scratch folder,
   refuses to run if `Saves.DirFor` answers anything else, and then does what play does, through that
   version's own code: `Character.Create` and `Character.Save`, `Roster.Added`/`Removed`/`Saved`,
   `Party.SaveParty`, `SharedMap`, `DungeonState`, `Librarian`, `HallRecords.CheckAndLog`,
   `StoreStock.Load` (the initial shelves), `Confinement.Load` (the initial pens),
   `Guildmasters.LoadSeeded` and `Claim`, `GuildLog.Append`, `SaveFormat.Stamp`, `GameOptions.Save`,
   `PortSettings.Write`, `ModSettingsStore`, and (0.1.8) `SaveImport.Backup`. Then it zips the folder,
   entries in ordinal order with forward slashes.

   ```
   FixtureGen <fixture game> <empty folder> 0.1.8 saves-0.1.8.zip    (built at v0.1.8)
   FixtureGen <fixture game> <empty folder> 0.1.7 saves-0.1.7.zip    (built at v0.1.7)
   ```

## What is in them

**Found while making them:** v0.1.7 and v0.1.8 have the same save code (between the tags only
`GameFiles`, `GuildData`, `Mdata1` and `RaceData` changed in Core), and both write the **single
`dungeon.json`** with every room in it. The split into `dungeon-NN.json` beside a small `dungeon.json`
came after 0.1.8, on `main` (`ddb877f`, 2026-11-27), as did `saves-journal.log` (`1be4f09`) and the
iCloud Saves mod; so neither fixture has level files, a journal or `icloudsaves.json`. The selfcheck
makes the split form itself: it unpacks the 0.1.7 zip, lets the current game's `DungeonState.Load`
split it, and reads that.

### saves-0.1.8.zip

- **Characters** (one file each, as 0.1.8 names them): Aldric (Nomad 12, on level 2, leader,
  carrying Dara's body), Brenna (Brawler 60 and Nomad 5, the Brawlers' guildmaster), Cyrus (Chanter 8),
  Dara (dead on level 2), Elowen (in town). Saved with a `Mods` tag of the four bundled mods.
- **A deleted character**, Gone: its roster record blank, its `party-Gone.json` and
  `last-good/Gone.json` left behind.
- **Parties**: `party-Aldric.json` (Aldric, Brenna, Cyrus), `party-Gone.json` (Gone, Elowen).
- **Every world file**: `roster.json`, `automap.json` (two levels explored, squares seen and
  noticed), `dungeon.json` (the single file: rooms on levels 1 to 3, standing and emptied, tallies,
  deepest level 3), `library.json` (two items, two creatures), `records.json` (the original's Hall
  with two records Brenna set), `store.json` (the initial shelves and one sale), `confinement.json`
  (the initial pens, with 0.1's junk `Entries` array), `guildmasters.json` (Crashland and Eli seeded,
  Brenna a character), `MDATA9.MDR` (nine lines), `saves-format.json` (`Format` 1, `0.1.8`).
- **The mods' files**: `cartographer.json` and `dpsmeter.json` in their own shapes (MapNotes,
  DpsTally); `kaizen.json` holds the character "kaizen" instead (below).
- **Settings and logs**: `settings.ini` (Options' keys, Loading Information, the four mods switched
  on, a Kaizen setting); `mods.log`, written by the generator in ModStartup's form (the app writes it
  at a start, which the generator does not run).
- **Folders**: `last-good/` (made by `Roster.Saved`: every character that read, 15),
  `BACKUP/before-import-<stamp>/` (`SaveImport.Backup`, taken before the hard cases).
- **The hard cases**, saved by 0.1.8's own `Character.Save` unless said:
  - `Bob.json` and `bob.json`: the second saved apart and added to the zip as `bob.json` (no Windows
    folder holds both); the roster, case-blind, has one record for them, as 0.1 makes it;
  - `Who?` saved as `Who.json`;
  - `kaizen.json` holding the character "kaizen" (the Kaizen mod's file);
  - `Crashland.json`, a character named after the seeded Nomad master;
  - `Sa"ra` (a `"` pasted into the name) saved as `Sara.json`;
  - `Ze<U+200B>ro`, a zero-width space in the name;
  - `Fam<man ZWJ woman ZWJ girl>`, a ZWJ emoji;
  - `Abcdefghijklmnopqrstuvwxyzabcde`, 31 characters;
  - `Broken.json`, cut to half its length after its last-good copy was taken (a torn write);
  - `automap.json.tmp`, SafeFile's temp left by a write that never finished (its first 200 bytes);
  - the player's own: `notes.txt`, `thirdparty.json` (another mod's file), `BACKUP-OLD/Aldric.json`.

### saves-0.1.7.zip

The older, smaller world: Aldric, Brenna, Cyrus, Dara (dead, carried by Aldric) and Elowen, the
deleted Gone (a blank record, `party-Gone.json`, `last-good/Gone.json`), `party-Aldric.json`, every
world file as above with the **single `dungeon.json`** (rooms on levels 1 and 2, deepest 2),
`saves-format.json` (`0.1.7`), `settings.ini`, `mods.log`, `last-good/`, and all three mods' files in
their own shapes: `cartographer.json`, `dpsmeter.json` and `kaizen.json` (BuffLists: Cyrus's buff
list). No hard cases.

## original-data.zip: the original game's DATA folder

An invented save folder of the 1995 game (the 0.2.0 design, section 12), for reading the original's
saves (`Storage.OriginalReader`, the import's `OriginalSaves`) and writing them back
(`Storage.OriginalWriter`). CI has no original data; this stands in for it. Every name and number in
it is made up; nothing of the real game's saves or data was used.

| File | SHA-256 | Entries |
|---|---|---|
| `original-data.zip` | `ef9510fc80a3755840334b271df72ffecafce1cedd20598e59b3320666290d4c` | 10 |

**Unlike the 0.1 fixtures it is built, not recorded**: `original-data-generator/OriginalDataFixture.cs`
writes every file byte by byte at the `VbLayout` offsets, the way the import's own checks build
theirs (`SelfCheckProbe.Import.cs`), against the FixtureGame's tables (its items, monsters, MDATA3
and MDATA5 stamps and MDATA11 area counts). The selfcheck builds it again and holds the committed zip
to it entry for entry (`SelfCheckProbe.OriginalFixture.cs`); the zip's own bytes depend on the
compressor, the entries do not. To make it again (it is not written over an existing file):

```
dotnet run --project tests/fixtures/original-data-generator -- tests/fixtures/original-data.zip
```

The generator writes the FixtureGame into a new temporary folder, never over a game folder.

What it holds, the ten files the original keeps in `DATA`:

- **MDATA4** (count 6): `Aldric` (record 3: Brawler 2 and Nomad 4 on level 2, a sword worn, a cap
  carried, a ring in the bank, a companion, the Dungeon window placed, a password, Att/Def 2 past
  what the port works out); record 4 **blanked by a delete** (the name thirty spaces, the rest as
  the deleted character left it); `Œlwyn` (0x8C, **Windows-1252's Œ**, a C1 control in Latin-1; dead,
  a raise waiting); `Tam’s Kin` (0x92, the curly apostrophe; poisoned, levitating); `Ghast` and
  **0x81, a byte 1252 leaves undefined** (a name 0.2 refuses); `Bob` (carrying a body from the
  morgue list) and **`bob`**; and `Ghost` in a record **past the count**, the file's last and short,
  which the original never lists.
- **Every world file**: MDATA6 (two shelves), MDATA7 (the seeded Crashland, Aldric a character
  master, a guild with none), MDATA8 (deepest level 3, squares stood on and one only seen, 901 Longs
  a level as sub0536 makes it), MDATA9 (four guild log entries, one with “curly quotes” and a dash),
  MDATA10 (tallies, a standing group with a chest, an emptied room), MDATA12 (two parties and a
  forgotten blank group between them), MDATA13 (a creature recorded by `Œlwyn`, an item by
  `Tam’s Kin`, the rest as sub05AA makes a new file's), MDATA14 (two records set, the rest sub0595's,
  and "Nothing") and MDATA15 (two pens).
