using System.Globalization;
using System.IO.Compression;
using System.Text;
using Mordor.Core.Storage.Log;

namespace Mordor.Core.Storage.Tool;

/// <summary>One field a record changed: its place ("Gold", "Stats[Int]", "Pack[3]") and its value before and after, as JSON; null for absent.</summary>
public sealed record FieldChange(string Field, string? Old, string? New)
{
    public override string ToString() => $"{Field}: {Old ?? "(none)"} -> {New ?? "(none)"}";
}

/// <summary>One record of a character's history: what the log says of it, what it changed, and the character after it.</summary>
public sealed class HistoryRecord
{
    public required LogEntry Entry { get; init; }
    public required IReadOnlyList<FieldChange> Changes { get; init; }
    /// <summary>The whole character after this record.</summary>
    public required JObject State { get; init; }
    public long Seq => Entry.Seq;
    /// <summary>The first line of the file: the whole character (seq 0, or a compacted first line).</summary>
    public bool IsFirst => Entry.Line == 1;

    /// <summary>"2026-11-28 12:02:40.115": the record's time, UTC.</summary>
    public string TimeText => Entry.Time.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);
}

/// <summary>
/// A character's history (docs/design/SAVES-0.2.md 10.2): every record of its log with its
/// <c>seq</c>, time, cause, detail and version, and its change as field, old value, new value - the
/// old values from the replay, and for an array of the same length only the elements that differ.
/// A corrupted log is read up to the record before the failing one (<see cref="Corruption"/>).
/// Records before a compaction are read from the daily backups that hold them, as far back as those
/// are kept (<see cref="WithBackups"/>). TODO(step 10c): the two remedies for a corrupted log (cut it before the failing record, or
/// restore the character from a backup).
/// </summary>
public sealed class CharacterHistory
{
    /// <summary>The short names of the six stats, in the order Stats and StatMax hold them (Character.Stats).</summary>
    public static readonly IReadOnlyList<string> StatNames = new[] { "Str", "Int", "Wis", "Con", "Cha", "Dex" };

    /// <summary>The longest a value is shown before it is cut with an ellipsis.</summary>
    public const int ValueWidth = 120;

    public string Id { get; }
    public IReadOnlyList<HistoryRecord> Records { get; }
    public LogCorruption? Corruption { get; }
    public TornTail? Torn { get; }
    public bool Ok => Corruption == null;

    private CharacterHistory(string id, IReadOnlyList<HistoryRecord> records, LogCorruption? corruption, TornTail? torn)
    {
        Id = id; Records = records; Corruption = corruption; Torn = torn;
    }

    /// <summary>A log's bytes replayed into its history. <paramref name="id"/> is the file's name; null takes the first line's.</summary>
    public static CharacterHistory Read(ReadOnlySpan<byte> log, string? id)
    {
        var records = new List<HistoryRecord>();
        JObject before = JObject.Empty;
        var read = LogReader.Read(log, id, (entry, after) =>
        {
            IReadOnlyList<FieldChange> changes = entry.Line == 1
                ? new[] { new FieldChange("(the whole character)", null, $"{after.Count} fields") }
                : Diff(before, after);
            records.Add(new HistoryRecord { Entry = entry, Changes = changes, State = after });
            before = after;
        });
        return new CharacterHistory(read.Id ?? id ?? "", records, read.Corruption, read.Torn);
    }

    /// <summary>The daily backups the records before a compaction were read from, the newest first; none when the log was read alone.</summary>
    public IReadOnlyList<string> FromBackups { get; private init; } = Array.Empty<string>();

