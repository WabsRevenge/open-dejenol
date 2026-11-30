using Mordor.Core.Storage.Log;

namespace Mordor.Core.Storage.Tool;

/// <summary>
/// A character's state in the game editor's list (docs/design/SAVES-0.2.md 7.4, 10.2; the owner's words,
/// 2026-11-29), the worst first when several hold. Anything but <see cref="Ok"/> stops the game at its
/// start (<see cref="CharacterFiles.StartProblems"/>).
/// </summary>
public enum ToolCharacterStatus
{
    Ok,
    /// <summary>A 0.1 character's file (<c>&lt;name&gt;.json</c>) in <c>characters/</c>: the tool's Upgrade makes it a 0.2 log.</summary>
    V01,
    /// <summary>A 0.2 character whose name breaks the name rules, is not stored cleaned, or is another's ignoring case.</summary>
    NameClash,
    /// <summary>A log that does not replay (4.6), or a file in <c>characters/</c> that is not a character.</summary>
    Corrupt,
}

/// <summary>One file of <c>characters/</c> as the tool lists it.</summary>
public sealed class ToolCharacter
{
    /// <summary>The id: the file's name without <c>.jsonl</c> (for any other file, its name).</summary>
    public string Id { get; init; } = "";
    /// <summary>The file's path inside the world: <c>characters/k7m2q9x4h1za.jsonl</c>.</summary>
    public string File { get; init; } = "";
    /// <summary>The name the character holds (the last good record's for a corrupted log, a 0.1 file's own); "" when none.</summary>
    public string Name { get; init; } = "";
    public ToolCharacterStatus Status { get; set; }
    /// <summary>Why the status is what it is, one line each, for the list and the CLI.</summary>
    public List<string> Reasons { get; } = new();
    /// <summary>The replay of the log; null for a file that is not a log.</summary>
    public LogReadResult? Log { get; init; }
    /// <summary>The character after the last good record; null when none read.</summary>
    public JObject? State => Log?.State;
    /// <summary>The records read.</summary>
    public int Records => Log?.Entries.Count ?? 0;
    /// <summary>When the last good record was written, UTC; null when none.</summary>
    public DateTime? LastSaved => Log is { Entries.Count: > 0 } l ? l.Entries[^1].Time : null;

    /// <summary>The format of its file: "v0.2" for a log (<c>.jsonl</c>), "v0.1" for a 0.1 file (<c>.json</c>), "" for anything else.</summary>
    public string Version { get; init; } = "";

    /// <summary>"OK", "v0.1", "Name clash", "Corrupt": the list's words.</summary>
    public string StatusText => Words(Status);

    public static string Words(ToolCharacterStatus s) => s switch
    {
        ToolCharacterStatus.Ok => "OK",
        ToolCharacterStatus.V01 => "v0.1",
        ToolCharacterStatus.NameClash => "Name clash",
        ToolCharacterStatus.Corrupt => "Corrupt",
        _ => s.ToString(),
    };

    /// <summary>Whether a name of the world's, for the name check: every 0.2 log with a name holds it, a corrupted one's too (6.2); a 0.1 file is not in the world until it is upgraded.</summary>
    public bool HoldsName => Name.Length > 0 && Version == V02Version;

    public const string V02Version = "v0.2", V01Version = "v0.1";

    public override string ToString() => $"{Id} {Name} ({StatusText})";

    /// <summary>Every file of <c>characters/</c> in the snapshot, as <see cref="ListAll(IEnumerable{KeyValuePair{string, byte[]}})"/> lists them.</summary>
    public static List<ToolCharacter> ListAll(WorldSnapshot world) => ListAll(world.Under(SaveFolder.CharactersName));

