using System.Text.Json;
using System.Text.Json.Nodes;
using Mordor.Core.Storage.Log;

namespace Mordor.Core.Storage;

/// <summary>A character's file that cannot be played: its log is corrupted, or its name clashes (it waits for a new name in the game editor's editor).</summary>
public class CharacterHeldBackException : IOException
{
    public CharacterHeldBackException(string message) : base(message) { }
}

/// <summary>What the scan of <c>characters/</c> found a file to be (docs/design/SAVES-0.2.md 7.4, 7.6).</summary>
public enum CharacterFileStatus
{
    /// <summary>Read, and may be played.</summary>
    Ok,
    /// <summary>The log is corrupted (4.6): not loaded, not written.</summary>
    Corrupt,
    /// <summary>The name breaks the name rules, or is another character's ignoring case: not loaded or written until renamed in the game editor.</summary>
    NameClash,
}

/// <summary>One file in <c>characters/</c>, as the scan found it.</summary>
public sealed record CharacterFileEntry(string File, string Id, string? Name, CharacterFileStatus Status, string? Why);

/// <summary>
/// The game's characters as their logs, <c>characters/&lt;id&gt;.jsonl</c> (docs/design/SAVES-0.2.md 4;
/// docs/CHARACTER_LOG.md): loading one, saving one with its cause, and the scan of the folder that
/// holds back what may not be played. Every character the game reads or writes goes through here.
///
/// <list type="bullet">
/// <item><b>Loading</b> replays the log (<see cref="CharacterLog.Open"/>). The log stays open for the
/// run: the character as last written, its <c>seq</c> and hash, and the file's length. A character
/// read from it carries it, and its saves append to it.</item>
/// <item><b>Saving</b> (<see cref="Save"/>) appends one record, with a cause from <see cref="SaveCause"/>
/// and its detail; a save that changes nothing appends nothing. The first save of a character
/// with no file writes its first line. A file of another length than the log left it (a sync
/// client, a hand edit, a second game) is not written again by that log: the character is not
/// saved, which crash.log and the journal say.</item>
/// <item><b>A torn tail</b> - the last line cut short by a crash - is dropped: its bytes go to
/// <c>recovery/damaged/&lt;id&gt;-&lt;stamp&gt;.tail</c>, crash.log and the journal say so, and the
/// character loads at the record before. The next save cuts the file back.</item>
/// <item><b>A corrupted log</b> - anything else wrong in it - is never loaded and never written. The
/// player is told at the main menu (<see cref="SaveRecovery.Tell"/>), crash.log has why, and the
/// menus' lists leave it out.</item>
/// <item><b>Held back</b> (<see cref="Scan"/>): a name the name rules refuse, two names the same
/// ignoring case (both), and a file whose name is no id. Listed, never loaded or written; said in
/// crash.log and the journal. Their names stay taken.</item>
/// <item><b>The start</b> (<see cref="StartProblems"/>): the game does not start while
/// <c>characters/</c> holds a 0.1 file, a name clash or a corrupted file (the owner's call,
/// 2026-11-29); the title says which, and to open the game editor.</item>
/// </list>
/// The log of a character is the only place its name is kept.
/// </summary>
public static class CharacterFiles
{
    private static readonly object Gate = new();
    /// <summary>The logs this run has open, by full path.</summary>
    private static readonly Dictionary<string, CharacterLog> Logs = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>The logs found corrupted, by full path: the file's length and time then, the name if one was read, and why.</summary>
    private static readonly Dictionary<string, (long Length, long Ticks, string? Name, string Why)> Corrupted = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>The ids held back by the last scan, and why.</summary>
    private static readonly Dictionary<string, (CharacterFileStatus Status, string Why)> Held = new(StringComparer.Ordinal);
    /// <summary>What the player was told this run, once each.</summary>
    private static readonly HashSet<string> Told = new(StringComparer.Ordinal);

    /// <summary>The game's version, written as <c>by</c> on the first record a run writes for a character. The program sets it.</summary>
    public static string? By { get; set; }