    /// <summary>
    /// A log's history with the records before its compactions (docs/design/SAVES-0.2.md 4.9, 10.2): a log
    /// whose first line is <c>compacted</c> names in <c>history</c> the daily backup that holds the records
    /// before it; <paramref name="backupLog"/> gives that backup's copy of this log (null when the backup
    /// is gone), whose records - ending at the compacted line's <c>seq</c> and hash - go in front, the
    /// compacted line itself left out. Followed back as long as each copy was itself compacted and its
    /// backup is still kept. A copy that does not replay to the line it was compacted into is not joined.
    /// </summary>
    public static CharacterHistory WithBackups(ReadOnlySpan<byte> log, string? id, Func<string, byte[]?> backupLog)
    {
        var h = Read(log, id);
        var from = new List<string>();
        for (int depth = 0; depth < 100; depth++)
        {
            if (h.Records.Count == 0 || h.Records[0].Entry.Cause != CharacterLog.CompactedCause || h.Records[0].Entry.History is not string name) break;
            byte[]? bytes;
            try { bytes = backupLog(name); }
            catch { bytes = null; }
            if (bytes == null) break;
            var older = Read(bytes, h.Id);
            if (!older.Ok || older.Records.Count == 0 || older.Records[^1].Seq != h.Records[0].Seq || older.Records[^1].Entry.Hash != h.Records[0].Entry.Hash) break;
            from.Add(name);
            h = new CharacterHistory(h.Id, older.Records.Concat(h.Records.Skip(1)).ToList(), h.Corruption, h.Torn) { FromBackups = from.ToList() };
        }
        return h;
    }

    /// <summary>The record with this seq, or null.</summary>
    public HistoryRecord? At(long seq) => Records.FirstOrDefault(r => r.Seq == seq);

    /// <summary>"Show the character as at record N": the whole character after it, as indented JSON; null when there is no such record.</summary>
    public string? StateText(long seq) => At(seq) is HistoryRecord r ? Indented(r.State) : null;

    /// <summary>The fields that differ between two characters, in sorted order of their places.</summary>
    public static List<FieldChange> Diff(JObject before, JObject after)
    {
        var found = new List<FieldChange>();
        Walk("", before, after, found);
        return found;
    }

    private static void Walk(string path, JNode? a, JNode? b, List<FieldChange> found)
    {
        if (a == null && b == null) return;
        if (a != null && b != null && a.DeepEquals(b)) return;
        if (a is JObject oa && b is JObject ob)
        {
            foreach (string key in oa.Members.Keys.Union(ob.Members.Keys).OrderBy(k => k, StringComparer.Ordinal))
                Walk(path.Length == 0 ? key : path + "." + key, oa[key], ob[key], found);
            return;
        }
        if (a is JArray xa && b is JArray xb && xa.Count == xb.Count)
        {
            for (int i = 0; i < xa.Count; i++)
                if (!xa[i].DeepEquals(xb[i]))
                    found.Add(new FieldChange($"{path}[{Index(path, i)}]", Text(xa[i]), Text(xb[i])));
            return;
        }
        found.Add(new FieldChange(path, a == null ? null : Text(a), b == null ? null : Text(b)));
    }

    private static string Index(string path, int i) =>
        path is "Stats" or "StatMax" && i < StatNames.Count ? StatNames[i] : i.ToString(CultureInfo.InvariantCulture);

    /// <summary>A value as compact JSON, cut at <see cref="ValueWidth"/>.</summary>
    public static string Text(JNode v)
    {
        string s = v.ToText(keepNullMembers: true);
        return s.Length <= ValueWidth ? s : s[..(ValueWidth - 3)] + "...";
    }

    /// <summary>A character as indented JSON, members sorted, for "as at record N".</summary>
    public static string Indented(JObject o)
    {
        var sb = new StringBuilder();
        Pretty(sb, o, 0);
        return sb.ToString();
    }

