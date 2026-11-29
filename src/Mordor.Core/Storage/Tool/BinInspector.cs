using System.Globalization;
using Mordor.Core.Storage.Binary;

namespace Mordor.Core.Storage.Tool;

/// <summary>
/// <c>odj-save inspect</c> (docs/design/SAVES-0.2.md 10.3): a binary world file's container header, its
/// sections, and its payload decoded by its kind's codec, as the game reads it. Read only.
/// </summary>
public static class BinInspector
{
    /// <summary>The kind a file of <c>world/</c> is, by its path there (<c>roster.bin</c>, <c>automap/03.bin</c>), and its level for a level's file.</summary>
    public static bool TryKindOf(string relInWorld, out SaveKind kind, out int level)
    {
        level = 0;
        kind = default;
        string name = Path.GetFileName(relInWorld);
        string? folder = Path.GetDirectoryName(relInWorld)?.Replace('\\', '/');
        if (folder is SaveFolder.AutomapName or SaveFolder.DungeonName)
        {
            if (SaveFolder.LevelOfFile(name) is not int l) return false;
            level = l;
            kind = folder == SaveFolder.AutomapName ? SaveKind.AutomapLevel : SaveKind.DungeonLevel;
            return true;
        }
        if (!string.IsNullOrEmpty(folder)) return false;
        SaveKind? k = name switch
        {
            SaveFolder.RosterName => SaveKind.Roster,
            SaveFolder.PartiesName => SaveKind.Parties,
            SaveFolder.WorldStateName => SaveKind.World,
            SaveFolder.LibraryName => SaveKind.Library,
            SaveFolder.RecordsName => SaveKind.Records,
            SaveFolder.StoreName => SaveKind.Store,
            SaveFolder.ConfinementName => SaveKind.Confinement,
            SaveFolder.GuildmastersName => SaveKind.Guildmasters,
            SaveFolder.GuildLogName or SaveFolder.GuildLogBackupName => SaveKind.GuildLog,
            _ => null,
        };
        if (k is not SaveKind found) return false;
        kind = found;
        return true;
    }

    /// <summary>A file decoded by its kind's codec (which also holds it to that kind and its versions): the object the game reads.</summary>
    public static object Decode(byte[] file, SaveKind kind, int level) => kind switch
    {
        SaveKind.Roster => RosterCodec.Decode(file),
        SaveKind.Parties => PartiesCodec.Decode(file),
        SaveKind.World => WorldCodec.Decode(file),
        SaveKind.AutomapLevel => DecodeAutomap(file, level),
        SaveKind.DungeonLevel => DecodeDungeon(file, level),
        SaveKind.Library => LibraryCodec.Decode(file),
        SaveKind.Records => RecordsCodec.Decode(file),
        SaveKind.Store => StoreCodec.Decode(file),
        SaveKind.Confinement => ConfinementCodec.Decode(file),
        SaveKind.Guildmasters => GuildmastersCodec.Decode(file),
        SaveKind.GuildLog => GuildLogCodec.Decode(file),
        _ => throw new SaveFileTooNewException(kind, null, 0, 0),
    };

    private static (SharedMap Map, int Width, int Height) DecodeAutomap(byte[] file, int level)
    {
        var map = new SharedMap();
        var (w, h) = AutomapLevelCodec.Decode(file, map, level);
        return (map, w, h);
    }

    private static DungeonState DecodeDungeon(byte[] file, int level)
    {
        var d = new DungeonState();
        DungeonLevelCodec.Decode(file, d, level);
        return d;
    }

    /// <summary>
    /// What <c>inspect</c> prints of a file named <paramref name="fileName"/> (its level, for an
    /// automap or dungeon level, is read from a <c>NN.bin</c> name; 1 otherwise). Throws
    /// <see cref="SaveFileDamagedException"/> for a file whose header or checksum is wrong; a payload
    /// a newer version wrote is said in the lines, not thrown.
    /// </summary>
    public static List<string> Describe(byte[] file, string fileName)
    {
        var c = Container.Read(file);
        var lines = new List<string>
        {
            $"container: magic \"ODJ\" 0x1A, kind {(ushort)c.Kind} ({(Enum.IsDefined(c.Kind) ? c.Kind.ToString() : "unknown")}), kind version {c.KindVersion}",
            $"payload: {file.Length - Container.HeaderSize} bytes, checksum {Convert.ToHexStringLower(file.AsSpan(12, Container.ChecksumSize))} (matches)",
            $"sections: {c.Sections.Count}",
        };
        foreach (var s in c.Sections)
            lines.Add($"  section {s.Id} version {s.Version}: {s.Length} bytes{(s.Length > 0 ? "  " + Hex(s.Bytes) : "")}");
        int level = SaveFolder.LevelOfFile(Path.GetFileName(fileName)) ?? 1;
        object decoded;
        try { decoded = Decode(file, c.Kind, level); }
        catch (SaveFileTooNewException e) { lines.Add("decoded: not by this version: " + e.Message); return lines; }
        lines.Add("decoded:");
        lines.AddRange(Fields(decoded, level).Select(l => "  " + l));
        return lines;
    }

