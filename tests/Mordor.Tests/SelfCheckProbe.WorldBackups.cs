using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using Mordor.Core;
using Mordor.Core.Storage;
using Mordor.Core.Storage.Log;

public static partial class SelfCheckProbe
{
    /// <summary>
    /// The world's backups and the compaction after them (Mordor.Core.Storage.WorldBackups;
    /// docs/design/SAVES-0.2.md 8 and 4.9): a backup's files, manifest and hashes; damaged zips caught;
    /// an identical world not packed twice; the 24-hour rule on an injected clock; keep 10 dailies and 10
    /// of each event kind; a restore round trip with its event backup first and extra files removed;
    /// the daily sequence with a crash injected after each step, losing no record; the 1 MB cap; a log
    /// the game holds compacted through the game's own object. Only scratch folders, with character logs
    /// the checks write themselves.
    /// </summary>
    private static void WorldBackupsChecks()
    {
        Console.WriteLine("\nthe world's backups: daily and event zips, verify, restore, prune, compaction (Storage/WorldBackups, SAVES-0.2.md 8)");
        string scratch = Path.Combine(Path.GetTempPath(), "OpenDejenol-backups-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(scratch);
        try
        {
            string template = Path.Combine(scratch, "template");
            MakeBackupWorld(template);
            BackupManifestChecks(scratch, template);
            BackupVerifyChecks(scratch, template);
            BackupScheduleChecks(scratch, template);
            BackupPruneChecks(scratch, template);
            BackupRestoreChecks(scratch, template);
            BackupCrashChecks(scratch, template);
            BackupCapChecks(scratch, template);
            BackupLoadedLogChecks(scratch, template);
            BackupGameCapChecks(scratch);
        }
        finally
        {
            WorldBackups.FaultAfter = null;
            WorldBackups.LoadedLog = CharacterFiles.OpenLogOf;   // the game's own, as it starts
            try { Directory.Delete(scratch, true); } catch { }
        }
    }

    /// <summary>A crash stood in for by the fault seam.</summary>
    private sealed class SimulatedCrash : Exception
    {
        public SimulatedCrash(string step) : base("a crash after " + step) { }
    }

    /// <summary>12:04:00 on 2026-11-28, local time, as the game's clock gives it.</summary>
    private static readonly DateTime BackupT0 = new(2026, 11, 28, 12, 4, 0, DateTimeKind.Local);

    private const string BackupIdA = "bk0000000aaa", BackupIdB = "bk0000000bbb", BackupIdBad = "bk00000000ba";

    /// <summary>
    /// A small 0.2 world: two character logs of several records, one 0.1-shaped character file,
    /// world files, a mod's file, a game data copy - and the files a backup leaves out: settings,
    /// logs, recovery, a .prev, a .tmp, the lock, exports.
    /// </summary>
    private static void MakeBackupWorld(string dir)
    {
        var f = new SaveFolder(dir);
        Directory.CreateDirectory(f.CharactersDir);
        File.WriteAllText(f.FormatFile, "{\"Format\":2,\"WrittenBy\":\"0.2.0\"}");
        var a = FixtureCharacterJson("Elowen");
        var log = CharacterLog.Create(Path.Combine(f.CharactersDir, BackupIdA + CharacterLog.Extension), BackupIdA, a, "created", null, LogOptions());
        for (int i = 1; i <= 6; i++) { a["GoldOnHand"] = 100 * i; a["X"] = i; log.Append(a, "autosave"); }
        var b = FixtureCharacterJson("Dara");
        log = CharacterLog.Create(Path.Combine(f.CharactersDir, BackupIdB + CharacterLog.Extension), BackupIdB, b, "created", null, LogOptions());
        for (int i = 1; i <= 4; i++) { b["Kills"] = i; log.Append(b, "fight won"); }
        File.WriteAllText(Path.Combine(f.CharactersDir, "Old Timer.json"), "{\"Name\":\"Old Timer  \",\"Id\":\"bk000000old0\"}");
        Directory.CreateDirectory(f.AutomapDir);
        File.WriteAllBytes(f.RosterFile, new byte[] { 1, 2, 3, 4 });
        File.WriteAllBytes(f.AutomapLevelFile(1), Encoding.ASCII.GetBytes("level one"));
        File.WriteAllBytes(f.GuildLogBackupFile, new byte[] { 9 });
        File.WriteAllBytes(f.RosterFile + SaveFolder.PreviousSuffix, new byte[] { 1, 2, 3 });
        File.WriteAllBytes(f.StoreFile + SafeFile.TempSuffix, new byte[] { 7 });
        Directory.CreateDirectory(f.ModDataDirectory("Kaizen"));
        File.WriteAllText(Path.Combine(f.ModDataDirectory("Kaizen"), "kaizen.json"), "{\"Version\":2}");
        // a game data copy an earlier version left: no longer the world's (the copies went, 2026-11-29)
        Directory.CreateDirectory(Path.Combine(dir, "gamedata", "my edits"));
        File.WriteAllText(Path.Combine(dir, "gamedata", "my edits", "set.json"), "{}");
        Directory.CreateDirectory(f.ConfigDir); File.WriteAllText(f.SettingsFile, "[Port]\n");
        Directory.CreateDirectory(f.LogsDir); File.WriteAllText(f.CrashLogFile, "x");
        Directory.CreateDirectory(f.DamagedDir); File.WriteAllText(Path.Combine(f.DamagedDir, "old.bin"), "x");
        Directory.CreateDirectory(f.ExportsDir); File.WriteAllText(f.GuildLogTextFile, "x");
        File.WriteAllText(f.LockFile, "x");
    }

    private static string CopyWorld(string template, string to)
    {
        foreach (string d in Directory.GetDirectories(template, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(template, d)));
        Directory.CreateDirectory(to);
        foreach (string file in Directory.GetFiles(template, "*", SearchOption.AllDirectories))
            File.Copy(file, Path.Combine(to, Path.GetRelativePath(template, file)));
        return to;
    }

    private static string LogPath(string dir, string id) => Path.Combine(new SaveFolder(dir).CharactersDir, id + CharacterLog.Extension);

    /// <summary>Every record of a log's bytes, as "seq hash"; none when it does not replay.</summary>
    private static List<string> RecordsOf(byte[] bytes, string id)
    {
        var got = new List<string>();
        var r = LogReader.Read(bytes, id, (e, _) => got.Add(e.Seq + " " + e.Hash));
        return r.Ok ? got : new List<string>();
    }

    private static Dictionary<string, byte[]> ZipContents(string zipPath)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        var d = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var e in zip.Entries)
        {
            using var s = e.Open();
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            d[e.FullName] = ms.ToArray();
        }
        return d;
    }

    /// <summary>A zip made of <paramref name="contents"/> as they are, for the damaged cases.</summary>
    private static byte[] ZipOf(Dictionary<string, byte[]> contents)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, bytes) in contents)
            {
                using var s = zip.CreateEntry(name).Open();
                s.Write(bytes);
            }
        return ms.ToArray();
    }

    // ------------------------------------------------------------------ the backup itself

    private static void BackupManifestChecks(string scratch, string template)
    {
        string dir = CopyWorld(template, Path.Combine(scratch, "manifest"));
        var f = new SaveFolder(dir);
        Check("backups: the world's files, the machine's left out",
              string.Join(" ", WorldBackups.WorldFiles(dir)),
              $"characters/Old Timer.json characters/{BackupIdA}.jsonl characters/{BackupIdB}.jsonl mods/Kaizen/kaizen.json "
              + "saves-format.json world/automap/01.bin world/guildlog-before-clean.bin world/roster.bin");
        var before = WorldBackups.WorldFiles(dir).ToDictionary(r => r, r => File.ReadAllBytes(f.Relative(r)));
        var logA = CharacterLog.Open(LogPath(dir, BackupIdA)).Log!;
        var logB = CharacterLog.Open(LogPath(dir, BackupIdB)).Log!;

        WorldBackups.WrittenBy = "0.2.0-test";
        var r = WorldBackups.TakeDaily(dir, BackupT0);
        WorldBackups.WrittenBy = null;
        Check("backups: a daily taken", r.Outcome, WorldBackups.DailyOutcome.Taken);
        Check("backups: its name, local time", r.Backup?.Name, "daily-20261128-120400.zip");
        Check("backups: in backups/", Path.GetFileName(Path.GetDirectoryName(r.Backup!.Path)), "backups");
        var zip = ZipContents(r.Backup.Path);
        Check("backups: the zip holds the world and its manifest, '/' between the parts",
              string.Join(" ", zip.Keys.OrderBy(k => k, StringComparer.Ordinal)),
              string.Join(" ", before.Keys.Append("manifest.json").OrderBy(k => k, StringComparer.Ordinal)));
        Check("backups: every file in it as it was", before.All(kv => zip[kv.Key].AsSpan().SequenceEqual(kv.Value)), true);
        var m = WorldBackups.ReadManifest(r.Backup.Path)!;
        Check("backups: manifest kind, time, version", $"{m.Format} {m.Kind} {m.Taken} {m.WrittenBy}", "1 daily 2026-11-28T12:04:00 0.2.0-test");
        Check("backups: manifest sizes and SHA-256",
              m.Files.All(x => before[x.Path].Length == x.Bytes && WorldBackups.Sha256Of(before[x.Path]) == x.Sha256) && m.Files.Count == before.Count, true);
        Check("backups: SHA-256 is lower-case hex of 64", m.Files.All(x => x.Sha256.Length == 64 && x.Sha256.All(c => char.IsAsciiDigit(c) || c is >= 'a' and <= 'f')), true);
        Check("backups: the world hash, over the files", m.WorldHash, WorldBackups.WorldHashOf(m.Files));
        Check("backups: the world hash, by hand",
              m.WorldHash,
              WorldBackups.Sha256Of(Encoding.UTF8.GetBytes(string.Concat(before.Keys.OrderBy(k => k, StringComparer.Ordinal)
                  .Select(k => k + "\n" + WorldBackups.Sha256Of(before[k]) + "\n")))));
        Check("backups: the characters, ids and names (a 0.1-style .json in characters/ is kept as a file, but is no character)",
              string.Join(" | ", m.Characters.Select(c => $"{c.Id} {c.Name} {c.File}")),
              $"{BackupIdA} Elowen characters/{BackupIdA}.jsonl | {BackupIdB} Dara characters/{BackupIdB}.jsonl");
        Check("backups: a log's last seq and hash in the manifest",
              string.Join(" ", m.Characters.Select(c => $"{c.Seq}:{c.Hash}")), $"{logA.Seq}:{logA.Hash} {logB.Seq}:{logB.Hash}");
        Check("backups: it verifies", WorldBackups.Verify(r.Backup.Path) ?? "sound", "sound");
        Check("backups: no .tmp left", Directory.GetFiles(f.BackupsDir, "*.tmp").Length, 0);
        Check("backups: dated when taken", File.GetLastWriteTime(r.Backup.Path), BackupT0);
        Check("backups: both logs compacted after it", string.Join(" ", r.Compacted), $"{BackupIdA} {BackupIdB}");
        foreach (var (id, was) in new[] { (BackupIdA, logA), (BackupIdB, logB) })
        {
            var back = CharacterLog.Open(LogPath(dir, id));
            var e = back.Read!.Entries;
            Check($"backups: {id} one line, the history naming the backup", $"{e.Count} {e[0].Cause} {e[0].History} {e[0].By}", "1 compacted daily-20261128-120400.zip 0.2.0-test");
            Check($"backups: {id} the same character, seq and hash", $"{back.Log!.Seq} {back.Log.Hash} {back.Log.State.DeepEquals(was.State)}", $"{was.Seq} {was.Hash} True");
            Check($"backups: {id} compacted at the backup's time", e[0].Time.ToString("yyyy-MM-dd HH:mm:ss"), BackupT0.ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss"));
        }
        Check("backups: the other world files untouched",
              before.Where(kv => !kv.Key.EndsWith(".jsonl")).All(kv => File.ReadAllBytes(f.Relative(kv.Key)).AsSpan().SequenceEqual(kv.Value)), true);

        Check("backups: IsWorldPath",
              string.Join(" ", new[] { "saves-format.json", "characters/a.jsonl", "world/automap/01.bin", "gamedata/x/set.json", "mods/K/k.json",
                                       "config/settings.ini", "../x", "world/../x", "/world/x", "world\\x", "world/", "world", "C:/x", "manifest.json" }
                  .Select(p => WorldBackups.IsWorldPath(p) ? "y" : "n")),
              "y y y n y n n n n n n n n n");
        Check("backups: names parsed",
              string.Join(" | ", new[] { "daily-20261128-120400.zip", "before-delete-20261128-120400.zip", "before-icloud-restore-20261128-120400.zip",
                                         "daily-20261128-1204.zip", "before--20261128-120400.zip", "before-Delete-20261128-120400.zip", "saves-20261128-120400.zip", "daily-20261128-120400.zip.tmp" }
                  .Select(n => WorldBackups.ParseName(n) is var (k, t) ? $"{k} {t:yyyyMMddHHmmss}" : "-")),
              "daily 20261128120400 | before-delete 20261128120400 | before-icloud-restore 20261128120400 | - | - | - | - | -");
        Check("backups: an empty world is not backed up", WorldBackups.TakeDaily(Path.Combine(scratch, "nothing"), BackupT0).Outcome, WorldBackups.DailyOutcome.Empty);
        string onlyMarker = Path.Combine(scratch, "marker");
        Directory.CreateDirectory(onlyMarker);
        File.WriteAllText(Path.Combine(onlyMarker, SaveFolder.FormatName), "{\"Format\":2}");
        Check("backups: nor one with only the marker", WorldBackups.TakeEvent(onlyMarker, WorldBackups.Events.Delete, BackupT0)?.Name ?? "none", "none");
        Check("backups: an event kind must be plain", Tried(() => WorldBackups.TakeEvent(dir, "Bad Kind", BackupT0)), "threw ArgumentException");

        // a corrupted log is kept as it is, named damaged, and never compacted
        string bad = CopyWorld(template, Path.Combine(scratch, "corrupt"));
        string badPath = LogPath(bad, BackupIdBad);
        File.Copy(LogPath(bad, BackupIdA), badPath);
        var lines = File.ReadAllText(badPath).Split('\n');
        lines[0] = lines[0].Replace(BackupIdA, BackupIdBad);
        lines[2] = lines[2].Replace("\"hash\":\"", "\"hash\":\"0");
        lines[2] = lines[2].Remove(lines[2].IndexOf("\"hash\":\"") + 8 + 16, 1);
        File.WriteAllText(badPath, string.Join('\n', lines));
        byte[] badBytes = File.ReadAllBytes(badPath);
        var rb = WorldBackups.TakeDaily(bad, BackupT0);
        var mb = WorldBackups.ReadManifest(rb.Backup!.Path)!;
        var cb = mb.Characters.Single(c => c.Id == BackupIdBad);
        Check("backups: a corrupted log is backed up, said damaged", $"{cb.Seq?.ToString() ?? "-"} {cb.Hash ?? "-"} {cb.Damaged != null}", "- - True");
        Check("backups: ... the backup still verifies", WorldBackups.Verify(rb.Backup.Path) ?? "sound", "sound");
        Check("backups: ... and the log is left byte for byte", File.ReadAllBytes(badPath).AsSpan().SequenceEqual(badBytes), true);
        Check("backups: ... the good logs compacted", string.Join(" ", rb.Compacted), $"{BackupIdA} {BackupIdB}");
    }

    private static void BackupVerifyChecks(string scratch, string template)
    {
        string dir = CopyWorld(template, Path.Combine(scratch, "verify"));
        var ev = WorldBackups.TakeEvent(dir, WorldBackups.Events.Edit, BackupT0)!;
        var good = ZipContents(ev.Path);
        string Damaged(Func<Dictionary<string, byte[]>, Dictionary<string, byte[]>> change)
        {
            var copy = good.ToDictionary(kv => kv.Key, kv => (byte[])kv.Value.Clone(), StringComparer.Ordinal);
            return WorldBackups.Verify(ZipOf(change(copy)), out _) ?? "sound";
        }
        BackupManifest Man(Dictionary<string, byte[]> d) => BackupManifest.Parse(d["manifest.json"]);
        Check("backups verify: the zip as written", Damaged(d => d), "sound");
        Check("backups verify: a byte changed in a file",
              Damaged(d => { d["world/roster.bin"][0] ^= 1; return d; }).Contains("not the file its manifest names"), true);
        Check("backups verify: a file missing", Damaged(d => { d.Remove("world/roster.bin"); return d; }).Contains("missing"), true);
        Check("backups verify: a file the manifest does not name", Damaged(d => { d["world/extra.bin"] = new byte[] { 1 }; return d; }).Contains("does not name"), true);
        Check("backups verify: a path outside the world", Damaged(d => { d["config/settings.ini"] = new byte[] { 1 }; return d; }).Contains("not a world file"), true);
        Check("backups verify: no manifest", Damaged(d => { d.Remove("manifest.json"); return d; }), "it has no manifest");
        Check("backups verify: a manifest that is not JSON", Damaged(d => { d["manifest.json"] = new byte[] { (byte)'{' }; return d; }).StartsWith("its manifest does not read"), true);
        Check("backups verify: the world hash changed",
              Damaged(d => { var m = Man(d); m.WorldHash = new string('0', 64); d["manifest.json"] = m.ToBytes(); return d; }), "its world hash is not its files' (damaged)");
        Check("backups verify: a log that does not replay to the manifest's hash",
              Damaged(d => { var m = Man(d); int k = m.Characters.FindIndex(x => x.Id == BackupIdA); m.Characters[k] = m.Characters[k] with { Hash = "0123456789abcdef" }; d["manifest.json"] = m.ToBytes(); return d; }).Contains("replays to"), true);
        Check("backups verify: a log damaged with its manifest made to match",
              Damaged(d =>
              {
                  string p = $"characters/{BackupIdA}.jsonl";
                  var text = Encoding.UTF8.GetString(d[p]).Split('\n');
                  text[1] = text[1].Replace("\"hash\":\"", "\"hash\":\"f").Remove(text[1].IndexOf("\"hash\":\"") + 8 + 16, 1);
                  d[p] = Encoding.UTF8.GetBytes(string.Join('\n', text));
                  var m = Man(d);
                  int i = m.Files.FindIndex(x => x.Path == p);
                  m.Files[i] = m.Files[i] with { Bytes = d[p].Length, Sha256 = WorldBackups.Sha256Of(d[p]) };
                  m.WorldHash = WorldBackups.WorldHashOf(m.Files);
                  d["manifest.json"] = m.ToBytes();
                  return d;
              }).Contains("does not replay"), true);
        Check("backups verify: a newer manifest format", Damaged(d => { var m = Man(d); m.Format = 2; d["manifest.json"] = m.ToBytes(); return d; }), "its manifest is format 2, not 1");
        byte[] raw = File.ReadAllBytes(ev.Path);
        Check("backups verify: a zip cut short", (WorldBackups.Verify(raw[..(raw.Length / 2)], out _) ?? "sound") != "sound", true);
        var flipped = (byte[])raw.Clone();
        for (int i = 40; i < 60; i++) flipped[i] ^= 0x5a;
        Check("backups verify: bytes of the zip itself changed", (WorldBackups.Verify(flipped, out _) ?? "sound") != "sound", true);
        Check("backups verify: no file there", WorldBackups.Verify(Path.Combine(dir, "none.zip"))?.StartsWith("it does not read"), true);
        Check("backups verify: an event backup leaves the logs as they were",
              CharacterLog.Open(LogPath(dir, BackupIdA)).Log!.LineCount, 7);
    }

    // ------------------------------------------------------------------ when

    private static void BackupScheduleChecks(string scratch, string template)
    {
        string dir = CopyWorld(template, Path.Combine(scratch, "schedule"));
        Check("backups when: due with none", WorldBackups.DailyDue(dir, BackupT0), true);
        var r1 = WorldBackups.AtStart(dir, BackupT0);
        Check("backups when: at the start, taken", r1.Outcome, WorldBackups.DailyOutcome.Taken);
        Check("backups when: a save point an hour on, not due", WorldBackups.AtSavePoint(dir, BackupT0.AddHours(1)).Outcome, WorldBackups.DailyOutcome.NotDue);
        Check("backups when: 24 hours on exactly, not due", WorldBackups.DailyDue(dir, BackupT0.AddHours(24)), false);
        Check("backups when: a second past 24 hours, due", WorldBackups.DailyDue(dir, BackupT0.AddHours(24).AddSeconds(1)), true);
        // the logs were compacted after the first, so the world differs from it: a second is taken
        var t1 = BackupT0.AddHours(25);
        var r2 = WorldBackups.AtSavePoint(dir, t1);
        Check("backups when: the compacted world, a new daily", $"{r2.Outcome} {r2.Backup?.Name} {r2.Compacted.Count}", "Taken daily-20261129-130400.zip 0");
        // nothing changed since: not packed again, its time refreshed
        var t2 = t1.AddHours(30);
        var r3 = WorldBackups.AtSavePoint(dir, t2);
        Check("backups when: the same world, not packed again", $"{r3.Outcome} {r3.Backup?.Name}", "Refreshed daily-20261129-130400.zip");
        Check("backups when: ... no new zip", WorldBackups.Dailies(dir).Count, 2);
        Check("backups when: ... its time refreshed", WorldBackups.Dailies(dir)[0].Checked, t2);
        Check("backups when: ... so the next is a day from then", $"{WorldBackups.DailyDue(dir, t2.AddHours(23))} {WorldBackups.DailyDue(dir, t2.AddHours(25))}", "False True");
        // a change: a new one
        var log = CharacterLog.Open(LogPath(dir, BackupIdB)).Log!;
        var c = log.StateNode(); c["Kills"] = 99; log.Append(c, "fight won");
        var t3 = t2.AddHours(25);
        var r4 = WorldBackups.AtSavePoint(dir, t3);
        Check("backups when: a changed world, a new daily, the changed log compacted", $"{r4.Outcome} {string.Join(" ", r4.Compacted)}", $"Taken {BackupIdB}");
        // a damaged newest with the same world is not refreshed: a sound one is taken
        File.WriteAllBytes(WorldBackups.Dailies(dir)[0].Path, new byte[] { 1, 2, 3 });
        var r5 = WorldBackups.TakeDaily(dir, t3.AddHours(1));
        Check("backups when: the newest damaged, a new one taken though the world is the same", r5.Outcome, WorldBackups.DailyOutcome.Taken);
    }

    private static void BackupPruneChecks(string scratch, string template)
    {
        string dir = CopyWorld(template, Path.Combine(scratch, "prune"));
        string b = WorldBackups.DirOf(dir);
        Directory.CreateDirectory(b);
        for (int i = 0; i < 15; i++) File.WriteAllText(Path.Combine(b, $"daily-{BackupT0.AddDays(-i):yyyyMMdd-HHmmss}.zip"), "x");
        for (int i = 0; i < 12; i++) File.WriteAllText(Path.Combine(b, $"before-delete-{BackupT0.AddMinutes(-i):yyyyMMdd-HHmmss}.zip"), "x");
        for (int i = 0; i < 12; i++) File.WriteAllText(Path.Combine(b, $"before-restore-{BackupT0.AddMinutes(-i):yyyyMMdd-HHmmss}.zip"), "x");
        for (int i = 0; i < 3; i++) File.WriteAllText(Path.Combine(b, $"before-edit-{BackupT0.AddMinutes(-i):yyyyMMdd-HHmmss}.zip"), "x");
        File.WriteAllText(Path.Combine(b, "notes.txt"), "mine");
        Directory.CreateDirectory(Path.Combine(b, "before-import-20261025-120000"));
        File.WriteAllText(Path.Combine(b, "before-import-20261025-120000", "x.json"), "{}");
        var gone = WorldBackups.Prune(dir);
        var left = WorldBackups.List(dir);
        Check("backups keep: 5 + 2 + 2 removed", gone.Count, 9);
        Check("backups keep: the 10 newest dailies", string.Join(",", left.Where(x => x.IsDaily).Select(x => x.Taken).Select(t => (BackupT0 - t).Days)),
              string.Join(",", Enumerable.Range(0, 10)));
        Check("backups keep: 10 of each event kind, apart",
              string.Join(" ", left.Where(x => !x.IsDaily).GroupBy(x => x.Kind).OrderBy(g => g.Key).Select(g => $"{g.Key}:{g.Count()}:{g.Min(x => x.Taken):HHmm}")),
              "before-delete:10:1155 before-edit:3:1202 before-restore:10:1155");
        Check("backups keep: other files in backups/ left alone",
              File.Exists(Path.Combine(b, "notes.txt")) && File.Exists(Path.Combine(b, "before-import-20261025-120000", "x.json")), true);

        // a real daily on top: the oldest goes, the event backups stay
        var r = WorldBackups.TakeDaily(dir, BackupT0.AddDays(1));
        Check("backups keep: an 11th daily prunes the oldest", $"{r.Pruned.Count} {Path.GetFileName(r.Pruned.Single())}", $"1 daily-{BackupT0.AddDays(-9):yyyyMMdd-HHmmss}.zip");
        Check("backups keep: ... and no event backup", WorldBackups.List(dir).Count(x => !x.IsDaily), 23);

        // event backups: their own names, a second one in the same second a second later
        var e1 = WorldBackups.TakeEvent(dir, WorldBackups.Events.Delete, BackupT0.AddDays(2))!;
        var e2 = WorldBackups.TakeEvent(dir, WorldBackups.Events.Delete, BackupT0.AddDays(2))!;
        Check("backups keep: event names", $"{e1.Name} {e2.Name}", "before-delete-20261130-120400.zip before-delete-20261130-120401.zip");
        Check("backups keep: ... still 10 of that kind, 10 dailies", $"{WorldBackups.List(dir).Count(x => x.Kind == "before-delete")} {WorldBackups.Dailies(dir).Count}", "10 10");
        File.WriteAllText(Path.Combine(b, "daily-20261201-000000.zip.tmp"), "half");
        Check("backups keep: a crash's .tmp removed at the start", WorldBackups.CleanTemps(dir).Count, 1);
    }

    // ------------------------------------------------------------------ restore

    private static void BackupRestoreChecks(string scratch, string template)
    {
        string dir = CopyWorld(template, Path.Combine(scratch, "restore"));
        var f = new SaveFolder(dir);
        var d1 = WorldBackups.TakeEvent(dir, WorldBackups.Events.Edit, BackupT0)!;
        var inZip = ZipContents(d1.Path);
        inZip.Remove("manifest.json");

        // the world moves on: a record, a new level, a new character, a mod's file gone
        var log = CharacterLog.Open(LogPath(dir, BackupIdA)).Log!;
        var c = log.StateNode(); c["GoldOnHand"] = 5; log.Append(c, "autosave");
        File.WriteAllBytes(f.AutomapLevelFile(2), new byte[] { 2 });
        File.Copy(LogPath(dir, BackupIdB), Path.Combine(f.CharactersDir, "bk0000000ccc.jsonl"));
        File.Delete(Path.Combine(f.ModDataDirectory("Kaizen"), "kaizen.json"));
        var settings = File.ReadAllBytes(f.SettingsFile);
        var nowWorld = WorldBackups.WorldFiles(dir);

        // a damaged backup changes nothing
        string broken = Path.Combine(WorldBackups.DirOf(dir), "daily-20261127-000000.zip");
        File.WriteAllBytes(broken, File.ReadAllBytes(d1.Path)[..200]);
        Check("backups restore: a damaged backup refused", Tried(() => WorldBackups.Restore(dir, broken, BackupT0.AddHours(1))), "threw InvalidDataException");
        Check("backups restore: ... nothing changed, no event backup",
              $"{WorldBackups.List(dir).Count(x => x.Kind == "before-restore")} {string.Join(" ", WorldBackups.WorldFiles(dir)) == string.Join(" ", nowWorld)}", "0 True");
        File.Delete(broken);

        // a crash after the event backup, and after the first file: nothing removed yet
        string crashDir = CopyWorld(dir, Path.Combine(scratch, "restore-crash"));
        string crashZip = Path.Combine(WorldBackups.DirOf(crashDir), d1.Name);
        WorldBackups.FaultAfter = s => { if (s.StartsWith("restored ")) throw new SimulatedCrash(s); };
        Check("backups restore: a crash part way", Tried(() => WorldBackups.Restore(crashDir, crashZip, BackupT0.AddHours(1))), "threw SimulatedCrash");
        WorldBackups.FaultAfter = null;
        Check("backups restore: ... the event backup was taken first", WorldBackups.List(crashDir).Count(x => x.Kind == "before-restore"), 1);
        Check("backups restore: ... no file removed before every file was written", File.Exists(new SaveFolder(crashDir).AutomapLevelFile(2)), true);

        var res = WorldBackups.Restore(dir, d1.Path, BackupT0.AddHours(1));
        Check("backups restore: an event backup first", res.Before?.Name, "before-restore-20261128-130400.zip");
        var bm = WorldBackups.ReadManifest(res.Before!.Path)!;
        Check("backups restore: ... of the world as it was before", bm.Files.Any(x => x.Path == "world/automap/02.bin") && bm.Files.All(x => x.Path != "mods/Kaizen/kaizen.json"), true);
        Check("backups restore: the world is the backup's, file for file",
              string.Join(" ", WorldBackups.WorldFiles(dir)), string.Join(" ", inZip.Keys.OrderBy(k => k, StringComparer.Ordinal)));
        Check("backups restore: ... byte for byte", inZip.All(kv => File.ReadAllBytes(f.Relative(kv.Key)).AsSpan().SequenceEqual(kv.Value)), true);
        Check("backups restore: files the backup lacks removed", string.Join(" ", res.Removed), "characters/bk0000000ccc.jsonl world/automap/02.bin");
        Check("backups restore: the log loads again, at its seq", $"{CharacterLog.Open(LogPath(dir, BackupIdA)).Status} {CharacterLog.Open(LogPath(dir, BackupIdA)).Log!.Seq}", "Loaded 6");
        Check("backups restore: this machine's files untouched", File.ReadAllBytes(f.SettingsFile).AsSpan().SequenceEqual(settings) && File.Exists(f.LockFile) && File.Exists(f.CrashLogFile), true);
        Check("backups restore: the backup restored stays", File.Exists(d1.Path), true);
        // and back again from the event backup: the world before the restore
        WorldBackups.Restore(dir, res.Before.Path, BackupT0.AddHours(2));
        Check("backups restore: undone from its event backup", File.Exists(f.AutomapLevelFile(2)) && CharacterLog.Open(LogPath(dir, BackupIdA)).Log!.Seq == 7, true);
    }

    // ------------------------------------------------------------------ the sequence, crashed

    private static void BackupCrashChecks(string scratch, string template)
    {
        string[] steps = { "zip written", "zip verified", "renamed", "compacted " + BackupIdA, "compacted " + BackupIdB, "pruned" };
        var t = BackupT0;
        foreach (string step in steps)
        {
            string dir = CopyWorld(template, Path.Combine(scratch, "crash-" + step.Replace(' ', '-')));
            var records = new Dictionary<string, List<string>>
            {
                [BackupIdA] = RecordsOf(File.ReadAllBytes(LogPath(dir, BackupIdA)), BackupIdA),
                [BackupIdB] = RecordsOf(File.ReadAllBytes(LogPath(dir, BackupIdB)), BackupIdB),
            };
            WorldBackups.FaultAfter = s => { if (s == step) throw new SimulatedCrash(s); };
            string crashed;
            try { WorldBackups.TakeDaily(dir, t); crashed = "no crash"; }
            catch (SimulatedCrash) { crashed = "crashed"; }
            finally { WorldBackups.FaultAfter = null; }
            Check($"backups crash after {step}: it crashed there", crashed, "crashed");
            Check($"backups crash after {step}: no record lost", RecordsKept(dir, records), "every record kept");
            bool renamed = Array.IndexOf(steps, step) >= 2;
            Check($"backups crash after {step}: a backup only once renamed", WorldBackups.Dailies(dir).Count, renamed ? 1 : 0);
            int compactedLogs = new[] { BackupIdA, BackupIdB }.Count(id => CharacterLog.Open(LogPath(dir, id)).Log!.LineCount == 1);
            Check($"backups crash after {step}: logs compacted by then", compactedLogs, Math.Max(0, Array.IndexOf(steps, step) - 2) switch { 0 => 0, 1 => 1, _ => 2 });

            // the next start: the .tmp gone; a backup when none was made, else the compaction done against it
            var next = WorldBackups.AtStart(dir, t.AddHours(25));
            Check($"backups crash after {step}: next start leaves no .tmp", Directory.GetFiles(WorldBackups.DirOf(dir), "*.tmp").Length, 0);
            Check($"backups crash after {step}: ... every log compacted", new[] { BackupIdA, BackupIdB }.All(id => CharacterLog.Open(LogPath(dir, id)).Log!.LineCount == 1), true);
            Check($"backups crash after {step}: ... and still no record lost", RecordsKept(dir, records), "every record kept");
            Check($"backups crash after {step}: ... the next start", next.Outcome,
                  step == "renamed" ? WorldBackups.DailyOutcome.Refreshed : WorldBackups.DailyOutcome.Taken);
        }
    }

    /// <summary>
    /// Whether every record of <paramref name="records"/> is in its log on disk or in the log of a
    /// backup that verifies; and every compacted log's history names a backup that verifies and holds
    /// the log up to that line's seq and hash.
    /// </summary>
    private static string RecordsKept(string dir, Dictionary<string, List<string>> records)
    {
        var sound = WorldBackups.List(dir).Where(b => WorldBackups.Verify(b.Path) == null).ToList();
        foreach (var (id, list) in records)
        {
            string rel = $"characters/{id}.jsonl";
            var have = new HashSet<string>(RecordsOf(File.ReadAllBytes(LogPath(dir, id)), id));
            var inBackups = new Dictionary<string, HashSet<string>>();
            foreach (var b in sound)
                if (ZipContents(b.Path).TryGetValue(rel, out var bytes)) inBackups[b.Name] = new HashSet<string>(RecordsOf(bytes, id));
            foreach (string r in list)
                if (!have.Contains(r) && !inBackups.Values.Any(s => s.Contains(r))) return $"{id} record {r} lost";
            var first = LogReader.Read(File.ReadAllBytes(LogPath(dir, id)), id).Entries[0];
            if (first.History is { } h && (!inBackups.TryGetValue(h, out var held) || !held.Contains(first.Seq + " " + first.Hash)))
                return $"{id} history names {h}, which does not hold it";
        }
        return "every record kept";
    }

    // ------------------------------------------------------------------ the cap

    private static void BackupCapChecks(string scratch, string template)
    {
        string dir = CopyWorld(template, Path.Combine(scratch, "cap"));
        var first = WorldBackups.AtStart(dir, BackupT0);
        Check("backups cap: a daily first", first.Outcome, WorldBackups.DailyOutcome.Taken);
        // a log driven past 5 MB: a padding member of about 100 KB changed at every save
        var log = CharacterLog.Open(LogPath(dir, BackupIdA)).Log!;
        var c = log.StateNode();
        var r = new Random(5);
        var pad = new char[100_000];
        while (log.Length <= WorldBackups.LogCapBytes)
        {
            for (int i = 0; i < pad.Length; i++) pad[i] = (char)('a' + r.Next(26));
            c["Pad"] = new string(pad);
            log.Append(c, "autosave");
        }
        long big = log.Length;
        Check("backups cap: the log is past the cap", WorldBackups.OverCap(dir).Count, 1);
        Check("backups cap: a small log after an append asks nothing", WorldBackups.AfterAppend(dir, 1000, BackupT0.AddHours(2)).Outcome, WorldBackups.DailyOutcome.NotDue);
        Check("backups cap: within the hour of a daily, not yet", WorldBackups.AfterAppend(dir, big, BackupT0.AddMinutes(30)).Outcome, WorldBackups.DailyOutcome.NotDue);
        var r2 = WorldBackups.AfterAppend(dir, big, BackupT0.AddHours(2));
        Check("backups cap: past the cap, a daily out of schedule", $"{r2.Outcome} {r2.Backup?.Name}", "Taken daily-20261128-140400.zip");
        Check("backups cap: ... then the log compacted", string.Join(" ", r2.Compacted), BackupIdA);
        var back = CharacterLog.Open(LogPath(dir, BackupIdA));
        Check("backups cap: ... one line, under the cap, the history naming that backup",
              $"{back.Log!.LineCount} {back.Log.Length < WorldBackups.LogCapBytes} {back.Read!.Entries[0].History} {back.Log.Hash == log.Hash}", "1 True daily-20261128-140400.zip True");
        var inBackup = RecordsOf(ZipContents(r2.Backup!.Path)[$"characters/{BackupIdA}.jsonl"], BackupIdA);
        Check("backups cap: ... its records all in the backup", $"{inBackup.Count} {inBackup[^1]}", $"{log.LineCount} {log.Seq} {log.Hash}");
        Check("backups cap: nothing past it now", WorldBackups.AtSavePoint(dir, BackupT0.AddHours(4)).Outcome, WorldBackups.DailyOutcome.NotDue);
    }

    // ------------------------------------------------------------------ a log the game holds

    private static void BackupLoadedLogChecks(string scratch, string template)
    {
        string dir = CopyWorld(template, Path.Combine(scratch, "loaded"));
        string path = LogPath(dir, BackupIdA);
        var held = CharacterLog.Open(path).Log!;
        WorldBackups.LoadedLog = p => string.Equals(Path.GetFullPath(p), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase) ? held : null;
        try
        {
            var r = WorldBackups.TakeDaily(dir, BackupT0);
            Check("backups loaded: the game's log compacted through its own object", $"{string.Join(" ", r.Compacted)} {held.LineCount} {held.Length == new FileInfo(path).Length}",
                  $"{BackupIdA} {BackupIdB} 1 True");
            var c = held.StateNode(); c["GoldOnHand"] = 77;
            Check("backups loaded: ... so the game's next save appends", held.Append(c, "autosave"), AppendOutcome.Written);
            Check("backups loaded: ... and the log reads", CharacterLog.Open(path).Log!.Seq, held.Seq);
            // a game's log that has moved on since the backup is not compacted against it
            var stale = CharacterLog.Open(path).Log!;
            var s = stale.StateNode(); s["GoldOnHand"] = 78; stale.Append(s, "autosave");
            Check("backups loaded: ... a log changed since the backup is left", WorldBackups.CompactLogs(dir, "daily-x.zip", WorldBackups.ReadManifest(r.Backup!.Path)!, BackupT0).NotCompacted.Count(n => n.StartsWith(BackupIdA)), 1);
        }
        finally { WorldBackups.LoadedLog = CharacterFiles.OpenLogOf; }
    }

    // ------------------------------------------------------------------ the cap, from the game's own save

    /// <summary>
    /// The game's save (CharacterFiles.Save) checks the cap after each append (4.9): a log past it has a
    /// daily backup taken out of schedule and is compacted through the game's own log, which the next
    /// save appends to. The cap is lowered for the check; the game's is 5 MB.
    /// </summary>
    private static void BackupGameCapChecks(string scratch)
    {
        string dir = Path.Combine(scratch, "game-cap");
        Directory.CreateDirectory(dir);
        CharacterFiles.ForgetAll();
        long capWas = WorldBackups.LogCapBytes;
        WorldBackups.LogCapBytes = 6000;
        try
        {
            var c = new Character { Name = "Capper", Id = "bk00000capr1", Guilds = { new GuildMembership { Guild = GuildData.StartingGuild, Level = 1 } } };
            c.Save(dir, SaveCause.Created);
            string path = new SaveFolder(dir).CharacterFile(c.Id!);
            int saves = 0;
            while (new FileInfo(path).Length <= WorldBackups.LogCapBytes && saves < 500 && WorldBackups.Dailies(dir).Count == 0)
            {
                c.Kills++;
                c.Save(dir, SaveCause.FightWon);
                saves++;
            }
            var dailies = WorldBackups.Dailies(dir);
            var read = LogReader.Read(File.ReadAllBytes(path), c.Id);
            Check("backups cap, the game's save: past the cap, a daily taken at once and the log compacted against it",
                  $"{dailies.Count} {read.Entries.Count} {read.Entries[0].Cause} {read.Entries[0].History == dailies.FirstOrDefault()?.Name} {new FileInfo(path).Length < WorldBackups.LogCapBytes}",
                  $"1 1 {SaveCause.Compacted} True True");
            var inZip = RecordsOf(ZipContents(dailies[0].Path)[$"characters/{c.Id}.jsonl"], c.Id!);
            Check("backups cap, the game's save: ... the daily holding every record, the last the one compacted", $"{inZip.Count} {inZip[^1].StartsWith(read.Seq + " ")}", $"{saves + 1} True");
            c.Kills++;
            c.Save(dir, SaveCause.FightWon);
            var after = LogReader.Read(File.ReadAllBytes(path), c.Id);
            Check("backups cap, the game's save: ... and the game's next save appends to the compacted log", $"{after.Ok} {after.Entries.Count} {after.Seq} {after.Entries[^1].Cause}", $"True 2 {read.Seq + 1} {SaveCause.FightWon}");
        }
        finally
        {
            WorldBackups.LogCapBytes = capWas;
            CharacterFiles.ForgetAll();
        }
    }
}
