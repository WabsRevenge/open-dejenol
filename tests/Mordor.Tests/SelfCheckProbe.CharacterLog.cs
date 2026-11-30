using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using Mordor.Core;
using Mordor.Core.Storage.Log;

public static partial class SelfCheckProbe
{
    /// <summary>
    /// The 0.2 character log (Mordor.Core.Storage.Log; docs/CHARACTER_LOG.md;
    /// docs/design/SAVES-0.2.md section 4), not yet wired into the game: RFC 8785's own number,
    /// escaping and sorting samples, RFC 7386's own merge patch cases, the diff, thousands of random
    /// saves of a character from the 0.1.8 fixture replaying to the state kept beside them at every
    /// record, a torn tail cut at every byte of the last line, the corruptions that refuse a log,
    /// the length guard, compaction, determinism, golden lines, and a size report. Only scratch
    /// folders; no saves are read.
    /// </summary>
    private static void CharacterLogChecks()
    {
        Console.WriteLine("\nthe 0.2 character log: canonical JSON, merge patch, replay, torn tails, the writer (Storage/Log, docs/CHARACTER_LOG.md)");
        string scratch = Path.Combine(Path.GetTempPath(), "OpenDejenol-charlog-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(scratch);
        try
        {
            LogCanonicalChecks();
            LogMergePatchChecks();
            LogRandomSaveChecks(scratch);
            LogTornTailChecks(scratch);
            LogCorruptionChecks(scratch);
            LogGuardChecks(scratch);
            LogSkipUnchangedChecks(scratch);
            LogCompactionChecks(scratch);
            LogDeterminismChecks(scratch);
            LogGoldenChecks(scratch);
            LogSizeReport(scratch);
        }
        finally
        {
            try { Directory.Delete(scratch, true); } catch { }
        }
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>What an attempt came to: its answer, or the kind of exception it threw.</summary>
    private static string Tried(Func<object?> f)
    {
        try { return f()?.ToString() ?? "null"; }
        catch (Exception e) { return "threw " + e.GetType().Name; }
    }

    /// <summary>A clock that starts at 2026-11-28 11:41:13.851 UTC and moves on 1.25 s at every reading.</summary>
    private static Func<DateTime> LogClock()
    {
        var t = new DateTime(2026, 11, 28, 11, 41, 13, 851, DateTimeKind.Utc);
        return () => { var now = t; t = t.AddMilliseconds(1250); return now; };
    }

    private static CharacterLogOptions LogOptions(string? by = "0.2.0") => new() { Clock = LogClock(), By = by };

    /// <summary>The properties of today's character file that are worked out, not stored (SAVES-0.2.md 4.1).</summary>
    private static readonly string[] ComputedCharacterMembers =
    {
        "RaceDef", "ActiveGuildDef", "Guild", "Title", "GuildTitle", "TotalLevel", "TopGuildLevel", "PrimaryGuild",
        "AgeYears", "IsPinned", "IsLost", "IsCarrying", "CarryText", "AilmentText", "HasPassword", "HasSanctuary", "MaxCompanions",
    };

    /// <summary>
    /// A character of the 0.1.8 fixture (tests/fixtures, every name and number invented) in the
    /// shape 0.2 stores: the computed properties left out and the bank at its 40 slots (4.1).
    /// </summary>
    private static JsonObject FixtureCharacterJson(string name)
    {
        using var zip = ZipFile.OpenRead(PortTree.At("tests", "fixtures", "saves-0.1.8.zip"));
        var entry = zip.GetEntry(name + ".json") ?? throw new FileNotFoundException(name + ".json in the 0.1.8 fixture");
        using var s = entry.Open();
        var o = JsonNode.Parse(s)!.AsObject();
        foreach (string k in ComputedCharacterMembers) o.Remove(k);
        var bank = new JsonArray();
        for (int i = 0; i < 40; i++) bank.Add(null);
        o["Bank"] = bank;
        return o;
    }

    private static JsonObject Item(int id, bool equipped = false, int charges = 0) => new()
    {
        ["ItemId"] = id, ["Equipped"] = equipped, ["Charges"] = charges, ["Known"] = 3, ["SlotCursed"] = false, ["Alignment"] = 0,
    };

    private static JsonObject Companion(int r, string name, int hits) => new()
    {
        ["Ref"] = r, ["MonsterId"] = 100 + r, ["Name"] = name, ["Hits"] = hits, ["MaxHits"] = 60, ["Alignment"] = 1, ["IdLevel"] = 2, ["BindingLevel"] = 4,
    };

    private static string Canon(JsonNode n) => CanonicalJson.Text(JNode.From(n));

    private static byte[] Cat(params byte[][] parts) => parts.SelectMany(p => p).ToArray();

    // ------------------------------------------------------------------ canonical form

    private static void LogCanonicalChecks()
    {
        // ---- RFC 8785 Appendix B, Table 1: each IEEE 754 double and its JSON text ----
        var samples = new (string Bits, string? Want, string Comment)[]
        {
            ("0000000000000000", "0", "Zero"), ("8000000000000000", "0", "Minus zero"),
            ("0000000000000001", "5e-324", "Min pos number"), ("8000000000000001", "-5e-324", "Min neg number"),
            ("7fefffffffffffff", "1.7976931348623157e+308", "Max pos number"), ("ffefffffffffffff", "-1.7976931348623157e+308", "Max neg number"),
            ("4340000000000000", "9007199254740992", "Max pos int"), ("c340000000000000", "-9007199254740992", "Max neg int"),
            ("4430000000000000", "295147905179352830000", "~2**68"), ("7fffffffffffffff", null, "NaN"), ("7ff0000000000000", null, "Infinity"),
            ("44b52d02c7e14af5", "9.999999999999997e+22", ""), ("44b52d02c7e14af6", "1e+23", ""), ("44b52d02c7e14af7", "1.0000000000000001e+23", ""),
            ("444b1ae4d6e2ef4e", "999999999999999700000", ""), ("444b1ae4d6e2ef4f", "999999999999999900000", ""), ("444b1ae4d6e2ef50", "1e+21", ""),
            ("3eb0c6f7a0b5ed8c", "9.999999999999997e-7", ""), ("3eb0c6f7a0b5ed8d", "0.000001", ""),
            ("41b3de4355555553", "333333333.3333332", ""), ("41b3de4355555554", "333333333.33333325", ""),
            ("41b3de4355555555", "333333333.3333333", ""), ("41b3de4355555556", "333333333.3333334", ""),
            ("41b3de4355555557", "333333333.33333343", ""), ("becbf647612f3696", "-0.0000033333333333333333", ""),
            ("43143ff3c1cb0959", "1424953923781206.2", "Round to even"),
        };
        var wrong = new List<string>();
        foreach (var (bits, want, comment) in samples)
        {
            double d = BitConverter.Int64BitsToDouble(unchecked((long)ulong.Parse(bits, NumberStyles.HexNumber, CultureInfo.InvariantCulture)));
            string got = Tried(() => CanonicalJson.Number(d));
            if (got != (want ?? "threw ArgumentException")) wrong.Add($"{bits} ({comment}) {got}");
        }
        Check("RFC 8785 Appendix B: every number sample", wrong.Count == 0 ? $"{samples.Length} of {samples.Length}" : string.Join("; ", wrong), $"{samples.Length} of {samples.Length}");

        // ---- RFC 8785 3.2.2 to 3.2.4: the sample object, to the exact UTF-8 bytes ----
        string sample = """
            {
              "numbers": [333333333.33333329, 1E30, 4.50,
                          2e-3, 0.000000000000000000000000001],
              "string": "\u20ac$\u000F\u000aA'\u0042\u0022\u005c\\\"\/",
              "literals": [null, true, false]
            }
            """;
        const string sampleHex =
            "7b226c69746572616c73223a5b6e756c6c2c747275652c66616c73655d2c226e756d62657273223a5b3333333333333333332e333333333333332c31" +
            "652b33302c342e352c302e3030322c31652d32375d2c22737472696e67223a22e282ac245c75303030665c6e4127425c225c5c5c5c5c222f227d";
        Check("RFC 8785 3.2.4: the sample's canonical UTF-8, byte for byte", Convert.ToHexStringLower(CanonicalJson.Utf8(JNode.Parse(sample))), sampleHex);

        // ---- RFC 8785 3.2.3: sorting by UTF-16 code units ----
        string sorting = """
            {
              "\u20ac": "Euro Sign",
              "\r": "Carriage Return",
              "\ufb33": "Hebrew Letter Dalet With Dagesh",
              "1": "One",
              "\ud83d\ude00": "Emoji: Grinning Face",
              "\u0080": "Control",
              "\u00f6": "Latin Small Letter O With Diaeresis"
            }
            """;
        var sorted = (JObject)JNode.Parse(sorting);
        Check("RFC 8785 3.2.3: the property order", string.Join("|", sorted.SortedKeys.Select(k => ((JString)sorted[k]!).Value)),
              "Carriage Return|One|Control|Latin Small Letter O With Diaeresis|Euro Sign|Emoji: Grinning Face|Hebrew Letter Dalet With Dagesh");

        // ---- numbers written in other ways; what doubles cannot hold ----
        string Num(string literal) => Tried(() => CanonicalJson.Text(JNode.Parse(literal)));
        Check("numbers: -0, 5000.00, 5E3, 1e21, 123e-20, 1e-7", $"{Num("-0")} {Num("5000.00")} {Num("5E3")} {Num("1e21")} {Num("123e-20")} {Num("1e-7")}",
              "0 5000 5000 1e+21 1.23e-18 1e-7");
        Check("numbers: beyond a double refused, 1e400", Num("1e400"), "threw ArgumentException");
        Check("numbers: 2^53 + 1 hashes as the double 2^53 (RFC 8785)", Num("9007199254740993"), "9007199254740992");
        Check("numbers: a Currency past a double's digits hashes as its double", Num("922337203685477.5807"), "922337203685477.6");
        Check("numbers compared by decimal value: 5000 = 5000.00 = 5e3, 1.1 <> 1.10000000000000000001",
              $"{JNode.Parse("5000").DeepEquals(JNode.Parse("5000.00"))} {JNode.Parse("5000").DeepEquals(JNode.Parse("5e3"))} {JNode.Parse("1.1").DeepEquals(JNode.Parse("1.10000000000000000001"))}",
              "True True False");

        // ---- strings, nulls, what is refused ----
        Check("strings: controls as \\u00xx (lower case) or \\b\\t\\n\\f\\r; DEL, U+2028, / as they are",
              CanonicalJson.Text(JNode.Parse("\"\\u0000\\u001F\\b\\t\\n\\f\\r\\u007f\\u2028\\/\"")), "\"\\u0000\\u001f\\b\\t\\n\\f\\r\u007f\u2028/\"");
        Check("null-valued members left out, at any depth; nulls in arrays kept",
              CanonicalJson.Text(JNode.Parse("""{"b":null,"a":[null,{"c":null,"d":1}],"e":{"f":null}}""")), """{"a":[null,{"d":1}],"e":{}}""");
        Check("a lone surrogate refused, read or written", $"{Tried(() => JNode.Parse("\"\\ud800\""))} {Tried(() => CanonicalJson.Text(new JString("a\ud800")))}",
              "threw JsonException threw ArgumentException");
        Check("a member named twice refused", Tried(() => JNode.Parse("""{"a":1,"a":2}""")), "threw JsonException");
        Check("the hash: SHA-256 of the canonical UTF-8, first 8 bytes; of {} (sha256sum: 44136fa3...)",
              CanonicalJson.Hash(JNode.Parse("{ \"x\" : null }")), "44136fa355b3678a");
        Check("the hash does not depend on member order or spacing",
              CanonicalJson.Hash(JNode.Parse("""{"b":[1,2],"a":{"y":1,"x":2}}""")) == CanonicalJson.Hash(JNode.Parse("""{ "a" : { "x" : 2 , "y" : 1 } , "b" : [ 1 , 2 ] }""")), true);
    }

    // ------------------------------------------------------------------ merge patch

    private static void LogMergePatchChecks()
    {
        // ---- RFC 7386 Appendix A, every case ----
        var cases = new (string Original, string Patch, string Result)[]
        {
            ("""{"a":"b"}""", """{"a":"c"}""", """{"a":"c"}"""),
            ("""{"a":"b"}""", """{"b":"c"}""", """{"a":"b","b":"c"}"""),
            ("""{"a":"b"}""", """{"a":null}""", """{}"""),
            ("""{"a":"b","b":"c"}""", """{"a":null}""", """{"b":"c"}"""),
            ("""{"a":["b"]}""", """{"a":"c"}""", """{"a":"c"}"""),
            ("""{"a":"c"}""", """{"a":["b"]}""", """{"a":["b"]}"""),
            ("""{"a":{"b":"c"}}""", """{"a":{"b":"d","c":null}}""", """{"a":{"b":"d"}}"""),
            ("""{"a":[{"b":"c"}]}""", """{"a":[1]}""", """{"a":[1]}"""),
            ("""["a","b"]""", """["c","d"]""", """["c","d"]"""),
            ("""{"a":"b"}""", """["c"]""", """["c"]"""),
            ("""{"a":"foo"}""", "null", "null"),
            ("""{"a":"foo"}""", "\"bar\"", "\"bar\""),
            ("""{"e":null}""", """{"a":1}""", """{"e":null,"a":1}"""),
            ("[1,2]", """{"a":"b","c":null}""", """{"a":"b"}"""),
            ("{}", """{"a":{"bb":{"ccc":null}}}""", """{"a":{"bb":{}}}"""),
        };
        var wrong = new List<string>();
        foreach (var (o, p, res) in cases)
        {
            string got = MergePatch.Apply(JNode.Parse(o), JNode.Parse(p)).ToText(keepNullMembers: true);
            if (got != JNode.Parse(res).ToText(keepNullMembers: true)) wrong.Add($"{o} + {p} = {got}");
        }
        Check("RFC 7386 Appendix A: every case", wrong.Count == 0 ? $"{cases.Length} of {cases.Length}" : string.Join("; ", wrong), $"{cases.Length} of {cases.Length}");

        // ---- the diff (SAVES-0.2.md 4.3) ----
        string Diff(string a, string b) => MergePatch.Diff((JObject)JNode.Parse(a), (JObject)JNode.Parse(b)).ToText(keepNullMembers: true);
        Check("diff: nothing changed is the empty patch", Diff("""{"a":1,"b":{"c":[1,2]}}""", """{"b":{"c":[1,2]},"a":1}"""), "{}");
        Check("diff: changed and added members; a nested object's changed members only; arrays whole",
              Diff("""{"a":1,"b":{"c":1,"d":2},"e":[1,2]}""", """{"a":1,"b":{"c":1,"d":3},"e":[1,2,3],"f":"x"}"""), """{"b":{"d":3},"e":[1,2,3],"f":"x"}""");
        Check("diff: a member gone is null, in a nested object too",
              Diff("""{"a":1,"b":{"c":1,"d":2}}""", """{"b":{"c":1}}"""), """{"a":null,"b":{"d":null}}""");
        Check("diff: a change of kind writes the new value whole",
              Diff("""{"a":{"x":1},"b":[1],"c":"s"}""", """{"a":[1],"b":{"x":1},"c":{}}"""), """{"a":[1],"b":{"x":1},"c":{}}""");
        Check("diff: an object emptied writes its members' removals", Diff("""{"a":{"x":1,"y":2}}""", """{"a":{}}"""), """{"a":{"x":null,"y":null}}""");
        Check("diff: 5000 to 5000.00 is no change; one digit past a double's is one",
              $"{Diff("""{"g":5000}""", """{"g":5000.00}""")} {Diff("""{"g":123456789012345.6789}""", """{"g":123456789012345.6788}""")}",
              """{} {"g":123456789012345.6788}""");

        // ---- random trees: the patch takes the one to the other, and back is the empty patch ----
        var r = new Random(7386);
        int bad = 0, n = 3000;
        JNode tree = RandomTree(r, 0);
        for (int i = 0; i < n; i++)
        {
            var a = (JObject)new JObject(new[] { KeyValuePair.Create("t", tree) }).WithoutNullMembers();
            tree = RandomTree(r, 0, tree);
            var b = (JObject)new JObject(new[] { KeyValuePair.Create("t", tree) }).WithoutNullMembers();
            var patch = MergePatch.Diff(a, b);
            if (!MergePatch.Apply(a, patch).WithoutNullMembers().DeepEquals(b) || MergePatch.Diff(b, b).Count != 0
                || (a.DeepEquals(b) != (patch.Count == 0))) bad++;
        }
        Check($"diff then apply gives the new tree, {n} random pairs", bad, 0);
    }

    /// <summary>A random JSON tree, or (with <paramref name="from"/>) one changed a little from it.</summary>
    private static JNode RandomTree(Random r, int depth, JNode? from = null)
    {
        if (from is JObject fo && r.Next(4) != 0)
        {
            var m = fo.Members.ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
            string key = "k" + r.Next(6);
            switch (r.Next(4))
            {
                case 0: m.Remove(key); break;
                case 1: m[key] = RandomTree(r, depth + 1); break;
                default: m[key] = m.TryGetValue(key, out var old) ? RandomTree(r, depth + 1, old) : RandomTree(r, depth + 1); break;
            }
            return new JObject(m);
        }
        int kind = depth > 3 ? r.Next(5) : r.Next(7);
        switch (kind)
        {
            case 0: return JNode.Null;
            case 1: return r.Next(2) == 0 ? JNode.True : JNode.False;
            case 2: return new JNumber(new[] { "0", "1", "-1", "2.5", "2.50", "1e3", "1000", "123456789012345.6789" }[r.Next(8)]);
            case 3: return new JString(new[] { "", "a", "b", "\"q\"", "\u00e9", "\U0001F5E1" }[r.Next(6)]);
            case 4: return new JArray(Enumerable.Range(0, r.Next(3)).Select(_ => new JNumber(r.Next(3).ToString(CultureInfo.InvariantCulture))));
            case 5: return new JArray(Enumerable.Range(0, r.Next(3)).Select(_ => RandomTree(r, depth + 1)));
            default:
                var d = new Dictionary<string, JNode>(StringComparer.Ordinal);
                for (int i = r.Next(4); i > 0; i--) d["k" + r.Next(6)] = RandomTree(r, depth + 1);
                return new JObject(d);
        }
    }

    // ------------------------------------------------------------------ random saves

    /// <summary>One random change of the kinds a save makes, to the character as the game would hold it.</summary>
    private static void RandomEdit(JsonObject c, Random r)
    {
        string[] ints = { "CurHits", "CurSpellPoints", "X", "Y", "Facing", "Kills", "Age", "DungeonLevel", "Deaths", "SpellEffects", "Protection", "PoisonLevel" };
        string[] bools = { "Poisoned", "Diseased", "Levitating", "InvisibleNow", "SeeingInvisible", "LostLevel", "IsDead" };
        switch (r.Next(20))
        {
            case 0: case 1: case 2: c[ints[r.Next(ints.Length)]] = r.Next(-5, 400); break;
            case 3: c["PlaySeconds"] = (c["PlaySeconds"]?.GetValue<double>() ?? 0) + r.Next(1, 40) * 0.5; break;
            case 4: c["PlaySeconds"] = r.NextDouble() * 1e6; break;
            case 5:
                c["GoldOnHand"] = r.Next(5) switch
                {
                    0 => 123456789012345.6789m + r.Next(2) / 10000m,   // past a double's digits
                    1 => 1234.0000m,                                     // a value with a scale
                    _ => r.Next(0, 90_000) + r.Next(0, 10_000) / 10000m,
                };
                break;
            case 6: c[bools[r.Next(bools.Length)]] = r.Next(2) == 0; break;
            case 7: c["Options"]!["Hide"] = r.Next(2) == 0; if (r.Next(4) == 0) c["Options"]!.AsObject().Remove("PreloadCharacter"); break;
            case 8:
                var stats = c["Stats"]!.AsArray();
                stats[r.Next(stats.Count)] = r.Next(3, 26);
                break;
            case 9: case 10:
                var pack = c["Pack"]!.AsArray();
                int slot = r.Next(pack.Count);
                if (pack[slot] is JsonObject it && r.Next(2) == 0) it["Charges"] = r.Next(0, 10);
                else pack[slot] = r.Next(3) == 0 ? null : Item(r.Next(1, 400), r.Next(2) == 0, r.Next(0, 5));
                break;
            case 11:
                var seen = c["MonstersSeen"]!.AsObject();
                string mid = r.Next(1, 300).ToString(CultureInfo.InvariantCulture);
                seen[mid] = (seen[mid]?.GetValue<int>() ?? 0) + 1;
                break;
            case 12:
                var explored = c["Explored"]!.AsObject();
                string level = r.Next(1, 5).ToString(CultureInfo.InvariantCulture);
                if (explored[level] is not JsonArray cells) explored[level] = cells = new JsonArray();
                cells.Add(r.Next(0, 900));
                break;
            case 13:
                if (c.ContainsKey("Review")) c.Remove("Review"); else c["Review"] = "shared with dungeon.json";
                break;
            case 14: c["Area"] = r.Next(3) == 0 ? null : r.Next(-1, 200); break;   // null reads as absent
            case 15:
                c["Name"] = new[] { "Aldric", "Al \"the\" dric", "Ald\\ric", "Ald\u00e9ric", "Aldric \U0001F5E1", "Ald\u0001ric", "Ald\u2028ric" }[r.Next(7)];
                break;
            case 16:
                var comps = c["Companions"]!.AsArray();
                int cs = r.Next(comps.Count);
                if (comps[cs] is JsonObject co && r.Next(2) == 0) co["Hits"] = r.Next(0, 60);
                else comps[cs] = r.Next(2) == 0 ? null : Companion(r.Next(1, 40), r.Next(2) == 0 ? "" : "Fang", r.Next(1, 60));
                break;
            case 17:
                var g = c["Guilds"]![0]!.AsObject();
                g["Experience"] = g["Experience"]!.GetValue<long>() + r.Next(1, 5000);
                if (r.Next(10) == 0) g["Level"] = g["Level"]!.GetValue<int>() + 1;
                break;
            case 18:
                c["Inventory"] = r.Next(4) switch { 0 => null, 1 => new JsonArray(), 2 => new JsonObject { ["a"] = new JsonObject { ["b"] = 1 } }, _ => "x" };
                break;
            default:
                var bank = c["Bank"]!.AsArray();
                bank[r.Next(bank.Count)] = r.Next(2) == 0 ? null : Item(r.Next(1, 400));
                break;
        }
    }

    private static void LogRandomSaveChecks(string scratch)
    {
        foreach (var (who, id, seed, saves) in new[] { ("Aldric", "aldric000001", 1, 3000), ("Brenna", "brenna000002", 2, 1500) })
        {
            var kept = FixtureCharacterJson(who);
            string path = Path.Combine(scratch, "random", id + CharacterLog.Extension);
            var log = CharacterLog.Create(path, id, kept, "created", null, LogOptions());
            var states = new List<JNode> { JNode.From(kept).WithoutNullMembers() };
            var r = new Random(seed);
            int written = 0, unchanged = 0, wrongInMemory = 0, wrongUnchanged = 0;
            for (int i = 0; i < saves; i++)
            {
                int edits = r.Next(5) == 0 ? 0 : r.Next(1, 4);
                for (int e = 0; e < edits; e++) RandomEdit(kept, r);
                long before = new FileInfo(path).Length;
                var now = JNode.From(kept).WithoutNullMembers();
                var outcome = log.Append(kept, "random edit", "save " + i);
                if (outcome == AppendOutcome.Written) { written++; states.Add(now); }
                else
                {
                    unchanged++;
                    if (outcome != AppendOutcome.Unchanged || !now.DeepEquals(states[^1]) || new FileInfo(path).Length != before) wrongUnchanged++;
                }
                if (!log.State.DeepEquals(now)) wrongInMemory++;
            }

            // the file replayed once, each record's character against the one kept when it was written
            int k = 0, wrongReplay = 0;
            var read = LogReader.Read(File.ReadAllBytes(path), id, (entry, state) =>
            {
                if (k >= states.Count || !state.DeepEquals(states[k]) || entry.Seq != k) wrongReplay++;
                k++;
            });
            Check($"{who}: {saves} random saves, the log's character is the one kept, at every save", wrongInMemory, 0);
            Check($"{who}: the saves that changed nothing appended nothing ({unchanged} of them)", wrongUnchanged, 0);
            Check($"{who}: the file replays to the kept character at every one of its {written + 1} records",
                  $"{read.Ok} {k} {wrongReplay}", $"True {written + 1} 0");
            var reopened = CharacterLog.Open(path);
            Check($"{who}: opened again, the last character, seq and hash", $"{reopened.Status} {reopened.Log?.Seq} {reopened.Log?.State.DeepEquals(states[^1])} {reopened.Log?.Hash == CanonicalJson.Hash(states[^1])}",
                  $"Loaded {written} True True");
        }
    }

    // ------------------------------------------------------------------ torn tails

    /// <summary>A log of three records, the last one with characters of two to four bytes in UTF-8; its bytes, the end of line 2, and the states.</summary>
    private static (byte[] Bytes, int SecondEnd, JNode Second, JsonObject Next) ThreeLines(string dir, string id)
    {
        var c = FixtureCharacterJson("Cyrus");
        string path = Path.Combine(dir, id + CharacterLog.Extension);
        if (File.Exists(path)) File.Delete(path);
        var log = CharacterLog.Create(path, id, c, "created", null, LogOptions());
        c["X"] = 8; c["PlaySeconds"] = 18300.5;
        log.Append(c, "stairs");
        var second = log.State;
        int secondEnd = (int)log.Length;
        c["Name"] = "Cyr\u00fcs \u20ac \U0001F5E1"; c["CurHits"] = 77;
        log.Append(c, "item used", "Tome of \u00c9lan");
        var next = FixtureCharacterJson("Cyrus");
        next["Y"] = 3;
        return (File.ReadAllBytes(path), secondEnd, second, next);
    }

    private static void LogTornTailChecks(string scratch)
    {
        string dir = Path.Combine(scratch, "torn");
        Directory.CreateDirectory(dir);
        const string id = "torn00000003";
        var (bytes, secondEnd, second, next) = ThreeLines(dir, id);
        byte[] good = bytes[..secondEnd], last = bytes[secondEnd..];
        string path = Path.Combine(dir, id + CharacterLog.Extension);

        // the line the repairing append writes, the same each time (the clock starts afresh)
        byte[] appended;
        {
            File.WriteAllBytes(path, good);
            var log = CharacterLog.Open(path, LogOptions()).Log!;
            log.Append(next, "repair");
            appended = File.ReadAllBytes(path)[secondEnd..];
        }

        int tried = 0, ok = 0;
        var failures = new List<string>();
        void Cut(byte[] tail, string what)
        {
            tried++;
            File.WriteAllBytes(path, Cat(good, tail));
            var open = CharacterLog.Open(path, LogOptions());
            bool loaded = open.Status == LogOpenStatus.Loaded && open.Log!.Seq == 1 && open.Log.State.DeepEquals(second)
                          && open.Torn != null && open.Torn.Offset == secondEnd && open.Torn.Bytes.AsSpan().SequenceEqual(tail);
            bool repaired = loaded && open.Log!.Append(next, "repair") == AppendOutcome.Written
                            && File.ReadAllBytes(path).AsSpan().SequenceEqual(Cat(good, appended));
            var again = repaired ? CharacterLog.Open(path) : null;
            if (loaded && repaired && again!.Status == LogOpenStatus.Loaded && again.Torn == null && again.Log!.Seq == 2) ok++;
            else if (failures.Count < 5) failures.Add($"{what}: {open.Status} {open.Corruption}");
        }
        for (int k = 1; k < last.Length; k++) Cut(last[..k], $"cut at {k}");                                   // no LF at the end
        for (int k = 1; k < last.Length - 1; k++) Cut(Cat(last[..k], "\n"u8.ToArray()), $"cut at {k} with LF");  // an LF, but not JSON
        Cut(new byte[] { 0, 0, 0, 0 }, "zeros");
        Cut(new byte[] { 0, 0, 0, 0, (byte)'\n' }, "zeros and LF");
        Check($"a torn last line at every byte of its {last.Length}: loads at the record before, the next save cuts it off",
              failures.Count == 0 ? $"{ok} of {tried}" : string.Join("; ", failures), $"{tried} of {tried}");

        // the whole last line with its LF is no torn tail; without it, it is (the record is lost)
        File.WriteAllBytes(path, bytes);
        var whole = CharacterLog.Open(path);
        Check("the last line whole: three records, nothing torn", $"{whole.Status} {whole.Log?.Seq} {whole.Torn == null}", "Loaded 2 True");
        Check("the torn tail's note for crash.log",
              CharacterLog.Open(Write(path, Cat(good, last[..10]))).Torn?.Note(id),
              $"character log {id}: the last line, 10 bytes at {secondEnd}, was cut short (no LF at its end) and is set aside; the character is loaded at the record before it");

        // a first line cut short is not a torn tail: there is nothing before it to load
        int firstEnd = Array.IndexOf(bytes, (byte)'\n') + 1;
        var cutFirst = CharacterLog.Open(Write(path, bytes[..(firstEnd - 1)]));
        Check("the first and only line without its LF: corrupted, not torn", $"{cutFirst.Status} {cutFirst.Corruption?.Reason} {cutFirst.Corruption?.Line}", "Corrupt Unreadable 1");
    }

    private static string Write(string path, byte[] bytes)
    {
        File.WriteAllBytes(path, bytes);
        return path;
    }

    // ------------------------------------------------------------------ corruption

    private static void LogCorruptionChecks(string scratch)
    {
        string dir = Path.Combine(scratch, "corrupt");
        Directory.CreateDirectory(dir);
        const string id = "corrupt00004";
        var (bytes, _, _, _) = ThreeLines(dir, id);
        string path = Path.Combine(dir, id + CharacterLog.Extension);
        string text = Encoding.UTF8.GetString(bytes);
        var lines = text.Split('\n')[..3];
        string L(params string[] ls) => string.Concat(ls.Select(l => l + "\n"));
        string Flip(string line)
        {
            int at = line.IndexOf("\"hash\":\"", StringComparison.Ordinal) + 8;
            return line[..at] + (line[at] == '0' ? '1' : '0') + line[(at + 1)..];
        }

        var cases = new (string What, byte[] File, string Want)[]
        {
            ("a whole last line whose hash does not match", Encoding.UTF8.GetBytes(L(lines[0], lines[1], Flip(lines[2]))), "HashMismatch 3"),
            ("a whole last line whose change was edited", Encoding.UTF8.GetBytes(L(lines[0], lines[1], lines[2].Replace("\"CurHits\":77", "\"CurHits\":78"))), "HashMismatch 3"),
            ("a line in the middle that is not JSON", Encoding.UTF8.GetBytes(L(lines[0], "garbage", lines[1], lines[2])), "Unreadable 2"),
            ("a line in the middle cut short", Encoding.UTF8.GetBytes(L(lines[0], lines[1][..40], lines[2])), "Unreadable 2"),
            ("an empty line in the middle", Encoding.UTF8.GetBytes(L(lines[0], "", lines[1], lines[2])), "Unreadable 2"),
            ("a middle line whose hash does not match", Encoding.UTF8.GetBytes(L(lines[0], Flip(lines[1]), lines[2])), "HashMismatch 2"),
            ("a record left out (a gap in seq)", Encoding.UTF8.GetBytes(L(lines[0], lines[2])), "SeqGap 2"),
            ("a record twice", Encoding.UTF8.GetBytes(L(lines[0], lines[1], lines[1], lines[2])), "SeqGap 3"),
            ("a first line that is not JSON", Encoding.UTF8.GetBytes(L("garbage", lines[1], lines[2])), "Unreadable 1"),
            ("a first line whose hash does not match", Encoding.UTF8.GetBytes(L(Flip(lines[0]), lines[1], lines[2])), "HashMismatch 1"),
            ("a first line of Format 3", Encoding.UTF8.GetBytes(L(lines[0].Replace("\"Format\":2", "\"Format\":3"), lines[1])), "UnknownFormat 1"),
            ("a first line with no Format", Encoding.UTF8.GetBytes(L(lines[0].Replace("\"Format\":2,", ""), lines[1])), "NotARecord 1"),
            ("a first line of another Id", Encoding.UTF8.GetBytes(L(lines[0].Replace(id, "other0000005"), lines[1])), "IdMismatch 1"),
            ("a later line with an Id", Encoding.UTF8.GetBytes(L(lines[0], lines[1].Replace("{\"seq\"", "{\"Id\":\"" + id + "\",\"seq\""))), "NotARecord 2"),
            ("a member no record has", Encoding.UTF8.GetBytes(L(lines[0], lines[1].Replace("{\"seq\"", "{\"extra\":1,\"seq\""))), "NotARecord 2"),
            ("a record with no cause", Encoding.UTF8.GetBytes(L(lines[0], lines[1].Replace("\"cause\":\"stairs\",", ""))), "NotARecord 2"),
            ("a record with an empty cause", Encoding.UTF8.GetBytes(L(lines[0], lines[1].Replace("\"cause\":\"stairs\"", "\"cause\":\"\""))), "NotARecord 2"),
            ("a record whose set is not an object", Encoding.UTF8.GetBytes(L(lines[0], lines[1][..(lines[1].IndexOf("\"set\":", StringComparison.Ordinal) + 6)] + "[1]}")), "NotARecord 2"),
            ("a time that is not UTC to the millisecond", Encoding.UTF8.GetBytes(L(lines[0], System.Text.RegularExpressions.Regex.Replace(lines[1], "\\.\\d\\d\\dZ", "Z"))), "NotARecord 2"),
            ("CR LF line ends", Encoding.UTF8.GetBytes(lines[0] + "\r\n" + lines[1] + "\r\n"), "NotARecord 1"),
            ("a byte-order mark", Cat(new byte[] { 0xEF, 0xBB, 0xBF }, Encoding.UTF8.GetBytes(L(lines[0], lines[1]))), "1"),
            ("an empty file", Array.Empty<byte>(), "Empty 1"),
        };
        foreach (var (what, file, want) in cases)
        {
            File.WriteAllBytes(path, file);
            var open = CharacterLog.Open(path, LogOptions());
            string got = open.Status == LogOpenStatus.Corrupt
                ? (want == "1" ? $"{open.Corruption!.Line}" : $"{open.Corruption!.Reason} {open.Corruption.Line}") : open.Status.ToString();
            bool untouched = File.ReadAllBytes(path).AsSpan().SequenceEqual(file) && open.Log == null;
            Check($"corrupted: {what}", untouched ? got : "touched or writable", want);
        }

        // what a corrupted log still tells the tool: the records and the character before the failure
        File.WriteAllBytes(path, Encoding.UTF8.GetBytes(L(lines[0], lines[1], Flip(lines[2]))));
        var bad = CharacterLog.Open(path);
        Check("a corrupted log keeps the history before the failing record", $"{bad.Read!.Entries.Count} {bad.Read.Seq} {bad.Read.State != null}", "2 1 True");
    }

    // ------------------------------------------------------------------ the writer's guards

    private static void LogGuardChecks(string scratch)
    {
        string dir = Path.Combine(scratch, "guard");
        Directory.CreateDirectory(dir);
        const string id = "guard0000006";
        string path = Path.Combine(dir, id + CharacterLog.Extension);
        var c = FixtureCharacterJson("Dara");
        var log = CharacterLog.Create(path, id, c, "created", null, LogOptions());

        Check("a second log of the same id is refused", Tried(() => CharacterLog.Create(path, id, c, "created")), "threw IOException");
        Check("a log not named by its id is refused", Tried(() => CharacterLog.Create(Path.Combine(dir, "other.jsonl"), id, c, "created")), "threw ArgumentException");
        Check("a save without a cause is refused", $"{Tried(() => log.Append(c, ""))} {Tried(() => log.Append(c, " "))}", "threw ArgumentException threw ArgumentException");
        Check("an unchanged save: nothing written", $"{log.Append(c, "autosave")} {new FileInfo(path).Length == log.Length}", "Unchanged True");

        // a patch that does not replay is never written
        var wrongPatch = new CharacterLogOptions { Clock = LogClock(), PatchMaker = (a, b) => (JObject)JNode.Parse("""{"X":999}""") };
        var bent = CharacterLog.Open(path, wrongPatch).Log!;
        long len = new FileInfo(path).Length;
        c["X"] = 1;
        Check("a patch that does not replay to the character throws, nothing written",
              $"{Tried(() => bent.Append(c, "stairs"))} {new FileInfo(path).Length == len}", "threw InvalidOperationException True");

        // the length guard: something else changed the file
        Check("a save after a byte was added by something else: refused, file untouched",
              GuardCase(path, log, c, () => File.AppendAllText(path, "x")), "Refused True");
        log = CharacterLog.Open(Write(path, File.ReadAllBytes(path)[..^1])).Log!;
        Check("a save after the file was cut short by something else: refused",
              GuardCase(path, log, c, () => File.WriteAllBytes(path, File.ReadAllBytes(path)[..^5])), "Refused True");
        Check("refused once, refused again, compaction too", $"{log.Append(c, "autosave")} {log.Compact("daily-x.zip")} {log.RefusedBecause != null}", "Refused Refused True");
        var log2 = CharacterLog.Create(Path.Combine(dir, "guard0000007.jsonl"), "guard0000007", c, "created");
        File.Delete(log2.Path);
        c["Y"] = 2;
        Check("a save after the file was deleted: refused, not made again", $"{log2.Append(c, "autosave")} {File.Exists(log2.Path)}", "Refused False");
    }

    private static string GuardCase(string path, CharacterLog log, JsonObject c, Action meddle)
    {
        meddle();
        byte[] before = File.ReadAllBytes(path);
        c["Kills"] = (c["Kills"]!.GetValue<int>()) + 1;
        var outcome = log.Append(c, "fight won");
        return $"{outcome} {File.ReadAllBytes(path).AsSpan().SequenceEqual(before)}";
    }

    // ------------------------------------------------------------------ compaction

    private static void LogCompactionChecks(string scratch)
    {
        string dir = Path.Combine(scratch, "compact");
        Directory.CreateDirectory(dir);
        const string id = "compact00008";
        string path = Path.Combine(dir, id + CharacterLog.Extension);
        var c = FixtureCharacterJson("Elowen");
        var log = CharacterLog.Create(path, id, c, "created", null, LogOptions());
        var r = new Random(8);
        while (log.Seq < 60) { RandomEdit(c, r); log.Append(c, "random edit"); }
        long seq = log.Seq;
        string hash = log.Hash;
        var state = log.State;
        long before = log.Length;

        Check("compaction", log.Compact("daily-20261129-091500.zip"), "Compacted");
        var back = CharacterLog.Open(path);
        var first = back.Read!.Entries.Single();
        Check("compacted: one line, the last seq and hash, the same character",
              $"{back.Read.Entries.Count} {back.Log!.Seq == seq} {back.Log.Hash == hash} {back.Log.State.DeepEquals(state)}", "1 True True True");
        Check("compacted: cause and history", $"{first.Cause} {first.History}", "compacted daily-20261129-091500.zip");
        Check("compacted: smaller, the writer knows its new length, no temp file left",
              $"{log.Length < before} {log.Length == new FileInfo(path).Length} {File.Exists(path + SafeFile.TempSuffix)}", "True True False");
        c["X"] = 17;
        Check("the next save after compaction is seq + 1", $"{log.Append(c, "stairs")} {CharacterLog.Open(path).Log!.Seq - seq}", "Written 1");
        Check("compacting a log of one line: not needed", $"{log.Compact("daily-a.zip")} {log.Compact("daily-b.zip")} {CharacterLog.Open(path).Read!.Entries.Count}", "Compacted NotNeeded 1");

        // a torn tail goes with compaction
        c["Y"] = 4;
        log.Append(c, "stairs");
        File.AppendAllText(path, "{\"seq\":");
        var torn = CharacterLog.Open(path).Log!;
        Check("compacting a log with a torn tail cuts it off",
              $"{torn.Compact("daily-c.zip")} {CharacterLog.Open(path).Torn == null} {CharacterLog.Open(path).Log!.State.DeepEquals(log.State)}", "Compacted True True");

        File.AppendAllText(path, "x");
        Check("compaction after the file changed outside: refused", $"{torn.Compact("daily-d.zip")} {File.ReadAllText(path).EndsWith('x')}", "Refused True");
        Check("the size query", CharacterLog.SizeOf(path) == new FileInfo(path).Length && CharacterLog.SizeOf(Path.Combine(dir, "none.jsonl")) == 0, true);
    }

    // ------------------------------------------------------------------ determinism

    private static void LogDeterminismChecks(string scratch)
    {
        byte[] Run(string sub, bool reversed)
        {
            string dir = Path.Combine(scratch, sub);
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, "same00000009.jsonl");
            var c = FixtureCharacterJson("Aldric");
            if (reversed)
            {
                // the same character with its members put in the other way round
                var members = c.ToList();
                c.Clear();
                foreach (var (k, v) in Enumerable.Reverse(members)) c[k] = v;
            }
            var log = CharacterLog.Create(path, "same00000009", c, "created", null, LogOptions());
            var r = new Random(9);
            for (int i = 0; i < 300; i++) { RandomEdit(c, r); log.Append(c, "random edit", i.ToString(CultureInfo.InvariantCulture)); }
            return File.ReadAllBytes(path);
        }
        byte[] a = Run("det-a", false), b = Run("det-b", false), rev = Run("det-c", true);
        Check("the same saves give the same bytes", a.AsSpan().SequenceEqual(b), true);
        Check("the same saves, members in another order: the same bytes", a.AsSpan().SequenceEqual(rev), true);
    }

    // ------------------------------------------------------------------ golden lines

    private static void LogGoldenChecks(string scratch)
    {
        string dir = Path.Combine(scratch, "golden");
        Directory.CreateDirectory(dir);
        const string id = "k7m2q9x4h1za";
        string path = Path.Combine(dir, id + CharacterLog.Extension);
        var c = JsonNode.Parse("""
            {"Name":"Gold \"\u00d1\" \ud83d\udde1","Race":"Plainfolk","Stats":[15,11,12,16,10,14],"GoldOnHand":23456.5,
             "PlaySeconds":18234.5,"Options":{"Hide":false,"AutoChangeLevel":true},"Pack":[null,{"ItemId":3,"Charges":2}],
             "MonstersSeen":{"12":3},"Area":null,"X":7,"Y":11}
            """)!.AsObject();
        var log = CharacterLog.Create(path, id, c, "created", null, LogOptions());
        c["X"] = 8; c["PlaySeconds"] = 18236.0;
        log.Append(c, "autosave");
        c["Pack"]![1]!["Charges"] = 1; c["Stats"]![1] = 12;
        log.Append(c, "item used", "Tome of \"Intelligence\"");
        c["Options"]!.AsObject().Remove("Hide"); c["MonstersSeen"]!["7"] = 1; c["GoldOnHand"] = 23456.50m;
        log.Append(c, "fight won");
        var lines = File.ReadAllText(path).Split('\n');
        Check("golden: the first line", lines[0],
              """{"Format":2,"Id":"k7m2q9x4h1za","seq":0,"time":"2026-11-28T11:41:13.851Z","cause":"created","by":"0.2.0","hash":"2f1a9fed3ff137d5","set":{"GoldOnHand":23456.5,"MonstersSeen":{"12":3},"Name":"Gold \"Ñ\" 🗡","Options":{"AutoChangeLevel":true,"Hide":false},"Pack":[null,{"Charges":2,"ItemId":3}],"PlaySeconds":18234.5,"Race":"Plainfolk","Stats":[15,11,12,16,10,14],"X":7,"Y":11}}""");
        Check("golden: a step", lines[1], """{"seq":1,"time":"2026-11-28T11:41:15.101Z","cause":"autosave","hash":"d2011d8e183d097f","set":{"PlaySeconds":18236,"X":8}}""");
        Check("golden: a charge used, with a detail", lines[2],
              """{"seq":2,"time":"2026-11-28T11:41:16.351Z","cause":"item used","detail":"Tome of \"Intelligence\"","hash":"f33fee85c26850c6","set":{"Pack":[null,{"Charges":1,"ItemId":3}],"Stats":[15,12,12,16,10,14]}}""");
        Check("golden: a member removed, a dictionary entry added, gold the same value", lines[3],
              """{"seq":3,"time":"2026-11-28T11:41:17.601Z","cause":"fight won","hash":"6ee83f9abefd2d4d","set":{"MonstersSeen":{"7":1},"Options":{"Hide":null}}}""");
        Check("golden: the file ends in LF, four lines", $"{lines.Length} {lines[^1].Length}", "5 0");
        // the hashes above were checked apart from this code: sha256sum of these texts (2f1a9fed..., d2011d8e..., 6ee83f9a...)
        Check("golden: the last character's canonical text", CanonicalJson.Text(log.State),
              """{"GoldOnHand":23456.5,"MonstersSeen":{"12":3,"7":1},"Name":"Gold \"Ñ\" 🗡","Options":{"AutoChangeLevel":true},"Pack":[null,{"Charges":1,"ItemId":3}],"PlaySeconds":18236,"Race":"Plainfolk","Stats":[15,12,12,16,10,14],"X":8,"Y":11}""");
    }
}

public static partial class SelfCheckProbe
{
    /// <summary>
    /// A party saved for one member's change (a store sale): the member changed takes one record, a
    /// member unchanged none, and its file is not touched; a member found unchanged and then changed is
    /// written again, and so is one changed back. The shortcut (CharacterFiles: the bytes the log last
    /// took) answers Unchanged only where the full merge patch would have been empty.
    /// </summary>
    private static void LogSkipUnchangedChecks(string scratch)
    {
        string saves = Directory.CreateDirectory(Path.Combine(scratch, "skip-unchanged")).FullName;
        Mordor.Core.Storage.CharacterFiles.ForgetAll();
        var ana = Character.Create("Ana", RaceData.All[0], Alignment.Neutral, Sex.Female, new[] { 12, 12, 12, 12, 12, 12 });
        var bo = Character.Create("Bo", RaceData.All[0], Alignment.Neutral, Sex.Male, new[] { 12, 12, 12, 12, 12, 12 });
        ana.Save(saves, SaveCause.Created);
        bo.Save(saves, SaveCause.Created);
        var folder = new SaveFolder(saves);
        string pa = folder.CharacterFile(ana.Id!), pb = folder.CharacterFile(bo.Id!);
        int Lines(string p) => File.ReadAllLines(p).Length;
        byte[] boBytes = File.ReadAllBytes(pb);
        int anaLines = Lines(pa);
        ana.Kills += 1;
        bool all = new Party(ana, bo).TrySaveAll(saves, SaveCause.Store);
        Check("a party saved for one member's change: saved, that member's log one record more, the other's file the same bytes",
              (all, Lines(pa) - anaLines, File.ReadAllBytes(pb).AsSpan().SequenceEqual(boBytes)), (true, 1, true));
        Check("...the unchanged member saved again: Unchanged, its file still the same bytes",
              (Mordor.Core.Storage.CharacterFiles.Save(bo, saves, SaveCause.Store), File.ReadAllBytes(pb).AsSpan().SequenceEqual(boBytes)), (AppendOutcome.Unchanged, true));
        int boLines = Lines(pb);
        bo.Kills += 1;
        Check("...then changed: written, one record more", (Mordor.Core.Storage.CharacterFiles.Save(bo, saves, SaveCause.Store), Lines(pb) - boLines), (AppendOutcome.Written, 1));
        bo.Kills -= 1;
        Check("...and changed back: written again (not taken for the bytes of an older save)", (Mordor.Core.Storage.CharacterFiles.Save(bo, saves, SaveCause.Store), Lines(pb) - boLines), (AppendOutcome.Written, 2));
        Mordor.Core.Storage.CharacterFiles.ForgetAll();
        var reread = Character.Load(pb);
        Check("...read back by the game: as last saved", reread.Kills, bo.Kills);
    }
}