    /// <summary>The clock of a log's <c>time</c> and of a set-aside tail's stamp; a test may put another.</summary>
    public static Func<DateTime> Clock { get; set; } = () => DateTime.UtcNow;

    private static CharacterLogOptions Options => new() { By = By, Clock = Clock };

    private static string Full(string path)
    {
        try { return Path.GetFullPath(path); } catch { return path; }
    }

    private static (long Length, long Ticks) StateOf(string path)
    {
        try { var f = new FileInfo(path); return f.Exists ? (f.Length, f.LastWriteTimeUtc.Ticks) : (-1, 0); }
        catch { return (-1, 0); }
    }

    /// <summary>For the tests, and when the world's files were replaced whole (an import, a restore): every open log let go, as at a new start.</summary>
    public static void ForgetAll()
    {
        lock (Gate) { Logs.Clear(); Corrupted.Clear(); Held.Clear(); Told.Clear(); }
    }

    /// <summary>
    /// The log this run holds open for a character file, or null when it holds none: what
    /// <see cref="WorldBackups.LoadedLog"/> answers, so that a log the game has open is compacted
    /// through the game's own object, which then expects the file's new length (docs/design/SAVES-0.2.md 4.9).
    /// </summary>
    public static CharacterLog? OpenLogOf(string path)
    {
        string full = Full(path);
        lock (Gate) return Logs.TryGetValue(full, out var log) ? log : null;
    }

    /// <summary>A character's file gone (a delete): its log let go.</summary>
    public static void Forget(string path)
    {
        string full = Full(path);
        lock (Gate) { Logs.Remove(full); Corrupted.Remove(full); }
    }

    // ------------------------------------------------------------------ opening

    /// <summary>
    /// The log of <paramref name="path"/>: the one this run has open, while the file is still the
    /// length it left it; else read afresh (and a log that had it open before refuses its next write,
    /// the file having changed under it). Throws <see cref="FileNotFoundException"/> for no file and
    /// <see cref="CharacterHeldBackException"/> for a corrupted one.
    /// </summary>
    private static CharacterLog OpenLog(string path)
    {
        string full = Full(path);
        var (length, ticks) = StateOf(full);
        lock (Gate)
        {
            if (Logs.TryGetValue(full, out var open) && open.RefusedBecause == null && open.Length == length) return open;
            if (Corrupted.TryGetValue(full, out var bad) && bad.Length == length && bad.Ticks == ticks)
                throw new CharacterHeldBackException($"{full}: the character's log is corrupted ({bad.Why}); it is not loaded or written");
        }
        var r = CharacterLog.Open(full, Options);
        switch (r.Status)
        {
            case LogOpenStatus.Missing:
                throw new FileNotFoundException($"no character file {full}", full);
            case LogOpenStatus.Corrupt:
            {
                string why = r.Corruption?.ToString() ?? "corrupted";
                string? name = NameIn(r.Read?.State);
                lock (Gate) { Corrupted[full] = (length, ticks, name, why); Logs.Remove(full); }
                TellCorrupt(full, name, why, length, ticks);
                throw new CharacterHeldBackException($"{full}: the character's log is corrupted ({why}); it is not loaded or written");
            }
        }
        var log = r.Log!;
        if (r.Torn is TornTail torn) SetAsideTail(full, log.Id, torn);
        lock (Gate) { Logs[full] = log; Corrupted.Remove(full); }
        return log;
    }

    private static string? NameIn(JObject? state) =>
        state?["Name"] is JString s && !string.IsNullOrWhiteSpace(s.Value) ? s.Value : null;

    private static void TellCorrupt(string full, string? name, string why, long length, long ticks)
    {
        lock (Gate) if (!Told.Add("corrupt|" + full + "|" + length + "@" + ticks)) return;
        string file = SaveFolder.CharactersName + "/" + Path.GetFileName(full);
        SaveRecovery.Log?.Invoke($"character log {full} is corrupted: {why}; it is not loaded and not written");
        SaveJournal.HeldBack(full, "corrupted: " + why);
        SaveRecovery.Tell((name != null ? $"The save of \"{name.TrimEnd()}\" (\"{file}\")" : $"The save file \"{file}\"")
                        + " is damaged, so that character has not been loaded."
                        + "\n\nIt has been left as it is, and nothing will be written to it. "
                        + "What went wrong is in crash.log - please attach both files to a bug report.");
    }