    private static string Hex(ReadOnlySpan<byte> b) =>
        b.Length <= 24 ? Convert.ToHexStringLower(b) : Convert.ToHexStringLower(b[..24]) + "...";

    private static string Inv(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);

    private static IEnumerable<string> Fields(object decoded, int level)
    {
        switch (decoded)
        {
            case List<string?> roster:
                yield return Inv($"{roster.Count} slots");
                for (int i = 0; i < roster.Count; i++) yield return Inv($"slot {i + 1}: {roster[i] ?? "(blank)"}");
                break;
            case SortedDictionary<string, List<string>> parties:
                yield return Inv($"{parties.Count} remembered parties");
                foreach (var (leader, members) in parties) yield return $"led by {leader}: {(members.Count == 0 ? "(alone)" : string.Join(", ", members))}";
                break;
            case int deepest:
                yield return Inv($"deepest level reached: {deepest}");
                break;
            case (SharedMap map, int w, int h):
                yield return Inv($"level {level}: {w} by {h}");
                yield return Inv($"explored squares: {(map.Explored.TryGetValue(level, out var ex) ? ex.Count : 0)}");
                yield return Inv($"seen entries: {map.Seen.Count}, noticed entries: {map.Noticed.Count}");
                break;
            case DungeonState d:
                yield return Inv($"level {level}: {d.Rooms.Count} rooms recorded");
                foreach (var (l, n) in d.Tally.OrderBy(kv => kv.Key)) yield return Inv($"tally of level {l}: {n}");
                break;
            case Librarian.Store lib:
                yield return Inv($"{lib.Entries.Count} records");
                foreach (var (k, e) in lib.Entries.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                    if (e != null) yield return Inv($"{k}: known {e.Known}, seen {e.NSeen}, finder \"{e.Name}\", monster {e.MonId}, last seen {e.LastSeen}, at \"{e.Location}\", deaths {e.NDeaths}");
                break;
            case HallRecords hall:
                foreach (var (k, r) in hall.Records.OrderBy(kv => kv.Key))
                    if (r != null) yield return Inv($"record {k} ({(Enum.IsDefined(typeof(HallRecords.Kind), k) ? ((HallRecords.Kind)k).ToString() : "?")}): {r.Value.Whole} by \"{r.Holder}\" on day {r.Day}");
                break;
            case StoreStock store:
                yield return Inv($"{store.Shelf.Count} shelf entries, {store.Shelf.Values.Sum()} items");
                foreach (var (k, n) in store.Shelf.OrderBy(kv => kv.Key, StringComparer.Ordinal)) yield return Inv($"{k}: {n}");
                break;
            case Confinement pens:
                yield return Inv($"keyed by {pens.KeyedBy ?? "(index)"}, {pens.Pens.Count} pens");
                foreach (var (k, n) in pens.Pens.OrderBy(kv => kv.Key, StringComparer.Ordinal)) yield return Inv($"{k}: {n}");
                break;
            case Guildmasters gm:
                foreach (var (g, h) in gm.Held.OrderBy(kv => kv.Key))
                    if (h != null) yield return Inv($"guild {g}: {(h.Id ?? "(seeded or a name only)")} \"{h.Name}\" level {h.Level}");
                break;
            case List<GuildLog.Entry> log:
                yield return Inv($"{log.Count} entries");
                foreach (var e in log.TakeLast(20)) yield return Inv($"guild {e.Guild}, day {e.Day}: {e.Text}");
                if (log.Count > 20) yield return Inv($"(the last 20 of {log.Count})");
                break;
            default:
                yield return decoded.ToString() ?? "";
                break;
        }
    }
}
