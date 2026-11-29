# The 0.2 binary world files

From 0.2 the world's shared files - everything in the saves folder but the characters and the
format marker - are small binary files in `world/`, all in one container format. This page says
exactly what is in them, enough to write a reader from it. The code is
`src/Mordor.Core/Storage/Binary/`; the checks are `selfcheck`'s "0.2 binary world files" section,
and its "character ids" section for the roster, the parties and the guildmasters.

**Status: written by the game from 0.2** (step 6a of the 0.2 saves work): every world file in `world/` is
this container, read and written through `Storage.WorldFiles` - a damaged one set aside and never written over
([GAME_FILES.md](GAME_FILES.md), "What is in it"). The format marker, `saves-format.json`, stays JSON and is not
described here. The character files are JSON too, one append-only log each: [CHARACTER_LOG.md](CHARACTER_LOG.md).

## The container

Every file is one container. All numbers are little-endian.

| Offset | Size | Field |
|---|---|---|
| 0 | 4 | magic: `4F 44 4A 1A`, "ODJ" and 0x1A (0x1A stops a text viewer, as in PNG's header) |
| 4 | 2 | kind (the table below) |
| 6 | 2 | kind version: the layout of this kind, from 1 |
| 8 | 4 | payload length in bytes |
| 12 | 8 | checksum: the first 8 bytes of the SHA-256 of the payload |
| 20 | ... | payload: sections, back to back, to the end of the file |

Each section is

| Size | Field |
|---|---|
| 2 | section id, from 1 |
| 2 | section version, from 1 |
| varint | body length in bytes |
| ... | body |

Sections are in ascending id order, each at most once. A section whose body would be empty of
content (no records, no keys) is left out; which sections are always there is said per kind.

### Reading

A reader checks, in this order:

1. **Damaged**, nothing read: fewer than 4 bytes or fewer than 20 (*Truncated*); the magic wrong
   (*BadMagic*); fewer bytes after the header than its length (*Truncated*) or more
   (*TrailingBytes*); the checksum wrong (*BadChecksum*).
2. The sections cut apart. A section header or body that runs past the payload, a section id not
   above the one before it (out of order, or twice), or a section version of 0 is *Malformed*.
3. Another kind than the one expected is *WrongKind* (a file in the wrong place). A kind version of
   0 is *Malformed*.
4. **Too new**, refused whole: a kind version above the newest the reader knows, a section id it
   does not know for that kind, or a known section at a version above its own. Never read with a
   part dropped; the game refuses the folder as `SaveFormat.TooNew` refuses a newer marker.
5. Each section's body read by the kind's layout. A body that does not parse is *Malformed*: a
   value past the body's end, a varint longer than its shortest form or than 64 bits, a number past
   its field's width, invalid UTF-8, the unused bits of a bit set not 0, keys or records out of
   order or twice, bytes left at the end of a body, a value written that the layout says is never
   written (a 0 under a presence bit), a section the kind always has missing. With the checksum
   right, only a writer's fault gives this.

The checksum covers the payload, not the header: a flipped byte in the kind version reads as
*too new* (or *Malformed*, for 0) rather than *damaged*; it is refused either way.

### Writing

The same state always gives the same bytes. Keys are written sorted (the order is said per kind),
values in their one shortest form, and nothing depends on the order things were put into the
dictionaries in memory. Writing what was read gives the bytes that were read. A value that would
not read back the same - a string with a lone surrogate, a Gold with a fifth decimal place - is
refused at writing, never written changed.

## Values

| Name | Encoding |
|---|---|
| u16 | 2 bytes, little-endian |
| varint | unsigned LEB128: 7 bits a byte, low bits first, the top bit set on every byte but the last. 0 is `00`, 127 `7F`, 128 `80 01`, 300 `AC 02`. At most 10 bytes; always the shortest form |
| zz | a signed number, zig-zag then varint: 0, -1, 1, -2, 2 ... are 0, 1, 2, 3, 4 ...; `(n << 1) ^ (n >> 63)` |
| count | a varint that is a number of things or bytes |
| string | count of bytes, then that many bytes of UTF-8 (no BOM, no terminator) |
| currency | VB's Currency as its exact int64 ten-thousandths, zz: 1 is 10,000, written `A0 9C 01` |
| double | the 8 bytes of the IEEE 754 double, little-endian, bit for bit (NaN payloads and -0 kept) |
| bit set of N | ceil(N / 8) bytes; index i is bit i % 8 (1 = low bit) of byte i / 8; the unused high bits of the last byte are 0 |
| id | a character id as its 60 bits in 8 bytes, little-endian; the top four bits are 0 (below) |

**Character ids.** A character's id is 12 characters of lower-case Crockford base32,
`0123456789abcdefghjkmnpqrstvwxyz` (no `i l o u`), each worth its place in that alphabet, the
first character the top five of the 60 bits: `000000000001` is 1, `000000000010` is 32,
`zzzzzzzzzzzz` is 2^60 - 1. The alphabet is in ASCII order, so ids sort as their numbers do. An id
is drawn at random when a character is made or converted and never changes; a rename keeps it.
In the files it is written as the number: `k7m2q9x4h1za` is 8 bytes, not 12 characters.

## The kinds

| Kind | File | Holds (0.1 file) | Kind version |
|---|---|---|---|
| 1 | `world/roster.bin` | the record order, by character id (`roster.json`) | 1 |
| 2 | `world/parties.bin` | remembered parties, by leader id (`party-<leader>.json`) | 1 |
| 3 | `world/world.bin` | the deepest level reached (`dungeon.json`) | 1 |
| 4 | `world/automap/NN.bin` | one level of the automap (`automap.json`) | 1 |
| 5 | `world/dungeon/NN.bin` | one level's rooms and tally (`dungeon-NN.json`) | 1 |
| 6 | `world/library.bin` | the Library (`library.json`) | 1 |
| 7 | `world/records.bin` | the Hall of Records (`records.json`) | 1 |
| 8 | `world/store.bin` | the store's shelves (`store.json`) | 1 |
| 9 | `world/confinement.bin` | the pens (`confinement.json`) | 1 |
| 10 | `world/guildmasters.bin` | the guildmasters, by character id (`guildmasters.json`) | 1 |
| 11 | `world/guildlog.bin` | the guild log (`MDATA9.MDR`) | 1 |

`NN` is the level, two digits, from 01. The level is the file's name and is not in its payload.

Every section below is at version 1. The 0.1 files' string keys (`"level:index"`,
`"itemId:alignment"`, `"mr:index"`) are taken apart only when they are in the one form the game
builds and looks up - decimal, invariant culture, no leading zero or plus sign, `-0` not - so that
putting the numbers back gives the same key.

