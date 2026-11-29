using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Mordor.Core;
using Mordor.Core.Import;
using Mordor.Core.Storage;
using Mordor.Fixtures;

public static partial class SelfCheckProbe
{
    /// <summary>
    /// The down-conversion (the 0.2.0 saves redesign, step 11; docs/design/SAVES-0.2.md 10.3 and 12):
    /// the original-Mordor fixture (tests/fixtures/original-data.zip) read by <see cref="OriginalReader"/>
    /// and written by <see cref="OriginalWriter"/> back to an original DATA folder - every world file byte for byte the
    /// fixture's, each character record differing only in the fields the original works out, every
    /// field the port keeps read back equal, a second write identical to the first; a character
    /// record's golden bytes; <see cref="V01Writer"/> on the 0.1.8 fixture - the world files byte for
    /// byte 0.1.8's own, each character 0.1.8's file but for its read-only members, the folder read
    /// by the current 0.1 reader; the rename prompts of both writers, reason by reason; the source
    /// untouched; a destination that is not empty refused. The FixtureGame's tables for the section,
    /// the game folder's again after it. Only scratch folders are written.
    /// </summary>
    private static void DownConversionChecks(string dir)
    {
        Console.WriteLine("\nthe down-conversion: the 0.1 and original writers (V01Writer, OriginalWriter)");
        string zOrig = PortTree.At("tests", "fixtures", OriginalDataFixture.FileName), z18 = PortTree.At("tests", "fixtures", "saves-0.1.8.zip");
        Check("down-conversion: the original and 0.1.8 fixtures are in the tree", File.Exists(zOrig) && File.Exists(z18), true);
        if (!File.Exists(zOrig) || !File.Exists(z18)) return;
        string scratch = Path.Combine(Path.GetTempPath(), "OpenDejenol-downconv-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            string game = Path.Combine(scratch, "game");
            FixtureGame.Write(game);
            Mdata1.LoadFrom(game); RaceData.LoadFrom(game); GuildData.LoadFrom(game);
            var t = OriginalTables.FromGameFolder(game);
            OriginalRoundTripChecks(zOrig, t, scratch);
            GoldenRecordChecks(t);
            RenamePromptChecks();
            V01WriterChecks(z18, scratch);
            V01ToOriginalChecks(z18, t, scratch);
        }
        finally
        {
            Mdata1.LoadFrom(dir); RaceData.LoadFrom(dir); GuildData.LoadFrom(dir);
            try { if (Directory.Exists(scratch)) Directory.Delete(scratch, true); } catch { }
        }
    }