    /// <summary>A torn last line's bytes kept in <c>recovery/damaged/</c>, and said in crash.log and the journal. The file itself is cut back by the next save.</summary>
    private static void SetAsideTail(string full, string id, TornTail torn)
    {
        string? kept = null;
        try
        {
            var folder = FolderOf(full);
            if (folder != null)
            {
                kept = folder.DamagedTailOf(id, Clock().ToLocalTime());
                for (int n = 2; File.Exists(kept); n++) kept = folder.DamagedTailOf(id, Clock().ToLocalTime(), n);
                Directory.CreateDirectory(Path.GetDirectoryName(kept)!);
                SafeFile.WriteAllBytes(kept, torn.Bytes);
            }
        }
        catch (Exception e)
        {
            SaveRecovery.Log?.Invoke($"the torn tail of {full} could not be kept: {e.GetType().Name}: {e.Message}");
            kept = null;
        }
        SaveRecovery.Log?.Invoke(torn.Note(id) + (kept != null ? $"; its bytes are in {kept}" : ""));
        SaveJournal.TornTail(full, torn.Bytes.Length, torn.Reason, kept);
    }

    /// <summary>The saves folder of a character file (the folder above its <c>characters/</c>).</summary>
    private static SaveFolder? FolderOf(string characterFile)
    {
        string? chars = Path.GetDirectoryName(characterFile);
        string? dir = chars == null ? null : Path.GetDirectoryName(chars);
        return string.IsNullOrEmpty(dir) ? null : new SaveFolder(dir);
    }

    // ------------------------------------------------------------------ the character in and out of its log

    /// <summary>The character as its log holds it: its stored fields, without the id and format (the log's first line has them) and without nulls.</summary>
    public static JsonObject ToLogNode(Character c)
    {
        var node = JsonSerializer.SerializeToNode(c)!.AsObject();
        node.Remove(nameof(Character.Id));
        node.Remove(nameof(Character.Format));
        return node;
    }

    /// <summary>A character from a log's state: the game's own checks and the things derived (<see cref="Character.FromSaveText"/>), its id and format from the log.</summary>
    private static Character FromState(JObject state, string id, string path)
    {
        var c = Character.FromSaveText(state.ToText(keepNullMembers: false), path);
        c.Id = id;
        c.Format = Character.RecordFormat;
        // a body whose id names no character of this world (one carried in from another world) is not carried
        if (c.CarryingCharacterId != null) c.CarryingCharacter = CarriedName(path, c.CarryingCharacterId) ?? "";
        return c;
    }

    /// <summary>
    /// The name of the body a character carries, from its log; its id when its file is there but no name
    /// can be read from it (the body is still carried); null when this world has no character of that id.
    /// </summary>
    private static string? CarriedName(string carrierPath, string id)
    {
        try
        {
            var folder = FolderOf(carrierPath);
            if (folder == null) return id;
            string full = Full(folder.CharacterFile(id));
            lock (Gate)
            {
                if (Logs.TryGetValue(full, out var open) && NameIn(open.State) is string n) return n;
                if (Corrupted.TryGetValue(full, out var bad) && bad.Name != null) return bad.Name;
            }
            if (!File.Exists(full)) return null;
            return NameIn(LogReader.Read(SafeFile.ReadAllBytes(full), id).State) ?? id;
        }
        catch { return id; }
    }

    /// <summary>
    /// A character for play from its log (<paramref name="path"/>, <c>characters/&lt;id&gt;.jsonl</c>).
    /// Throws <see cref="CharacterHeldBackException"/> for a corrupted log and for a character the
    /// last scan held back; <see cref="FileNotFoundException"/> when there is none.
    /// </summary>
    public static Character Load(string path)
    {
        var log = OpenLog(path);
        lock (Gate)
            if (Held.TryGetValue(log.Id, out var held))
                throw new CharacterHeldBackException($"{path}: {held.Why}; it is not loaded or written until it is seen to in the game editor");
        var c = FromState(log.State, log.Id, log.Path);
        if (RenameReason(c.Name) is string bad)
            throw new CharacterHeldBackException($"{path}: {bad}; it is not loaded or written until it is seen to in the game editor");
        c.SavedLog = log;
        return c;
    }

