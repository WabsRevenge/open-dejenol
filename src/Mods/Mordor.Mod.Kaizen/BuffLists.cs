using System.Text.Json;
using System.Text.Json.Serialization;
using Mordor.Modding;

namespace Mordor.Mod.Kaizen;

/// <summary>What a buff row does: casts one of the owner's spells, or uses an item in their pack.</summary>
public enum BuffKind { Spell, Item }

/// <summary>
/// One row of a character's buff list. The caster is the character the list belongs to.
/// <paramref name="Name"/> is the spell's name, or the item's (as the pack names it known at All);
/// <paramref name="Target"/> the id (<c>Character.Id</c>) of the party member a spell that
/// asks "Cast on Who?" is cast on, or empty for a party-wide one. A target 0.1 named that matches no
/// character, or several, stays the name it was: it matches nobody's id.
/// </summary>
public sealed record BuffRow(BuffKind Kind, string Name, string Target);

/// <summary>
/// Every character's buff list, kept by the game in <c>kaizen.json</c> in the mod's own folder
/// (<see cref="IModContext.DataDirectory"/>, <c>mods/Kaizen/</c>), keyed by the character's id, each
/// row's target an id too (version 2, 1.4.0):
///
/// <code>
/// {
///   "Version": 2,
///   "Characters": {
///     "k7m2q9x4h1za": [
///       { "Kind": "Spell", "Name": "Protection", "Target": "a1b2c3d4e5f6" },
///       { "Kind": "Item", "Name": "Rod of Light", "Target": "" }
///     ]
///   },
///   "Unmatched": { "Gone": [ ... ] }
/// }
/// </code>
///
/// <b>From 0.1.</b> 0.1 kept the file (version 1) in the saves folder itself, keyed by the character's
/// name and naming each target. On the mod's first load after the world was converted, with no file
/// of its own yet, it reads 0.1's from <see cref="IModContext.LegacyDataDirectory"/> (never changing
/// it), gives each name - the list's owner and each row's target - the id of the one character in the
/// world called so (<see cref="ModGame.SavedCharacters"/>; case and surrounding spaces aside, as 0.1
/// matched them), and writes its own version 2 file at once, which is what makes it happen only once.
/// A list whose owner matches no character, or more than one, is kept as it was under
/// <c>Unmatched</c>, never shown or run; such a target stays its name. A version 1 file found in the
/// mod's own folder is re-keyed the same way.
///
/// Read once when the mod loads; written whole each time a list changes (the Kaizen window), and a
/// character's list dropped when the character is deleted. A file that cannot be read is moved
/// aside at once, to <c>kaizen.json.bad-yyyyMMdd-HHmmss</c> beside it, and the lists start empty
/// (the mod's log says so); one that cannot even be moved is never written over that session. No
/// Avalonia here, so the probe can check it.
/// </summary>
public sealed class BuffLists
{
    public const string FileName = "kaizen.json";
    /// <summary>The file's layout: 2 keys the lists and the targets by id (1.4.0); 1, 0.1's, by name.</summary>
    public const int Version = 2;

    private readonly Dictionary<string, List<BuffRow>> _lists = new(StringComparer.Ordinal);
    /// <summary>0.1's lists whose owner matched no character, or several: kept, never shown or run.</summary>
    private readonly Dictionary<string, List<BuffRow>> _unmatched = new(StringComparer.OrdinalIgnoreCase);
    private readonly Action<string, Exception>? _error;
    private readonly Action<string>? _info;
    private readonly Func<IReadOnlyList<CharacterRef>> _characters;

    /// <param name="path">The file; null keeps the lists in memory only.</param>
    /// <param name="error">Where a failure to read or write the file is reported.</param>
    /// <param name="characters">The world's characters, to re-key a version 1 file's names by (<see cref="ModGame.SavedCharacters"/>); none by default.</param>
    /// <param name="legacyDirectory">Where 0.1's files are (<see cref="IModContext.LegacyDataDirectory"/>), or null: its kaizen.json is read once when there is no file at <paramref name="path"/>.</param>
    /// <param name="info">Where a migration is said.</param>
    public BuffLists(string? path, Action<string, Exception>? error = null, Func<IReadOnlyList<CharacterRef>>? characters = null,
                     string? legacyDirectory = null, Action<string>? info = null)
    {
        Path = path;
        _error = error;
        _info = info;
        _characters = characters ?? (() => Array.Empty<CharacterRef>());
        Load(legacyDirectory);
    }

    public string? Path { get; }

    /// <summary>Where this session's lists came from 0.1's file (<see cref="IModContext.LegacyDataDirectory"/>), or null.</summary>
    public string? MigratedFrom { get; private set; }

    /// <summary>A list was changed (by <see cref="Set"/>).</summary>
    public event Action? Changed;

    private static string Key(string? id) => (id ?? "").Trim();