### 1: roster

| Section | Body | |
|---|---|---|
| 1 | count n (at least 1) of slots; a bit set of n, a slot's bit set when it holds a character; then for each held slot, in slot order, its id | when there is any slot |

The slots are the roster's own order, not sorted. A blank slot is a deleted character's record,
kept so that the original's record numbers survive: slot s (from 0) is MDATA4 record s + 3. One
character holds one slot at most; an id twice is malformed.

### 2: parties

| Section | Body | |
|---|---|---|
| 1 | count n, then n parties in ascending leader id order: the leader's id, count m (0 to 3) of the other members, and their m ids in the party's order | when there is any party |

The members are the party besides its leader, in the order the autoload takes them back; the
leader is never among them and no member is there twice. Keyed by the leader's id, a remembered
party goes with its leader: a new character given a deleted leader's name does not inherit it.

### 3: world

| Section | Body | |
|---|---|---|
| 1 | zz: the deepest level anyone has reached | always |

### 4: automap level

| Section | Body | |
|---|---|---|
| 1 | count width, count height | always |
| 2 | Explored: a bit set of width x height; square (x, y) is index `y * width + x` | when the map has an entry for the level, even an empty one |
| 3 | Seen: count n, then n pairs (count index delta, varint flag word) in ascending index order. The first delta is from 0 (the index itself), every later one at least 1. The word is the 64-bit flag word as unsigned (bit 63 set is a large varint, not a negative). A word of 0 is written: the key exists | when the level has any |
| 4 | Noticed: count n, then n pairs (count index delta, varint bit mask) as Seen. The 0.1 list of bit numbers is the mask of them (bits 0 to 63); its order and any repeat go, and it reads back ascending. An empty list is mask 0 | when the level has any |

Every index is below width x height.

### 5: dungeon level

| Section | Body | |
|---|---|---|
| 1 | zz: the level's respawn tally (a level with none has its seed value; 0 is a tally) | when the level has one |
| 2 | count n, then n rooms in ascending area id order | when the level has any room |

A room:

1. zz area id
2. varint presence mask: bit 0 TreasureClass, 1 Lead, 2 Gold, 3 ChestTrap, 4 ChestLock, 5 foes.
   Bits 6 and up are 0.
3. for each of bits 0 to 4 that is set, in that order: the field, zz (Gold as currency). A field
   is present exactly when it is not 0.
4. with bit 5: count of Foes() records (at least 1), then each record. The records are written up
   to the last one that is not all zero; a room read back has at least four, the rest zeroed.

A Foes() record:

1. u16 presence mask: bit 0 Ref, 1 KnownAs, 2 GroupCount, 3 Att, 4 Def, 5 Hits, 6 MaxHits,
   7 Alignment, 8 IdLevel, 9 Engaged, 10 JoinOffer, 11 Stamp. Bits 12 to 15 are 0.
2. each present int field in bit order, zz; then, with bit 11, Stamp as a double.

An int is present when it is not 0; Stamp when its 8 bytes are not all 0, so `-0` and every NaN
are kept. A record is "all zero" when its mask would be 0.

### 6: library

| Section | Body | |
|---|---|---|
| 1 | strings: count n, then n strings in ascending ordinal (UTF-16 code unit) order, no two the same: every finder name, location and odd key used below | when there is any |
| 2 | records: count n, then n records | when there is any |

A record:

1. varint key form: 0 `"mr:<n>"` (a creature by table index), 1 `"i:<n>"` (an item by Id),
   2 `"m:<n>"` (a creature by monster Id, written before 2026-10-18), 3 any other key