    /// <summary>
    /// A log read for what it holds, with nothing kept, cut or reported: the character after its last
    /// whole record (its id and format from the log). Throws <see cref="InvalidDataException"/> on a
    /// corrupted log. For the file-level checks (a backup's characters) - never for play.
    /// </summary>
    public static Character ReadRaw(string path)
    {
        var r = LogReader.Read(SafeFile.ReadAllBytes(path), CharacterLog.IdOfPath(path));
        if (!r.Ok) throw new InvalidDataException($"{path}: {r.Corruption}");
        var c = Character.ParseRaw(r.State!.ToText(keepNullMembers: false));
        c.Id = r.Id;
        c.Format = Character.RecordFormat;
        return c;
    }

    /// <summary>
    /// <see cref="ReadRaw"/> with the game's checks on the character (its race and guilds in MDATA1:
    /// <see cref="Character.FromSaveText"/>): whether the game could play it. Nothing kept or reported.
    /// </summary>
    public static Character ReadChecked(string path)
    {
        var r = LogReader.Read(SafeFile.ReadAllBytes(path), CharacterLog.IdOfPath(path));
        if (!r.Ok) throw new InvalidDataException($"{path}: {r.Corruption}");
        var c = Character.FromSaveText(r.State!.ToText(keepNullMembers: false), path);
        c.Id = r.Id;
        c.Format = Character.RecordFormat;
        return c;
    }

    /// <summary>The log state of a character for the journal: its id, <c>seq</c>, hash and whether a torn tail is waiting to be cut; null when it has no log.</summary>
    public static (string Id, long Seq, string Hash, long TornBytes)? LogStateOf(Character c)
    {
        var log = c.SavedLog;
        if (log == null) return null;
        return (log.Id, log.Seq, log.Hash, log.Length - log.GoodLength);
    }

    // ------------------------------------------------------------------ saving

    /// <summary>
    /// The character saved in <paramref name="savesDir"/> for <paramref name="cause"/> (one of
    /// <see cref="SaveCause"/>; anything else throws): one record appended to its log, nothing when
    /// nothing changed, its first line when it has no file yet. A character with no id is given
    /// this run's for its name (<see cref="WorldIds.Ensure"/>). Throws when the character may not be
    /// written - its log corrupted, held back, or changed by something else since it was read - and
    /// when the write fails; the file is then as it was.
    /// </summary>
    public static AppendOutcome Save(Character c, string savesDir, string cause, string? detail = null)
    {
        SaveCause.Require(cause);
        string id = WorldIds.Ensure(c);
        string path = Full(new SaveFolder(savesDir).CharacterFile(id));
        // not even its folder in a saves folder this game must not write into (SafeFile.RefuseWritesUnder)
        if (SafeFile.IsRefused(path)) throw new UnauthorizedAccessException($"{path} is in a saves folder this version does not write into");
        lock (Gate)
            if (Held.TryGetValue(id, out var held))
                throw Refused(c, path, $"{held.Why}; it is not written until it is seen to in the game editor");
        c.Mods = Saves.ModTag?.Invoke();

        var log = c.SavedLog is CharacterLog own && string.Equals(own.Path, path, StringComparison.OrdinalIgnoreCase) ? own : null;
        // the log it was read from must still be the one open for its file: one let go (the world's files
        // replaced, the character deleted) or read afresh since (the file changed under it) is not written
        if (log != null)
            lock (Gate)
                if (!Logs.TryGetValue(path, out var current) || !ReferenceEquals(current, log))
                    throw Refused(c, path, "its file was replaced or changed since it was read");
        // a member the save has nothing new for (a party saved for one member's sale): the character's
        // bytes are the ones this log last took, so the merge patch would be empty - said at once,
        // without building the patch (the checks above still ran; nothing is written either way)
        byte[] now = JsonSerializer.SerializeToUtf8Bytes(c);
        if (log?.LastSaved is byte[] last && last.AsSpan().SequenceEqual(now)) return AppendOutcome.Unchanged;
        var node = ToLogNode(c);
        if (log == null)
        {
            if (File.Exists(path)) log = OpenLog(path);
            else
            {
                if (Path.GetDirectoryName(path) is { Length: > 0 } dir) Directory.CreateDirectory(dir);
                log = CharacterLog.Create(path, id, node, cause, detail, Options);
                lock (Gate) { Logs[path] = log; Corrupted.Remove(path); }
                c.SavedLog = log;
                c.Format = Character.RecordFormat;
                SaveJournal.Appended(log.Id, log.Seq, log.Hash);
                log.LastSaved = JsonSerializer.SerializeToUtf8Bytes(c);
                return AppendOutcome.Written;
            }
        }
        AppendOutcome outcome;
        try { outcome = log.Append(node, cause, detail); }
        catch (Exception e)
        {
            SaveJournal.WriteFailed(path, e);
            throw;
        }
        if (outcome == AppendOutcome.Refused) throw Refused(c, path, log.RefusedBecause ?? "refused");
        c.SavedLog = log;
        c.Format = Character.RecordFormat;
        log.LastSaved = JsonSerializer.SerializeToUtf8Bytes(c);
        if (outcome == AppendOutcome.Written)
        {
            SaveJournal.Appended(log.Id, log.Seq, log.Hash);
            AfterAppend(savesDir, log);
        }
        return outcome;
    }

