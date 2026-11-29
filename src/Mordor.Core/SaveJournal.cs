using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Mordor.Core;

/// <summary>
/// The port's own: <c>logs/saves-journal.log</c> in the saves folder, a plain-text line for each thing
/// the game does with a save file - the program opened and closed, a character loaded and unloaded
/// (with its log's id, seq and hash), every world file written, a file deleted, a log held back or cut
/// short - so that a report of lost progress comes with evidence
/// (docs/GAME_FILES.md, "The save journal"). It is local and never sent anywhere: the player
/// attaches it to an issue when asked.
///
/// Each line is the UTC time and the local offset, the process id in brackets (two copies of the
/// game writing the same folder show as two ids), the event, and its details. File names are
/// relative to the saves folder, '/' between the parts (characters/k7m2q9x4h1za.jsonl, world/automap/01.bin), and
/// only the world's files are followed - not this machine's, nor the mods' (<see cref="InJournal"/>); any path the system puts in an error message has the saves folder
/// and the home folder taken out. Over <see cref="Cap"/> bytes the oldest half goes.
///
/// It must never change the game: every call here is guarded and returns nothing, a line that cannot
/// be written is dropped, never the save, and with no <see cref="Open"/> (the tools, the tests) it does
/// nothing at all. The folder is not made for it: lines wait in memory until the game's own first
/// write makes the folder.
/// </summary>
public static class SaveJournal
{
    public const string FileName = SaveFolder.JournalName;

    /// <summary>The size past which the oldest half is dropped. Settable for the tests.</summary>
    public static long Cap { get; set; } = 1_000_000;

    private static readonly object Gate = new();
    private static readonly int Pid = Environment.ProcessId;
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly AsyncLocal<string?> Label = new();

    private static string? _folder;
    private static string? _path;
    private static bool _closed;
    private static readonly List<string> Waiting = new();
    /// <summary>What the journal last knew of each character log, by id: from its LOAD and UNLOAD lines and this run's appends.</summary>
    private static readonly Dictionary<string, LogSeen> Known = new(StringComparer.Ordinal);

    private sealed record LogSeen(long Seq, string Hash, string Time, int Pid, bool ByThisRun = false);

    /// <summary>The saves folder the journal is kept in, or null when it is not open.</summary>
    public static string? Folder => _folder;

    /// <summary>The journal file, or null when it is not open.</summary>
    public static string? PathNow => _path;

    // ---------------------------------------------------------------- the program

    /// <summary>
    /// The program has opened on <paramref name="savesDir"/>: the earlier LOAD and UNLOAD lines are read
    /// back for the verdicts on loads, and the OPEN line says the version, the system, the kind of saves folder,
    /// and whether the run before ended without a closing line.
    /// </summary>
    public static void Open(string savesDir, string kind, string version)
    {
        try
        {
            lock (Gate)
            {
                _folder = Path.GetFullPath(savesDir);
                _path = new SaveFolder(_folder).JournalFile;
                _closed = false;
                Waiting.Clear();
                Known.Clear();
                string previous = ReadBack();
                string os = System.Runtime.InteropServices.RuntimeInformation.OSDescription.Trim();
                string cpu = $"{System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture} on "
                           + System.Runtime.InteropServices.RuntimeInformation.OSArchitecture;
                Append($"OPEN OpenDejenol {version}; {os}; {cpu}; saves folder: {kind}; {previous}");
            }
        }
        catch { }
    }

    /// <summary>The last line of a run, said once: how the program is ending.</summary>
    public static void Closed(string how)
    {
        try
        {
            lock (Gate)
            {
                if (_folder == null || _closed) return;
                _closed = true;
                Append("CLOSE " + how);
            }
        }
        catch { }
    }

    /// <summary>For the tests: the journal let go, with no closing line, as a killed program leaves it.</summary>
    public static void Detach()
    {
        lock (Gate)
        {
            _folder = _path = null;
            _closed = false;
            Waiting.Clear();
            Known.Clear();
        }
    }

    // ---------------------------------------------------------------- characters in and out of play