    /// <summary>The ids of the characters that have a list.</summary>
    public IEnumerable<string> Characters => _lists.Keys;

    /// <summary>0.1's lists kept under the name that matched no character, or several (never shown or run).</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<BuffRow>> Unmatched =>
        _unmatched.ToDictionary(p => p.Key, p => (IReadOnlyList<BuffRow>)p.Value.ToList(), StringComparer.OrdinalIgnoreCase);

    /// <summary>A character's list by their id, in order (empty when they have none, or no id).</summary>
    public IReadOnlyList<BuffRow> For(string? id) =>
        _lists.TryGetValue(Key(id), out var l) ? l.ToList() : new List<BuffRow>();

    /// <summary>Replace the list of the character with this id and write the file. An empty list takes the character out.</summary>
    public void Set(string? id, IEnumerable<BuffRow> rows)
    {
        string key = Key(id);
        if (key == "") return;
        var list = rows.Select(Clean).ToList();
        if (list.Count == 0) _lists.Remove(key);
        else _lists[key] = list;
        Save();
        Changed?.Invoke();
    }

    private static BuffRow Clean(BuffRow r) => new(r.Kind, (r.Name ?? "").Trim(), (r.Target ?? "").Trim());

    // ---------------------------------------------------------------------------------- the file

    private sealed class FileShape
    {
        public int Version { get; set; } = BuffLists.Version;
        public Dictionary<string, List<RowShape>> Characters { get; set; } = new();
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public Dictionary<string, List<RowShape>>? Unmatched { get; set; }
    }

    private sealed class RowShape
    {
        [JsonConverter(typeof(JsonStringEnumConverter))]
        public BuffKind Kind { get; set; }
        public string Name { get; set; } = "";
        public string Target { get; set; } = "";
    }

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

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

    /// <summary>The text of a kaizen.json into the lists (cleared first), version 1 re-keyed by the world's characters. True when it was re-keyed. Throws on text that is no lists file.</summary>
    private bool Parse(string text)
    {
        var shape = JsonSerializer.Deserialize<FileShape>(text, Options) ?? throw new JsonException("the file holds no lists (null)");
        _lists.Clear();
        _unmatched.Clear();
        List<BuffRow> Rows(List<RowShape>? rs, Func<string, string> target) =>
            (rs ?? new()).Where(r => r != null).Select(r => Clean(new BuffRow(r.Kind, r.Name ?? "", target((r.Target ?? "").Trim())))).ToList();
        foreach (var (name, rows) in shape.Unmatched ?? new())
            if (name.Trim() != "" && rows != null) _unmatched[name.Trim()] = Rows(rows, t => t);
        if (shape.Version >= 2)
        {
            foreach (var (id, rows) in shape.Characters ?? new())
                if (Key(id) != "" && rows != null) _lists[Key(id)] = Rows(rows, t => t);
            return false;
        }
        // version 1: 0.1's, by name - the owner and each target to the one character so called
        var world = _characters();
        string Target(string t) => t == "" ? "" : IdOfName(world, t) ?? t;
        foreach (var (name, rows) in shape.Characters ?? new())
        {
            if (name.Trim() == "" || rows == null) continue;
            var list = Rows(rows, Target);
            if (IdOfName(world, name) is string id) _lists[id] = (_lists.TryGetValue(id, out var had) ? had : new()).Concat(list).ToList();
            else _unmatched[name.Trim()] = list;
        }
        return true;
    }

    private void Load(string? legacyDirectory)
    {
        _lists.Clear();
        _unmatched.Clear();
        if (Path == null) return;
        if (!File.Exists(Path)) { Migrate(legacyDirectory); return; }
        try
        {
            // a version 1 file in the mod's own folder: re-keyed, and written so at once
            if (Parse(File.ReadAllText(Path))) Save();
        }
        catch (Exception ex)
        {
            _lists.Clear();
            _unmatched.Clear();
            // moved aside before anything can write over it: the next change writes a new file
            string aside = Path + ".bad-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
            try
            {
                File.Move(Path, aside);
                MovedAside = aside;
                _error?.Invoke($"{Path} could not be read; it was moved aside to {aside} and the buff lists start empty", ex);
            }
            catch (Exception moveEx)
            {
                // it cannot be moved: nothing is written over it this session
                _readOnly = true;
                _error?.Invoke($"{Path} could not be read, nor moved aside ({moveEx.Message}); the buff lists start empty and nothing is written to it this session", ex);
            }
        }
    }

