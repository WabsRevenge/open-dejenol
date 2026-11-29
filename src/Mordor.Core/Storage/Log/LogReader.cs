using System.Text.Json;

namespace Mordor.Core.Storage.Log;

/// <summary>A log found corrupted: why, on which line (from 1) and where that line starts.</summary>
public sealed record LogCorruption(LogDamage Reason, int Line, long Offset, string Message)
{
    public override string ToString() => $"line {Line} (byte {Offset}): {Reason}: {Message}";
}

/// <summary>
/// A torn tail (docs/design/SAVES-0.2.md 4.6): the last line, cut short by a crash part way through
/// its write. Its bytes are for <c>recovery/damaged/</c>, the note for crash.log; the character
/// loads at the record before it and the next write cuts the file back to <see cref="Offset"/>.
/// </summary>
public sealed record TornTail(long Offset, byte[] Bytes, string Reason)
{
    public string Note(string id) =>
        $"character log {id}: the last line, {Bytes.Length} bytes at {Offset}, was cut short ({Reason}) and is set aside; the character is loaded at the record before it";
}

/// <summary>What a record said, without its change: the history view's row.</summary>
public sealed record LogEntry(int Line, long Offset, int Length, long Seq, DateTime Time, string Cause, string? Detail, string? By, string? History, string Hash);

/// <summary>What reading a log's bytes came to (<see cref="LogReader.Read"/>).</summary>
public sealed class LogReadResult
{
    /// <summary>Null when the log read; why not when it is corrupted.</summary>
    public LogCorruption? Corruption { get; init; }
    public bool Ok => Corruption == null;

    /// <summary>The character after the last good record (when corrupted: before the failing one; null if the first line failed).</summary>
    public JObject? State { get; init; }
    public string? Id { get; init; }
    public long Seq { get; init; } = -1;
    public string? Hash { get; init; }
    /// <summary>The records read, in order (when corrupted: those before the failing line).</summary>
    public IReadOnlyList<LogEntry> Entries { get; init; } = Array.Empty<LogEntry>();
    /// <summary>The bytes up to and with the LF of the last good line.</summary>
    public long GoodLength { get; init; }
    /// <summary>All the bytes, a torn tail with them.</summary>
    public long TotalLength { get; init; }
    public TornTail? Torn { get; init; }
}

/// <summary>
/// Reads a character log's bytes (docs/design/SAVES-0.2.md 4.6), replaying each record onto the one
/// before and checking every record's hash. No files: <see cref="CharacterLog.Open"/> reads the file.
/// </summary>
public static class LogReader
{
    /// <summary>
    /// Replays a log. The first line must be JSON, a record with Format 2, an Id (equal to
    /// <paramref name="expectedId"/> when one is given) and a hash its whole character matches;
    /// each later line JSON, a record with the next <c>seq</c>, replaying to its hash.
    ///
    /// Only the last line can be torn: when it has no LF at its end, or it has one but is not JSON,
    /// and there is a good line before it. It is dropped (<see cref="LogReadResult.Torn"/>) and the
    /// log reads as the lines before it. Anything else that is wrong corrupts the log.
    /// <paramref name="each"/>, when given, sees every record read and the character after it.
    /// </summary>
    public static LogReadResult Read(ReadOnlySpan<byte> data, string? expectedId = null, Action<LogEntry, JObject>? each = null)
    {
        if (data.Length == 0)
            return new LogReadResult { Corruption = new LogCorruption(LogDamage.Empty, 1, 0, "the file is empty"), TotalLength = 0 };

        // the lines, each with its LF; what follows the last LF is the tail
        var lines = new List<(int Start, int Length)>();
        int start = 0;
        for (int i = 0; i < data.Length; i++)
            if (data[i] == (byte)'\n') { lines.Add((start, i + 1 - start)); start = i + 1; }

        TornTail? torn = null;
        if (start < data.Length)
        {
            if (lines.Count == 0)
                return new LogReadResult { Corruption = new LogCorruption(LogDamage.Unreadable, 1, 0, "the first line has no LF at its end"), TotalLength = data.Length };
            torn = new TornTail(start, data[start..].ToArray(), "no LF at its end");
        }

        // a last whole line that is not JSON is torn too (zeros left by a crash), when it is not the first
        JNode? lastParsed = null;
        if (torn == null && lines.Count >= 2)
        {
            var (s, l) = lines[^1];
            lastParsed = TryParse(data.Slice(s, l - 1));
            if (lastParsed == null)
            {
                torn = new TornTail(s, data[s..].ToArray(), "not JSON");
                lines.RemoveAt(lines.Count - 1);
            }
        }

        long total = data.Length;
        JObject state = JObject.Empty;
        JObject? good = null;
        string? id = null, hash = null;
        long seq = -1, goodLength = 0;
        var entries = new List<LogEntry>();

        LogReadResult Fail(LogDamage reason, int line, long offset, string message) => new()
        {
            Corruption = new LogCorruption(reason, line, offset, message), State = good, Id = id, Seq = seq, Hash = hash,
            Entries = entries, GoodLength = goodLength, TotalLength = total, Torn = torn,
        };

        for (int n = 0; n < lines.Count; n++)
        {
            var (s, l) = lines[n];
            bool first = n == 0;
            JNode? node = n == lines.Count - 1 && lastParsed != null ? lastParsed : TryParse(data.Slice(s, l - 1));
            if (node == null) return Fail(LogDamage.Unreadable, n + 1, s, "the line is not JSON");
            if (data[s] != (byte)'{' || data[s + l - 2] != (byte)'}')
                return Fail(LogDamage.NotARecord, n + 1, s, "the line has something before or after its object (a CR, a space)");
            var record = LogRecord.FromJson(node, first, out var damage, out string why);
            if (record == null) return Fail(damage, n + 1, s, why);
            if (first)
            {
                if (expectedId != null && record.Id != expectedId)
                    return Fail(LogDamage.IdMismatch, 1, 0, $"its Id is \"{record.Id}\" and the file is {expectedId}.jsonl");
            }
            else if (record.Seq != seq + 1)
                return Fail(LogDamage.SeqGap, n + 1, s, $"its seq is {record.Seq} after {seq}");

            JObject next;
            string got;
            try
            {
                next = (JObject)MergePatch.Apply(state, record.Set).WithoutNullMembers();
                got = CanonicalJson.Hash(next);
            }
            catch (ArgumentException e)
            {
                return Fail(LogDamage.NotARecord, n + 1, s, "its change cannot be hashed: " + e.Message);
            }
            if (got != record.Hash)
                return Fail(LogDamage.HashMismatch, n + 1, s, $"the character after it hashes to {got}, the record says {record.Hash}");

            state = next;
            good = next;
            if (first) id = record.Id;
            seq = record.Seq;
            hash = record.Hash;
            goodLength = s + l;
            var entry = new LogEntry(n + 1, s, l, record.Seq, record.Time, record.Cause, record.Detail, record.By, record.History, record.Hash);
            entries.Add(entry);
            each?.Invoke(entry, next);
        }

        return new LogReadResult
        {
            State = state, Id = id, Seq = seq, Hash = hash, Entries = entries, GoodLength = goodLength,
            TotalLength = data.Length, Torn = torn,
        };
    }

    /// <summary>One line as JSON, or null when it is not JSON (or not UTF-8).</summary>
    internal static JNode? TryParse(ReadOnlySpan<byte> line)
    {
        try { return JNode.Parse(line); }
        catch (JsonException) { return null; }
        catch (ArgumentException) { return null; }
    }
}
