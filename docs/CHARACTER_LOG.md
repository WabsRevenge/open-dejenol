# The 0.2 character logs

From 0.2 each character is one file, `characters/<id>.jsonl`, an append-only log of its saves: the
whole character on the first line, then one line per save with only what changed. This page says
exactly what is in it, enough to write a reader from it. The code is `src/Mordor.Core/Storage/Log/`;
the checks are `selfcheck`'s "0.2 character log" section. The world's other files are binary and
are described in [SAVE_FORMAT.md](SAVE_FORMAT.md).

**Status: live.** The game writes every character as its log (`Storage.CharacterFiles`, on this
library): the first line at creation, one record per save that changes something, each with its
cause. Compaction is not wired in yet (it comes with the daily backups).

## The file

UTF-8 without a byte-order mark, one JSON object per line, every line ending in LF (never CR LF).
`.jsonl`, not `.json`: the file is not one JSON document, so anything that opens it as one fails at
once instead of reading the first record and missing the rest; `jq` and text tools read it line by
line.

```
{"Format":2,"Id":"k7m2q9x4h1za","seq":0,"time":"2026-11-28T11:41:13.851Z","cause":"created","by":"0.2.0","hash":"2f1a9fed3ff137d5","set":{"GoldOnHand":23456.5,"MonstersSeen":{"12":3},"Name":"Gold \"Ñ\" 🗡","Options":{"AutoChangeLevel":true,"Hide":false},"Pack":[null,{"Charges":2,"ItemId":3}],"PlaySeconds":18234.5,"Race":"Plainfolk","Stats":[15,11,12,16,10,14],"X":7,"Y":11}}
{"seq":1,"time":"2026-11-28T11:41:15.101Z","cause":"autosave","hash":"d2011d8e183d097f","set":{"PlaySeconds":18236,"X":8}}
{"seq":2,"time":"2026-11-28T11:41:16.351Z","cause":"item used","detail":"Tome of \"Intelligence\"","hash":"f33fee85c26850c6","set":{"Pack":[null,{"Charges":1,"ItemId":3}],"Stats":[15,12,12,16,10,14]}}
{"seq":3,"time":"2026-11-28T11:41:17.601Z","cause":"fight won","hash":"6ee83f9abefd2d4d","set":{"MonstersSeen":{"7":1},"Options":{"Hide":null}}}
```

(A made-up character, much smaller than a real one; `selfcheck` pins these four lines.)

## A line

