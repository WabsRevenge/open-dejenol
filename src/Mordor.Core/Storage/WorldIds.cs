namespace Mordor.Core.Storage;

/// <summary>
/// Characters by id, for the world files that refer to them by id - the roster, the remembered
/// parties, the guildmasters (docs/design/SAVES-0.2.md 3.2) - while a character is still its 0.1
/// JSON file in <c>characters/</c>, named by its name.
///
/// <b>The bridge until step 6b</b>, which makes each character the log <c>characters/&lt;id&gt;.jsonl</c>
/// whose name is its id. Until then a character's id is the <c>Id</c> field of its file
/// (<see cref="Character.Id"/>, written when it is not null): given at creation (<see cref="New"/>),
/// and to a file that has none - one put there by hand, or saved before it had one - the first time
/// it is read or saved in a run (<see cref="Ensure"/>), the same one for the rest of that run
/// (<see cref="ForName"/>), so the roster and the parties written meanwhile find it again; its next
/// save puts it in the file. The world's own code keeps asking by name, as 0.1's did, and this
/// answers the id - and back - from the files in <c>characters/</c> (<see cref="Index"/>).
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
        var taken = new HashSet<string>(Index(savesDir).Select(e => e.Id), StringComparer.Ordinal);
        lock (Gate) foreach (string id in ThisRun.Values) taken.Add(id);
        return CharacterIdSource.Default.Next(taken.Contains);
    }

    /// <summary>One character file in <c>characters/</c>: the file, the character's id and its name.</summary>
    public readonly record struct Entry(string File, string Id, string Name);

    /// <summary>
    /// Every character file in <c>characters/</c> that reads with a name, with its id (the file's, or the
    /// one this run gives it). Read only (<see cref="Character.ReadRaw"/>); a file that will not read is
    /// left out, as the lists leave it out.
    /// </summary>
    public static List<Entry> Index(string savesDir)
    {
        var found = new List<Entry>();
        string[] files;
        try { files = new SaveFolder(savesDir).CharacterCandidates(); }
        catch { return found; }
        foreach (string f in files.OrderBy(f => f, StringComparer.Ordinal))
        {
            try
            {
                var c = Character.ReadRaw(f);
                if (string.IsNullOrWhiteSpace(c.Name)) continue;
                found.Add(new Entry(f, CharacterId.IsValid(c.Id) ? c.Id! : ForName(c.Name), c.Name));
            }
            catch { }
        }
        return found;
    }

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
