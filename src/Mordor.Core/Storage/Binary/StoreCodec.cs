namespace Mordor.Core.Storage.Binary;

/// <summary>
/// The store's shelves (<see cref="StoreStock"/>, the original's MDATA6), <c>world/store.bin</c>
/// (docs/SAVE_FORMAT.md, "store"): section 1, a count, then (item id, alignment, count) zig-zag
/// varints in (item id, alignment) order; section 2, any shelf key not in the game's
/// <c>"itemId:alignment"</c> form, as (key, count) in ordinal order. Each there when it has any.
/// </summary>
public static class StoreCodec
{
    public const ushort KindVersion = 1;
    private const ushort ShelfSection = 1, OtherKeysSection = 2;
    private static readonly (ushort, ushort)[] Known = { (ShelfSection, 1), (OtherKeysSection, 1) };

    public static byte[] Encode(StoreStock store)
    {
        var w = new ContainerWriter(SaveKind.Store, KindVersion);
        PairCounts.Write(w, ShelfSection, OtherKeysSection, store.Shelf);
        return w.ToArray();
    }

    public static StoreStock Decode(byte[] file)
    {
        var c = Container.Open(file, SaveKind.Store, KindVersion, Known);
        return new StoreStock { Shelf = PairCounts.Read(c, ShelfSection, OtherKeysSection) };
    }
}