    /// <summary>
    /// The 1 MB cap (docs/design/SAVES-0.2.md 4.9, 8): after the game appends to a log now past
    /// <see cref="WorldBackups.LogCapBytes"/>, the daily backup's sequence out of schedule - a checked
    /// backup, then the logs compacted against it, this one through the game's own object
    /// (<see cref="WorldBackups.LoadedLog"/>). The save itself is done: a backup that cannot be made is
    /// said in crash.log, and the game goes on.
    /// </summary>
    private static void AfterAppend(string savesDir, CharacterLog log)
    {
        if (log.Length <= WorldBackups.LogCapBytes) return;
        try
        {
            var r = WorldBackups.AfterAppend(savesDir, log.Length, DateTime.Now);
            if (r.Outcome != WorldBackups.DailyOutcome.NotDue)
                SaveRecovery.Log?.Invoke($"character log {log.Id} passed {WorldBackups.LogCapBytes:N0} bytes: {r}");
        }
        catch (Exception e)
        {
            SaveRecovery.Log?.Invoke($"character log {log.Id} passed {WorldBackups.LogCapBytes:N0} bytes, and no backup could be made to compact it against: {e.GetType().Name}: {e.Message}");
        }
    }

    private static IOException Refused(Character c, string path, string why)
    {
        bool first;
        lock (Gate) first = Told.Add("refused|" + path + "|" + why);
        if (first)
        {
            SaveRecovery.Log?.Invoke($"character {c.Name.TrimEnd()} ({path}) was not saved: {why}");
            SaveJournal.Refused(path, why);
        }
        return new CharacterHeldBackException($"{path} was not saved: {why}");
    }

    // ------------------------------------------------------------------ the folder

