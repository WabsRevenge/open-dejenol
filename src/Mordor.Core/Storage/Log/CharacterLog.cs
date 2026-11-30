using System.Globalization;
using System.Text.Json.Nodes;

namespace Mordor.Core.Storage.Log;

/// <summary>How a log is written: the clock (a test injects one), the version for <c>by</c>, and a test seam.</summary>
public sealed class CharacterLogOptions
{
    /// <summary>What <c>time</c> is taken from; UTC (a local time is converted), kept to the millisecond.</summary>
    public Func<DateTime> Clock { get; init; } = () => DateTime.UtcNow;

    /// <summary>
    /// The game's or the tool's version, written as <c>by</c> on the first record this
    /// <see cref="CharacterLog"/> writes (one per character per run); null writes none.
    /// </summary>
    public string? By { get; init; }

    /// <summary>
    /// Test seam: makes the patch in place of <see cref="MergePatch.Diff"/>, so a check can show a
    /// wrong patch is refused before it is written. Null in the game.
    /// </summary>
    public Func<JObject, JObject, JObject>? PatchMaker { get; init; }

    public static readonly CharacterLogOptions Default = new();
}

public enum LogOpenStatus
{
    /// <summary>Read; <see cref="LogOpenResult.Log"/> is the character, ready to write.</summary>
    Loaded,
    /// <summary>Corrupted (<see cref="LogOpenResult.Corruption"/>): not loaded and not written.</summary>
    Corrupt,
    /// <summary>No such file.</summary>
    Missing,
}

/// <summary>What opening a log came to.</summary>
public sealed class LogOpenResult
{
    public LogOpenStatus Status { get; init; }
    /// <summary>The loaded log; null unless <see cref="LogOpenStatus.Loaded"/>.</summary>
    public CharacterLog? Log { get; init; }
    public LogCorruption? Corruption => Read?.Corruption;
    /// <summary>A torn last line set aside; the log loaded without it (also on a corrupted log, for the record).</summary>
    public TornTail? Torn => Read?.Torn;
    /// <summary>The whole reading, the records read and the character up to a failing record among it.</summary>
    public LogReadResult? Read { get; init; }
}

public enum AppendOutcome
{
    /// <summary>A record was appended.</summary>
    Written,
    /// <summary>Nothing changed: no record, the file not opened.</summary>
    Unchanged,
    /// <summary>Not written: <see cref="CharacterLog.RefusedBecause"/> says why; the file is as it was.</summary>
    Refused,
}

public enum CompactOutcome
{
    /// <summary>The log is now one line.</summary>
    Compacted,
    /// <summary>It already was one line, with no torn tail: nothing written.</summary>
    NotNeeded,
    /// <summary>Not written: <see cref="CharacterLog.RefusedBecause"/> says why; the file is as it was.</summary>
    Refused,
}

/// <summary>
/// A character's append-only log, <c>characters/&lt;id&gt;.jsonl</c> (docs/design/SAVES-0.2.md 4;
/// docs/CHARACTER_LOG.md), held open by the game for a loaded character: the
/// character as last written, its last <c>seq</c> and hash, and the file's length as this writer
/// left it. The game holds one for each character it reads or writes (Storage.CharacterFiles).
///
/// <see cref="Append"/> diffs the new character against the last, writes nothing when nothing
/// changed, checks that the record it built replays to the new character, and then writes the one
/// line in one call after checking the file is still the length it left it, and flushes it to
/// disk. A file of another length (a sync client, a hand edit, a second game) is not written again
/// by this object: <see cref="RefusedBecause"/>. Creation and <see cref="Compact"/> are the only
/// whole-file writes, through a temp file, a flush, a read back and a rename.
/// </summary>
public sealed class CharacterLog
{
    /// <summary>The cause of a compacted first line (4.9).</summary>
    public const string CompactedCause = "compacted";

    /// <summary>The file name's extension.</summary>
    public const string Extension = ".jsonl";

    private readonly CharacterLogOptions _options;
    private JObject _state;
    private bool _byWritten;

    public string Path { get; }
    public string Id { get; }
    /// <summary>The last record's <c>seq</c>.</summary>
    public long Seq { get; private set; }

