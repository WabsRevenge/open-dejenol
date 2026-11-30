using Mordor.Core.Storage.Log;

namespace Mordor.Core.Storage;

/// <summary>
/// The daily backups and the compaction that follows them (docs/design/SAVES-0.2.md 8 and 4.9).
///
/// <b>When.</b> At the start (<see cref="AtStart"/>) and at each save point - back in town, the game
/// ending: <c>ModHost.SavePointReached</c>'s moments (<see cref="AtSavePoint"/>) - one is taken when the
/// newest daily backup was last found current more than <see cref="DailyEvery"/> ago, so a game left
/// running for days still gets one. A world identical to the newest daily (the same world hash) is
/// not packed again: that backup's time is refreshed instead (its file's date, which
/// <see cref="BackupInfo.Checked"/> reads), so its name - which compacted logs may cite - never changes.
///
/// <b>The sequence</b> (<see cref="TakeDaily"/>), in this order, which is what makes it safe:
/// <list type="number">
/// <item>the world packed and written as <c>daily-&lt;stamp&gt;.zip.tmp</c>, flushed, read back and
/// checked against its manifest - sizes, SHA-256, world hash - and each character log in it replayed to
/// its last hash;</item>
/// <item>renamed to <c>daily-&lt;stamp&gt;.zip</c>: only now does the backup exist;</item>
/// <item>each character log compacted (<see cref="CharacterLog.Compact"/>: temp, flush, read back,
/// rename), its <c>history</c> naming this backup - but only a log whose bytes on disk are still exactly
/// the bytes in the zip, so no record is compacted away that the checked zip does not hold;</item>
/// <item>the daily backups beyond <see cref="KeepDaily"/> deleted.</item>
/// </list>
/// A crash before 2 leaves no backup and no compaction (the <c>.tmp</c> goes at the next start); between
/// 2 and 3, a backup and logs not yet compacted, which the next backup compacts; during 3, some logs
/// compacted and some not, each file whole. Nothing is lost that is not in a checked zip.
///
/// <b>The cap.</b> A character log past <see cref="LogCapBytes"/> runs the same sequence out of schedule
/// (<see cref="CheckCap"/>; <see cref="AfterAppend"/> after the game appends), at most once in
/// <see cref="CapCalm"/>, so a log that will not compact does not take a backup at every save.
/// </summary>
public static partial class WorldBackups
{
    /// <summary>How old the newest daily backup may get before the next start or save point takes another.</summary>
    public static readonly TimeSpan DailyEvery = TimeSpan.FromHours(24);

    /// <summary>A character log this long (1 MB) is compacted out of schedule, after a backup (4.9).</summary>
    public static long LogCapBytes { get; set; } = DefaultLogCapBytes;

    /// <summary>The cap of 4.9, 1 MB (the owner's call, 2026-11-29; it was about 5 MB); <see cref="LogCapBytes"/> is only ever lowered by a check.</summary>
    public const long DefaultLogCapBytes = 1L * 1024 * 1024;

    /// <summary>The least time between two backups the cap takes.</summary>
    public static readonly TimeSpan CapCalm = TimeSpan.FromHours(1);

    /// <summary>
    /// The game's hook: the <see cref="CharacterLog"/> the game holds open for a log file, or null when it
    /// holds none - step 6b's <see cref="CharacterFiles.OpenLogOf"/>. A loaded character is compacted through
    /// the game's own object, which then expects the file's new length (4.9); any other log is opened here.
    /// </summary>
    public static Func<string, CharacterLog?>? LoadedLog { get; set; } = CharacterFiles.OpenLogOf;

    public enum DailyOutcome
    {
        /// <summary>A new daily backup was written, and the logs compacted against it.</summary>
        Taken,
        /// <summary>The world is the newest daily's: its time refreshed, and the logs compacted against it.</summary>
        Refreshed,
        /// <summary>Not yet: the newest daily is recent enough and no log is past the cap.</summary>
        NotDue,
        /// <summary>Nothing to keep: the world holds nothing but the marker.</summary>
        Empty,
    }

    /// <summary>What a daily run came to: the backup taken or refreshed, the logs compacted (ids), those left as they were (id and why), the backups pruned.</summary>
    public sealed record DailyResult(DailyOutcome Outcome, BackupInfo? Backup, IReadOnlyList<string> Compacted,
                                     IReadOnlyList<string> NotCompacted, IReadOnlyList<string> Pruned)
    {
        public static readonly DailyResult NotDue = new(DailyOutcome.NotDue, null, Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>());
        public override string ToString() =>
            $"{Outcome}{(Backup != null ? " " + Backup.Name : "")}, compacted {Compacted.Count}"
            + (NotCompacted.Count > 0 ? ", not compacted: " + string.Join("; ", NotCompacted) : "")
            + (Pruned.Count > 0 ? $", pruned {Pruned.Count}" : "");
    }

    /// <summary>Whether a daily backup is due: none yet, or the newest last found current more than <see cref="DailyEvery"/> before <paramref name="now"/>.</summary>
    public static bool DailyDue(string savesDir, DateTime now) =>
        Dailies(savesDir).FirstOrDefault() is not { } newest || now - newest.Checked > DailyEvery;

    /// <summary>At the start: a crash's <c>.zip.tmp</c> removed, then as <see cref="AtSavePoint"/>.</summary>
    public static DailyResult AtStart(string savesDir, DateTime now)
    {
        CleanTemps(savesDir);
        return AtSavePoint(savesDir, now);
    }

    /// <summary>At a save point: the daily sequence when one is due (<see cref="DailyDue"/>), else the cap's check.</summary>
    public static DailyResult AtSavePoint(string savesDir, DateTime now) =>
        DailyDue(savesDir, now) ? TakeDaily(savesDir, now) : CheckCap(savesDir, now);

