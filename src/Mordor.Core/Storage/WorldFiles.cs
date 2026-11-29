using Mordor.Core.Storage.Binary;

namespace Mordor.Core.Storage;

/// <summary>
/// How every binary file in <c>world/</c> is read and written (docs/design/SAVES-0.2.md 5.1, 5.3), so
/// that a file that will not read is never replaced by an empty one (problem 6 of section 1.3: the
/// automap, the Hall, the guildmasters, the roster and the pens all answered a bad file with an empty
/// object, which the next save wrote over it).
///
/// <list type="bullet">
/// <item>A missing file is simply empty, as it always was.</item>
/// <item>A file held by something else past the read's retries (<see cref="SafeFile.IsBusy"/>) is not
/// damage: it is said in crash.log, and the object read is <b>read-only</b> - its owner does not
/// save it - so the good file stays as it is.</item>
/// <item>A file whose magic, length or checksum is wrong, or that does not parse
/// (<see cref="SaveFileDamagedException"/>), is <b>damaged</b>: it is moved to
/// <c>recovery/damaged/</c> with a time stamp, its <c>.prev</c> copied beside it, the player is told
/// (<see cref="SaveRecovery.TakeNotices"/>, shown by the main menu, as a damaged character is) and
/// crash.log has why. For the rest of the run the path is refused to every write
/// (<see cref="IsHeld"/>), and every load of it is read-only: nothing this run writes an empty file
/// where it was. The next start finds no file there and begins it afresh; what it held is in
/// <c>recovery/damaged/</c>.</item>
/// <item>A file a newer version wrote (<see cref="SaveFileTooNewException"/>) is read-only and left
/// where it is, said in crash.log and to the player; the title refuses such a folder anyway
/// (<see cref="SaveFormat.TooNew"/>), so only a file copied in by hand gets here.</item>
/// </list>
/// Writes go through <see cref="SafeFile.WriteKeepingPrevious"/>: temp, flush, and a replace that keeps
/// the version before as <c>&lt;file&gt;.prev</c>.
/// </summary>
public static class WorldFiles
{
    private static readonly object Gate = new();
    /// <summary>The world files of this run that are not to be written: set aside as damaged, or too new. Full paths.</summary>
    private static readonly HashSet<string> Held = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The clock a set-aside file's time stamp is read from; a test may put another.</summary>
    public static Func<DateTime> Now { get; set; } = () => DateTime.Now;

    private static string Full(string path)
    {
        try { return Path.GetFullPath(path); } catch { return path; }
    }

    /// <summary>Whether this world file is not to be written for the rest of the run: it was set aside as damaged, or is a newer version's.</summary>
    public static bool IsHeld(string path)
    {
        lock (Gate) return Held.Contains(Full(path));
    }

    /// <summary>For the tests: every held path let go, as at a new start.</summary>
    public static void Forget()
    {
        lock (Gate) Held.Clear();
    }

    /// <summary>
    /// One world file read: <paramref name="decode"/> on its bytes, or <paramref name="empty"/> when
    /// there is none, or when it is busy, damaged or too new - and then <paramref name="readOnly"/> says
    /// the object must not be saved over it. <paramref name="what"/> names the file to the player ("the
    /// Library"). Never throws.
    /// </summary>
    public static T Read<T>(string path, Func<byte[], T> decode, Func<T> empty, string what, out bool readOnly)
    {
        readOnly = false;
        if (IsHeld(path)) { readOnly = true; return empty(); }
        byte[] bytes;
        try
        {
            if (!File.Exists(path)) return empty();
            bytes = SafeFile.ReadAllBytes(path);
        }
        catch (Exception ex)
        {
            // in use, or unreadable for now: no damage known of it, so it is left alone and not written this time
            readOnly = true;
            SafeFile.Log?.Invoke($"world file {path} could not be read just now ({ex.GetType().Name}: {ex.Message}); "
                               + "it is left as it is and not written to this time");
            return empty();
        }
        try { return decode(bytes); }
        catch (SaveFileTooNewException ex)
        {
            readOnly = true;
            lock (Gate) Held.Add(Full(path));
            SafeFile.Log?.Invoke($"world file {path} is from a newer version of OpenDejenol ({ex.Message}); it is not read or written");
            SaveRecovery.Tell($"The saved file \"{Relative(path)}\" ({what}) is from a newer version of OpenDejenol, so this one "
                            + "cannot read it. It has been left as it is and will not be written to.");
            return empty();
        }
        catch (Exception ex)
        {
            readOnly = true;
            SetAside(path, ex, what);
            return empty();
        }
    }

