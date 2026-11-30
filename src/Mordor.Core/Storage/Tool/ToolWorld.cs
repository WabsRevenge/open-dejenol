using System.Globalization;
using Mordor.Core.Storage.Binary;
using Mordor.Core.Storage.Log;

namespace Mordor.Core.Storage.Tool;

/// <summary>How the Save Tool opens a world.</summary>
public sealed class ToolOptions
{
    /// <summary>Opened read-only even when it could be written.</summary>
    public bool ReadOnly { get; init; }
    /// <summary>Written as <c>by</c> on the records the tool appends: "Save Tool 0.2.0".</summary>
    public string By { get; init; } = "Save Tool";
    /// <summary>The clock a record's time is read from (a test puts its own).</summary>
    public Func<DateTime> Clock { get; init; } = () => DateTime.UtcNow;
    /// <summary>The player's Mordor folder, for a 0.1 source's races and guilds (MDATA1); none needed for a 0.2 world.</summary>
    public string? GameDir { get; init; }
    /// <summary>Asked for the game folder only when a 0.1 source needs one and <see cref="GameDir"/> is null (the one the game itself would find).</summary>
    public Func<string?>? FindGameDir { get; init; }
}

/// <summary>What the name box says of a name typed for a character (<see cref="ToolWorld.CheckName"/>).</summary>
public sealed class NameCheck
{
    /// <summary>The name as it would be stored (<see cref="NameRules.Clean"/>).</summary>
    public string Clean { get; init; } = "";
    public NameProblem Problem { get; init; }
    /// <summary>The character that already has this name, ignoring case (6.2), held back or not.</summary>
    public ToolCharacter? TakenBy { get; init; }
    /// <summary>The name is the character's own already, exactly.</summary>
    public bool Unchanged { get; init; }
    public bool Ok => Problem == NameProblem.None && TakenBy == null && !Unchanged;

    /// <summary>The box's title and text for a refusal, as the game's (<see cref="NameRules.Box"/>); ("", "") when it is fine.</summary>
    public (string Title, string Text) Box =>
        Problem != NameProblem.None ? NameRules.Box(Problem)
        : TakenBy != null ? ("Sorry!", $"That name is taken: {TakenBy.Name} ({TakenBy.Id}) has it, and two characters may not share a name, whatever its case.")
        : Unchanged ? ("Sorry!", "That is the character's name already.")
        : ("", "");
}

/// <summary>Exact matches of a name in the world's history (Hall of Records, Library finders) and the guildmasters held by a character.</summary>
public sealed record ReferenceCount(int Records, int LibraryFinders, int Guildmasters)
{
    public int Total => Records + LibraryFinders + Guildmasters;
    public override string ToString() =>
        $"{Records} in the Hall of Records, {LibraryFinders} Library finder{(LibraryFinders == 1 ? "" : "s")}, {Guildmasters} guildmaster{(Guildmasters == 1 ? "" : "s")}";
}

/// <summary>What an edit came to.</summary>
public sealed class EditResult
{
    public bool Ok { get; init; }
    /// <summary>Why not, when not: the box's title and text.</summary>
    public string Title { get; init; } = "";
    public string Text { get; init; } = "";
    /// <summary>The backup taken before the write.</summary>
    public string? Backup { get; init; }
    /// <summary>The record appended (its seq), when one was.</summary>
    public long? Seq { get; init; }
    /// <summary>References rewritten with a rename.</summary>
    public ReferenceCount? Rewritten { get; init; }
    /// <summary>The id an upgraded 0.1 character was given (<see cref="ToolWorld.Upgrade"/>).</summary>
    public string? NewId { get; init; }

    public static EditResult Refused(string title, string text) => new() { Ok = false, Title = title, Text = text };
}

