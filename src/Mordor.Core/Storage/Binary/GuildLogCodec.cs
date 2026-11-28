namespace Mordor.Core.Storage.Binary;

/// <summary>
/// The guild log (<see cref="GuildLog"/>, the original's MDATA9; in 0.1 the port's own MDATA9.MDR),
/// <c>world/guildlog.bin</c> (docs/SAVE_FORMAT.md, "guild log"): section 1, a count, then each
/// entry oldest first, as the log holds them - guild (zig-zag), day (VB's day serial, zig-zag),
/// text (a string). There when the log has any entry. The order is the log's own, not sorted.
/// </summary>
public static class GuildLogCodec
{
    public const ushort KindVersion = 1;
    private const ushort EntriesSection = 1;
    private static readonly (ushort, ushort)[] Known = { (EntriesSection, 1) };

    public static byte[] Encode(IReadOnlyList<GuildLog.Entry> entries)
    {
        var w = new ContainerWriter(SaveKind.GuildLog, KindVersion);
        if (entries.Count > 0)
            w.Section(EntriesSection, 1, b =>
            {
                b.Count(entries.Count);
                foreach (var e in entries)
                {
                    b.VarInt(e.Guild);
                    b.VarInt(e.Day);
                    b.String(e.Text ?? "");
                }
            });
        return w.ToArray();
    }

    public static List<GuildLog.Entry> Decode(byte[] file)
    {
        var c = Container.Open(file, SaveKind.GuildLog, KindVersion, Known);
        var entries = new List<GuildLog.Entry>();
        c.Read(EntriesSection, (r, _) =>
        {
            int n = r.Count(3);
            for (int i = 0; i < n; i++) entries.Add(new GuildLog.Entry(r.Int32(), r.VarInt(), r.String()));
        });
        return entries;
    }
}
