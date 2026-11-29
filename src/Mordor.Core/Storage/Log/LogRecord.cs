using System.Globalization;
using System.Text;

namespace Mordor.Core.Storage.Log;

/// <summary>
/// One line of a character log (docs/design/SAVES-0.2.md 4.2): the metadata at the top level, the
/// character's change under <c>set</c>. Only a first line carries <c>Format</c> and <c>Id</c>, and
/// only a compacted first line <c>history</c>.
/// </summary>
public sealed class LogRecord
{
    /// <summary>The <c>Format</c> a first line carries; the only one this version reads and writes.</summary>
    public const int Format = 2;

    /// <summary>How <c>time</c> is written: UTC, to the millisecond.</summary>
    public const string TimeFormat = "yyyy-MM-dd'T'HH:mm:ss.fff'Z'";

    /// <summary>The members a line may have, in the order they are written.</summary>
    public static readonly IReadOnlyList<string> MemberOrder =
        new[] { "Format", "Id", "seq", "time", "cause", "detail", "by", "history", "hash", "set" };

    public bool IsFirst { get; init; }
    /// <summary>The first line's <c>Id</c>; null on later lines.</summary>
    public string? Id { get; init; }
    public long Seq { get; init; }
    public DateTime Time { get; init; }
    public string Cause { get; init; } = "";
    public string? Detail { get; init; }
    public string? By { get; init; }
    public string? History { get; init; }
    public string Hash { get; init; } = "";
    public JObject Set { get; init; } = JObject.Empty;

    /// <summary>The line, without its LF.</summary>
    public string ToLine()
    {
        var sb = new StringBuilder();
        sb.Append('{');
        if (IsFirst)
        {
            sb.Append("\"Format\":").Append(Format.ToString(CultureInfo.InvariantCulture)).Append(",\"Id\":");
            JNode.WriteString(sb, Id ?? throw new InvalidOperationException("a first line has an Id"));
            sb.Append(',');
        }
        sb.Append("\"seq\":").Append(Seq.ToString(CultureInfo.InvariantCulture));
        sb.Append(",\"time\":");
        JNode.WriteString(sb, Time.ToString(TimeFormat, CultureInfo.InvariantCulture));
        sb.Append(",\"cause\":");
        JNode.WriteString(sb, Cause);
        if (Detail != null) { sb.Append(",\"detail\":"); JNode.WriteString(sb, Detail); }
        if (By != null) { sb.Append(",\"by\":"); JNode.WriteString(sb, By); }
        if (History != null) { sb.Append(",\"history\":"); JNode.WriteString(sb, History); }
        sb.Append(",\"hash\":");
        JNode.WriteString(sb, Hash);
        sb.Append(",\"set\":");
        Set.Write(sb, keepNullMembers: true, canonicalNumbers: false);
        sb.Append('}');
        return sb.ToString();
    }

    /// <summary>The line and its LF, as UTF-8: what one append writes.</summary>
    public byte[] ToBytes() => new UTF8Encoding(false, true).GetBytes(ToLine() + "\n");

    /// <summary>
    /// A parsed line as a record, or why it is not one: a member missing, of the wrong kind, not
    /// known, or where it may not be (<c>Format</c>, <c>Id</c> and <c>history</c> after the first
    /// line). <c>Format</c> other than 2 is told apart, as <see cref="LogDamage.UnknownFormat"/>.
    /// </summary>
    internal static LogRecord? FromJson(JNode node, bool first, out LogDamage damage, out string why)
    {
        damage = LogDamage.NotARecord;
        why = "";
        if (node is not JObject o) { why = "the line is not a JSON object"; return null; }
        foreach (string k in o.Members.Keys)
            if (!MemberOrder.Contains(k)) { why = $"it has a member \"{k}\" that no record has"; return null; }

        string? id = null;
        if (first)
        {
            if (o["Format"] is not JNumber f) { why = "the first line has no Format number"; return null; }
            if (f.Exact != "2e0")
            {
                damage = LogDamage.UnknownFormat;
                why = $"its Format is {f.Literal}; this version reads Format {Format}";
                return null;
            }
            if (o["Id"] is not JString { Value.Length: > 0 } ids) { why = "the first line has no Id"; return null; }
            id = ids.Value;
        }
        else
        {
            foreach (string k in new[] { "Format", "Id", "history" })
                if (o.TryGet(k, out _)) { why = $"\"{k}\" is only on a first line"; return null; }
        }

        if (o["seq"] is not JNumber seqn || !long.TryParse(seqn.Literal, NumberStyles.None, CultureInfo.InvariantCulture, out long seq)
            || (seqn.Literal.Length > 1 && seqn.Literal[0] == '0'))
        { why = "its seq is not a whole number of 0 or more"; return null; }
        if (o["time"] is not JString ts || !DateTime.TryParseExact(ts.Value, TimeFormat, CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var time))
        { why = "its time is not a UTC time to the millisecond"; return null; }
        if (o["cause"] is not JString { Value.Length: > 0 } cause) { why = "it has no cause"; return null; }
        string? detail = null, by = null, history = null;
        if (o.TryGet("detail", out var dn)) { if (dn is not JString d) { why = "its detail is not a string"; return null; } detail = d.Value; }
        if (o.TryGet("by", out var bn)) { if (bn is not JString { Value.Length: > 0 } b) { why = "its by is not a version"; return null; } by = b.Value; }
        if (o.TryGet("history", out var hn)) { if (hn is not JString { Value.Length: > 0 } h) { why = "its history is not a name"; return null; } history = h.Value; }
        if (o["hash"] is not JString hs || !IsHash(hs.Value)) { why = "its hash is not 16 lower-case hex digits"; return null; }
        if (o["set"] is not JObject set) { why = "its set is not an object"; return null; }

        return new LogRecord
        {
            IsFirst = first, Id = id, Seq = seq, Time = DateTime.SpecifyKind(time, DateTimeKind.Utc), Cause = cause.Value,
            Detail = detail, By = by, History = history, Hash = hs.Value, Set = set,
        };
    }

    internal static bool IsHash(string s) => s.Length == 16 && s.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
}

/// <summary>Why a log was found corrupted (docs/design/SAVES-0.2.md 4.6). A torn tail is not one of these.</summary>
public enum LogDamage
{
    /// <summary>The file has no bytes.</summary>
    Empty,
    /// <summary>A line that is not JSON: the first line (whole or not), or one before the last.</summary>
    Unreadable,
    /// <summary>A line that is JSON but not a record: a member missing, of the wrong kind, unknown or misplaced.</summary>
    NotARecord,
    /// <summary>The first line's <c>Format</c> is not 2 (a newer version's log, or damage).</summary>
    UnknownFormat,
    /// <summary>The first line's <c>Id</c> is not the file's name.</summary>
    IdMismatch,
    /// <summary>A <c>seq</c> that is not one more than the line before's.</summary>
    SeqGap,
    /// <summary>The character after a record does not hash to the record's <c>hash</c>, on any line, the last included.</summary>
    HashMismatch,
}
