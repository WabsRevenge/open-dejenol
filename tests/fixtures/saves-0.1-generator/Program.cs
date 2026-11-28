// Makes a 0.1 saves folder with the 0.1.x code itself (this project is built inside a worktree at
// the tag: it references that tag's Mordor.Core and Mordor.Modding), against the invented game that
// main's FixtureGame writes, and zips it. Run once per tag; the zips are committed and never made
// again. Every name and number is invented here.
//
//   FixtureGen <fixture game folder> <empty output folder> <0.1.8|0.1.7> <zip to write>
//
// 0.1.8: the full folder, with the hand-made hard cases added after the game's own writes.
// 0.1.7: a smaller world with the single dungeon.json and the three mods' files in their own shapes.
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Mordor.Core;
using Mordor.Modding;

if (args.Length != 4) { Console.Error.WriteLine("FixtureGen <game> <out> <version> <zip>"); return 2; }
string game = Path.GetFullPath(args[0]), outDir = Path.GetFullPath(args[1]), version = args[2], zipPath = Path.GetFullPath(args[3]);
bool full = version == "0.1.8";
if (!File.Exists(Path.Combine(game, "OPENDEJENOL.FIXTURE"))) throw new Exception("not the fixture game: " + game);
if (Directory.Exists(outDir) && Directory.EnumerateFileSystemEntries(outDir).Any()) throw new Exception("output not empty: " + outDir);
string saves = Path.Combine(outDir, "saves");
string twins = Path.Combine(outDir, "twins");
Directory.CreateDirectory(saves);
Directory.CreateDirectory(twins);
// every write of the game's own code goes to this folder, never a real one
Environment.SetEnvironmentVariable(Saves.EnvDir, saves);
if (Path.GetFullPath(Saves.DirFor(game)) != saves) throw new Exception("the saves folder is not the scratch one");

Mdata1.LoadFrom(game); RaceData.LoadFrom(game); GuildData.LoadFrom(game);
var items = MdrLoader.LoadItems(Path.Combine(game, "MDATA3.MDR"));
var monsters = MdrLoader.LoadMonsters(Path.Combine(game, "MDATA5.MDR"));
Item ItemNamed(string n) => items.First(i => i.Name == n);
Monster MonsterNamed(string n) => monsters.First(m => m.Name == n);
var now = DateTime.Now;
const int W = 30;

var names = new List<string>();
string FileOf(string name) => Path.Combine(saves, Character.SafeFileName(name) + ".json");
Character Make(string name, string race, Alignment align, Sex sex, int[] stats, params (string Guild, int Level, long Exp)[] guilds)
{
    var c = Character.Create(name, RaceData.ByName(race), align, sex, stats);
    foreach (var (g, level, exp) in guilds)
    {
        var m = c.Guilds.FirstOrDefault(x => x.Guild == g);
        if (m == null) { m = new GuildMembership { Guild = g }; c.Guilds.Add(m); }
        m.Level = level; m.Experience = exp;
    }
    if (guilds.Length > 0) c.SetActiveGuild(guilds[0].Guild);
    c.MaxHits = 15 + 6 * c.Guilds.Sum(x => x.Level - 1);
    c.CurHits = c.MaxHits;
    c.RecalcSpellPoints(refill: true);
    c.RecalcSwings();
    return c;
}
void SaveNew(Character c, string? path = null)
{
    c.Save(path ?? FileOf(c.Name));
    if (path != null) return;
    Roster.Added(saves, c.Name, names);
    names.Add(c.Name);
}
void Give(Character c, string item, bool equip = false, short charges = 0) =>
    c.PutInPack(new InventorySlot { ItemId = ItemNamed(item).Id, Known = IdLevel.All, Identified = true, Equipped = equip, Charges = charges });

// the mods that were running, as the save's Mods tag has them
Saves.ModTag = () => new List<string> { "QoL@1.13.0", "Kaizen@1.3.0", "DpsMeter@1.1.0", "Cartographer@1.1.0" };

// ---- the characters: a party of three in the dungeon carrying a fourth's body, one in town, one deleted
var aldric = Make("Aldric", "Plainfolk", Alignment.Good, Sex.Male, new[] { 15, 11, 12, 16, 10, 14 }, ("Nomad", 12, 41200));
Give(aldric, "Test Sword", equip: true); Give(aldric, "Test Cap", equip: true); Give(aldric, "Test Tonic", charges: 3);
aldric.GoldOnHand = 23456; aldric.GoldInBank = 120000;
aldric.DungeonLevel = 2; aldric.X = 7; aldric.Y = 11; aldric.Facing = 2; aldric.Area = 4;
aldric.Kills = 87; aldric.PlaySeconds = 18234.5;
aldric.CarryingCharacter = "Dara";