    /// <summary>
    /// Every file of <c>characters/</c> (paths inside the world, <c>characters/...</c>, with their bytes),
    /// read and given its status: each log replayed (<see cref="LogReader"/>, nothing written), its name
    /// held to the name rules and to every other 0.2 character's name (<see cref="NameRules.Same"/>); a
    /// 0.1 file read as 0.1 reads a character (a name, nothing checked against the game's tables);
    /// anything else is no character. A write's temp file and a hidden file (a name starting with ".",
    /// as macOS's Finder leaves in a folder it shows) are left out. By name. The game's start and the
    /// tool list the folder by this one code.
    /// </summary>
    public static List<ToolCharacter> ListAll(IEnumerable<KeyValuePair<string, byte[]>> files)
    {
        var list = new List<ToolCharacter>();
        foreach (var (path, bytes) in files)
        {
            string file = path[(SaveFolder.CharactersName.Length + 1)..];
            if (file.EndsWith(SafeFile.TempSuffix, StringComparison.Ordinal)) continue;   // a write cut short: the check notes it
            if (file.Split('/').Any(p => p.StartsWith('.'))) continue;
            if (file.Contains('/'))
            {
                list.Add(Corrupt(path, file, "", "a folder inside characters/, where only characters belong"));
                continue;
            }
            if (file.EndsWith(SaveFolder.V01.CharacterExtension, StringComparison.OrdinalIgnoreCase))
            {
                list.Add(V01File(path, file, bytes));
                continue;
            }
            if (!file.EndsWith(CharacterLog.Extension, StringComparison.Ordinal))
            {
                list.Add(Corrupt(path, file, "", $"not a character's file (characters/<id>{CharacterLog.Extension})"));
                continue;
            }
            string id = file[..^CharacterLog.Extension.Length];
            if (!CharacterId.IsValid(id))
            {
                list.Add(Corrupt(path, file, V02Version, $"\"{id}\" is not a character id (twelve of {CharacterId.Alphabet})"));
                continue;
            }
            var read = LogReader.Read(bytes, id);
            string name = read.State?["Name"] is JString n ? n.Value : "";
            var c = new ToolCharacter { Id = id, File = path, Name = name, Log = read, Version = V02Version };
            if (!read.Ok)
            {
                c.Status = ToolCharacterStatus.Corrupt;
                c.Reasons.Add("its log is corrupted at " + read.Corruption);
            }
            else if (name.Length == 0)
            {
                c.Status = ToolCharacterStatus.Corrupt;
                c.Reasons.Add("its log holds no name");
            }
            if (read.Torn != null) c.Reasons.Add($"its last line was cut short ({read.Torn.Reason}); the game sets it aside at the next load");
            list.Add(c);
        }

        // the names: each to the rules, then to every other name held
        foreach (var c in list.Where(c => c.HoldsName))
        {
            var (clean, problem) = NameRules.Clean(c.Name);
            if (problem != NameProblem.None) Clash(c, NameRules.Box(problem).Text);
            else if (!string.Equals(clean, c.Name, StringComparison.Ordinal))
                Clash(c, "its name is not stored in the cleaned form (NFC, no spaces at the ends)");
        }
        foreach (var g in list.Where(c => c.HoldsName).GroupBy(c => NameRules.Key(c.Name), StringComparer.Ordinal).Where(g => g.Count() > 1))
            foreach (var c in g)
                Clash(c, "the same name as " + string.Join(", ", g.Where(o => o != c).Select(o => $"{o.Name} ({o.Id})")) + ", ignoring case");
        // by name, as the game's lists show them; a file with no name after the rest
        return list.OrderBy(c => c.Name.Length > 0 ? 0 : 1).ThenBy(c => NameRules.Key(c.Name), StringComparer.Ordinal).ThenBy(c => c.Name, StringComparer.Ordinal)
                   .ThenBy(c => c.Id, StringComparer.Ordinal).ToList();
    }

    private static void Clash(ToolCharacter c, string why)
    {
        c.Reasons.Add(why);
        if (c.Status == ToolCharacterStatus.Ok) c.Status = ToolCharacterStatus.NameClash;
    }

    /// <summary>A 0.1 file: a 0.1 character when it reads as 0.1 reads one (a name), else no character.</summary>
    private static ToolCharacter V01File(string path, string file, byte[] bytes)
    {
        string name;
        try { name = Character.ParseRaw(V01Reader.Text(bytes)).Name ?? ""; }
        catch (Exception e) { return Corrupt(path, file, V01Version, $"not a 0.1 character: {e.Message}"); }
        if (string.IsNullOrWhiteSpace(name)) return Corrupt(path, file, V01Version, "not a 0.1 character: it holds no name");
        var c = new ToolCharacter { Id = file, File = path, Name = name, Version = V01Version, Status = ToolCharacterStatus.V01 };
        c.Reasons.Add("a 0.1 character's file: Upgrade makes it a 0.2 one");
        return c;
    }

    private static ToolCharacter Corrupt(string path, string file, string version, string why)
    {
        var c = new ToolCharacter { Id = file, File = path, Status = ToolCharacterStatus.Corrupt, Version = version };
        c.Reasons.Add(why);
        return c;
    }
}
