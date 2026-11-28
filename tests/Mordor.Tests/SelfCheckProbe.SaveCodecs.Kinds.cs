using System.Globalization;
using Mordor.Core;
using Mordor.Core.Storage.Binary;

public static partial class SelfCheckProbe
{
    // ------------------------------------------------------------------ generated states, edge values in them

    private static int EdgeInt(Random r) => r.Next(10) switch
    {
        0 or 1 or 2 => 0, 3 => 1, 4 => -1, 5 => int.MaxValue, 6 => int.MinValue, 7 => -r.Next(1, 1000), _ => r.Next(1, 100_000),
    };

    private static short EdgeShort(Random r) => r.Next(8) switch
    {
        0 or 1 => 0, 2 => short.MaxValue, 3 => short.MinValue, 4 => -1, _ => (short)r.Next(1, 500),
    };

    private static long EdgeLong(Random r) => r.Next(8) switch
    {
        0 or 1 => 0, 2 => long.MaxValue, 3 => long.MinValue, 4 => -1, 5 => (long)r.Next() << 20, _ => r.Next(1, 5000),
    };

    private static readonly string[] EdgeTexts =
    {
        "", "Bob", "Zoë", "Ébène", "\U0001F468‍\U0001F469‍\U0001F467", "中文", "Ge'nal", "a\0b", " trailing  ", "\"Bob\" joined our guild.",
    };

    private static string EdgeText(Random r) => EdgeTexts[r.Next(EdgeTexts.Length)];

    private static double EdgeStamp(Random r) => r.Next(12) switch
    {
        0 => 0.0, 1 => -0.0, 2 => double.NaN, 3 => BitConverter.Int64BitsToDouble(0x7FF0000000000001), 4 => BitConverter.Int64BitsToDouble(unchecked((long)0xFFF8000000000123)),
        5 => double.PositiveInfinity, 6 => double.NegativeInfinity, 7 => double.Epsilon, 8 => double.MaxValue,
        _ => (double)(float)(r.NextDouble() * 86400),
    };

    private static decimal EdgeGold(Random r) => r.Next(9) switch
    {
        0 or 1 => 0m, 2 => 0.0001m, 3 => -0.0001m, 4 => VbCurrency.MaxValue.ToDecimal(), 5 => VbCurrency.MinValue.ToDecimal(), 6 => 12.5m,
        _ => r.Next(0, 60_000),
    };

    private static SharedMap GenMap(int seed, int width, int height)
    {
        var r = new Random(seed);
        var m = new SharedMap();
        int squares = width * height;
        int levels = 1 + r.Next(5);
        for (int level = 1; level <= levels; level++)
        {
            switch (r.Next(6))
            {
                case 0: break;                                                  // no Explored entry at all
                case 1: m.Explored[level] = new List<int>(); break;             // an empty one
                case 2: m.Explored[level] = Enumerable.Range(0, squares).ToList(); break;   // every square
                default:
                    // a list as a 0.1 file might hold it: out of order, a square twice
                    var cells = Enumerable.Range(0, r.Next(squares + 1)).Select(_ => r.Next(squares)).ToList();
                    m.Explored[level] = cells;
                    break;
            }
            for (int k = r.Next(squares / 2 + 1); k > 0; k--)
            {
                int i = r.Next(4) == 0 ? (r.Next(2) == 0 ? 0 : squares - 1) : r.Next(squares);
                m.Seen[$"{level}:{i}"] = r.Next(6) switch { 0 => 0, 1 => long.MinValue, 2 => long.MaxValue, 3 => -1, _ => r.Next(1, 1 << 22) };
            }
            for (int k = r.Next(squares / 4 + 1); k > 0; k--)
            {
                int i = r.Next(squares);
                m.Noticed[$"{level}:{i}"] = Enumerable.Range(0, r.Next(4)).Select(_ => r.Next(3) == 0 ? (r.Next(2) == 0 ? 0 : 63) : r.Next(64)).ToList();
            }
        }
        return m;
    }