    /// <summary>
    /// Every character file in <c>characters/</c> (<c>*.jsonl</c>; nothing else is ever a character's),
    /// each with its status (7.4, 7.6), in file-name order. A corrupted log is reported here the first
    /// time it is found; a name clash is said in crash.log and the journal; a file held by
    /// something else for the moment is said in crash.log and left out of this listing. Reading only,
    /// but for the torn tails set aside.
    /// </summary>
    public static List<CharacterFileEntry> Scan(string savesDir)
    {
        var found = new List<CharacterFileEntry>();
        string[] files;
        try { files = new SaveFolder(savesDir).CharacterCandidates(); }
        catch { return found; }
        foreach (string f in files.OrderBy(f => f, StringComparer.Ordinal))
        {
            string id = CharacterLog.IdOfPath(f);
            if (!CharacterId.IsValid(id))
            {
                found.Add(new CharacterFileEntry(f, id, null, CharacterFileStatus.Corrupt, "its file name is no character id"));
                continue;
            }
            try
            {
                var log = OpenLog(f);
                found.Add(new CharacterFileEntry(f, id, NameIn(log.State), CharacterFileStatus.Ok, null));
            }
            catch (CharacterHeldBackException)
            {
                string? name;
                string why;
                lock (Gate)
                {
                    Corrupted.TryGetValue(Full(f), out var bad);
                    name = bad.Name;
                    why = bad.Why ?? "corrupted";
                }
                found.Add(new CharacterFileEntry(f, id, name, CharacterFileStatus.Corrupt, why));
            }
            catch (FileNotFoundException) { }
            catch (Exception ex) when (SafeFile.IsBusy(ex))
            {
                SaveRecovery.Busy(f, ex);
            }
            catch (Exception ex)
            {
                // a file that cannot be read at all (no access): said, and left out of this list
                SaveRecovery.Log?.Invoke($"character file {f} could not be read: {ex.GetType().Name}: {ex.Message}");
            }
        }

        // the name rules, and two names the same ignoring case: all of them held back
        for (int i = 0; i < found.Count; i++)
        {
            var e = found[i];
            if (e.Status != CharacterFileStatus.Ok) continue;
            if ((e.Name == null ? "has no name" : RenameReason(e.Name)) is string bad)
                found[i] = e with { Status = CharacterFileStatus.NameClash, Why = bad };
        }
        foreach (var same in found.Where(e => e.Name != null).GroupBy(e => NameRules.Key(e.Name)).Where(g => g.Count() > 1))
            foreach (var e in same.ToList())
            {
                int i = found.IndexOf(e);
                if (e.Status is CharacterFileStatus.Ok or CharacterFileStatus.NameClash)
                    found[i] = e with { Status = CharacterFileStatus.NameClash, Why = "has the same name as another character, ignoring case" };
            }

        lock (Gate)
        {
            Held.Clear();
            foreach (var e in found.Where(e => e.Status != CharacterFileStatus.Ok)) Held[e.Id] = (e.Status, $"{e.Status}: {e.Why}");
        }
        SayHeldBack(found);
        return found;
    }

    /// <summary>
    /// What the name rules say of a stored name (section 6): null when it is one they would store as
    /// it is; else why it needs a new one.
    /// </summary>
    private static string? RenameReason(string name)
    {
        var (clean, problem) = NameRules.Clean(name);
        if (problem is NameProblem.TooLong or NameProblem.TooManyBytes) return "is longer than 30 characters";
        if (problem != NameProblem.None) return "has a character names may not have";
        return clean == name ? null : "is not stored as the name rules store it";
    }

    /// <summary>
    /// The characters whose names clash, said once a run each in crash.log and the journal. No box: the
    /// game's start refuses a world that has any (<see cref="StartProblems"/>), so one found here came
    /// in while the game ran. Corrupted logs have their own box (<see cref="TellCorrupt"/>).
    /// </summary>
    private static void SayHeldBack(List<CharacterFileEntry> found)
    {
        foreach (var e in found.Where(e => e.Status == CharacterFileStatus.NameClash))
        {
            lock (Gate) if (!Told.Add("held|" + e.Id + "|" + e.Why)) continue;
            SaveRecovery.Log?.Invoke($"character {e.Name ?? e.Id} ({e.File}) {e.Why}: not loaded or written until it is renamed in the game editor");
            SaveJournal.HeldBack(e.File, e.Why ?? e.Status.ToString());
        }
    }

    // ------------------------------------------------------------------ the start

