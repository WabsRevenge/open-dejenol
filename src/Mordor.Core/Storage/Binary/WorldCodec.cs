namespace Mordor.Core.Storage.Binary;

/// <summary>
/// The world's singletons, <c>world/world.bin</c> (docs/SAVE_FORMAT.md, "world"): section 1, the
/// deepest level anyone has reached (<see cref="DungeonState.DeepestReached"/>, MDATA8's record 2;
/// in 0.1 dungeon.json), a zig-zag varint. Always there.
/// </summary>
public static class WorldCodec
{
    public const ushort KindVersion = 1;
    private const ushort DeepestSection = 1;
    private static readonly (ushort, ushort)[] Known = { (DeepestSection, 1) };

    public static byte[] Encode(DungeonState state) => Encode(state.DeepestReached);

    public static byte[] Encode(int deepestReached) =>
        new ContainerWriter(SaveKind.World, KindVersion).Section(DeepestSection, 1, b => b.VarInt(deepestReached)).ToArray();

    /// <summary>The deepest level reached.</summary>
    public static int Decode(byte[] file)
    {
        var c = Container.Open(file, SaveKind.World, KindVersion, Known);
        int deepest = 0;
        if (!c.Read(DeepestSection, (r, _) => deepest = r.Int32()))
            throw new SaveFileDamagedException(SaveDamage.Malformed, "a world file without the deepest level reached");
        return deepest;
    }

    /// <summary>The file into <paramref name="into"/>'s <see cref="DungeonState.DeepestReached"/>.</summary>
    public static void Decode(byte[] file, DungeonState into) => into.DeepestReached = Decode(file);
}