/// <summary>
/// A world open in the Save Tool (docs/design/SAVES-0.2.md 10.2): a 0.2 saves folder read-write, or
/// read-only - a zip, a 0.1 folder, a world another program has open (<c>world.lock</c>), or one asked
/// for read-only. Every write takes an event backup first (<see cref="WorldBackups.TakeEvent"/>) and goes
/// through the game's own writers: a character's change is one record appended to its log
/// (<see cref="CharacterLog"/>, cause <see cref="Cause"/>), a world file through
/// <see cref="WorldFiles.Write"/> (temp, flush, the old one kept as <c>.prev</c>). While it is open
/// read-write the tool holds <c>world.lock</c> itself, so a game started meanwhile is refused.
/// </summary>
public sealed partial class ToolWorld : IDisposable
{
    /// <summary>The cause of every record the tool writes (4.5, approved 2026-11-28).</summary>
    public const string Cause = "edited in Save Tool";

    private readonly ToolOptions _options;
    private WorldLock? _lock;
    private WorldSnapshot _snapshot;

    public string Source { get; }
    public bool IsFolder { get; }
    public WorldKind Kind { get; private set; }
    public bool ReadOnly { get; private set; }
    /// <summary>Why the world is read-only, for the banner; null when it is not.</summary>
    public string? ReadOnlyReason { get; private set; }
    /// <summary>Read-only because another program (OpenDejenol, or another Save Tool) holds its <c>world.lock</c>.</summary>
    public bool HeldByOther { get; private set; }
    public int Format { get; private set; }
    public string WrittenBy { get; private set; } = "";
    /// <summary>The copy of the game data the world was last played on (saves-format.json's GameData), or null.</summary>
    public string? GameDataCopy { get; private set; }
    public IReadOnlyList<ToolCharacter> Characters { get; private set; } = Array.Empty<ToolCharacter>();
    /// <summary>For a 0.1 source: its reading (V01Reader), or null when it could not be read (<see cref="V01Error"/>).</summary>
    public SaveWorld? V01 { get; private set; }
    public string? V01Error { get; private set; }
    /// <summary>The world's theme (config/settings.ini [Appearance] Theme): Light, Dark or System.</summary>
    public string Theme => _snapshot.Theme();
    public WorldSnapshot Snapshot => _snapshot;
    /// <summary>How the world was opened: the game folder the tool was given or finds (the Game data page makes copies from it), the backups.</summary>
    public ToolOptions Options => _options;
    private SaveFolder Folder => new(Source);

    private ToolWorld(string source, ToolOptions options, WorldSnapshot snapshot)
    {
        Source = source;
        _options = options;
        _snapshot = snapshot;
        IsFolder = !snapshot.FromZip;
    }

    /// <summary>
    /// Opens a folder or a zip. A 0.2 folder opens read-write unless <see cref="ToolOptions.ReadOnly"/>,
    /// or another program holds its <c>world.lock</c> (<see cref="WorldLock.HeldByOther"/>): then
    /// read-only, with <see cref="ReadOnlyReason"/> naming the holder. Throws
    /// <see cref="FileNotFoundException"/> when there is no folder or zip at <paramref name="source"/>.
    /// </summary>
    public static ToolWorld Open(string source, ToolOptions? options = null)
    {
        options ??= new ToolOptions();
        var w = new ToolWorld(source, options, WorldSnapshot.Load(source));
        w.Kind = w._snapshot.Kind;
        if (w._snapshot.FromZip) w.MakeReadOnly("It is a zip: the tool reads a zip and never writes one.");
        else if (w.Kind == WorldKind.V01) w.MakeReadOnly("It is a 0.1 saves folder: the tool never writes one. Convert it to 0.2 first.");
        else if (w.Kind == WorldKind.TooNew) w.MakeReadOnly("A newer OpenDejenol wrote it: this tool cannot change it safely.");
        else if (w.Kind == WorldKind.Empty) w.MakeReadOnly("There is no world in it.");
        else if (w.Kind == WorldKind.Original) w.MakeReadOnly("It is the original game's saves (its DATA folder): the tool reads them only, to convert them.");
        else if (options.ReadOnly) w.MakeReadOnly("It was opened read-only.");
        else w.TakeLock();
        w.Load();
        return w;
    }

    private void MakeReadOnly(string why)
    {
        ReadOnly = true;
        ReadOnlyReason ??= why;
    }

