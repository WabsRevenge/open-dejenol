using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using Mordor.Core;
using Mordor.Core.Import;
using Mordor.Core.Storage;
using Mordor.Core.Storage.Log;
using Mordor.Core.Storage.Tool;
using static SaveToolCheck.Checks;

namespace SaveToolCheck;

/// <summary>
/// The converters on what the other checks do not give them (docs/SAVE_TOOL.md, "The checks"): a 0.2 world
/// whose logs are compacted, converted to 0.1 and to the original, every character there as it stands
/// now; characters the editor bent past the game's own limits, converted to both, each value said kept,
/// held to what the format stores, or refused; and the round trips 0.1 to 0.2 to 0.1 and the original's
/// DATA to 0.2 to the original on the fixtures, every character compared field by field.
/// </summary>
internal static class ConversionChecks
{
    private static readonly DateTime Now = new(2026, 11, 29, 9, 0, 0, DateTimeKind.Utc);

    private static ToolWorld Open(string dir, ToolGameData data, int minutes = 0)
    {
        var w = ToolWorld.Open(dir, new ToolOptions { By = "Save Tool test", Clock = () => Now.AddMinutes(minutes) });
        w.GameData = data;
        return w;
    }

    private static ConvertOutcome Convert(string from, string to, string source, string dest, string game, IReadOnlyDictionary<string, string>? renames = null) =>
        WorldConverters.Find(from, to)!.Convert(new ConvertRequest
        {
            From = from, To = to, Source = source, Destination = dest, GameDir = game,
            Renames = renames ?? new Dictionary<string, string>(),
        });

    /// <summary>A character's stored fields as the 0.2 log writes them, minus what a format does not carry (its id and the log's format).</summary>
    private static JsonObject Fields(Character c)
    {
        var o = CharacterFiles.ToLogNode(c);
        o.Remove("Id");
        o.Remove("Format");
        return o;
    }

    /// <summary>The fields that differ between two characters, sorted.</summary>
    private static List<string> Differ(Character a, Character b)
    {
        var x = Fields(a);
        var y = Fields(b);
        return x.Select(kv => kv.Key).Concat(y.Select(kv => kv.Key)).Distinct()
            .Where(k => !JsonNode.DeepEquals(x[k], y[k])).Order(StringComparer.Ordinal).ToList();
    }

    public static void Run(string scratch)
    {
        Section("the converters on compacted logs, on what the editor bent, and round trips field by field (Mordor.Core Storage)");
        string game = Game(scratch);
        var data = ToolGameData.Load(game);
        var tables = OriginalTables.FromGameFolder(game);

        CompactedWorld(scratch, game, data, tables);
        BentCharacters(scratch, game, data, tables, pastInteger: false);
        BentCharacters(scratch, game, data, tables, pastInteger: true);
        RoundTrips(scratch, game, tables);
    }

    // ---- gap 4: a world with compacted logs, converted down

