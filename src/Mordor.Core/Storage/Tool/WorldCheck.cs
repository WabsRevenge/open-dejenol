using Mordor.Core.Storage.Binary;
using Mordor.Core.Storage.Log;

namespace Mordor.Core.Storage.Tool;

/// <summary>A problem is something to put right before the world is played or converted; a note is only said.</summary>
public enum FindingLevel { Problem, Note }

/// <summary>One thing the check found: how much it matters, which kind of check ("names", "ids", "checksums", "logs", "references", "files"), about what, and what.</summary>
public sealed record CheckFinding(FindingLevel Level, string Area, string Subject, string Text)
{
    public override string ToString() => $"{(Level == FindingLevel.Problem ? "PROBLEM" : "note   ")}  {Area,-10}  {Subject}: {Text}";
}

/// <summary>What <see cref="WorldCheck"/> found.</summary>
public sealed class CheckReport
{
    public WorldKind Kind { get; init; }
    public List<CheckFinding> Findings { get; } = new();
    public int Problems => Findings.Count(f => f.Level == FindingLevel.Problem);
    public bool HasProblems => Problems > 0;
    /// <summary>The source could not be read at all (exit 2), and why.</summary>
    public string? Unreadable { get; init; }
    /// <summary>How many characters were looked at.</summary>
    public int Characters { get; set; }

    internal void Problem(string area, string subject, string text) => Findings.Add(new(FindingLevel.Problem, area, subject, text));
    internal void Note(string area, string subject, string text) => Findings.Add(new(FindingLevel.Note, area, subject, text));
}