    private static FoeSlot GenFoe(Random r) => new()
    {
        Ref = EdgeInt(r), KnownAs = EdgeInt(r), GroupCount = EdgeInt(r), Att = EdgeInt(r), Def = EdgeInt(r), Hits = EdgeInt(r), MaxHits = EdgeInt(r),
        Alignment = EdgeInt(r), IdLevel = EdgeInt(r), Engaged = EdgeInt(r), JoinOffer = EdgeInt(r), Stamp = EdgeStamp(r),
    };

    private static DungeonState GenDungeon(int seed)
    {
        var r = new Random(seed);
        var d = new DungeonState();
        int levels = 1 + r.Next(15);
        for (int level = 1; level <= levels; level++)
        {
            if (r.Next(3) > 0) d.Tally[level] = r.Next(4) switch { 0 => 0, 1 => -5, 2 => int.MaxValue, _ => r.Next(1, 200) };
            for (int k = r.Next(12); k > 0; k--)
            {
                int area = r.Next(10) switch { 0 => 0, 1 => -3, 2 => int.MaxValue, 3 => int.MinValue, _ => r.Next(1, 250) };
                var room = new RoomRecord
                {
                    TreasureClass = EdgeInt(r), Lead = EdgeInt(r), Gold = EdgeGold(r), ChestTrap = EdgeInt(r), ChestLock = EdgeInt(r),
                    Foes = Enumerable.Range(0, r.Next(8)).Select(_ => r.Next(4) == 0 ? new FoeSlot() : GenFoe(r)).ToArray(),
                };
                // a trailing record with only a -0 stamp is not all zero: it is kept
                if (r.Next(10) == 0) room.Foes = room.Foes.Append(new FoeSlot { Stamp = -0.0 }).ToArray();
                d.Rooms[Inv(level) + ":" + Inv(area)] = room;
            }
        }
        return d;
    }

    private static Librarian.Store GenLibrary(int seed)
    {
        var r = new Random(seed);
        var s = new Librarian.Store();
        string[] odd = { "mr:007", "x", "", "i:", "mr:+5", "m:-0", "Zoë", "i:2147483648" };
        for (int k = r.Next(40); k > 0; k--)
        {
            int n = r.Next(6) switch { 0 => 0, 1 => -1, 2 => int.MaxValue, 3 => int.MinValue, _ => r.Next(1, 900) };
            string key = r.Next(8) switch
            {
                0 => odd[r.Next(odd.Length)], 1 => Librarian.Store.LegacyMonsterPrefix + Inv(n), 2 or 3 or 4 => Librarian.Store.MonsterPrefix + Inv(n),
                _ => Librarian.Store.ItemPrefix + Inv(n),
            };
            s.Entries[key] = new LibraryRecord
            {
                Id = EdgeShort(r), Known = EdgeShort(r), NSeen = EdgeLong(r), Name = EdgeText(r), MonId = EdgeShort(r),
                LastSeen = EdgeInt(r), Location = r.Next(3) == 0 ? EdgeText(r) : r.Next(1, 16).ToString(CultureInfo.InvariantCulture), NDeaths = EdgeShort(r),
            };
        }
        return s;
    }

    private static HallRecords GenHall(int seed)
    {
        var r = new Random(seed);
        var h = new HallRecords();
        foreach (int kind in Enumerable.Range(-2, 16).Where(_ => r.Next(3) > 0).Append(99))
            h.Records[kind] = new HallRecords.Record
            {
                Value = r.Next(5) switch { 0 => VbCurrency.MinValue, 1 => VbCurrency.MaxValue, 2 => VbCurrency.FromRaw(r.Next(1, 10000)), _ => VbCurrency.FromRaw((long)r.Next() * 10000) },
                Holder = EdgeText(r), Day = EdgeLong(r),
            };
        return h;
    }

    private static Dictionary<string, int> GenCounts(Random r)
    {
        var d = new Dictionary<string, int>();
        string[] odd = { "007:1", "abc", "", "1:", ":2", "+3:1", "1:2:3", "Zoë" };
        for (int k = r.Next(60); k > 0; k--)
        {
            string key = r.Next(10) == 0 ? odd[r.Next(odd.Length)] : Inv(EdgeInt(r)) + ":" + Inv(r.Next(-1, 5));
            d[key] = EdgeInt(r);
        }
        return d;
    }

