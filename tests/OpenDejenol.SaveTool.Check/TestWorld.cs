using OpenDejenol.SaveTool;
using System.Text;
using Mordor.Core;
using Mordor.Core.Storage.Binary;
using Mordor.Core.Storage.Log;

namespace SaveToolCheck;

/// <summary>
/// A small 0.2 world made for the checks, in a scratch folder, by the codecs and the character log the
/// game writes with (invented names and numbers): saves-format.json, config/settings.ini choosing
/// Light, a roster, a party, guildmasters, the Hall of Records and a Library record naming Aldric,
/// and these characters:
/// <list type="bullet">
/// <item>Aldric: OK, five records (gold, stats, the pack), the leader, a guildmaster, a record holder and a Library finder;</item>
/// <item>Brenna: OK, in Aldric's party;</item>
/// <item>Bob and BOB: the same name ignoring case, both needing a rename;</item>
/// <item>"Zed" with a zero-width space after it: a name with an invisible character;</item>
/// <item>Cyrus: OK, nothing in particular;</item>
/// <item>Éowyn (precomposed): for the NFC check;</item>
/// <item>Dara: OK, but her log's last line cut short (a torn tail);</item>
/// <item>Gone: a corrupted log (a hash changed on its second line);</item>
/// <item>notes.txt: a file in characters/ that is no log;</item>
/// <item>Wren.json: a 0.1 character's file copied in (a v0.1 character);</item>
/// <item>.DS_Store: the Finder's hidden file, which is no character and nothing to the list.</item>
/// </list>
/// The ids are drawn from a seeded source, so they are the same every run.
/// </summary>
internal sealed class TestWorld
{
    public string Dir { get; }
    public Dictionary<string, string> Ids { get; } = new(StringComparer.Ordinal);
    public static readonly DateTime Start = new(2026, 11, 28, 11, 0, 0, DateTimeKind.Utc);

    private TestWorld(string dir) { Dir = dir; }

    public string Id(string name) => Ids[name];
    public string LogPath(string name) => Path.Combine(Dir, SaveFolder.CharactersName, Id(name) + CharacterLog.Extension);

