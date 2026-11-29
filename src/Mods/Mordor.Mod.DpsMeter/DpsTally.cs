using System.Text.Json;
using Mordor.Core;
using Mordor.Modding;

namespace Mordor.Mod.DpsMeter;

/// <summary>
/// One character's tally: hits taken off monsters by kind, and kills; and the experience their total
/// went up by, from damage dealt (<see cref="XpDamage"/>: their own and their companions') and from
/// chests' traps disarmed (<see cref="XpChests"/>).
/// </summary>
public sealed record DpsRow(long Physical, long Magical, long Companion, long Kills, long XpDamage = 0, long XpChests = 0)
{
    public static readonly DpsRow Zero = new(0, 0, 0, 0);
    /// <summary>Physical, Magical and Companion together.</summary>
    public long Total => Physical + Magical + Companion;
    /// <summary>The experience from damage and from chests together.</summary>
    public long XpTotal => XpDamage + XpChests;
    public DpsRow Plus(DpsRow o) => new(Physical + o.Physical, Magical + o.Magical, Companion + o.Companion, Kills + o.Kills,
                                        XpDamage + o.XpDamage, XpChests + o.XpChests);
}

/// <summary>
/// Every character's tally, kept by the game in <c>dpsmeter.json</c> in the mod's own folder
/// (<see cref="IModContext.DataDirectory"/>, <c>mods/DpsMeter/</c>), keyed by the character's id
/// (<see cref="Character.Id"/>, fixed for life; version 2, 1.2.0):
///
/// <code>
/// {
///   "Version": 2,
///   "Characters": {
///     "k7m2q9x4h1za": { "Physical": 1520, "Magical": 340, "Companion": 75, "Kills": 12, "XpDamage": 4100, "XpChests": 250 }
///   },
///   "Unmatched": {
///     "Gone": { "Physical": 300, ... }
///   }
/// }
/// </code>
///
/// <b>From 0.1.</b> 0.1 kept the file (version 1) in the saves folder itself, keyed by the character's
/// name. On the mod's first load after the world was converted, with no file of its own yet, it reads
/// 0.1's from <see cref="IModContext.LegacyDataDirectory"/> (never changing it), gives each name the id
/// of the one character in the world called so (<see cref="ModGame.SavedCharacters"/>; case and
/// surrounding spaces aside, as 0.1 matched them), and writes its own version 2 file at once - which
/// is what makes it happen only once. A name that matches no character, or more than one, is kept as
/// it was under <c>Unmatched</c>: nothing is lost, and nothing of it is shown. A version 1 file found in
/// the mod's own folder is re-keyed the same way. A file written before the experience was kept has no
/// XpDamage or XpChests: they read as nought.
///
/// Read once when the mod loads. A blow or a kill only marks the tallies changed: the file is
/// written once things have been quiet for <see cref="SaveDelay"/> (a second by default), on a
/// timer of its own, so a burst - a companion's breath across a group, a round of swings - is one
/// write and the combat round never waits on the disk. Reset and a deleted character are written
/// at once, and so is anything still waiting when the tallies are closed (<see cref="Dispose"/>:
/// the mod does it as the program exits). Each write is the game's own safe one (<see cref="SafeFile"/>:
/// whole, beside, forced to disk and then moved over), so a failure half way leaves the last good
/// file; a crash loses at most the last second. A file that will not read is moved aside at once,
/// to <c>dpsmeter.json.bad-yyyyMMdd-HHmmss</c>, and the tallies start empty (the mod's log says so);
/// one that cannot even be moved is never written over that session - as the Kaizen mod's
/// kaizen.json. A file only in use by something else at that moment (<see cref="SafeFile.IsBusy"/>,
/// after the read's retries) is not one that will not read: it is left where it is, the tallies
/// count on in memory, and before the first write it is read again and what it holds added in
/// (<see cref="Unread"/>). No Avalonia here, so the probe can check it.
///
/// Changed on the game's thread (the events come from the combat round); the timer's write runs on
/// a thread of its own and reads the tallies under the same lock.
/// </summary>
public sealed class DpsTally : IDisposable
{
    public const string FileName = "dpsmeter.json";
    /// <summary>The file's layout: 2 keys the characters by id (1.2.0); 1, 0.1's, by name.</summary>
    public const int Version = 2;

