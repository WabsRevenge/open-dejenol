namespace Mordor.Core.Storage.Binary;

/// <summary>
/// A 0.1 map of <c>"a:b"</c> keys to counts (the store's shelves, the pens): the keys in the game's
/// own form as (a, b, count) triples of zig-zag varints in (a, b) order after a count; any other key,
/// which the game never looks up but a 0.1 file can hold, kept in a section of its own as
/// (string, count) pairs in ordinal order, so nothing read is dropped.
/// </summary>
internal static class PairCounts
{
    public static void Write(ContainerWriter w, ushort pairsSection, ushort othersSection, Dictionary<string, int> counts)
    {
        var pairs = new List<(int A, int B, int N)>();
        var others = new List<(string Key, int N)>();
        foreach (var (k, n) in counts)
            if (Keys.Pair(k, out int a, out int b)) pairs.Add((a, b, n)); else others.Add((k, n));
        pairs.Sort((x, y) => (x.A, x.B).CompareTo((y.A, y.B)));
        others.Sort((x, y) => string.CompareOrdinal(x.Key, y.Key));
        if (pairs.Count > 0)
            w.Section(pairsSection, 1, b =>
            {
                b.Count(pairs.Count);
                foreach (var (a, bb, n) in pairs) { b.VarInt(a); b.VarInt(bb); b.VarInt(n); }
            });
        if (others.Count > 0)
            w.Section(othersSection, 1, b =>
            {
                b.Count(others.Count);
                foreach (var (k, n) in others) { b.String(k); b.VarInt(n); }
            });
    }

    public static Dictionary<string, int> Read(ContainerFile c, ushort pairsSection, ushort othersSection)
    {
        var counts = new Dictionary<string, int>();
        c.Read(pairsSection, (r, _) =>
        {
            int n = r.Count(3);
            (int, int)? last = null;
            for (int i = 0; i < n; i++)
            {
                var at = (r.Int32(), r.Int32());
                if (last is { } l && at.CompareTo(l) <= 0) throw r.Bad($"{at} after {l}");
                last = at;
                counts[Keys.Pair(at.Item1, at.Item2)] = r.Int32();
            }
        });
        c.Read(othersSection, (r, _) =>
        {
            int n = r.Count(2);
            string? last = null;
            for (int i = 0; i < n; i++)
            {
                string k = r.String();
                if (last != null && string.CompareOrdinal(k, last) <= 0) throw r.Bad($"the key {k} out of order, or twice");
                if (Keys.Pair(k, out int _, out int _)) throw r.Bad($"the key {k} written as an odd one");
                last = k;
                counts[k] = r.Int32();
            }
        });
        return counts;
    }
}
