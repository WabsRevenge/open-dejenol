using System.Text.Json;
using Mordor.Core.Storage;
using Mordor.Core.Storage.Binary;

namespace Mordor.Core;

/// <summary>
/// The automap, which the original shares between every character in the game: "The nice thing is
/// that it's shared. If one character goes down and completely maps level 1, then all of the other
/// characters in the game have access to the same Map." So it lives with the world, not inside a
/// character file: one file per level, <c>world/automap/NN.bin</c> (<see cref="Save"/>).
/// </summary>
public sealed class SharedMap
{
    /// <summary>Dungeon level → explored cell indices (y * width + x).</summary>
    public Dictionary<int, List<int>> Explored { get => _explored; set { _explored = value; _whole = true; } }
    private Dictionary<int, List<int>> _explored = new();

    /// <summary>
    /// What each square has been found to *be*. The original keeps this on the automap itself -
    /// <c>fn0ABD(x, y, flags)</c> at MAZEMOD.BAS:637 writes the discovered flag back - which is
    /// how it knows not to tell you a second time about a rotator you have already worked out.
    /// Keyed "level:index", holding the flag bits noticed there.
    /// </summary>
    public Dictionary<string, List<int>> Noticed { get => _noticed; set { _noticed = value; _whole = true; } }
    private Dictionary<string, List<int>> _noticed = new();

    /// <summary>
    /// What the automap has been told each square holds - the original's per-square flag word,
    /// which is the only thing its map is ever drawn from. Keyed "level:index"; a bit set here
    /// means the square has been *recorded* as carrying that flag, which is not the same as the
    /// maze carrying it. See <see cref="MapRecord"/> for what goes in and what stays out.
    /// </summary>
    public Dictionary<string, long> Seen { get => _seen; set { _seen = value; _whole = true; } }
    private Dictionary<string, long> _seen = new();

    private static string SeenKey(int level, int x, int y, int width) => $"{level}:{y * width + x}";

    /// <summary>Everything the map has been told about this square.</summary>
    public long SeenFlags(int level, int x, int y, int width) =>
        Seen.TryGetValue(SeenKey(level, x, y, width), out long f) ? f : 0L;

    /// <summary>Whether the map has this square down as carrying that flag.</summary>
    public bool Recorded(int level, int x, int y, int width, int bit) =>
        (SeenFlags(level, x, y, width) & (1L << bit)) != 0;

    /// <summary>
    /// Write a flag into the map for this square, unconditionally. The game's own writes go through
    /// <see cref="MapRecord.Record"/>, which is fn0ABD and refuses while the leader is lost; this is
    /// the bare write underneath, for the port's save repair and for tests.
    /// </summary>
    public void Record(int level, int x, int y, int width, int bit)
    {
        string k = SeenKey(level, x, y, width);
        long was = SeenFlags(level, x, y, width), now = was | (1L << bit);
        if (now == was && Seen.ContainsKey(k)) return;
        Seen[k] = now;
        Changed(level, width);
    }

    /// <summary>
    /// Take a flag back out again. The only thing that does this is finding a secret door, which
    /// clears the wall the map had been showing in its place (MAZEMOD.BAS:1600-1603). Like
    /// <see cref="Record"/> it is unconditional; the game goes through <see cref="MapRecord.Unrecord"/>.
    /// </summary>
    public void Unrecord(int level, int x, int y, int width, int bit)
    {
        string k = SeenKey(level, x, y, width);
        if (Seen.TryGetValue(k, out long f) && (f & (1L << bit)) != 0)
        {
            Seen[k] = f & ~(1L << bit);
            Changed(level, width);
        }
    }


    /// <summary>Whether anything at all has been written down for this level.</summary>
    public bool HasRecordFor(int level)
    {
        string prefix = level + ":";
        foreach (var k in Seen.Keys) if (k.StartsWith(prefix, StringComparison.Ordinal)) return true;
        return false;
    }


    /// <summary>Whether this square is already known to carry that flag.</summary>
    public bool Knows(int level, int x, int y, int width, int bit) =>
        Noticed.TryGetValue($"{level}:{y * width + x}", out var bits) && bits.Contains(bit);

    /// <summary>Record that the square has been worked out to carry that flag.</summary>
    public void Note(int level, int x, int y, int width, int bit)
    {
        string key = $"{level}:{y * width + x}";
        if (!Noticed.TryGetValue(key, out var bits)) Noticed[key] = bits = new List<int>();
        if (!bits.Contains(bit)) { bits.Add(bit); Changed(level, width); }
    }

    // ------------------------------------------------------------------ the files

    /// <summary>Levels changed since their file was written: only these are written by <see cref="Save"/> (docs/design/SAVES-0.2.md 5.3).</summary>
    private readonly HashSet<int> _dirty = new();
    /// <summary>Not read from the files - a new map, or one given a whole new table: the next save writes every level.</summary>
    private bool _whole = true;
    /// <summary>Each level's size as its file gave it.</summary>
    private readonly Dictionary<int, (int Width, int Height)> _size = new();
    /// <summary>Each level's width as the game last gave it (the maze's).</summary>
    private readonly Dictionary<int, int> _width = new();
    /// <summary>Levels whose file is there and could not be read: never written by this map (Storage.WorldFiles).</summary>
    private readonly HashSet<int> _readOnly = new();