    private static void OriginalRoundTripChecks(string zip, OriginalTables t, string scratch)
    {
        string data = Path.Combine(scratch, "original-data");
        Unpack(zip, data);
        string before = TreeState(data);
        var w = OriginalReader.Read(data, t);
        w.AssignIds(CharacterIdSource.Seeded(11));
        var id = w.Characters.Where(c => c.Id != null).ToDictionary(c => c.Name, c => c.Id!);

        // ---- the rename prompts first: nothing written
        string o1 = Path.Combine(scratch, "original-out-1");
        var refused = OriginalWriter.Write(w, o1, t);
        Check("OriginalWriter: Bob and bob, and the 0x81 name, need a new name, with their reasons; nothing written, exit code 3",
              $"{refused.Status} {refused.ExitCode} {Directory.Exists(o1)} | " + string.Join(" | ", refused.Renames.OrderBy(r => r.Name, StringComparer.Ordinal).Select(r => $"{r.Name}: {r.Reason}")),
              "RenamesNeeded 3 False | Bob: it is the same name as \"bob\" ignoring case: the original loads a character by its name ignoring case (fn04CD), so only one would load"
              + " | Ghast\u0081: it has a character the original's code page, Windows-1252, has not: U+0081"
              + " | bob: it is the same name as \"Bob\" ignoring case: the original loads a character by its name ignoring case (fn04CD), so only one would load");

        // the raiser's name after a raise offer is turned down is " " (MAINMOD2.BAS:3058-3066): in the
        // original's space-padded String * 30 that is no name, so the read-back takes it as "" (found 2026-11-29)
        var raised = w.Characters.First(c => c.Character != null).Character!;
        string raisedWas = raised.RaisedBy;
        raised.RaisedBy = " ";
        string spaced = OriginalWriter.PortFields(raised, raised.Name, s => s);
        raised.RaisedBy = "";
        Check("OriginalWriter: a raiser's name of one space compares as no name, as the original holds it", spaced == OriginalWriter.PortFields(raised, raised.Name, s => s), true);
        raised.RaisedBy = raisedWas;

        // ---- with the renames: written, read back, verified
        var opts = new ConversionOptions();
        Check("--rename id=name is taken; text without = is not", $"{opts.AddRename(id["bob"] + "=Robin")} {opts.AddRename("nonsense")}", "True False");
        opts.Renames[id["Ghast\u0081"]] = "Ghast";
        string o2 = Path.Combine(scratch, "original-out-2");
        var done = OriginalWriter.Write(w, o2, t, opts);
        Check("OriginalWriter: written and verified against the model (exit code 0)",
              $"{done.Status} {done.ExitCode} {string.Join(" | ", done.Mismatches)}", "Done 0 ");
        Check("OriginalWriter: the ten DATA files", string.Join(" ", done.Written.Order(StringComparer.Ordinal)),
              "MDATA10.MDR MDATA12.MDR MDATA13.MDR MDATA14.MDR MDATA15.MDR MDATA4.MDR MDATA6.MDR MDATA7.MDR MDATA8.MDR MDATA9.MDR");
        Check("OriginalWriter: the renames said, the source untouched", $"{string.Join(", ", done.Renamed.Select(r => r.To).Order(StringComparer.Ordinal))} {TreeState(data) == before}", "Ghast, Robin True");
        var fixture = OriginalDataFixture.Entries(zip);
        byte[] Out(string f) => File.ReadAllBytes(Path.Combine(o2, f));
        Check("OriginalWriter: MDATA6, 7, 8, 9, 10, 13, 14 and 15 byte for byte the fixture's",
              string.Join(" ", new[] { "MDATA6.MDR", "MDATA7.MDR", "MDATA8.MDR", "MDATA9.MDR", "MDATA10.MDR", "MDATA13.MDR", "MDATA14.MDR", "MDATA15.MDR" }
                  .Where(f => !Out(f).AsSpan().SequenceEqual(fixture[f]))), "");
        var m12 = Out("MDATA12.MDR");
        string Group(int g) => string.Join(",", Enumerable.Range(0, 4).Select(k => VbFile.VarString(m12, (2 + g * 4 + k - 1) * VbLayout.PartiesLen, out _)));
        Check("OriginalWriter: MDATA12 the two parties (bob's under the copy's name), the forgotten blank group not kept; Aldric's group byte for byte the fixture's",
              $"{BitConverter.ToInt16(m12, 0)} {Group(0)} | {Group(1)} {m12.Length} {m12.AsSpan(0, VbLayout.PartiesLen * 5).SequenceEqual(fixture["MDATA12.MDR"].AsSpan(0, VbLayout.PartiesLen * 5).ToArray().Select((b, i) => i == 0 ? (byte)2 : b).ToArray())}",
              $"2 Aldric,Bob,Œlwyn, | Robin,Tam’s Kin,, {8 * VbLayout.PartiesLen + 2} True");
        var a = Out("MDATA4.MDR");
        Check("OriginalWriter: MDATA4 stamped 1.1, counting six, its records 3 to 9 (Ghost past the count not written)",
              $"{VbFile.VarString(a, 0, out _)} {BitConverter.ToInt16(a, VbLayout.CharactersLen)} {a.Length == 8 * VbLayout.CharactersLen + VbLayout.Character.Size}", "1.1 6 True");
        Check("OriginalWriter: each record differs from the fixture's only in what the original works out, the renames, M5962 and a put-down body",
              string.Join(" | ", Enumerable.Range(3, 7).Select(rec => $"{rec}: {string.Join(" ", RecordDifferences(a, fixture["MDATA4.MDR"], rec))}")),
              "3: M586D(0) GuildsJoined(0).Att GuildsJoined(0).Def M5700 M5970 M5997(0)"
              + " | 4: " + string.Join(" ", RecordDifferences(BlankLike(fixture["MDATA4.MDR"], 4), fixture["MDATA4.MDR"], 4))
              + " | 5: Resistances(0) Resistances(1) Resistances(4) Resistances(5) Resistances(8) Resistances(9) M5970"
              + " | 6: Resistances(2) Resistances(3) Resistances(6) M5970"
              + " | 7: Name M5962 M5970"
              + " | 8: GuildsJoined(0).M579B GuildsJoined(0).Att GuildsJoined(0).Def M5943 M5962 M5970"
              + " | 9: Name Resistances(0) Resistances(1) Resistances(4) Resistances(5) Resistances(8) Resistances(9) M5962 M5970");
        Check("OriginalWriter: a deleted record is the original's blank - the name thirty spaces - and nothing of what it held",
              $"{System.Text.Encoding.ASCII.GetString(a, 3 * VbLayout.CharactersLen, 30) == new string(' ', 30)} {a.AsSpan(3 * VbLayout.CharactersLen + 30, VbLayout.Character.Size - 30).IndexOfAnyExcept((byte)0)}",
              "True -1");
        Check("OriginalWriter: the derived fields as the original holds them: Aldric's sword in M5997(0) and M586D(0), one hand, Œlwyn's Tallkin resistances",
              $"{BitConverter.ToInt16(a, 2 * VbLayout.CharactersLen + VbLayout.Character.OffsetOf("M5997(0)"))} {BitConverter.ToInt16(a, 2 * VbLayout.CharactersLen + VbLayout.Character.OffsetOf("M586D(0)"))} "
              + $"{BitConverter.ToInt16(a, 2 * VbLayout.CharactersLen + VbLayout.Character.OffsetOf("M5700"))} {BitConverter.ToInt16(a, 4 * VbLayout.CharactersLen + VbLayout.Character.OffsetOf("Resistances(0)"))}",
              "3 1 1 30");

        // ---- read back, and written again: the same bytes (the writer is a fixed point of read and write)
        var back = OriginalReader.Read(o2, t.Items, t.Monsters);
        back.AssignIds(CharacterIdSource.Seeded(12));
        string o3 = Path.Combine(scratch, "original-out-3");
        var again = OriginalWriter.Write(back, o3, t);
        Check("OriginalWriter: what it wrote, read and written again, needs no rename and is the same, file for file",
              $"{again.Status} " + string.Join(" ", done.Written.Where(f => !File.ReadAllBytes(Path.Combine(o3, f)).AsSpan().SequenceEqual(Out(f)))), "Done ");
        Check("OriginalWriter: every character field the port keeps equal after the round trip (OriginalWriter.Compare)",
              string.Join(" | ", OriginalWriter.Compare(w, w.Characters.Where(c => c.Id != null).ToList(),
                  w.Characters.Where(c => c.Id != null).ToDictionary(c => c.Id!, c => c.Id == id["bob"] ? "Robin" : c.Id == id["Ghast\u0081"] ? "Ghast" : c.Name),
                  done.Renamed, back)), "");
        Check("OriginalWriter: the losses said: the forgotten party group aside, the ids not carried",
              done.Notes.Any(n => n.Contains("ids are not carried")), true);

        // ---- the same original world to 0.1: Ghast's 0x81 is a name 0.1 can store, Bob and bob still collide
        string v1 = Path.Combine(scratch, "original-to-v01");
        var toV01 = V01Writer.Write(w, v1, opts);
        Check("original to 0.1: with the same renames, written and verified; bob's copy is Robin.json",
              $"{toV01.Status} {string.Join(" | ", toV01.Mismatches)} {File.Exists(Path.Combine(v1, "Robin.json"))} {File.Exists(Path.Combine(v1, "Ghast.json"))}", "Done  True True");

        // ---- a destination that is not empty is refused, and left as it was
        string full = Path.Combine(scratch, "not-empty");
        Directory.CreateDirectory(full);
        File.WriteAllText(Path.Combine(full, "keep.txt"), "mine");
        string threw = "";
        try { OriginalWriter.Write(w, full, t, opts); } catch (IOException e) { threw = e.Message.Contains("not empty") ? "refused" : e.Message; }
        string threw01 = "";
        try { V01Writer.Write(w, full, opts); } catch (IOException e) { threw01 = e.Message.Contains("not empty") ? "refused" : e.Message; }
        Check("both writers refuse a folder that is not empty, and leave it as it was",
              $"{threw} {threw01} {string.Join(",", Directory.GetFileSystemEntries(full).Select(Path.GetFileName))} {File.ReadAllText(Path.Combine(full, "keep.txt"))}", "refused refused keep.txt mine");
    }