    private static void Pretty(StringBuilder sb, JNode n, int depth)
    {
        string pad = new(' ', 2 * (depth + 1)), close = new(' ', 2 * depth);
        switch (n)
        {
            case JObject o when o.Count > 0:
                sb.Append("{\n");
                var keys = o.SortedKeys;
                for (int i = 0; i < keys.Count; i++)
                {
                    sb.Append(pad).Append(new JString(keys[i]).ToText(true)).Append(": ");
                    Pretty(sb, o[keys[i]]!, depth + 1);
                    sb.Append(i < keys.Count - 1 ? ",\n" : "\n");
                }
                sb.Append(close).Append('}');
                break;
            case JArray a when a.Count > 0 && a.Items.Any(x => x is JObject or JArray):
                sb.Append("[\n");
                for (int i = 0; i < a.Count; i++)
                {
                    sb.Append(pad);
                    Pretty(sb, a[i], depth + 1);
                    sb.Append(i < a.Count - 1 ? ",\n" : "\n");
                }
                sb.Append(close).Append(']');
                break;
            default:
                sb.Append(n.ToText(keepNullMembers: true));
                break;
        }
    }

    /// <summary>The history as text, one record a block: what <c>odj-save history</c> prints.</summary>
    public IEnumerable<string> Lines(long fromSeq = 0)
    {
        foreach (var r in Records.Where(r => r.Seq >= fromSeq))
        {
            var e = r.Entry;
            yield return $"seq {e.Seq}  {r.TimeText}  {e.Cause}{(e.Detail != null ? " (" + e.Detail + ")" : "")}"
                         + (e.By != null ? $"  by {e.By}" : "") + (e.History != null ? $"  history in {e.History}" : "")
                         + $"  hash {e.Hash}";
            foreach (var c in r.Changes) yield return "    " + c;
        }
        if (Torn != null) yield return $"the last line was cut short ({Torn.Reason}, {Torn.Bytes.Length} bytes at {Torn.Offset}): it is not a record";
        if (Corruption != null) yield return $"CORRUPTED at {Corruption}: the records above are the ones before it";
    }

    /// <summary>
    /// "Save for a bug report": a zip of the character's log as it is (<c>&lt;id&gt;.jsonl</c>) and an
    /// <c>about.txt</c> saying what the tool read of it, written through SafeFile (temp, flush, rename);
    /// never over an existing file. TODO(step 8): the log's older history from the backups, and the
    /// save journal.
    /// </summary>
    public static void SaveBugReport(string zipPath, string id, byte[] log, string by)
    {
        if (File.Exists(zipPath)) throw new IOException($"{zipPath} is already there");
        var h = Read(log, id);
        var about = new StringBuilder();
        about.Append("A character's log, saved for a bug report by ").Append(by).Append('\n');
        about.Append("id: ").Append(id).Append('\n');
        about.Append("records: ").Append(h.Records.Count.ToString(CultureInfo.InvariantCulture)).Append('\n');
        if (h.Records.Count > 0)
            about.Append("last: seq ").Append(h.Records[^1].Seq.ToString(CultureInfo.InvariantCulture)).Append(", hash ").Append(h.Records[^1].Entry.Hash)
                 .Append(", ").Append(h.Records[^1].TimeText).Append(" UTC\n");
        about.Append("corrupted: ").Append(h.Corruption?.ToString() ?? "no").Append('\n');
        about.Append("torn tail: ").Append(h.Torn == null ? "no" : $"{h.Torn.Bytes.Length} bytes at {h.Torn.Offset} ({h.Torn.Reason})").Append('\n');
        about.Append("The log holds the character's name and anything typed into the game (companions' names, ")
             .Append("the details of its saves). Look it over before you attach it anywhere public.\n");

        var buffer = new MemoryStream();
        {
            using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
            {
                var e = zip.CreateEntry(id + CharacterLog.Extension, CompressionLevel.Optimal);
                using (var s = e.Open()) s.Write(log, 0, log.Length);
                var a = zip.CreateEntry("about.txt", CompressionLevel.Optimal);
                byte[] text = new UTF8Encoding(false).GetBytes(about.ToString());
                using (var s = a.Open()) s.Write(text, 0, text.Length);
            }
        }
        SafeFile.WriteAllBytes(zipPath, buffer.ToArray());
    }
}
