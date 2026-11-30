using System.Globalization;
using System.IO.Compression;
using Mordor.Core.Storage.Log;

namespace Mordor.Core.Storage;

/// <summary>
/// The world's backups (docs/design/SAVES-0.2.md 8): zips in <c>backups/</c> of the world - the
/// marker, <c>characters/</c>, <c>world/</c>, <c>mods/</c>, each file at its path
/// relative to the saves folder with '/' between the parts - and a <c>manifest.json</c>
/// (<see cref="BackupManifest"/>). Never this machine's files (<c>config/</c>, <c>logs/</c>,
/// <c>recovery/</c>, the lock), nor <c>backups/</c> or <c>exports/</c>, nor a save that never finished
/// (<c>.tmp</c>) or a world file's <c>.prev</c>.
///
/// <list type="bullet">
/// <item><b>Daily</b> backups, <c>daily-yyyyMMdd-HHmmss.zip</c>, at the start and at each save point when
/// the newest is more than 24 hours old (WorldBackups.Daily.cs); the 20 newest are kept, and each is
/// followed by the compaction of the character logs (4.9).</item>
/// <item><b>Event</b> backups, <c>before-&lt;what&gt;-yyyyMMdd-HHmmss.zip</c>, taken before something
/// that changes the world wholesale (<see cref="Events"/>); the last 10 of each kind are kept, apart
/// from the dailies. They never compact.</item>
/// </list>
/// Every zip is written as <c>.zip.tmp</c>, flushed, read back and checked against its manifest
/// (<see cref="Verify(byte[], out BackupManifest?)"/>) before it is renamed into place, so a zip under
/// its own name is always a checked one; a <c>.tmp</c> left by a crash is removed at the next start.
/// Names are local time.
///
/// A restore (<see cref="Restore"/>) checks the zip, takes a <c>before-restore</c> backup of the world as
/// it is, writes every file of the zip and only then removes the world files the zip does not have, as
/// the browser branch's <c>AutoBackups.Restore</c> does: a failure part way never costs a file.
///
/// Options' Backup and Restore (<see cref="Backups"/>, the original's fn0662) are another thing and
/// stay as they are: a copy of the world as a folder tree, where the player chooses.
/// </summary>
public static partial class WorldBackups
{
    public const string DailyKind = "daily";
    public const string EventPrefix = "before-";
    public const string ZipExtension = ".zip";
    public const string ManifestName = "manifest.json";
    public const string StampFormat = "yyyyMMdd-HHmmss";

    /// <summary>The daily backups kept (8, Keep): 10, the owner's call of 2026-11-29 (it was 20).</summary>
    public const int KeepDaily = 10;
    /// <summary>The event backups kept of each kind.</summary>
    public const int KeepEachEvent = 10;

    /// <summary>The kinds of event backup (8): the <c>&lt;what&gt;</c> of <c>before-&lt;what&gt;-stamp.zip</c>.</summary>
    public static class Events
    {
        /// <summary>Before the converter writes a 0.2 world from older saves.</summary>
        public const string Conversion = "conversion";
        /// <summary>Before a backup is put back (<see cref="Restore"/>, Options' Restore).</summary>
        public const string Restore = "restore";
        /// <summary>Before the game editor writes an edit.</summary>
        public const string Edit = "edit";
        /// <summary>Before the iCloud Saves mod puts a world from iCloud in place of this one.</summary>
        public const string ICloudRestore = "icloud-restore";
        /// <summary>Before a character is deleted at the main menu.</summary>
        public const string Delete = "delete";
        /// <summary>Before the game editor cuts a corrupted log back.</summary>
        public const string Cut = "cut";
        /// <summary>Before the game's Import Original Saves wrote (removed in 0.2; it was <c>backups/before-import-&lt;stamp&gt;/</c>, a folder): a world may still hold one.</summary>
        public const string Import = "import";
    }

    /// <summary>The top-level folders of the world, each backed up whole (3): <see cref="SaveFolder.WorldFolders"/>.</summary>
    public static IReadOnlyList<string> WorldFolders => SaveFolder.WorldFolders;