    /// <summary>How long after the last change the file is written, unless asked otherwise.</summary>
    public static readonly TimeSpan DefaultSaveDelay = TimeSpan.FromSeconds(1);

    private readonly Dictionary<string, DpsRow> _rows = new(StringComparer.Ordinal);
    /// <summary>0.1's tallies whose name matched no character, or several: kept, never shown.</summary>
    private readonly Dictionary<string, DpsRow> _unmatched = new(StringComparer.OrdinalIgnoreCase);
    private readonly Action<string, Exception>? _error;
    private readonly Action<string>? _info;
    private readonly Func<IReadOnlyList<CharacterRef>> _characters;
    /// <summary>Guards <see cref="_rows"/>, <see cref="_unmatched"/> and <see cref="_dirty"/>.</summary>
    private readonly object _gate = new();
    /// <summary>One write at a time, each of the tallies as they are when it starts.</summary>
    private readonly object _io = new();
    private readonly Timer _timer;
    private bool _dirty;
    private bool _closed;

    /// <param name="path">The file; null keeps the tallies in memory only.</param>
    /// <param name="error">Where a failure to read or write the file is reported.</param>
    /// <param name="saveDelay">How long after the last change the file is written (<see cref="DefaultSaveDelay"/>).</param>
    /// <param name="characters">The world's characters, to re-key a version 1 file's names by (<see cref="ModGame.SavedCharacters"/>); none by default.</param>
    /// <param name="legacyDirectory">Where 0.1's files are (<see cref="IModContext.LegacyDataDirectory"/>), or null: its dpsmeter.json is read once when there is no file at <paramref name="path"/>.</param>
    /// <param name="info">Where a migration is said.</param>
    public DpsTally(string? path, Action<string, Exception>? error = null, TimeSpan? saveDelay = null,
                    Func<IReadOnlyList<CharacterRef>>? characters = null, string? legacyDirectory = null, Action<string>? info = null)
    {
        Path = path;
        _error = error;
        _info = info;
        _characters = characters ?? (() => Array.Empty<CharacterRef>());
        SaveDelay = saveDelay ?? DefaultSaveDelay;
        _timer = new Timer(_ => Flush(), null, Timeout.Infinite, Timeout.Infinite);
        Load(legacyDirectory);
    }

    public string? Path { get; }
    public TimeSpan SaveDelay { get; }

    /// <summary>How many times the file has been written this session.</summary>
    public int Writes { get; private set; }

    /// <summary>Changes not yet written.</summary>
    public bool Dirty { get { lock (_gate) return _dirty; } }

    /// <summary>Where this session's tallies came from 0.1's file (<see cref="IModContext.LegacyDataDirectory"/>), or null.</summary>
    public string? MigratedFrom { get; private set; }

    /// <summary>A tally changed (a blow, a kill, experience, Reset, a character dropped).</summary>
    public event Action? Changed;

    private static string Key(string? id) => (id ?? "").Trim();

    /// <summary>The ids of the characters with a tally.</summary>
    public IReadOnlyList<string> Characters { get { lock (_gate) return _rows.Keys.ToList(); } }

    /// <summary>0.1's tallies kept under the name that matched no character, or several (never shown).</summary>
    public IReadOnlyDictionary<string, DpsRow> Unmatched { get { lock (_gate) return new Dictionary<string, DpsRow>(_unmatched, StringComparer.OrdinalIgnoreCase); } }

    /// <summary>A character's tally by their id (zero when they have none).</summary>
    public DpsRow For(string? id)
    {
        lock (_gate) return _rows.TryGetValue(Key(id), out var r) ? r : DpsRow.Zero;
    }

    /// <summary>
    /// What one <see cref="CombatDamage"/> adds: its amount to the column of its kind, and its
    /// kills to Kills - a companion's kills included, credited to its owner like its damage.
    /// </summary>
    public static DpsRow Of(CombatDamage d) => new(
        d.Kind == DamageKind.Physical ? d.Amount : 0,
        d.Kind == DamageKind.Magical ? d.Amount : 0,
        d.Kind == DamageKind.Companion ? d.Amount : 0,
        d.Kills);

    /// <summary>What one <see cref="CombatExperience"/> adds: its amount, under damage or chests by its source.</summary>
    public static DpsRow Of(CombatExperience e) => new(0, 0, 0, 0,
        e.Source == ExperienceSource.Damage ? e.Amount : 0,
        e.Source == ExperienceSource.Chest ? e.Amount : 0);