    /// <summary>
    /// The character's own serialized bytes when this log last took it (written or found unchanged), for
    /// <see cref="CharacterFiles"/> to see at once that a save has nothing new; null until the first save
    /// through this log. Never written to disk.
    /// </summary>
    internal byte[]? LastSaved { get; set; }
    /// <summary>The character's hash after the last record.</summary>
    public string Hash { get; private set; }
    /// <summary>The file's length as this writer expects to find it (a torn tail included until the next write cuts it).</summary>
    public long Length { get; private set; }
    /// <summary>The end of the last whole line; equal to <see cref="Length"/> but for a torn tail not yet cut.</summary>
    public long GoodLength { get; private set; }
    /// <summary>The lines in the file, a torn tail not counted.</summary>
    public int LineCount { get; private set; }
    /// <summary>Null while this log may be written; else why it may not (the file changed outside, or a write failed).</summary>
    public string? RefusedBecause { get; private set; }

    /// <summary>The character as last written, without null members.</summary>
    public JObject State => _state;

    /// <summary>The character as a <see cref="JsonObject"/>, for the game to deserialize.</summary>
    public JsonObject StateNode() => (JsonObject)_state.ToJsonNode()!;

    private CharacterLog(string path, string id, JObject state, long seq, string hash, long length, long goodLength, int lines, CharacterLogOptions options)
    {
        Path = path; Id = id; _state = state; Seq = seq; Hash = hash; Length = length; GoodLength = goodLength; LineCount = lines; _options = options;
    }

    /// <summary>The id a log file's name says (its name without <see cref="Extension"/>).</summary>
    public static string IdOfPath(string path) => System.IO.Path.GetFileNameWithoutExtension(path);

    /// <summary>The size of a log file in bytes, 0 when there is none: what the 1 MB cap is checked against (step 8).</summary>
    public static long SizeOf(string path) => File.Exists(path) ? new FileInfo(path).Length : 0;

    // ------------------------------------------------------------------ opening

    /// <summary>
    /// Reads and replays <paramref name="path"/> (<see cref="LogReader.Read"/>), the Id checked
    /// against the file's name. A torn tail is handed back in <see cref="LogOpenResult.Torn"/> for
    /// the caller to keep and report; the log loads without it, and the next write cuts it off.
    /// </summary>
    public static LogOpenResult Open(string path, CharacterLogOptions? options = null)
    {
        if (!File.Exists(path)) return new LogOpenResult { Status = LogOpenStatus.Missing };
        byte[] data = SafeFile.ReadAllBytes(path);
        var read = LogReader.Read(data, IdOfPath(path));
        if (!read.Ok) return new LogOpenResult { Status = LogOpenStatus.Corrupt, Read = read };
        var log = new CharacterLog(path, read.Id!, read.State!, read.Seq, read.Hash!, data.Length, read.GoodLength,
                                   read.Entries.Count, options ?? CharacterLogOptions.Default);
        return new LogOpenResult { Status = LogOpenStatus.Loaded, Log = log, Read = read };
    }

    /// <summary><see cref="Create(string, string, JObject, string, string?, CharacterLogOptions?)"/> of the game's JSON (a <see cref="JsonNode"/>).</summary>
    public static CharacterLog Create(string path, string id, JsonObject character, string cause, string? detail = null, CharacterLogOptions? options = null) =>
        Create(path, id, (JObject)JNode.From(character), cause, detail, options);

    /// <summary>
    /// A new log: one first line, <c>seq</c> 0, the whole character as its change, written through a
    /// temp file, flushed, read back and renamed into place. Refused (<see cref="IOException"/>) when
    /// the file is already there; the file name must be the id and <see cref="Extension"/>.
    /// </summary>
    public static CharacterLog Create(string path, string id, JObject character, string cause, string? detail = null, CharacterLogOptions? options = null)
    {
        options ??= CharacterLogOptions.Default;
        if (string.IsNullOrEmpty(id)) throw new ArgumentException("a character log needs an id");
        if (IdOfPath(path) != id || !path.EndsWith(Extension, StringComparison.Ordinal))
            throw new ArgumentException($"a character log for {id} is {id}{Extension}, not {System.IO.Path.GetFileName(path)}");
        CheckCause(cause);
        if (File.Exists(path)) throw new IOException($"{path} is already there");
        var state = (JObject)character.WithoutNullMembers();
        string hash = CanonicalJson.Hash(state);
        var record = new LogRecord
        {
            IsFirst = true, Id = id, Seq = 0, Time = Now(options), Cause = cause, Detail = detail, By = options.By,
            Hash = hash, Set = state,
        };
        byte[] bytes = record.ToBytes();
        Verify(bytes, id, state, 0, hash);
        WholeFile(path, bytes, id, 0, hash, overwrite: false);
        return new CharacterLog(path, id, state, 0, hash, bytes.Length, bytes.Length, 1, options) { _byWritten = options.By != null };
    }