| Member | | |
|---|---|---|
| `Format` | first line only, required | `2`. Any other number is refused (a newer version's log) |
| `Id` | first line only, required | the character's id; must be the file's name without `.jsonl` |
| `seq` | required | a whole number: 0 for the first record ever, then one more on each line. A compacted first line keeps the `seq` of the last record it replaced, so a number never comes back in a character's life |
| `time` | required | when the record was written, UTC to the millisecond: `yyyy-MM-ddTHH:mm:ss.fffZ` |
| `cause` | required | why the character was saved: a non-empty string (the list of causes is the game's) |
| `detail` | optional | free text with the cause: the item, the spell, a name |
| `by` | optional | the game or tool version, on the first record each run of it writes for the character |
| `history` | compacted first line only | the backup that holds the records before this line, such as `daily-20261129-091500.zip` |
| `hash` | required | the hash of the whole character after this record (below): 16 lower-case hex digits |
| `set` | required | the change, a JSON Merge Patch (below); on the first line the whole character |

No other member is allowed, and none of them twice. The writer puts them in the order of the table
and writes the line compact, with `set`'s members sorted as the hash sorts them and its numbers as
the game wrote them. A reader must not depend on that order.

## The change: JSON Merge Patch

`set` is an [RFC 7386](https://www.rfc-editor.org/rfc/rfc7386) merge patch of the character:
applied to the character before the record it gives the character after it. Objects merge member
by member and recursively; any other value - an array included - replaces the old one whole; a
member set to `null` is removed. The first line's `set` is applied to `{}`.

**Null and absent are the same.** The character never holds a member whose value is `null`: a
member written as `null` by the game is left out, and the game reads a missing member as its
default. Nulls inside arrays stay (an empty pack slot is `null`).

The writer makes the patch from the character before and after: each member that is new or differs
(recursing when both are objects, so only the changed members of a nested object are written), and
`null` for each member that went. Arrays are compared and written whole, so one pack slot changed
writes the whole pack. Numbers are compared by their decimal value (`5000` and `5000.00` are the
same; a change in a digit no double can hold is a change). A save that changes nothing writes no
line at all.

## The hash

The canonical form of the character is [RFC 8785](https://www.rfc-editor.org/rfc/rfc8785) (the JSON
Canonicalization Scheme) of it, with null-valued members left out at every depth:

- members sorted by their names' UTF-16 code units; no whitespace;
- strings with only `\"`, `\\`, `\b`, `\t`, `\n`, `\f`, `\r` and `\u00xx` (lower case) for the other
  controls below U+0020; everything else as it is, in UTF-8 (a lone surrogate is refused);
- every number read as an IEEE 754 double (rounded to nearest, ties to even) and written as
  ECMAScript writes it: the shortest digits that read back as the same double, plain for powers of
  ten from -6 to 20 (`0.000001`, `295147905179352830000`), `1e+21` and `1e-7` style outside them,
  `-0` as `0`. A number beyond a double (above about 1.8e308) is refused.

The hash is SHA-256 of those bytes, its first 8 bytes as 16 lower-case hex digits. It is the hash
of the whole character after the record, not of the line, so every record is checked when the log
is replayed, and a log and a backup can be compared by their last hash. 64 bits catches a bug or a
damaged line; it is not meant to stop an attacker.

Because numbers go through doubles, two characters that differ only in a digit a double does not
hold (a gold amount above about 10^11 with its four decimal places, a whole number above 2^53) hash
the same. Nothing is lost by it: the line keeps every number as written, and replay gives back
exactly what was saved; only the hash's check is coarser there.

## Reading

The first line must be JSON, a record with `Format` 2, the file's `Id` and a `hash` that the whole
character (its `set` applied to `{}`) matches. Each later line must be JSON, a record with the next
`seq` and no `Format`, `Id` or `history`, and the character after it (its `set` applied to the one
before) must match its `hash`. The character is the one after the last line.

- **A torn tail.** Only the last line, and only when it is incomplete: no LF at its end, or an LF
  but not JSON (a crash part way through the write, or zeros it left), and only with a good line
  before it. It is dropped and handed back (for `recovery/damaged/` and crash.log); the character
  is the one after the line before, and the next write first cuts the file back to that line's LF.
- **Anything else wrong corrupts the log**, and it is neither loaded nor written: a line in the
  middle that is not JSON (an empty line too), a first line that is not JSON or has no LF, a line
  with something before or after its object (a CR), a member missing, unknown or misplaced, an empty
  cause, a gap or repeat in `seq`, an unknown `Format`, an `Id` not the file's name, an empty file,
  and a `hash` that does not match on any line, a whole last line included. The reader says which
  line and why, and keeps the records and the character before it for the tool.

## Writing

The writer keeps, for each character it has open, the character as last written, its last `seq`
and hash, and the file's length as it left it.

1. The patch from the last character to the new one. Empty: nothing more, the file is not opened.
2. The record (next `seq`, the time, cause, detail, `by` if it is this run's first, the new
   character's hash, the patch), made into its line, parsed back and applied to the last
   character: it must give the new character and its hash, or nothing is written.
3. The file opened for writing (never in append mode); its length must be the one the writer left
   (else something else changed it - a sync client, a hand edit, a second game - and the writer
   writes that character no more); a torn tail is cut off; the line and its LF written in one
   call at that end; flushed to disk (FlushFileBuffers, fsync).

A new log, and a compacted one, is written whole: to `<id>.jsonl.tmp`, flushed, read back and
replayed to the expected hash, then renamed over the file. Nothing else rewrites a log.

## In the game

`Storage.CharacterFiles` is the only code that reads or writes a character for play
(`Character.Load`, `Character.Save`), on this library:

- **Creation** writes the first line, cause `created`; the file is named by the id drawn then.
- **Every save** says why: `Character.Save(savesDir, cause, detail)`, `Party.SaveAll` and
  `TrySaveAll` take a cause, which must be one of `SaveCause.All`, the phrases the owner approved
  (docs/design/SAVES-0.2.md 4.5): `fight won`, `monster killed`, `chest opened`, `chest teleport`,
  `item used`, `spell cast`, `stairs`, `chute`, `teleported`, `died`, `entered area`, `area
  reloaded`, `waited`, `command`, `equipped`, `items moved`, `body picked up`, `body dropped`,
  `companion let go`, `companion named`, `joined party`, `gave`, `party changed`, `party options`,
  `exit to main menu`, `entered dungeon`, `arrival in town`, `level up`, `store`, `morgue`, `raised`,
  `body delivered`, `rescued`, `exchange`, `guild`, `raised by`, `created`, `converted from 0.1`,
  `imported from the original`, `edited in Save Tool` (the game editor's, named before the tool was
  renamed; History shows it as "edited in Game Editor"), `compacted`. A save with none, or another,
  throws. The detail tells saves of one cause apart: the item, the spell, who raised them, the
  service ("Bank", "Seer", "Confinement"), "by a mod", "Exit Mordor" for a session's end. A save of
  the whole party gives every member the same cause and detail, and appends only to the logs that
  changed.
- **The log stays open** for the run: a character read from it carries it, and its saves append to
  it. A log the game had open that something else changed since (its length is not the one the game
  left) is not written again that run; nor is one the game let go of (the world's files replaced by
  a restore or an import, the character deleted).
- **A torn tail** found at a load goes to `recovery/damaged/<id>-<stamp>.tail`, is said in crash.log
  and the save journal (`TORN`, and on the `LOAD` line), and the next save cuts it off.
- **A corrupted log** is not loaded or written: crash.log, the journal (`HELD-BACK`) and a box at the
  main menu say so, and the menus leave the character out. So is a character whose stored name the
  name rules would not store as it is, and two whose names are the same ignoring case (crash.log and
  the journal say so). Their names stay taken for a new character. The game does not start at all
  while `characters/` holds one of them, or a 0.1 character's file: the title names them in one box,
  for the game editor (docs/GAME_FILES.md, "Saves"). A torn tail does not stop it.
- **The save journal** writes no line for a character's save; its `LOAD` and `UNLOAD` lines carry the
  log's id, `seq` and hash, and a load is judged against what the journal last knew of the log.

What the game writes is the character's JSON as `System.Text.Json` makes it, without `Id` and
`Format` (the first line's own members) and without null members: the pack and the Bank at their
forty slots each, an empty one `null`; `ItemsSeen` in order; the body carried by its id
(`CarryingCharacterId`), never its name.

## Compaction

A log of more than one line is rewritten as one first line: the whole character, the last `seq` and
`hash`, cause `compacted`, and `history` naming the backup that holds the records before it. The
game does it after each daily backup and at a 1 MB safety cap (`Storage.WorldBackups`,
[GAME_FILES.md](GAME_FILES.md), "Backups"), and only to a log whose bytes are still exactly the ones
in that backup, which was read back and checked first: no record is compacted away that a checked
backup does not hold.

## Sizes

Measured by `selfcheck` on a made-up session like the owner's 6 hours (SAVES-0.2.md 4.8: 1,670
character saves for a party of four), each character of a played size (17 things in the pack, 295
monsters seen, four levels explored with 120 to 600 squares, three guilds, two companions), the
kinds of save in made-up shares:

| Save | Share | A record |
|---|---|---|
| a step | 50% | 141 B |
| a step onto a new square | 10% | 1,434 B: `Explored` is a list per level, written whole |
| a wait | 8% | 148 B |
| a fight won | 16% | 569 B (the guilds' experience whole) |
| a pack change | 10% | 1,306 B (the pack whole) |
| a bank change | 3% | 1,893 B (the bank whole) |
| a window moved | 1% | 1,462 B (the 20 windows whole) |
| nothing changed | 2% | none |

The first line is about 15 KB. The session comes to 526 B a record on average and 918 KB for the
party in all, 214 KB a character besides its first line; zipped (as in a backup) 10% of that. A
log replays at about 13,000 records a second.

**In the game.** The scripted playthrough (`Mordor.UiCheck --playthrough`: two characters made,
a guild joined, gear bought and put on, two fights, two levels made, a spell put in a buffer, out
to the main menu) prints its two logs' sizes. On the invented fixture game they come to about 13
and 15 KB: a first line of 2.9 KB (a new character, its pack and Bank mostly empty), then 22 and 26
records of about 480 B on average - an arrival in town or a party change about 150 B, a step into a
new area 500 to 800 B (its `Explored` list), an item equipped or a level made up to 1.1 KB (the
pack whole), a guild joined 1.8 KB (the guilds and the spells known).