    /// <summary>The MDATA4 record <paramref name="rec"/> of a file, blanked as the original's delete blanks a name and the writer writes a deleted slot.</summary>
    private static byte[] BlankLike(byte[] file, int rec)
    {
        var copy = (byte[])file.Clone();
        Array.Clear(copy, (rec - 1) * VbLayout.CharactersLen, VbLayout.Character.Size);
        Array.Fill(copy, (byte)' ', (rec - 1) * VbLayout.CharactersLen, 30);
        return copy;
    }

    /// <summary>Every leaf field of a VB type with its offset and size: <c>Pack(3).Id</c>, ...</summary>
    private static IEnumerable<(string Path, int Offset, int Size)> Leaves(VbType t, string prefix = "", int at = 0)
    {
        foreach (var f in t.Fields)
            for (int i = 0; i < f.Count; i++)
            {
                string p = prefix + f.Name + (f.Upper >= 0 ? $"({i})" : "");
                int o = at + f.Offset + i * f.ElementSize;
                if (f.Kind == VbKind.Udt) foreach (var x in Leaves(f.Type!, p + ".", o)) yield return x;
                else yield return (p, o, f.ElementSize);
            }
    }

    /// <summary>The fields of MDATA4 record <paramref name="rec"/> that differ between two files.</summary>
    private static List<string> RecordDifferences(byte[] a, byte[] b, int rec) =>
        Leaves(VbLayout.Character).Where(l =>
        {
            int at = (rec - 1) * VbLayout.CharactersLen + l.Offset;
            return at + l.Size <= a.Length && at + l.Size <= b.Length && !a.AsSpan(at, l.Size).SequenceEqual(b.AsSpan(at, l.Size));
        }).Select(l => l.Path).ToList();

