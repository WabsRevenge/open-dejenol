namespace Mordor.Core.Storage.Binary;

/// <summary>
/// One level of the shared automap (<see cref="SharedMap"/>, the original's MDATA8), as
/// <c>world/automap/NN.bin</c> (docs/SAVE_FORMAT.md, "automap level"):
/// <list type="bullet">
/// <item>section 1, the size: width, height (varints). Always there.</item>
/// <item>section 2, <see cref="SharedMap.Explored"/>: a bit set of width x height bits, square
/// <c>y * width + x</c>. There when the map has an entry for the level, even an empty one.</item>
/// <item>section 3, <see cref="SharedMap.Seen"/>: a count, then (index delta, flag word) varint
/// pairs in ascending index order; the first delta is from 0, the flag word its 64 bits unsigned.
/// A word of 0 is kept: the key is there (<see cref="SharedMap.HasRecordFor"/> sees it).</item>
/// <item>section 4, <see cref="SharedMap.Noticed"/>: a count, then (index delta, bit mask) pairs;
/// the 0.1 list of bit numbers becomes a 64-bit mask, so its order and any repeat go (nothing
/// reads them: <see cref="SharedMap.Knows"/> asks Contains), and it reads back ascending.</item>
/// </list>
/// The level is the file's name, not in the payload. Only the keys the game itself makes and looks
/// up ("level:index", <see cref="Keys"/>) belong to a level; a square outside the level is refused.
/// </summary>
public static class AutomapLevelCodec
{
    public const ushort KindVersion = 1;
    private const ushort SizeSection = 1, ExploredSection = 2, SeenSection = 3, NoticedSection = 4;
    private static readonly (ushort, ushort)[] Known = { (SizeSection, 1), (ExploredSection, 1), (SeenSection, 1), (NoticedSection, 1) };

    /// <summary>Whether the map holds anything for this level: no file is needed for one that has nothing.</summary>
    public static bool HasLevel(SharedMap map, int level) =>
        map.Explored.ContainsKey(level) || Of(map.Seen.Keys, level).Any() || Of(map.Noticed.Keys, level).Any();

    /// <summary>The keys of this level, with their square index.</summary>
    private static IEnumerable<(string Key, int Index)> Of(IEnumerable<string> keys, int level)
    {
        foreach (string k in keys)
            if (Keys.Pair(k, out int l, out int i) && l == level) yield return (k, i);
    }

    public static byte[] Encode(SharedMap map, int level, int width, int height)
    {
        if (width < 0 || height < 0 || (long)width * height > int.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(width), $"a level of {width} by {height}");
        int squares = width * height;
        void InLevel(int i, string what)
        {
            if (i < 0 || i >= squares) throw new ArgumentOutOfRangeException(what, i, $"square {i} of level {level} is outside its {width} by {height}");
        }

        var w = new ContainerWriter(SaveKind.AutomapLevel, KindVersion);
        w.Section(SizeSection, 1, b => { b.Count(width); b.Count(height); });
        if (map.Explored.TryGetValue(level, out var explored))
        {
            foreach (int i in explored ?? new List<int>()) InLevel(i, "Explored");
            w.Section(ExploredSection, 1, b => b.BitSet(explored ?? new List<int>(), squares));
        }

        var seen = Of(map.Seen.Keys, level).Select(k => (k.Index, Word: (ulong)map.Seen[k.Key])).OrderBy(e => e.Index).ToList();
        if (seen.Count > 0)
        {
            foreach (var e in seen) InLevel(e.Index, "Seen");
            w.Section(SeenSection, 1, b => Pairs(b, seen));
        }

        var noticed = Of(map.Noticed.Keys, level).Select(k => (k.Index, Word: Mask(map.Noticed[k.Key], k.Key))).OrderBy(e => e.Index).ToList();
        if (noticed.Count > 0)
        {
            foreach (var e in noticed) InLevel(e.Index, "Noticed");
            w.Section(NoticedSection, 1, b => Pairs(b, noticed));
        }
        return w.ToArray();
    }

    private static ulong Mask(List<int>? bits, string key)
    {
        ulong m = 0;
        foreach (int bit in bits ?? new List<int>())
        {
            if (bit is < 0 or > 63) throw new ArgumentOutOfRangeException(nameof(bits), bit, $"Noticed[{key}] holds bit {bit}, outside a 64-bit mask");
            m |= 1UL << bit;
        }
        return m;
    }

    private static void Pairs(BinWriter b, List<(int Index, ulong Word)> pairs)
    {
        b.Count(pairs.Count);
        int prev = 0;
        foreach (var (i, word) in pairs)
        {
            b.Count(i - prev);
            b.VarUInt(word);
            prev = i;
        }
    }

    private static List<(int Index, ulong Word)> Pairs(BinReader r, int squares)
    {
        int n = r.Count(2);
        var pairs = new List<(int, ulong)>(n);
        long at = 0;
        for (int k = 0; k < n; k++)
        {
            ulong delta = r.VarUInt();
            if (k > 0 && delta == 0) throw r.Bad("a square twice");
            at += (long)Math.Min(delta, (ulong)int.MaxValue + 1);
            if (at >= squares) throw r.Bad($"square {at} is outside the level's {squares}");
            pairs.Add(((int)at, r.VarUInt()));
        }
        return pairs;
    }

    /// <summary>
    /// The level's file into <paramref name="into"/>: whatever the map held for <paramref name="level"/>
    /// is replaced by the file's. Answers the level's size.
    /// </summary>
    public static (int Width, int Height) Decode(byte[] file, SharedMap into, int level)
    {
        var c = Container.Open(file, SaveKind.AutomapLevel, KindVersion, Known);
        int width = 0, height = 0;
        if (!c.Read(SizeSection, (r, _) => { width = r.Count(0); height = r.Count(0); }))
            throw new SaveFileDamagedException(SaveDamage.Malformed, "an automap level without its size");
        if ((long)width * height > int.MaxValue) throw new SaveFileDamagedException(SaveDamage.Malformed, $"a level of {width} by {height}");
        int squares = width * height;

        List<int>? explored = null;
        List<(int Index, ulong Word)>? seen = null, noticed = null;
        c.Read(ExploredSection, (r, _) => explored = r.BitSet(squares));
        c.Read(SeenSection, (r, _) => seen = Pairs(r, squares));
        c.Read(NoticedSection, (r, _) => noticed = Pairs(r, squares));

        into.Explored.Remove(level);
        foreach (var (k, _) in Of(into.Seen.Keys, level).ToList()) into.Seen.Remove(k);
        foreach (var (k, _) in Of(into.Noticed.Keys, level).ToList()) into.Noticed.Remove(k);
        if (explored != null) into.Explored[level] = explored;
        foreach (var (i, word) in seen ?? new()) into.Seen[Keys.Pair(level, i)] = (long)word;
        foreach (var (i, mask) in noticed ?? new())
        {
            var bits = new List<int>();
            for (int bit = 0; bit < 64; bit++) if ((mask & (1UL << bit)) != 0) bits.Add(bit);
            into.Noticed[Keys.Pair(level, i)] = bits;
        }
        return (width, height);
    }
}