    private static void CompactedWorld(string scratch, string game, ToolGameData data, OriginalTables tables)
    {
        var ew = EditorWorld.Make(Path.Combine(scratch, "conv-compacted"), game);
        // the 0.1 files a 0.2 world may hold are not what this is about: their own checks are the editor's
        File.Delete(Path.Combine(new SaveFolder(ew.Dir).CharactersDir, "kaizen.json"));
        File.Delete(Path.Combine(new SaveFolder(ew.Dir).CharactersDir, "TOBIN.json"));
        string mira = ew.Id("Mira");
        using (var w = Open(ew.Dir, data))
        {
            var d = w.Draft(mira, out _)!;
            d.GoldOnHand = 1600;
            w.SaveCharacter(d);
        }
        using (var w = Open(ew.Dir, data, 1)) True("a world whose logs are compacted: Backup taken", w.TakeBackup().Ok);
        using (var w = Open(ew.Dir, data, 2))
        {
            var d = w.Draft(mira, out _)!;
            d.Stats[0] = 15;
            True("...and Mira's Strength 15 saved after it, on her compacted log", w.SaveCharacter(d).Ok);
        }
        var now = V02Reader.Read(ew.Dir).Characters.Where(c => c.Character != null).ToDictionary(c => c.Character!.Name, c => c.Character!);
        Check("...Mira's log (more than one line) compacted first; one already a line long left as it was (Tobin's)",
              (File.ReadLines(ew.LogPath("Mira")).First().Contains("\"cause\":\"" + CharacterLog.CompactedCause + "\""), File.ReadAllLines(ew.LogPath("Tobin")).Length, File.ReadLines(ew.LogPath("Tobin")).First().Contains("\"cause\":\"created\"")), (true, 1, true));

        string to01 = Path.Combine(scratch, "conv-compacted-0.1");
        var o1 = Convert(SaveForms.V02, SaveForms.V01, ew.Dir, to01, game);
        Check("0.2 with compacted logs to 0.1: done", o1.Status, ConvertStatus.Done);
        var back01 = V01Reader.Read(to01).Characters.Where(c => c.Character != null).ToDictionary(c => c.Character!.Name, c => c.Character!);
        Check("...every character there, none dropped", string.Join(",", back01.Keys.Order(StringComparer.Ordinal)), string.Join(",", now.Keys.Order(StringComparer.Ordinal)));
        Check("...each as it stands now, not as the compaction left it (Mira's Strength 15, gold 1,600)",
              back01.TryGetValue("Mira", out var m1) ? (m1.Stats[0], m1.GoldOnHand.ToDecimal()) : default, (15, 1600m));
        Check("...each character field for field the 0.2 one", string.Join(" ", now.Where(kv => back01.ContainsKey(kv.Key)).SelectMany(kv => Differ(kv.Value, back01[kv.Key]).Select(f => kv.Key + "." + f))), "");

        string toOrig = Path.Combine(scratch, "conv-compacted-original");
        var oo = Convert(SaveForms.V02, SaveForms.Original, ew.Dir, toOrig, game);
        Check("0.2 with compacted logs to the original: done", oo.Status, ConvertStatus.Done);
        var backOrig = OriginalReader.Read(toOrig, tables).Characters.Where(c => c.Character != null).ToDictionary(c => c.Character!.Name, c => c.Character!);
        Check("...every character in MDATA4, none dropped", string.Join(",", backOrig.Keys.Order(StringComparer.Ordinal)), string.Join(",", now.Keys.Order(StringComparer.Ordinal)));
        Check("...each as it stands now (Mira's Strength 15, gold 1,600)",
              backOrig.TryGetValue("Mira", out var mo) ? (mo.Stats[0], mo.GoldOnHand.ToDecimal()) : default, (15, 1600m));
        Check("...every field the original keeps the same (OriginalWriter.PortFields)",
              string.Join(" ", now.Where(kv => backOrig.ContainsKey(kv.Key) && OriginalWriter.PortFields(kv.Value, kv.Key, s => s) != OriginalWriter.PortFields(backOrig[kv.Key], kv.Key, s => s)).Select(kv => kv.Key)), "");
    }

    // ---- gap 5: characters the editor bent past the game's limits