    /// <summary>
    /// A character taken into play: <paramref name="how"/>, its log as read (<c>characters/&lt;id&gt;.jsonl</c>,
    /// its id, <c>seq</c> and hash after the last record, and a torn last line set aside), the
    /// character as loaded, and the log against what the journal last knew of it: the same, an OLDER
    /// log (a lower <c>seq</c>: put back from a backup), or one CHANGED by something else (the same
    /// <c>seq</c> and another hash, or a higher one than this game wrote). <paramref name="file"/> is
    /// kept for the callers; the log is the one the character carries.
    /// </summary>
    public static void Loaded(Character ch, string how, string? file = null)
    {
        if (_folder == null) return;
        try
        {
            var sb = new StringBuilder($"LOAD \"{ch.Name.TrimEnd()}\" {LogState(ch, out var state)}; how: {how}");
            if (state is { } s)
            {
                lock (Gate) sb.Append("; ").Append(Verdict(s.Id, s.Seq, s.Hash));
                if (s.TornBytes > 0) sb.Append($"; a torn last line of {s.TornBytes} bytes set aside");
                lock (Gate) Known[s.Id] = Known.TryGetValue(s.Id, out var was) ? was with { Seq = s.Seq, Hash = s.Hash } : new LogSeen(s.Seq, s.Hash, Stamp(out _), Pid);
            }
            sb.Append("; ").Append(Snapshot(ch));
            lock (Gate) Append(sb.ToString());
        }
        catch { }
    }

    /// <summary>The character's log as the LOAD and UNLOAD lines name it: file, id, <c>seq</c> and hash.</summary>
    private static string LogState(Character ch, out (string Id, long Seq, string Hash, long TornBytes)? state)
    {
        state = Storage.CharacterFiles.LogStateOf(ch);
        if (state is not { } s) return CharacterIsNew(ch);
        return $"file \"{CharacterPath(SaveFolder.CharacterFileName(s.Id))}\" id {s.Id} seq {s.Seq} hash {s.Hash}";
    }

    private static string CharacterIsNew(Character ch) =>
        CharacterId.IsValid(ch.Id) ? $"id {ch.Id}, no log read or written this run" : "no log";

    /// <summary>A character file's name as the journal writes it: relative to the saves folder, '/' between the parts.</summary>
    private static string CharacterPath(string fileName) => SaveFolder.CharactersName + "/" + fileName;

    /// <summary>
    /// A character let go of: <paramref name="how"/>, its log's id, <c>seq</c> and hash, and whether a
    /// save was written as it happened. Null for <paramref name="saved"/>, where the unload itself
    /// writes nothing, says instead when this run last appended to the log, or that it never did.
    /// </summary>
    public static void Unloaded(Character ch, string how, bool? saved)
    {
        if (_folder == null) return;
        try
        {
            string where = LogState(ch, out var state);
            string said;
            lock (Gate)
                said = saved switch
                {
                    true => "saved as it happened",
                    false => "NOT saved as it happened",
                    null => state is { } s && Known.TryGetValue(s.Id, out var k) && k.ByThisRun ? $"last saved by this run {k.Time}" : "NOT saved by this run",
                };
            lock (Gate)
            {
                if (state is { } s) Known[s.Id] = Known.TryGetValue(s.Id, out var k) ? k with { Seq = s.Seq, Hash = s.Hash } : new LogSeen(s.Seq, s.Hash, Stamp(out _), Pid);
                Append($"UNLOAD \"{ch.Name.TrimEnd()}\" {where}; how: {how}; {said}");
            }
        }
        catch { }
    }

    /// <summary>
    /// A record appended to a character's log (Storage.CharacterFiles): no line - the log has the
    /// record's <c>seq</c>, time, cause and hash (docs/design/SAVES-0.2.md 4.10) - but remembered, so the
    /// next LOAD of it is judged against it.
    /// </summary>
    public static void Appended(string id, long seq, string hash)
    {
        if (_folder == null) return;
        try
        {
            Stamp(out string time);
            lock (Gate) Known[id] = new LogSeen(seq, hash, time, Pid, ByThisRun: true);
        }
        catch { }
    }

    /// <summary>A character log's torn last line, cut short by a crash, set aside to <paramref name="keptAt"/> (Storage.CharacterFiles).</summary>
    public static void TornTail(string path, int bytes, string reason, string? keptAt)
    {
        if (_folder is not string folder) return;
        try
        {
            if (InJournal(path) is not string name) return;
            string kept = keptAt == null ? "it could not be kept" : "set aside to \"" + Path.GetRelativePath(folder, Path.GetFullPath(keptAt)).Replace(Path.DirectorySeparatorChar, '/') + "\"";
            lock (Gate) Append($"TORN \"{name}\" its last line, {bytes} bytes, cut short ({reason}): {kept}; loaded at the record before");
        }
        catch { }
    }

    /// <summary>A character file that is not loaded or written: a corrupted log, or one that waits for the Save Tool (Storage.CharacterFiles).</summary>
    public static void HeldBack(string path, string why)
    {
        if (_folder == null) return;
        try
        {
            if (InJournal(path) is not string name) return;
            lock (Gate) Append($"HELD-BACK \"{name}\" {why}; not loaded and not written");
        }
        catch { }
    }

