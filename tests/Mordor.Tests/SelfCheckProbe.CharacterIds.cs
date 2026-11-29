using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using Mordor.Core;
using Mordor.Core.Storage;
using Mordor.Core.Storage.Binary;

public static partial class SelfCheckProbe
{
    /// <summary>
    /// Step 5 of the 0.2 saves (docs/design/SAVES-0.2.md 3.1, 3.2, 4.1, 5.2, 7.3): character ids, the
    /// world by id - the roster, the remembered parties and the guildmasters, their codecs - the
    /// guildmasters compared by id when there are ids (and by name, as the original, in the 0.1
    /// layout), the character file holding stored fields only, and <see cref="SaveWorld.AssignIds"/>
    /// on both fixtures. The game still writes the 0.1 layout: no id reaches a 0.1 file. Only scratch
    /// folders are written.
    /// </summary>
    private static void CharacterIdsChecks(string dir)
    {
        Console.WriteLine("\ncharacter ids and the world by id (CharacterId, roster/parties/guildmasters codecs, SaveWorld.AssignIds)");
        CharacterIdSchemeChecks();
        IdCodecChecks();
        GuildmasterByIdChecks();
        string scratch = Path.Combine(Path.GetTempPath(), "OpenDejenol-ids-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            CharacterJsonChecks(scratch);
            AssignIdsChecks(scratch);
        }
        finally
        {
            Mdata1.LoadFrom(dir); RaceData.LoadFrom(dir); GuildData.LoadFrom(dir);
            try { if (Directory.Exists(scratch)) Directory.Delete(scratch, true); } catch { }
        }
    }

    // ------------------------------------------------------------------ the scheme

    private static void CharacterIdSchemeChecks()
    {
        Check("id: the alphabet is Crockford base32 in lower case, in ASCII order, without i l o u",
              $"{CharacterId.Alphabet} {CharacterId.Alphabet.Length} {CharacterId.Alphabet.SequenceEqual(CharacterId.Alphabet.Order())} {CharacterId.Alphabet.Any(c => "ilou".Contains(c))}",
              "0123456789abcdefghjkmnpqrstvwxyz 32 True False");
        Check("id: 0, 1, 31, 32 and 2^60 - 1", $"{CharacterId.FromBits(0)} {CharacterId.FromBits(1)} {CharacterId.FromBits(31)} {CharacterId.FromBits(32)} {CharacterId.FromBits(CharacterId.MaxBits)}",
              "000000000000 000000000001 00000000000z 000000000010 zzzzzzzzzzzz");
        Check("id: the first character is the top five bits", CharacterId.FromBits(1UL << 55), "100000000000");
        Check("id: 2^60 is refused", Outcome(() => CharacterId.FromBits(1UL << 60)), "refused ArgumentOutOfRangeException");
        var r = new Random(5);
        int back = 0, order = 0;
        for (int i = 0; i < 2000; i++)
        {
            ulong a = (ulong)r.NextInt64() & CharacterId.MaxBits, b = (ulong)r.NextInt64() & CharacterId.MaxBits;
            string ia = CharacterId.FromBits(a), ib = CharacterId.FromBits(b);
            if (CharacterId.ToBits(ia) == a && CharacterId.IsValid(ia) && ia.Length == 12) back++;
            if (Math.Sign(string.CompareOrdinal(ia, ib)) == a.CompareTo(b)) order++;
        }
        Check("id: 2000 random values back through the text", back, 2000);
        Check("id: ordinal order of the text is the order of the bits (2000 pairs)", order, 2000);
        string[] bad =
        {
            "K7M2Q9X4H1ZA", "k7m2q9x4h1z", "k7m2q9x4h1zaa", "i00000000000", "l00000000000", "o00000000000", "u00000000000",
            "", " k7m2q9x4h1z", "k7m2q9x4h1z-", "k7m2q9x4h1z٠", "k7m2q9x4h1zA", "k7m2q9x4h1zı",
        };
        Check($"id: {bad.Length} not ids (upper case, short, long, i l o u, a space, a dash, an Arabic digit, a dotless i), and null",
              $"{bad.Count(b => !CharacterId.IsValid(b))} {CharacterId.IsValid(null)} {CharacterId.IsValid("k7m2q9x4h1za")}", $"{bad.Length} False True");
        string toBits;
        try { CharacterId.ToBits("Bob"); toBits = "read"; } catch (FormatException) { toBits = "FormatException"; }
        Check("id: ToBits of a non-id throws", toBits, "FormatException");

        // ---- the sources ----
        Check("id source: the game draws from the system generator unless a test says otherwise", ReferenceEquals(CharacterIdSource.Default, CharacterIdSource.Crypto), true);
        var s1 = CharacterIdSource.Seeded(42); var s2 = CharacterIdSource.Seeded(42); var s3 = CharacterIdSource.Seeded(43);
        var a5 = Enumerable.Range(0, 5).Select(_ => s1.Next()).ToList();
        var b5 = Enumerable.Range(0, 5).Select(_ => s2.Next()).ToList();
        var c5 = Enumerable.Range(0, 5).Select(_ => s3.Next()).ToList();
        Check("id source: a seed gives the same ids every run, another seed others", $"{a5.SequenceEqual(b5)} {a5.Intersect(c5).Count()} {string.Join(",", a5.Take(2))}",
              "True 0 " + GoldenSeededIds);
        var drawn = Enumerable.Range(0, 4000).Select(_ => CharacterIdSource.Crypto.Next()).ToList();
        Check("id source: 4000 system draws, each an id, no two the same", $"{drawn.All(CharacterId.IsValid)} {drawn.Distinct().Count()}", "True 4000");
        Check("id source: every character of the alphabet in every place of them",
              Enumerable.Range(0, CharacterId.Length).Count(p => drawn.Select(d => d[p]).Distinct().Count() == 32), CharacterId.Length);
        var first = CharacterIdSource.Seeded(7).Next();
        var seq = CharacterIdSource.Seeded(7); seq.Next(); string second = seq.Next();
        Check("id source: an id that is taken is drawn again", CharacterIdSource.Seeded(7).Next(id => id == first), second);
        Check("id source: a taken that refuses everything gives up", Outcome(() => CharacterIdSource.Seeded(1).Next(_ => true)), "refused InvalidOperationException");
    }

    /// <summary>The first two ids of <c>CharacterIdSource.Seeded(42)</c>: a change to how ids are drawn from a seed shows here.</summary>
    private const string GoldenSeededIds = "qk84ntbbm5sy,nfxdy1b9x1ms";

    // ------------------------------------------------------------------ the codecs

    private static string Id(ulong bits) => CharacterId.FromBits(bits);

