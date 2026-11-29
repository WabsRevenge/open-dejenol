namespace Mordor.Core.Storage;

/// <summary>A character the target format cannot hold under its present name: who, as what, and why.</summary>
public sealed record RenameNeeded(string Id, string Name, string Reason)
{
    public override string ToString() => $"{Id} \"{Name}\": {Reason}";
}

/// <summary>How a conversion ended; <see cref="ConversionResult.ExitCode"/> is the CLI's code for it (docs/design/SAVES-0.2.md 10.3).</summary>
public enum ConversionStatus
{
    /// <summary>Written, read back and found equal to the model.</summary>
    Done,
    /// <summary>Nothing written: characters need a new name first (<see cref="ConversionResult.Renames"/>).</summary>
    RenamesNeeded,
    /// <summary>Written, but what was read back is not what was written (<see cref="ConversionResult.Mismatches"/>).</summary>
    NotVerified,
}

/// <summary>What a writer did.</summary>
public sealed class ConversionResult
{
    public ConversionStatus Status { get; set; }

    /// <summary>The folder written to.</summary>
    public string Destination { get; init; } = "";

    /// <summary>Every file written, by its path inside <see cref="Destination"/>, in the order written.</summary>
    public List<string> Written { get; } = new();

    /// <summary>The characters that still need a name (status <see cref="ConversionStatus.RenamesNeeded"/>).</summary>
    public List<RenameNeeded> Renames { get; } = new();

    /// <summary>The renames that were made in the copy: id, the old name, the new.</summary>
    public List<(string Id, string From, string To)> Renamed { get; } = new();

    /// <summary>What the target cannot hold, or holds differently: the conversion's losses, said in words.</summary>
    public List<string> Notes { get; } = new();

    /// <summary>Where the read-back differed from the model.</summary>
    public List<string> Mismatches { get; } = new();

    /// <summary>0 done, 3 renames needed, 4 the output did not verify (2, the source unreadable, is the caller's).</summary>
    public int ExitCode => Status switch
    {
        ConversionStatus.Done => 0,
        ConversionStatus.RenamesNeeded => 3,
        _ => 4,
    };

    /// <summary>The report as lines: what was written, renamed, lost, and what still needs a name.</summary>
    public List<string> Report()
    {
        var lines = new List<string> { $"{Status}: {Destination}" };
        foreach (var r in Renames) lines.Add($"  needs a new name: {r} (--rename {r.Id}=<new name>)");
        foreach (var (id, from, to) in Renamed) lines.Add($"  renamed in the copy: {id} \"{from}\" -> \"{to}\"");
        foreach (var n in Notes) lines.Add("  note: " + n);
        foreach (var m in Mismatches) lines.Add("  did not verify: " + m);
        lines.Add($"  {Written.Count} files written");
        return lines;
    }
}

/// <summary>What a writer is given beside the world: the new names for the copy, and whom to ask for the rest.</summary>
public sealed class ConversionOptions
{
    /// <summary>Character id to the new name for the converted copy (the CLI's <c>--rename id=name</c>).</summary>
    public Dictionary<string, string> Renames { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// Asked for a new name for each character that still needs one, one at a time (the GUI's
    /// prompt); null, or an answer of null, leaves it needing one. There is no automatic renaming.
    /// </summary>
    public Func<RenameNeeded, string?>? Ask { get; init; }

    /// <summary>The CLI's <c>--rename id=name</c>, added to <see cref="Renames"/>; false for text that is not of that form.</summary>
    public bool AddRename(string arg)
    {
        int eq = arg.IndexOf('=');
        if (eq <= 0) return false;
        Renames[arg[..eq].Trim()] = arg[(eq + 1)..];
        return true;
    }
}

/// <summary>The rules every writer keeps (docs/design/SAVES-0.2.md 10.3).</summary>
public static class Conversion
{
    /// <summary>
    /// The output goes to an empty folder and never over an existing one: a folder that is not there
    /// is made; one that is there must have nothing in it. Throws <see cref="IOException"/> otherwise,
    /// before anything is written.
    /// </summary>
    public static void TakeEmptyDestination(string dest)
    {
        if (File.Exists(dest)) throw new IOException($"{dest} is a file; the conversion writes into a new, empty folder.");
        if (Directory.Exists(dest) && Directory.EnumerateFileSystemEntries(dest).Any())
            throw new IOException($"{dest} is not empty; the conversion writes into a new, empty folder and never over an existing one.");
        Directory.CreateDirectory(dest);
    }

    /// <summary>
    /// The renames for a copy, worked out until nothing more needs one: <paramref name="needs"/> says
    /// what needs a new name under the names so far (id to name); each is given the name from
    /// <paramref name="options"/>' map, or asked for one by its <see cref="ConversionOptions.Ask"/>.
    /// A new name is checked by <paramref name="refuse"/> (null when it will do), and a refused one
    /// leaves the character needing a rename, with the reason. Returns the final names, and what still
    /// needs one (empty when all is well).
    /// </summary>
    public static (Dictionary<string, string> Names, List<RenameNeeded> Still, List<(string Id, string From, string To)> Renamed)
        ResolveNames(IReadOnlyDictionary<string, string> current, Func<IReadOnlyDictionary<string, string>, List<RenameNeeded>> needs,
                     Func<string, string, IReadOnlyDictionary<string, string>, string?> refuse, ConversionOptions? options)
    {
        var names = new Dictionary<string, string>(current, StringComparer.Ordinal);
        var renamed = new List<(string, string, string)>();
        var refusedWhy = new Dictionary<string, string>(StringComparer.Ordinal);
        void Take(string id, string to)
        {
            string from = names[id];
            if (from == to) return;
            names[id] = to;
            renamed.RemoveAll(r => r.Item1 == id);
            if (current[id] != to) renamed.Add((id, current[id], to));
        }
        // the map first, each new name checked against the names as they then stand
        if (options != null)
            foreach (var (id, to) in options.Renames.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            {
                if (!names.ContainsKey(id)) { refusedWhy["?" + id] = $"--rename {id}: there is no character with that id"; continue; }
                if (refuse(id, to, names) is string why) refusedWhy[id] = $"the new name \"{to}\" will not do: {why}";
                else Take(id, to);
            }
        var asked = new HashSet<string>(StringComparer.Ordinal);
        while (true)
        {
            var need = needs(names);
            var next = need.FirstOrDefault(n => !asked.Contains(n.Id));
            if (next == null || options?.Ask == null)
            {
                var still = need.Select(n => refusedWhy.TryGetValue(n.Id, out var w) ? n with { Reason = n.Reason + "; " + w } : n).ToList();
                foreach (var (k, w) in refusedWhy.Where(r => r.Key.StartsWith('?'))) still.Add(new RenameNeeded(k[1..], "", w));
                return (names, still, renamed);
            }
            asked.Add(next.Id);
            string? answer = options.Ask(next);
            if (answer == null) continue;
            if (refuse(next.Id, answer, names) is string no) refusedWhy[next.Id] = $"the new name \"{answer}\" will not do: {no}";
            else { Take(next.Id, answer); refusedWhy.Remove(next.Id); }   // each asked once: no loop on a caller that keeps answering
        }
    }
}