    /// <summary>The world locked for the tool, or read-only when something else has it.</summary>
    private void TakeLock()
    {
        if (WorldLock.Read(Source) is WorldLock.Holder h && WorldLock.HeldByOther(h, DateTime.UtcNow))
        {
            HeldByOther = true;
            MakeReadOnly(LockedText(h));
            return;
        }
        _lock = WorldLock.Take(Source, out var other, out string? error);
        HeldByOther = _lock == null && other != null;
        if (_lock == null)
            MakeReadOnly(other != null ? LockedText(other) : $"Its world.lock could not be written ({error}), so nothing may be written to it.");
    }

    /// <summary>The banner over a world another program has open.</summary>
    public static string LockedText(WorldLock.Holder h) =>
        $"It is open in another program ({h.Describe()}): OpenDejenol, or another Save Tool. "
        + "It is shown read-only. Close that program, then open the world again to make changes.";

    /// <summary>Everything read again from the source (after a write, or to see a change made elsewhere).</summary>
    public void Reload()
    {
        _snapshot = WorldSnapshot.Load(Source);
        Kind = _snapshot.Kind;
        Load();
    }

    private void Load()
    {
        (Format, WrittenBy, GameDataCopy) = _snapshot.Marker();
        V01 = null;
        V01Error = null;
        if (Kind == WorldKind.V01)
        {
            Characters = Array.Empty<ToolCharacter>();
            string? game = RaceData.All.Count == 0 ? _options.GameDir ?? _options.FindGameDir?.Invoke() : null;
            if (game != null)
            {
                try { Mdata1.LoadFrom(game); RaceData.LoadFrom(game); GuildData.LoadFrom(game); }
                catch (Exception e) { V01Error = $"the game's MDATA1 could not be read from {game}: {e.Message}"; return; }
            }
            if (RaceData.All.Count == 0) { V01Error = "a 0.1 character's race and guilds are read from the game's MDATA1: no game folder was given"; return; }
            try { V01 = V01Reader.Read(Source); }
            catch (Exception e) { V01Error = $"{e.GetType().Name}: {e.Message}"; }
            return;
        }
        Characters = ToolCharacter.ListAll(_snapshot);
    }

    /// <summary>The character with this id, or null.</summary>
    public ToolCharacter? Find(string id) => Characters.FirstOrDefault(c => c.Id == id);

    // ------------------------------------------------------------------ names

    /// <summary>
    /// The live check of the rename box (and the upgrade's): the name cleaned and held to the rules
    /// (6.1), then to every name in the world (6.2) - the held-back characters' too - but the
    /// character's own. A 0.1 character is not in the world yet, so its own name is a new one to it.
    /// </summary>
    public NameCheck CheckName(string id, string raw)
    {
        var (clean, problem) = NameRules.Clean(raw);
        var self = Find(id);
        if (problem != NameProblem.None) return new NameCheck { Clean = clean, Problem = problem };
        var taken = Characters.FirstOrDefault(c => c.Id != id && c.HoldsName && NameRules.Same(c.Name, clean));
        bool unchanged = self is { Status: not ToolCharacterStatus.V01 } && string.Equals(self.Name, clean, StringComparison.Ordinal);
        return new NameCheck { Clean = clean, Problem = problem, TakenBy = taken, Unchanged = unchanged };
    }

    // ------------------------------------------------------------------ references

    /// <summary>
    /// Where a rename would rewrite references: Hall of Records holders and Library finders that are
    /// exactly <paramref name="name"/> (3.2: history, kept as name text), and the guildmasters held by
    /// the character's id (their stored name is for display; the mastership follows the id).
    /// </summary>
    public ReferenceCount References(string id, string name)
    {
        int records = 0, finders = 0, masters = 0;
        if (ReadWorld(SaveFolder.RecordsName, RecordsCodec.Decode) is HallRecords hall)
            records = hall.Records.Values.Count(r => r != null && string.Equals(r.Holder, name, StringComparison.Ordinal));
        if (ReadWorld(SaveFolder.LibraryName, LibraryCodec.Decode) is Librarian.Store lib)
            finders = lib.Entries.Values.Count(e => e != null && string.Equals(e.Name, name, StringComparison.Ordinal));
        if (ReadWorld(SaveFolder.GuildmastersName, GuildmastersCodec.Decode) is Guildmasters gm)
            masters = gm.Held.Values.Count(h => h != null && h.Id == id);
        return new ReferenceCount(records, finders, masters);
    }