    // ------------------------------------------------------------------ appending

    /// <summary><see cref="Append(JObject, string, string?)"/> of the game's JSON.</summary>
    public AppendOutcome Append(JsonObject character, string cause, string? detail = null) =>
        Append((JObject)JNode.From(character), cause, detail);

    /// <summary><see cref="Append(JObject, string, string?)"/> of the serializer's UTF-8.</summary>
    public AppendOutcome Append(ReadOnlySpan<byte> characterJson, string cause, string? detail = null) =>
        Append(JNode.Parse(characterJson) as JObject ?? throw new ArgumentException("a character is a JSON object"), cause, detail);

    /// <summary>
    /// Saves the character (4.7): the merge patch from the last character to this one; nothing when
    /// it is empty; else the record, checked by replaying it as a reader will (the line parsed back,
    /// applied to the last character, hashed: a patch bug throws <see cref="InvalidOperationException"/>
    /// and nothing is written), then one write at the end of the file after checking its length.
    /// A write that fails throws, and the log is not written again: open it afresh.
    /// </summary>
    public AppendOutcome Append(JObject character, string cause, string? detail = null)
    {
        CheckCause(cause);
        if (RefusedBecause != null) return AppendOutcome.Refused;
        var next = (JObject)character.WithoutNullMembers();
        var patch = (_options.PatchMaker ?? MergePatch.Diff)(_state, next);
        if (patch.Count == 0) return AppendOutcome.Unchanged;

        string hash = CanonicalJson.Hash(next);
        var record = new LogRecord
        {
            Seq = Seq + 1, Time = Now(_options), Cause = cause, Detail = detail, By = _byWritten ? null : _options.By,
            Hash = hash, Set = patch,
        };
        byte[] line = record.ToBytes();

        // the record replayed as a reader will see it: the line parsed back and applied
        var parsed = LogReader.TryParse(line.AsSpan(0, line.Length - 1));
        var back = parsed == null ? null : LogRecord.FromJson(parsed, first: false, out _, out _);
        var replayed = back == null ? null : (JObject)MergePatch.Apply(_state, back.Set).WithoutNullMembers();
        if (replayed == null || CanonicalJson.Hash(replayed) != hash || !replayed.DeepEquals(next))
            throw new InvalidOperationException($"character log {Id}: the record made for seq {Seq + 1} does not replay to the character; nothing was written");

        if (!WriteAtEnd(line)) return AppendOutcome.Refused;
        _state = next;
        Seq = record.Seq;
        Hash = hash;
        LineCount++;
        if (record.By != null) _byWritten = true;
        return AppendOutcome.Written;
    }

    private bool WriteAtEnd(byte[] line)
    {
        FileStream fs;
        try { fs = OpenRetried(Path, FileMode.Open, FileAccess.Write); }
        catch (FileNotFoundException) { RefusedBecause = $"{Path} is gone"; return false; }
        catch (DirectoryNotFoundException) { RefusedBecause = $"{Path} is gone"; return false; }
        using (fs)
        {
            if (fs.Length != Length)
            {
                RefusedBecause = $"{Path} is {fs.Length} bytes and was left at {Length}: something else changed it";
                return false;
            }
            try
            {
                if (GoodLength != Length) fs.SetLength(GoodLength);   // a torn tail, cut off first
                fs.Seek(GoodLength, SeekOrigin.Begin);
                fs.Write(line, 0, line.Length);
                fs.Flush(flushToDisk: true);
            }
            catch (Exception e)
            {
                RefusedBecause = $"a write to {Path} failed ({e.GetType().Name}: {e.Message}); its end is not known";
                throw;
            }
        }
        GoodLength += line.Length;
        Length = GoodLength;
        return true;
    }

    // ------------------------------------------------------------------ compacting

