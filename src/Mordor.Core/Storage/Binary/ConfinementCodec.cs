namespace Mordor.Core.Storage.Binary;

/// <summary>
/// The pens (<see cref="Confinement"/>, the original's MDATA15), <c>world/confinement.bin</c>
/// (docs/SAVE_FORMAT.md, "confinement"): section 1, <see cref="Confinement.KeyedBy"/> - a varint 0
/// for none (a file keyed by monster Id, from before) or 1 and the string; always there. Section 2,
/// a count, then (table index, alignment, count) zig-zag varints in (index, alignment) order;
/// section 3, any pen key not in the game's <c>"index:alignment"</c> form, as (key, count) in
/// ordinal order. Each there when it has any. The 0.1 file's <c>Entries</c> array - the computed
/// property, written as empty objects - is not written.
/// </summary>
public static class ConfinementCodec
{
    public const ushort KindVersion = 1;
    private const ushort KeyedBySection = 1, PensSection = 2, OtherKeysSection = 3;
    private static readonly (ushort, ushort)[] Known = { (KeyedBySection, 1), (PensSection, 1), (OtherKeysSection, 1) };

    public static byte[] Encode(Confinement pens)
    {
        var w = new ContainerWriter(SaveKind.Confinement, KindVersion);
        w.Section(KeyedBySection, 1, b =>
        {
            if (pens.KeyedBy is string k) { b.Count(1); b.String(k); } else b.Count(0);
        });
        PairCounts.Write(w, PensSection, OtherKeysSection, pens.Pens);
        return w.ToArray();
    }

    /// <summary>
    /// The file as pens: <see cref="Confinement.KeyedBy"/> and the counts. Moving pens keyed by Id
    /// across (<see cref="Confinement.FromIdKeys"/>) is the loader's, as it is for the 0.1 file.
    /// </summary>
    public static Confinement Decode(byte[] file)
    {
        var c = Container.Open(file, SaveKind.Confinement, KindVersion, Known);
        string? keyedBy = null;
        if (!c.Read(KeyedBySection, (r, _) =>
            {
                ulong has = r.VarUInt();
                if (has > 1) throw r.Bad($"KeyedBy marked {has}");
                if (has == 1) keyedBy = r.String();
            }))
            throw new SaveFileDamagedException(SaveDamage.Malformed, "a confinement file without its KeyedBy");
        return new Confinement { KeyedBy = keyedBy, Pens = PairCounts.Read(c, PensSection, OtherKeysSection) };
    }
}