    /// <summary>
    /// The editor's values past the game's own limits (docs/SAVE_TOOL.md, "The editor": the game world's
    /// rules are the player's to break), converted down. With <paramref name="pastInteger"/> Pell's
    /// Intelligence is 40,000, past what the original's Integer holds: that one is refused, by name.
    /// </summary>
    private static void BentCharacters(string scratch, string game, ToolGameData data, OriginalTables tables, bool pastInteger)
    {
        var ew = EditorWorld.Make(Path.Combine(scratch, "conv-bent" + (pastInteger ? "-int" : "")), game);
        File.Delete(Path.Combine(new SaveFolder(ew.Dir).CharactersDir, "kaizen.json"));
        File.Delete(Path.Combine(new SaveFolder(ew.Dir).CharactersDir, "TOBIN.json"));
        string mira = ew.Id("Mira"), pell = ew.Id("Pell"), tobin = ew.Id("Tobin");
        var sword = data.Items.First(i => i.Name == "Test Sword");
        using (var w = Open(ew.Dir, data))
        {
            var d = w.Draft(pell, out _)!;
            d.Stats[0] = 25;                                  // past the race's most and five
            if (pastInteger) d.Stats[1] = 40000;              // past what the original's Integer holds
            d.GoldOnHand = 50_000_000_000_000m;               // far past any purse the game makes, within Currency
            d.Life = Life.Stone;
            d.Pack[3] = CharacterDraft.NewSlot(sword, ItemAlignment.Unaligned);   // an alignment MDATA3 does not give it
            d.ParalysisLevel = 4;                             // put on, which the game's editor-free play never does
            True($"Pell bent by the editor: Strength 25{(pastInteger ? ", Intelligence 40,000" : "")}, 50 trillion gold, stone, an unaligned sword, paralysed", w.SaveCharacter(d).Ok);
        }
        using (var w = Open(ew.Dir, data, 1))
        {
            var d = w.Draft(mira, out _)!;
            d.Pack[1]!.Alignment = ItemAlignment.Evil;        // her worn dagger, changed while worn
            d.Companions[0]!.Hits = 99;                       // past the goblin's most (6)
            True("Mira bent: her worn dagger made Evil, her goblin at 99 hits of 6", w.SaveCharacter(d).Ok);
        }
        using (var w = Open(ew.Dir, data, 2))
        {
            var d = w.Draft(tobin, out _)!;
            d.Guilds.Add(new GuildMembership { Guild = "Chanter", Level = 1 });   // a guild whose race mask does not take a Tallkin
            True("Tobin bent: a Chanter, whose race mask does not take him", w.SaveCharacter(d).Ok);
        }
        var now = V02Reader.Read(ew.Dir).Characters.Where(c => c.Character != null).ToDictionary(c => c.Character!.Name, c => c.Character!);

        // the bent values, as read back, in one line: what a conversion kept of them
        string Bent(Dictionary<string, Character> back) =>
            back.TryGetValue("Pell", out var p) && back.TryGetValue("Mira", out var m) && back.TryGetValue("Tobin", out var t)
                ? $"Str {p.Stats[0]} Int {p.Stats[1]} gold {p.GoldOnHand.ToDecimal()} stone {p.Stoned} dead {p.IsDead} sword {p.Pack[3]?.Alignment} paralysis {p.ParalysisLevel}"
                  + $" | dagger {m.Pack[1]?.Alignment} worn {m.Pack[1]?.Equipped} goblin {m.Companions[0]?.Hits}/{m.Companions[0]?.MaxHits} | {string.Join(",", t.Guilds.Select(g => g.Guild))}"
                : "(a character missing)";
        string want = Bent(now);
        string label = pastInteger ? " (Intelligence 40,000 too)" : "";

        // to 0.1: every value kept, field for field (0.1 keeps a character as the port's JSON)
        string to01 = Path.Combine(scratch, "conv-bent-0.1" + (pastInteger ? "-int" : ""));
        var o1 = Convert(SaveForms.V02, SaveForms.V01, ew.Dir, to01, game);
        Check($"the bent world{label} to 0.1: done", o1.Status, ConvertStatus.Done);
        var back01 = V01Reader.Read(to01).Characters.Where(c => c.Character != null).ToDictionary(c => c.Character!.Name, c => c.Character!);
        Check("...every bent value kept as it was", Bent(back01), want);
        Check("...each character field for field the 0.2 one",
              string.Join(" ", now.Where(kv => back01.ContainsKey(kv.Key)).SelectMany(kv => Differ(kv.Value, back01[kv.Key]).Select(f => kv.Key + "." + f))), "");

        // to the original: kept where its record holds the value; a value past its Integer refused, by name
        string toOrig = Path.Combine(scratch, "conv-bent-original" + (pastInteger ? "-int" : ""));
        ConvertOutcome oo;
        try { oo = Convert(SaveForms.V02, SaveForms.Original, ew.Dir, toOrig, game); }
        catch (Exception e) { Fail($"the bent world{label} to the original", $"it threw {e.GetType().Name}: {e.Message}"); return; }
        if (pastInteger)
        {
            True("...to the original: refused, not written as done - the record cannot hold Intelligence 40,000, said by character and field",
                 oo.Status == ConvertStatus.OutputDidNotVerify && oo.Error?.Contains("\"Pell\"") == true && oo.Error.Contains("40000") && oo.Error.Contains("32767"), $"{oo.Status} {oo.Error}");
            True("...and the report says it did not verify", oo.Report.Any(l => l.Contains("did not verify") && l.Contains("Pell")), string.Join(" / ", oo.Report));
            return;
        }
        Check("the bent world to the original: done", oo.Status, ConvertStatus.Done);
        var backOrig = OriginalReader.Read(toOrig, tables).Characters.Where(c => c.Character != null).ToDictionary(c => c.Character!.Name, c => c.Character!);
        Check("...every bent value kept: the original's record holds each of them", Bent(backOrig), want);
        Check("...every field the original keeps the same (OriginalWriter.PortFields)",
              string.Join(" ", now.Where(kv => backOrig.ContainsKey(kv.Key) && OriginalWriter.PortFields(kv.Value, kv.Key, s => s) != OriginalWriter.PortFields(backOrig[kv.Key], kv.Key, s => s)).Select(kv => kv.Key)), "");
    }

