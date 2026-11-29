using System.Text.Json;
using Mordor.Core;
using Mordor.Core.Storage.Binary;
using Mordor.Core.Storage.Log;

namespace SaveToolCheck;

/// <summary>
/// A 0.2 world for the editor's checks, made in a scratch folder by the game's own writers: characters
/// made by <see cref="Character.Create"/> and saved as the game serializes them into logs
/// (<see cref="CharacterLog"/>), and every world file through its codec. Of the FixtureGame's races,
/// guilds, items and monsters (invented names and numbers), which must be loaded first.
/// <list type="bullet">
/// <item>Mira (Plainfolk, Neutral): Nomad 3, master of the Nomads by id, the leader of a party with
/// Tobin; a worn Test Dagger in slot 1, a Test Tonic in slot 2, a Test Cap in the bank; on level 1 at the
/// entrance; poisoned (2) and paralysed (3); a Fixture Goblin companion;</item>
/// <item>Tobin (Tallkin, Good): a Nomad in town;</item>
/// <item>Pell (Stoutling): a character with nothing in particular;</item>
/// <item>kaizen.json: a 0.1 character's file, Old Bran (Stoutling, Good), in a file named as the Kaizen mod's;</item>
/// <item>TOBIN.json: a 0.1 character's file, TOBIN, whose name Tobin has ignoring case.</item>
/// </list>
/// The world: the roster (with a blank at the end), the party, the guildmasters (the Nomads held by
/// Mira's id, the Warriors by "Old Bran", a name only), level 1's automap (three squares explored, walls
/// seen) and rooms (area 3 with two Fixture Rats standing, area 5 empty with 50 gold, tally 4), the
/// store, the Library, the Hall (Strength Mira's), the pens, three guild log lines, a mod's file.
/// </summary>
internal sealed class EditorWorld
{
    public string Dir { get; }
    public Dictionary<string, string> Ids { get; } = new(StringComparer.Ordinal);
    public static readonly DateTime Start = new(2026, 11, 28, 10, 0, 0, DateTimeKind.Utc);

    private EditorWorld(string dir) { Dir = dir; }

    public string Id(string name) => Ids[name];
    public string LogPath(string name) => Path.Combine(Dir, SaveFolder.CharactersName, Id(name) + CharacterLog.Extension);