    /// <summary>A character save refused: its log may not be written (changed by something else, held back).</summary>
    public static void Refused(string path, string why)
    {
        if (_folder == null) return;
        try
        {
            if (InJournal(path) is not string name) return;
            lock (Gate) Append($"WRITE-REFUSED \"{name}\" {why}; {Reason()}");
        }
        catch { }
    }

    // ---------------------------------------------------------------- the files

    /// <summary>
    /// What the saves that follow are for, until the scope is disposed: "autosave", "arrival in town".
    /// Scopes inside scopes are joined, outermost first. The call stack is written beside it anyway.
    /// </summary>
    public static Scope Because(string why)
    {
        string? was = Label.Value;
        try { Label.Value = was == null ? why : was + " / " + why; } catch { }
        return new Scope(() => Label.Value = was);
    }

    public readonly struct Scope : IDisposable
    {
        private readonly Action? _end;
        internal Scope(Action end) => _end = end;
        public void Dispose() { try { _end?.Invoke(); } catch { } }
    }

    /// <summary>A world file written whole (SafeFile): its name, size, short hash and why. A character's log is appended to, and has no WRITE line (<see cref="Appended"/>).</summary>
    public static void Wrote(string path, byte[] bytes)
    {
        if (_folder == null) return;
        try
        {
            if (InJournal(path) is not string name) return;
            string hash = Short(bytes);
            var sb = new StringBuilder($"WRITE \"{name}\" {bytes.Length} bytes sha {hash}; {Reason()}");
            lock (Gate) Append(sb.ToString());
        }
        catch { }
    }

    /// <summary>A save that could not be written: the file kept what it had.</summary>
    public static void WriteFailed(string path, Exception e)
    {
        if (_folder == null) return;
        try
        {
            if (InJournal(path) is not string name) return;
            lock (Gate) Append($"WRITE-FAILED \"{name}\"; {Reason()}; {e.GetType().Name}: {e.Message}");
        }
        catch { }
    }

    /// <summary>A save file deleted by the game.</summary>
    public static void Deleted(string path)
    {
        if (_folder == null) return;
        try
        {
            if (InJournal(path) is not string name) return;
            lock (Gate) Append($"DELETE \"{name}\"; {Reason()}");
        }
        catch { }
    }

    /// <summary>A world file that would not read, moved aside to <paramref name="to"/> (Storage.WorldFiles): never written over.</summary>
    public static void SetAside(string from, string to)
    {
        if (_folder is not string folder) return;
        try
        {
            if (InJournal(from) is not string a) return;
            string b = Path.GetRelativePath(folder, Path.GetFullPath(to)).Replace('\\', '/');
            lock (Gate) Append($"SET-ASIDE \"{a}\" to \"{b}\", damaged; {Reason()}");
        }
        catch { }
    }

    // ---------------------------------------------------------------- the parts

    /// <summary>
    /// A character in one line: guild and level, that guild's experience, gold on hand and in the
    /// bank, the six statistics, and the dungeon level and square, or town.
    /// </summary>
    public static string Snapshot(Character c)
    {
        try
        {
            var g = c.Guilds.Count > 0 ? c.Guilds[0] : null;
            var s = c.Stats;
            string stats = s.Length >= 6 ? $"Str {s[0]} Int {s[1]} Wis {s[2]} Con {s[3]} Cha {s[4]} Dex {s[5]}" : "no stats";
            string where = c.DungeonLevel > 0 ? $"level {c.DungeonLevel} at {c.X},{c.Y}" : "town";
            return $"{(g == null ? "no guild" : g.Guild + " " + g.Level)}, xp {g?.Experience ?? 0}, "
                 + $"gold {c.GoldOnHandWhole} + {c.GoldInBankWhole} in bank, {stats}, {where}";
        }
        catch { return "(no snapshot)"; }
    }