    /// <summary>After the game appends to a log that is now <paramref name="logLength"/> bytes: the cap's check when it is past <see cref="LogCapBytes"/>.</summary>
    public static DailyResult AfterAppend(string savesDir, long logLength, DateTime now) =>
        logLength > LogCapBytes ? CheckCap(savesDir, now) : DailyResult.NotDue;

    /// <summary>The character logs past <see cref="LogCapBytes"/>, full paths.</summary>
    public static List<string> OverCap(string savesDir)
    {
        var folder = new SaveFolder(savesDir);
        try
        {
            if (!Directory.Exists(folder.CharactersDir)) return new List<string>();
            return Directory.GetFiles(folder.CharactersDir, "*" + CharacterLog.Extension)
                .Where(f => CharacterLog.SizeOf(f) > LogCapBytes).OrderBy(f => f, StringComparer.Ordinal).ToList();
        }
        catch { return new List<string>(); }
    }

    /// <summary>
    /// The 1 MB cap (4.9): when a log is past it, the daily sequence out of schedule - unless a daily was
    /// taken or refreshed within <see cref="CapCalm"/>, which has already compacted what it could.
    /// </summary>
    public static DailyResult CheckCap(string savesDir, DateTime now)
    {
        if (OverCap(savesDir).Count == 0) return DailyResult.NotDue;
        if (Dailies(savesDir).FirstOrDefault() is { } newest && now - newest.Checked < CapCalm) return DailyResult.NotDue;
        return TakeDaily(savesDir, now);
    }

    /// <summary>
    /// The daily sequence now, due or not (the class's summary): a checked backup, then the logs
    /// compacted against it, then the dailies pruned. A world identical to the newest daily, when that
    /// one still checks, refreshes its time and compacts against it instead. Throws when the backup could
    /// not be made; then nothing was compacted.
    /// </summary>
    public static DailyResult TakeDaily(string savesDir, DateTime now)
    {
        var packed = Pack(savesDir, DailyKind, now);
        if (packed == null) return new DailyResult(DailyOutcome.Empty, null, Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>());

        if (Dailies(savesDir).FirstOrDefault() is { } newest
            && ReadManifest(newest.Path)?.WorldHash == packed.Manifest.WorldHash
            && VerifiedManifest(newest.Path) is { } held)
        {
            try { File.SetLastWriteTime(newest.Path, now); } catch { }
            var (c, n) = CompactLogs(savesDir, newest.Name, held, now);
            var p = Prune(savesDir);
            return new DailyResult(DailyOutcome.Refreshed, Info(newest.Path) ?? newest, c, n, p);
        }

        string path = FreeName(savesDir, DailyKind, now);
        WriteChecked(path, packed, now);                                       // 1 and 2
        var backup = Info(path)!;
        var (compacted, not) = CompactLogs(savesDir, backup.Name, packed.Manifest, now);   // 3
        var pruned = Prune(savesDir, path);                                    // 4
        Step("pruned");
        return new DailyResult(DailyOutcome.Taken, backup, compacted, not, pruned);
    }

    /// <summary>
    /// Each character log the backup <paramref name="backupName"/> holds and replayed, compacted with
    /// <c>history</c> naming it - when the file is still byte for byte the one in the backup (its SHA-256
    /// the manifest's) and replays to the manifest's <c>seq</c> and hash. A log the game holds
    /// (<see cref="LoadedLog"/>) is compacted through the game's object. One log's failure leaves it as it
    /// was and does not stop the others. The ids compacted, and those not, with why.
    /// </summary>
    public static (List<string> Compacted, List<string> NotCompacted) CompactLogs(string savesDir, string backupName, BackupManifest manifest, DateTime now)
    {
        var folder = new SaveFolder(savesDir);
        var compacted = new List<string>();
        var not = new List<string>();
        var files = manifest.Files.ToDictionary(f => f.Path, StringComparer.Ordinal);
        var options = new CharacterLogOptions { By = WrittenBy, Clock = () => now.Kind == DateTimeKind.Utc ? now : DateTime.SpecifyKind(now, DateTimeKind.Local).ToUniversalTime() };
        foreach (var c in manifest.Characters)
        {
            if (c.Hash == null || !c.File.EndsWith(CharacterLog.Extension, StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                string path = folder.Relative(c.File);
                if (!files.TryGetValue(c.File, out var packed)) { not.Add($"{c.Id}: not among the backup's files"); continue; }
                if (!File.Exists(path)) { not.Add($"{c.Id}: gone since the backup"); continue; }
                if (Sha256Of(SafeFile.ReadAllBytes(path)) != packed.Sha256) { not.Add($"{c.Id}: changed since the backup"); continue; }
                var log = LoadedLog?.Invoke(path);
                if (log == null)
                {
                    var open = CharacterLog.Open(path, options);
                    if (open.Log == null) { not.Add($"{c.Id}: {open.Status} {open.Corruption}"); continue; }
                    log = open.Log;
                }
                if (log.Seq != c.Seq || log.Hash != c.Hash || log.Length != packed.Bytes) { not.Add($"{c.Id}: not the log the backup holds"); continue; }
                switch (log.Compact(backupName))
                {
                    case CompactOutcome.Compacted: compacted.Add(c.Id); break;
                    case CompactOutcome.Refused: not.Add($"{c.Id}: {log.RefusedBecause}"); break;
                }
            }
            catch (Exception e) { not.Add($"{c.Id}: {e.GetType().Name}: {e.Message}"); }
            Step("compacted " + c.Id);
        }
        return (compacted, not);
    }
}