    /// <summary>The version said in each manifest's <c>WrittenBy</c> and a compacted log's <c>by</c>: the game sets it at the start.</summary>
    public static string? WrittenBy { get; set; }

    /// <summary>A backup on disk: its file, its kind, when it was taken (its name's stamp), when it was last found current (<see cref="Checked"/>) and its size.</summary>
    public sealed record BackupInfo(string Path, string Kind, DateTime Taken, DateTime Checked, long Bytes)
    {
        public string Name => System.IO.Path.GetFileName(Path);
        public bool IsDaily => Kind == DailyKind;
    }

    /// <summary>A world packed: the zip's bytes and its manifest.</summary>
    public sealed record Packed(byte[] Zip, BackupManifest Manifest);

    /// <summary>What a restore did: the event backup taken first (null when the world was empty), the files written and those removed.</summary>
    public sealed record RestoreResult(BackupInfo? Before, IReadOnlyList<string> Written, IReadOnlyList<string> Removed);

    // ------------------------------------------------------------------ the world's files

    /// <summary>The backups folder of a saves folder.</summary>
    public static string DirOf(string savesDir) => new SaveFolder(savesDir).BackupsDir;

    /// <summary>
    /// The world's files, relative to the saves folder with '/' between the parts, in ordinal order: the
    /// marker and every file under <see cref="WorldFolders"/>, but no <c>.tmp</c> and no <c>.prev</c>.
    /// None when the folder is not there. Throws as a listing does.
    /// </summary>
    public static List<string> WorldFiles(string savesDir)
    {
        var found = new List<string>();
        if (!Directory.Exists(savesDir)) return found;
        var folder = new SaveFolder(savesDir);
        if (File.Exists(folder.FormatFile)) found.Add(SaveFolder.FormatName);
        foreach (string top in WorldFolders)
        {
            string d = folder.Relative(top);
            if (!Directory.Exists(d)) continue;
            foreach (string f in Directory.GetFiles(d, "*", SearchOption.AllDirectories))
            {
                string name = Path.GetFileName(f);
                if (name.EndsWith(SafeFile.TempSuffix, StringComparison.OrdinalIgnoreCase)
                    || name.EndsWith(SaveFolder.PreviousSuffix, StringComparison.OrdinalIgnoreCase)) continue;
                found.Add(Path.GetRelativePath(savesDir, f).Replace('\\', '/'));
            }
        }
        found.Sort(StringComparer.Ordinal);
        return found;
    }

    /// <summary>
    /// Whether a path from a zip may be written into the world: the marker, or a file under one of
    /// <see cref="WorldFolders"/>; '/' only, nothing rooted, no empty, <c>.</c> or <c>..</c> part.
    /// </summary>
    public static bool IsWorldPath(string path)
    {
        if (string.IsNullOrEmpty(path) || path.Contains('\\') || path.Contains(':') || path.StartsWith('/')) return false;
        if (path == SaveFolder.FormatName) return true;
        var parts = path.Split('/');
        if (parts.Length < 2 || parts.Any(p => p.Length == 0 || p == "." || p == "..")) return false;
        return WorldFolders.Contains(parts[0], StringComparer.Ordinal);
    }

    /// <summary>A relative path from an entries backup (<see cref="TakeEntries"/>): '/' only, nothing rooted, no empty, <c>.</c> or <c>..</c> part.</summary>
    public static bool IsSafePath(string path)
    {
        if (string.IsNullOrEmpty(path) || path.Contains('\\') || path.Contains(':') || path.StartsWith('/')) return false;
        return path.Split('/').All(p => p.Length > 0 && p != "." && p != "..");
    }

    // ------------------------------------------------------------------ packing