    private T? ReadWorld<T>(string name, Func<byte[], T> decode) where T : class
    {
        if (!_snapshot.Files.TryGetValue(SaveFolder.WorldName + "/" + name, out var bytes)) return null;
        try { return decode(bytes); }
        catch (SaveFileException) { return null; }
    }

    // ------------------------------------------------------------------ edits

    /// <summary>
    /// Renames a character (10.2): the name checked as <see cref="CheckName"/> checks it, an event
    /// backup taken, and one record appended to its log - cause <see cref="Cause"/>, detail
    /// "renamed". With <paramref name="rewriteReferences"/>, the exact matches of the old name in the
    /// Hall of Records and the Library's finders, and the guildmasters held by the id, are given the
    /// new name too. A log that is corrupted, or changed since it was listed, is not written.
    /// </summary>
    public EditResult Rename(string id, string raw, bool rewriteReferences)
    {
        if (Refusal(id, out var c) is EditResult no) return no;
        var check = CheckName(id, raw);
        if (!check.Ok) { var (t, x) = check.Box; return EditResult.Refused(t, x); }
        string old = c!.Name;
        var r = Edit(c, "renamed", state => With(state, "Name", new JString(check.Clean)));
        if (!r.Ok || !rewriteReferences) { Reload(); return r; }
        var rewritten = RewriteReferences(id, old, check.Clean);
        Reload();
        return new EditResult { Ok = true, Backup = r.Backup, Seq = r.Seq, Rewritten = rewritten };
    }

    /// <summary>The refusals before a character's log is written: the world read-only, no such character, a corrupted file, a 0.1 one (Upgrade it first).</summary>
    private EditResult? Refusal(string id, out ToolCharacter? c)
    {
        c = Find(id);
        if (ReadOnly) return EditResult.Refused("Read-only", "This world is open read-only: " + ReadOnlyReason);
        if (c == null) return EditResult.Refused("Sorry!", $"There is no character {id} in this world.");
        if (c.Status == ToolCharacterStatus.Corrupt)
            return EditResult.Refused("Sorry!", "This file is corrupt, so nothing is written to it. " + string.Join(" ", c.Reasons));
        if (c.Status == ToolCharacterStatus.V01)
            return EditResult.Refused("Sorry!", "This character is in the 0.1 format: Upgrade it first.");
        return null;
    }

    /// <summary>One record appended to the character's log, after the event backup; the log read afresh first.</summary>
    private EditResult Edit(ToolCharacter c, string detail, Func<JObject, JObject> change, bool takeBackup = true)
    {
        string path = Path.Combine(Source, c.File.Replace('/', Path.DirectorySeparatorChar));
        var logOptions = new CharacterLogOptions { By = _options.By, Clock = _options.Clock };
        var open = CharacterLog.Open(path, logOptions);
        if (open.Status != LogOpenStatus.Loaded)
            return EditResult.Refused("Sorry!", open.Status == LogOpenStatus.Missing
                ? "The character's file is gone: the world changed since it was opened. Open it again."
                : "The character's log is corrupted now: " + open.Corruption);
        if (c.Log?.Hash != open.Log!.Hash || c.Log?.Seq != open.Log.Seq)
            return EditResult.Refused("Sorry!", "The character's log changed since the world was opened. Open it again, then make the change.");

        // the world kept first in a before-edit event backup (docs/design/SAVES-0.2.md 8), stamped by the
        // tool's clock in local time as every backup's name is; one that cannot be made stops the edit
        // (not again for a record that follows an edit in the same change, whose backup already holds the world)
        string? backup = null;
        if (takeBackup)
        {
            var taken = ToolBackups.Take(Source, WorldBackups.Events.Edit, _options.Clock().ToLocalTime());
            if (!taken.Ok) return EditResult.Refused("Sorry!", "The backup taken before every change could not be written, so nothing was changed: " + taken.Error);
            backup = taken.Path;
        }

        // a torn last line is cut off by the append: its bytes are kept first, as the game keeps them (4.6)
        if (open.Torn is TornTail torn)
        {
            string aside = Path.Combine(Folder.DamagedDir, $"{c.Id}-{_options.Clock().ToLocalTime().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}.tail");
            Directory.CreateDirectory(Folder.DamagedDir);
            SafeFile.WriteAllBytes(aside, torn.Bytes);
        }

        var log = open.Log;
        var outcome = log.Append(change(log.State), Cause, detail);
        if (outcome == AppendOutcome.Refused)
            return EditResult.Refused("Sorry!", "The character's log could not be written: " + log.RefusedBecause);
        return new EditResult { Ok = true, Backup = backup, Seq = outcome == AppendOutcome.Written ? log.Seq : null };
    }