    /// <summary>
    /// What stops the game at its start (the owner's call, 2026-11-29): every file of <c>characters/</c>
    /// that is not a character the game may play - a 0.1 file, a 0.2 character whose name clashes (the
    /// name rules, or another's ignoring case), a corrupted log or a file that is no character - listed
    /// as the game editor lists them (<see cref="Tool.ToolCharacter.ListAll(IEnumerable{KeyValuePair{string, byte[]}})"/>).
    /// A log with only a torn last line is not among them: the game sets that line aside. A file held
    /// by something else for the moment is said in crash.log and left out. Reads only.
    /// </summary>
    public static List<Tool.ToolCharacter> StartProblems(string savesDir)
    {
        var files = new List<KeyValuePair<string, byte[]>>();
        string dir = new SaveFolder(savesDir).CharactersDir;
        try
        {
            if (!Directory.Exists(dir)) return new();
            foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
            {
                string rel = SaveFolder.CharactersName + "/" + Path.GetRelativePath(dir, f).Replace('\\', '/');
                try { files.Add(new(rel, SafeFile.ReadAllBytes(f))); }
                catch (Exception ex) when (SafeFile.IsBusy(ex)) { SaveRecovery.Busy(f, ex); }
                catch (Exception ex) { files.Add(new(rel, Array.Empty<byte>())); SaveRecovery.Log?.Invoke($"character file {f} could not be read: {ex.GetType().Name}: {ex.Message}"); }
            }
        }
        catch (Exception ex)
        {
            SaveRecovery.Log?.Invoke($"the characters folder {dir} could not be listed: {ex.GetType().Name}: {ex.Message}");
            return new();
        }
        return Tool.ToolCharacter.ListAll(files).Where(c => c.Status != Tool.ToolCharacterStatus.Ok).ToList();
    }

    /// <summary>
    /// The title's one box for <see cref="StartProblems"/>: each character by name (its file's name
    /// when it has none, anything invisible in a name spelt out) with its status in the game editor's
    /// words, and to open the game editor. Null when there are none.
    /// </summary>
    public static string? StartProblemsText(IReadOnlyList<Tool.ToolCharacter> problems)
    {
        if (problems.Count == 0) return null;
        string Who(Tool.ToolCharacter c) =>
            (c.Name.Length > 0 ? ConversionReport.Quote(c.Name.TrimEnd())[1..^1] : Path.GetFileName(c.File)) + " (" + c.StatusText + ")";
        return (problems.Count == 1 ? "This character needs to be fixed before OpenDejenol can start: " : "These characters need to be fixed before OpenDejenol can start: ")
               + string.Join(", ", problems.Select(Who)) + ".\n\n"
               + "Open the game editor to fix " + (problems.Count == 1 ? "it" : "them") + ", then start OpenDejenol again. OpenDejenol will close now.";
    }

    /// <summary>Whether the last scan held this character back (<see cref="Scan"/>).</summary>
    public static bool IsHeldBack(string? id)
    {
        if (id == null) return false;
        lock (Gate) return Held.ContainsKey(id);
    }

    /// <summary>
    /// Every character file's id and name, held-back and corrupted ones among them when a name could
    /// be read: what names are taken (6.2) and what the world's ids stand for (<see cref="WorldIds"/>).
    /// Files that cannot be read at all are left out. No box, no report.
    /// </summary>
    public static List<(string File, string Id, string Name)> Names(string savesDir)
    {
        var found = new List<(string, string, string)>();
        string[] files;
        try { files = new SaveFolder(savesDir).CharacterCandidates(); }
        catch { return found; }
        foreach (string f in files.OrderBy(f => f, StringComparer.Ordinal))
        {
            string id = CharacterLog.IdOfPath(f);
            string full = Full(f);
            var (length, ticks) = StateOf(full);
            string? name = null;
            lock (Gate)
            {
                if (Logs.TryGetValue(full, out var open) && open.Length == length) name = NameIn(open.State);
                else if (Corrupted.TryGetValue(full, out var bad) && bad.Length == length && bad.Ticks == ticks) name = bad.Name;
            }
            if (name == null)
            {
                try { name = NameIn(LogReader.Read(SafeFile.ReadAllBytes(full), id).State); }
                catch { }
            }
            if (!string.IsNullOrWhiteSpace(name)) found.Add((f, id, name));
        }
        return found;
    }

    /// <summary>Whether a new character may not take <paramref name="name"/>: a character in <c>characters/</c> has the same (<see cref="NameRules.Same"/>), loaded or not.</summary>
    public static bool NameTaken(string savesDir, string name) =>
        Names(savesDir).Any(e => NameRules.Same(e.Name, name));
}
