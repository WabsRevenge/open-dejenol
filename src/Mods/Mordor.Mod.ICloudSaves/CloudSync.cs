using System.Globalization;
using System.Text.Json;

namespace Mordor.Mod.ICloudSaves;

/// <summary>
/// One file of the world as read for a snapshot: its path relative to the saves folder ('/' between the
/// parts, <c>characters/k7m2q9x4h1za.jsonl</c>), the bytes read once, and the hash of those same bytes.
/// </summary>
public sealed record LocalFile(string Name, byte[] Data, string Sha256, DateTime WrittenUtc);

/// <summary>The world in the saves folder now: every synced file, and the world's hash (<see cref="Snapshot.WorldHash"/>).</summary>
public sealed record LocalWorld(IReadOnlyList<LocalFile> Files, string WorldHash)
{
    public bool HasWorld => Files.Count > 0;
    /// <summary>The newest write among the files, for "this Mac's saves last changed ..." (local time is the caller's).</summary>
    public DateTime? LastWrittenUtc => Files.Count == 0 ? null : Files.Max(f => f.WrittenUtc);
    public IEnumerable<SnapshotFile> Listed => Files.Select(f => new SnapshotFile(f.Name, f.Data.LongLength, f.Sha256));
}

/// <summary>Whether a snapshot in iCloud Drive can be read here.</summary>
public enum EntryState
{
    /// <summary>On this Mac, and its manifest reads.</summary>
    Ready,
    /// <summary>Only a placeholder is here (a <c>.name.icloud</c> stub, or a dataless file): its contents are still in iCloud.</summary>
    NotDownloaded,
    /// <summary>Here but not a readable snapshot (damaged, cut short, or a format this version does not know).</summary>
    Unreadable,
    /// <summary>
    /// On this Mac and readable, but made by OpenDejenol 0.1 (snapshot format 1: the 0.1 saves folder's
    /// files): restored only by converting it to a 0.2 world first (<see cref="CloudSync.ConvertFromV01"/>),
    /// offered as "from 0.1: convert and restore".
    /// </summary>
    FromV01,
}

/// <summary>
/// A snapshot in iCloud Drive. <see cref="FileName"/> is its real name even for a placeholder, so a
/// snapshot is the same entry whether or not it is downloaded at the moment. For one not downloaded
/// the time and device come from the name alone; <see cref="WorldHash"/> is known only when Ready.
/// </summary>
public sealed record CloudEntry(string FileName, string Path, EntryState State, DateTime CreatedUtc, string Device,
                                string? WorldHash, string? Problem, string? ParentWorldHash = null);

/// <summary>Where the saves stand against iCloud (<see cref="CloudSync.Status"/>).</summary>
public enum SyncKind
{
    /// <summary>No world here and none in iCloud: nothing to do.</summary>
    Empty,
    /// <summary>Nothing has changed on either side since the last sync (or both hold the same world).</summary>
    InSync,
    /// <summary>This Mac's saves changed and iCloud's did not: an upload is due.</summary>
    LocalNewer,
    /// <summary>iCloud has a world from another Mac (or an earlier install) and this Mac's did not change: a restore can be offered.</summary>
    CloudNewer,
    /// <summary>As <see cref="CloudNewer"/>, but that snapshot is not downloaded to this Mac yet: nothing can be restored now.</summary>
    CloudNotDownloaded,
    /// <summary>Both changed since the last sync. Nothing is chosen for the player: both are kept, and they are asked.</summary>
    Conflict,
}

/// <summary>A reading of where things stand: the kind, the world here, what is in iCloud, and the snapshot that differs (<see cref="Candidate"/>), if any.</summary>
public sealed record SyncStatus(SyncKind Kind, LocalWorld Local, IReadOnlyList<CloudEntry> Cloud, CloudEntry? Candidate, SyncState? State)
{
    /// <summary>
    /// A snapshot this Mac has not accounted for and cannot read (damaged, or a newer format from a
    /// newer version of the mod on another Mac): the save-point upload holds back, since it may be
    /// another Mac's newer world; only the player's own Upload now goes past it.
    /// </summary>
    public bool UnreadableNews => Cloud.Any(e => e.State == EntryState.Unreadable && !(State?.Seen.Contains(e.FileName, StringComparer.OrdinalIgnoreCase) ?? false));

    /// <summary>The newest snapshot in iCloud that can be read here (one from 0.1 included: it is converted as it is restored).</summary>
    public CloudEntry? NewestReady => Cloud.Where(e => CloudSync.Restorable(e.State)).OrderByDescending(e => e.CreatedUtc).FirstOrDefault();
}

/// <summary>
/// What an upload or a restore did: whether it happened, a line for the player, and (for a restore) the
/// backup made first. <see cref="CanRetry"/>: a restore that did not happen but might another time
/// (the snapshot not downloaded yet, the backup or the writing failed); false for one that never will
/// (the snapshot gone from iCloud Drive, unreadable, or failing its check).
/// </summary>
public sealed record SyncResult(bool Done, string Message, string? Snapshot = null, string? BackupDir = null, bool CanRetry = false);

/// <summary>
/// This Mac's record of the last sync, <c>icloudsaves.json</c> in the mod's machine-only folder
/// (<see cref="Mordor.Modding.IModContext.LocalDirectory"/>, <c>config/mods/ICloudSaves/</c>), outside the
/// world and so never synced or restored: it is about this Mac.
/// </summary>
public sealed class SyncState
{
    /// <summary>The snapshot last uploaded from here or restored here.</summary>
    public string? Snapshot { get; set; }
    /// <summary>The world's hash here just after that sync: anything else now means this Mac's saves changed.</summary>
    public string? WorldHash { get; set; }
    public DateTime? SyncedUtc { get; set; }
    /// <summary>The Mac that made <see cref="Snapshot"/>.</summary>
    public string? SyncedDevice { get; set; }
    /// <summary>"Uploaded", "Restored" or "Matched" (iCloud already held this world).</summary>
    public string? LastAction { get; set; }
    /// <summary>
    /// Every snapshot this Mac has accounted for - its own uploads, and every other one that was there
    /// at a sync. A snapshot not in it is news from another Mac. Names are not dropped when a snapshot
    /// vanishes for a while (iCloud evicting it to a placeholder keeps its name), nor when this Mac
    /// prunes one of its own; only past <see cref="CloudSync.SeenTrimAt"/> names, and only names found
    /// missing from iCloud Drive at two trims running.
    /// </summary>
    public List<string> Seen { get; set; } = new();
    /// <summary>
    /// The snapshots this Mac uploaded itself, by file name. Pruning deletes only these: a manifest's
    /// device name proves nothing (two Macs may share a name, and anyone who can write to the iCloud
    /// Drive can write any name), so it is never trusted to say what is this Mac's to delete.
    /// </summary>
    public List<string> Own { get; set; } = new();
    /// <summary>
    /// Set to the backup folder just before a restore starts writing, cleared when it has finished or
    /// been put back. Still set at a start means the program stopped part-way through a restore: the
    /// saves may be half one world and half the other, so nothing is uploaded until the player says.
    /// </summary>
    public string? RestoreInProgress { get; set; }
    /// <summary>A restore the player asked for during a game, done (after asking again) at the next start's main menu.</summary>
    public string? PendingRestore { get; set; }
    /// <summary>
    /// Set when the player kept the saves as they were after an interrupted restore
    /// (<see cref="CloudSync.SettleInterrupted"/>): they may be part one world and part another, and
    /// the record still holds the world from before, so the next save point would see them as this
    /// Mac's newer world and upload them. Nothing goes up on its own until the player's own Upload
    /// now, which clears it, as does a restore that finishes.
    /// </summary>
    public bool UploadsHeld { get; set; }
    /// <summary>The names in <see cref="Seen"/> found missing from iCloud Drive at the last trim; dropped if still missing at the next.</summary>
    public List<string> SeenMissing { get; set; } = new();
}

