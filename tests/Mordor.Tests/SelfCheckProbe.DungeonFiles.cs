using System.Text.Json;
using Mordor.Core;
using Mordor.Core.Storage;

public static partial class SelfCheckProbe
{
    /// <summary>
    /// The dungeon's rooms on disk (DungeonState): a binary file per level, world/dungeon/NN.bin, and
    /// the deepest level in world/world.bin, each written only when it changed and replacing the one
    /// before, which stays as .prev; a level file that will not read set aside and never written over;
    /// the old single dungeon.json of 0.1.8 still read, in memory, as the levels it holds (the 0.1
    /// reader's), and 0.1's split form made from it; the files carried by Backup and Restore and never
    /// taken for a damaged character. Only scratch folders.
    /// </summary>
    private static void DungeonFilesChecks(string dir)
    {
        Console.WriteLine("\nthe dungeon's files: one per level (DungeonState, world/dungeon/NN.bin)");
        string scratch = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "mordor-dungeonfiles-" + Guid.NewGuid().ToString("N")[..8])).FullName;
        var oldSafeLog = SafeFile.Log;
        var log = new List<string>();
        SafeFile.Log = log.Add;
        var written = new List<string>();
        try
        {
            string Folder(string name) => Directory.CreateDirectory(Path.Combine(scratch, name)).FullName;
            // the dungeon's files of a saves folder, relative to it, '/' between the parts; no .prev
            string Names(string folder) => string.Join(" ", Directory.Exists(Path.Combine(folder, "world"))
                ? Directory.GetFiles(Path.Combine(folder, "world"), "*", SearchOption.AllDirectories)
                    .Select(f => Path.GetRelativePath(folder, f).Replace('\\', '/'))
                    .Where(n => (n.StartsWith("world/dungeon/") || n == "world/world.bin") && !n.EndsWith(".prev"))
                    .OrderBy(n => n, StringComparer.Ordinal)
                : Enumerable.Empty<string>());
            string Short(string p) => Path.GetRelativePath(Path.GetDirectoryName(Path.GetDirectoryName(p)!)!, p).Replace('\\', '/');
            // a record in full, every field, to compare rooms by what they hold and not by DungeonState.Same;
            // Gold by its value (the file holds Currency's ten-thousandths, not a decimal's trailing zeros)
            string Full(RoomRecord r)
            {
                decimal g = r.Gold;
                r.Gold = g / 1.0000000000000000000000000000m;
                try { return JsonSerializer.Serialize(r); } finally { r.Gold = g; }
            }
            string AllRooms(DungeonState s) => string.Join("\n", s.Rooms.Where(kv => !DungeonState.Same(kv.Value, new RoomRecord()))
                                                                         .OrderBy(kv => kv.Key, StringComparer.Ordinal)
                                                                         .Select(kv => kv.Key + "=" + Full(kv.Value)));
            string Tallies(DungeonState s) => string.Join(" ", s.Tally.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key}:{kv.Value}"));
            RoomRecord Room(int seed)
            {
                var r = new RoomRecord { TreasureClass = seed % 4, Lead = seed * 3, Gold = 100.25m * seed, ChestTrap = seed % 2 * 8, ChestLock = seed % 2 };
                r.Foes[0].Ref = seed; r.Foes[0].KnownAs = seed + 1; r.Foes[0].GroupCount = 1 + seed % 5; r.Foes[0].Att = 3; r.Foes[0].Def = 4;
                r.Foes[0].Hits = 7 + seed; r.Foes[0].MaxHits = 9 + seed; r.Foes[0].Alignment = 2; r.Foes[0].IdLevel = 1;
                r.Foes[0].Engaged = 1; r.Foes[0].JoinOffer = seed % 3; r.Foes[0].Stamp = 3600.5 + seed;
                if (seed % 3 == 0) { r.Foes[2].Ref = seed + 2; r.Foes[2].GroupCount = 2; r.Foes[2].Hits = 5; }   // a gap before a third group
                return r;
            }
            RoomRecord Emptied(double at) { var r = new RoomRecord(); r.Foes[0].Ref = -1; r.Foes[0].Stamp = at; return r; }
            void Copy(string from, string to)
            {
                foreach (string f in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
                {
                    string t = Path.Combine(to, Path.GetRelativePath(from, f));
                    Directory.CreateDirectory(Path.GetDirectoryName(t)!);
                    File.Copy(f, t, overwrite: true);
                }
            }

            // ---- a round trip: rooms on several levels, a level with none, the tallies, the deepest level ----
            string trip = Folder("trip");
            var made = new DungeonState { DeepestReached = 12 };
            for (int a = 1; a <= 30; a++) made.StoreRoom(1, a, Room(a));
            made.StoreRoom(5, 7, Room(40));
            made.StoreRoom(5, 8, Emptied(41000.25));
            made.StoreRoom(5, 9, new RoomRecord());                     // a room stored as the zeroed records
            made.StoreRoom(12, 199, Room(50));
            made.MarkCleared(12, 3, new DateTime(2026, 11, 27, 9, 30, 15), 60);
            made.Tally[5] = 0;                                         // every room emptied: a tally of 0 is not "none"
            made.NoteRefilled(7, 40);                                  // a level with a tally and no rooms
            made.Save(trip);
            Check("round trip: a file for each level with anything in it, and world.bin", Names(trip),
                  "world/dungeon/01.bin world/dungeon/05.bin world/dungeon/07.bin world/dungeon/12.bin world/world.bin");
            var back = DungeonState.Load(trip);
            Check("round trip: every room's records back as stored", AllRooms(back) == AllRooms(made) && AllRooms(made).Length > 0, true);
            Check("round trip: the zeroed room reads as the zeroed records", Full(back.LoadRoom(5, 9)) == Full(new RoomRecord()), true);
            Check("round trip: the tallies, a 0 among them", Tallies(back), Tallies(made));
            Check("round trip: a level with no tally keeps its seed value", back.TallyOf(2, 50), 50);
            Check("round trip: a level never written has no rooms", back.Rooms.Keys.Any(k => k.StartsWith("2:") || k.StartsWith("3:")), false);
            Check("round trip: the deepest level", back.DeepestReached, 12);
            Check("round trip: no .tmp left", Directory.GetFiles(trip, "*" + SafeFile.TempSuffix, SearchOption.AllDirectories).Length, 0);
            var tripFolder = new SaveFolder(trip);
            Check("each a binary world file (the container's magic)",
                  string.Join(" ", Directory.GetFiles(tripFolder.DungeonDir).Append(tripFolder.WorldStateFile).Select(f => File.ReadAllBytes(f)[..4].SequenceEqual("ODJ\u001A"u8.ToArray()))),
                  "True True True True True");

            // ---- a room or level not in the files reads as zero ----
            string sparse = Folder("sparse");
            var few = new DungeonState();
            few.StoreRoom(3, 4, Emptied(3600));
            few.Save(sparse);
            var thin = DungeonState.Load(sparse);
            Check("a room as stored, the missing records zeroed", Full(thin.LoadRoom(3, 4)) == Full(Emptied(3600)), true);
            Check("a room not in the file, and a level with no file, read as zeroed", Full(thin.LoadRoom(3, 5)) == Full(new RoomRecord())
                  && Full(thin.LoadRoom(6, 1)) == Full(new RoomRecord()) && thin.TallyOf(6, 44) == 44, true);
            File.Delete(new SaveFolder(sparse).WorldStateFile);
            Check("no world.bin: the deepest level 0", DungeonState.Load(sparse).DeepestReached, 0);
            Check("...and read as a room always was: occupied by the never-set stamp's rule",
                  thin.IsOccupied(3, 9, 50, new DateTime(2026, 11, 27, 12, 0, 0)), new DungeonState().IsOccupied(3, 9, 50, new DateTime(2026, 11, 27, 12, 0, 0)));

            // ---- dirty tracking: a save writes only what changed ----
            DungeonState.BeforeWrite = p => written.Add(Short(p));
            string dirty = Folder("dirty");
            Copy(trip, dirty);
            var st = DungeonState.Load(dirty);
            written.Clear();
            st.Save(dirty);
            Check("dirty: a save with nothing changed writes nothing", string.Join(" ", written), "");
            st.StoreRoom(1, 4, st.LoadRoom(1, 4));
            st.StoreRoom(9, 2, new RoomRecord());
            st.Save(dirty);
            Check("dirty: a room stored as it was (or zeroed where nothing was) writes nothing", string.Join(" ", written), "");
            byte[] fiveBefore = File.ReadAllBytes(new SaveFolder(dirty).DungeonLevelFile(5));
            var changed = st.LoadRoom(5, 7); changed.Foes[0].Hits--;
            st.StoreRoom(5, 7, changed);
            st.Save(dirty);
            Check("dirty: a room changed on level 5 writes dungeon/05.bin and nothing else", string.Join(" ", written), "dungeon/05.bin");
            Check("dirty: ...the file it replaced kept as 05.bin.prev", File.ReadAllBytes(new SaveFolder(dirty).DungeonLevelFile(5) + ".prev").SequenceEqual(fiveBefore), true);
            written.Clear();
            st.Save(dirty);
            Check("dirty: ...and the save after it, nothing", string.Join(" ", written), "");
            st.MarkCleared(1, 6, new DateTime(2026, 11, 27, 10, 0, 0), 60);
            st.Save(dirty);
            Check("dirty: a won fight on level 1 (the room and the tally) writes dungeon/01.bin", string.Join(" ", written), "dungeon/01.bin");
            written.Clear();
            st.NoteRefilled(2, 50);
            st.Save(dirty);
            Check("dirty: a tally alone (a refill of level 2) writes that level's file", string.Join(" ", written), "dungeon/02.bin");
            written.Clear();
            st.NoteDepth(13);
            st.Save(dirty);
            Check("dirty: a new deepest level writes world.bin alone", string.Join(" ", written), "world/world.bin");
            written.Clear();
            DungeonState.BeforeWrite = p => { written.Add(Short(p)); if (p.EndsWith("05.bin")) throw new IOException("the disk is full"); };
            var hurt = st.LoadRoom(5, 7); hurt.Foes[0].Hits--;
            st.StoreRoom(5, 7, hurt);
            st.Save(dirty);
            DungeonState.BeforeWrite = p => written.Add(Short(p));
            written.Clear();
            st.Save(dirty);
            Check("dirty: a level that could not be written is written at the next save", string.Join(" ", written), "dungeon/05.bin");
            Check("dirty: ...and holds what was stored", Full(DungeonState.Load(dirty).LoadRoom(5, 7)) == Full(hurt), true);
            {
                // every field of a room counts: a change to any one of them is a change to write
                var missed = new List<string>();
                foreach (var p in typeof(FoeSlot).GetProperties().Where(p => p.CanWrite))
                    for (int slot = 0; slot < 4; slot++)
                    {
                        var r = new RoomRecord();
                        p.SetValue(r.Foes[slot], Convert.ChangeType(1, p.PropertyType));
                        if (DungeonState.Same(r, new RoomRecord())) missed.Add($"Foes[{slot}].{p.Name}");
                    }
                foreach (var p in typeof(RoomRecord).GetProperties().Where(p => p.CanWrite && p.Name != nameof(RoomRecord.Foes)))
                {
                    var r = new RoomRecord();
                    p.SetValue(r, Convert.ChangeType(1, p.PropertyType));
                    if (DungeonState.Same(r, new RoomRecord())) missed.Add(p.Name);
                }
                Check("dirty: a change to any field of any record is seen (DungeonState.Same)", string.Join(" ", missed), "");
            }
            {
                // a state made whole (an import) is written whole: a level it has nothing for is emptied
                string whole = Folder("whole");
                Copy(trip, whole);
                var fresh = new DungeonState { DeepestReached = 2 };
                fresh.StoreRoom(2, 1, Room(3));
                fresh.Save(whole);
                var w = DungeonState.Load(whole);
                Check("a new state saved over a world replaces it whole, the levels it lacks emptied",
                      $"{w.Rooms.Count} {w.Tally.Count} {w.DeepestReached} {Names(whole)}",
                      "1 0 2 world/dungeon/01.bin world/dungeon/02.bin world/dungeon/05.bin world/dungeon/07.bin world/dungeon/12.bin world/world.bin");
            }
            DungeonState.BeforeWrite = null;

            // ---- a level file that will not read: set aside, and never written over this run ----
            {
                string bad = Folder("bad");
                Copy(trip, bad);
                var bf = new SaveFolder(bad);
                byte[] five = File.ReadAllBytes(bf.DungeonLevelFile(5));
                byte[] torn = five[..^2];
                File.WriteAllBytes(bf.DungeonLevelFile(5), torn);
                SaveRecovery.TakeNotices();
                var hit = DungeonState.Load(bad);
                var aside = Directory.Exists(bf.DamagedDir) ? Directory.GetFiles(bf.DamagedDir, "world-dungeon-05-*.bin") : Array.Empty<string>();
                Check("damaged level: set aside to recovery/damaged/world-dungeon-05-<time>.bin, whole, and gone from world/",
                      $"{aside.Length} {aside.Length == 1 && File.ReadAllBytes(aside[0]).SequenceEqual(torn)} {File.Exists(bf.DungeonLevelFile(5))}", "1 True False");
                Check("damaged level: the player told, the crash log too",
                      $"{SaveRecovery.TakeNotices().Count(n => n.Contains("world/dungeon/05.bin") && n.Contains("recovery/damaged"))} {log.Any(l => l.Contains("05.bin") && l.Contains("set aside"))}", "1 True");
                Check("damaged level: its rooms read as empty, the other levels as they were",
                      $"{hit.Rooms.Keys.Any(k => k.StartsWith("5:"))} {AllRooms(hit) == string.Join("\n", AllRooms(made).Split('\n').Where(l => !l.StartsWith("5:")))}", "False True");
                var room = Room(60);
                hit.StoreRoom(5, 7, room);
                hit.StoreRoom(1, 2, room);
                hit.Save(bad);
                DungeonState.Load(bad).Save(bad);
                Check("damaged level: a change to it is not written this run, a change elsewhere is",
                      $"{File.Exists(bf.DungeonLevelFile(5))} {Full(DungeonState.Load(bad).LoadRoom(1, 2)) == Full(room)}", "False True");
                WorldFiles.Forget();   // a new start: the level begins afresh
                var next = DungeonState.Load(bad);
                next.StoreRoom(5, 7, room);
                next.Save(bad);
                Check("damaged level: the next start writes the level anew; the damaged file stays in recovery",
                      $"{Full(DungeonState.Load(bad).LoadRoom(5, 7)) == Full(room)} {File.Exists(aside.FirstOrDefault() ?? "")}", "True True");
            }

            // ---- the old single dungeon.json (0.1.8 and before), read in memory as 0.1 read it ----
            // as 0.1.8 wrote it: the whole state, indented, rooms keyed "level:area"
            var legacy = new DungeonState { DeepestReached = 9 };
            for (int a = 1; a <= 40; a++) legacy.StoreRoom(1 + a % 4, a, a % 5 == 0 ? Emptied(1000 + a) : Room(a));
            legacy.StoreRoom(9, 17, new RoomRecord());
            legacy.Tally[2] = 31; legacy.Tally[3] = 0;
            string legacyText = JsonSerializer.Serialize(legacy, new JsonSerializerOptions { WriteIndented = true });
            // a save from before the rooms were stored: an emptied room as a stamp alone, one a UTC tick count
            string withStamps = legacyText.TrimEnd().TrimEnd('}') + ",\"Cleared\":{\"6:4\":7200.5,\"6:5\":638000000000000000},\"Spawned\":{\"6:6\":3.5}}";
            var expect = JsonSerializer.Deserialize<DungeonState>(legacyText)!;
            expect.StoreRoom(6, 4, Emptied(7200.5));
            var single = DungeonState.FromFiles(("dungeon.json", () => withStamps), Array.Empty<(string, Func<string>)>(), log.Add);
            Check("0.1's single dungeon.json: read in memory as its levels, said to be the single file",
                  $"{AllRooms(single) == AllRooms(expect)} {single.FromSingleFile} {Tallies(single)} {single.DeepestReached}", "True True 2:31 3:0 9");
            Check("...the old save's stamp a room emptied; a tick count dropped, as before",
                  $"{Full(single.LoadRoom(6, 4)) == Full(Emptied(7200.5))} {single.Rooms.ContainsKey("6:5")}", "True False");
            var splitFiles = single.ToV01Files();
            Check("...and 0.1's split form made from it (ToV01Files), as 0.1 wrote it",
                  string.Join(" ", splitFiles.Keys), "dungeon-01.json dungeon-02.json dungeon-03.json dungeon-04.json dungeon-06.json dungeon-09.json dungeon.json");
            Check("...its dungeon.json the layout number and the deepest level", System.Text.Encoding.UTF8.GetString(splitFiles["dungeon.json"]),
                  "{\"Format\":2,\"DeepestReached\":9}");
            var splitBack = DungeonState.FromFiles(("dungeon.json", () => System.Text.Encoding.UTF8.GetString(splitFiles["dungeon.json"])),
                splitFiles.Where(kv => kv.Key != "dungeon.json").Select(kv => (kv.Key, (Func<string>)(() => System.Text.Encoding.UTF8.GetString(kv.Value)))).ToList(), log.Add);
            Check("...which reads back to the same rooms, not as the single file", $"{AllRooms(splitBack) == AllRooms(expect)} {splitBack.FromSingleFile}", "True False");
            string asWorld = Folder("as-world");
            single.Save(asWorld);
            Check("...and saved into a 0.2 world: binary level files, the same rooms", $"{Names(asWorld)} {AllRooms(DungeonState.Load(asWorld)) == AllRooms(expect)}",
                  "world/dungeon/01.bin world/dungeon/02.bin world/dungeon/03.bin world/dungeon/04.bin world/dungeon/06.bin world/dungeon/09.bin world/world.bin True");

            // ---- the save journal says why each file was written ----
            string journaled = Folder("journaled");
            Copy(trip, journaled);
            try
            {
                SaveJournal.Open(journaled, "MORDOR_SAVES", "test");
                var js = DungeonState.Load(journaled);
                var jr = js.LoadRoom(1, 3); jr.Foes[0].Hits++;
                js.StoreRoom(1, 3, jr);
                using (SaveJournal.Because("autosave")) js.Save(journaled);
            }
            finally { SaveJournal.Detach(); }
            var lines = File.ReadAllLines(new SaveFolder(journaled).JournalFile);
            Check("journal: a room change, its level's file with the save's reason, in logs/",
                  lines.Count(l => l.Contains("WRITE \"world/dungeon/01.bin\"") && l.Contains("; autosave; via DungeonState.") && l.Contains("from SelfCheckProbe.DungeonFilesChecks")), 1);

            // ---- Backup and Restore carry the level files; none is taken for a damaged character ----
            string saves = Folder("saves");
            Copy(trip, saves);
            new Character { Name = "Hob", Stats = new[] { 10, 11, 12, 13, 14, 15 }, Guilds = { new GuildMembership { Guild = "Nomad", Level = 1 } } }
                .Save(new SaveFolder(saves).CharacterFile("Hob"));
            string backup = Folder("backup");
            Backups.Backup(saves, backup);
            Check("Backup: the level files and world.bin copied", Names(backup), Names(saves));
            string restored = Folder("restored");
            Backups.Restore(backup, restored);
            Check("Restore: the same rooms back", AllRooms(DungeonState.Load(restored)) == AllRooms(made), true);
            Check("a level file is not a character", $"{SaveRecovery.MayBeCharacter(new SaveFolder(saves).DungeonLevelFile(1))} {Backups.IsCharacterFile(new SaveFolder(saves).DungeonLevelFile(1))}",
                  "False False");
            SaveRecovery.TakeNotices();
            log.Clear();
            var listed = Roster.Saved(saves);
            Check("the menu's list: the character, no damaged file said, nothing put back",
                  $"{string.Join(",", listed.Select(c => c.Ch.Name))} {SaveRecovery.TakeNotices().Count} {log.Count(l => l.Contains("dungeon"))} {Directory.Exists(new SaveFolder(saves).DamagedDir)}",
                  "Hob 0 0 False");
        }
        finally
        {
            DungeonState.BeforeWrite = null;
            SafeFile.Log = oldSafeLog;
            try { Directory.Delete(scratch, true); } catch { }
        }
    }
}