    public static TestWorld Make(string dir)
    {
        var w = new TestWorld(dir);
        var folder = new SaveFolder(dir);
        Directory.CreateDirectory(folder.CharactersDir);
        Directory.CreateDirectory(folder.WorldDir);
        Directory.CreateDirectory(folder.ConfigDir);
        File.WriteAllText(folder.FormatFile, "{\"Format\":2,\"WrittenBy\":\"0.2.0\"}");
        File.WriteAllText(folder.SettingsFile, "[Appearance]\nTheme=Light\n");

        var ids = CharacterIdSource.Seeded(2811);
        var t = Start;
        var options = new CharacterLogOptions { By = "0.2.0", Clock = () => (t = t.AddSeconds(1)) };
        CharacterLog Make(string name, string json)
        {
            string id = ids.Next(x => w.Ids.ContainsValue(x));
            w.Ids[name] = id;
            var o = (JObject)JNode.Parse(json);
            var members = o.Members.ToList();
            members.Add(new("Name", new JString(name)));
            return CharacterLog.Create(Path.Combine(folder.CharactersDir, id + CharacterLog.Extension), id, new JObject(members), "converted from 0.1", name + ".json", options);
        }
        string Body(string race, int gold) =>
            $"{{\"Race\":\"{race}\",\"Alignment\":0,\"Stats\":[15,11,12,16,10,14],\"StatMax\":[18,18,18,18,18,18],\"GoldOnHand\":{gold},\"Pack\":[null,{{\"ItemId\":3,\"Charges\":2}},null]}}";

        var aldric = Make("Aldric", Body("Plainfolk", 500));
        JObject Set(JObject s, string key, string json) =>
            new(s.Members.Where(kv => kv.Key != key).Append(new KeyValuePair<string, JNode>(key, JNode.Parse(json))));
        aldric.Append(Set(aldric.State, "GoldOnHand", "742.5"), "fight won");
        aldric.Append(Set(aldric.State, "Stats", "[15,12,12,16,10,14]"), "item used", "Tome of Intelligence");
        aldric.Append(Set(aldric.State, "Pack", "[null,{\"ItemId\":3,\"Charges\":1},{\"ItemId\":9}]"), "items moved");
        aldric.Append(Set(aldric.State, "X", "7"), "stairs");
        Make("Brenna", Body("Stoutling", 1200));
        Make("Bob", Body("Tallkin", 10));
        Make("BOB", Body("Tallkin", 20));
        Make("Zed​", Body("Plainfolk", 30));
        Make("Cyrus", Body("Plainfolk", 40));
        Make("Éowyn", Body("Tallkin", 50));
        var dara = Make("Dara", Body("Stoutling", 60));
        dara.Append(Set(dara.State, "GoldOnHand", "61"), "autosave");
        File.AppendAllText(w.LogPath("Dara"), "{\"seq\":2,\"time\":\"2026-11-28T11:00:");   // a write cut short
        var gone = Make("Gone", Body("Plainfolk", 70));
        gone.Append(Set(gone.State, "GoldOnHand", "71"), "autosave");
        // corrupt Gone's second line: its hash no longer the character's
        string text = File.ReadAllText(w.LogPath("Gone"));
        int at = text.LastIndexOf("\"hash\":\"", StringComparison.Ordinal) + 8;
        char was = text[at];
        File.WriteAllText(w.LogPath("Gone"), text[..at] + (was == '0' ? '1' : '0') + text[(at + 1)..], new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(folder.CharactersDir, "notes.txt"), "not a character");
        // a 0.1 character's file copied in, and the Finder's own file, which is nothing
        File.WriteAllText(Path.Combine(folder.CharactersDir, "Wren.json"), "{\"Name\":\"Wren\"," + Body("Tallkin", 80)[1..]);
        File.WriteAllText(Path.Combine(folder.CharactersDir, ".DS_Store"), "Finder");

        // the world files, through the game's codecs
        var order = new[] { "Aldric", "Brenna", "Bob", "BOB", "Zed​", "Cyrus", "Éowyn", "Dara", "Gone" };
        File.WriteAllBytes(folder.RosterFile, RosterCodec.Encode(order.Select(n => (string?)w.Id(n)).Append(null).ToList()));
        File.WriteAllBytes(folder.PartiesFile, PartiesCodec.Encode(new SortedDictionary<string, List<string>>(StringComparer.Ordinal)
        {
            [w.Id("Aldric")] = new() { w.Id("Brenna") },
        }));
        var masters = new Guildmasters();
        masters.Held[0] = new Guildmasters.Holder { Name = "Aldric", Level = 12, Id = w.Id("Aldric") };
        masters.Held[1] = new Guildmasters.Holder { Name = "Aldric", Level = 40 };   // a name only: somebody else of that name, long gone
        File.WriteAllBytes(folder.GuildmastersFile, GuildmastersCodec.Encode(masters));
        var hall = new HallRecords();
        hall.Records[(int)HallRecords.Kind.Strength] = new HallRecords.Record { ValueWhole = 18, Holder = "Aldric", Day = 3 };
        hall.Records[(int)HallRecords.Kind.Wealthiest] = new HallRecords.Record { ValueWhole = 1200, Holder = "Brenna", Day = 4 };
        hall.Records[(int)HallRecords.Kind.Dexterity] = new HallRecords.Record { ValueWhole = 14, Holder = "Aldrico", Day = 5 };   // not an exact match
        File.WriteAllBytes(folder.RecordsFile, RecordsCodec.Encode(hall));
        var lib = new Librarian.Store();
        lib.Entries["i:3"] = new LibraryRecord { Id = 3, Known = 2, NSeen = 1, Name = "Aldric", LastSeen = 3, Location = "Level 1" };
        lib.Entries["i:9"] = new LibraryRecord { Id = 9, Known = 1, NSeen = 2, Name = "Brenna", LastSeen = 4, Location = "Level 1" };
        File.WriteAllBytes(folder.LibraryFile, LibraryCodec.Encode(lib));
        File.WriteAllBytes(folder.WorldStateFile, WorldCodec.Encode(2));
        return w;
    }
}