    private static List<GuildLog.Entry> GenLog(int seed)
    {
        var r = new Random(seed);
        return Enumerable.Range(0, r.Next(30)).Select(_ => new GuildLog.Entry(EdgeInt(r), EdgeLong(r), EdgeText(r))).ToList();
    }

    /// <summary>The same dictionary, its keys put in in the other order: what a different history of play gives.</summary>
    private static Dictionary<TKey, TValue> Reversed<TKey, TValue>(Dictionary<TKey, TValue> d) where TKey : notnull =>
        d.Reverse().ToDictionary(kv => kv.Key, kv => kv.Value);

    // ------------------------------------------------------------------ every kind: round trip, determinism, write-read-write

    private static void CodecRoundTripChecks()
    {
        const int Seeds = 40;
        // ---- the automap, one level a file ----
        {
            int trip = 0, same = 0, again = 0, nonEmpty = 0;
            foreach (var (w, h) in new[] { (30, 30), (1, 1), (7, 3), (4, 16) })
                for (int seed = 0; seed < Seeds; seed++)
                {
                    var m = GenMap(seed, w, h);
                    var files = MapFiles(m, w, h);
                    var back = MapBack(files);
                    if (MapDump(back) == MapDump(m)) trip++;
                    if (MapDump(m).Length > 0) nonEmpty++;
                    var shuffled = new SharedMap
                    {
                        Explored = Reversed(m.Explored).ToDictionary(kv => kv.Key, kv => kv.Value.AsEnumerable().Reverse().ToList()),
                        Seen = Reversed(m.Seen), Noticed = Reversed(m.Noticed).ToDictionary(kv => kv.Key, kv => kv.Value.AsEnumerable().Reverse().ToList()),
                    };
                    if (SameFiles(MapFiles(shuffled, w, h), files)) same++;
                    if (SameFiles(MapFiles(back, w, h), files)) again++;
                }
            Check($"automap level: {4 * Seeds} generated maps round trip (30x30, 1x1, 7x3, 4x16)", trip, 4 * Seeds);
            CheckAtLeast("automap level: and most of them hold something", nonEmpty, 3 * Seeds);
            Check("automap level: the same map in any insertion order, the same bytes", same, 4 * Seeds);
            Check("automap level: written, read and written again, the same bytes", again, 4 * Seeds);

            var m2 = new SharedMap();
            m2.Explored[3] = new List<int>();
            m2.Seen["3:0"] = 0; m2.Seen["3:899"] = long.MinValue; m2.Seen["05:1"] = 7; m2.Seen["4:1"] = 9;
            m2.Noticed["3:5"] = new List<int> { 9, 2, 9 }; m2.Noticed["3:6"] = new List<int>();
            var into = new SharedMap(); into.Seen["4:2"] = 1; into.Seen["3:7"] = 5;
            var size = AutomapLevelCodec.Decode(AutomapLevelCodec.Encode(m2, 3, 30, 30), into, 3);
            Check("automap level: an empty Explored stays, a 0 word stays, bit 63 of a word, Noticed as a set ascending",
                  MapDump(into), "E3=[];S3:0=0;S3:899=-9223372036854775808;S4:2=1;N3:5=[2,9];N3:6=[];");
            Check("automap level: the size back; another level's keys untouched, this level's replaced; a key the game never makes not held",
                  $"{size} {into.Seen.ContainsKey("4:2")} {into.Seen.ContainsKey("3:7")} {into.Seen.ContainsKey("05:1")}", "(30, 30) True False False");
            Check("automap level: HasLevel, for a level with nothing and one with a Seen word only",
                  $"{AutomapLevelCodec.HasLevel(m2, 9)} {AutomapLevelCodec.HasLevel(m2, 4)}", "False True");
            var bad = new SharedMap(); bad.Seen["1:900"] = 1;
            Check("automap level: a square outside the level is refused", Outcome(() => AutomapLevelCodec.Encode(bad, 1, 30, 30)), "refused ArgumentOutOfRangeException");
            bad = new SharedMap(); bad.Noticed["1:3"] = new List<int> { 64 };
            Check("automap level: a Noticed bit past 63 is refused", Outcome(() => AutomapLevelCodec.Encode(bad, 1, 30, 30)), "refused ArgumentOutOfRangeException");
            bad = new SharedMap(); bad.Explored[1] = new List<int> { -1 };
            Check("automap level: an Explored square of -1 is refused", Outcome(() => AutomapLevelCodec.Encode(bad, 1, 30, 30)), "refused ArgumentOutOfRangeException");
        }

        // ---- the dungeon, one level a file ----
        {
            int trip = 0, same = 0, again = 0, stampsBack = 0, stamps = 0;
            for (int seed = 0; seed < Seeds; seed++)
            {
                var d = GenDungeon(seed);
                var files = DungeonFiles(d);
                var back = DungeonBack(files);
                if (DungeonDump(back) == DungeonDump(d)) trip++;
                foreach (var (k, room) in d.Rooms)
                    foreach (var f in room.Foes)
                    {
                        if (double.IsNaN(f.Stamp) || double.IsInfinity(f.Stamp) || BitConverter.DoubleToInt64Bits(f.Stamp) == unchecked((long)0x8000000000000000)) stamps++; else continue;
                        if (back.Rooms[k].Foes.Any(b => BitConverter.DoubleToInt64Bits(b.Stamp) == BitConverter.DoubleToInt64Bits(f.Stamp))) stampsBack++;
                    }
                var shuffled = new DungeonState { Tally = Reversed(d.Tally) };
                foreach (var (k, v) in d.Rooms.Reverse()) shuffled.Rooms[k] = v;
                if (SameFiles(DungeonFiles(shuffled), files)) same++;
                if (SameFiles(DungeonFiles(back), files)) again++;
            }
            Check($"dungeon level: {Seeds} generated dungeons round trip (negative and extreme fields, area ids 0, -3 and int's ends, Gold's range, 0 to 8 Foes() records)", trip, Seeds);
            CheckAtLeast("dungeon level: NaN, infinite and -0 stamps among them", stamps, 50);
            Check("dungeon level: each NaN, infinite and -0 stamp back bit for bit", stampsBack, stamps);
            Check("dungeon level: the same dungeon in any insertion order, the same bytes", same, Seeds);
            Check("dungeon level: written, read and written again, the same bytes", again, Seeds);

            var d2 = new DungeonState();
            d2.Rooms["2:1"] = new RoomRecord();
            var six = new RoomRecord { Foes = new[] { new FoeSlot { Ref = 4 }, new FoeSlot(), new FoeSlot(), new FoeSlot(), new FoeSlot(), new FoeSlot { Hits = 2 } } };
            d2.Rooms["2:2"] = six;
            var back2 = new DungeonState();
            DungeonLevelCodec.Decode(DungeonLevelCodec.Encode(d2, 2), back2, 2);
            Check("dungeon level: a zeroed room is kept as a room; one with six records reads six, one with one reads the four",
                  $"{back2.Rooms.Count} {back2.Rooms["2:1"].Foes.Length} {back2.Rooms["2:2"].Foes.Length} {back2.Rooms["2:2"].Foes[5].Hits}", "2 4 6 2");
            Check("dungeon level: no tally is no tally, a tally of 0 is one",
                  $"{back2.Tally.ContainsKey(2)} {Outcome(() => { var t = new DungeonState(); t.Tally[2] = 0; var u = new DungeonState(); DungeonLevelCodec.Decode(DungeonLevelCodec.Encode(t, 2), u, 2); if (u.Tally[2] != 0) throw new ArgumentException(); })}",
                  "False read");
            var bad = new DungeonState(); bad.Rooms["1:1"] = new RoomRecord { Gold = 1.00001m };
            Check("dungeon level: a Gold with a fifth decimal place is refused", Outcome(() => DungeonLevelCodec.Encode(bad, 1)), "refused ArgumentException");
            Check("dungeon level: HasLevel", $"{DungeonLevelCodec.HasLevel(d2, 2)} {DungeonLevelCodec.HasLevel(d2, 3)}", "True False");
        }

        // ---- the world ----
        {
            var vals = new[] { 0, 1, 12, 15, -1, int.MaxValue, int.MinValue };
            Check($"world: {vals.Length} deepest levels back, int's ends among them", vals.Count(v => WorldCodec.Decode(WorldCodec.Encode(v)) == v), vals.Length);
            var into = new DungeonState();
            WorldCodec.Decode(WorldCodec.Encode(new DungeonState { DeepestReached = 9 }), into);
            Check("world: from and into a DungeonState", into.DeepestReached, 9);
        }

        // ---- the Library ----
        {
            int trip = 0, same = 0, again = 0;
            for (int seed = 0; seed < Seeds; seed++)
            {
                var s = GenLibrary(seed);
                var bytes = LibraryCodec.Encode(s);
                var back = LibraryCodec.Decode(bytes);
                if (LibraryDump(back) == LibraryDump(s)) trip++;
                if (LibraryCodec.Encode(new Librarian.Store { Entries = Reversed(s.Entries) }).AsSpan().SequenceEqual(bytes)) same++;
                if (LibraryCodec.Encode(back).AsSpan().SequenceEqual(bytes)) again++;
            }
            Check($"library: {Seeds} generated Libraries round trip (mr:, i:, m: keys and odd ones, short and long ends, unicode names)", trip, Seeds);
            Check("library: the same Library in any insertion order, the same bytes", same, Seeds);
            Check("library: written, read and written again, the same bytes", again, Seeds);
            var withNulls = new Librarian.Store();
            withNulls.Entries["mr:1"] = new LibraryRecord { Name = null!, Location = null! };
            withNulls.Entries["mr:2"] = null!;
            var nb = LibraryCodec.Decode(LibraryCodec.Encode(withNulls));
            Check("library: a null record is no record, a null name or place is \"\"", $"{nb.Entries.Count} [{nb.Entries["mr:1"].Name}] [{nb.Entries["mr:1"].Location}]", "1 [] []");
            Check("library: empty is the header alone", LibraryCodec.Encode(new Librarian.Store()).Length, Container.HeaderSize);
        }

        // ---- the Hall of Records ----
        {
            int trip = 0, same = 0, again = 0;
            for (int seed = 0; seed < Seeds; seed++)
            {
                var h = GenHall(seed);
                var bytes = RecordsCodec.Encode(h);
                var back = RecordsCodec.Decode(bytes);
                if (HallDump(back) == HallDump(h)) trip++;
                if (RecordsCodec.Encode(new HallRecords { Records = Reversed(h.Records) }).AsSpan().SequenceEqual(bytes)) same++;
                if (RecordsCodec.Encode(back).AsSpan().SequenceEqual(bytes)) again++;
            }
            Check($"records: {Seeds} generated Halls round trip (Currency's ends, a fraction, unicode holders, day serials' ends)", trip, Seeds);
            Check("records: the same Hall in any insertion order, the same bytes", same, Seeds);
            Check("records: written, read and written again, the same bytes", again, Seeds);
            Check("records: the new game's Hall back", HallDump(RecordsCodec.Decode(RecordsCodec.Encode(HallRecords.Fresh()))), HallDump(HallRecords.Fresh()));
        }

        // ---- the store and the pens ----
        {
            int trip = 0, same = 0, again = 0, ptrip = 0, psame = 0, pagain = 0;
            string?[] keyedBy = { null, Confinement.ByRef, "", "Zoë" };
            for (int seed = 0; seed < Seeds; seed++)
            {
                var r = new Random(seed);
                var s = new StoreStock { Shelf = GenCounts(r) };
                var bytes = StoreCodec.Encode(s);
                var back = StoreCodec.Decode(bytes);
                if (CountsDump(back.Shelf) == CountsDump(s.Shelf)) trip++;
                if (StoreCodec.Encode(new StoreStock { Shelf = Reversed(s.Shelf) }).AsSpan().SequenceEqual(bytes)) same++;
                if (StoreCodec.Encode(back).AsSpan().SequenceEqual(bytes)) again++;

                var p = new Confinement { KeyedBy = keyedBy[seed % keyedBy.Length], Pens = GenCounts(r) };
                var pbytes = ConfinementCodec.Encode(p);
                var pback = ConfinementCodec.Decode(pbytes);
                if (CountsDump(pback.Pens) == CountsDump(p.Pens) && pback.KeyedBy == p.KeyedBy) ptrip++;
                if (ConfinementCodec.Encode(new Confinement { KeyedBy = p.KeyedBy, Pens = Reversed(p.Pens) }).AsSpan().SequenceEqual(pbytes)) psame++;
                if (ConfinementCodec.Encode(pback).AsSpan().SequenceEqual(pbytes)) pagain++;
            }
            Check($"store: {Seeds} generated shelves round trip (negative ids and counts, keys not in the game's form kept)", trip, Seeds);
            Check("store: the same shelves in any insertion order, the same bytes", same, Seeds);
            Check("store: written, read and written again, the same bytes", again, Seeds);
            Check($"confinement: {Seeds} generated pens round trip (KeyedBy none, Ref, empty, unicode)", ptrip, Seeds);
            Check("confinement: the same pens in any insertion order, the same bytes", psame, Seeds);
            Check("confinement: written, read and written again, the same bytes", pagain, Seeds);
        }

        // ---- the guild log ----
        {
            int trip = 0, again = 0;
            for (int seed = 0; seed < Seeds; seed++)
            {
                var log = GenLog(seed);
                var bytes = GuildLogCodec.Encode(log);
                var back = GuildLogCodec.Decode(bytes);
                if (LogDump(back) == LogDump(log)) trip++;
                if (GuildLogCodec.Encode(back).AsSpan().SequenceEqual(bytes)) again++;
            }
            Check($"guild log: {Seeds} generated logs round trip, in their own order (not sorted)", trip, Seeds);
            Check("guild log: written, read and written again, the same bytes", again, Seeds);
        }
    }