var brenna = Make("Brenna", "Tallkin", Alignment.Neutral, Sex.Female, new[] { 21, 8, 9, 19, 9, 13 }, ("Brawler", 60, 9_800_000), ("Nomad", 5, 3000));
Give(brenna, "Test Mace", equip: true); Give(brenna, "Test Hauberk", equip: true); Give(brenna, "Test Buckler", equip: true);
brenna.GoldOnHand = 5000; brenna.DungeonLevel = 2; brenna.X = 7; brenna.Y = 11; brenna.Facing = 2; brenna.Area = 4;
brenna.Kills = 1204; brenna.PlaySeconds = 210000;

var cyrus = Make("Cyrus", "Stoutling", Alignment.Neutral, Sex.Male, new[] { 9, 17, 16, 10, 12, 15 }, ("Chanter", 8, 22000));
Give(cyrus, "Test Dagger", equip: true); Give(cyrus, "Test Ring");
cyrus.DungeonLevel = 2; cyrus.X = 7; cyrus.Y = 11; cyrus.Facing = 2; cyrus.Area = 4;

var dara = Make("Dara", "Plainfolk", Alignment.Good, Sex.Female, new[] { 12, 14, 15, 11, 13, 12 }, ("Chanter", 6, 9000));
dara.IsDead = true; dara.CurHits = 0; dara.Deaths = 1; dara.CauseOfDeath = 1;
dara.DungeonLevel = 2; dara.X = 7; dara.Y = 11; dara.Area = 4;

var elowen = Make("Elowen", "Tallkin", Alignment.Evil, Sex.Female, new[] { 16, 12, 10, 15, 11, 16 }, ("Nomad", 3, 1500));
Give(elowen, "Test Boots", equip: true);

foreach (var c in new[] { aldric, brenna, cyrus, dara, elowen }) SaveNew(c);

// a character made, given a remembered party, and deleted: a blank roster record and a party file left behind
var gone = Make("Gone", "Stoutling", Alignment.Neutral, Sex.Male, new[] { 10, 10, 10, 10, 10, 10 });
SaveNew(gone);
new Party(gone, elowen).SaveParty(saves, remember: true);
new Party(aldric, brenna, cyrus).SaveParty(saves, remember: true);

// ---- the shared world
var map = SharedMap.Load(saves);
map.Merge(1, Enumerable.Range(0, 12).SelectMany(x => new[] { (x, 0), (x, 1) }), W);
map.Merge(2, Enumerable.Range(3, 6).Select(x => (x, 11)), W);
map.Record(1, 3, 1, W, 2); map.Record(1, 4, 1, W, 5); map.Record(2, 7, 11, W, 1);
map.Note(1, 4, 1, W, 5); map.Note(2, 7, 11, W, 1); map.Note(2, 7, 11, W, 3);
map.Save(saves);

var dungeon = DungeonState.Load(saves);
var standing = new RoomRecord { TreasureClass = 2, Lead = 1, Gold = 340, ChestTrap = 3, ChestLock = 2 };
standing.Foes[0] = new FoeSlot { Ref = 2, KnownAs = 2, GroupCount = 3, Att = 15, Def = 12, Hits = 35, MaxHits = 35, Alignment = 2, IdLevel = 1, Stamp = 41234.5 };
standing.Foes[1] = new FoeSlot { Ref = 4, KnownAs = 4, GroupCount = 1, Att = 2, Def = 8, Hits = 15, MaxHits = 15, Alignment = 1, Stamp = 41234.5 };
dungeon.StoreRoom(1, 3, standing);
dungeon.MarkCleared(1, 5, now.Date.AddHours(10).AddMinutes(7), headerAreas: 20);
dungeon.MarkCleared(2, 4, now.Date.AddHours(11).AddSeconds(13), headerAreas: 18);
if (full)
{
    var lair = new RoomRecord { Lead = 0, Gold = 12 };
    lair.Foes[0] = new FoeSlot { Ref = 9, KnownAs = 9, GroupCount = 2, Att = 18, Def = 18, Hits = 40, MaxHits = 40, Alignment = 3, Stamp = 50000.25 };
    dungeon.StoreRoom(3, 2, lair);
    dungeon.NoteDepth(3);
}
else dungeon.NoteDepth(2);
dungeon.Save(saves);

var library = Librarian.Store.Load(saves, monsters);
Librarian.FileItem(library, aldric, ItemNamed("Test Sword").Id, IdLevel.All);
Librarian.FileItem(library, cyrus, ItemNamed("Test Ring").Id, IdLevel.Mostly);
Librarian.FileCompanion(library, brenna, MonsterNamed("Fixture Bandit"), 2, "level 1");
Librarian.FileCompanion(library, aldric, MonsterNamed("Fixture Rat"), 1, "level 2");
library.Save(saves);