    /// <summary>Count one event (<see cref="Of"/>) for its character, by id; the file follows after <see cref="SaveDelay"/>.</summary>
    public void Add(CombatDamage d) => Add(d.Character.Id, Of(d));

    /// <summary>Count one award of experience (<see cref="Of(CombatExperience)"/>) for its character, by id.</summary>
    public void Add(CombatExperience e) => Add(e.Character.Id, Of(e));

    /// <summary>Add to the tally of the character with this id; a character with no id (none in a 0.2 world) is not counted.</summary>
    public void Add(string? id, DpsRow add)
    {
        string key = Key(id);
        if (key == "" || add == DpsRow.Zero) return;
        lock (_gate)
        {
            _rows[key] = (_rows.TryGetValue(key, out var r) ? r : DpsRow.Zero).Plus(add);
            _dirty = true;
            // each change puts the write off again: it comes once things are quiet
            if (!_closed && Path != null) _timer.Change(SaveDelay, Timeout.InfiniteTimeSpan);
        }
        Changed?.Invoke();
    }

    /// <summary>Every tally back to nothing, damage and experience (the window's Reset) - 0.1's unmatched ones too - and the file written empty at once.</summary>
    public void Reset()
    {
        lock (_gate) { _rows.Clear(); _unmatched.Clear(); _dirty = true; if (_unread) { _resetUnread = true; _droppedUnread.Clear(); } }
        Flush();
        Changed?.Invoke();
    }

    /// <summary>A character's tally dropped by id (the character was deleted), and the file written at once.</summary>
    public void Remove(string? id)
    {
        string key = Key(id);
        if (key == "") return;
        lock (_gate)
        {
            // a file not read yet may hold them: dropped from it too, when it is
            if (!_rows.Remove(key) && !_unread) return;
            if (_unread) _droppedUnread.Add(key);
            _dirty = true;
        }
        Flush();
        Changed?.Invoke();
    }

    /// <summary>Write whatever is waiting now (nothing when nothing changed).</summary>
    public void Flush()
    {
        lock (_io)
        {
            Dictionary<string, DpsRow> snapshot, unmatched;
            lock (_gate)
            {
                if (!_dirty) return;
                _dirty = false;
                _timer.Change(Timeout.Infinite, Timeout.Infinite);
                snapshot = new Dictionary<string, DpsRow>(_rows, StringComparer.Ordinal);
                unmatched = new Dictionary<string, DpsRow>(_unmatched, StringComparer.OrdinalIgnoreCase);
            }
            Save(snapshot, unmatched);
        }
    }

    /// <summary>Write what is waiting and stop the timer (the program is closing).</summary>
    public void Dispose()
    {
        lock (_gate) _closed = true;
        Flush();
        _timer.Dispose();
    }

    // ---------------------------------------------------------------------------------- the file

    private sealed class FileShape
    {
        public int Version { get; set; } = DpsTally.Version;
        public Dictionary<string, RowShape> Characters { get; set; } = new();
        public Dictionary<string, RowShape>? Unmatched { get; set; }
    }

    private sealed class RowShape
    {
        public long Physical { get; set; }
        public long Magical { get; set; }
        public long Companion { get; set; }
        public long Kills { get; set; }
        public long XpDamage { get; set; }
        public long XpChests { get; set; }
    }

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>A file's tallies: by id, and 0.1's kept by name; whether names were re-keyed (a version 1 file).</summary>
    private sealed record Parsed(Dictionary<string, DpsRow> Rows, Dictionary<string, DpsRow> Unmatched, bool ReKeyed);

    private static DpsRow RowOf(RowShape r) => new(r.Physical, r.Magical, r.Companion, r.Kills, r.XpDamage, r.XpChests);

