using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Text.Json.Nodes;
using Mordor.Core.Storage.Log;

public static partial class SelfCheckProbe
{
    /// <summary>
    /// A character of a played size, made up from the 0.1.8 fixture's Aldric: 17 things in the pack,
    /// a third of the bank used, 295 monsters seen (as uncanard.json has, SAVES-0.2.md 4.3), four
    /// levels explored, three guilds and two companions.
    /// </summary>
    private static JsonObject PlayedCharacter(string name, Random r)
    {
        var c = FixtureCharacterJson("Aldric");
        c["Name"] = name;
        var pack = c["Pack"]!.AsArray();
        for (int i = 4; i < 17; i++) pack[i] = Item(r.Next(1, 400), r.Next(3) == 0, r.Next(0, 12));
        var bank = c["Bank"]!.AsArray();
        for (int i = 0; i < 13; i++) bank[i] = Item(r.Next(1, 400));
        var seen = c["MonstersSeen"]!.AsObject();
        foreach (int m in Enumerable.Range(1, 400).OrderBy(_ => r.Next()).Take(295).OrderBy(m => m)) seen[m.ToString(CultureInfo.InvariantCulture)] = r.Next(1, 200);
        var explored = c["Explored"]!.AsObject();
        foreach (var (level, cells) in new[] { (1, 600), (2, 450), (3, 300), (4, 120) })
            explored[level.ToString(CultureInfo.InvariantCulture)] = new JsonArray(Enumerable.Range(0, 900).OrderBy(_ => r.Next()).Take(cells).Select(i => (JsonNode)i).ToArray());
        c["ItemsSeen"] = new JsonArray(Enumerable.Range(1, 400).OrderBy(_ => r.Next()).Take(120).OrderBy(i => i).Select(i => (JsonNode)i).ToArray());
        var guilds = c["Guilds"]!.AsArray();
        guilds.Add(new JsonObject { ["Guild"] = "Brawler", ["Level"] = 9, ["Experience"] = 31000, ["QuestType"] = 0, ["QuestTarget"] = 0, ["QuestDone"] = false });
        guilds.Add(new JsonObject { ["Guild"] = "Chanter", ["Level"] = 4, ["Experience"] = 5200, ["QuestType"] = 0, ["QuestTarget"] = 0, ["QuestDone"] = false });
        var comps = c["Companions"]!.AsArray();
        comps[0] = Companion(3, "Fang", 44);
        comps[1] = Companion(9, "", 51);
        c["DungeonLevel"] = 3;
        return c;
    }