/// <summary>
/// The sync itself, with no UI and no knowledge of the game's windows: read the world here, list the
/// snapshots in iCloud Drive, say where things stand, upload a snapshot, restore one. Every path is
/// given, so the checks run it on temporary folders.
///
/// The design is Phase M3's (docs/MOBILE_AND_CLOUD.md, "The hard part: two devices, one world"): the
/// world is one, so the unit of sync is the whole world, never a file - nothing is merged. The world is
/// the 0.2 saves folder's (docs/design/SAVES-0.2.md 3 and 9.3): <c>saves-format.json</c> and everything
/// under <c>characters/</c>, <c>world/</c>, <c>mods/</c> and <c>gamedata/</c>. Every upload is a new,
/// separately named snapshot (versioned; a Mac keeps its last <see cref="KeepPerDevice"/> and never
/// deletes another Mac's), written under a name iCloud does not sync and renamed into place when whole,
/// so a half-written one is never seen as complete. This Mac's <c>config/</c> (settings.ini, this
/// record), <c>logs/</c>, <c>recovery/</c>, <c>backups/</c> and <c>0.1-files/</c> are its own and never
/// go up or come down.
///
/// Safety rules, which every path here keeps:
/// <list type="bullet">
/// <item>Nothing here is ever deleted or overwritten without a timestamped copy of the whole world
///   first (<see cref="Backup"/>), each file of the copy checked against the original.</item>
/// <item>A snapshot is read whole and proven against its manifest's hashes (<see cref="Snapshot.Verify"/>)
///   before the backup is made, and the bytes proven are the bytes written.</item>
/// <item>A placeholder, a dataless file or an unreadable snapshot is never restored from.</item>
/// <item>When both sides changed since the last sync, no side wins on its own (<see cref="SyncKind.Conflict"/>);
///   the automatic upload holds back and the player chooses.</item>
/// <item>A restore that fails part-way puts the backup back.</item>
/// </list>
/// </summary>
public sealed class CloudSync
{
    /// <summary>This Mac's record of the last sync (<see cref="SyncState"/>), in the mod's machine-only folder.</summary>
    public const string StateFileName = "icloudsaves.json";
    /// <summary>The mod's id, which names its folders (<c>config/mods/ICloudSaves/</c>).</summary>
    public const string ModId = "ICloudSaves";
    /// <summary>The folder of snapshots inside the mod's iCloud Drive folder.</summary>
    public const string SnapshotsFolder = "Snapshots";
    /// <summary>How many of its own recent snapshots a Mac always keeps.</summary>
    public const int KeepPerDevice = 10;
    /// <summary>Beyond <see cref="KeepPerDevice"/>, how many prior UTC days keep one snapshot per day.</summary>
    public const int KeepDailyDays = 7;
    /// <summary>How long <see cref="SyncState.Seen"/> grows before the names of snapshots no longer there are dropped.</summary>
    public const int SeenTrimAt = 500;
    /// <summary>The suffix iCloud Drive does not sync: a snapshot is written under it, then renamed.</summary>
    public const string NoSync = ".nosync";

    private readonly Func<DateTime> _utcNow;

    /// <param name="savesDir">The game's saves folder, the root of the 0.2 layout (<see cref="Mordor.Modding.MainMenuContext.SavesDirectory"/>).</param>
    /// <param name="cloudDir">The mod's folder in iCloud Drive (<see cref="ICloudDrive.Locate"/>), or a test's.</param>
    /// <param name="device">This Mac's name.</param>
    /// <param name="utcNow">The clock (the checks give their own).</param>
    /// <param name="isDataless">Whether a file's contents are still in iCloud (<see cref="ICloudDrive.IsDataless"/>; the checks give their own).</param>
    /// <param name="stateDir">Where this Mac's record is kept (<see cref="Mordor.Modding.IModContext.LocalDirectory"/>); by default the saves folder's <c>config/mods/ICloudSaves/</c>.</param>
    public CloudSync(string savesDir, string cloudDir, string device, Func<DateTime>? utcNow = null, Func<string, bool>? isDataless = null,
                     string? stateDir = null)
    {
        SavesDir = savesDir; CloudDir = cloudDir; Device = device;
        StateDir = stateDir ?? new Mordor.Core.SaveFolder(savesDir).ModLocalDirectory(ModId);
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
        _isDataless = isDataless ?? ICloudDrive.IsDataless;
    }

    private readonly Func<string, bool> _isDataless;

    public string SavesDir { get; }
    /// <summary>The saves folder's paths (<see cref="Mordor.Core.SaveFolder"/>): the world files this syncs are found and written through it.</summary>
    private Mordor.Core.SaveFolder World => new(SavesDir);
    public string CloudDir { get; }
    public string Device { get; }
    public string SnapshotsDir => Path.Combine(CloudDir, SnapshotsFolder);
    /// <summary>This Mac's own folder for the record (<see cref="Mordor.Modding.IModContext.LocalDirectory"/>).</summary>
    public string StateDir { get; }
    public string StatePath => Path.Combine(StateDir, StateFileName);