    private static string RosterDump(IEnumerable<string?> slots) => string.Join(",", slots.Select(s => s ?? "-"));

    private static string PartiesDump(IEnumerable<KeyValuePair<string, List<string>>> p) =>
        string.Join(";", p.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Key + ">" + string.Join(",", kv.Value)));

    private static string MastersDump(Guildmasters g) =>
        string.Join(";", g.Held.Where(kv => kv.Value != null).OrderBy(kv => kv.Key).Select(kv => $"{kv.Key}={kv.Value.Id ?? "-"},{kv.Value.Name ?? ""},{kv.Value.Level}"));

    private static List<string?> GenRoster(int seed)
    {
        var r = new Random(seed);
        var ids = CharacterIdSource.Seeded(seed);
        return Enumerable.Range(0, r.Next(4) == 0 ? 0 : r.Next(1, 70)).Select(_ => r.Next(4) == 0 ? null : ids.Next()).ToList();
    }

    private static Dictionary<string, List<string>> GenParties(int seed)
    {
        var r = new Random(seed);
        var ids = CharacterIdSource.Seeded(seed + 1000);
        var pool = Enumerable.Range(0, 12).Select(_ => ids.Next()).ToList();
        pool.Add(Id(0)); pool.Add(Id(CharacterId.MaxBits));
        var d = new Dictionary<string, List<string>>();
        for (int k = r.Next(8); k > 0; k--)
        {
            string leader = pool[r.Next(pool.Count)];
            d[leader] = pool.Where(p => p != leader).OrderBy(_ => r.Next()).Take(r.Next(PartiesCodec.MaxMembers + 1)).ToList();
        }
        return d;
    }

    private static Guildmasters GenMasters(int seed)
    {
        var r = new Random(seed);
        var ids = CharacterIdSource.Seeded(seed + 2000);
        var g = new Guildmasters();
        foreach (int guild in Enumerable.Range(-1, 16).Where(_ => r.Next(3) > 0).Append(int.MaxValue))
            g.Held[guild] = new Guildmasters.Holder { Id = r.Next(2) == 0 ? null : ids.Next(), Name = EdgeText(r), Level = EdgeInt(r) };
        return g;
    }

    private static void IdCodecChecks()
    {
        const int Seeds = 40;
        {
            int trip = 0, again = 0, blanks = 0;
            for (int seed = 0; seed < Seeds; seed++)
            {
                var slots = GenRoster(seed);
                var bytes = RosterCodec.Encode(slots);
                var back = RosterCodec.Decode(bytes);
                if (RosterDump(back) == RosterDump(slots)) trip++;
                if (RosterCodec.Encode(back).AsSpan().SequenceEqual(bytes)) again++;
                blanks += slots.Count(s => s == null);
            }
            Check($"roster: {Seeds} generated rosters round trip, blank slots where they were", trip, Seeds);
            CheckAtLeast("roster: with blank slots among them", blanks, 100);
            Check("roster: written, read and written again, the same bytes", again, Seeds);
            Check("roster: no slots is the header alone, and reads as none", $"{RosterCodec.Encode(new List<string?>()).Length} {RosterCodec.Decode(RosterCodec.Encode(new List<string?>())).Count}", $"{Container.HeaderSize} 0");
            Check("roster: blank slots only, at the end too", RosterDump(RosterCodec.Decode(RosterCodec.Encode(new List<string?> { null, Id(5), null, null }))), $"-,{Id(5)},-,-");
            Check("roster: one character in two slots is refused", Outcome(() => RosterCodec.Encode(new List<string?> { Id(5), null, Id(5) })), "refused ArgumentException");
            Check("roster: a slot that is not an id is refused", Outcome(() => RosterCodec.Encode(new List<string?> { "Bob" })), "refused ArgumentException");
        }
        {
            int trip = 0, same = 0, again = 0;
            for (int seed = 0; seed < Seeds; seed++)
            {
                var p = GenParties(seed);
                var bytes = PartiesCodec.Encode(p);
                var back = PartiesCodec.Decode(bytes);
                if (PartiesDump(back) == PartiesDump(p)) trip++;
                if (PartiesCodec.Encode(Reversed(p)).AsSpan().SequenceEqual(bytes)) same++;
                if (PartiesCodec.Encode(back).AsSpan().SequenceEqual(bytes)) again++;
            }
            Check($"parties: {Seeds} generated parties round trip, members in their order (0 to 3, the ids 0 and 2^60 - 1 among them)", trip, Seeds);
            Check("parties: the same parties in any insertion order, the same bytes", same, Seeds);
            Check("parties: written, read and written again, the same bytes", again, Seeds);
            var four = new Dictionary<string, List<string>> { [Id(1)] = new() { Id(2), Id(3), Id(4), Id(5) } };
            Check("parties: four members besides the leader are refused", Outcome(() => PartiesCodec.Encode(four)), "refused ArgumentException");
            Check("parties: the leader among the members is refused", Outcome(() => PartiesCodec.Encode(new Dictionary<string, List<string>> { [Id(1)] = new() { Id(1) } })), "refused ArgumentException");
            Check("parties: a member twice is refused", Outcome(() => PartiesCodec.Encode(new Dictionary<string, List<string>> { [Id(1)] = new() { Id(2), Id(2) } })), "refused ArgumentException");
            Check("parties: a leader that is not an id is refused", Outcome(() => PartiesCodec.Encode(new Dictionary<string, List<string>> { ["Aldric"] = new() })), "refused ArgumentException");
            Check("parties: a party of the leader alone round trips", PartiesDump(PartiesCodec.Decode(PartiesCodec.Encode(new Dictionary<string, List<string>> { [Id(9)] = new() }))), $"{Id(9)}>");
        }
        {
            int trip = 0, same = 0, again = 0;
            for (int seed = 0; seed < Seeds; seed++)
            {
                var g = GenMasters(seed);
                var bytes = GuildmastersCodec.Encode(g);
                var back = GuildmastersCodec.Decode(bytes);
                if (MastersDump(back) == MastersDump(g)) trip++;
                if (GuildmastersCodec.Encode(new Guildmasters { Held = Reversed(g.Held) }).AsSpan().SequenceEqual(bytes)) same++;
                if (GuildmastersCodec.Encode(back).AsSpan().SequenceEqual(bytes)) again++;
            }
            Check($"guildmasters: {Seeds} generated tables round trip (held by id and by name only, unicode names, levels and guilds at their ends)", trip, Seeds);
            Check("guildmasters: the same table in any insertion order, the same bytes", same, Seeds);
            Check("guildmasters: written, read and written again, the same bytes", again, Seeds);
            var odd = new Guildmasters(); odd.Held[0] = null!; odd.Held[1] = new Guildmasters.Holder { Name = null!, Level = 3 };
            Check("guildmasters: a null holder is no holder, a null name \"\"", MastersDump(GuildmastersCodec.Decode(GuildmastersCodec.Encode(odd))), "1=-,,3");
            var badId = new Guildmasters(); badId.Held[0] = new Guildmasters.Holder { Id = "Crashland", Name = "Crashland", Level = 64 };
            Check("guildmasters: a holder id that is not an id is refused", Outcome(() => GuildmastersCodec.Encode(badId)), "refused ArgumentException");
            var seeded = new Guildmasters();
            for (int g = 0; g < Guildmasters.Seeded.Length; g++) seeded.Held[g] = new Guildmasters.Holder { Name = Guildmasters.Seeded[g].Name, Level = Guildmasters.Seeded[g].Level };
            var sb = GuildmastersCodec.Decode(GuildmastersCodec.Encode(seeded));
            Check("guildmasters: the twelve seeded back as names only, and seeded", $"{sb.Held.Count} {sb.Held.All(kv => kv.Value.Id == null && Guildmasters.IsSeeded(kv.Key, kv.Value))}", "12 True");
        }

        // ---- whole and checksummed, but not as a writer writes: malformed ----
        byte[] Sec(ushort id, Action<BinWriter> body)
        {
            var b = new BinWriter(); body(b);
            var w = new BinWriter(); w.U16(id); w.U16(1); w.Count(b.Length); w.Bytes(b.ToArray()); return w.ToArray();
        }
        string RosterOf(byte[] payload) => Outcome(() => RosterCodec.Decode(Wrap((ushort)SaveKind.Roster, 1, payload)));
        string PartiesOf(byte[] payload) => Outcome(() => PartiesCodec.Decode(Wrap((ushort)SaveKind.Parties, 1, payload)));
        string MastersOf(byte[] payload) => Outcome(() => GuildmastersCodec.Decode(Wrap((ushort)SaveKind.Guildmasters, 1, payload)));
        Check("roster read: a hand-made file as the writer makes it reads", RosterOf(Sec(1, b => { b.Count(2); b.BitSet(new[] { 1 }, 2); b.Id(Id(3)); })), "read");
        Check("roster read: an id with a bit past its 60 is malformed", RosterOf(Sec(1, b => { b.Count(1); b.BitSet(new[] { 0 }, 1); b.U64(1UL << 60); })), "damaged Malformed");
        Check("roster read: one id in two slots is malformed", RosterOf(Sec(1, b => { b.Count(2); b.BitSet(new[] { 0, 1 }, 2); b.Id(Id(3)); b.Id(Id(3)); })), "damaged Malformed");
        Check("roster read: a section of no slots is malformed", RosterOf(Sec(1, b => b.Count(0))), "damaged Malformed");
        Check("roster read: more slots than bytes is malformed", RosterOf(Sec(1, b => { b.Count(100_000); b.Byte(0); })), "damaged Malformed");
        Check("roster read: a held slot with no id after it is malformed", RosterOf(Sec(1, b => { b.Count(1); b.BitSet(new[] { 0 }, 1); })), "damaged Malformed");
        Check("parties read: leaders out of order are malformed", PartiesOf(Sec(1, b => { b.Count(2); b.Id(Id(5)); b.Count(0); b.Id(Id(4)); b.Count(0); })), "damaged Malformed");
        Check("parties read: a leader twice is malformed", PartiesOf(Sec(1, b => { b.Count(2); b.Id(Id(5)); b.Count(0); b.Id(Id(5)); b.Count(0); })), "damaged Malformed");
        Check("parties read: four members besides the leader are malformed",
              PartiesOf(Sec(1, b => { b.Count(1); b.Id(Id(1)); b.Count(4); foreach (ulong m in new ulong[] { 2, 3, 4, 5 }) b.Id(Id(m)); })), "damaged Malformed");
        Check("parties read: the leader among its members is malformed", PartiesOf(Sec(1, b => { b.Count(1); b.Id(Id(1)); b.Count(1); b.Id(Id(1)); })), "damaged Malformed");
        Check("guildmasters read: a flag past bit 0 is malformed", MastersOf(Sec(1, b => { b.Count(1); b.VarInt(0); b.VarUInt(2); b.String("x"); b.VarInt(1); })), "damaged Malformed");
        Check("guildmasters read: guilds out of order are malformed",
              MastersOf(Sec(1, b => { b.Count(2); b.VarInt(3); b.VarUInt(0); b.String("x"); b.VarInt(1); b.VarInt(2); b.VarUInt(0); b.String("y"); b.VarInt(1); })), "damaged Malformed");
        Check("guildmasters read: a holder id with a bit past its 60 is malformed",
              MastersOf(Sec(1, b => { b.Count(1); b.VarInt(0); b.VarUInt(1); b.U64(ulong.MaxValue); b.String("x"); b.VarInt(1); })), "damaged Malformed");
        Check("too new: an empty roster reads at kind version 1, and is refused at 2",
              RosterOf(Array.Empty<byte>()) + " " + Outcome(() => RosterCodec.Decode(Wrap((ushort)SaveKind.Roster, 2, Array.Empty<byte>()))),
              "read too new Roster kind v2/1");
        Check("wrong kind: a parties file read as a roster", Outcome(() => RosterCodec.Decode(PartiesCodec.Encode(new Dictionary<string, List<string>>()))), "damaged WrongKind");

        // ---- each kind's file damaged byte by byte: refused, every byte ----
        var files = new (string Kind, byte[] File, Func<byte[], string> Read)[]
        {
            ("roster", RosterCodec.Encode(new List<string?> { Id(1), null, Id(77) }), f => Outcome(() => RosterCodec.Decode(f))),
            ("parties", PartiesCodec.Encode(new Dictionary<string, List<string>> { [Id(1)] = new() { Id(2) } }), f => Outcome(() => PartiesCodec.Decode(f))),
            ("guildmasters", GuildmastersCodec.Encode(GenMasters(3)), f => Outcome(() => GuildmastersCodec.Decode(f))),
        };
        foreach (var (kind, file, read) in files)
        {
            int flipped = 0, cut = 0;
            for (int i = 0; i < file.Length; i++)
            {
                var f = (byte[])file.Clone(); f[i] ^= 0x5A;
                if (read(f) != "read") flipped++;
                if (read(file[..i]) is "damaged Truncated") cut++;
            }
            Check($"{kind}: each of its {file.Length} bytes flipped is refused, and cut short at each length is Truncated",
                  $"{read(file)} {flipped} {cut}", $"read {file.Length} {file.Length}");
        }

        // ---- golden bytes ----
        var roster = new List<string?> { Id(1), null, Id(CharacterId.MaxBits) };
        Check("golden: roster, two characters and a blank between", Hex(RosterCodec.Encode(roster)), GoldenRoster);
        var parties = new Dictionary<string, List<string>> { [Id(0x20)] = new() { Id(3), Id(2) }, [Id(1)] = new() };
        Check("golden: parties, one of three and one of the leader alone", Hex(PartiesCodec.Encode(parties)), GoldenParties);
        var masters = new Guildmasters();
        masters.Held[0] = new Guildmasters.Holder { Name = "Crashland", Level = 64 };
        masters.Held[1] = new Guildmasters.Holder { Id = Id(0x2A), Name = "Zoë", Level = 70 };
        Check("golden: guildmasters, a seeded one and a character", Hex(GuildmastersCodec.Encode(masters)), GoldenGuildmasters);
        Check("golden: each reads back to its state",
              $"{RosterDump(RosterCodec.Decode(Convert.FromHexString(GoldenRoster))) == RosterDump(roster)} "
              + $"{PartiesDump(PartiesCodec.Decode(Convert.FromHexString(GoldenParties))) == PartiesDump(parties)} "
              + $"{MastersDump(GuildmastersCodec.Decode(Convert.FromHexString(GoldenGuildmasters))) == MastersDump(masters)}",
              "True True True");
    }

    private const string GoldenRoster = "4F444A1A01000100170000006EF70D69B78C21F7010001001203050100000000000000FFFFFFFFFFFFFF0F";
    private const string GoldenParties =
        "4F444A1A02000100280000003287856A5D0DAB7F01000100230201000000000000000020000000000000000203000000000000000200000000000000";
    private const string GoldenGuildmasters =
        "4F444A1A0A00010025000000D16C82AA28A665B201000100200200000943726173686C616E64800102012A00000000000000045A6FC3AB8C01";

    // ------------------------------------------------------------------ the guildmasters by id

    private static Character Member(string name, string? id, int guildLevel)
    {
        var c = Character.Create(name, RaceData.All[0], Alignment.Neutral, Sex.Male, new[] { 12, 12, 12, 12, 12, 12 });
        c.Id = id;
        c.Guilds[0].Guild = GuildData.All[0].Name;
        c.Guilds[0].Level = guildLevel;
        return c;
    }

    private static Guildmasters SeededTable()
    {
        var t = new Guildmasters();
        for (int g = 0; g < GuildData.All.Count && g < Guildmasters.Seeded.Length; g++)
            t.Held[g] = new Guildmasters.Holder { Name = Guildmasters.Seeded[g].Name, Level = Guildmasters.Seeded[g].Level };
        return t;
    }

    private static void GuildmasterByIdChecks()
    {
        string seededName = Guildmasters.Seeded[0].Name;
        int seededLevel = Guildmasters.Seeded[0].Level;

        // ---- the 0.1 layout: no ids, names compared as the original compares them ----
        var t = SeededTable();
        var byName = Member(seededName, null, 1);
        Check("guildmasters, 0.1 (no ids): a character named after the seeded master is told it is the master, as the original does (sub294F)",
              t.Describe(0, byName), " You are the GuildMaster");
        byName.Guilds[0].Level = seededLevel + 1;
        Check("guildmasters, 0.1: and taking the seat from the seeded master is no change of hands (no fanfare), as cmdMake_Click compares names",
              Guildmasters.Claim(t, 0, byName), (true, false));
        Check("guildmasters, 0.1: the record holds the name and no id", MastersDump(new Guildmasters { Held = new() { [0] = t.For(0) } }), $"0=-,{seededName},{seededLevel + 1}");
        var other = Member("Other", null, 1);
        Check("guildmasters, 0.1: anybody else sees the holder", t.Describe(0, other), $" {seededName} (Level {seededLevel + 1})");
        var twin = Member(seededName, null, 1);
        t.Vacate(twin);
        Check("guildmasters, 0.1: deleting another character of the name vacates the seat, as sub2D18 does", $"[{t.For(0).Name}]", "[]");

        // ---- with ids: the holder is the id; the seeded masters are nobody ----
        t = SeededTable();
        var crash = Member(seededName, Id(0x1234), 1);
        Check("guildmasters by id: a character named after the seeded master is not that master", t.Describe(0, crash), $" {seededName} (Level {seededLevel})");
        crash.Guilds[0].Level = seededLevel;
        Check("guildmasters by id: matching the level is not enough", Guildmasters.Claim(t, 0, crash), (false, false));
        crash.Guilds[0].Level = seededLevel + 1;
        Check("guildmasters by id: passing it, the seat changes hands (the fanfare and the log line)", Guildmasters.Claim(t, 0, crash), (true, true));
        Check("guildmasters by id: the record holds the id and the name", MastersDump(new Guildmasters { Held = new() { [0] = t.For(0) } }), $"0={Id(0x1234)},{seededName},{seededLevel + 1}");
        Check("guildmasters by id: the holder is told so", t.Describe(0, crash), " You are the GuildMaster");
        var namesake = Member(seededName, Id(0x9999), 1);
        Check("guildmasters by id: another character of the same name is not", t.Describe(0, namesake), $" {seededName} (Level {seededLevel + 1})");
        crash.Name = "Renamed";
        Check("guildmasters by id: a renamed master keeps the seat", t.Describe(0, crash), " You are the GuildMaster");
        crash.Guilds[0].Level = seededLevel + 2;
        Check("guildmasters by id: and levelling on as master is no change of hands", Guildmasters.Claim(t, 0, crash), (true, false));
        namesake.Name = "Renamed";
        t.Vacate(namesake);
        Check("guildmasters by id: deleting a character of the name who is not the holder leaves the seat", t.For(0).Id, Id(0x1234));
        t.Vacate(crash);
        Check("guildmasters by id: deleting the holder vacates the seat, name and id", $"[{t.For(0).Name}] {t.For(0).Id == null}", "[] True");
        var stale = SeededTable();
        stale.Held[0] = new Guildmasters.Holder { Name = "Gone", Level = 80 };   // a deleted master kept as a name
        Check("guildmasters by id: a master kept as a name only is nobody, even to a character of that name",
              stale.Describe(0, Member("Gone", Id(77), 1)), " Gone (Level 80)");
        Check("guildmasters: IsSeeded is the seeded name and level and no id",
              $"{Guildmasters.IsSeeded(0, SeededTable().For(0))} {Guildmasters.IsSeeded(0, new Guildmasters.Holder { Name = seededName, Level = seededLevel + 1 })} "
              + $"{Guildmasters.IsSeeded(0, new Guildmasters.Holder { Name = seededName, Level = seededLevel, Id = Id(1) })} {Guildmasters.IsSeeded(1, SeededTable().For(0))}",
              "True False False False");

        // ---- the 0.1 file: no id is written ----
        var json = JsonSerializer.Serialize(SeededTable());
        var withId = new Guildmasters(); withId.Held[0] = new Guildmasters.Holder { Name = "x", Level = 1, Id = Id(5) };
        var withIdBack = Guildmasters.FromJson(JsonSerializer.Serialize(withId));
        Check("guildmasters.json: a holder with no id is written without one, as 0.1.8 writes it; an id, when there is one, reads back",
              $"{json.Contains("\"Id\"")} {withIdBack.For(0).Id}", $"False {Id(5)}");
    }

    // ------------------------------------------------------------------ the character file

    /// <summary>The computed properties 0.1.8 wrote and never read (docs/design/SAVES-0.2.md 4.1), now [JsonIgnore].</summary>
    private static readonly string[] ComputedCharacterFields =
    {
        "AilmentText", "IsCarrying", "CarryText", "IsLost", "HasPassword", "MaxCompanions", "HasSanctuary", "AgeYears", "GuildTitle",
        "Title", "TotalLevel", "TopGuildLevel", "PrimaryGuild", "Guild", "LastLevelGains", "RaceDef", "ActiveGuildDef", "IsPinned",
    };

    /// <summary>The fields the 0.2 saves add to a character, none of them written in the 0.1 layout.</summary>
    private static readonly string[] NewCharacterFields = { "Format", "Id", "CarryingCharacterId" };

    private static readonly JsonSerializerOptions PlainJson = new();

    /// <summary>
    /// Every type a character's file holds an object of, Character first, through the properties it
    /// writes: the JSON contract the game reads and writes with.
    /// </summary>
    private static List<JsonTypeInfo> CharacterContract()
    {
        var opts = new JsonSerializerOptions(JsonSerializerOptions.Default);
        opts.MakeReadOnly(populateMissingResolver: true);
        var seen = new HashSet<Type>();
        var found = new List<JsonTypeInfo>();
        void Walk(Type t)
        {
            if (t.IsArray) { Walk(t.GetElementType()!); return; }
            if (Nullable.GetUnderlyingType(t) is Type u) { Walk(u); return; }
            if (t.IsGenericType) { foreach (var a in t.GetGenericArguments()) Walk(a); return; }
            if (t.Assembly != typeof(Character).Assembly || t.IsEnum || !seen.Add(t)) return;
            var ti = opts.GetTypeInfo(t);
            if (ti.Kind != JsonTypeInfoKind.Object) return;   // a type with a converter of its own (CompanionSlots)
            found.Add(ti);
            foreach (var p in ti.Properties) if (p.Get != null) Walk(p.PropertyType);
        }
        Walk(typeof(Character));
        return found;
    }

    /// <summary>A saved character's Bank as 0.2 writes it (BankSlotsJson): forty slots, an empty one (an item of nought or none) null.</summary>
    private static void BankAtForty(JsonObject o)
    {
        var old = o["Bank"] as JsonArray;
        var slots = new JsonArray();
        for (int i = 0; i < Math.Max(Character.BankSlots, old?.Count ?? 0); i++)
        {
            var s = old != null && i < old.Count ? old[i] as JsonObject : null;
            slots.Add(s != null && (int?)s["ItemId"] > 0 ? s.DeepClone() : null);
        }
        o["Bank"] = slots;
    }

    private static string Canonical(JsonNode? n) => n?.ToJsonString(PlainJson) ?? "null";

    /// <summary>The same text, a line end being a line end however it is written, and a byte order mark ignored.</summary>
    private static bool SameText(string a, string b) => a.TrimStart('﻿').ReplaceLineEndings("\n").TrimEnd('\n') == b.TrimStart('﻿').ReplaceLineEndings("\n").TrimEnd('\n');

    private static void SortItemsSeen(JsonObject o)
    {
        if (o["ItemsSeen"] is JsonArray a)
            o["ItemsSeen"] = new JsonArray(a.Select(x => x!.GetValue<int>()).Order().Select(i => (JsonNode)JsonValue.Create(i)).ToArray());
    }

    private static void CharacterJsonChecks(string scratch)
    {
        string z18 = PortTree.At("tests", "fixtures", "saves-0.1.8.zip"), z17 = PortTree.At("tests", "fixtures", "saves-0.1.7.zip");
        FixtureGame.Write(Path.Combine(scratch, "game"));
        Mdata1.LoadFrom(Path.Combine(scratch, "game")); RaceData.LoadFrom(Path.Combine(scratch, "game")); GuildData.LoadFrom(Path.Combine(scratch, "game"));

        // ---- only stored fields are written: every property written is one read back ----
        var contract = CharacterContract();
        var writtenNotRead = contract.SelectMany(ti => ti.Properties.Where(p => p.Get != null && p.Set == null).Select(p => $"{ti.Type.Name}.{p.Name}")).ToList();
        Check($"character file: every property written is read back ({contract.Count} types: {string.Join(", ", contract.Select(t => t.Type.Name))})",
              string.Join(", ", writtenNotRead), "");
        var charProps = contract[0].Properties.Where(p => p.Get != null).Select(p => p.Name).ToHashSet();
        Check("character file: the computed properties are not written", string.Join(",", ComputedCharacterFields.Where(charProps.Contains)), "");
        Check("character file: a window place no longer writes HasSize", contract.Any(t => t.Type == typeof(WindowRect) && t.Properties.Any(p => p.Get != null && p.Name == "HasSize")), false);

        // ---- null and absent are the same: a property that may be null defaults to null, and only it ----
        var nullCtx = new NullabilityInfoContext();
        var mixed = new List<string>();
        foreach (var ti in contract)
        {
            object fresh = Activator.CreateInstance(ti.Type)!;
            foreach (var p in ti.Properties.Where(p => p.Get != null && p.AttributeProvider is PropertyInfo))
            {
                var pi = (PropertyInfo)p.AttributeProvider!;
                bool nullable = Nullable.GetUnderlyingType(pi.PropertyType) != null || (!pi.PropertyType.IsValueType && nullCtx.Create(pi).WriteState != NullabilityState.NotNull);
                object? def = p.Get!(fresh);
                if (def == null && !nullable) mixed.Add($"{ti.Type.Name}.{p.Name} defaults to null but may not hold it");
                if (def != null && nullable) mixed.Add($"{ti.Type.Name}.{p.Name} may hold null but defaults to {def}");
            }
        }
        Check("character file: every property that may hold null defaults to null, and none other does (null and absent the same, 4.1)", string.Join("; ", mixed), "");

        var w18 = V01Reader.Read(z18);
        var w17 = V01Reader.Read(z17);
        // each character file of both fixtures, with the text 0.1.8 or 0.1.7 wrote
        var fixtureChars = w18.Characters.Concat(w18.LastGood).Where(c => c.Status == CharacterStatus.Ok).Select(c => (Label: "0.1.8 " + c.FileName, Text: w18.Entries[c.FileName]))
            .Concat(w17.Characters.Where(c => c.Status == CharacterStatus.Ok).Select(c => (Label: "0.1.7 " + c.FileName, Text: w17.Entries[c.FileName])))
            .Select(x => (x.Label, Text: Encoding.UTF8.GetString(x.Text).TrimStart('﻿'))).ToList();
        var full = JsonNode.Parse(JsonSerializer.Serialize(Character.ParseRaw(Encoding.UTF8.GetString(w18.Entries["Aldric.json"]))))!.AsObject();
        var freshJson = JsonNode.Parse(JsonSerializer.Serialize(new Character()))!.AsObject();
        var notDefault = new List<string>();
        foreach (var (key, _) in full.ToList())
        {
            var less = full.DeepClone().AsObject();
            less.Remove(key);
            var back = JsonNode.Parse(JsonSerializer.Serialize(Character.ParseRaw(less.ToJsonString())))!.AsObject();
            if (Canonical(back[key]) != Canonical(freshJson[key])) notDefault.Add($"{key}: {Canonical(back[key])} for {Canonical(freshJson[key])}");
        }
        Check($"character file: each of the {full.Count} properties of a played character, left out, reads back as a new character has it", string.Join("; ", notDefault), "");

        // ---- the fixtures: what is written now is what 0.1.8 wrote, less the computed properties ----
        int same = 0, again = 0, carried = 0;
        var dropped = new SortedSet<string>(StringComparer.Ordinal);
        var differ = new List<string>();
        foreach (var (label, old) in fixtureChars)
        {
            var oldNode = JsonNode.Parse(old)!.AsObject();
            var expect = oldNode.DeepClone().AsObject();
            foreach (var (k, _) in oldNode) if (!charProps.Contains(k)) { dropped.Add(k); expect.Remove(k); }
            if (expect["Windows"] is JsonArray wins) foreach (var win in wins.OfType<JsonObject>()) if (win.Remove("HasSize")) dropped.Add("Windows[].HasSize");
            SortItemsSeen(expect);
            // and the two changes of step 6b, on purpose: the carried body never by name (CarryingCharacterId is
            // who it is; the name is read from a 0.1 file only), and the Bank at its forty slots, an empty one null
            expect.Remove("CarryingCharacter");
            BankAtForty(expect);
            string now = JsonSerializer.Serialize(Character.ParseRaw(old));
            if (Canonical(JsonNode.Parse(now)) == Canonical(expect)) same++; else differ.Add(label);
            if (JsonSerializer.Serialize(Character.ParseRaw(now)) == now) again++;
            if (!NewCharacterFields.Any(f => JsonNode.Parse(now)!.AsObject().ContainsKey(f))) carried++;
        }
        Check($"character file: each of the {fixtureChars.Count} fixture characters (0.1.8, its last-good copies, 0.1.7) is written as it was, less the computed properties, in ItemsSeen order, the carried name not written and the Bank at forty slots",
              $"{same} {string.Join(",", differ)}", $"{fixtureChars.Count} ");
        Check("character file: and what they lose is exactly the computed properties", string.Join(",", dropped),
              string.Join(",", ComputedCharacterFields.Append("Windows[].HasSize").Order(StringComparer.Ordinal)));
        Check("character file: what is written now reads back to the same text", again, fixtureChars.Count);
        Check("character file: none of them gains an id, a Format or a carried body by id (the 0.1 layout)", carried, fixtureChars.Count);

        // ---- a new character, saved by the game and loaded again (step 6b: its log, characters/<id>.jsonl) ----
        var hob = Character.Create("Hob", RaceData.All[0], Alignment.Neutral, Sex.Male, new[] { 12, 12, 12, 12, 12, 12 });
        hob.ItemsSeen.Add(30); hob.ItemsSeen.Add(4); hob.ItemsSeen.Add(17);
        string saves = Directory.CreateDirectory(Path.Combine(scratch, "saves")).FullName;
        CharacterFiles.ForgetAll();
        var dara = Character.Create("Dara", RaceData.All[0], Alignment.Neutral, Sex.Female, new[] { 12, 12, 12, 12, 12, 12 });
        dara.Save(saves, SaveCause.Created);
        hob.Carry(dara);
        hob.Save(saves, SaveCause.Created);
        string path = new SaveFolder(saves).CharacterFile(hob.Id!);
        var first = JsonNode.Parse(File.ReadAllText(path).Split('\n')[0])!.AsObject();
        var savedNode = first["set"]!.AsObject();
        CharacterFiles.ForgetAll();
        var loaded = Character.Load(path);
        Check("a new character saved: its log's first line has Format 2 and its id, the file's name; the character in it no computed property, "
              + "of the 0.2 fields only the body carried by id (never its name), ItemsSeen in order",
              $"{first["Format"]} {(string?)first["Id"] == hob.Id} {CharacterId.IsValid(hob.Id)} {ComputedCharacterFields.Count(savedNode.ContainsKey)} "
              + $"{string.Join(",", NewCharacterFields.Where(savedNode.ContainsKey))} {(string?)savedNode["CarryingCharacterId"] == dara.Id} {savedNode.ContainsKey("CarryingCharacter")} {Canonical(savedNode["ItemsSeen"])}",
              "2 True True 0 CarryingCharacterId True False [4,17,30]");
        var asLogged = Mordor.Core.Storage.Log.JNode.From(CharacterFiles.ToLogNode(loaded)).WithoutNullMembers();
        Check("a new character saved and loaded: logged again, the same character",
              asLogged.DeepEquals(Mordor.Core.Storage.Log.JNode.Parse(savedNode.ToJsonString())), true);
        Check("a new character loaded: the computed properties are still there to read, the body carried by id and named from its log",
              $"{loaded.Title == hob.Title} {loaded.AgeYears == hob.AgeYears} {loaded.TotalLevel} {loaded.IsCarrying} {loaded.CarryText} {loaded.Id == hob.Id} {loaded.CarryingCharacterId == dara.Id}",
              $"True True {hob.TotalLevel} True Carrying \"Dara\". True True");
        // a body carried in from another world: its id names no character here, so it loads as carrying nothing (the owner's call, 2026-11-29)
        File.Delete(new SaveFolder(saves).CharacterFile(dara.Id!));
        CharacterFiles.ForgetAll();
        SaveRecovery.TakeNotices();
        var stranger = Character.Load(path);
        Check("a carried body whose id names no character of this world: loaded as carrying nothing, no box",
              $"{stranger.IsCarrying} {stranger.CarryingCharacter == ""} {stranger.CarryingCharacterId ?? "-"} {SaveRecovery.TakeNotices().Count}", "False True - 0");
        CharacterFiles.ForgetAll();
        hob.Format = Character.RecordFormat; hob.Id = Id(0xABCDEF); hob.CarryingCharacterId = Id(0x123);
        var withAll = Character.ParseRaw(JsonSerializer.Serialize(hob));
        Check("the 0.2 fields, when set, are written and read back", $"{withAll.Format} {withAll.Id} {withAll.CarryingCharacterId}",
              $"2 {Id(0xABCDEF)} {Id(0x123)}");
        Check("there is no Review mark any more (the owner's call, 2026-11-29)", typeof(Character).GetProperty("Review") == null, true);
        Check("ItemsSeen: any order reads; written in order", Canonical(JsonNode.Parse(JsonSerializer.Serialize(Character.ParseRaw("{\"ItemsSeen\":[9,2,5,2]}")))!["ItemsSeen"]), "[2,5,9]");
    }

    // ------------------------------------------------------------------ SaveWorld.AssignIds on the fixtures

    private static string NameOf(SaveWorld w, string? id) =>
        id == null ? "" : w.Characters.FirstOrDefault(c => c.Id == id)?.Name ?? "?" + id;

    private static void AssignIdsChecks(string scratch)
    {
        string z18 = PortTree.At("tests", "fixtures", "saves-0.1.8.zip"), z17 = PortTree.At("tests", "fixtures", "saves-0.1.7.zip");
        var w = V01Reader.Read(z18);
        int notesBefore = w.Notes.Count;
        var entriesBefore = string.Join("\n", w.Entries.Select(e => e.Key + " " + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(e.Value))));
        w.AssignIds(CharacterIdSource.Seeded(42));
        var ok = w.Characters.Where(c => c.Status == CharacterStatus.Ok).ToList();
        Check("AssignIds 0.1.8: every character that read has an id, on the file and the character, no two the same",
              $"{ok.All(c => CharacterId.IsValid(c.Id) && c.Character!.Id == c.Id)} {ok.Select(c => c.Id).Distinct().Count()} {ok.Count}", $"True {ok.Count} {ok.Count}");
        Check("AssignIds 0.1.8: the damaged file gets none, nor do the last-good copies",
              $"{w.CharacterIn("Broken.json")!.Id == null} {w.LastGood.All(c => c.Id == null && c.Character?.Id == null)}", "True True");
        var again = V01Reader.Read(z18); again.AssignIds(CharacterIdSource.Seeded(42));
        var other = V01Reader.Read(z18); other.AssignIds(CharacterIdSource.Seeded(43));
        Check("AssignIds 0.1.8: one seed, the same ids; another seed, others",
              $"{ok.Select(c => c.Id).SequenceEqual(again.Characters.Where(c => c.Status == CharacterStatus.Ok).Select(c => c.Id))} "
              + $"{ok.Select(c => c.Id).Intersect(other.Characters.Select(c => c.Id)).Count()}", "True 0");
        var idsBefore = ok.Select(c => c.Id).ToList();
        var w2 = V01Reader.Read(z18); w2.AssignIds(CharacterIdSource.Seeded(42)); w2.AssignIds(CharacterIdSource.Seeded(99));
        Check("AssignIds 0.1.8: called again, no id changes, and the notes are said once",
              $"{w2.Characters.Where(c => c.Status == CharacterStatus.Ok).Select(c => c.Id).SequenceEqual(idsBefore)} "
              + $"{string.Join("|", w2.Notes) == string.Join("|", again.Notes)}", "True True");

        Check("AssignIds 0.1.8: case twins Bob and bob stay two characters, two ids",
              $"{w.CharacterIn("Bob.json")!.Id != w.CharacterIn("bob.json")!.Id} {NameOf(w, w.CharacterIn("Bob.json")!.Id)} {NameOf(w, w.CharacterIn("bob.json")!.Id)}", "True Bob bob");
        Check("AssignIds 0.1.8: the roster by id, slot for slot: the deleted one blank, the damaged one blank, bob (no record) at the end",
              string.Join(",", w.RosterIds!.Select(id => NameOf(w, id))),
              "Aldric,Brenna,Cyrus,Dara,Elowen,,Who?,Sa\"ra,Ze​ro,Fam\U0001F468‍\U0001F469‍\U0001F467,Crashland,Abcdefghijklmnopqrstuvwxyzabcde,kaizen,Bob,,bob");
        Check("AssignIds 0.1.8: the roster slots keep the records numbers", $"{w.RosterIds!.Count} {w.RosterRecords!.Count}", $"{w.RosterRecords!.Count + 1} {w.RosterRecords!.Count}");
        Check("AssignIds 0.1.8: the remembered party by the leader, the members without the leader; the deleted leader party dropped",
              string.Join(" | ", w.PartiesById!.Select(p => NameOf(w, p.Key) + ": " + string.Join(",", p.Value.Select(m => NameOf(w, m))))), "Aldric: Brenna,Cyrus");
        var aldric = w.CharacterIn("Aldric.json")!.Character!;
        Check("AssignIds 0.1.8: the body Aldric carries is Dara, by id; the name is left as it was",
              $"{NameOf(w, aldric.CarryingCharacterId)} {aldric.CarryingCharacterId == w.CharacterIn("Dara.json")!.Id} {aldric.CarryingCharacter}", "Dara True Dara");
        Check("AssignIds 0.1.8: nobody else carries a body by id", ok.Count(c => c.Character!.CarryingCharacterId != null), 1);
        Check("AssignIds 0.1.8: the guildmasters: the seeded Crashland stays nobody though Crashland.json is a character, Brenna by id, the seeded Eli nobody",
              string.Join(",", w.Guildmasters!.Held.OrderBy(h => h.Key).Select(h => $"{h.Key}:{h.Value.Name}:{h.Value.Level}:{(h.Value.Id == null ? "seeded" : NameOf(w, h.Value.Id))}")),
              "0:Crashland:64:seeded,1:Brenna:60:Brenna,2:Eli:62:seeded");
        var crashland = w.CharacterIn("Crashland.json")!.Character!;
        var brenna = w.CharacterIn("Brenna.json")!.Character!;
        Check("AssignIds 0.1.8: so Crashland is not the Nomads master, and Brenna is the Brawlers",
              $"{w.Guildmasters.Describe(0, crashland)} |{w.Guildmasters.Describe(1, brenna)} |{w.Guildmasters.Describe(1, crashland)}",
              " Crashland (Level 64) | You are the GuildMaster | Brenna (Level 60)");
        Check("AssignIds 0.1.8: the notes it adds",
              string.Join(" | ", w.Notes.Skip(notesBefore).Select(n => $"{n.Kind} {n.Subject}: {n.Text}")),
              "UnresolvedName roster.json record 15: \"Broken\" is no character: a blank slot"
              + " | NotInRoster bob.json: \"bob\" has no record in the roster: given slot 16"
              + " | UnresolvedName party-Gone.json: the leader \"Gone\" is no character: the party dropped");
        Check("AssignIds 0.1.8: nothing of the source changed", string.Join("\n", w.Entries.Select(e => e.Key + " " + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(e.Value)))) == entriesBefore, true);

        // ---- the converted world through the codecs ----
        Check("AssignIds 0.1.8: the roster, parties and guildmasters through their codecs and back",
              $"{RosterDump(RosterCodec.Decode(RosterCodec.Encode(w.RosterIds!))) == RosterDump(w.RosterIds!)} "
              + $"{PartiesDump(PartiesCodec.Decode(PartiesCodec.Encode(w.PartiesById!))) == PartiesDump(w.PartiesById!)} "
              + $"{MastersDump(GuildmastersCodec.Decode(GuildmastersCodec.Encode(w.Guildmasters!))) == MastersDump(w.Guildmasters!)}",
              "True True True");

        // ---- references that name nobody, or several ----
        var hard = V01Reader.Read(z18);
        hard.RosterRecords!.Add("Aldric");                                    // a second record of one character
        hard.Parties.Add(new RememberedParty("party-x.json", "Brenna", new[] { "Brenna", "Nobody", "Cyrus", "Cyrus", "Dara", "Elowen", "Who?" }));
        hard.CharacterIn("Cyrus.json")!.Character!.CarryingCharacter = "Nobody";
        hard.Guildmasters!.Held[1].Name = "Ghost";                             // a deleted master kept as a name
        hard.AssignIds(CharacterIdSource.Seeded(1));
        Check("AssignIds: a second record of a character is a blank slot", NameOf(hard, hard.RosterIds![hard.RosterRecords.Count - 1]), "");
        Check("AssignIds: a party member that is nobody, one twice and one past three are dropped",
              string.Join(",", hard.PartiesById![hard.CharacterIn("Brenna.json")!.Id!].Select(m => NameOf(hard, m))), "Cyrus,Dara,Elowen");
        Check("AssignIds: a body carried that is nobody is no body by id", hard.CharacterIn("Cyrus.json")!.Character!.CarryingCharacterId, null);
        Check("AssignIds: a guildmaster that is nobody is kept as a name only", $"{hard.Guildmasters.For(1).Name} {hard.Guildmasters.For(1).Id == null}", "Ghost True");
        Check("AssignIds: each said",
              string.Join(" | ", hard.NotesOf(SaveNoteKind.UnresolvedName).Select(n => $"{n.Subject}: {n.Text}")),
              "roster.json record 15: \"Broken\" is no character: a blank slot | roster.json record 16: \"Aldric\" has an earlier record: a blank slot"
              + " | party-Gone.json: the leader \"Gone\" is no character: the party dropped"
              + " | party-x.json: the member \"Nobody\" is no character: dropped | party-x.json: the member \"Cyrus\" is in the party already: dropped"
              + " | party-x.json: the member \"Who?\" is past the party's 3: dropped"
              + " | Cyrus.json: the body carried \"Nobody\" is no character: no body carried by id"
              + " | guildmasters.json guild 1: the guildmaster \"Ghost\" is no character: kept as a name only");
        var twins = V01Reader.Read(z18);
        twins.CharacterIn("kaizen.json")!.Character!.Name = "Dara";             // two characters of one name
        twins.AssignIds(CharacterIdSource.Seeded(1));
        Check("AssignIds: a name two characters have refers to neither",
              $"{twins.CharacterIn("Aldric.json")!.Character!.CarryingCharacterId == null} {twins.NotesOf(SaveNoteKind.UnresolvedName).Count(n => n.Text.Contains("is 2 characters (Dara.json, kaizen.json)"))}", "True 2");
        var held = V01Reader.Read(z18);
        held.CharacterIn("Aldric.json")!.Character!.Id = Id(0x77);
        held.CharacterIn("Brenna.json")!.Character!.Id = Id(0x77);
        held.CharacterIn("Cyrus.json")!.Character!.Id = "NotAnId";
        held.AssignIds(CharacterIdSource.Seeded(1));
        Check("AssignIds: an id a file already holds is kept; the same id in a second file, or one that is no id, is replaced",
              $"{held.CharacterIn("Aldric.json")!.Id == Id(0x77)} {held.CharacterIn("Brenna.json")!.Id != Id(0x77)} {CharacterId.IsValid(held.CharacterIn("Cyrus.json")!.Id)} "
              + string.Join(",", held.NotesOf(SaveNoteKind.IdReplaced).Select(n => n.Subject)),
              "True True True Brenna.json,Cyrus.json");

        // ---- the 0.1.7 fixture ----
        var w17 = V01Reader.Read(z17);
        int before17 = w17.Notes.Count;
        w17.AssignIds(CharacterIdSource.Seeded(17));
        Check("AssignIds 0.1.7: the roster, the parties, the carried body, the guildmasters",
              $"{string.Join(",", w17.RosterIds!.Select(id => NameOf(w17, id)))} / "
              + string.Join(" | ", w17.PartiesById!.Select(p => NameOf(w17, p.Key) + ": " + string.Join(",", p.Value.Select(m => NameOf(w17, m))))) + " / "
              + string.Join(",", w17.Characters.Where(c => c.Character?.CarryingCharacterId != null).Select(c => c.Name + ">" + NameOf(w17, c.Character!.CarryingCharacterId))) + " / "
              + string.Join(",", w17.Guildmasters!.Held.OrderBy(h => h.Key).Select(h => $"{h.Key}:{h.Value.Name}:{(h.Value.Id == null ? "seeded" : NameOf(w17, h.Value.Id))}")),
              "Aldric,Brenna,Cyrus,Dara,Elowen, / Aldric: Brenna,Cyrus / Aldric>Dara / 0:Crashland:seeded,1:Brenna:Brenna,2:Eli:seeded");
        Check("AssignIds 0.1.7: the notes it adds", string.Join(" | ", w17.Notes.Skip(before17).Select(n => $"{n.Kind} {n.Subject}: {n.Text}")),
              "UnresolvedName party-Gone.json: the leader \"Gone\" is no character: the party dropped");
        _ = scratch;
    }
}