    private void Changed(int level, int width)
    {
        _dirty.Add(level);
        if (width > 0) _width[level] = width;
    }

    /// <summary>The levels <see cref="Save"/> would write now, in order: for the checks.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyCollection<int> DirtyLevels => new SortedSet<int>(_dirty);

    /// <summary>
    /// The automap as <c>world/automap/</c> holds it, one file a level (AutomapLevelCodec). A missing
    /// file is a level nobody has mapped; one that will not read is set aside, and that level is
    /// empty and never written this run (Storage.WorldFiles).
    /// </summary>
    public static SharedMap Load(string savesDir)
    {
        var map = new SharedMap();
        foreach (var (level, file) in new SaveFolder(savesDir).AutomapLevelFiles())
        {
            var size = WorldFiles.Read<(int, int)?>(file, b => AutomapLevelCodec.Decode(b, map, level), () => null,
                $"the automap of level {level}", out bool readOnly);
            if (size is (int w, int h)) map._size[level] = (w, h);
            if (readOnly) map._readOnly.Add(level);
        }
        map._whole = false;
        map._dirty.Clear();
        return map;
    }

    /// <summary>automap.json's text, the 0.1 file, as 0.1 read it; throws on text that is no automap (Storage.V01Reader).</summary>
    public static SharedMap FromJson(string json) => JsonSerializer.Deserialize<SharedMap>(json) ?? new SharedMap();

    /// <summary>The map as 0.1 wrote automap.json, indented (the size report's yardstick, and a 0.1 writer's).</summary>
    public string ToV01Json() => JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });

    /// <summary>
    /// Every level changed since the last save, each to its own file, and nothing else: an autosave in
    /// the dungeon writes the level the party is on, about 3 KB, where 0.1 wrote the whole map. A map
    /// not read from the files writes every level it has, and empties the file of a level it has
    /// nothing for. A level that could not be written stays marked, and is written at the next save.
    /// </summary>
    public void Save(string savesDir)
    {
        var folder = new SaveFolder(savesDir);
        var levels = new SortedSet<int>(_dirty);
        if (_whole)
        {
            foreach (int l in Explored.Keys) levels.Add(l);
            foreach (string k in Seen.Keys.Concat(Noticed.Keys))
                if (Keys.Pair(k, out int l, out _)) levels.Add(l);
            foreach (int l in folder.AutomapLevelFiles().Keys) levels.Add(l);
        }
        bool all = true;
        foreach (int level in levels)
        {
            try
            {
                var (w, h) = SizeOf(level);
                WorldFiles.Write(folder.AutomapLevelFile(level), AutomapLevelCodec.Encode(this, level, w, h), _readOnly.Contains(level));
                _dirty.Remove(level);
            }
            catch { all = false; }
        }
        if (all) _whole = false;
    }

    /// <summary>
    /// A level's size for its file: as its file gave it, else the width the game gave and the maze's
    /// square (the original's levels are all 30 by 30, MODULE3.BAS:73), and never too small for a square
    /// the map holds.
    /// </summary>
    private (int Width, int Height) SizeOf(int level)
    {
        int width = _size.TryGetValue(level, out var s) ? s.Width : _width.GetValueOrDefault(level, MazeSelect.MapWidth);
        if (width <= 0) width = MazeSelect.MapWidth;
        int height = _size.TryGetValue(level, out s) && s.Width == width ? s.Height : width;
        int most = -1;
        if (Explored.TryGetValue(level, out var cells) && cells != null) foreach (int i in cells) most = Math.Max(most, i);
        foreach (string k in Seen.Keys.Concat(Noticed.Keys))
            if (Keys.Pair(k, out int l, out int i) && l == level) most = Math.Max(most, i);
        if (most >= 0) height = Math.Max(height, most / width + 1);
        return (width, height);
    }

    public HashSet<(int x, int y)> CellsFor(int level, int width)
    {
        var set = new HashSet<(int, int)>();
        if (Explored.TryGetValue(level, out var cells))
            foreach (int i in cells) set.Add((i % width, i / width));
        return set;
    }

    /// <summary>Merge a level's explored cells in; the map only ever grows.</summary>
    public void Merge(int level, IEnumerable<(int x, int y)> cells, int width)
    {
        bool had = Explored.TryGetValue(level, out var list);
        var have = had ? new HashSet<int>(list!) : new HashSet<int>();
        int before = have.Count;
        foreach (var (x, y) in cells) have.Add(y * width + x);
        Explored[level] = have.OrderBy(v => v).ToList();
        if (!had || have.Count != before) Changed(level, width);
    }

    /// <summary>Deepest level anyone has visited; the original will not show you levels nobody has reached.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public int DeepestVisited => Explored.Count == 0 ? 0 : Explored.Where(kv => kv.Value.Count > 0).Select(kv => kv.Key).DefaultIfEmpty(0).Max();

    /// <summary>Take a character's own map (from older saves) into the shared one, so nothing is lost.</summary>
    public void AbsorbLegacy(Character c, int width)
    {
        foreach (var (level, cells) in c.Explored)
            Merge(level, cells.Select(i => (i % width, i / width)), width);
    }
}