2. forms 0 to 2: zz n. Form 3: count, the index of the key in the strings
3. zz Id, zz Known, zz NSeen, count Name (string index), zz MonId, zz LastSeen,
   count Location (string index), zz NDeaths

Records are in (form, n) order, form 3 by its string's index. Id, Known, MonId and NDeaths are
16-bit, LastSeen 32-bit, NSeen 64-bit. A null record in a 0.1 file is no record; a null name or
location is `""`.

### 7: records

| Section | Body | |
|---|---|---|
| 1 | count n, then n records in ascending kind order: zz kind (0 Strength to 11 Thieving), currency value, string holder, zz day (VB's day serial; 0 is "the original record holder") | when there is any |

The holder stays a name, as history: it keeps a deleted character's name.

### 8: store

| Section | Body | |
|---|---|---|
| 1 | shelves: count n, then n triples (zz item id, zz alignment, zz count) in (id, alignment) order | when there is any |
| 2 | other keys: count n, then n pairs (string key, zz count) in ordinal order: any shelf key not in the `"itemId:alignment"` form, which the game never looks up, kept | when there is any |

### 9: confinement

| Section | Body | |
|---|---|---|
| 1 | KeyedBy: varint 0 (none: a file still keyed by monster Id), or 1 and a string (`"Ref"` today) | always |
| 2 | pens: count n, then n triples (zz table index, zz alignment, zz count) in (index, alignment) order | when there is any |
| 3 | other keys, as the store's section 2 | when there is any |

The 0.1 file's `Entries` array - a computed property written as empty objects - is not kept.

### 10: guildmasters

| Section | Body | |
|---|---|---|
| 1 | count n, then n holders in ascending guild index order: zz guild index, varint flags (bit 0: the holder is a character, and its id follows; bits 1 and up are 0), the id when bit 0 is set, string name, zz level | when any guild is held |

Who holds a guild is the id. The twelve masters a new game seeds (Crashland, Garth SliceMonger
and the rest) have none - they are nobody - and neither has a deleted master kept as a name. The
name is for display: a character named after a master is not that master.

### 11: guild log

| Section | Body | |
|---|---|---|
| 1 | count n, then n entries oldest first, in the log's own order: zz guild, zz day (VB's day serial), string text | when the log has any entry |

### Three files, byte by byte

`world.bin` with the deepest level 12:

```
4F 44 4A 1A                 magic
03 00                       kind 3, world
01 00                       kind version 1
06 00 00 00                 payload: 6 bytes
B8 77 AD 1E DB 39 56 BB     SHA-256 of the payload, first 8 bytes
01 00  01 00  01            section 1, version 1, 1 byte
18                          zz 12 = 24
```

`store.bin` with three of item 12 at alignment 1 and one of item 300 unaligned:

```
4F 44 4A 1A  08 00  01 00  0D 00 00 00  AE A9 EE 48 D4 9B 46 22
01 00  01 00  08            section 1, version 1, 8 bytes
02                          2 shelves
18 02 06                    item 12, alignment 1, count 3
D8 04 00 02                 item 300, alignment 0, count 1
```

`roster.bin` with `000000000001` in slot 0, slot 1 blank, and `zzzzzzzzzzzz` in slot 2:

```
4F 44 4A 1A  01 00  01 00  17 00 00 00  6E F7 0D 69 B7 8C 21 F7
01 00  01 00  12            section 1, version 1, 18 bytes
03                          3 slots
05                          bit set: slots 0 and 2 held
01 00 00 00 00 00 00 00     slot 0: id 1
FF FF FF FF FF FF FF 0F     slot 2: id 2^60 - 1
```

`selfcheck` pins the exact bytes of a small state of every kind; a change to any layout fails there
until it comes with a new kind or section version.

## Changing a layout

A layout never changes under its version. To change one part of a file, raise that section's
version (or add a section with a new id) and keep reading the old version: the reader migrates it.
To change the file as a whole, raise the kind version. An older game refuses the new file as too
new, which refuses the folder; it never reads it with a part missing.

## Sizes

Measured by `selfcheck` on a made-up world of a played folder's size (8,546 explored squares, 7,712
Seen and 1,067 Noticed entries over 12 levels; 1,692 rooms with 2,787 Foes() records; 509 Library
records), each 0.1 file written by the 0.1 code:

| Kind | 0.1 | 0.2 binary |
|---|---|---|
| automap | 284,278 B, one file | 26,431 B over 12 files, largest 2,743 B |
| dungeon | 467,438 B over 12 files, largest 41,419 B | 85,885 B, largest 7,613 B |
| world | 32 B | 26 B |
| library | 103,271 B | 7,617 B |
| records | 1,063 B | 204 B |
| store | 5,085 B | 1,207 B |
| confinement | 372 B | 78 B |
| guild log | 24,836 B | 21,231 B (mostly the text) |
| in all | 886,375 B | 142,679 B, 16% |

Nothing is compressed: the files are small, compression would hide their structure from the tool's
inspector, and the backups and the cloud zip them anyway.
