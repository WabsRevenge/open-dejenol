using Mordor.Core;
using Mordor.Core.Import;
using Mordor.Core.Storage;
using Mordor.Fixtures;

public static partial class SelfCheckProbe
{
    /// <summary>
    /// The original game's names and text read as Windows-1252 (<see cref="Cp1252"/>, docs/design/SAVES-0.2.md
    /// 6.3), the original-Mordor fixture tests/fixtures/original-data.zip as its generator
    /// (tests/fixtures/original-data-generator) builds it, and <see cref="OriginalReader"/> on it: the
    /// characters by record, the roster in MDATA4's record order with the deleted record a blank slot,
    /// the record past the count left out, the 1252 names, and the DATA folder untouched. The
    /// FixtureGame's tables for the section, the game folder's again after it. Only scratch folders
    /// are written.
    /// </summary>
    private static void OriginalFixtureChecks(string dir)
    {
        Console.WriteLine("\nthe original's saves read as Windows-1252 (Cp1252), the original-Mordor fixture, OriginalReader");
        Cp1252Checks();
        string zip = PortTree.At("tests", "fixtures", OriginalDataFixture.FileName);
        Check("original fixture: in the tree", File.Exists(zip), true);
        if (!File.Exists(zip)) return;
        string scratch = Path.Combine(Path.GetTempPath(), "OpenDejenol-origfixture-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            string game = Path.Combine(scratch, "game");
            FixtureGame.Write(game);
            Mdata1.LoadFrom(game); RaceData.LoadFrom(game); GuildData.LoadFrom(game);
            var t = OriginalTables.FromGameFolder(game);

            var made = OriginalDataFixture.Build(t.Items, t.Monsters, t.ItemStamp, t.MonsterStamp, t.LevelAreas);
            var committed = OriginalDataFixture.Entries(zip);
            Check("original fixture: the committed zip is what its generator builds, entry for entry",
                  string.Join(" ", committed.Keys) + " " + committed.All(e => made.TryGetValue(e.Key, out var b) && b.AsSpan().SequenceEqual(e.Value)),
                  string.Join(" ", made.Keys) + " True");
            Check("original fixture: the world files at the sizes the original makes them (MDATA8 135164, MDATA10 420436, MDATA14 582)",
                  $"{committed["MDATA8.MDR"].Length} {committed["MDATA10.MDR"].Length} {committed["MDATA14.MDR"].Length}", "135164 420436 582");

            string data = Path.Combine(scratch, "original-data");
            Unpack(zip, data);
            string before = TreeState(data);
            var w = OriginalReader.Read(data, t);
            Check("OriginalReader: the count's six characters, by record, the names as 1252",
                  string.Join(" | ", w.Characters.Select(c => c.ToString())),
                  "MDATA4.MDR record 3: Aldric | MDATA4.MDR record 5: Œlwyn | MDATA4.MDR record 6: Tam’s Kin | MDATA4.MDR record 7: Ghast\u0081 | MDATA4.MDR record 8: Bob | MDATA4.MDR record 9: bob");
            Check("OriginalReader: the roster is MDATA4's record order, the deleted record a blank slot",
                  string.Join(",", w.RosterRecords ?? new()), "Aldric,,Œlwyn,Tam’s Kin,Ghast\u0081,Bob,bob");
            Check("OriginalReader: Ghost, past the count, not read (said)", w.OriginalNotes.Any(n => n.Text.Contains("\"Ghost\" past the count")), true);
            Check("OriginalReader: Œlwyn and Tam’s Kin are names 0.2 takes; Ghast with 0x81 is refused (a control)",
                  $"{NameRules.Clean("Œlwyn").Problem} {NameRules.Clean("Tam’s Kin").Problem} {NameRules.Clean("Ghast\u0081").Problem != NameProblem.None}", "None None True");
            Check("OriginalReader: the guild log's curly quotes and dash, the Library's and the Hall's 1252 names",
                  $"{w.GuildLog?[3].Text} | {w.Library?.ForMonster(1).Name} | {w.Records?.For(HallRecords.Kind.Intelligence).Holder}",
                  "“Tam’s Kin” — joined our guild. | Œlwyn | Tam’s Kin");
            Check("OriginalReader: Bob put his carried body down; the deepest level is the dungeon's; the parties by name",
                  $"{w.Characters.First(c => c.Name == "Bob").Character!.CarryingCharacter == ""} {w.Dungeon?.DeepestReached} "
                  + string.Join(" | ", w.Parties.Select(p => string.Join(",", p.Members))), "True 3 Aldric,Bob,Œlwyn | bob,Tam’s Kin");
            Check("OriginalReader: the world: shelves, pens, guildmasters (a guild with none), rooms",
                  $"{string.Join(",", w.Store!.Shelf.OrderBy(k => k.Key).Select(k => $"{k.Key}={k.Value}"))} {string.Join(",", w.Confinement!.Pens.OrderBy(k => k.Key).Select(k => $"{k.Key}={k.Value}"))} "
                  + $"{string.Join(",", w.Guildmasters!.Held.OrderBy(h => h.Key).Select(h => $"{h.Key}:{h.Value.Name}:{h.Value.Level}"))} {string.Join(",", w.Dungeon!.Rooms.Keys.Order(StringComparer.Ordinal))}",
                  $"{t.Items[2].Id}:0=5,{t.Items[4].Id}:2=2,{t.Items[4].Id}:3=1 1:2=2,3:1=1 0:Crashland:64,1:Aldric:2 1:3,2:4");
            w.AssignIds(CharacterIdSource.Seeded(11));
            Check("OriginalReader: given ids, Aldric holds the Brawlers by id, Crashland stays the seeded master; the roster by id keeps the blank slot",
                  $"{w.Guildmasters.Held[1].Id == w.Characters[0].Id} {w.Guildmasters.Held[0].Id == null} {w.RosterIds?.Count} {w.RosterIds?[1] == null}", "True True 7 True");
            Check("OriginalReader: the DATA folder untouched", TreeState(data) == before, true);
        }
        finally
        {
            Mdata1.LoadFrom(dir); RaceData.LoadFrom(dir); GuildData.LoadFrom(dir);
            try { if (Directory.Exists(scratch)) Directory.Delete(scratch, true); } catch { }
        }
    }