    // ------------------------------------------------------------------ golden bytes

    /// <summary>
    /// One small state per kind and the exact bytes it gives. A change to any layout fails here: it
    /// must come with a new kind or section version (and a reader of the old one), and then these
    /// are written again. docs/SAVE_FORMAT.md walks through the world and store files byte by byte.
    /// </summary>
    private static void CodecGoldenChecks()
    {
        Check("golden: world, deepest level 12", Hex(WorldCodec.Encode(12)), GoldenWorld);

        var map = new SharedMap();
        map.Merge(1, new[] { (0, 0), (1, 0), (1, 1), (3, 2) }, 4);
        map.Record(1, 1, 0, 4, 0); map.Record(1, 1, 0, 4, 2); map.Record(1, 1, 1, 4, 8); map.Record(1, 3, 2, 4, 63);
        map.Note(1, 1, 1, 4, 9); map.Note(1, 1, 1, 4, 2);
        Check("golden: automap level, 4 by 3", Hex(AutomapLevelCodec.Encode(map, 1, 4, 3)), GoldenAutomap);

        var d = new DungeonState();
        d.Tally[3] = 41;
        var room = new RoomRecord { TreasureClass = 2, Lead = 17, Gold = 12.5m, ChestLock = 1 };
        room.Foes[0] = new FoeSlot { Ref = 17, KnownAs = 17, GroupCount = 2, Hits = 30, MaxHits = 33, Alignment = 3, Engaged = 1, Stamp = 3600.5 };
        d.Rooms["3:2"] = room;
        var emptied = new RoomRecord(); emptied.Foes[0].Ref = -1; emptied.Foes[0].Stamp = 41000.25;
        d.Rooms["3:7"] = emptied;
        Check("golden: dungeon level", Hex(DungeonLevelCodec.Encode(d, 3)), GoldenDungeon);

        var lib = new Librarian.Store();
        lib.Entries["i:12"] = new LibraryRecord { Id = 12, Known = 2, NSeen = 1, Name = "Bob", MonId = 7, LastSeen = 46001, Location = "the City" };
        lib.Entries["mr:5"] = new LibraryRecord { Id = 7, Known = 3, NSeen = 2, Name = "Zoë", LastSeen = 46000, Location = "3", NDeaths = 1 };
        Check("golden: library", Hex(LibraryCodec.Encode(lib)), GoldenLibrary);

        var hall = new HallRecords();
        hall.Records[(int)HallRecords.Kind.Wealthiest] = new HallRecords.Record { Value = VbCurrency.FromRaw(10_005_000), Holder = "Zoë", Day = 0 };
        hall.Records[(int)HallRecords.Kind.Strength] = new HallRecords.Record { Value = 18, Holder = "Bob", Day = 46000 };
        Check("golden: records", Hex(RecordsCodec.Encode(hall)), GoldenRecords);

        var store = new StoreStock(); store.Shelf["300:0"] = 1; store.Shelf["12:1"] = 3;
        Check("golden: store", Hex(StoreCodec.Encode(store)), GoldenStore);

        var pens = new Confinement { KeyedBy = Confinement.ByRef }; pens.Pens["17:3"] = 9; pens.Pens["5:2"] = 1;
        Check("golden: confinement", Hex(ConfinementCodec.Encode(pens)), GoldenConfinement);

        var log = new List<GuildLog.Entry> { new(0, 46000, GuildLog.Wrote.JoinedGuild("Bob")), new(3, 45999, "x") };
        Check("golden: guild log", Hex(GuildLogCodec.Encode(log)), GoldenGuildLog);

        // and each golden file reads back to its state
        Check("golden: each reads back to its state",
              $"{WorldCodec.Decode(Convert.FromHexString(GoldenWorld))} "
              + $"{MapDump(MapBack(new() { [1] = Convert.FromHexString(GoldenAutomap) })) == MapDump(map)} "
              + $"{DungeonDump(DungeonBack(new() { [3] = Convert.FromHexString(GoldenDungeon) })) == DungeonDump(d)} "
              + $"{LibraryDump(LibraryCodec.Decode(Convert.FromHexString(GoldenLibrary))) == LibraryDump(lib)} "
              + $"{HallDump(RecordsCodec.Decode(Convert.FromHexString(GoldenRecords))) == HallDump(hall)} "
              + $"{CountsDump(StoreCodec.Decode(Convert.FromHexString(GoldenStore)).Shelf) == CountsDump(store.Shelf)} "
              + $"{CountsDump(ConfinementCodec.Decode(Convert.FromHexString(GoldenConfinement)).Pens) == CountsDump(pens.Pens)} "
              + $"{LogDump(GuildLogCodec.Decode(Convert.FromHexString(GoldenGuildLog))) == LogDump(log)}",
              "12 True True True True True True True");
    }