    /// <summary>The first 12 hex digits of the SHA-256.</summary>
    public static string Short(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes))[..12].ToLowerInvariant();

    /// <summary>
    /// The file's name when it is one the journal follows, relative to the saves folder with '/' between
    /// the parts ("characters/Hob.json", "world/automap/01.bin", "saves-format.json"): the world, not this
    /// machine's files (config/, logs/, recovery/, backups/, exports/, the lock), not a .tmp, and not a
    /// mod's own files (mods/: the DPS Meter's tally, written every quiet second of a fight, would push
    /// the characters' history out; docs/design/SAVES-0.2.md 9.1).
    /// </summary>
    private static string? InJournal(string path)
    {
        if (_folder is not string folder) return null;
        string full = Path.GetFullPath(path);
        string root = Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar;
        if (!full.StartsWith(root, OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase)) return null;
        string rel = full[root.Length..].Replace('\\', '/');
        string name = Path.GetFileName(full);
        if (name.EndsWith(SafeFile.TempSuffix, StringComparison.OrdinalIgnoreCase) || name.EndsWith(".ini", StringComparison.OrdinalIgnoreCase)
            || SaveRecovery.IsModFile(name)) return null;
        int slash = rel.IndexOf('/');
        if (slash < 0) return string.Equals(rel, SaveFolder.FormatName, StringComparison.OrdinalIgnoreCase) ? rel : null;
        string top = rel[..slash];
        return string.Equals(top, SaveFolder.CharactersName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(top, SaveFolder.WorldName, StringComparison.OrdinalIgnoreCase) ? rel : null;
    }

    /// <summary>
    /// A log read against what the journal last knew of it (an append, a LOAD or an UNLOAD, this run's
    /// or an earlier one's). Under <see cref="Gate"/>.
    /// </summary>
    private static string Verdict(string id, long seq, string hash)
    {
        if (!Known.TryGetValue(id, out var k)) return "not in the journal before";
        if (k.Seq == seq && k.Hash == hash) return $"as the journal last knew it {k.Time}";
        if (seq < k.Seq) return $"OLDER than the journal last knew it {k.Time} (seq {k.Seq}): put back from a copy?";
        if (seq == k.Seq) return $"CHANGED since {k.Time} (seq {k.Seq}, hash {k.Hash}): something else wrote it";
        return $"NEWER than the journal last knew it {k.Time} (seq {k.Seq}): written by something else since";
    }

    /// <summary>
    /// Who asked for the write: the label of any <see cref="Because"/> scope, then the call stack's
    /// first frames in the port - the save routine ("via") and the code that called it ("from").
    /// </summary>
    private static string Reason()
    {
        string? label = Label.Value;
        var via = new List<string>();
        var from = new List<string>();
        try
        {
            var core = typeof(SaveJournal).Assembly;
            foreach (var frame in new StackTrace(1, false).GetFrames())
            {
                if (frame.GetMethod() is not System.Reflection.MethodBase m || m.DeclaringType is not Type t) continue;
                if (t == typeof(SaveJournal) || t == typeof(SafeFile) || t == typeof(Storage.WorldFiles)) continue;
                string? ns = t.Namespace;
                if (ns != null && !ns.StartsWith("Mordor", StringComparison.Ordinal)) continue;
                string name = Pretty(t, m);
                var into = t.Assembly == core && from.Count == 0 ? via : from;
                if (into.Count > 0 && into[^1] == name) continue;
                if (into == via && via.Count >= 2) continue;
                into.Add(name);
                if (from.Count >= 2) break;
            }
        }
        catch { }
        string stack = (via.Count > 0 ? "via " + string.Join(" < ", via) : "")
                     + (from.Count > 0 ? (via.Count > 0 ? " " : "") + "from " + string.Join(" < ", from) : "");
        if (stack == "") stack = "from an unknown caller";
        return label == null ? stack : label + "; " + stack;
    }

    /// <summary>Type.Method, with the compiler's names for async methods and lambdas read back.</summary>
    private static string Pretty(Type t, System.Reflection.MethodBase m)
    {
        string method = m.Name;
        while (t.Name.StartsWith('<') && t.DeclaringType != null)
        {
            if (method == "MoveNext" || method.StartsWith('<')) method = Inner(t.Name) is { Length: > 0 } inner ? inner : method;
            t = t.DeclaringType;
        }
        if (method.StartsWith('<')) method = Inner(method);
        // a constructor, or a handler a constructor wired up: the compiler's ".ctor", "-ctor" in a nested name
        method = method.TrimStart('.', '-');
        string type = t.Name;
        int tick = type.IndexOf('`');
        if (tick > 0) type = type[..tick];
        return type + "." + method;

        static string Inner(string s)
        {
            // "<Name>d__4", "<Name>b__2_0", and an async lambda's "<<Name>b__2_0>d": the first name inside
            string inner = s.TrimStart('<');
            int b = inner.IndexOf('>');
            return b >= 0 ? inner[..b] : s;
        }
    }

    private static string Stamp(out string utc)
    {
        var now = DateTimeOffset.Now;
        utc = now.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
        var off = now.Offset;
        return utc + " " + (off < TimeSpan.Zero ? "-" : "+") + off.ToString(@"hh\:mm", CultureInfo.InvariantCulture);
    }

    /// <summary>One line, appended and flushed, the folder and home path taken out. Under <see cref="Gate"/>.</summary>
    private static void Append(string body, string? stamp = null)
    {
        if (_folder is not string folder || _path is not string path) return;
        stamp ??= Stamp(out _);
        string line = Scrub($"{stamp} [{Pid}] {body}".Replace('\r', ' ').Replace('\n', ' '), folder);
        Waiting.Add(line);
        if (Waiting.Count > 200) Waiting.RemoveAt(0);
        // not made here: the game's own first write makes the folder, and the waiting lines go then;
        // nothing at all in a folder this game must not write into (a 0.1 folder at the title)
        if (!Directory.Exists(folder) || SafeFile.IsRefused(path)) return;
        try
        {
            if (Path.GetDirectoryName(path) is { Length: > 0 } logs) Directory.CreateDirectory(logs);
            var text = new StringBuilder();
            foreach (string w in Waiting) text.Append(w).Append(Environment.NewLine);
            Waiting.Clear();
            byte[] bytes = Utf8.GetBytes(text.ToString());
            long length;
            using (var fs = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
            {
                fs.Write(bytes, 0, bytes.Length);
                fs.Flush();
                length = fs.Length;
            }
            if (length > Cap) Trim(path);
        }
        catch { Waiting.Clear(); }   // the line is dropped; the save it describes is not touched
    }

    /// <summary>Over the cap: the newest half kept, from a line's start.</summary>
    private static void Trim(string path)
    {
        try
        {
            byte[] all = File.ReadAllBytes(path);
            long keep = Math.Max(1, Cap / 2);
            int from = (int)Math.Max(0, all.Length - keep);
            while (from < all.Length && from > 0 && all[from - 1] != (byte)'\n') from++;
            string temp = path + SafeFile.TempSuffix;
            File.WriteAllBytes(temp, all[from..]);
            File.Move(temp, path, overwrite: true);
        }
        catch { }
    }

    private static string Scrub(string line, string folder)
    {
        string trimmed = Path.TrimEndingDirectorySeparator(folder);
        line = line.Replace(trimmed + Path.DirectorySeparatorChar, "", StringComparison.OrdinalIgnoreCase)
                   .Replace(trimmed, "<saves>", StringComparison.OrdinalIgnoreCase);
        try
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (home.Length > 1) line = line.Replace(Path.TrimEndingDirectorySeparator(home), "~", StringComparison.OrdinalIgnoreCase);
        }
        catch { }
        return line;
    }

    private static readonly Regex LogLine = new(@"^(\S+) \S+ \[(\d+)\] (?:LOAD|UNLOAD) "".*?"" file ""[^""]*"" id ([0-9a-z]+) seq (\d+) hash ([0-9a-f]+)", RegexOptions.CultureInvariant);
    private static readonly Regex RunLine = new(@"^(\S+) \S+ \[(\d+)\] (OPEN|CLOSE)\b", RegexOptions.CultureInvariant);

    /// <summary>
    /// The journal so far, read for the character logs it saw loaded and unloaded, and the run before this one: whether its OPEN has a
    /// CLOSE from the same process after it. Under <see cref="Gate"/>.
    /// </summary>
    private static string ReadBack()
    {
        string? lastOpenTime = null;
        string? lastOpenPid = null;
        bool closed = false;
        try
        {
            if (_path == null || !File.Exists(_path)) return "no earlier run in the journal";
            foreach (string line in File.ReadLines(_path))
            {
                var w = LogLine.Match(line);
                if (w.Success && long.TryParse(w.Groups[4].Value, out long seq))
                {
                    Known[w.Groups[3].Value] = new LogSeen(seq, w.Groups[5].Value, w.Groups[1].Value,
                                                           int.TryParse(w.Groups[2].Value, out int p) ? p : 0);
                    continue;
                }
                var r = RunLine.Match(line);
                if (!r.Success) continue;
                if (r.Groups[3].Value == "OPEN") { lastOpenTime = r.Groups[1].Value; lastOpenPid = r.Groups[2].Value; closed = false; }
                else if (r.Groups[2].Value == lastOpenPid) closed = true;
            }
        }
        catch { return "the journal could not be read back"; }
        if (lastOpenTime == null) return "no earlier run in the journal";
        return closed
            ? $"the previous run [{lastOpenPid}] closed"
            : $"the previous run [{lastOpenPid}], opened {lastOpenTime}, has NO CLOSING LINE: it crashed, was killed, or is still running";
    }
}