    /// <summary>
    /// A world file that would not read: moved to <c>recovery/damaged/</c> (its <c>.prev</c> copied
    /// beside it), held for the rest of the run, said in crash.log and to the player. A file that cannot
    /// be moved stays where it is, still held, so nothing writes over it either way.
    /// </summary>
    private static void SetAside(string path, Exception why, string what)
    {
        lock (Gate) Held.Add(Full(path));
        var folder = FolderOf(path);
        string? aside = null;
        try
        {
            if (folder != null)
            {
                aside = folder.DamagedWorldCopyOf(path, Now());
                Directory.CreateDirectory(Path.GetDirectoryName(aside)!);
                for (int n = 2; File.Exists(aside); n++) aside = Path.ChangeExtension(aside, null) + "-" + n + SaveFolder.WorldExtension;
                string prev = path + SaveFolder.PreviousSuffix;
                if (File.Exists(prev)) File.Copy(prev, aside + SaveFolder.PreviousSuffix, overwrite: false);
                File.Move(path, aside);
                SaveJournal.SetAside(path, aside);
            }
        }
        catch (Exception e)
        {
            SafeFile.Log?.Invoke($"world file {path} could not be set aside: {e.GetType().Name}: {e.Message}");
            aside = null;
        }
        SafeFile.Log?.Invoke($"world file {path} could not be read: {why.GetType().Name}: {why.Message}"
                           + (aside != null ? $"; set aside as {aside}" : "; left where it is") + ", and not written to again this run");
        string prevNote = aside != null && File.Exists(aside + SaveFolder.PreviousSuffix)
            ? " Its copy from the save before is beside it (the file ending in .prev)."
            : "";
        SaveRecovery.Tell($"The saved file \"{Relative(path)}\" ({what}) could not be read. "
                        + (aside != null
                            ? $"It has been set aside in the saves folder's \"{SaveFolder.RecoveryName}/{SaveFolder.DamagedName}\" folder.{prevNote}"
                            : "It has been left where it is.")
                        + $"\n\nNothing will be written over it while the game runs; the game goes on without what it held."
                        + " What went wrong is in crash.log - please attach both files to a bug report.");
    }

    /// <summary>
    /// One world file written, unless it is held (<see cref="IsHeld"/>) or <paramref name="readOnly"/>:
    /// then nothing is written and false comes back. Throws as <see cref="SafeFile.WriteKeepingPrevious"/> does.
    /// </summary>
    public static bool Write(string path, byte[] bytes, bool readOnly = false)
    {
        if (readOnly || IsHeld(path)) return false;
        SafeFile.WriteKeepingPrevious(path, bytes);
        return true;
    }

    /// <summary>
    /// Every world file in <paramref name="savesDir"/> read once, as the game will read it, and nothing
    /// kept: one that will not read is set aside and said now (at the title, before the menu shows its
    /// notices), not first found mid-game. Never throws.
    /// </summary>
    public static void CheckAll(string savesDir)
    {
        try
        {
            var f = new SaveFolder(savesDir);
            void Check<T>(string path, Func<byte[], T> decode, string what) => Read(path, decode, () => default!, what, out _);
            Check(f.RosterFile, RosterCodec.Decode, "the roster");
            Check(f.PartiesFile, PartiesCodec.Decode, "the remembered parties");
            Check(f.WorldStateFile, WorldCodec.Decode, "the deepest level reached");
            Check(f.LibraryFile, LibraryCodec.Decode, "the Library");
            Check(f.RecordsFile, RecordsCodec.Decode, "the Hall of Records");
            Check(f.StoreFile, StoreCodec.Decode, "the General Store's shelves");
            Check(f.ConfinementFile, ConfinementCodec.Decode, "the Confinement's pens");
            Check(f.GuildmastersFile, GuildmastersCodec.Decode, "the guildmasters");
            Check(f.GuildLogFile, GuildLogCodec.Decode, "the guild log");
            foreach (var (level, file) in f.AutomapLevelFiles())
                Check(file, b => AutomapLevelCodec.Decode(b, new SharedMap(), level), $"the automap of level {level}");
            foreach (var (level, file) in f.DungeonLevelFiles())
                Check(file, b => { DungeonLevelCodec.Decode(b, new DungeonState(), level); return true; }, $"the rooms of level {level}");
        }
        catch { }
    }

    /// <summary>The saves folder a world file is in: the folder above <c>world/</c> (or above <c>world/automap</c> and <c>world/dungeon</c>).</summary>
    private static SaveFolder? FolderOf(string path)
    {
        try
        {
            string? dir = Path.GetDirectoryName(Full(path));
            while (dir != null)
            {
                if (string.Equals(Path.GetFileName(dir), SaveFolder.WorldName, StringComparison.OrdinalIgnoreCase))
                    return Path.GetDirectoryName(dir) is string s ? new SaveFolder(s) : null;
                dir = Path.GetDirectoryName(dir);
            }
        }
        catch { }
        return null;
    }

    /// <summary>The file as the player sees it in the saves folder: <c>world/library.bin</c>.</summary>
    private static string Relative(string path)
    {
        var folder = FolderOf(path);
        try { return folder != null ? Path.GetRelativePath(Full(folder.Dir), Full(path)).Replace('\\', '/') : Path.GetFileName(path); }
        catch { return Path.GetFileName(path); }
    }
}