    // ------------------------------------------------------------------ a character record's golden bytes

    private static void GoldenRecordChecks(OriginalTables t)
    {
        var c = new Character
        {
            Name = "Golden", Race = RaceData.All[0].Name, Alignment = Alignment.Good, Sex = Sex.Female, Age = 6000,
            Stats = new[] { 14, 10, 11, 12, 9, 13 }, MaxHits = 20, CurHits = 18, CurSpellPoints = 4, DungeonLevel = 1, X = 4, Y = 6, Facing = 2, Area = 3,
            GoldOnHand = VbCurrency.FromRaw(12345678), GoldInBank = 500, Password = "pw", Kills = 7, PlaySeconds = 90.5, CreatedOn = 46000,
            Guilds = new List<GuildMembership> { new() { Guild = GuildData.All[0].Name, Level = 3, Experience = 777 } },
        };
        c.StatMax = (int[])RaceData.All[0].Max.Clone();
        c.PutInSlot(1, new InventorySlot { ItemId = t.Items[2].Id, Equipped = true, Known = IdLevel.All });
        var notes = new List<string>();
        byte[] r = OriginalWriter.CharacterRecord(c, "Golden", 3, t, notes);
        var ty = VbLayout.Character;
        short I(string p) => BitConverter.ToInt16(r, ty.OffsetOf(p));
        float S(string p) => BitConverter.ToSingle(r, ty.OffsetOf(p));
        long C(string p) => BitConverter.ToInt64(r, ty.OffsetOf(p));
        Check("golden record: 2887 bytes, the name padded with spaces, no note",
              $"{r.Length} [{System.Text.Encoding.ASCII.GetString(r, 0, 30)}] {notes.Count}", $"2887 [Golden{new string(' ', 24)}] 0");
        Check("golden record: race, alignment, sex, age, X and Y 1-based, facing, area, spell points",
              $"{I("RaceIndex")} {I("Alignment")} {I("M5829")} {S("Age")} {I("X")} {I("Y")} {I("Facing")} {I("M59BB")} {I("SpellPoints")}", "0 0 1 6000 5 7 2 3 4");
        Check("golden record: Currency gold, bank and experience; the guild's level, its slot's experience too",
              $"{C("Gold")} {C("BankGold")} {C("M579B")} {I("GuildsJoined(0).Level")} {C("GuildsJoined(0).M579B")}", "12345678 5000000 7770000 3 7770000");
        Check("golden record: the shortsword in Pack(1): its Att, Ref, Id, equipped (mc0192 = 1), ID level counted down to 0",
              $"{I("Pack(1).Att")} {I("Pack(1).Ref")} {I("Pack(1).Id")} {I("Pack(1).Equipped")} {I("Pack(1).IdLevel")} {I("M5997(0)")} {I("M5700")}",
              $"{t.Items[2].Att} 2 {t.Items[2].Id} 1 0 2 1");
        Check("golden record: Att/Def the base, the stats, the guild and the sword; the guild's own A/D as Singles",
              $"{S("Att")} {S("Def")} {S("GuildsJoined(0).Att")} {S("GuildsJoined(0).Def")}",
              $"{Rules.BaseAD + Rules.StatsAD(c.Stats) + Rules.GuildAD(GuildData.All[0].Name, 3).att + t.Items[2].Att} {Rules.BaseAD + Rules.StatsAD(c.Stats) + Rules.GuildAD(GuildData.All[0].Name, 3).def + t.Items[2].Def} "
              + $"{Rules.GuildADSingle(GuildData.All[0].Name, 3).att} {Rules.GuildADSingle(GuildData.All[0].Name, 3).def}");
        Check("golden record: the password and the companions' empty names in spaces, the raiser's name NULs, M5962 the record, M5970 fn13ED",
              $"[{System.Text.Encoding.ASCII.GetString(r, ty.OffsetOf("M594C"), 10)}] [{System.Text.Encoding.ASCII.GetString(r, ty.OffsetOf("Companions(0).Name"), 15)}] {I("Companions(0).Ref")} "
              + $"{r.AsSpan(ty.OffsetOf("M58F9"), 30).IndexOfAnyExcept((byte)0)} {I("M5962")} {BitConverter.ToInt32(r, ty.OffsetOf("M5970")) == c.ExperienceCap()}",
              $"[pw        ] [{new string(' ', 15)}] -1 -1 3 True");
        Check("golden record: the whole record's SHA-256 (a change to the layout or a field's rule shows here)",
              Convert.ToHexString(SHA256.HashData(r))[..16], "65B0F0116059C0CB");
    }