    /// <summary>
    /// The size of the log over a session like the owner's 6 hours (SAVES-0.2.md 4.8: 1,670
    /// character saves for a party of four), with saves of the kinds the journal shows, in made-up
    /// shares: steps and waits, fights won, pack changes, town, a window moved, a save that changes
    /// nothing. Printed, not held to a figure (step 5b measures the real game); only the 5 MB cap is
    /// checked.
    /// </summary>
    private static void LogSizeReport(string scratch)
    {
        string dir = Path.Combine(scratch, "sizes");
        Directory.CreateDirectory(dir);
        var r = new Random(20261128);
        string[] names = { "Aldric", "Brenna", "Cyrus", "Dara" };
        var party = names.Select(n => PlayedCharacter(n, r)).ToArray();
        var logs = names.Select((n, i) => CharacterLog.Create(Path.Combine(dir, $"size{i:D8}.jsonl"), $"size{i:D8}", party[i], "created", null, LogOptions())).ToArray();
        long firstLine = logs[0].Length;

        // the kinds and their shares of the saves, out of 100
        var kinds = new (string Name, int Share)[]
        {
            ("step", 50), ("step, a new square explored", 10), ("wait", 8), ("fight won", 16), ("pack change", 10),
            ("town: bank", 3), ("window moved", 1), ("nothing changed", 2),
        };
        var bytes = new Dictionary<string, (int Count, long Bytes)>();
        const int Saves = 1670;
        for (int s = 0; s < Saves; s++)
        {
            int who = s % party.Length;
            var c = party[who];
            int roll = r.Next(100), acc = 0;
            string kind = kinds.First(k => (acc += k.Share) > roll).Name;
            if (kind != "nothing changed") c["PlaySeconds"] = c["PlaySeconds"]!.GetValue<double>() + r.Next(1, 30) * 0.5;
            switch (kind)
            {
                case "step":
                case "step, a new square explored":
                    c["X"] = r.Next(0, 30); c["Y"] = r.Next(0, 30); c["Facing"] = r.Next(1, 5);
                    if (r.Next(3) == 0) c["CurHits"] = r.Next(40, 82);
                    if (kind != "step")
                    {
                        var cells = c["Explored"]![c["DungeonLevel"]!.ToJsonString()]!.AsArray();
                        cells.Add(r.Next(0, 900));
                    }
                    break;
                case "wait":
                    c["CurHits"] = r.Next(40, 82); c["CurSpellPoints"] = r.Next(0, 116);
                    break;
                case "fight won":
                    var g = c["Guilds"]![0]!.AsObject();
                    g["Experience"] = g["Experience"]!.GetValue<long>() + r.Next(100, 3000);
                    c["Kills"] = c["Kills"]!.GetValue<int>() + r.Next(1, 5);
                    c["GoldOnHand"] = c["GoldOnHand"]!.GetValue<decimal>() + r.Next(10, 900);
                    var seen = c["MonstersSeen"]!.AsObject();
                    string m = r.Next(1, 400).ToString(CultureInfo.InvariantCulture);
                    seen[m] = (seen[m]?.GetValue<int>() ?? 0) + 1;
                    c["CurHits"] = r.Next(20, 82);
                    if (r.Next(3) == 0) c["Companions"]![0]!["Hits"] = r.Next(10, 60);
                    break;
                case "pack change":
                    var pack = c["Pack"]!.AsArray();
                    int slot = r.Next(1, 20);
                    if (pack[slot] is JsonObject it) it["Charges"] = Math.Max(0, it["Charges"]!.GetValue<int>() - 1);
                    else pack[slot] = Item(r.Next(1, 400));
                    break;
                case "town: bank":
                    c["Bank"]![r.Next(13, 40)] = Item(r.Next(1, 400));
                    c["GoldInBank"] = c["GoldInBank"]!.GetValue<decimal>() + r.Next(100, 9000);
                    break;
                case "window moved":
                    var w = c["Windows"]![r.Next(20)]!.AsObject();
                    w["Left"] = r.Next(0, 1200); w["Top"] = r.Next(0, 800); w["HasSize"] = true;
                    break;
                default:
                    break;
            }
            long before = logs[who].Length;
            logs[who].Append(c, kind);
            var (n, b) = bytes.GetValueOrDefault(kind);
            bytes[kind] = (n + 1, b + logs[who].Length - before);
        }

        Console.WriteLine($"  size  a played character's first line {Thousands(firstLine)} B (SAVES-0.2.md 4.8 guessed 9 to 10 KB for uncanard)");
        foreach (var (kind, _) in kinds)
        {
            var (n, b) = bytes.GetValueOrDefault(kind);
            Console.WriteLine($"  size  {kind,-28} {n,5} saves  {(n == 0 ? 0 : b / n),6:N0} B a record");
        }
        long all = logs.Sum(l => l.Length), records = bytes.Values.Sum(v => v.Bytes);
        int written = logs.Sum(l => l.LineCount - 1);
        Console.WriteLine($"  size  {Saves} saves, {written} records: {Thousands(records / Math.Max(1, written))} B a record on average, " +
                          $"{Thousands(records)} B for the party ({Thousands(records / party.Length)} B a character) besides the first lines; " +
                          $"{Thousands(all)} B in all (4.8 guessed 0.8 to 1.7 MB for the party)");

        // zipped, as a daily backup holds them
        var zipped = new MemoryStream();
        using (var zip = new ZipArchive(zipped, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var l in logs)
            {
                using var e = zip.CreateEntry(Path.GetFileName(l.Path), CompressionLevel.Optimal).Open();
                using var f = File.OpenRead(l.Path);
                f.CopyTo(e);
            }
        Console.WriteLine($"  size  the four logs zipped: {Thousands(zipped.Length)} B, {100.0 * zipped.Length / all:0.0}% (4.8: a tenth or less)");

        // replay speed
        byte[] longest = File.ReadAllBytes(logs.OrderByDescending(l => l.Length).First().Path);
        LogReader.Read(longest);   // once to warm up
        var sw = Stopwatch.StartNew();
        var read = LogReader.Read(longest);
        sw.Stop();
        Console.WriteLine($"  size  replaying {read.Entries.Count} records ({Thousands(longest.Length)} B): {sw.ElapsedMilliseconds} ms " +
                          $"({(read.Entries.Count / Math.Max(0.001, sw.Elapsed.TotalSeconds)):N0} records a second; 4.6 guessed 5,000 in about half a second)");
        Check("a session of this size stays well under the 5 MB cap per character", logs.All(l => l.Length < 5_000_000), true);
    }
}