var hall = HallRecords.Load(saves);
hall.CheckAndLog(HallRecords.Kind.Strength, brenna, 21, saves);
hall.CheckAndLog(HallRecords.Kind.MostExperience, brenna, 9_803_000, saves);
hall.Save(saves);

var store = StoreStock.Load(saves, items);
store.Add(ItemNamed("Test Mace").Id, ItemAlignment.Neutral);
store.Save(saves);

var pens = Confinement.Load(saves, monsters);
pens.Save(saves);

var masters = Guildmasters.LoadSeeded(saves);   // the original's masters, each logged as appointed
var (qualified, changed) = Guildmasters.Claim(masters, GuildData.IndexOf("Brawler"), brenna);
if (!qualified || !changed) throw new Exception("Brenna did not take the Brawlers");
masters.Save(saves);
GuildLog.Append(saves, GuildData.IndexOf("Brawler"), GuildLog.Wrote.BecameGuildmaster(brenna.Name));
GuildLog.Append(saves, GuildData.IndexOf("Nomad"), GuildLog.Wrote.JoinedGuild(aldric.Name));
GuildLog.Append(saves, GuildData.IndexOf("Chanter"), GuildLog.Wrote.DiedOnLevel(dara.Name, 2));
GuildLog.Append(saves, GuildData.IndexOf("Nomad"), GuildLog.Wrote.FirstToLevel(aldric.Name, 2));

SaveFormat.Stamp(saves, version);

// settings.ini: the Options window's keys, Loading Information, and the mods' switches
new GameOptions().Save(game);
PortSettings.Write(saves, "NotFirstTime", "True");
PortSettings.Write(saves, "Character", aldric.Name);
var modSettings = new ModSettingsStore(PortSettings.PathFor(saves));
foreach (string mod in new[] { "QoL", "Kaizen", "DpsMeter", "Cartographer" }) modSettings.SetEnabled(mod, true);
modSettings.Write("Kaizen", "HealBeforeTown", "True");

// the mods' own files, in their own shapes (MapNotes, DpsTally, BuffLists)
var indented = new JsonSerializerOptions { WriteIndented = true };
File.WriteAllText(Path.Combine(saves, "cartographer.json"), JsonSerializer.Serialize(new
{
    Version = 1,
    Colours = new object[] { new { Level = 1, X = 4, Y = 2, Colour = "Blue" }, new { Level = 2, X = 8, Y = 12, Colour = "Red" } },
    Waypoints = new object[] { new { Level = 1, X = 1, Y = 1, ToLevel = 2, ToX = 4, ToY = 12 } },
}, indented));
File.WriteAllText(Path.Combine(saves, "dpsmeter.json"), JsonSerializer.Serialize(new
{
    Version = 1,
    Characters = new Dictionary<string, object>
    {
        ["Aldric"] = new { Physical = 15200, Magical = 0, Companion = 0, Kills = 87, XpDamage = 41000, XpChests = 200 },
        ["Brenna"] = new { Physical = 980400, Magical = 0, Companion = 0, Kills = 1204, XpDamage = 9_700_000, XpChests = 0 },
        ["Cyrus"] = new { Physical = 300, Magical = 8800, Companion = 0, Kills = 40, XpDamage = 21000, XpChests = 1000 },
    },
}, indented));
if (!full)
    File.WriteAllText(Path.Combine(saves, "kaizen.json"), JsonSerializer.Serialize(new
    {
        Version = 1,
        Characters = new Dictionary<string, object>
        {
            ["Cyrus"] = new object[] { new { Kind = "Spell", Name = "Fixture Ward", Target = "Aldric" }, new { Kind = "Item", Name = "Test Tonic", Target = "" } },
        },
    }, indented));

// mods.log, in ModStartup's form (written by the app at a start, which this does not run)
File.WriteAllText(Path.Combine(saves, "mods.log"), string.Concat(new[]
{
    "found 4 mods: Cartographer 1.1.0, DpsMeter 1.1.0, Kaizen 1.3.0, QoL 1.13.0",
    "loaded Cartographer 1.1.0", "loaded DpsMeter 1.1.0", "loaded Kaizen 1.3.0", "loaded QoL 1.13.0",
}.Select(l => $"{now:yyyy-MM-dd HH:mm:ss}  {l}{Environment.NewLine}")));

