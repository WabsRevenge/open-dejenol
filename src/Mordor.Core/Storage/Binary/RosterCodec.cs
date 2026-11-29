namespace Mordor.Core.Storage.Binary;

/// <summary>
/// The record order (the original's MDATA4; in 0.1 <c>roster.json</c>, by name), <c>world/roster.bin</c>
/// (docs/SAVE_FORMAT.md, "roster"): section 1, the slot count; a bit set of that many bits, a slot's
/// bit set when it holds a character; then each held slot's character id (8 bytes), in slot order.
/// A blank slot - a deleted character's record - is kept, so the original's record numbers survive
/// (slot s is MDATA4 record s + 3; docs/design/SAVES-0.2.md 3.2). There when there is any slot. The
/// order is the roster's own, not sorted; one character holds one slot at most.
/// </summary>
public static class RosterCodec
{
    public const ushort KindVersion = 1;
    private const ushort SlotsSection = 1;
    private static readonly (ushort, ushort)[] Known = { (SlotsSection, 1) };

    /// <summary>The slots in order, each a character id or null for a blank one.</summary>
    public static byte[] Encode(IReadOnlyList<string?> slots)
    {
        ArgumentNullException.ThrowIfNull(slots);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (string? id in slots)
        {
            if (id == null) continue;
            if (!CharacterId.IsValid(id)) throw new ArgumentException($"\"{id}\" is not a character id", nameof(slots));
            if (!seen.Add(id)) throw new ArgumentException($"{id} holds two slots: one character is one record", nameof(slots));
        }
        var w = new ContainerWriter(SaveKind.Roster, KindVersion);
        if (slots.Count > 0)
            w.Section(SlotsSection, 1, b =>
            {
                b.Count(slots.Count);
                b.BitSet(Enumerable.Range(0, slots.Count).Where(i => slots[i] != null), slots.Count);
                foreach (string? id in slots) if (id != null) b.Id(id);
            });
        return w.ToArray();
    }

    /// <summary>The slots in order, each a character id or null for a blank one; empty when the file has none.</summary>
    public static List<string?> Decode(byte[] file)
    {
        var c = Container.Open(file, SaveKind.Roster, KindVersion, Known);
        var slots = new List<string?>();
        c.Read(SlotsSection, (r, _) =>
        {
            int n = r.Count(0);
            if (n == 0) throw r.Bad("a roster section of no slots");
            if ((long)n > (long)r.Remaining * 8) throw r.Bad($"{n} slots are more than the {r.Remaining} bytes left can hold");
            var held = r.BitSet(n);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            int next = 0;
            for (int i = 0; i < n; i++)
            {
                if (next < held.Count && held[next] == i)
                {
                    string id = r.Id();
                    if (!seen.Add(id)) throw r.Bad($"{id} in two slots");
                    slots.Add(id);
                    next++;
                }
                else slots.Add(null);
            }
        });
        return slots;
    }
}