    /// <summary>
    /// The world in one zip with its manifest, as <paramref name="kind"/> taken at <paramref name="now"/>.
    /// Null when the world holds nothing but the marker. A file gone between the listing and the read is
    /// left out; any other failure to read throws, and no backup is made.
    /// </summary>
    public static Packed? Pack(string savesDir, string kind, DateTime now)
    {
        var folder = new SaveFolder(savesDir);
        var contents = new List<(string Path, byte[] Bytes)>();
        foreach (string rel in WorldFiles(savesDir))
        {
            byte[] bytes;
            try { bytes = SafeFile.ReadAllBytes(folder.Relative(rel)); }
            catch (FileNotFoundException) { continue; }
            catch (DirectoryNotFoundException) { continue; }
            contents.Add((rel, bytes));
        }
        if (!contents.Any(c => c.Path != SaveFolder.FormatName)) return null;
        return PackContents(contents, null, kind, now);
    }

    /// <summary>Files (by path, '/' between the parts) and, for an entries backup, its empty folders, zipped with their manifest.</summary>
    private static Packed PackContents(List<(string Path, byte[] Bytes)> contents, List<string>? folders, string kind, DateTime now)
    {
        var manifest = new BackupManifest
        {
            Kind = kind,
            Taken = now.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture),
            WrittenBy = WrittenBy,
            Folders = folders,
        };
        foreach (var (path, bytes) in contents)
        {
            manifest.Files.Add(new BackupFile(path, bytes.Length, Sha256Of(bytes)));
            if (CharacterOf(path, bytes) is { } c) manifest.Characters.Add(c);
        }
        manifest.WorldHash = WorldHashOf(manifest.Files);

        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (string folder in folders ?? new List<string>()) zip.CreateEntry(folder);
            foreach (var (path, bytes) in contents)
            {
                var e = zip.CreateEntry(path, CompressionLevel.Optimal);
                e.LastWriteTime = new DateTimeOffset(DateTime.SpecifyKind(now, DateTimeKind.Local));
                using var s = e.Open();
                s.Write(bytes);
            }
            var m = zip.CreateEntry(ManifestName, CompressionLevel.Optimal);
            using (var s = m.Open()) s.Write(manifest.ToBytes());
        }
        return new Packed(ms.ToArray(), manifest);
    }

    /// <summary>
    /// The character a file of <c>characters/</c> holds, for the manifest: a log (<c>&lt;id&gt;.jsonl</c>)
    /// replayed for its name, <c>seq</c> and hash. Null for any other file: a character is its log
    /// (step 6b), and anything else found in <c>characters/</c> is kept in the zip as a file only.
    /// </summary>
    private static BackupCharacter? CharacterOf(string path, byte[] bytes)
    {
        string prefix = SaveFolder.CharactersName + "/";
        if (!path.StartsWith(prefix, StringComparison.Ordinal) || path.IndexOf('/', prefix.Length) >= 0) return null;
        string file = path[prefix.Length..];
        if (file.EndsWith(CharacterLog.Extension, StringComparison.OrdinalIgnoreCase))
        {
            string id = CharacterLog.IdOfPath(file);
            LogReadResult read;
            try { read = LogReader.Read(bytes, id); }
            catch (Exception e) { return new BackupCharacter(id, "", path, Damaged: e.Message); }
            string name = read.State?["Name"] is JString s ? s.Value.TrimEnd() : "";
            return read.Ok
                ? new BackupCharacter(id, name, path, read.Seq, read.Hash)
                : new BackupCharacter(id, name, path, Damaged: read.Corruption!.ToString());
        }
        return null;
    }

    // ------------------------------------------------------------------ checking

    /// <summary><see cref="Verify(byte[], out BackupManifest?)"/> of a zip on disk; a file that will not read is damaged too.</summary>
    public static string? Verify(string zipPath)
    {
        try { return Verify(SafeFile.ReadAllBytes(zipPath), out _); }
        catch (Exception e) { return "it does not read (" + e.Message + ")"; }
    }

    /// <summary>
    /// A backup checked whole before it is trusted: it opens as a zip; it has a manifest of this format;
    /// every entry but the manifest is a world path (<see cref="IsWorldPath"/>) the manifest lists, once,
    /// with that size and SHA-256, and the manifest lists nothing it lacks; the world hash is the hash of
    /// those files; and every character log the manifest gives a hash replays to that <c>seq</c> and hash.
    /// Null when it is sound, else what is wrong.
    /// </summary>
    public static string? Verify(byte[] zipBytes, out BackupManifest? manifest) => Verify(zipBytes, out manifest, entries: false);

    /// <summary>
    /// As <see cref="Verify(byte[], out BackupManifest?)"/>; with <paramref name="entries"/>, a backup of
    /// entries outside the world (<see cref="TakeEntries"/>) is checked too: its files at any safe path,
    /// its empty folders as its manifest lists them. Without it such a backup is refused, as a world.
    /// </summary>
    public static string? Verify(byte[] zipBytes, out BackupManifest? manifest, bool entries)
    {
        manifest = null;
        try
        {
            using var zip = new ZipArchive(new MemoryStream(zipBytes), ZipArchiveMode.Read);
            var entry = zip.GetEntry(ManifestName);
            if (entry == null) return "it has no manifest";
            BackupManifest m;
            try { m = BackupManifest.Parse(ReadEntry(entry)); }
            catch (Exception e) { return "its manifest does not read (" + e.Message + ")"; }
            if (m.Format != BackupManifest.CurrentFormat) return $"its manifest is format {m.Format}, not {BackupManifest.CurrentFormat}";

            var listed = new Dictionary<string, BackupFile>(StringComparer.Ordinal);
            foreach (var f in m.Files)
                if (!listed.TryAdd(f.Path, f)) return $"its manifest names {f.Path} twice";
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var bytesOf = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            foreach (var e in zip.Entries)
            {
                if (e.FullName == ManifestName) continue;
                if (m.Folders != null && !entries) return "it is a backup of files outside the world (the 0.1 files before a conversion), not of a world";
                if (m.Folders != null && e.FullName.EndsWith('/') && m.Folders.Contains(e.FullName, StringComparer.Ordinal) && IsSafePath(e.FullName.TrimEnd('/'))) continue;
                if (m.Folders != null ? !IsSafePath(e.FullName) : !IsWorldPath(e.FullName)) return $"it holds {e.FullName}, which is not a world file";
                if (!seen.Add(e.FullName)) return $"it holds {e.FullName} twice";
                if (!listed.TryGetValue(e.FullName, out var want)) return $"it holds {e.FullName}, which its manifest does not name";
                byte[] bytes = ReadEntry(e);
                if (bytes.Length != want.Bytes || Sha256Of(bytes) != want.Sha256) return $"{e.FullName} is not the file its manifest names (damaged)";
                bytesOf[e.FullName] = bytes;
            }
            foreach (var f in m.Files)
                if (!seen.Contains(f.Path)) return $"{f.Path} is named by its manifest and missing";
            if (WorldHashOf(m.Files) != m.WorldHash) return "its world hash is not its files' (damaged)";
            foreach (var c in m.Characters)
            {
                if (c.Hash == null || !c.File.EndsWith(CharacterLog.Extension, StringComparison.OrdinalIgnoreCase)) continue;
                if (!bytesOf.TryGetValue(c.File, out var log)) return $"{c.File} is named among the characters and missing";
                var read = LogReader.Read(log, CharacterLog.IdOfPath(c.File));
                if (!read.Ok) return $"{c.File} does not replay: {read.Corruption}";
                if (read.Seq != c.Seq || read.Hash != c.Hash) return $"{c.File} replays to seq {read.Seq} hash {read.Hash}, not the manifest's seq {c.Seq} hash {c.Hash}";
            }
            manifest = m;
            return null;
        }
        catch (Exception e) { return "it does not open as a zip (" + e.Message + ")"; }
    }

    /// <summary>The manifest of a backup on disk that checks whole (<see cref="Verify(byte[], out BackupManifest?)"/>); null when it does not, or will not read.</summary>
    public static BackupManifest? VerifiedManifest(string zipPath)
    {
        try { return Verify(SafeFile.ReadAllBytes(zipPath), out var m) == null ? m : null; }
        catch { return null; }
    }

    private static byte[] ReadEntry(ZipArchiveEntry e)
    {
        using var s = e.Open();
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    /// <summary>A backup's manifest, read without checking the files against it; null when it has none that reads.</summary>
    public static BackupManifest? ReadManifest(string zipPath)
    {
        try
        {
            using var zip = ZipFile.OpenRead(zipPath);
            return zip.GetEntry(ManifestName) is { } e ? BackupManifest.Parse(ReadEntry(e)) : null;
        }
        catch { return null; }
    }

    // ------------------------------------------------------------------ writing

    /// <summary>Test seam: called with the name of each step of a backup or a daily sequence as it is done; a throw there stands for a crash at that point.</summary>
    public static Action<string>? FaultAfter { get; set; }

    private static void Step(string what) => FaultAfter?.Invoke(what);

    /// <summary>
    /// A packed world written as <paramref name="path"/>: to <c>path.tmp</c>, flushed to disk, read back
    /// and checked (<see cref="Verify(byte[], out BackupManifest?)"/>, and its world hash the one packed),
    /// then renamed into place and dated <paramref name="now"/>. A check that fails removes the
    /// <c>.tmp</c> and throws; a crash leaves at most the <c>.tmp</c>, which <see cref="CleanTemps"/> removes.
    /// </summary>
    private static void WriteChecked(string path, Packed packed, DateTime now)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + SafeFile.TempSuffix;
        using (var fs = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            fs.Write(packed.Zip, 0, packed.Zip.Length);
            fs.Flush(flushToDisk: true);
        }
        Step("zip written");
        string? wrong = Verify(SafeFile.ReadAllBytes(temp), out var back, entries: packed.Manifest.Folders != null);
        if (wrong == null && back!.WorldHash != packed.Manifest.WorldHash) wrong = "it reads back as another world";
        if (wrong != null)
        {
            try { File.Delete(temp); } catch { }
            throw new IOException($"{temp} did not read back as written: {wrong}; no backup was made");
        }
        Step("zip verified");
        for (int attempt = 1; ; attempt++)
        {
            try { File.Move(temp, path, overwrite: false); break; }
            catch (IOException e) when (attempt < 5 && SafeFile.IsBusy(e)) { Thread.Sleep(40 * attempt); }
            catch (UnauthorizedAccessException) when (attempt < 5) { Thread.Sleep(40 * attempt); }
        }
        try { File.SetLastWriteTime(path, now); } catch { }
        Step("renamed");
    }

    /// <summary>The file a backup of <paramref name="kind"/> taken at <paramref name="now"/> goes to: its stamp, a second later for each one already there.</summary>
    private static string FreeName(string savesDir, string kind, DateTime now)
    {
        string dir = DirOf(savesDir);
        for (int s = 0; ; s++)
        {
            string p = Path.Combine(dir, kind + "-" + now.AddSeconds(s).ToString(StampFormat, CultureInfo.InvariantCulture) + ZipExtension);
            if (!File.Exists(p) && !File.Exists(p + SafeFile.TempSuffix)) return p;
        }
    }

    /// <summary>Whether <paramref name="what"/> may name an event kind: lower-case letters, digits and inner hyphens.</summary>
    public static bool IsEventWhat(string what) =>
        what.Length is > 0 and <= 40 && what.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-')
        && what[0] != '-' && what[^1] != '-';

    /// <summary>
    /// An event backup, <c>before-&lt;what&gt;-stamp.zip</c>, of the world as it is: checked and in place
    /// before this returns, then the kind pruned to its last <see cref="KeepEachEvent"/>. Null when the
    /// world holds nothing to keep. Throws when it could not be made, so that the caller changes nothing.
    /// </summary>
    public static BackupInfo? TakeEvent(string savesDir, string what, DateTime now)
    {
        if (!IsEventWhat(what)) throw new ArgumentException($"\"{what}\" is not an event backup's kind");
        string kind = EventPrefix + what;
        var packed = Pack(savesDir, kind, now);
        if (packed == null) return null;
        string path = FreeName(savesDir, kind, now);
        WriteChecked(path, packed, now);
        Prune(savesDir, path);
        return Info(path);
    }

    /// <summary>
    /// An event backup, <c>before-&lt;what&gt;-stamp.zip</c> in <paramref name="savesDir"/>'s <c>backups/</c>, of
    /// entries that are not the world: <paramref name="entries"/> (files, and folders with everything in
    /// them, relative to the saves folder with '/' between the parts; links and junctions not followed;
    /// an empty folder kept as a folder). Before the conversion of 0.1 saves (7.3 step 1), which zips
    /// 0.1's own files before any of them moves. Checked as every backup is before it is in place, its
    /// manifest saying its folders (<see cref="BackupManifest.Folders"/>), so it is never restored as a
    /// world; pruned with its kind's last <see cref="KeepEachEvent"/>. Throws when it could not be made.
    /// </summary>
    public static BackupInfo TakeEntries(string savesDir, string what, IEnumerable<string> entries, DateTime now)
    {
        if (!IsEventWhat(what)) throw new ArgumentException($"\"{what}\" is not an event backup's kind");
        string kind = EventPrefix + what;
        var files = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var folders = new SortedSet<string>(StringComparer.Ordinal);
        var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false };
        foreach (string rel in entries)
        {
            string full = new SaveFolder(savesDir).Relative(rel);
            if (File.Exists(full)) files[rel] = full;
            else if (Directory.Exists(full))
            {
                foreach (string f in Directory.EnumerateFiles(full, "*", options))
                    files[Path.GetRelativePath(savesDir, f).Replace('\\', '/')] = f;
                foreach (string d in Directory.EnumerateDirectories(full, "*", options).Append(full))
                    if (!Directory.EnumerateFileSystemEntries(d).Any()) folders.Add(Path.GetRelativePath(savesDir, d).Replace('\\', '/') + "/");
            }
        }
        var contents = new List<(string Path, byte[] Bytes)>();
        foreach (var (rel, full) in files)
        {
            using var src = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var buffer = new MemoryStream();
            src.CopyTo(buffer);
            contents.Add((rel, buffer.ToArray()));
        }
        var packed = PackContents(contents, folders.ToList(), kind, now);
        string path = FreeName(savesDir, kind, now);
        WriteChecked(path, packed, now);
        Prune(savesDir, path);
        return Info(path)!;
    }

    // ------------------------------------------------------------------ listing and pruning

    /// <summary>What a backup's file name says: its kind and stamp; null for any other file.</summary>
    public static (string Kind, DateTime Taken)? ParseName(string fileName)
    {
        if (!fileName.EndsWith(ZipExtension, StringComparison.Ordinal)) return null;
        string stem = fileName[..^ZipExtension.Length];
        if (stem.Length < StampFormat.Length + 2 || stem[^(StampFormat.Length + 1)] != '-') return null;
        string kind = stem[..^(StampFormat.Length + 1)];
        if (!DateTime.TryParseExact(stem[^StampFormat.Length..], StampFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var taken)) return null;
        if (kind == DailyKind) return (kind, taken);
        if (kind.StartsWith(EventPrefix, StringComparison.Ordinal) && IsEventWhat(kind[EventPrefix.Length..])) return (kind, taken);
        return null;
    }

    private static BackupInfo? Info(string path)
    {
        if (ParseName(Path.GetFileName(path)) is not var (kind, taken)) return null;
        var fi = new FileInfo(path);
        if (!fi.Exists) return null;
        // the time it was last found current: its file's date, set when it was written or found the
        // same as the world (Daily), never earlier than its stamp
        DateTime check = fi.LastWriteTime > taken ? fi.LastWriteTime : taken;
        return new BackupInfo(path, kind, taken, check, fi.Length);
    }

    /// <summary>Every backup in <c>backups/</c>, daily and event, newest first (by the stamp in the name).</summary>
    public static List<BackupInfo> List(string savesDir)
    {
        var found = new List<BackupInfo>();
        string dir = DirOf(savesDir);
        try
        {
            if (!Directory.Exists(dir)) return found;
            foreach (string f in Directory.GetFiles(dir, "*" + ZipExtension))
                if (Info(f) is { } i) found.Add(i);
        }
        catch { }
        return found.OrderByDescending(b => b.Taken).ThenByDescending(b => b.Name, StringComparer.Ordinal).ToList();
    }

    /// <summary>The daily backups, newest first.</summary>
    public static List<BackupInfo> Dailies(string savesDir) => List(savesDir).Where(b => b.IsDaily).ToList();

    /// <summary>
    /// The keeping rule: the <see cref="KeepDaily"/> newest daily backups, and the
    /// <see cref="KeepEachEvent"/> newest of each event kind; the rest deleted. The paths deleted.
    /// <paramref name="justMade"/>, the backup just written, is always kept and counted among them:
    /// its stamp is not always the newest (a clock put back, or several in one second, which go a
    /// second on to a name that may be free again once the oldest of the kind is gone).
    /// </summary>
    public static List<string> Prune(string savesDir, string? justMade = null)
    {
        var gone = new List<string>();
        bool Made(BackupInfo b) => justMade != null && string.Equals(Path.GetFullPath(b.Path), Path.GetFullPath(justMade), StringComparison.OrdinalIgnoreCase);
        foreach (var group in List(savesDir).GroupBy(b => b.Kind))
        {
            int keep = group.Key == DailyKind ? KeepDaily : KeepEachEvent;
            if (group.Any(Made)) keep--;
            foreach (var b in group.Where(b => !Made(b)).Skip(keep))
            {
                try { File.Delete(b.Path); gone.Add(b.Path); } catch { }
            }
        }
        return gone;
    }

    /// <summary>The <c>.zip.tmp</c> files a crash left in <c>backups/</c>, removed: none of them was ever a backup.</summary>
    public static List<string> CleanTemps(string savesDir)
    {
        var gone = new List<string>();
        string dir = DirOf(savesDir);
        try
        {
            if (!Directory.Exists(dir)) return gone;
            foreach (string f in Directory.GetFiles(dir, "*" + ZipExtension + SafeFile.TempSuffix))
            {
                try { File.Delete(f); gone.Add(f); } catch { }
            }
        }
        catch { }
        return gone;
    }

    // ------------------------------------------------------------------ restoring

    /// <summary>
    /// The world put back as the backup <paramref name="zipPath"/> has it (8, Restore): the zip checked
    /// whole (a damaged one throws and nothing changes); with <paramref name="keepFirst"/>, a <c>before-restore</c>
    /// event backup of the world as it is (one that cannot be made throws and nothing changes; the game editor
    /// takes none, the owner's call of 2026-11-29); every file of the zip written at
    /// its path (SafeFile); and only then the world files the zip does not have removed. For the main
    /// menu and the game editor, never with a game running on the world.
    /// </summary>
    public static RestoreResult Restore(string savesDir, string zipPath, DateTime now, bool keepFirst = true)
    {
        byte[] bytes = SafeFile.ReadAllBytes(zipPath);
        if (Verify(bytes, out var manifest) is { } wrong) throw new InvalidDataException($"{Path.GetFileName(zipPath)}: {wrong}; nothing was restored");
        var before = keepFirst ? TakeEvent(savesDir, Events.Restore, now) : null;
        Step("restore backed up");

        var folder = new SaveFolder(savesDir);
        var written = new List<string>();
        using (var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read))
            foreach (var f in manifest!.Files)
            {
                SafeFile.WriteAllBytes(folder.Relative(f.Path), ReadEntry(zip.GetEntry(f.Path)!));
                written.Add(f.Path);
                Step("restored " + f.Path);
            }

        var keep = new HashSet<string>(written, StringComparer.OrdinalIgnoreCase);   // case ignored: a file written in place under another case of its name is never removed
        var removed = new List<string>();
        foreach (string rel in WorldFiles(savesDir))
        {
            if (keep.Contains(rel)) continue;
            try { File.Delete(folder.Relative(rel)); removed.Add(rel); } catch { }
        }
        return new RestoreResult(before, written, removed);
    }
}