    private const string GoldenWorld = "4F444A1A0300010006000000B877AD1EDB3956BB010001000118";
    private const string GoldenAutomap =
        "4F444A1A040001002D000000804262DA37E54507010001000204030200010002230803000100110301050480020680808080808080808001040001000401058404";
    private const string GoldenDungeon =
        "4F444A1A0500010034000000F10806CFCD1912A50100010001520200010029020437042290A10F0201E70A2222043C420602000000000021AC400E2001010801000000000805E440";
    private const string GoldenLibrary =
        "4F444A1A060001003800000045B2ED77B93EFEBC010001001504013303426F62045A6FC3AB087468652043697479020001001902000A0E06040200E0CE0500020118180402010EE2CE050300";
    private const string GoldenRecords = "4F444A1A070001001C0000004993316236B8FC9601000100170200C0FC1503426F62E0CE051090A8C509045A6FC3AB00";
    private const string GoldenStore = "4F444A1A080001000D000000AEA9EE48D49B4622010001000802180206D8040002";
    private const string GoldenConfinement = "4F444A1A090001001600000065F29749049ED11E010001000501035265660200010007020A0402220612";
    private const string GoldenGuildLog =
        "4F444A1A0B00010028000000C42DBF38ABDA473D01000100230200E0CE051722426F6222206A6F696E6564206F7572206775696C642E06DECE050178";
}