    // ------------------------------------------------------------------ the rename prompts, reason by reason

    private static void RenamePromptChecks()
    {
        static string Needs(Func<IReadOnlyDictionary<string, string>, List<RenameNeeded>> needs, params string[] names) =>
            string.Join(" | ", needs(names.Select((n, i) => (n, i)).ToDictionary(x => $"id{x.i}", x => x.n)).Select(r => $"{r.Name}: {r.Reason}"));
        Check("0.1 rename prompt: a name whose file name would be empty",
              Needs(V01Writer.NamesNeeded, "???", "Ann"), "???: its 0.1 file name would be empty: every character of the name is one a file name may not have");
        Check("0.1 rename prompt: two names of one file name, ignoring case (Bob, bob; Who? and Who)",
              Needs(V01Writer.NamesNeeded, "Bob", "bob", "Who?", "Who"),
              "Bob: its 0.1 file, Bob.json, is also \"bob\"'s, ignoring case: 0.1 keeps one file a name | bob: its 0.1 file, bob.json, is also \"Bob\"'s, ignoring case: 0.1 keeps one file a name"
              + " | Who?: its 0.1 file, Who.json, is also \"Who\"'s, ignoring case: 0.1 keeps one file a name | Who: its 0.1 file, Who.json, is also \"Who?\"'s, ignoring case: 0.1 keeps one file a name");
        Check("0.1 rename prompt: the names of 0.1's own files - a world file, the marker, a level, a party, a mod",
              Needs(V01Writer.NamesNeeded, "Roster", "saves-format", "dungeon-03", "party-Ann", "kaizen", "icloudsaves"),
              "Roster: its 0.1 file, Roster.json, is one of the world's files | saves-format: its 0.1 file, saves-format.json, is one of the world's files"
              + " | dungeon-03: its 0.1 file, dungeon-03.json, is a dungeon level's file | party-Ann: its 0.1 file, party-Ann.json, is a remembered party's file"
              + " | kaizen: its 0.1 file, kaizen.json, is a bundled mod's file | icloudsaves: its 0.1 file, icloudsaves.json, is a bundled mod's file");
        Check("0.1 rename prompt: names 0.1 stored as they were need none (a quote, a zero-width space, 31 characters, an emoji)",
              Needs(V01Writer.NamesNeeded, "Sa\"ra", "Ze​ro", "Abcdefghijklmnopqrstuvwxyzabcde", "Fam\U0001F468‍\U0001F469"), "");
        Check("original rename prompt: a character outside 1252, an undefined byte's, more than 30 bytes, a |, a \", a space at the end, Bob and BOB",
              Needs(OriginalWriter.NamesNeeded, "Жан", "Ghast\u0081", "Abcdefghijklmnopqrstuvwxyzabcde", "A|B", "Sa\"ra", "Trail ", "Bob", "BOB", "Café’s"),
              "Жан: it has characters the original's code page, Windows-1252, has not: Ж (U+0416) а (U+0430) н (U+043D)"
              + " | Ghast\u0081: it has a character the original's code page, Windows-1252, has not: U+0081"
              + " | Abcdefghijklmnopqrstuvwxyzabcde: it is 31 bytes in Windows-1252, longer than the original's 30 (Name As String * 30)"
              + " | A|B: it has a |, which the original refuses in a name (CHARCREA.BAS:129)"
              + " | Sa\"ra: it has a \", which the original's name box does not take (CHARCREA.BAS:420-424)"
              + " | Trail : it ends in a space, which the original's fixed-length name drops"
              + " | Bob: it is the same name as \"BOB\" ignoring case: the original loads a character by its name ignoring case (fn04CD), so only one would load"
              + " | BOB: it is the same name as \"Bob\" ignoring case: the original loads a character by its name ignoring case (fn04CD), so only one would load");
        var names = new Dictionary<string, string> { ["a"] = "Bob", ["b"] = "bob" };
        Check("a new name is held to the name rules, to the others in the copy, and to the target's rules",
              $"{V01Writer.RefuseName("b", "BOB", names)} | {V01Writer.RefuseName("b", "kaizen", names)} | {V01Writer.RefuseName("b", " Rob", names)} | {OriginalWriter.RefuseName("b", "Ж", names)} | {V01Writer.RefuseName("b", "Robin", names) ?? "ok"}",
              "another character in the copy is called \"Bob\" | its 0.1 file, kaizen.json, is a bundled mod's file | it is not as a name is stored (\"Rob\": trimmed, NFC)"
              + " | it has a character the original's code page, Windows-1252, has not: Ж (U+0416) | ok");
        var asked = new List<string>();
        var (final, still, _) = Conversion.ResolveNames(names, V01Writer.NamesNeeded, V01Writer.RefuseName,
            new ConversionOptions { Ask = r => { asked.Add(r.Name); return r.Name == "Bob" ? "Bobby" : null; } });
        Check("the prompt asks one at a time; renaming Bob leaves bob nothing to need",
              $"{string.Join(",", asked)} {final["a"]} {final["b"]} {still.Count}", "Bob Bobby bob 0");
    }