    /// <summary>
    /// A 0.1 snapshot's files, proven whole (<see cref="VerifiedSnapshot"/> of format 1, by 0.1 file name),
    /// converted into the 0.2 world's files by path (<c>characters/...</c>, <c>world/...</c>,
    /// <c>saves-format.json</c>), which a restore then writes the usual safe way (docs/design/SAVES-0.2.md
    /// 9.3): <see cref="ConvertWithGame"/>, the game's own converter. Null - only a check sets it so - and
    /// a 0.1 snapshot's restore says it cannot be converted, changing nothing.
    /// </summary>
    public static Func<VerifiedSnapshot, IReadOnlyDictionary<string, byte[]>>? ConvertFromV01 { get; set; } = ConvertWithGame;

    /// <summary>
    /// The game's converter from 0.1 (Mordor.Core.Storage.Converter, the saves redesign's step 7) run on a
    /// 0.1 snapshot: its files put in a scratch folder of their own, converted into a second one exactly
    /// as the Save Tool converts into an empty folder - every character given an id and a one-line log,
    /// the world's files binary, the result read back and compared before it is done; a name the rules
    /// refuse stays its 0.1 file in characters/, for the Save Tool's Upgrade, as at the title - and the 0.2 world's files
    /// (those a backup holds) answered by path. The scratch folders are removed after. Throws when the
    /// conversion does not finish; the restore then changes nothing.
    /// </summary>
    public static IReadOnlyDictionary<string, byte[]> ConvertWithGame(VerifiedSnapshot snapshot)
    {
        string scratch = Path.Combine(Path.GetTempPath(), "OpenDejenol-icloud-0.1-" + Guid.NewGuid().ToString("N")[..12]);
        string from = Path.Combine(scratch, "0.1"), to = Path.Combine(scratch, "0.2");
        try
        {
            Directory.CreateDirectory(from);
            // the names were held to a 0.1 snapshot's (a plain file name at the top) by Snapshot.Verify
            foreach (var (name, data) in snapshot.Files) File.WriteAllBytes(Path.Combine(from, name), data);
            var report = new Mordor.Core.Storage.ConversionReport();
            var outcome = Mordor.Core.Storage.Converter.Convert(from, to, new Mordor.Core.Storage.ConverterOptions { By = "iCloud Saves" }, report);
            if (outcome != Mordor.Core.Storage.ConversionOutcome.Converted)
                throw new IOException($"the conversion did not finish ({outcome}{(report.Problem != null ? ": " + report.Problem : "")})");
            var world = new Mordor.Core.SaveFolder(to);
            return Mordor.Core.Storage.WorldBackups.WorldFiles(to).ToDictionary(rel => rel, rel => File.ReadAllBytes(world.Relative(rel)), StringComparer.Ordinal);
        }
        finally
        {
            try { if (Directory.Exists(scratch)) Directory.Delete(scratch, recursive: true); } catch { }
        }
    }

    /// <summary>A snapshot that can be restored from now: a 0.2 one, or a 0.1 one converted on the way (<see cref="EntryState.FromV01"/>).</summary>
    public static bool Restorable(EntryState s) => s is EntryState.Ready or EntryState.FromV01;

    // ------------------------------------------------------------------ what is synced

    /// <summary>
    /// Whether a file, by its path relative to the saves folder ('/' between the parts), is part of the
    /// world that is synced (docs/design/SAVES-0.2.md 9.3): <c>saves-format.json</c>, or anything under
    /// <c>characters/</c>, <c>world/</c>, <c>mods/</c> or <c>gamedata/</c> (<see cref="Mordor.Core.SaveFolder.InWorld"/>)
    /// - not a hidden file or one in a hidden folder (<c>.DS_Store</c>), and not a half-written one
    /// (<c>*.tmp</c>). Everything else - <c>config/</c> with settings.ini and this record, <c>logs/</c>,
    /// <c>recovery/</c>, <c>backups/</c>, <c>exports/</c>, <c>0.1-files/</c>, the lock - is this Mac's.
    /// </summary>
    public static bool IsSynced(string relative)
    {
        if (string.IsNullOrEmpty(relative)) return false;
        var parts = relative.Split('/');
        return parts.All(p => p.Length > 0 && !p.StartsWith('.'))
            && !relative.EndsWith(Mordor.Core.SafeFile.TempSuffix, StringComparison.OrdinalIgnoreCase)
            && Mordor.Core.SaveFolder.InWorld(relative);
    }

    /// <summary>
    /// Whether a file at the top of a 0.1 saves folder was part of the world 0.1's version of this mod
    /// synced - a format 1 snapshot's names: every <c>*.json</c> but its own record, and the guild log
    /// <c>MDATA9.MDR</c>; nothing hidden. Only for reading such a snapshot.
    /// </summary>
    public static bool IsSyncedByV01(string name) =>
        !string.IsNullOrEmpty(name) && !name.StartsWith('.') && name.IndexOfAny(new[] { '/', '\\' }) < 0 && !Is(name, StateFileName)
        && (name.EndsWith(Mordor.Core.SaveFolder.V01.CharacterExtension, StringComparison.OrdinalIgnoreCase) || Is(name, Mordor.Core.SaveFolder.V01.GuildLogName));

