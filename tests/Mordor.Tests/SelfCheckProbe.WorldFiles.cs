using Mordor.Core;
using Mordor.Core.Storage;

public static partial class SelfCheckProbe
{
    /// <summary>
    /// The 0.2 world on disk (the saves redesign, step 6a; docs/design/SAVES-0.2.md 5.1, 5.3, 10.2, 7.1):
    /// every kind of world file written by the game's own savers as a binary container; each one,
    /// damaged in turn, set aside in recovery/damaged with a time stamp (its .prev beside it), the
    /// player told, and never written over for the rest of the run - however the game goes on to
    /// change and save it - and begun afresh at the next start; a file held by something else, or
    /// written by a newer version, left where it is and not written; the roster, the parties and the
    /// guildmasters by the characters' ids (the bridge until step 6b gives a character file its id);
    /// world.lock taken, refused, found stale and let go; and a 0.1 folder told and left alone, every
    /// write into it refused. Only scratch folders.
    /// </summary>
    private static void WorldFilesChecks(string dir)
    {
        Console.WriteLine("\nthe world's files: damaged ones set aside and never written over, the world by id, the lock, a 0.1 folder left alone");
        string scratch = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "mordor-worldfiles-" + Guid.NewGuid().ToString("N")[..8])).FullName;
        var oldSafeLog = SafeFile.Log;
        var oldRecoveryLog = SaveRecovery.Log;
        var runningWas = WorldLock.IsRunning;
        var log = new List<string>();
        SafeFile.Log = log.Add;
        SaveRecovery.Log = log.Add;
        try
        {
            Mdata1.LoadFrom(dir); RaceData.LoadFrom(dir); GuildData.LoadFrom(dir);
            var monsters = MdrLoader.LoadMonsters(Path.Combine(dir, "MDATA5.MDR"));
            var items = MdrLoader.LoadItems(Path.Combine(dir, "MDATA3.MDR"));
            string Folder(string name) => Directory.CreateDirectory(Path.Combine(scratch, name)).FullName;
            void CopyTree(string from, string to)
            {
                foreach (string file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
                {
                    string t = Path.Combine(to, Path.GetRelativePath(from, file));
                    Directory.CreateDirectory(Path.GetDirectoryName(t)!);
                    File.Copy(file, t, overwrite: true);
                }
            }
            Character Make(string name, string? id = null) => new()
            {
                Name = name, Id = id, Race = RaceData.All[0].Name, Stats = new[] { 10, 11, 12, 13, 14, 15 },
                Guilds = { new GuildMembership { Guild = GuildData.All[0].Name, Level = 1 } },
            };
            SaveRecovery.TakeNotices();
            WorldFiles.Forget();
            WorldIds.ForgetAll();

            // ---- a world of every kind, written by the game's own savers ----
            string good = Folder("good");
            var f = new SaveFolder(good);
            var map = new SharedMap();
            map.Merge(1, new[] { (1, 1), (2, 1), (3, 1) }, 30);
            map.Record(1, 2, 1, 30, 4);
            map.Note(2, 5, 5, 30, 9);
            map.Save(good);
            var room = new RoomRecord { TreasureClass = 2, Gold = 12.5m };
            room.Foes[0].Ref = 3; room.Foes[0].GroupCount = 2; room.Foes[0].Stamp = 3600.25;
            var dungeon = new DungeonState { DeepestReached = 3 };
            dungeon.StoreRoom(1, 5, room);
            dungeon.Tally[2] = 7;
            dungeon.Save(good);
            var lib = new Librarian.Store();
            lib.EditMonster(3).Location = "1,2,3";
            lib.Save(good);
            HallRecords.Fresh().Save(good);
            StoreStock.Load(good, items);            // a new game's shelves, written
            Confinement.Load(good, monsters);        // a new game's pens, written
            Guildmasters.LoadSeeded(good);           // the seeded masters, written, and the guild log
            var hob = Make("Hob", WorldIds.New(good));
            hob.Save(f.CharacterFile("Hob"));
            Roster.Added(good, "Hob", Array.Empty<string>());
            var ann = Make("Ann", WorldIds.New(good));
            ann.Save(f.CharacterFile("Ann"));
            Roster.Added(good, "Ann", new[] { "Hob" });
            new Party(hob, ann).SaveParty(good, remember: true);
            map.Merge(1, new[] { (4, 1) }, 30); map.Save(good);           // a second save: the first kept as .prev
            var kinds = new (string Rel, Action<string> Touch)[]
            {
                ("world/roster.bin", d => Roster.Added(d, "Newbie", Array.Empty<string>())),
                ("world/parties.bin", d => new Party(Character.Load(new SaveFolder(d).CharacterFile("Hob")), Character.Load(new SaveFolder(d).CharacterFile("Ann"))).SaveParty(d, true)),
                ("world/world.bin", d => { var s = DungeonState.Load(d); s.NoteDepth(9); s.Save(d); }),
                ("world/automap/01.bin", d => { var m = SharedMap.Load(d); m.Merge(1, new[] { (9, 9) }, 30); m.Save(d); }),
                ("world/dungeon/01.bin", d => { var s = DungeonState.Load(d); s.StoreRoom(1, 6, room); s.Save(d); }),
                ("world/library.bin", d => { var s = Librarian.Store.Load(d, monsters); s.EditMonster(4).Location = "4,4,4"; s.Save(d); }),
                ("world/records.bin", d => { var h = HallRecords.Load(d); h.Records[(int)HallRecords.Kind.Wealthiest] = new HallRecords.Record { Value = 9, Holder = "New" }; h.Save(d); }),
                ("world/store.bin", d => { var s = StoreStock.Load(d, items); s.Shelf["1:2"] = 5; s.Save(d); }),
                ("world/confinement.bin", d => { var p = Confinement.Load(d, monsters); p.Pens["1:2"] = 3; p.Save(d); }),
                ("world/guildmasters.bin", d => { var g = Guildmasters.LoadSeeded(d); g.Held[0] = new Guildmasters.Holder { Name = "New", Level = 99 }; g.Save(d); }),
                ("world/guildlog.bin", d => GuildLog.Append(d, 1, "\"New\" joined our guild.")),
            };
            Check("every kind of world file written by the game, each a binary container (\"ODJ\" 0x1A)",
                  string.Join(" ", kinds.Where(k => !File.Exists(f.Relative(k.Rel)) || !File.ReadAllBytes(f.Relative(k.Rel))[..4].SequenceEqual("ODJ\u001A"u8.ToArray())).Select(k => k.Rel)), "");
            Check("a world file written again keeps the one before as .prev", File.Exists(f.AutomapLevelFile(1) + ".prev"), true);
            Check("the marker is not written by the savers (the title stamps it); nothing at the top but the world's folders",
                  string.Join(" ", Directory.GetFileSystemEntries(good).Select(p => Path.GetFileName(p)).Order(StringComparer.Ordinal)), "characters world");

            // ---- each world file damaged in turn ----
            var missed = new List<string>();
            int n = 0;
            foreach (var (rel, touch) in kinds)
            {
                string c = Folder("damaged-" + n++);
                CopyTree(good, c);
                var cf = new SaveFolder(c);
                string path = cf.Relative(rel);
                byte[] torn = File.ReadAllBytes(path)[..^1];   // cut short by a crash: its length no longer the header's
                File.WriteAllBytes(path, torn);
                bool hadPrev = File.Exists(path + ".prev");
                WorldFiles.Forget();
                SaveRecovery.TakeNotices();
                log.Clear();
                int logBefore = rel == "world/guildmasters.bin" ? GuildLog.All(c).Count : 0;
                touch(c);                       // the game loads it, changes it and saves it
                touch(c);                       // and again, as the run goes on
                string stem = "world-" + rel["world/".Length..^".bin".Length].Replace('/', '-') + "-";
                var aside = Directory.Exists(cf.DamagedDir) ? Directory.GetFiles(cf.DamagedDir, stem + "*").Where(p => p.EndsWith(".bin")).ToArray() : Array.Empty<string>();
                var notices = SaveRecovery.TakeNotices();
                string got = $"{aside.Length} {aside.Length == 1 && File.ReadAllBytes(aside[0]).SequenceEqual(torn)} {(aside.Length == 1 && hadPrev ? File.Exists(aside[0] + ".prev") : true)} "
                           + $"{File.Exists(path)} {notices.Count(x => x.Contains(rel) && x.Contains("recovery/damaged"))} {log.Any(l => l.Contains("set aside"))}";
                if (got != "1 True True False 1 True") missed.Add($"{rel}: {got}");
                if (rel == "world/guildmasters.bin" && GuildLog.All(c).Count != logBefore) missed.Add($"{rel}: the masters seeded again over it, {GuildLog.All(c).Count - logBefore} log lines");
                WorldFiles.Forget();            // the next start: the file begun afresh
                touch(c);
                if (!File.Exists(path)) missed.Add($"{rel}: not begun afresh at the next start");
                if (aside.Length == 1 && !File.Exists(aside[0])) missed.Add($"{rel}: the damaged copy lost");
            }
            Check("each world file cut short: set aside to recovery/damaged/world-<name>-<time>.bin whole (its .prev beside it), the player and crash.log told, "
                  + "and not written again however the run goes on to change and save it; the next start begins it afresh", string.Join(" | ", missed), "");

            // ---- held by something else: left alone, not written, not taken for damaged ----
            {
                string c = Folder("busy");
                CopyTree(good, c);
                var cf = new SaveFolder(c);
                byte[] was = File.ReadAllBytes(cf.RecordsFile);
                SaveRecovery.TakeNotices();
                HallRecords held;
                using (new FileStream(cf.RecordsFile, FileMode.Open, FileAccess.Read, FileShare.None)) held = HallRecords.Load(c);
                held.Records[(int)HallRecords.Kind.Wealthiest] = new HallRecords.Record { Value = 1, Holder = "Busy" };
                held.Save(c);
                Check("a world file in use when read: the Hall read is not saved, the file as it was, nothing set aside, no box",
                      $"{File.ReadAllBytes(cf.RecordsFile).SequenceEqual(was)} {Directory.Exists(cf.DamagedDir)} {SaveRecovery.TakeNotices().Count}", "True False 0");
                Check("... and once it is free, read and written as ever", HallRecords.Load(c).For(HallRecords.Kind.Wealthiest).Holder != "Busy", true);
            }

            // ---- written by a newer version: left where it is, read-only, said ----
            {
                string c = Folder("newer");
                CopyTree(good, c);
                var cf = new SaveFolder(c);
                byte[] newer = File.ReadAllBytes(cf.StoreFile);
                newer[6] = 99; newer[7] = 0;                    // the kind version, outside the checksum
                File.WriteAllBytes(cf.StoreFile, newer);
                WorldFiles.Forget();
                SaveRecovery.TakeNotices();
                var s = StoreStock.Load(c, items);
                s.Shelf["1:2"] = 5;
                s.Save(c);
                Check("a world file of a newer version: left where it is, not written, not set aside, the player told",
                      $"{File.ReadAllBytes(cf.StoreFile).SequenceEqual(newer)} {Directory.Exists(cf.DamagedDir)} {SaveRecovery.TakeNotices().Count(x => x.Contains("newer version"))}", "True False 1");
            }

            // ---- the title reads every world file once, so damage is said before play ----
            {
                string c = Folder("checkall");
                CopyTree(good, c);
                var cf = new SaveFolder(c);
                File.WriteAllBytes(cf.DungeonLevelFile(1), new byte[] { 1, 2, 3 });
                File.WriteAllBytes(cf.GuildLogFile, File.ReadAllBytes(cf.GuildLogFile).Select((b, i) => i == 30 ? (byte)(b ^ 0x40) : b).ToArray());
                WorldFiles.Forget();
                SaveRecovery.TakeNotices();
                WorldFiles.CheckAll(c);
                Check("CheckAll: the damaged level and the flipped guild log set aside, each said; the rest left where they are",
                      $"{SaveRecovery.TakeNotices().Count} {File.Exists(cf.DungeonLevelFile(1))} {File.Exists(cf.GuildLogFile)} {Directory.GetFiles(cf.DamagedDir).Count(p => p.EndsWith(".bin"))} {File.Exists(cf.StoreFile)} {File.Exists(cf.AutomapLevelFile(1))}",
                      "2 False False 2 True True");
            }
            WorldFiles.Forget();

            // ---- the world by id (the bridge until step 6b) ----
            {
                var slots = Mordor.Core.Storage.Binary.RosterCodec.Decode(File.ReadAllBytes(f.RosterFile));
                var parties = Mordor.Core.Storage.Binary.PartiesCodec.Decode(File.ReadAllBytes(f.PartiesFile));
                Check("the roster holds the characters' ids in the order made; the party the leader's and its member's",
                      $"{slots.SequenceEqual(new string?[] { hob.Id, ann.Id })} {parties.Count} {parties.TryGetValue(hob.Id!, out var m) && m.SequenceEqual(new[] { ann.Id! })}", "True 1 True");
                Check("each character file carries its id", $"{Character.ReadRaw(f.CharacterFile("Hob")).Id == hob.Id} {Character.ReadRaw(f.CharacterFile("Ann")).Id == ann.Id}", "True True");
                Check("the roster read back as names, in that order", string.Join(",", Roster.Records(good)), "Hob,Ann");
                var said = new List<string>();
                var back = Party.LoadFor(Character.Load(f.CharacterFile("Hob")), good, said.Add);
                Check("the remembered party comes back with its leader, by id", string.Join(",", back.Members.Select(x => x.Name)), "Hob,Ann");
                // a character named after a seeded master is not that master: the seeded ones are nobody's
                var crash = Make("Crashland", WorldIds.New(good));
                var masters = Guildmasters.Load(good);
                Check("a character called Crashland is not the Nomads' (guild 0's) seeded master: guildmasters by id",
                      $"{masters.For(0).Name} {masters.For(0).Id == null} {masters.Describe(0, crash) == " You are the GuildMaster"}", $"{Guildmasters.Seeded[0].Name} True False");
                // a file put there by hand with no id: one given for the run, the same each time, written at its save
                File.WriteAllText(f.CharacterFile("Old"), System.Text.Json.JsonSerializer.Serialize(Make("Old")));
                string? first = Roster.Saved(good).FirstOrDefault(p => p.Ch.Name == "Old").Ch?.Id;
                string? second = Character.Load(f.CharacterFile("Old")).Id;
                Character.Load(f.CharacterFile("Old")).Save(f.CharacterFile("Old"));
                Check("a character file with no id: given one for the run, the same at every load, written at its next save",
                      $"{CharacterId.IsValid(first)} {first == second} {Character.ReadRaw(f.CharacterFile("Old")).Id == first}", "True True True");
                // the leader deleted: its record blanked, its party gone with it, and a new Hob is not the old one
                File.Delete(f.CharacterFile("Hob"));
                Roster.Removed(good, hob, new[] { "Hob", "Ann", "Old" });
                Party.Forget(good, hob);
                var slots2 = Mordor.Core.Storage.Binary.RosterCodec.Decode(File.ReadAllBytes(f.RosterFile));
                Check("a deleted character: its slot blank, kept (the original's record numbers), its remembered party gone",
                      $"{slots2[0] == null} {slots2[1] == ann.Id} {Mordor.Core.Storage.Binary.PartiesCodec.Decode(File.ReadAllBytes(f.PartiesFile)).ContainsKey(hob.Id!)}", "True True False");
                var newHob = Make("Hob", WorldIds.New(good));
                newHob.Save(f.CharacterFile("Hob"));
                Roster.Added(good, "Hob", new[] { "Ann", "Old" });
                said.Clear();
                Check("a new character of the deleted one's name: a new id, the blank slot, and none of the old one's party",
                      $"{newHob.Id != hob.Id} {Mordor.Core.Storage.Binary.RosterCodec.Decode(File.ReadAllBytes(f.RosterFile))[0] == newHob.Id} {Party.LoadFor(newHob, good, said.Add).Members.Count}",
                      "True True 1");
            }

            // ---- world.lock ----
            {
                string locked = Folder("lock");
                var lf = new SaveFolder(locked);
                var mine = WorldLock.Take(locked, out var other, out string? error);
                Check("the lock taken: world.lock with this process, this machine", $"{mine != null} {other == null} {error == null} {WorldLock.Read(locked)?.Pid == Environment.ProcessId} {WorldLock.Read(locked)?.Machine == Environment.MachineName}",
                      "True True True True True");
                var refreshedBefore = WorldLock.Read(locked)!.Refreshed;
                Thread.Sleep(20);
                mine!.Refresh();
                Check("... refreshed (every minute): a later time", WorldLock.Read(locked)!.Refreshed > refreshedBefore, true);
                mine.Dispose();
                Check("... and let go: the file gone", File.Exists(lf.LockFile), false);

                void Plant(int pid, string machine, TimeSpan ago) =>
                    File.WriteAllText(lf.LockFile, System.Text.Json.JsonSerializer.Serialize(new WorldLock.Holder(pid, machine, DateTime.UtcNow - ago, DateTime.UtcNow - ago)));
                WorldLock.IsRunning = (pid, _) => pid == 777;
                Plant(777, Environment.MachineName, TimeSpan.FromSeconds(30));
                string planted = File.ReadAllText(lf.LockFile);
                var second = WorldLock.Take(locked, out other, out _);
                Check("another game of this machine has it (its process running): refused, that game named, its lock untouched",
                      $"{second == null} {other?.Pid} {File.ReadAllText(lf.LockFile) == planted}", "True 777 True");
                Plant(778, Environment.MachineName, TimeSpan.FromSeconds(30));
                var stale = WorldLock.Take(locked, out other, out _);
                Check("a lock whose process is gone (a game killed): stale, taken over", $"{stale != null} {WorldLock.Read(locked)?.Pid == Environment.ProcessId}", "True True");
                stale?.Dispose();
                Plant(5, "ELSEWHERE", TimeSpan.FromMinutes(1));
                Check("a lock of another machine refreshed a minute ago: refused", WorldLock.Take(locked, out other, out _) == null && other?.Machine == "ELSEWHERE", true);
                Plant(5, "ELSEWHERE", TimeSpan.FromMinutes(10));
                var taken = WorldLock.Take(locked, out _, out _);
                Check("... and refreshed ten minutes ago: stale, taken over", taken != null, true);
                Plant(779, Environment.MachineName, TimeSpan.Zero);   // taken over from it meanwhile
                taken?.Dispose();
                Check("a lock another game took over is not removed when this one lets go", File.Exists(lf.LockFile), true);
                File.WriteAllText(lf.LockFile, "{ torn");
                var overTorn = WorldLock.Take(locked, out other, out _);
                Check("a lock that will not read (a write cut short) is no lock", overTorn != null && other == null, true);
                overTorn?.Dispose();
                WorldLock.IsRunning = runningWas;
            }

            // ---- what the title tells a folder to be ----
            {
                string Kind(Action<string> make)
                {
                    string c = Folder("kind-" + Guid.NewGuid().ToString("N")[..6]);
                    make(c);
                    return new SaveFolder(c).Detect().ToString();
                }
                Check("SaveFolder.Detect: nothing, a world with no marker yet, a player's own file: Fresh; a Format 2 marker: World; Format 3: TooNew",
                      string.Join(" ", Kind(_ => { }), Kind(c => CopyTree(good, c)), Kind(c => File.WriteAllText(Path.Combine(c, "notes.txt"), "mine")),
                                       Kind(c => File.WriteAllText(new SaveFolder(c).FormatFile, "{\"Format\":2}")), Kind(c => File.WriteAllText(new SaveFolder(c).FormatFile, "{\"Format\":3}"))),
                      "Fresh Fresh Fresh World TooNew");
                Check("... any file 0.1 itself wrote at the top, with no Format 2 marker: V01 (a character, roster.json, settings.ini, mods.log, MDATA9.MDR, last-good/, a Format 1 marker)",
                      string.Join(" ", Kind(c => File.WriteAllText(Path.Combine(c, "Bob.json"), "{\"Name\":\"Bob\"}")), Kind(c => File.WriteAllText(Path.Combine(c, "roster.json"), "[]")),
                                       Kind(c => File.WriteAllText(Path.Combine(c, "settings.ini"), "")), Kind(c => File.WriteAllText(Path.Combine(c, "mods.log"), "")),
                                       Kind(c => File.WriteAllBytes(Path.Combine(c, "MDATA9.MDR"), new byte[4])), Kind(c => Directory.CreateDirectory(Path.Combine(c, "last-good"))),
                                       Kind(c => File.WriteAllText(new SaveFolder(c).FormatFile, "{\"Format\":1}"))),
                      "V01 V01 V01 V01 V01 V01 V01");
                Check("... a .json that is no character (a player's own) is not 0.1's", Kind(c => File.WriteAllText(Path.Combine(c, "mine.json"), "{\"x\":1}")), "Fresh");
            }

            // ---- a 0.1 folder: the 0.1.8 fixture, left alone whatever is tried ----
            {
                string v01 = Folder("v01");
                Unpack(PortTree.At("tests", "fixtures", "saves-0.1.8.zip"), v01);
                string before = TreeState(v01);
                Check("the 0.1.8 fixture is told as 0.1's", new SaveFolder(v01).Detect(), SaveFolder.Kind.V01);
                SaveFormat.Stamp(v01, "0.2.test");
                Check("SaveFormat.Stamp does not mark a 0.1 folder as 0.2", TreeState(v01) == before, true);
                SafeFile.RefuseWritesUnder(v01);
                bool threw = false;
                try { SafeFile.WriteAllText(new SaveFolder(v01).RosterFile, "x"); } catch (UnauthorizedAccessException) { threw = true; }
                try
                {
                    SaveJournal.Open(v01, "MORDOR_SAVES", "test");
                    SaveJournal.Closed("test");
                }
                finally { SaveJournal.Detach(); }
                string? crash = PortFiles.Append(PortFiles.CrashLogPlaces(v01, Path.Combine(scratch, "peruser")), "a line\n");
                try { Make("Zed").Save(new SaveFolder(v01).CharacterFile("Zed")); } catch (UnauthorizedAccessException) { }
                Check("a folder refused: a save into it throws, the journal and the crash log go elsewhere or nowhere, and it is exactly as it was",
                      $"{threw} {crash != null && !crash.StartsWith(v01)} {TreeState(v01) == before}", "True True True");
                SafeFile.ClearRefused();
            }
        }
        finally
        {
            WorldLock.IsRunning = runningWas;
            SafeFile.ClearRefused();
            WorldFiles.Forget();
            SafeFile.Log = oldSafeLog;
            SaveRecovery.Log = oldRecoveryLog;
            try { Directory.Delete(scratch, true); } catch { }
        }
    }
}
