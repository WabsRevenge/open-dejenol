using Mordor.Core.Storage.Log;

namespace Mordor.Core.Storage.Tool;

/// <summary>
/// A character's state in the Save Tool's list (docs/design/SAVES-0.2.md 7.4, 10.2), the worst first
/// when several hold: a corrupted log, then a file that is no character's, then a name that must
/// change, then a review. Anything but <see cref="Ok"/> keeps the game from loading or writing it.
/// </summary>
public enum ToolCharacterStatus
{
    Ok,
    /// <summary>Set by the converter (<c>Review</c>): to be looked at, then cleared, in the tool.</summary>
    Review,
    /// <summary>Its name breaks the name rules, is not stored cleaned, or is another's ignoring case.</summary>
    NeedsRename,
    /// <summary>A file in <c>characters/</c> that is not a character's log, or a log with no name.</summary>
    Unreadable,
    /// <summary>The log does not replay (4.6): neither loaded nor written by the game.</summary>
    CorruptLog,
}

/// <summary>One file of <c>characters/</c> as the tool lists it.</summary>
public sealed class ToolCharacter
{
    /// <summary>The id: the file's name without <c>.jsonl</c> (for an unreadable file, its name).</summary>
    public string Id { get; init; } = "";
    /// <summary>The file's path inside the world: <c>characters/k7m2q9x4h1za.jsonl</c>.</summary>
    public string File { get; init; } = "";
    /// <summary>The name the character holds (the last good record's for a corrupted log); "" when none.</summary>
    public string Name { get; init; } = "";
    public ToolCharacterStatus Status { get; set; }
    /// <summary>Why the status is what it is, one line each, for the list and the CLI.</summary>
    public List<string> Reasons { get; } = new();
    /// <summary>The <c>Review</c> text, when set.</summary>
    public string? Review { get; init; }
    /// <summary>The replay of the log; null for a file that is not a log.</summary>
    public LogReadResult? Log { get; init; }
    /// <summary>The character after the last good record; null when none read.</summary>
    public JObject? State => Log?.State;
    /// <summary>The records read.</summary>
    public int Records => Log?.Entries.Count ?? 0;
    /// <summary>When the last good record was written, UTC; null when none.</summary>
    public DateTime? LastSaved => Log is { Entries.Count: > 0 } l ? l.Entries[^1].Time : null;

    /// <summary>"OK", "needs rename", "review", "unreadable", "corrupted log": the list's words.</summary>
    public string StatusText => Words(Status);

    public static string Words(ToolCharacterStatus s) => s switch
    {
        ToolCharacterStatus.Ok => "OK",
        ToolCharacterStatus.Review => "review",
        ToolCharacterStatus.NeedsRename => "needs rename",
        ToolCharacterStatus.Unreadable => "unreadable",
        ToolCharacterStatus.CorruptLog => "corrupted log",
        _ => s.ToString(),
    };

    /// <summary>Whether a name of the world's, for the name check: anything with a name holds it, the held-back ones too (6.2).</summary>
    public bool HoldsName => Name.Length > 0;

    public override string ToString() => $"{Id} {Name} ({StatusText})";

    /// <summary>
    /// Every file of <c>characters/</c> in the snapshot, read and given its status: each log replayed
    /// (<see cref="LogReader"/>, nothing written), its name held to the name rules and to every other
    /// character's name (<see cref="NameRules.Same"/>), its <c>Review</c> read. By name.
    /// </summary>
    public static List<ToolCharacter> ListAll(WorldSnapshot world)
    {
        var list = new List<ToolCharacter>();
        foreach (var (path, bytes) in world.Under(SaveFolder.CharactersName))
        {
            string file = path[(SaveFolder.CharactersName.Length + 1)..];
            if (file.Contains('/'))
            {
                list.Add(Unreadable(path, file, "a folder inside characters/, where only character logs belong"));
                continue;
            }
            if (file.EndsWith(SafeFile.TempSuffix, StringComparison.Ordinal)) continue;   // a write cut short: the check notes it
            if (!file.EndsWith(CharacterLog.Extension, StringComparison.Ordinal))
            {
                list.Add(Unreadable(path, file, $"not a character log (characters/<id>{CharacterLog.Extension})"));
                continue;
            }
            string id = file[..^CharacterLog.Extension.Length];
            if (!CharacterId.IsValid(id))
            {
                list.Add(Unreadable(path, file, $"\"{id}\" is not a character id (twelve of {CharacterId.Alphabet})"));
                continue;
            }
            var read = LogReader.Read(bytes, id);
            string name = read.State?["Name"] is JString n ? n.Value : "";
            string? review = read.State?["Review"] is JString { Value.Length: > 0 } r ? r.Value : null;
            var c = new ToolCharacter { Id = id, File = path, Name = name, Review = review, Log = read };
            if (!read.Ok)
            {
                c.Status = ToolCharacterStatus.CorruptLog;
                c.Reasons.Add("its log is corrupted at " + read.Corruption);
            }
            else if (name.Length == 0)
            {
                c.Status = ToolCharacterStatus.Unreadable;
                c.Reasons.Add("its log holds no name");
            }
            if (read.Torn != null) c.Reasons.Add($"its last line was cut short ({read.Torn.Reason}); the game sets it aside at the next load");
            list.Add(c);
        }

        // the names: each to the rules, then to every other name held
        foreach (var c in list.Where(c => c.HoldsName))
        {
            var (clean, problem) = NameRules.Clean(c.Name);
            if (problem != NameProblem.None) Rename(c, NameRules.Box(problem).Text);
            else if (!string.Equals(clean, c.Name, StringComparison.Ordinal))
                Rename(c, "its name is not stored in the cleaned form (NFC, no spaces at the ends)");
        }
        foreach (var g in list.Where(c => c.HoldsName).GroupBy(c => NameRules.Key(c.Name), StringComparer.Ordinal).Where(g => g.Count() > 1))
            foreach (var c in g)
                Rename(c, "the same name as " + string.Join(", ", g.Where(o => o != c).Select(o => $"{o.Name} ({o.Id})")) + ", ignoring case");
        foreach (var c in list.Where(c => c.Review != null))
        {
            c.Reasons.Add("Review: " + c.Review);
            if (c.Status == ToolCharacterStatus.Ok) c.Status = ToolCharacterStatus.Review;
        }
        // by name, as the game's lists show them; a file with no name after the rest
        return list.OrderBy(c => c.HoldsName ? 0 : 1).ThenBy(c => NameRules.Key(c.Name), StringComparer.Ordinal)
                   .ThenBy(c => c.Id, StringComparer.Ordinal).ToList();
    }

    private static void Rename(ToolCharacter c, string why)
    {
        c.Reasons.Add(why);
        if (c.Status is ToolCharacterStatus.Ok or ToolCharacterStatus.Review) c.Status = ToolCharacterStatus.NeedsRename;
    }

    private static ToolCharacter Unreadable(string path, string file, string why)
    {
        var c = new ToolCharacter { Id = file, File = path, Status = ToolCharacterStatus.Unreadable };
        c.Reasons.Add(why);
        return c;
    }
}