if (full)
{
    // the import's backup of the folder as it then was (SaveImport.Backup), before the hard cases
    if (Mordor.Core.Import.SaveImport.Backup(saves, now.AddMinutes(-30)) == null) throw new Exception("no import backup");

    // the hard cases a real folder can hold, saved by this version's own Character.Save
    SaveNew(Make("Who?", "Plainfolk", Alignment.Neutral, Sex.Male, new[] { 10, 10, 10, 10, 10, 10 }));         // Who.json
    SaveNew(Make("Sa\"ra", "Tallkin", Alignment.Good, Sex.Female, new[] { 12, 10, 10, 12, 10, 10 }));         // a " pasted in: Sara.json
    SaveNew(Make("Ze​ro", "Stoutling", Alignment.Neutral, Sex.Male, new[] { 9, 12, 12, 9, 12, 12 }));    // a zero-width space
    SaveNew(Make("Fam\U0001F468‍\U0001F469‍\U0001F467", "Plainfolk", Alignment.Good, Sex.Female, new[] { 11, 11, 11, 11, 11, 11 }));   // a ZWJ emoji
    SaveNew(Make("Crashland", "Tallkin", Alignment.Neutral, Sex.Male, new[] { 14, 9, 9, 14, 9, 11 }));        // named after the seeded Nomad master
    SaveNew(Make("Abcdefghijklmnopqrstuvwxyzabcde", "Plainfolk", Alignment.Neutral, Sex.Male, new[] { 10, 10, 10, 10, 10, 10 }));   // 31 characters
    SaveNew(Make("kaizen", "Stoutling", Alignment.Evil, Sex.Female, new[] { 8, 15, 14, 9, 13, 16 }, ("Chanter", 2, 900)));   // kaizen.json: the mod's file
    SaveNew(Make("Bob", "Plainfolk", Alignment.Good, Sex.Male, new[] { 13, 10, 10, 13, 10, 10 }));
    SaveNew(Make("Broken", "Plainfolk", Alignment.Neutral, Sex.Male, new[] { 10, 10, 10, 10, 10, 10 }));
    // bob beside Bob: a folder on Windows cannot hold both, so it is saved apart and goes into the zip
    Make("bob", "Tallkin", Alignment.Evil, Sex.Male, new[] { 15, 8, 8, 15, 8, 10 }).Save(Path.Combine(twins, "bob.json"));
    names.Add("bob");
    Roster.Added(saves, "bob", names.Where(n => n != "bob"));

    // the menu's list, as the game makes it: last-good copies of every character that reads
    var listed = Roster.Saved(saves);
    if (listed.Count < 12) throw new Exception("Roster.Saved found " + listed.Count);

    // then the deleted character goes (Delete Character: the file, its record blanked; its party file and last-good copy stay)
    File.Delete(FileOf(gone.Name));
    Roster.Removed(saves, gone.Name, names);

    // a character file damaged after its last good copy was taken: cut short, as a torn write leaves it
    string broken = FileOf("Broken");
    string text = File.ReadAllText(broken);
    File.WriteAllText(broken, text[..(text.Length / 2)]);
    // SafeFile's temp left by a write that never finished (automap.json.tmp)
    string map1 = Path.Combine(saves, "automap.json");
    File.WriteAllText(map1 + ".tmp", File.ReadAllText(map1)[..200]);
    // the player's own: a note, a third-party mod's file, a folder of their own backups
    File.WriteAllText(Path.Combine(saves, "notes.txt"), "Level 2: the bandits at 7,11 hit hard. Bring Brenna.\n");
    File.WriteAllText(Path.Combine(saves, "thirdparty.json"), "{\"Version\":3,\"Marks\":[1,2,3]}");
    Directory.CreateDirectory(Path.Combine(saves, "BACKUP-OLD"));
    File.Copy(FileOf("Aldric"), Path.Combine(saves, "BACKUP-OLD", "Aldric.json"));
}
else
{
    var listed = Roster.Saved(saves);   // last-good copies, as the menu's list makes them
    File.Delete(FileOf(gone.Name));
    Roster.Removed(saves, gone.Name, names);
}

// ---- the zip: every file as it lies, relative paths with forward slashes, plus the twin
if (File.Exists(zipPath)) throw new Exception("zip exists: " + zipPath);
var entries = Directory.GetFiles(saves, "*", SearchOption.AllDirectories)
    .Select(f => (Name: Path.GetRelativePath(saves, f).Replace('\\', '/'), Path: f))
    .Concat(Directory.GetFiles(twins).Select(f => (Name: Path.GetFileName(f), Path: f)))
    .OrderBy(e => e.Name, StringComparer.Ordinal).ToList();
using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
    foreach (var (name, path) in entries)
    {
        var e = zip.CreateEntry(name, CompressionLevel.Optimal);
        e.LastWriteTime = File.GetLastWriteTime(path);
        using var to = e.Open();
        using var from = File.OpenRead(path);
        from.CopyTo(to);
    }
foreach (var (name, _) in entries) Console.WriteLine(name);
Console.WriteLine($"{entries.Count} entries -> {zipPath}");
return 0;