    /// <summary>
    /// The mod's first load after the conversion (no file of its own yet): 0.1's kaizen.json, if there is
    /// one in <paramref name="legacyDirectory"/>, read - never changed - re-keyed by id, and written as this
    /// mod's own at once, so it is done once. One that will not read is said, and an empty file written,
    /// so it is not tried again; 0.1's stays where it is.
    /// </summary>
    private void Migrate(string? legacyDirectory)
    {
        if (legacyDirectory == null) return;
        string old = System.IO.Path.Combine(legacyDirectory, FileName);
        if (!File.Exists(old)) return;
        string text;
        try { text = File.ReadAllText(old); }
        catch (Exception ex)
        {
            _error?.Invoke($"0.1's {old} could not be read ({ex.Message}); it is tried again at the next start", ex);
            return;
        }
        try
        {
            Parse(text);
            _info?.Invoke($"{FileName} brought over from 0.1 ({old}, left as it was): {_lists.Count} lists by id"
                          + (_unmatched.Count == 0 ? "" : $", {_unmatched.Count} kept unmatched ({string.Join(", ", _unmatched.Keys.Order(StringComparer.OrdinalIgnoreCase))})"));
        }
        catch (Exception ex)
        {
            _lists.Clear();
            _unmatched.Clear();
            _error?.Invoke($"0.1's {old} could not be read as buff lists; it is left as it was, and the lists start empty", ex);
        }
        MigratedFrom = old;
        Save();
    }

    /// <summary>Where a file that could not be read was moved to, or null.</summary>
    public string? MovedAside { get; private set; }

    /// <summary>A file that could not be read nor moved aside is never written over.</summary>
    private bool _readOnly;

    private void Save()
    {
        if (Path == null || _readOnly) return;
        List<RowShape> Shape(List<BuffRow> rows) => rows.Select(r => new RowShape { Kind = r.Kind, Name = r.Name, Target = r.Target }).ToList();
        var shape = new FileShape
        {
            Characters = _lists.OrderBy(p => p.Key, StringComparer.Ordinal).ToDictionary(p => p.Key, p => Shape(p.Value)),
            Unmatched = _unmatched.Count == 0 ? null
                      : _unmatched.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase).ToDictionary(p => p.Key, p => Shape(p.Value)),
        };
        try
        {
            string? dir = System.IO.Path.GetDirectoryName(Path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            // written beside and moved over, so a failure half way leaves the last good file
            string temp = Path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(shape, Options));
            File.Move(temp, Path, overwrite: true);
        }
        catch (Exception ex) { _error?.Invoke($"{Path} could not be written", ex); }
    }
}

/// <summary>
/// The Kaizen window's edits of one list, by row index (each a new list, the given one untouched; an
/// index out of range changes nothing). Kept apart from the window, without Avalonia, so the probe can
/// check them; the window writes the result with <see cref="BuffLists.Set"/>.
/// </summary>
public static class BuffEdits
{
    /// <summary>A dropped row, at <paramref name="at"/> (0 the top; past the end, or below 0, at the end).</summary>
    public static List<BuffRow> Insert(IReadOnlyList<BuffRow> rows, int at, BuffRow row)
    {
        var list = rows.ToList();
        list.Insert(at < 0 || at > list.Count ? list.Count : at, row);
        return list;
    }

    /// <summary>
    /// A row dragged within the window: row <paramref name="from"/> let go at the gap
    /// <paramref name="gap"/> (0 above the first row, the row count below the last). The gaps either
    /// side of the row itself leave it where it is.
    /// </summary>
    public static List<BuffRow> Move(IReadOnlyList<BuffRow> rows, int from, int gap)
    {
        var list = rows.ToList();
        if (from < 0 || from >= list.Count || gap < 0 || gap > list.Count || gap == from || gap == from + 1) return list;
        var row = list[from];
        list.RemoveAt(from);
        list.Insert(gap > from ? gap - 1 : gap, row);
        return list;
    }

    /// <summary>
    /// The gap a drop goes in once its "Cast on Who?" box has closed: the gap it was let go at, while
    /// the list is still the one it was measured on (<paramref name="before"/>); the end when the list
    /// changed meanwhile (another character in command and back, a row removed by hand), or when the
    /// gap is out of range.
    /// </summary>
    public static int GapAfter(IReadOnlyList<BuffRow> before, IReadOnlyList<BuffRow> now, int gap) =>
        before.SequenceEqual(now) && gap >= 0 && gap <= now.Count ? gap : now.Count;

    /// <summary>A row dragged out of the window, or removed from its right-click menu.</summary>
    public static List<BuffRow> Remove(IReadOnlyList<BuffRow> rows, int at)
    {
        var list = rows.ToList();
        if (at >= 0 && at < list.Count) list.RemoveAt(at);
        return list;
    }

    /// <summary>A row's target answered again ("Cast on Who?" from a double-click).</summary>
    public static List<BuffRow> Retarget(IReadOnlyList<BuffRow> rows, int at, string target)
    {
        var list = rows.ToList();
        if (at >= 0 && at < list.Count) list[at] = list[at] with { Target = (target ?? "").Trim() };
        return list;
    }
}