    /// <summary>The text of a dpsmeter.json, version 1 re-keyed by <paramref name="characters"/>. Throws on text that is no tally file.</summary>
    private static Parsed Parse(string text, Func<IReadOnlyList<CharacterRef>> characters)
    {
        var shape = JsonSerializer.Deserialize<FileShape>(text, Options) ?? throw new JsonException("the file holds no tallies (null)");
        var rows = new Dictionary<string, DpsRow>(StringComparer.Ordinal);
        var unmatched = new Dictionary<string, DpsRow>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, r) in shape.Unmatched ?? new())
            if (name.Trim() != "" && r != null) unmatched[name.Trim()] = RowOf(r);
        if (shape.Version >= 2)
        {
            foreach (var (id, r) in shape.Characters ?? new())
                if (Key(id) != "" && r != null) rows[Key(id)] = RowOf(r);
            return new Parsed(rows, unmatched, false);
        }
        // version 1: 0.1's, by name - each name to the one character so called, or kept as it was
        var world = characters();
        foreach (var (name, r) in shape.Characters ?? new())
        {
            if (name.Trim() == "" || r == null) continue;
            var row = RowOf(r);
            if (IdOfName(world, name) is string id) rows[id] = (rows.TryGetValue(id, out var had) ? had : DpsRow.Zero).Plus(row);
            else unmatched[name.Trim()] = (unmatched.TryGetValue(name.Trim(), out var had) ? had : DpsRow.Zero).Plus(row);
        }
        return new Parsed(rows, unmatched, true);
    }

    /// <summary>
    /// The id of the one character called <paramref name="name"/> (case and surrounding spaces aside, as
    /// 0.1 matched the names), or null when none is, or more than one.
    /// </summary>
    public static string? IdOfName(IReadOnlyList<CharacterRef> world, string name)
    {
        var ids = world.Where(c => c.Id.Trim() != "" && string.Equals(c.Name.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase))
                       .Select(c => c.Id.Trim()).Distinct(StringComparer.Ordinal).ToList();
        return ids.Count == 1 ? ids[0] : null;
    }

    private void Load(string? legacyDirectory)
    {
        _rows.Clear();
        _unmatched.Clear();
        if (Path == null) return;
        if (!File.Exists(Path))
        {
            Migrate(legacyDirectory);
            return;
        }
        var read = Read(out var busy);
        _unread = busy != null;
        if (_unread)
            _error?.Invoke($"{Path} was in use by something else and could not be read; it is left as it is, the tallies "
                         + "count on in memory, and it is read again - what it holds added in - before it is written",
                           busy!);
        if (read == null) return;
        foreach (var (k, r) in read.Rows) _rows[k] = r;
        foreach (var (k, r) in read.Unmatched) _unmatched[k] = r;
        // a version 1 file in the mod's own folder: re-keyed, and written so at once
        if (read.ReKeyed) { _dirty = true; Flush(); }
    }

    /// <summary>
    /// The mod's first load after the conversion (no file of its own yet): 0.1's dpsmeter.json, if
    /// there is one in <paramref name="legacyDirectory"/>, read - never changed - re-keyed by id, and
    /// written as this mod's own at once, so it is done once. One that will not read is said, and an
    /// empty file written, so it is not tried again; 0.1's stays where it is.
    /// </summary>
    private void Migrate(string? legacyDirectory)
    {
        if (legacyDirectory == null) return;
        string old = System.IO.Path.Combine(legacyDirectory, FileName);
        if (!File.Exists(old)) return;
        string text;
        try { text = SafeFile.ReadAllText(old); }
        catch (Exception ex)
        {
            // held by something else: left for the next load, nothing written
            _error?.Invoke($"0.1's {old} could not be read ({ex.Message}); it is tried again at the next start", ex);
            return;
        }
        try
        {
            var p = Parse(text, _characters);
            foreach (var (k, r) in p.Rows) _rows[k] = r;
            foreach (var (k, r) in p.Unmatched) _unmatched[k] = r;
            _info?.Invoke($"{FileName} brought over from 0.1 ({old}, left as it was): {p.Rows.Count} characters by id"
                          + (p.Unmatched.Count == 0 ? "" : $", {p.Unmatched.Count} kept unmatched ({string.Join(", ", p.Unmatched.Keys.Order(StringComparer.OrdinalIgnoreCase))})"));
        }
        catch (Exception ex)
        {
            _error?.Invoke($"0.1's {old} could not be read as tallies; it is left as it was, and the tallies start empty", ex);
        }
        MigratedFrom = old;
        _dirty = true;
        Flush();
    }

    /// <summary>
    /// The file's tallies; null when there are none to have - not there, garbled (and so moved aside,
    /// <see cref="MovedAside"/>), or in use by something else past the game's retries
    /// (<see cref="SafeFile.ReadAllText"/>). A file in use is not garbled: it is left as it is, the
    /// tallies count on in memory, and it is read again - and what it holds added in - before the
    /// first write over it (<see cref="_unread"/>).
    /// </summary>
    private Parsed? Read(out Exception? busy)
    {
        busy = null;
        if (Path == null || !File.Exists(Path)) return null;
        string text;
        try { text = SafeFile.ReadAllText(Path); }
        catch (Exception ex) when (SafeFile.IsBusy(ex)) { busy = ex; return null; }
        catch (Exception ex) { Garbled(ex); return null; }
        try { return Parse(text, _characters); }
        catch (Exception ex) { Garbled(ex); return null; }
    }

    private void Garbled(Exception ex)
    {
        // moved aside before anything can write over it: the next change writes a new file
        string aside = Path + ".bad-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
        try
        {
            File.Move(Path!, aside);
            MovedAside = aside;
            _error?.Invoke($"{Path} could not be read; it was moved aside to {aside} and the tallies start empty", ex);
        }
        catch (Exception moveEx)
        {
            _readOnly = true;
            _error?.Invoke($"{Path} could not be read, nor moved aside ({moveEx.Message}); the tallies start empty and nothing is written to it this session", ex);
        }
    }

    /// <summary>
    /// The file was in use when it was to be read: until it has been, it is never written over, and
    /// a Reset (<see cref="_resetUnread"/>) or a dropped character (<see cref="_droppedUnread"/>) is
    /// kept to be applied to what it holds.
    /// </summary>
    private bool _unread;
    private bool _resetUnread;
    private readonly HashSet<string> _droppedUnread = new(StringComparer.Ordinal);

    /// <summary>Whether the file is still to be read, having been in use (<see cref="_unread"/>).</summary>
    public bool Unread { get { lock (_gate) return _unread; } }

    /// <summary>Where a file that could not be read was moved to, or null.</summary>
    public string? MovedAside { get; private set; }

    /// <summary>A file that could not be read nor moved aside is never written over.</summary>
    private bool _readOnly;

    private void Save(Dictionary<string, DpsRow> rows, Dictionary<string, DpsRow> unmatched)
    {
        if (Path == null || _readOnly) return;
        bool unread;
        lock (_gate) unread = _unread;
        if (unread)
        {
            // the file in use when it was to be read: read now, and what it holds added in first
            var read = Read(out var busy);
            lock (_gate)
            {
                if (busy != null)
                {
                    // still in use: never written over unread - tried again in a while, and at the close
                    _dirty = true;
                    if (!_closed) _timer.Change(SaveDelay, Timeout.InfiniteTimeSpan);
                    else _error?.Invoke($"{Path} was still in use as the tallies closed; it is left as it was, without this session's", busy);
                    return;
                }
                _unread = false;
                if (read != null && !_resetUnread)
                {
                    foreach (var (k, r) in read.Rows)
                        if (!_droppedUnread.Contains(k))
                            _rows[k] = r.Plus(_rows.TryGetValue(k, out var mine) ? mine : DpsRow.Zero);
                    foreach (var (k, r) in read.Unmatched)
                        if (!_unmatched.ContainsKey(k)) _unmatched[k] = r;
                }
                _resetUnread = false;
                _droppedUnread.Clear();
                rows = new Dictionary<string, DpsRow>(_rows, StringComparer.Ordinal);
                unmatched = new Dictionary<string, DpsRow>(_unmatched, StringComparer.OrdinalIgnoreCase);
            }
            Changed?.Invoke();
            if (_readOnly) return;   // garbled, and it could not be moved aside
        }
        RowShape Shape(DpsRow r) => new() { Physical = r.Physical, Magical = r.Magical, Companion = r.Companion, Kills = r.Kills, XpDamage = r.XpDamage, XpChests = r.XpChests };
        var shape = new FileShape
        {
            Characters = rows.OrderBy(p => p.Key, StringComparer.Ordinal).ToDictionary(p => p.Key, p => Shape(p.Value)),
            Unmatched = unmatched.Count == 0 ? null
                      : unmatched.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase).ToDictionary(p => p.Key, p => Shape(p.Value)),
        };
        try
        {
            // the game's own safe write: beside, forced to disk, moved over (retried while something
            // holds the file), so a failure half way leaves the last good file
            SafeFile.WriteAllText(Path, JsonSerializer.Serialize(shape, Options));
            Writes++;
        }
        catch (Exception ex) { _error?.Invoke($"{Path} could not be written", ex); }
    }
}
