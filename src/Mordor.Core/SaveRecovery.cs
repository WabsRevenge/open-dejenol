namespace Mordor.Core;

/// <summary>
/// What the saves' handling has to tell the player and crash.log. A port necessity, as
/// <see cref="SafeFile"/> is: the original has no such file to lose.
///
/// A character's save is its log (Storage.CharacterFiles): a corrupted one, and one that waits for
/// the Save Tool, is never loaded or written, and the player is told at the main menu
/// (<see cref="TakeNotices"/>), as of a world file set aside (Storage.WorldFiles, <see cref="Tell"/>).
/// The last good copies this class kept of each character before the logs (<c>recovery/last-good</c>)
/// are retired: a crash costs at most the record being written, and a torn one is set aside in
/// <c>recovery/damaged</c> (docs/design/SAVES-0.2.md 4.10).
///
/// A file that cannot be opened because something else has it at that moment - a mod moving its own
/// file over, a virus scanner - is tried again (<see cref="SafeFile.ReadAllText"/>) and, still held,
/// is said in crash.log and left out of that one list (<see cref="Busy"/>): no damage is known of it,
/// and the player is shown no box. Only a log in <c>characters/</c> is ever taken for a character
/// (<see cref="MayBeCharacter"/>).
/// </summary>
public static class SaveRecovery
{
    public const string DamagedDir = SaveFolder.DamagedName;

    /// <summary>crash.log, set by the program.</summary>
    public static Action<string>? Log { get; set; }

    private static readonly object Gate = new();
    private static readonly List<string> Notices = new();
    /// <summary>A file in use is said once a run for each state of it, as a damaged one is.</summary>
    private static readonly HashSet<string> ReportedBusy = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>The mods' own files in the saves folder (<see cref="ModDataFiles"/>), by name.</summary>
    private static readonly HashSet<string> ModFiles = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Files in the saves folder that a mod keeps for itself - the DPS Meter's dpsmeter.json, the
    /// Kaizen mod's kaizen.json - as its mod.json names them (<c>dataFiles</c>, read by the mod host
    /// for every mod found, on or off). Never characters: one that will not read is no damaged save,
    /// and the save journal does not count its writes (<see cref="IsModFile"/>). Bare names only.
    /// </summary>
    public static void ModDataFiles(IEnumerable<string> names)
    {
        lock (Gate)
            foreach (string n in names)
                if (!string.IsNullOrWhiteSpace(n) && Path.GetFileName(n) == n) ModFiles.Add(n.Trim());
    }

    /// <summary>Whether a mod has said this file is its own (<see cref="ModDataFiles"/>).</summary>
    public static bool IsModFile(string path)
    {
        string name = Path.GetFileName(path);
        lock (Gate) return ModFiles.Contains(name);
    }

    /// <summary>
    /// Whether a file that will not read as a character may be one: in 0.2 every log (<c>*.jsonl</c>) in
    /// <c>characters/</c>, where nothing else ever lives (docs/design/SAVES-0.2.md 3), and nothing else.
    /// </summary>
    public static bool MayBeCharacter(string path)
    {
        string name = Path.GetFileName(path);
        string? dir = Path.GetFileName(Path.GetDirectoryName(path) ?? "");
        return name.EndsWith(SaveFolder.CharacterExtension, StringComparison.OrdinalIgnoreCase)
            && string.Equals(dir, SaveFolder.CharactersName, StringComparison.OrdinalIgnoreCase)
            && !IsModFile(name);
    }

    /// <summary>
    /// A file that could not be read because something else had it open (<see cref="SafeFile.IsBusy"/>),
    /// still so after the read's retries: no damage is known of it, so nothing is put back and the
    /// player is not told. It is said in crash.log, once a run for each state of the file, and the
    /// list it was being read for goes without it this time.
    /// </summary>
    public static void Busy(string path, Exception why)
    {
        bool first;
        lock (Gate) first = ReportedBusy.Add(path + "|" + SafeStamp(path));
        if (first)
            Log?.Invoke($"save file {path} was in use by something else and could not be read just now "
                      + $"({why.GetType().Name}: {why.Message}); it is left out of this list, not taken for damaged");
    }

    private static string SafeStamp(string path)
    {
        try { var f = new FileInfo(path); return f.Length + "@" + f.LastWriteTimeUtc.Ticks; }
        catch { return ""; }
    }

    private static void Notice(string text)
    {
        lock (Gate) Notices.Add(text);
    }

    /// <summary>A box for the player at the main menu, from elsewhere in the saves' handling (a world file set aside: Storage.WorldFiles).</summary>
    public static void Tell(string text) => Notice(text);

    /// <summary>What the player has not been told yet, taken: the menu shows each in a box.</summary>
    public static List<string> TakeNotices()
    {
        lock (Gate)
        {
            var all = new List<string>(Notices);
            Notices.Clear();
            return all;
        }
    }
}
