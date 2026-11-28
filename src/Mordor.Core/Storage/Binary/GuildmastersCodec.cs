namespace Mordor.Core.Storage.Binary;

/// <summary>
/// The guildmasters (<see cref="Guildmasters"/>, the original's MDATA7; in 0.1 <c>guildmasters.json</c>,
/// by name), <c>world/guildmasters.bin</c> (docs/SAVE_FORMAT.md, "guildmasters"): section 1, a count,
/// then each held guild in ascending guild index order: the index (zig-zag), a flags varint (bit 0:
/// the holder is a character, and its id follows), the id (8 bytes) when bit 0 is set, the holder's
/// name (a string) and level (zig-zag). The twelve seeded masters, and a deleted master kept as a
/// name, have no id: they are nobody. The name is for display; who holds a guild is the id
/// (docs/design/SAVES-0.2.md 3.2). There when any guild is held. A null holder is no holder, a null
/// name "".
/// </summary>
public static class GuildmastersCodec
{
    public const ushort KindVersion = 1;
    private const ushort HoldersSection = 1;
    private static readonly (ushort, ushort)[] Known = { (HoldersSection, 1) };
    private const ulong HasId = 1;

    public static byte[] Encode(Guildmasters masters)
    {
        ArgumentNullException.ThrowIfNull(masters);
        var held = masters.Held.Where(kv => kv.Value != null).OrderBy(kv => kv.Key).ToList();
        foreach (var (g, h) in held)
            if (h.Id != null && !CharacterId.IsValid(h.Id)) throw new ArgumentException($"the holder id \"{h.Id}\" of guild {g} is not a character id", nameof(masters));
        var w = new ContainerWriter(SaveKind.Guildmasters, KindVersion);
        if (held.Count > 0)
            w.Section(HoldersSection, 1, b =>
            {
                b.Count(held.Count);
                foreach (var (g, h) in held)
                {
                    b.VarInt(g);
                    b.VarUInt(h.Id != null ? HasId : 0);
                    if (h.Id != null) b.Id(h.Id);
                    b.String(h.Name ?? "");
                    b.VarInt(h.Level);
                }
            });
        return w.ToArray();
    }

    public static Guildmasters Decode(byte[] file)
    {
        var c = Container.Open(file, SaveKind.Guildmasters, KindVersion, Known);
        var masters = new Guildmasters();
        c.Read(HoldersSection, (r, _) =>
        {
            int n = r.Count(4);
            int? last = null;
            for (int i = 0; i < n; i++)
            {
                int g = r.Int32();
                if (last is int l && g <= l) throw r.Bad($"guild {g} after guild {l}");
                last = g;
                ulong flags = r.VarUInt();
                if ((flags & ~HasId) != 0) throw r.Bad($"the flags {flags} of guild {g} have bits past bit 0");
                string? id = (flags & HasId) != 0 ? r.Id() : null;
                masters.Held[g] = new Guildmasters.Holder { Id = id, Name = r.String(), Level = r.Int32() };
            }
        });
        return masters;
    }
}
