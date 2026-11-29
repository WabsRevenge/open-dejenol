namespace Mordor.Core.Storage;

/// <summary>
/// Characters by id, for the world files that refer to them by id - the roster, the remembered
/// parties, the guildmasters (docs/design/SAVES-0.2.md 3.2) - and the world's own code, which still
/// asks by name, as 0.1's did.
///
/// A character's id is the name of its log, <c>characters/&lt;id&gt;.jsonl</c>, and its first line's
/// <c>Id</c> (Storage.CharacterFiles): drawn at creation (<see cref="New"/>) and never changed. The
/// index (<see cref="Index"/>) is read from the logs. What is left of the bridge step 6a had, for
/// characters whose files carried no id, is <see cref="Ensure"/> for a character made in memory and
/// never saved (a check's, an import's before it is written): it is given an id for its name for the
/// rest of the run (<see cref="ForName"/>), the one its first save names its log by, so a roster
/// written meanwhile finds it again.
/// </summary>
public static class WorldIds
{
    private static readonly object Gate = new();
    /// <summary>The ids given this run to characters whose files had none, by name (right-trimmed, case ignored, as Roster compares names).</summary>
    private static readonly Dictionary<string, string> ThisRun = new(StringComparer.OrdinalIgnoreCase);

    private static string Key(string name) => name.TrimEnd();

    /// <summary>
    /// The id this run gives the character called <paramref name="name"/> whose file has none: drawn
    /// once (<see cref="CharacterIdSource.Default"/>), the same afterwards.
    /// </summary>
    public static string ForName(string name)
    {
        lock (Gate)
        {
            if (ThisRun.TryGetValue(Key(name), out var id)) return id;
            id = CharacterIdSource.Default.Next(t => ThisRun.ContainsValue(t));
            ThisRun[Key(name)] = id;
            return id;
        }
    }

    /// <summary>The character's id: its own when it has a well-formed one, else the one this run gives its name (<see cref="ForName"/>), put on it.</summary>
    public static string Ensure(Character c)
    {
        if (!CharacterId.IsValid(c.Id)) c.Id = ForName(c.Name);
        return c.Id!;
    }

    /// <summary>A name let go of (a character deleted): a new one of the name is drawn a new id, never the old one's.</summary>
    public static void Forget(string name)
    {
        lock (Gate) ThisRun.Remove(Key(name));
    }

    /// <summary>For the tests: every id given this run forgotten, as at a new start.</summary>
    public static void ForgetAll()
    {
        lock (Gate) ThisRun.Clear();
    }

    /// <summary>A new character's id, at creation: drawn afresh, none a character in <paramref name="savesDir"/> or this run already has.</summary>
    public static string New(string savesDir)
    {
        var taken = new HashSet<string>(StringComparer.Ordinal);
        try { foreach (string f in new SaveFolder(savesDir).CharacterCandidates()) taken.Add(Log.CharacterLog.IdOfPath(f)); } catch { }
        lock (Gate) foreach (string id in ThisRun.Values) taken.Add(id);
        return CharacterIdSource.Default.Next(taken.Contains);
    }

    /// <summary>One character file in <c>characters/</c>: the file, the character's id and its name.</summary>
    public readonly record struct Entry(string File, string Id, string Name);

    /// <summary>
    /// Every character log in <c>characters/</c> that holds a name, with its id (its file's name),
    /// held-back and corrupted logs among them when their name could be read (Storage.CharacterFiles.Names).
    /// Read only.
    /// </summary>
    public static List<Entry> Index(string savesDir) =>
        CharacterFiles.Names(savesDir).Select(e => new Entry(e.File, e.Id, e.Name)).ToList();

    /// <summary>The id of the character called <paramref name="name"/> in the index (names compared as Roster compares them), or null.</summary>
    public static string? IdOf(List<Entry> index, string name) =>
        index.FirstOrDefault(e => string.Equals(e.Name.TrimEnd(), name.TrimEnd(), StringComparison.OrdinalIgnoreCase)).Id;

    /// <summary>The entry of the character with id <paramref name="id"/> in the index, or null.</summary>
    public static Entry? Of(List<Entry> index, string id)
    {
        foreach (var e in index) if (e.Id == id) return e;
        return null;
    }
}