    private static bool Is(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>The synced files of the world here now, by relative path ('/'), each with its full path; ordered.</summary>
    private List<(string Rel, string Path)> WorldFiles() =>
        World.WorldTree().Where(IsSynced).OrderBy(r => r, StringComparer.OrdinalIgnoreCase)
             .Select(r => (r, World.Relative(r))).ToList();

    /// <summary>The world here now: each synced file read once, hashed from those bytes.</summary>
    public LocalWorld ReadLocal()
    {
        var files = new List<LocalFile>();
        foreach (var (rel, p) in WorldFiles())
        {
            byte[] data = File.ReadAllBytes(p);
            files.Add(new LocalFile(rel, data, Snapshot.Sha256(data), File.GetLastWriteTimeUtc(p)));
        }
        return new LocalWorld(files, Snapshot.WorldHash(files.Select(f => new SnapshotFile(f.Name, f.Data.LongLength, f.Sha256))));
    }

    /// <summary>
    /// This Mac's record brought over from 0.1 (its <c>icloudsaves.json</c> in <paramref name="legacyDir"/>,
    /// <see cref="Mordor.Modding.IModContext.LegacyDataDirectory"/>) when there is none here yet: copied,
    /// never moved, so the snapshots 0.1 uploaded or had seen are not news to the converted world, and its
    /// own still pruned. Its world hash is 0.1's world's, which the converted one never has: the first save
    /// point uploads the converted world. True when it was copied.
    /// </summary>
    public bool AdoptLegacyState(string? legacyDir)
    {
        if (legacyDir == null || File.Exists(StatePath)) return false;
        string old = Path.Combine(legacyDir, StateFileName);
        if (!File.Exists(old)) return false;
        SyncState? s;
        try { s = JsonSerializer.Deserialize<SyncState>(File.ReadAllText(old), Snapshot.Json); }
        catch { return false; }
        if (s == null) return false;
        // a 0.1 restore cut short or asked for is 0.1's business, finished or not before the conversion
        s.RestoreInProgress = null;
        s.PendingRestore = null;
        SaveState(s);
        return true;
    }

    // ------------------------------------------------------------------ what is in iCloud

    /// <summary>
    /// Every snapshot in iCloud Drive, newest first. A placeholder or a dataless file is listed as
    /// <see cref="EntryState.NotDownloaded"/> and not opened; a file whose manifest does not read is
    /// <see cref="EntryState.Unreadable"/>; a snapshot still being written (<c>*.nosync</c>) is not listed.
    /// </summary>
    public List<CloudEntry> ListCloud()
    {
        var list = new List<CloudEntry>();
        if (!Directory.Exists(SnapshotsDir)) return list;
        foreach (string p in Directory.GetFiles(SnapshotsDir))
        {
            string name = Path.GetFileName(p);
            if (ICloudDrive.PlaceholderFor(name) is { } real)
            {
                if (real.EndsWith(Snapshot.Extension, StringComparison.OrdinalIgnoreCase)) list.Add(FromName(real, p, EntryState.NotDownloaded, "not downloaded to this Mac yet"));
                continue;
            }
            if (name.StartsWith('.') || !name.EndsWith(Snapshot.Extension, StringComparison.OrdinalIgnoreCase)) continue;
            if (_isDataless(p)) { list.Add(FromName(name, p, EntryState.NotDownloaded, "not downloaded to this Mac yet")); continue; }
            try
            {
                var m = Snapshot.ReadManifest(p);
                var made = DateTime.SpecifyKind(m.CreatedUtc, DateTimeKind.Utc);
                // a snapshot dated well ahead of this Mac's clock would stay "the newest" for ever
                if (made > _utcNow().AddDays(1)) { list.Add(FromName(name, p, EntryState.Unreadable, "it is dated in the future")); continue; }
                // a 0.1 Mac's snapshot (format 1): offered as "from 0.1", converted as it is restored
                var state = m.Format == Snapshot.V01Format ? EntryState.FromV01 : EntryState.Ready;
                list.Add(new CloudEntry(name, p, state, made, m.Device, m.WorldHash.ToLowerInvariant(), null, m.ParentWorldHash?.ToLowerInvariant()));
            }
            // any failure to read one snapshot makes that one unreadable, never the listing fail
            catch (Exception ex) { list.Add(FromName(name, p, EntryState.Unreadable, ex.Message)); }
        }
        return list.OrderByDescending(e => e.CreatedUtc).ThenByDescending(e => e.FileName, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// The real names of every snapshot in iCloud Drive, downloaded or not, without opening any; null
    /// when the folder cannot be read (absent, or iCloud Drive off).
    /// </summary>
    private HashSet<string>? CloudNames()
    {
        try
        {
            if (!Directory.Exists(SnapshotsDir)) return null;
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string p in Directory.GetFiles(SnapshotsDir))
            {
                string name = Path.GetFileName(p);
                names.Add(ICloudDrive.PlaceholderFor(name) ?? name);
            }
            return names;
        }
        catch { return null; }
    }

    private static CloudEntry FromName(string name, string path, EntryState state, string problem)
    {
        var parsed = Snapshot.ParseName(name);
        return new CloudEntry(name, path, state, parsed?.Utc ?? DateTime.MinValue, parsed?.DeviceTag ?? "another Mac", null, problem);
    }

    // ------------------------------------------------------------------ this Mac's record

    /// <summary>This Mac's record, or null when there is none or it does not read (a garbled one counts as none, which only makes the next sync ask).</summary>
    public SyncState? LoadState()
    {
        try
        {
            return File.Exists(StatePath) ? JsonSerializer.Deserialize<SyncState>(File.ReadAllText(StatePath), Snapshot.Json) : null;
        }
        catch { return null; }
    }

    /// <summary>Written whole under a temporary name and renamed over the old one, so a crash leaves the old record or the new, never half of one.</summary>
    public void SaveState(SyncState s)
    {
        Directory.CreateDirectory(StateDir);
        // a long list loses only the names of snapshots no longer in iCloud Drive. Dropping one still
        // there would make it news again - a spurious conflict with an old Mac's snapshot - so with the
        // folder unreadable (iCloud Drive off) nothing is dropped
        if (s.Seen.Count > SeenTrimAt && CloudNames() is { } there)
        {
            // and only once a name has been missing at two trims running: a folder iCloud is still
            // filling (just turned on again) lists some snapshots late
            var missedBefore = new HashSet<string>(s.SeenMissing, StringComparer.OrdinalIgnoreCase);
            var missing = s.Seen.Where(n => !there.Contains(n)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            s.Seen = s.Seen.Distinct(StringComparer.OrdinalIgnoreCase).Where(n => there.Contains(n) || !missedBefore.Contains(n)).ToList();
            s.SeenMissing = missing.Where(n => !missedBefore.Contains(n)).ToList();
        }
        string temp = StatePath + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(s, Snapshot.Json));
        File.Move(temp, StatePath, overwrite: true);
    }

    // ------------------------------------------------------------------ where things stand

    /// <summary>
    /// Where the saves stand against iCloud, changing nothing.
    ///
    /// "Changed here": the world's hash is not the one recorded at the last sync (with no record,
    /// any world here counts as changed). "Changed in iCloud": there is a snapshot this Mac has not
    /// accounted for (<see cref="SyncState.Seen"/>); the newest such one, by its manifest's time, is
    /// the <see cref="SyncStatus.Candidate"/>. The newest unaccounted one decides even if it is not
    /// downloaded yet, so an older snapshot is never offered while a newer one is still on its way.
    /// A candidate holding exactly this Mac's world is no change at all.
    ///
    /// With no world here (a fresh saves folder) there is nothing to lose, and the newest snapshot
    /// in iCloud is offered whether or not it was seen before.
    /// </summary>
    public SyncStatus Status()
    {
        var local = ReadLocal();
        var cloud = ListCloud();
        var state = LoadState();
        var seen = new HashSet<string>(state?.Seen ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
        var usable = cloud.Where(e => e.State != EntryState.Unreadable).ToList();

        if (!local.HasWorld)
        {
            var newest = usable.FirstOrDefault();
            if (newest == null) return new SyncStatus(SyncKind.Empty, local, cloud, null, state);
            return new SyncStatus(Restorable(newest.State) ? SyncKind.CloudNewer : SyncKind.CloudNotDownloaded, local, cloud, newest, state);
        }

        var candidate = usable.FirstOrDefault(e => !seen.Contains(e.FileName));
        bool localChanged = state?.WorldHash is not { } was || was != local.WorldHash;
        if (candidate is { State: EntryState.Ready } c && c.WorldHash == local.WorldHash)
            return new SyncStatus(SyncKind.InSync, local, cloud, candidate, state);
        if (candidate == null)
            return new SyncStatus(localChanged ? SyncKind.LocalNewer : SyncKind.InSync, local, cloud, null, state);
        // a snapshot that did not grow from the world this Mac last synced is a fork - another Mac
        // that never saw this one's upload - and so a conflict even with nothing changed here
        bool fork = Restorable(candidate.State) && state != null && !GrewFrom(candidate, state.WorldHash, cloud, seen);
        if (!localChanged && !fork)
            return new SyncStatus(Restorable(candidate.State) ? SyncKind.CloudNewer : SyncKind.CloudNotDownloaded, local, cloud, candidate, state);
        return new SyncStatus(SyncKind.Conflict, local, cloud, candidate, state);
    }

    /// <summary>
    /// Whether <paramref name="candidate"/> grew from <paramref name="synced"/>, the world this Mac
    /// last synced: its parent is that world, or its parent is another snapshot this Mac has not seen
    /// whose own parent leads back to it, and so on. Another Mac uploads at every return to town, so
    /// by the time this one looks there may be several of its snapshots in a row, each the parent of
    /// the next; only the oldest grew from this Mac's world directly.
    ///
    /// Each link is followed only through a snapshot that can be read here (its world hash is known
    /// only then) and that this Mac has not accounted for. A link that cannot be followed - a parent
    /// world no unseen snapshot holds (a real fork), one not downloaded yet, an unreadable one, no
    /// parent recorded - is no proof, and the answer is no: a conflict, which asks the player, never
    /// a newer world that a restore would put over this Mac's.
    /// </summary>
    private static bool GrewFrom(CloudEntry candidate, string? synced, IReadOnlyList<CloudEntry> cloud, HashSet<string> seen)
    {
        if (synced == null) return false;
        var unseen = cloud.Where(e => !seen.Contains(e.FileName)).ToList();
        var walked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var at = candidate;
        while (at is { ParentWorldHash: { } parent } && Restorable(at.State) && walked.Add(at.FileName))
        {
            if (parent == synced) return true;
            // the snapshot holding the parent world, among the unseen ones; were there two holding the
            // same world, either leads on the same way (the link is by world, not by snapshot)
            at = unseen.FirstOrDefault(e => Restorable(e.State) && e.WorldHash == parent && !walked.Contains(e.FileName));
        }
        return false;
    }

    /// <summary>
    /// iCloud already holds this Mac's world (<see cref="SyncKind.InSync"/> with a candidate): record
    /// that snapshot as the last sync, so it is not news next time. Nothing is copied.
    /// </summary>
    public void Adopt(SyncStatus st)
    {
        if (st.Kind != SyncKind.InSync || st.Candidate is not { State: EntryState.Ready } c) return;
        var s = st.State ?? new SyncState();
        s.Snapshot = c.FileName; s.WorldHash = st.Local.WorldHash; s.SyncedUtc = _utcNow(); s.SyncedDevice = c.Device; s.LastAction = "Matched";
        // a world shown to be a whole snapshot's is no mix of two: nothing to hold
        s.UploadsHeld = false;
        s.Seen = s.Seen.Union(Readable(st.Cloud), StringComparer.OrdinalIgnoreCase).ToList();
        SaveState(s);
    }

    // ------------------------------------------------------------------ upload

    /// <summary>
    /// The upload at a save point: done only when this Mac's world changed and iCloud's did not
    /// (<see cref="SyncKind.LocalNewer"/>). In a conflict, or with a newer world in iCloud, or a
    /// restore waiting, it holds back and says why - the player chooses. In sync with a snapshot it
    /// had not recorded, that one is recorded.
    /// </summary>
    public SyncResult AutoUpload()
    {
        var st = Status();
        if (st.State?.RestoreInProgress != null)
            return new SyncResult(false, "Not uploaded: a restore was interrupted, and the saves may be part one world, part another. Start OpenDejenol again to sort it out.");
        if (st.State?.UploadsHeld == true)
            return new SyncResult(false, "Not uploaded: after an interrupted restore the saves were kept as they were, and they may be part one world, part another. "
                                       + "Once you are sure they are right, Upload now in the iCloud Saves window sends them up.");
        if (st.State?.PendingRestore is { } pending)
            return new SyncResult(false, $"Not uploaded: a restore of {pending} is waiting for the next start. Cancel the restore in the iCloud Saves window to upload as usual.");
        switch (st.Kind)
        {
            case SyncKind.LocalNewer when st.UnreadableNews:
                return new SyncResult(false, "Not uploaded: iCloud holds a snapshot this Mac cannot read (damaged, or from a newer version of the mod), "
                                           + "which may be another Mac's newer world. Upload now in the iCloud Saves window uploads anyway.");
            case SyncKind.LocalNewer: return Upload(st, acknowledgeAll: false);
            case SyncKind.InSync: Adopt(st); return new SyncResult(false, "Already in iCloud.");
            case SyncKind.Empty: return new SyncResult(false, "No saved world on this Mac yet.");
            case SyncKind.Conflict: return new SyncResult(false, "Not uploaded: this Mac's saves and iCloud's have both changed. Choose which to keep in the iCloud Saves window.");
            default: return new SyncResult(false, "Not uploaded: iCloud has a newer world from " + Describe(st.Candidate) + ".");
        }
    }

    /// <summary>
    /// The player's own Upload (or "Keep this Mac's" in a conflict): this Mac's world goes up as a new
    /// snapshot whatever iCloud holds, and every snapshot there now is counted as accounted for. Nothing
    /// in iCloud is deleted but this Mac's own oldest beyond <see cref="KeepPerDevice"/>, so the other
    /// Mac's copy stays there as an earlier version: both are kept.
    /// </summary>
    /// <remarks>
    /// Refused while iCloud simply has a newer world and this Mac's has not changed
    /// (<see cref="SyncKind.CloudNewer"/>, <see cref="SyncKind.CloudNotDownloaded"/>): an upload then
    /// would put an older world on top and mark the newer one seen, so it would never be offered again.
    /// </remarks>
    public SyncResult UploadNow()
    {
        var st = Status();
        if (st.State?.RestoreInProgress != null)
            return new SyncResult(false, "Not uploaded: a restore was interrupted. Start OpenDejenol again to sort it out first.");
        if (st.Kind is SyncKind.CloudNewer or SyncKind.CloudNotDownloaded)
            return new SyncResult(false, $"Not uploaded: iCloud has a newer world, from {Describe(st.Candidate)}, and this Mac's has not changed since. "
                                       + "Restore it at the next start instead.");
        if (st.Kind == SyncKind.InSync && !st.UnreadableNews)
        {
            // the world kept after an interrupted restore turned out to be the one already synced: nothing to hold
            if (st.State is { UploadsHeld: true } held) { held.UploadsHeld = false; SaveState(held); }
            return new SyncResult(false, "Already in iCloud.");
        }
        return Upload(st, acknowledgeAll: true);
    }

    /// <summary>
    /// <paramref name="fileName"/> and every snapshot after it in <paramref name="cloud"/>, which is
    /// newest first (<see cref="ListCloud"/>): that snapshot and the older ones. Nothing when it is not listed.
    /// </summary>
    private static IEnumerable<CloudEntry> AndOlder(IEnumerable<CloudEntry> cloud, string fileName) =>
        cloud.SkipWhile(e => !string.Equals(e.FileName, fileName, StringComparison.OrdinalIgnoreCase));

    /// <summary>The names to count as accounted for: every snapshot that can be read or is on its way, never an unreadable one.</summary>
    private static IEnumerable<string> Readable(IEnumerable<CloudEntry> cloud) =>
        cloud.Where(e => e.State != EntryState.Unreadable).Select(e => e.FileName);

    /// <param name="acknowledgeAll">The player's own upload: every snapshot there now counts as seen, an unreadable one too.</param>
    private SyncResult Upload(SyncStatus st, bool acknowledgeAll)
    {
        var local = st.Local;
        if (!local.HasWorld) return new SyncResult(false, "Nothing to upload: there is no saved world on this Mac yet.");
        Directory.CreateDirectory(SnapshotsDir);
        DateTime now = _utcNow();
        var manifest = new SnapshotManifest
        {
            CreatedUtc = now, Device = Device, ModVersion = typeof(CloudSync).Assembly.GetName().Version?.ToString() ?? "",
            Files = local.Listed.ToList(), WorldHash = local.WorldHash, ParentWorldHash = st.State?.WorldHash,
        };
        string name = Snapshot.FileName(now, Device);
        for (int n = 2; File.Exists(Path.Combine(SnapshotsDir, name)) || File.Exists(Path.Combine(SnapshotsDir, "." + name + ".icloud")); n++)
            name = Snapshot.FileName(now, Device, n);
        string final = Path.Combine(SnapshotsDir, name);
        // written under a hidden .nosync name, which iCloud Drive leaves alone, then renamed into place
        // in the same folder - an atomic rename - so no Mac ever sees a half-written snapshot
        string temp = Path.Combine(SnapshotsDir, "." + name + ".partial" + NoSync);
        try
        {
            using (var fs = new FileStream(temp, FileMode.CreateNew, FileAccess.Write))
            {
                Snapshot.Write(fs, manifest, local.Files.ToDictionary(f => f.Name, f => f.Data, StringComparer.OrdinalIgnoreCase));
                fs.Flush(flushToDisk: true);
            }
            long writtenBytes = new FileInfo(temp).Length;
            if (writtenBytes > Snapshot.MaxArchiveBytes)
                return new SyncResult(false,
                    $"Not uploaded: the snapshot is {writtenBytes / (1024.0 * 1024.0):0.0} MB, over the {Snapshot.MaxArchiveBytes / (1024 * 1024)} MB limit. "
                    + "Check the saves folder for oversized files.");
            // read back and proven before it is given its real name
            var back = Snapshot.Verify(temp);
            if (back.Manifest.WorldHash != local.WorldHash) throw new SnapshotInvalidException("the snapshot read back is not the world written");
            File.Move(temp, final, overwrite: false);
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { }
        }

        var s = st.State ?? new SyncState();
        s.Snapshot = name; s.WorldHash = local.WorldHash; s.SyncedUtc = now; s.SyncedDevice = Device; s.LastAction = "Uploaded";
        s.UploadsHeld = false;
        s.Seen = s.Seen.Union((acknowledgeAll ? st.Cloud.Select(e => e.FileName) : Readable(st.Cloud)).Append(name), StringComparer.OrdinalIgnoreCase).ToList();
        s.Own = s.Own.Append(name).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var pruned = PruneOwn(name, s.Own, now);
        // the names pruned stay in Seen: were a deletion not to take (iCloud bringing a placeholder
        // back), the snapshot must not turn into news. The trim drops them once they are gone.
        s.Own.RemoveAll(n => pruned.Contains(n, StringComparer.OrdinalIgnoreCase));
        SaveState(s);
        return new SyncResult(true, $"Uploaded to iCloud: {local.Files.Count} files.", name);
    }

    /// <summary>
    /// Prunes this Mac's own older snapshots after an upload: keeps the newest
    /// <see cref="KeepPerDevice"/> snapshots plus the newest snapshot for each prior UTC calendar day
    /// within the last <see cref="KeepDailyDays"/> days (not already represented in the newest
    /// <see cref="KeepPerDevice"/>). Only snapshots this Mac recorded uploading (<see cref="SyncState.Own"/>;
    /// the manifest's device name is not trusted) are considered, never the one just written and never
    /// another Mac's. One iCloud has evicted to a placeholder counts and goes too (its placeholder
    /// deleted, which deletes it from iCloud Drive): it is this Mac's by the record, not by anything
    /// read from it. An unreadable one is left. Returns the names deleted. A failure to delete is no
    /// failure of the upload.
    /// </summary>
    private List<string> PruneOwn(string justWritten, List<string> ownNames, DateTime now)
    {
        var gone = new List<string>();
        try
        {
            var mine = new HashSet<string>(ownNames, StringComparer.OrdinalIgnoreCase);
            var own = ListCloud().Where(e => e.State != EntryState.Unreadable && mine.Contains(e.FileName)).ToList();
            var keptDays = new HashSet<DateTime>();
            DateTime dailyCutoff = now.Date.AddDays(-KeepDailyDays);
            int recent = 0;
            foreach (var e in own)
            {
                if (string.Equals(e.FileName, justWritten, StringComparison.OrdinalIgnoreCase))
                {
                    keptDays.Add(e.CreatedUtc.Date);
                    recent++;
                    continue;
                }
                if (recent < KeepPerDevice)
                {
                    keptDays.Add(e.CreatedUtc.Date);
                    recent++;
                    continue;
                }
                if (e.CreatedUtc.Date >= dailyCutoff && keptDays.Add(e.CreatedUtc.Date))
                    continue;
                // both forms deleted - iCloud may download or evict it between the listing and here -
                // and recorded as gone only if neither is left, so a name is never dropped from the
                // record for a snapshot still there (it would come back as news)
                try
                {
                    string real = Path.Combine(SnapshotsDir, e.FileName), stub = Path.Combine(SnapshotsDir, "." + e.FileName + ".icloud");
                    File.Delete(real);
                    File.Delete(stub);
                    if (!File.Exists(real) && !File.Exists(stub)) gone.Add(e.FileName);
                }
                catch { }
            }
        }
        catch { }
        return gone;
    }

    // ------------------------------------------------------------------ restore

    /// <summary>
    /// Replace the world here with snapshot <paramref name="fileName"/>, the safe way round:
    /// <list type="number">
    /// <item>refuse anything but a snapshot on this Mac that reads (never a placeholder, a dataless file or an unreadable one);</item>
    /// <item>read it whole and prove it against its manifest (<see cref="Snapshot.Verify"/>) - nothing has changed yet;
    ///   one from 0.1 (<see cref="EntryState.FromV01"/>) is then converted in memory (<see cref="ConvertFromV01"/>),
    ///   and each path the conversion gives checked as a snapshot's are;</item>
    /// <item>copy the whole world to a backup (<see cref="Backup"/>), each copy checked - nothing has changed yet;</item>
    /// <item>write each file under a temporary name and rename it over the old one, then remove the
    ///   world files the snapshot does not have (a character deleted on the other Mac), leaving this
    ///   Mac's own (<c>config/</c>, <c>logs/</c>, everything outside the world) alone;</item>
    /// <item>read the world back and check it hashes to the snapshot's; if it does not, or anything
    ///   above failed part-way, put the backup back.</item>
    /// </list>
    /// The game must not be holding the saves (the main menu at start, nothing loaded): the caller's to ensure.
    /// </summary>
    public SyncResult Restore(string fileName)
    {
        var entry = ListCloud().FirstOrDefault(e => string.Equals(e.FileName, fileName, StringComparison.OrdinalIgnoreCase));
        if (entry == null) return new SyncResult(false, $"{fileName} is not in iCloud Drive any more. Nothing was changed.");
        if (entry.State == EntryState.NotDownloaded)
            return new SyncResult(false, $"{fileName} is not downloaded to this Mac yet, so it cannot be checked or restored. Nothing was changed. "
                                       + "In Finder, open iCloud Drive > OpenDejenol > Snapshots and choose Download Now, then try again.", fileName, CanRetry: true);
        if (entry.State == EntryState.Unreadable)
            return new SyncResult(false, $"{fileName} cannot be restored: {entry.Problem}. Nothing was changed.");

        VerifiedSnapshot snap;
        try { snap = Snapshot.Verify(entry.Path); }
        catch (SnapshotInvalidException ex) { return new SyncResult(false, $"{fileName} cannot be restored: {ex.Message}. Nothing was changed."); }

        // what is written: the snapshot's files, or a 0.1 snapshot's converted to the 0.2 world
        IReadOnlyDictionary<string, byte[]> files = snap.Files;
        string want = snap.Manifest.WorldHash.ToLowerInvariant();
        if (snap.Manifest.Format == Snapshot.V01Format)
        {
            if (ConvertFromV01 is not { } convert)
                return new SyncResult(false, $"{fileName} was saved by OpenDejenol 0.1, and no converter from 0.1 is set here, so it cannot be restored. Nothing was changed.");
            try
            {
                files = convert(snap);
                foreach (string rel in files.Keys)
                    if (!Snapshot.IsSafeName(rel)) throw new SnapshotInvalidException($"its conversion gives a file that may not be restored: \"{rel}\"");
                want = Snapshot.WorldHash(files.Select(f => new SnapshotFile(f.Key, f.Value.LongLength, Snapshot.Sha256(f.Value))));
            }
            catch (Exception ex) { return new SyncResult(false, $"{fileName}, saved by OpenDejenol 0.1, could not be converted: {ex.Message}. Nothing was changed."); }
        }

        string backup;
        try { backup = Backup(); }
        catch (Exception ex) { return new SyncResult(false, $"The saves could not be backed up first ({ex.Message}), so nothing was restored or changed.", fileName, CanRetry: true); }

        // marked before the first write, so a program stopped part-way is caught at the next start
        var marked = LoadState() ?? new SyncState();
        marked.RestoreInProgress = backup;
        SaveState(marked);
        try
        {
            Apply(files);
            var after = ReadLocal();
            if (after.WorldHash != want) throw new IOException("the saves read back are not the snapshot's");
        }
        catch (Exception ex)
        {
            bool back = RollBack(backup);
            if (back) { var undo = LoadState() ?? new SyncState(); undo.RestoreInProgress = null; SaveState(undo); }
            string rolled = back ? "The saves were put back as they were." : $"Putting the saves back failed too: copy them back by hand from {backup}.";
            return new SyncResult(false, $"Restoring {fileName} failed ({ex.Message}). {rolled}", fileName, backup, CanRetry: back);
        }

        var s = LoadState() ?? new SyncState();
        s.RestoreInProgress = null;
        s.UploadsHeld = false;
        s.Snapshot = entry.FileName; s.WorldHash = want; s.SyncedUtc = _utcNow(); s.SyncedDevice = snap.Manifest.Device; s.LastAction = "Restored";
        // the snapshot restored and those older than it are accounted for; one newer (another Mac's,
        // uploaded after this restore was asked for) is not, so it is still news at the next start
        s.Seen = s.Seen.Union(Readable(AndOlder(ListCloud(), entry.FileName)), StringComparer.OrdinalIgnoreCase).ToList();
        s.PendingRestore = null;
        SaveState(s);
        return new SyncResult(true, $"Restored the world saved on {snap.Manifest.Device} at {Local(snap.Manifest.CreatedUtc)}"
                                  + (snap.Manifest.Format == Snapshot.V01Format ? ", converted from OpenDejenol 0.1" : "") + ". "
                                  + $"This Mac's saves as they were are in {backup}.", entry.FileName, backup);
    }

    /// <summary>The files written in by relative path, each under a temporary name and renamed over the old; then the world files they lack removed (they are in the backup).</summary>
    private void Apply(IReadOnlyDictionary<string, byte[]> files)
    {
        Directory.CreateDirectory(SavesDir);
        foreach (var (rel, data) in files)
        {
            // a fresh name each time, created new: never written through whatever might already be there
            string dest = World.Relative(rel), temp = dest + "." + Guid.NewGuid().ToString("N")[..8] + ".icloud-restore.tmp";
            BeforeRestoreWrite?.Invoke(rel);
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            using (var fs = new FileStream(temp, FileMode.CreateNew, FileAccess.Write)) { fs.Write(data); fs.Flush(flushToDisk: true); }
            File.Move(temp, dest, overwrite: true);
        }
        var keep = new HashSet<string>(files.Keys, StringComparer.OrdinalIgnoreCase);
        foreach (var (rel, p) in WorldFiles())
        {
            if (keep.Contains(rel)) continue;
            BeforeRestoreDelete?.Invoke(rel);
            File.Delete(p);
        }
    }

    /// <summary>
    /// The world kept before a restore writes over it: the game's own event backup
    /// (docs/design/SAVES-0.2.md 8; Mordor.Core.Storage.WorldBackups), <c>backups/before-icloud-restore-yyyyMMdd-HHmmss.zip</c>
    /// in the saves folder - the world's files and a manifest of their sizes and SHA-256, written as
    /// <c>.tmp</c>, read back and checked whole before it is in place - kept with the game's other
    /// backups (the last 10 of its kind), which the Save Tool lists and can put back. Any failure throws,
    /// and the restore does not go on. Returns the zip, or "" when the world held nothing to keep.
    /// This is the one place that makes it, and <see cref="RollBack"/> the one that reads it back.
    /// </summary>
    public string Backup() =>
        Mordor.Core.Storage.WorldBackups.TakeEvent(SavesDir, Mordor.Core.Storage.WorldBackups.Events.ICloudRestore, _utcNow().ToLocalTime())?.Path ?? "";

    /// <summary>
    /// Called with each file's name just before a restore writes it. For the checks only, which throw
    /// from it to prove a restore that fails part-way puts the backup back; null in the game.
    /// </summary>
    public Action<string>? BeforeRestoreWrite { get; set; }

    /// <summary>As <see cref="BeforeRestoreWrite"/>, just before a restore removes a world file the snapshot lacks. For the checks only.</summary>
    public Action<string>? BeforeRestoreDelete { get; set; }

    /// <summary>
    /// After a restore was interrupted (<see cref="SyncState.RestoreInProgress"/>): put the backup's
    /// world back - the saves as they are now backed up first - or (<paramref name="putBack"/> false, the player's choice) keep the saves as they
    /// are, with nothing uploaded on its own until the player's Upload now (<see cref="SyncState.UploadsHeld"/>).
    /// Either way the mark is cleared. True when that was done.
    /// </summary>
    public bool SettleInterrupted(bool putBack)
    {
        var s = LoadState();
        if (s?.RestoreInProgress is not { } backup) return true;
        // the saves as they are now are backed up first, as before any overwrite: a game may have been
        // played on them since the restore was cut short
        if (putBack)
        {
            if (backup != "" && !File.Exists(backup)) return false;
            try { Backup(); } catch { return false; }
            if (!RollBack(backup)) return false;
        }
        s.RestoreInProgress = null;
        // kept as they are: perhaps half one world, and still recorded as the world from before, so
        // they would go up at the next save point as this Mac's newer world - held until Upload now
        if (!putBack) s.UploadsHeld = true;
        SaveState(s);
        return true;
    }

    /// <summary>
    /// The backup's world (<see cref="Backup"/>: its zip, checked whole first; "" for a world that held
    /// nothing) written back and every world file it does not have removed - the files a backup holds:
    /// not a <c>.prev</c> or a <c>.tmp</c>, which are left - then the world read back and compared with
    /// the backup's manifest; true only when it matches.
    /// </summary>
    private bool RollBack(string backup)
    {
        var saved = new List<(string Rel, byte[] Data)>();
        if (backup != "")
        {
            try
            {
                byte[] zipBytes = File.ReadAllBytes(backup);
                if (Mordor.Core.Storage.WorldBackups.Verify(zipBytes, out var manifest) != null) return false;
                using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(zipBytes), System.IO.Compression.ZipArchiveMode.Read);
                foreach (var f in manifest!.Files)
                {
                    using var src = zip.GetEntry(f.Path)!.Open();
                    var ms = new MemoryStream();
                    src.CopyTo(ms);
                    saved.Add((f.Path, ms.ToArray()));
                }
            }
            catch { return false; }
        }
        bool ok = true;
        var kept = new HashSet<string>(saved.Select(x => x.Rel), StringComparer.OrdinalIgnoreCase);
        foreach (var (rel, data) in saved)
        {
            try
            {
                string dest = World.Relative(rel);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.WriteAllBytes(dest, data);
            }
            catch { ok = false; }
        }
        foreach (string rel in Mordor.Core.Storage.WorldBackups.WorldFiles(SavesDir))
        {
            if (kept.Contains(rel)) continue;
            try { File.Delete(World.Relative(rel)); } catch { ok = false; }
        }
        if (!ok) return false;
        try
        {
            var now = Mordor.Core.Storage.WorldBackups.WorldFiles(SavesDir).Select(rel =>
            {
                byte[] d = File.ReadAllBytes(World.Relative(rel));
                return new Mordor.Core.Storage.BackupFile(rel, d.LongLength, Mordor.Core.Storage.WorldBackups.Sha256Of(d));
            }).ToList();
            var want = saved.Select(x => new Mordor.Core.Storage.BackupFile(x.Rel, x.Data.LongLength, Mordor.Core.Storage.WorldBackups.Sha256Of(x.Data)));
            return Mordor.Core.Storage.WorldBackups.WorldHashOf(want) == Mordor.Core.Storage.WorldBackups.WorldHashOf(now);
        }
        catch { return false; }
    }

    /// <summary>Mark <paramref name="fileName"/> to be offered for restoring at the next start (asked during a game, when the saves are in use).</summary>
    public void RequestRestore(string? fileName)
    {
        var s = LoadState() ?? new SyncState();
        s.PendingRestore = fileName;
        SaveState(s);
    }

    // ------------------------------------------------------------------ words

    /// <summary>A time for the player: this Mac's local time, day month year and minutes.</summary>
    public static string Local(DateTime utc) =>
        DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime().ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture);

    /// <summary>"Daves-MacBook at 30 Oct 2026 14:30", or "unknown" for nothing.</summary>
    public static string Describe(CloudEntry? e) =>
        e == null ? "unknown" : e.CreatedUtc == DateTime.MinValue ? Shown(e.Device) : $"{Shown(e.Device)} at {Local(e.CreatedUtc)}";

    /// <summary>
    /// A Mac's name from a manifest, for a box or the window: anyone who can write to the iCloud
    /// Drive folder writes it, so control characters (a line break that would reword the question)
    /// become spaces and it is cut to 64 characters.
    /// </summary>
    public static string Shown(string? device)
    {
        string d = new string((device ?? "").Select(ch => char.IsControl(ch) ? ' ' : ch).ToArray()).Trim();
        if (d.Length > 64) d = d[..64] + "...";
        return d == "" ? "another Mac" : d;
    }
}