/// <summary>
/// The Save Tool's check (docs/design/SAVES-0.2.md 10.3, <c>odj-save check</c>): names, ids, checksums,
/// logs and references, read only. For a 0.2 world: every character's log replayed and its name held to
/// the name rules and the others' names; every binary world file's header, checksum and payload read
/// as the game reads it; the roster, the parties, the guildmasters and the carried bodies pointing at
/// characters that are there. For a 0.1 source: what the conversion would meet - names that need a
/// rename, files that would not read, a character in a world or mod file, references that match nobody.
/// </summary>
public static class WorldCheck
{
    /// <summary>A world in memory checked.</summary>
    public static CheckReport Run(WorldSnapshot s)
    {
        var kind = s.Kind;
        var report = new CheckReport { Kind = kind };
        foreach (string n in s.NotRead) report.Problem("files", n.Split(':')[0], "could not be read: " + n);
        var (format, by, _) = s.Marker();
        if (kind == WorldKind.TooNew) { report.Problem("format", SaveFolder.FormatName, $"Format {format} (written by {by}) is newer than this version's {SaveFormat.Current}"); return report; }
        if (kind == WorldKind.Empty) { report.Note("format", s.Source, "there is no world here"); return report; }
        if (kind == WorldKind.V01) { report.Problem("format", s.Source, "a 0.1 saves folder: check it with the game folder's data (--game) to see what the conversion would meet"); return report; }
        if (format == 0) report.Problem("format", SaveFolder.FormatName, "missing or unreadable: the game takes the folder for a fresh one");

        // ---- characters: logs, ids, names
        var chars = ToolCharacter.ListAll(s);
        report.Characters = chars.Count;
        foreach (var c in chars)
        {
            string subject = c.Name.Length > 0 ? $"{c.File} ({c.Name})" : c.File;
            switch (c.Status)
            {
                case ToolCharacterStatus.Corrupt when c.Log is { Ok: false }: report.Problem("logs", subject, "the log is corrupted at " + c.Log.Corruption); break;
                case ToolCharacterStatus.Corrupt: report.Problem("files", subject, string.Join("; ", c.Reasons)); break;
                case ToolCharacterStatus.V01: report.Problem("files", subject, "a 0.1 character's file: Upgrade it, or the game will not start"); break;
            }
            if (c.Log?.Torn is TornTail t) report.Problem("logs", subject, $"the last line was cut short ({t.Reason}, {t.Bytes.Length} bytes): the game sets it aside at the next load");
            if (c.Status == ToolCharacterStatus.NameClash || (c.Status == ToolCharacterStatus.Corrupt && c.HoldsName))
                foreach (string why in c.Reasons.Where(r => !r.StartsWith("its log is corrupted", StringComparison.Ordinal) && !r.StartsWith("its last line", StringComparison.Ordinal)))
                    report.Problem("names", subject, why);
        }
        foreach (var (path, _) in s.Under(SaveFolder.CharactersName).Where(kv => kv.Key.EndsWith(SafeFile.TempSuffix, StringComparison.Ordinal)))
            report.Note("files", path, "a write's temp file, left by a write cut short: the log beside it is the one read");

        // ---- world files: header, checksum, payload
        var ids = new HashSet<string>(chars.Where(c => c.Log != null && c.Log.Id != null).Select(c => c.Id), StringComparer.Ordinal);
        List<string?>? roster = null;
        SortedDictionary<string, List<string>>? parties = null;
        Guildmasters? masters = null;
        foreach (var (path, bytes) in s.Under(SaveFolder.WorldName))
        {
            string rel = path[(SaveFolder.WorldName.Length + 1)..];
            if (rel.EndsWith(SaveFolder.PreviousSuffix, StringComparison.Ordinal) || rel.EndsWith(SafeFile.TempSuffix, StringComparison.Ordinal)) continue;
            if (!BinInspector.TryKindOf(rel, out var expected, out int level))
            {
                report.Note("files", path, "not a world file this version knows: left as it is");
                continue;
            }
            try
            {
                Container.Read(bytes);
                object decoded = BinInspector.Decode(bytes, expected, level);
                switch (decoded)
                {
                    case List<string?> r: roster = r; break;
                    case SortedDictionary<string, List<string>> p: parties = p; break;
                    case Guildmasters g: masters = g; break;
                }
            }
            catch (SaveFileTooNewException e) { report.Problem("checksums", path, "from a newer version: " + e.Message); }
            catch (SaveFileDamagedException e) { report.Problem("checksums", path, e.Message); }
        }

        // ---- references: each id the world names is a character here
        string Who(string id) => chars.FirstOrDefault(c => c.Id == id) is { HoldsName: true } c ? $"{id} ({c.Name})" : id;
        if (roster != null)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < roster.Count; i++)
            {
                if (roster[i] is not string id) continue;
                if (!ids.Contains(id)) report.Problem("references", $"world/{SaveFolder.RosterName} slot {i + 1}", $"names {id}, which is no character here");
                else if (!seen.Add(id)) report.Problem("references", $"world/{SaveFolder.RosterName} slot {i + 1}", $"names {Who(id)} a second time");
            }
            foreach (var c in chars.Where(c => c.Log?.Id != null && !seen.Contains(c.Id)))
                report.Note("references", c.File, $"{c.Name} has no slot in the roster: the game gives it one at the end");
        }
        if (parties != null)
            foreach (var (leader, members) in parties)
            {
                if (!ids.Contains(leader)) report.Problem("references", $"world/{SaveFolder.PartiesName}", $"a party led by {leader}, which is no character here");
                foreach (string m in members.Where(m => !ids.Contains(m)))
                    report.Problem("references", $"world/{SaveFolder.PartiesName}", $"the party of {Who(leader)} names {m}, which is no character here");
            }
        if (masters != null)
            foreach (var (g, h) in masters.Held.OrderBy(kv => kv.Key))
                if (h?.Id is string id && !ids.Contains(id))
                    report.Problem("references", $"world/{SaveFolder.GuildmastersName} guild {g}", $"held by {id} ({h.Name}), which is no character here");
        foreach (var c in chars.Where(c => c.State != null))
            if (c.State!["CarryingCharacterId"] is JString { Value: var carried } && !ids.Contains(carried))
                report.Problem("references", $"{c.File} ({c.Name})", $"carries the body of {carried}, which is no character here");

        // ---- the rest at the top
        foreach (string top in s.Top.Where(WorldSnapshot.IsV01Entry))
            report.Note("files", top, "a 0.1 file at the top of a 0.2 world: the game will not start while 0.1 progress files are there (a single character's file goes in characters/)");
        return report;
    }

    /// <summary>
    /// A 0.1 folder or zip checked as the conversion would meet it (7.4): the characters' names, the
    /// files that would not read, the notes <see cref="V01Reader"/> made. <paramref name="world"/> is
    /// its reading, or null with <paramref name="error"/> when it could not be read.
    /// </summary>
    public static CheckReport RunV01(string source, SaveWorld? world, string? error)
    {
        if (world == null) return new CheckReport { Kind = WorldKind.V01, Unreadable = error ?? "it could not be read" };
        var report = new CheckReport { Kind = WorldKind.V01 };
        // the references as the conversion resolves them (7.3, step 3), in memory only; the ids drawn
        // here are a check's own, from a fixed seed, and go nowhere
        world.AssignIds(CharacterIdSource.Seeded(1));
        var pre = V01Preflight.Build(world, null);
        report.Characters = pre.Characters.Count;
        foreach (var c in pre.Characters)
        {
            string subject = c.Name.Length > 0 ? $"{c.FileName} ({c.Name})" : c.FileName;
            foreach (string why in c.Reasons)
                report.Problem(c.Status switch
                {
                    ToolCharacterStatus.NameClash => "names",
                    _ => "files",
                }, subject, why);
        }
        foreach (var n in world.Notes)
        {
            bool problem = n.Kind is SaveNoteKind.Damaged;
            if (n.Kind is SaveNoteKind.CaseTwins or SaveNoteKind.CharacterInModFile or SaveNoteKind.CharacterInWorldFile) continue;   // in the characters' own lines
            if (problem) report.Problem("checksums", n.Subject, n.Text);
            else report.Note(n.Kind switch
            {
                SaveNoteKind.UnresolvedName or SaveNoteKind.NotInRoster => "references",
                _ => "files",
            }, n.Subject, n.Text);
        }
        report.Note("format", source, "a 0.1 saves folder: convert it to 0.2 to play it in this version");
        return report;
    }
}