    public static EditorWorld Make(string dir, string gameDir)
    {
        var w = new EditorWorld(dir);
        var f = new SaveFolder(dir);
        Directory.CreateDirectory(f.CharactersDir);
        Directory.CreateDirectory(f.WorldDir);
        Directory.CreateDirectory(f.ConfigDir);
        File.WriteAllText(f.FormatFile, "{\"Format\":2,\"WrittenBy\":\"0.2.0\"}");
        File.WriteAllText(f.SettingsFile, "[Appearance]\nTheme=Light\n");
        var floor = MdrLoader.LoadDungeon(GameFiles.DataFile(gameDir, "MDATA11.MDR"))[0];
        var monsters = MdrLoader.LoadMonsters(GameFiles.DataFile(gameDir, "MDATA5.MDR"));

        var ids = CharacterIdSource.Seeded(1311);
        var t = Start;
        var options = new CharacterLogOptions { By = "0.2.0", Clock = () => (t = t.AddSeconds(1)) };
        void Save(Character c)
        {
            string id = ids.Next(x => w.Ids.ContainsValue(x));
            w.Ids[c.Name] = id;
            var state = (JObject)JNode.Parse(JsonSerializer.Serialize(c)).WithoutNullMembers();
            CharacterLog.Create(Path.Combine(f.CharactersDir, id + CharacterLog.Extension), id, state, "created", null, options);
        }

        var mira = Character.Create("Mira", RaceData.ByName("Plainfolk"), Alignment.Neutral, Sex.Female, new[] { 12, 13, 11, 14, 10, 15 });
        mira.CreatedOn = 46000;
        mira.Guilds[0].Level = 3;
        mira.Guilds[0].Experience = 1200;
        mira.Pack[1] = new InventorySlot { ItemId = 1, Equipped = true, Known = IdLevel.All };
        mira.Pack[2] = new InventorySlot { ItemId = 11, Charges = 1, Known = IdLevel.All };
        mira.Bank.Add(new InventorySlot { ItemId = 8, Known = IdLevel.All });
        mira.DungeonLevel = 1;
        (mira.X, mira.Y) = FixtureGame.Entrance;
        mira.Area = floor.AreaIdAt(mira.X, mira.Y);
        mira.Poisoned = true;
        mira.PoisonLevel = 2;
        mira.ParalysisLevel = 3;
        var goblin = monsters.First(m => m.Name == "Fixture Goblin");
        mira.Companions.Add(new Companion { Ref = goblin.Ref, MonsterId = goblin.Id, Name = "", Hits = 5, MaxHits = 6, Alignment = ItemAlignment.Neutral, BindingLevel = 6 });
        Save(mira);
        var tobin = Character.Create("Tobin", RaceData.ByName("Tallkin"), Alignment.Good, Sex.Male, new[] { 14, 8, 8, 14, 8, 10 });
        tobin.CreatedOn = 46001;
        Save(tobin);
        var pell = Character.Create("Pell", RaceData.ByName("Stoutling"), Alignment.Neutral, Sex.Male, new[] { 8, 12, 12, 8, 12, 12 });
        pell.CreatedOn = 46002;
        Save(pell);
        // two 0.1 characters' files copied in, as 0.1 wrote them: Old Bran in a file named as the Kaizen
        // mod's (whose name is free here, and who is the Warriors' master by name), and a second Tobin
        var bran = Character.Create("Old Bran", RaceData.ByName("Stoutling"), Alignment.Good, Sex.Male, new[] { 14, 10, 10, 14, 10, 10 });
        bran.CreatedOn = 45000;
        File.WriteAllText(Path.Combine(f.CharactersDir, "kaizen.json"), JsonSerializer.Serialize(bran));
        var tobin2 = Character.Create("TOBIN", RaceData.ByName("Tallkin"), Alignment.Good, Sex.Male, new[] { 14, 8, 8, 14, 8, 10 });
        tobin2.CreatedOn = 45001;
        File.WriteAllText(Path.Combine(f.CharactersDir, "TOBIN.json"), JsonSerializer.Serialize(tobin2));

        File.WriteAllBytes(f.RosterFile, RosterCodec.Encode(new List<string?> { w.Id("Mira"), w.Id("Tobin"), w.Id("Pell"), null }));
        File.WriteAllBytes(f.PartiesFile, PartiesCodec.Encode(new SortedDictionary<string, List<string>>(StringComparer.Ordinal) { [w.Id("Mira")] = new() { w.Id("Tobin") } }));
        var gm = new Guildmasters();
        gm.Held[0] = new Guildmasters.Holder { Name = "Mira", Level = 3, Id = w.Id("Mira") };
        gm.Held[1] = new Guildmasters.Holder { Name = "Old Bran", Level = 70 };
        gm.Held[2] = new Guildmasters.Holder { Name = Guildmasters.Seeded[2].Name, Level = Guildmasters.Seeded[2].Level };
        File.WriteAllBytes(f.GuildmastersFile, GuildmastersCodec.Encode(gm));

        // level 1's automap: the entrance and two squares beside it explored, walls recorded at the entrance
        var map = new SharedMap();
        int width = floor.Width;
        map.Explored[1] = new List<int> { 2 * width + 2, 2 * width + 3, 3 * width + 2 };
        map.Record(1, 2, 2, width, Floor.WALL_NORTH);
        map.Record(1, 3, 2, width, Floor.WALL_EAST);
        map.Note(1, 3, 2, width, Floor.STAIRS_UP);
        Directory.CreateDirectory(f.AutomapDir);
        File.WriteAllBytes(f.AutomapLevelFile(1), AutomapLevelCodec.Encode(map, 1, floor.Width, floor.Height));
        // level 1's rooms
        var rat = monsters.First(m => m.Name == "Fixture Rat");
        var d = new DungeonState();
        var standing = new RoomRecord { TreasureClass = 2, ChestTrap = 1 };
        standing.Foes[0] = new FoeSlot { Ref = rat.Ref, GroupCount = 2, Hits = 4, MaxHits = 4, Stamp = 3600 };
        d.Rooms["1:3"] = standing;
        d.Rooms["1:5"] = new RoomRecord { Gold = 50 };
        d.Tally[1] = 4;
        Directory.CreateDirectory(f.DungeonDir);
        File.WriteAllBytes(f.DungeonLevelFile(1), DungeonLevelCodec.Encode(d, 1));
        File.WriteAllBytes(f.WorldStateFile, WorldCodec.Encode(1));

        var store = new StoreStock();
        store.Shelf["3:1"] = 2;   // two Good Test Swords
        store.Shelf["1:0"] = 1;   // a Test Dagger
        File.WriteAllBytes(f.StoreFile, StoreCodec.Encode(store));
        var lib = new Librarian.Store();
        lib.Entries["i:3"] = new LibraryRecord { Id = 3, Known = 2, NSeen = 1, Name = "Mira", LastSeen = 3, Location = "Level 1" };
        lib.Entries["mr:6"] = new LibraryRecord { MonId = 6, Known = 1, NSeen = 4, Name = "Tobin", LastSeen = 4, Location = "Level 1" };
        File.WriteAllBytes(f.LibraryFile, LibraryCodec.Encode(lib));
        var hall = HallRecords.Fresh();
        hall.Records[(int)HallRecords.Kind.Strength] = new HallRecords.Record { Value = 19, Holder = "Mira", Day = 46010 };
        File.WriteAllBytes(f.RecordsFile, RecordsCodec.Encode(hall));
        var pens = new Confinement { KeyedBy = Confinement.ByRef };
        pens.Pens[$"{goblin.Ref}:{(int)ItemAlignment.Neutral}"] = 2;
        File.WriteAllBytes(f.ConfinementFile, ConfinementCodec.Encode(pens));
        File.WriteAllBytes(f.GuildLogFile, GuildLogCodec.Encode(new List<GuildLog.Entry>
        {
            new(0, 46000, "Mira has become the GuildMaster!"),
            new(1, 46001, "Old Bran was appointed GuildMaster."),
            new(0, 46002, "Mira reached level 3."),
        }));
        Directory.CreateDirectory(Path.Combine(f.ModsDir, "Kaizen"));
        File.WriteAllText(Path.Combine(f.ModsDir, "Kaizen", "kaizen.json"), "{\"Version\":2,\"Buffs\":{}}");
        return w;
    }
}
