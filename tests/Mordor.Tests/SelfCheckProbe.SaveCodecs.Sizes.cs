using Mordor.Core;
using Mordor.Core.Storage.Binary;

public static partial class SelfCheckProbe
{
    /// <summary>
    /// A world of the size of a played one, made up (docs/design/SAVES-0.2.md 5.2 counted a real
    /// folder: 8,546 explored squares, 7,712 Seen and 1,067 Noticed entries over 12 levels; 1,692
    /// rooms and 2,787 Foes() records; 509 Library records), written as 0.1 writes it - each class's
    /// own Save, into a scratch folder - and as the binary files, and the sizes printed side by
    /// side. No saves are read.
    /// </summary>
    private static void CodecSizeReport()
    {
        var r = new Random(20261128);
        const int W = 30, H = 30, Levels = 12;

        // ---- the automap: 12 levels, the counts spread deep to shallow ----
        var map = new SharedMap();
        int[] explored = { 900, 880, 860, 840, 800, 760, 720, 680, 640, 600, 500, 366 };
        int seenLeft = 7712, noticedLeft = 1067, exploredAll = explored.Sum();
        for (int level = 1; level <= Levels; level++)
        {
            var cells = Enumerable.Range(0, W * H).OrderBy(_ => r.Next()).Take(explored[level - 1]).ToList();
            map.Merge(level, cells.Select(i => (i % W, i / W)), W);
            int seen = level == Levels ? seenLeft : (int)Math.Round(7712.0 * explored[level - 1] / exploredAll);
            int noticed = level == Levels ? noticedLeft : (int)Math.Round(1067.0 * explored[level - 1] / exploredAll);
            seenLeft -= seen; noticedLeft -= noticed;
            foreach (int i in cells.Take(seen))
            {
                // walls and doors on most squares (the low bits), something more on a few
                long word = r.Next(1, 256);
                if (r.Next(7) == 0) word |= 1L << r.Next(8, 22);
                map.Seen[$"{level}:{i}"] = word;
            }
            foreach (int i in cells.OrderBy(_ => r.Next()).Take(noticed))
                map.Noticed[$"{level}:{i}"] = new List<int> { r.Next(8, 22) };
        }

        // ---- the dungeon: 1,692 rooms over 12 levels, 2,787 Foes() records ----
        var dungeon = new DungeonState { DeepestReached = Levels };
        var foeCounts = Enumerable.Repeat(1, 1692).ToArray();
        for (int extra = 2787 - 1692; extra > 0;)
        {
            int k = r.Next(foeCounts.Length);
            if (foeCounts[k] < 4) { foeCounts[k]++; extra--; }
        }
        int roomNo = 0;
        for (int level = 1; level <= Levels; level++)
        {
            dungeon.Tally[level] = r.Next(30, 70);
            foreach (int area in Enumerable.Range(1, 199).OrderBy(_ => r.Next()).Take(141).OrderBy(a => a))
            {
                bool emptied = r.Next(5) < 2;
                var room = new RoomRecord
                {
                    TreasureClass = r.Next(3) == 0 ? 0 : r.Next(2, 4), Gold = r.Next(10) == 0 ? r.Next(0, 90_000) + 0.5m : r.Next(0, 90_000),
                    ChestTrap = r.Next(3) == 0 ? 0 : 1 << r.Next(0, 14), ChestLock = r.Next(2),
                };
                int n = foeCounts[roomNo++];
                for (int i = 0; i < n; i++)
                {
                    int monster = r.Next(1, 420), hits = r.Next(5, 900);
                    room.Foes[i] = new FoeSlot
                    {
                        Ref = emptied && i == 0 ? -1 : monster, KnownAs = r.Next(4) == 0 ? r.Next(1, 420) : monster,
                        GroupCount = emptied ? 0 : r.Next(1, 9), Att = r.Next(5, 260), Def = r.Next(5, 260), Hits = r.Next(1, hits + 1), MaxHits = hits,
                        Alignment = r.Next(1, 4), IdLevel = r.Next(0, 4), Engaged = i == 0 ? r.Next(2) : 0, JoinOffer = i == 0 && r.Next(5) == 0 ? r.Next(1, 4) : 0,
                        Stamp = (double)(float)(r.NextDouble() * 86400),
                    };
                }
                room.Lead = emptied ? 0 : room.Foes[0].Ref;
                dungeon.StoreRoom(level, area, room);
            }
        }

        // ---- the Library: 509 records, five finders ----
        var lib = new Librarian.Store();
        string[] finders = { "Crashland", "Nimblefingers", "Zoë", "Bob the Brave", "Ge'nal" };
        foreach (int m in Enumerable.Range(1, 420).OrderBy(_ => r.Next()).Take(250))
            lib.Entries[Librarian.Store.MonsterPrefix + Inv(m)] = new LibraryRecord
            {
                Id = (short)(m + r.Next(0, 3)), Known = (short)r.Next(1, 4), NSeen = r.Next(1, 3000), Name = finders[r.Next(finders.Length)],
                LastSeen = r.Next(45_900, 46_400), Location = Inv(r.Next(1, 16)), NDeaths = (short)r.Next(0, 60),
            };
        foreach (int it in Enumerable.Range(1, 900).OrderBy(_ => r.Next()).Take(259))
            lib.Entries[Librarian.Store.ItemPrefix + Inv(it)] = new LibraryRecord
            {
                Id = (short)it, Known = (short)r.Next(0, 4), NSeen = r.Next(1, 40), Name = finders[r.Next(finders.Length)], MonId = (short)r.Next(0, 420),
                LastSeen = r.Next(45_900, 46_400), Location = r.Next(6) == 0 ? "the City" : Inv(r.Next(1, 16)),
            };

        // ---- the Hall, the store's shelves, the pens and the guild log ----
        var hall = HallRecords.Fresh();
        var store = new StoreStock();
        foreach (int it in Enumerable.Range(1, 900).OrderBy(_ => r.Next()).Take(300)) store.Shelf[Inv(it) + ":" + Inv(r.Next(0, 4))] = r.Next(1, 10);
        var pens = new Confinement();
        foreach (int m in Enumerable.Range(1, 420).OrderBy(_ => r.Next()).Take(12)) pens.Pens[Inv(m) + ":" + Inv(r.Next(1, 4))] = r.Next(1, 10);
        var log = new List<GuildLog.Entry>();
        for (int i = 0; i < 330; i++)
        {
            string who = finders[r.Next(finders.Length)];
            string text = r.Next(5) switch
            {
                0 => GuildLog.Wrote.Titled(who, "Journeyman of the Sword", r.Next(2, 200)),
                1 => GuildLog.Wrote.DiedOnLevel(who, r.Next(1, 16)),
                2 => GuildLog.Wrote.Resurrected(who, finders[r.Next(finders.Length)]),
                3 => GuildLog.Wrote.QuestForMonster(who, "Ice Troll"),
                _ => GuildLog.Wrote.SetRecord(who, HallRecords.LogName((HallRecords.Kind)r.Next(12)), Inv(r.Next(1, 1_000_000))),
            };
            log.Add(new GuildLog.Entry(r.Next(0, 12), 46_000 + i / 3, text));
        }

        // ---- the binary files, each read back ----
        var mapFiles = MapFiles(map, W, H);
        var dungeonFiles = DungeonFiles(dungeon);
        byte[] world = WorldCodec.Encode(dungeon), library = LibraryCodec.Encode(lib), records = RecordsCodec.Encode(hall),
               shelves = StoreCodec.Encode(store), confinement = ConfinementCodec.Encode(pens), guildLog = GuildLogCodec.Encode(log);
        Check("size report: the world of a played folder's size, every file read back as it was",
              $"{MapDump(MapBack(mapFiles)) == MapDump(map)} {DungeonDump(DungeonBack(dungeonFiles)) == DungeonDump(dungeon)} {WorldCodec.Decode(world)} "
              + $"{LibraryDump(LibraryCodec.Decode(library)) == LibraryDump(lib)} {HallDump(RecordsCodec.Decode(records)) == HallDump(hall)} "
              + $"{CountsDump(StoreCodec.Decode(shelves).Shelf) == CountsDump(store.Shelf)} {CountsDump(ConfinementCodec.Decode(confinement).Pens) == CountsDump(pens.Pens)} "
              + $"{LogDump(GuildLogCodec.Decode(guildLog)) == LogDump(log)}",
              "True True 12 True True True True True");
        Check("size report: the counts are the doc's",
              $"{map.Explored.Values.Sum(v => v.Count)} {map.Seen.Count} {map.Noticed.Count} {dungeon.Rooms.Count} {dungeon.Rooms.Values.Sum(x => x.Foes.Count(f => f.Ref != 0))} {lib.Entries.Count}",
              "8546 7712 1067 1692 2787 509");

        // ---- 0.1's files, by 0.1's own writers, in a scratch folder ----
        string scratch = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "mordor-codecsizes-" + Guid.NewGuid().ToString("N")[..8])).FullName;
        try
        {
            map.Save(scratch); dungeon.Save(scratch); lib.Save(scratch); hall.Save(scratch); store.Save(scratch); pens.Save(scratch);
            GuildLog.Rewrite(scratch, log);
            var folder = new SaveFolder(scratch);
            long Len(string p) => File.Exists(p) ? new FileInfo(p).Length : -1;
            var rows = new List<(string Kind, long Json, long Bin, string Note)>
            {
                ("automap", Len(folder.AutomapFile), mapFiles.Values.Sum(f => (long)f.Length), $"{mapFiles.Count} files, largest {Thousands(mapFiles.Values.Max(f => f.Length))} B"),
                ("dungeon", Enumerable.Range(1, Levels).Sum(l => Len(folder.DungeonLevelFile(l))), dungeonFiles.Values.Sum(f => (long)f.Length),
                    $"{dungeonFiles.Count} files, largest {Thousands(dungeonFiles.Values.Max(f => f.Length))} B (0.1's largest {Thousands(Enumerable.Range(1, Levels).Max(l => Len(folder.DungeonLevelFile(l))))} B)"),
                ("world", Len(folder.DungeonFile), world.Length, "0.1: dungeon.json"),
                ("library", Len(folder.LibraryFile), library.Length, ""),
                ("records", Len(folder.RecordsFile), records.Length, ""),
                ("store", Len(folder.StoreFile), shelves.Length, ""),
                ("confinement", Len(folder.ConfinementFile), confinement.Length, "0.1 with its junk Entries array"),
                ("guild log", Len(folder.GuildLogFile), guildLog.Length, "0.1: MDATA9.MDR, Int32 counts"),
            };
            foreach (var (kind, json, bin, note) in rows)
                Console.WriteLine($"  size  {kind,-12} 0.1 {Thousands(json),9} B   0.2 binary {Thousands(bin),7} B   {100.0 * bin / json,5:0.0}%   {note}");
            long jsonAll = rows.Sum(x => x.Json), binAll = rows.Sum(x => x.Bin);
            Console.WriteLine($"  size  {"in all",-12} 0.1 {Thousands(jsonAll),9} B   0.2 binary {Thousands(binAll),7} B   {100.0 * binAll / jsonAll,5:0.0}%");
            Check("size report: every 0.1 file was written", rows.Count(x => x.Json > 0), rows.Count);
            Check("size report: each binary file smaller than the 0.1 file it replaces", string.Join(" ", rows.Where(x => x.Bin >= x.Json).Select(x => x.Kind)), "");
        }
        finally
        {
            try { Directory.Delete(scratch, true); } catch { }
        }
    }
}