    // ------------------------------------------------------------------ 0.1

    private static void V01WriterChecks(string z18, string scratch)
    {
        string zipBefore = ZipState(z18);
        var w = V01Reader.Read(z18);
        w.AssignIds(CharacterIdSource.Seeded(21));
        var id = w.Characters.Where(c => c.Id != null).ToDictionary(c => c.Name, c => c.Id!);
        string d1 = Path.Combine(scratch, "v01-out-1");
        var refused = V01Writer.Write(w, d1);
        Check("V01Writer on the 0.1.8 fixture: Bob and bob, and kaizen (the Kaizen mod's file), need a new name; nothing written",
              $"{refused.Status} {refused.ExitCode} {Directory.Exists(d1)} | " + string.Join(" | ", refused.Renames.OrderBy(r => r.Name, StringComparer.Ordinal).Select(r => $"{r.Name}: {r.Reason}")),
              "RenamesNeeded 3 False | Bob: its 0.1 file, Bob.json, is also \"bob\"'s, ignoring case: 0.1 keeps one file a name"
              + " | bob: its 0.1 file, bob.json, is also \"Bob\"'s, ignoring case: 0.1 keeps one file a name | kaizen: its 0.1 file, kaizen.json, is a bundled mod's file");
        var opts = new ConversionOptions();
        opts.Renames[id["bob"]] = "Robert";
        opts.Renames[id["kaizen"]] = "Kai";
        string d2 = Path.Combine(scratch, "v01-out-2");
        var done = V01Writer.Write(w, d2, opts);
        Check("V01Writer: written, read back by the 0.1 reader and verified (exit code 0)", $"{done.Status} {done.ExitCode} {string.Join(" | ", done.Mismatches)}", "Done 0 ");
        Check("V01Writer: the fixture untouched", ZipState(z18) == zipBefore, true);
        Check("V01Writer: the current game takes the folder for a 0.1 one, every file written its own",
              $"{new SaveFolder(d2).Detect()} {SaveFolder.V01.OwnEntries(d2).SequenceEqual(done.Written.Order(StringComparer.Ordinal))}", "V01 True");
        Check("V01Writer: the world files byte for byte 0.1.8's own (automap, the single dungeon.json, Library, Hall, store, pens, guildmasters, guild log, marker, Aldric's party)",
              string.Join(" ", new[] { "automap.json", "dungeon.json", "library.json", "records.json", "store.json", "confinement.json", "guildmasters.json", "MDATA9.MDR", "saves-format.json", "party-Aldric.json" }
                  .Where(f => !File.Exists(Path.Combine(d2, f)) || !File.ReadAllBytes(Path.Combine(d2, f)).AsSpan().SequenceEqual(w.Entries[f]))), "");
        Check("V01Writer: the roster by name, Broken (unreadable) a blank slot, the characters it had no record of after it",
              string.Join(",", JsonSerializer.Deserialize<List<string>>(File.ReadAllText(Path.Combine(d2, "roster.json")))!),
              "Aldric,Brenna,Cyrus,Dara,Elowen,,Who?,Sa\"ra,Ze​ro,Fam\U0001F468‍\U0001F469‍\U0001F467,Crashland,Abcdefghijklmnopqrstuvwxyzabcde,Kai,Bob,,Robert");
        // each character 0.1.8's own file but for its read-only members
        var odd = new List<string>();
        var dropped = new HashSet<string>(StringComparer.Ordinal);
        foreach (var c in w.Characters.Where(c => c.Id != null))
        {
            string name = c.Id == id["bob"] ? "Robert" : c.Id == id["kaizen"] ? "Kai" : c.Name;
            var mine = JsonNode.Parse(File.ReadAllText(Path.Combine(d2, SaveFolder.V01.CharacterFileName(name))))!.AsObject();
            var theirs = JsonNode.Parse(w.Entries[c.FileName])!.AsObject();
            Prune(theirs, mine, dropped);
            theirs["Name"] = name;
            if (theirs.ToJsonString() != mine.ToJsonString()) odd.Add(c.FileName);
        }
        Check("V01Writer: each character is 0.1.8's file field for field, but for read-only members 0.1.8 never read back",
              $"{string.Join(",", odd)} [{string.Join(",", dropped.Where(d => !V01Writer.ComputedMembers.Contains(d)))}]", " []");
        Check("V01Writer: the parties by name; Gone's party went with Gone, who is no character",
              string.Join(" ", Directory.GetFiles(d2, "party-*").Select(Path.GetFileName).Order(StringComparer.Ordinal)), "party-Aldric.json");
        Check("V01Writer: the losses said: Broken not written, the ids, the mods' data and the source's other files not carried",
              $"{done.Notes.Count(n => n.StartsWith("Broken.json is not written"))} {done.Notes.Any(n => n.Contains("ids are not carried"))} "
              + $"{done.Notes.Any(n => n.StartsWith("the mods' data is not carried") && n.Contains("kaizen.json"))} {done.Notes.Any(n => n.StartsWith("not carried") && n.Contains("last-good/"))}",
              "1 True True True");

        // read back: the same world by name, ids aside
        var back = V01Reader.Read(d2);
        back.AssignIds(CharacterIdSource.Seeded(22));
        string Chars(SaveWorld x, Func<string, string> rename) => string.Join("\n", x.Characters.Where(c => c.Character != null).OrderBy(c => rename(c.Name), StringComparer.Ordinal)
            .Select(c => { var n = JsonSerializer.SerializeToNode(c.Character)!.AsObject(); n.Remove("Id"); n.Remove("CarryingCharacterId"); n["Name"] = rename(c.Name); return n.ToJsonString(); }));
        Check("V01Writer: read back, every character equal by name (the renamed under their new names), ids aside",
              TextHash(Chars(back, n => n)), TextHash(Chars(w, n => n == "bob" ? "Robert" : n == "kaizen" ? "Kai" : n)));
        Check("V01Writer: read back, the shared world equal (the mods' files and the marker aside)",
              TextHash(JsonSerializer.Serialize(new { a = back.Automap?.ToV01Json(), d = back.Dungeon == null ? null : V01Writer.DungeonJson(back.Dungeon), l = back.Library?.ToV01Json(), r = back.Records?.ToV01Json(),
                                                     s = back.Store?.ToV01Json(), c = back.Confinement?.ToV01Json(), g = GuildmastersV01(back.Guildmasters), log = back.GuildLog })),
              TextHash(JsonSerializer.Serialize(new { a = w.Automap?.ToV01Json(), d = w.Dungeon == null ? null : V01Writer.DungeonJson(w.Dungeon), l = w.Library?.ToV01Json(), r = w.Records?.ToV01Json(),
                                                     s = w.Store?.ToV01Json(), c = w.Confinement?.ToV01Json(), g = GuildmastersV01(w.Guildmasters), log = w.GuildLog })));
    }