    private static void Cp1252Checks()
    {
        var all = Enumerable.Range(0, 256).Select(b => (byte)b).ToArray();
        string text = Cp1252.Decode(all);
        Check("1252: 0x00-0x7F and 0xA0-0xFF read as Latin-1 reads them",
              Enumerable.Range(0, 256).Where(b => b is < 0x80 or > 0x9F).All(b => text[b] == System.Text.Encoding.Latin1.GetString(new[] { (byte)b })[0]), true);
        Check("1252: 0x80 0x8C 0x92 0x93 0x94 0x96 0x97 0x99 0x9F are the euro, OE, the curly quotes, the dashes, TM and Y-diaeresis",
              string.Concat(new[] { 0x80, 0x8C, 0x92, 0x93, 0x94, 0x96, 0x97, 0x99, 0x9F }.Select(b => text[b])), "€Œ’“”–—™Ÿ");
        Check("1252: the five undefined bytes read as the C1 control of their number",
              string.Join(" ", Cp1252.Undefined.Select(b => $"{(int)text[b]:X4}")), "0081 008D 008F 0090 009D");
        Check("1252: the 251 defined bytes encode back to themselves",
              Cp1252.TryEncode(string.Concat(all.Where(b => !Cp1252.Undefined.Contains(b)).Select(b => text[b])), out var back, out _)
              && back.SequenceEqual(all.Where(b => !Cp1252.Undefined.Contains(b))), true);
        Check("1252: an undefined byte's control, a Cyrillic letter and an emoji are not 1252",
              $"{Cp1252.TryEncode("\u0081", out _, out _)} {Cp1252.TryEncode("Ж", out _, out var m1)} {string.Join(",", m1)} {Cp1252.TryEncode("a\U0001F600", out _, out _)}",
              "False False Ж False");
        Check("1252: history text keeps an undefined byte and writes ? for what 1252 lacks (a surrogate pair is one ?)",
              Convert.ToHexString(Cp1252.EncodeLossy("Ж\u0081€\U0001F600", out int replaced)) + " " + replaced, "3F81803F 2");
        Check("1252: the import reads the original's names and text as 1252 (VbFile.Text), not Latin-1",
              VbFile.Text(new byte[] { 0x8C, 0x92, 0x81 }), "Œ’\u0081");
    }
}
