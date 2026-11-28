namespace Mordor.Core.Storage.Binary;

/// <summary>
/// The Hall of Records (<see cref="HallRecords"/>, the original's MDATA14), <c>world/records.bin</c>
/// (docs/SAVE_FORMAT.md, "records"): section 1, a count, then each record in ascending kind order:
/// its kind (<see cref="HallRecords.Kind"/>'s number, zig-zag), its value (a Currency, its
/// ten-thousandths zig-zag), its holder's name (a string: history, kept as the name even when the
/// character is gone) and its day (VB's day serial, zig-zag). There when there is any record.
/// A record that is null is no record; a null holder is written as "".
/// </summary>
public static class RecordsCodec
{
    public const ushort KindVersion = 1;
    private const ushort RecordsSection = 1;
    private static readonly (ushort, ushort)[] Known = { (RecordsSection, 1) };

    public static byte[] Encode(HallRecords hall)
    {
        var records = hall.Records.Where(kv => kv.Value != null).OrderBy(kv => kv.Key).ToList();
        var w = new ContainerWriter(SaveKind.Records, KindVersion);
        if (records.Count > 0)
            w.Section(RecordsSection, 1, b =>
            {
                b.Count(records.Count);
                foreach (var (kind, rec) in records)
                {
                    b.VarInt(kind);
                    b.Currency(rec.Value);
                    b.String(rec.Holder ?? "");
                    b.VarInt(rec.Day);
                }
            });
        return w.ToArray();
    }

    public static HallRecords Decode(byte[] file)
    {
        var c = Container.Open(file, SaveKind.Records, KindVersion, Known);
        var hall = new HallRecords();
        c.Read(RecordsSection, (r, _) =>
        {
            int n = r.Count(4);
            int? last = null;
            for (int i = 0; i < n; i++)
            {
                int kind = r.Int32();
                if (last is int l && kind <= l) throw r.Bad($"record {kind} after record {l}");
                last = kind;
                hall.Records[kind] = new HallRecords.Record { Value = r.Currency(), Holder = r.String(), Day = r.VarInt() };
            }
        });
        return hall;
    }
}