    /// <summary>Every member of <paramref name="theirs"/> that <paramref name="mine"/> has not, at any depth, removed and named.</summary>
    private static void Prune(JsonNode? theirs, JsonNode? mine, HashSet<string> dropped)
    {
        if (theirs is JsonObject to && mine is JsonObject mo)
        {
            foreach (var k in to.Select(p => p.Key).ToList())
            {
                if (!mo.ContainsKey(k)) { dropped.Add(k); to.Remove(k); }
                else Prune(to[k], mo[k], dropped);
            }
        }
        else if (theirs is JsonArray ta && mine is JsonArray ma)
            for (int i = 0; i < Math.Min(ta.Count, ma.Count); i++) Prune(ta[i], ma[i], dropped);
    }

    /// <summary>guildmasters.json's text with no ids, as 0.1 holds it.</summary>
    private static string? GuildmastersV01(Guildmasters? gm)
    {
        if (gm == null) return null;
        var copy = Guildmasters.FromJson(gm.ToV01Json());
        foreach (var h in copy.Held.Values) if (h != null) h.Id = null;
        return copy.ToV01Json();
    }

    /// <summary>The 0.1.8 world written as an original DATA folder: the 0.1 hard cases are names the original cannot hold.</summary>
    private static void V01ToOriginalChecks(string z18, OriginalTables t, string scratch)
    {
        var w = V01Reader.Read(z18);
        w.AssignIds(CharacterIdSource.Seeded(31));
        string dest = Path.Combine(scratch, "v01-to-original");
        var refused = OriginalWriter.Write(w, dest, t);
        Check("0.1 to original: the names the original cannot hold, each with its reason",
              string.Join(" | ", refused.Renames.OrderBy(r => r.Name, StringComparer.Ordinal).Select(r => $"{r.Name}: {r.Reason}")),
              "Abcdefghijklmnopqrstuvwxyzabcde: it is 31 bytes in Windows-1252, longer than the original's 30 (Name As String * 30)"
              + " | Bob: it is the same name as \"bob\" ignoring case: the original loads a character by its name ignoring case (fn04CD), so only one would load"
              + " | Fam\U0001F468‍\U0001F469‍\U0001F467: it has characters the original's code page, Windows-1252, has not: \U0001F468 (U+1F468) U+200D \U0001F469 (U+1F469) \U0001F467 (U+1F467)"
              + " | Sa\"ra: it has a \", which the original's name box does not take (CHARCREA.BAS:420-424)"
              + " | Ze​ro: it has a character the original's code page, Windows-1252, has not: U+200B"
              + " | bob: it is the same name as \"Bob\" ignoring case: the original loads a character by its name ignoring case (fn04CD), so only one would load");
        var id = w.Characters.Where(c => c.Id != null).ToDictionary(c => c.Name, c => c.Id!);
        var opts = new ConversionOptions();
        foreach (var (from, to) in new[] { ("Abcdefghijklmnopqrstuvwxyzabcde", "Abcde"), ("bob", "Robert"), ("Fam\U0001F468‍\U0001F469‍\U0001F467", "Fam"), ("Sa\"ra", "Sara"), ("Ze​ro", "Zero") })
            opts.Renames[id[from]] = to;
        var done = OriginalWriter.Write(w, dest, t, opts);
        Check("0.1 to original: with the renames, written and verified", $"{done.Status} {string.Join(" | ", done.Mismatches)}", "Done ");
        Check("0.1 to original: Aldric's carried body put down, said; the mods' tag said",
              $"{done.Notes.Any(n => n.StartsWith("\"Aldric\" was carrying a body"))} {done.Notes.Any(n => n.StartsWith("the mods' tag"))}",
              "True True");
    }
}