    private ReferenceCount RewriteReferences(string id, string old, string name)
    {
        int records = 0, finders = 0, masters = 0;
        var f = Folder;
        if (ReadWorld(SaveFolder.RecordsName, RecordsCodec.Decode) is HallRecords hall)
        {
            foreach (var r in hall.Records.Values)
                if (r != null && string.Equals(r.Holder, old, StringComparison.Ordinal)) { r.Holder = name; records++; }
            if (records > 0) WorldFiles.Write(f.RecordsFile, RecordsCodec.Encode(hall));
        }
        if (ReadWorld(SaveFolder.LibraryName, LibraryCodec.Decode) is Librarian.Store lib)
        {
            foreach (var e in lib.Entries.Values)
                if (e != null && string.Equals(e.Name, old, StringComparison.Ordinal)) { e.Name = name; finders++; }
            if (finders > 0) WorldFiles.Write(f.LibraryFile, LibraryCodec.Encode(lib));
        }
        if (ReadWorld(SaveFolder.GuildmastersName, GuildmastersCodec.Decode) is Guildmasters gm)
        {
            foreach (var h in gm.Held.Values)
                if (h != null && h.Id == id) { h.Name = name; masters++; }
            if (masters > 0) WorldFiles.Write(f.GuildmastersFile, GuildmastersCodec.Encode(gm));
        }
        return new ReferenceCount(records, finders, masters);
    }

    private static JObject With(JObject o, string key, JNode value) =>
        new(o.Members.Where(kv => kv.Key != key).Append(new KeyValuePair<string, JNode>(key, value)));

    private static JObject Without(JObject o, string key) =>
        new(o.Members.Where(kv => kv.Key != key));

    // ------------------------------------------------------------------ history, check

    /// <summary>A character's history (10.2), read from its log as it is now.</summary>
    public CharacterHistory? History(string id)
    {
        var c = Find(id);
        if (c == null || !_snapshot.Files.TryGetValue(c.File, out var bytes)) return null;
        // the records before a compaction, from the daily backup the compacted line names (a folder's backups/ only)
        return CharacterHistory.WithBackups(bytes, c.Id, name => IsFolder ? BackupLog(name, c.Id) : null);
    }

    /// <summary>A character's log as the backup <paramref name="name"/> in <c>backups/</c> holds it, or null.</summary>
    private byte[]? BackupLog(string name, string id)
    {
        if (WorldBackups.ParseName(name) == null) return null;
        string zip = Path.Combine(Folder.BackupsDir, name);
        if (!File.Exists(zip)) return null;
        using var z = System.IO.Compression.ZipFile.OpenRead(zip);
        if (z.GetEntry(SaveFolder.CharactersName + "/" + id + CharacterLog.Extension) is not { } e) return null;
        using var s = e.Open();
        var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    /// <summary>The log's bytes as they are in the source.</summary>
    public byte[]? LogBytes(string id) =>
        Find(id) is ToolCharacter c && _snapshot.Files.TryGetValue(c.File, out var b) ? b : null;

    /// <summary>The world checked (<see cref="WorldCheck"/>), as it was last read.</summary>
    public CheckReport Check() => Kind == WorldKind.V01
        ? WorldCheck.RunV01(Source, V01, V01Error)
        : WorldCheck.Run(_snapshot);

    /// <summary>The world let go: the lock removed, if the tool holds it.</summary>
    public void Dispose()
    {
        _lock?.Dispose();
        _lock = null;
    }
}