    /// <summary>
    /// Rewrites the log as one first line (4.9): the whole character, the last <c>seq</c> and hash,
    /// cause <see cref="CompactedCause"/> and <c>history</c> naming the backup that holds the
    /// records before it. Through a temp file, flushed, read back and checked to replay to the same
    /// hash, then renamed over the log. A torn tail goes with it. Refused, like an append, when the
    /// file is not the length this writer left it. Step 8 calls it after a daily backup, and at the
    /// 1 MB cap (<see cref="SizeOf"/>).
    /// </summary>
    public CompactOutcome Compact(string history)
    {
        if (string.IsNullOrWhiteSpace(history)) throw new ArgumentException("a compacted log names the backup that holds its history");
        if (RefusedBecause != null) return CompactOutcome.Refused;
        long now = SizeOf(Path);
        if (!File.Exists(Path) || now != Length)
        {
            RefusedBecause = File.Exists(Path) ? $"{Path} is {now} bytes and was left at {Length}: something else changed it" : $"{Path} is gone";
            return CompactOutcome.Refused;
        }
        if (LineCount == 1 && GoodLength == Length) return CompactOutcome.NotNeeded;
        var record = new LogRecord
        {
            IsFirst = true, Id = Id, Seq = Seq, Time = Now(_options), Cause = CompactedCause, By = _byWritten ? null : _options.By,
            History = history, Hash = Hash, Set = _state,
        };
        byte[] bytes = record.ToBytes();
        Verify(bytes, Id, _state, Seq, Hash);
        WholeFile(Path, bytes, Id, Seq, Hash, overwrite: true);
        Length = GoodLength = bytes.Length;
        LineCount = 1;
        if (record.By != null) _byWritten = true;
        return CompactOutcome.Compacted;
    }

    // ------------------------------------------------------------------ helpers

    private static void CheckCause(string cause)
    {
        if (string.IsNullOrWhiteSpace(cause)) throw new ArgumentException("every character save says why (a cause)");
    }

    private static DateTime Now(CharacterLogOptions o)
    {
        var t = o.Clock();
        if (t.Kind == DateTimeKind.Local) t = t.ToUniversalTime();
        return new DateTime(t.Ticks - t.Ticks % TimeSpan.TicksPerMillisecond, DateTimeKind.Utc);
    }

    /// <summary>A whole log's bytes must read back as one line of this id, seq, hash and character.</summary>
    private static void Verify(byte[] bytes, string id, JObject state, long seq, string hash)
    {
        var r = LogReader.Read(bytes, id);
        if (!r.Ok || r.Torn != null || r.Entries.Count != 1 || r.Seq != seq || r.Hash != hash || !r.State!.DeepEquals(state))
            throw new InvalidOperationException($"character log {id}: the line made does not read back as the character ({r.Corruption}); nothing was written");
    }

    /// <summary>Temp, flush, read back, rename (SafeFile's way, with the read back the log asks for).</summary>
    private static void WholeFile(string path, byte[] bytes, string id, long seq, string hash, bool overwrite)
    {
        if (System.IO.Path.GetDirectoryName(path) is { Length: > 0 } dir) Directory.CreateDirectory(dir);
        string temp = path + SafeFile.TempSuffix;
        using (var fs = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            fs.Write(bytes, 0, bytes.Length);
            fs.Flush(flushToDisk: true);
        }
        byte[] back = SafeFile.ReadAllBytes(temp);
        var r = LogReader.Read(back, id);
        if (!back.AsSpan().SequenceEqual(bytes) || !r.Ok || r.Seq != seq || r.Hash != hash)
        {
            File.Delete(temp);
            throw new IOException($"{temp} did not read back as written; {path} is unchanged");
        }
        for (int attempt = 1; ; attempt++)
        {
            try { File.Move(temp, path, overwrite); return; }
            catch (IOException e) when (attempt < 5 && SafeFile.IsBusy(e)) { Thread.Sleep(40 * attempt); }
            catch (UnauthorizedAccessException) when (attempt < 5) { Thread.Sleep(40 * attempt); }
        }
    }

    private static FileStream OpenRetried(string path, FileMode mode, FileAccess access)
    {
        for (int attempt = 1; ; attempt++)
        {
            try { return new FileStream(path, mode, access, FileShare.Read); }
            catch (Exception e) when ((SafeFile.IsBusy(e) || e is UnauthorizedAccessException) && attempt < SafeFile.ReadTries)
            {
                Thread.Sleep(10 * attempt);
            }
        }
    }

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Id} seq {Seq} hash {Hash}, {Length} bytes, {LineCount} lines");
}