    // ---- gap 6: round trips field by field

    /// <summary>A JSON text with every object's members in name order, to compare two files that hold the same data in another order.</summary>
    private static string Canonical(string json)
    {
        static JsonNode? Sort(JsonNode? n) => n switch
        {
            JsonObject o => new JsonObject(o.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => KeyValuePair.Create(kv.Key, Sort(kv.Value?.DeepClone())))),
            JsonArray a => new JsonArray(a.Select(x => Sort(x?.DeepClone())).ToArray()),
            _ => n?.DeepClone(),
        };
        return Sort(JsonNode.Parse(json))?.ToJsonString() ?? "null";
    }

    private static void RoundTrips(string scratch, string game, OriginalTables tables)
    {
        // ---- 0.1 to 0.2 to 0.1, on the 0.1.7 fixture (nothing to rename)
        string a = Path.Combine(scratch, "rt-0.1.7"), b = a + "-to-0.2", c = a + "-back";
        ZipFile.ExtractToDirectory(At("tests", "fixtures", "saves-0.1.7.zip"), a);
        var up = Convert(SaveForms.V01, SaveForms.V02, a, b, game);
        var down = up.Status == ConvertStatus.Done ? Convert(SaveForms.V02, SaveForms.V01, b, c, game) : up;
        Check("round trip 0.1 to 0.2 to 0.1 on the 0.1.7 fixture: both done", $"{up.Status} {down.Status}", "Done Done");
        if (down.Status == ConvertStatus.Done)
        {
            var first = V01Reader.Read(a).Characters.Where(x => x.Character != null).ToDictionary(x => x.Character!.Name, x => x.Character!);
            var last = V01Reader.Read(c).Characters.Where(x => x.Character != null).ToDictionary(x => x.Character!.Name, x => x.Character!);
            Check("...every character back", string.Join(",", last.Keys.Order(StringComparer.Ordinal)), string.Join(",", first.Keys.Order(StringComparer.Ordinal)));
            Check("...each field for field as it began", string.Join(" ", first.Where(kv => last.ContainsKey(kv.Key)).SelectMany(kv => Differ(kv.Value, last[kv.Key]).Select(f => kv.Key + "." + f))), "");
            var aFiles = Directory.GetFiles(a, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(a, f).Replace('\\', '/')).ToHashSet();
            var cFiles = Directory.GetFiles(c, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(c, f).Replace('\\', '/')).ToHashSet();
            // the world files both forms keep: the same data (a JSON file's members may come in another order; the characters' read-only members, which 0.1 never read back, are not written - V01Writer.ComputedMembers)
            var differ = aFiles.Intersect(cFiles).Where(f => !f.EndsWith(".json", StringComparison.Ordinal) || !first.Keys.Any(n => f == n + ".json"))
                .Where(f => f.EndsWith(".json", StringComparison.Ordinal)
                    ? Canonical(File.ReadAllText(Path.Combine(a, f))) != Canonical(File.ReadAllText(Path.Combine(c, f)))
                    : !File.ReadAllBytes(Path.Combine(a, f)).AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(c, f))))
                .Order(StringComparer.Ordinal);
            Check("...every world file the same data (the marker aside: written by this version)", string.Join(",", differ), "saves-format.json");
            // what 0.2 to 0.1 does not carry, as its notes say (V01Writer: settings, logs, last-good copies, backups, the mods' data) and 0.1 to 0.2 left out (a party whose leader did not read)
            Check("...the files not carried back are the documented ones: the settings, the mods' data and log, the last-good copies, Gone's party (Gone did not read)",
                  string.Join(",", aFiles.Except(cFiles).Order(StringComparer.Ordinal)),
                  "cartographer.json,dpsmeter.json,kaizen.json,last-good/Aldric.json,last-good/Brenna.json,last-good/Cyrus.json,last-good/Dara.json,last-good/Elowen.json,last-good/Gone.json,mods.log,party-Gone.json,settings.ini");
            True("...and nothing new", !cFiles.Except(aFiles).Any(), string.Join(",", cFiles.Except(aFiles)));
        }

        // ---- the original's DATA to 0.2 to the original
        string data = Path.Combine(scratch, "rt-original"), e = data + "-to-0.2", g = data + "-back";
        ZipFile.ExtractToDirectory(At("tests", "fixtures", "original-data.zip"), data);
        var need = Convert(SaveForms.Original, SaveForms.V02, data, e, game);
        var renames = need.Renames.Select((n, i) => (n.Key, Name: "Orig" + i)).ToDictionary(x => x.Key, x => x.Name);
        if (need.Status == ConvertStatus.RenamesNeeded) need = Convert(SaveForms.Original, SaveForms.V02, data, e, game, renames);
        var back = need.Status == ConvertStatus.Done ? Convert(SaveForms.V02, SaveForms.Original, e, g, game) : need;
        Check("round trip the original's DATA to 0.2 to the original: both done (with the renames 0.2's names need)", $"{need.Status} {back.Status}", "Done Done");
        if (back.Status != ConvertStatus.Done) return;
        var start = OriginalReader.Read(data, tables).Characters.Where(x => x.Character != null).ToList();
        var end = OriginalReader.Read(g, tables).Characters.Where(x => x.Character != null).ToDictionary(x => x.Character!.Name, x => x.Character!);
        string NameAfter(SavedCharacter sc) => renames.TryGetValue(sc.FileName, out var n) ? n : sc.Character!.Name;
        Check("...every character back, the renamed under their new names", string.Join(",", end.Keys.Order(StringComparer.Ordinal)), string.Join(",", start.Select(NameAfter).Order(StringComparer.Ordinal)));
        Check("...each, every field the original keeps the same (OriginalWriter.PortFields), the name aside",
              string.Join(" ", start.Where(sc => end.ContainsKey(NameAfter(sc)) && OriginalWriter.PortFields(sc.Character!, "", s => s) != OriginalWriter.PortFields(end[NameAfter(sc)], "", s => s)).Select(NameAfter)), "");
        var changed = Directory.GetFiles(data).Select(f => Path.GetFileName(f)!)
            .Where(f => !File.Exists(Path.Combine(g, f)) || !File.ReadAllBytes(Path.Combine(data, f)).AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(g, f))))
            .Order(StringComparer.Ordinal);
        Check("...every DATA file byte for byte as it began, but the characters' (MDATA4) and the parties' (MDATA12), which carry the new names",
              string.Join(",", changed), "MDATA12.MDR,MDATA4.MDR");
    }
}
