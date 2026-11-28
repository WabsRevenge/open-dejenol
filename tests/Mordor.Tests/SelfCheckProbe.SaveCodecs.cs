using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using Mordor.Core;
using Mordor.Core.Storage.Binary;

public static partial class SelfCheckProbe
{
    /// <summary>
    /// The 0.2 binary world files (Mordor.Core.Storage.Binary; docs/SAVE_FORMAT.md;
    /// docs/design/SAVES-0.2.md section 5), not yet wired into the game: the primitives, the
    /// container's damage and too-new refusals, each kind's codec round-tripping generated states
    /// with their edge values, the same state in any insertion order giving the same bytes, a read
    /// written again giving the same bytes, each kind's bytes pinned for one small state (a layout
    /// change without a new kind or section version fails here), and a size report against the 0.1
    /// JSON files on synthetic data of the size of a played world. Only scratch folders; no saves
    /// are read.
    /// </summary>
    private static void SaveCodecsChecks()
    {
        Console.WriteLine("\nthe 0.2 binary world files: the container and each kind's codec (Storage/Binary, docs/SAVE_FORMAT.md)");
        CodecPrimitiveChecks();
        CodecContainerChecks();
        CodecRoundTripChecks();
        CodecGoldenChecks();
        CodecSizeReport();
    }

    // ------------------------------------------------------------------ helpers

    private static string Hex(byte[] b) => Convert.ToHexString(b);

    private static string Hex(BinWriter w) => Convert.ToHexString(w.ToArray());

    private static BinReader ReaderOf(byte[] b) => new(b, 0, b.Length, "test");

    private static BinReader ReaderOf(string hex) => ReaderOf(Convert.FromHexString(hex));

    /// <summary>What an attempt came to: read, damaged and why, too new and what, or refused at writing.</summary>
    private static string Outcome(Action a)
    {
        try { a(); return "read"; }
        catch (SaveFileDamagedException e) { return "damaged " + e.Reason; }
        catch (SaveFileTooNewException e) { return $"too new {e.Kind} {(e.SectionId is ushort s ? "section " + s : "kind")} v{e.Version}/{e.Known}"; }
        catch (ArgumentException e) { return "refused " + e.GetType().Name; }
        catch (InvalidOperationException e) { return "refused " + e.GetType().Name; }
    }

    /// <summary>A container put together by hand around any payload, its checksum right.</summary>
    private static byte[] Wrap(ushort kind, ushort kindVersion, byte[] payload)
    {
        var f = new byte[Container.HeaderSize + payload.Length];
        "ODJ\u001A"u8.CopyTo(f);
        BinaryPrimitives.WriteUInt16LittleEndian(f.AsSpan(4), kind);
        BinaryPrimitives.WriteUInt16LittleEndian(f.AsSpan(6), kindVersion);
        BinaryPrimitives.WriteUInt32LittleEndian(f.AsSpan(8), (uint)payload.Length);
        Container.Checksum(payload).CopyTo(f, 12);
        payload.CopyTo(f, Container.HeaderSize);
        return f;
    }

    private static string Inv(long n) => n.ToString(CultureInfo.InvariantCulture);

    private static string Thousands(long n) => n.ToString("N0", CultureInfo.InvariantCulture);

    // the canonical dumps a round trip is compared by: every field, in key order, so two dumps are
    // equal exactly when the states are (the automap's Noticed lists as sets, which is all they are)

    private static string MapDump(SharedMap m)
    {
        var sb = new StringBuilder();
        foreach (var (l, cells) in m.Explored.OrderBy(kv => kv.Key)) sb.Append($"E{l}=[{string.Join(",", cells.Distinct().OrderBy(i => i))}];");
        foreach (var (k, v) in m.Seen.OrderBy(kv => kv.Key, StringComparer.Ordinal)) sb.Append($"S{k}={v};");
        foreach (var (k, v) in m.Noticed.OrderBy(kv => kv.Key, StringComparer.Ordinal)) sb.Append($"N{k}=[{string.Join(",", v.Distinct().OrderBy(i => i))}];");
        return sb.ToString();
    }

    private static string FoeDump(FoeSlot f) =>
        $"{f.Ref},{f.KnownAs},{f.GroupCount},{f.Att},{f.Def},{f.Hits},{f.MaxHits},{f.Alignment},{f.IdLevel},{f.Engaged},{f.JoinOffer},{BitConverter.DoubleToInt64Bits(f.Stamp):X16}";

    private static readonly string ZeroFoeDump = FoeDump(new FoeSlot());

    /// <summary>A room, its Foes() records up to the last that is not all zero (the rest read as zero), the stamps by their bits.</summary>
    private static string RoomDump(RoomRecord r)
    {
        int n = r.Foes.Length;
        while (n > 0 && FoeDump(r.Foes[n - 1]) == ZeroFoeDump) n--;
        return $"{r.TreasureClass},{r.Lead},{BinWriter.CurrencyRaw(r.Gold)},{r.ChestTrap},{r.ChestLock}|" + string.Join("|", r.Foes.Take(n).Select(FoeDump));
    }

    private static string DungeonDump(DungeonState s) =>
        string.Join(";", s.Tally.OrderBy(kv => kv.Key).Select(kv => $"T{kv.Key}={kv.Value}"))
        + "#" + string.Join(";", s.Rooms.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Key + "=" + RoomDump(kv.Value)));

    private static string LibraryDump(Librarian.Store s) =>
        string.Join(";", s.Entries.Where(kv => kv.Value != null).OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv =>
        {
            var e = kv.Value;
            return $"{kv.Key}={e.Id},{e.Known},{e.NSeen},{e.Name ?? ""},{e.MonId},{e.LastSeen},{e.Location ?? ""},{e.NDeaths}";
        }));

    private static string HallDump(HallRecords h) =>
        string.Join(";", h.Records.Where(kv => kv.Value != null).OrderBy(kv => kv.Key).Select(kv => $"{kv.Key}={kv.Value.Value.Raw},{kv.Value.Holder ?? ""},{kv.Value.Day}"));

    private static string CountsDump(Dictionary<string, int> d) =>
        string.Join(";", d.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => $"{kv.Key}={kv.Value}"));

    private static string LogDump(IEnumerable<GuildLog.Entry> e) => string.Join(";", e.Select(x => $"{x.Guild},{x.Day},{x.Text}"));

    /// <summary>The levels a state holds keys for, in the game's own form.</summary>
    private static SortedSet<int> LevelsOf(IEnumerable<string> keys)
    {
        var set = new SortedSet<int>();
        foreach (string k in keys)
        {
            int colon = k.IndexOf(':');
            if (colon > 0 && int.TryParse(k.AsSpan(0, colon), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int l)
                && k.AsSpan(0, colon).SequenceEqual(l.ToString(CultureInfo.InvariantCulture))) set.Add(l);
        }
        return set;
    }

    private static SortedSet<int> MapLevels(SharedMap m)
    {
        var s = LevelsOf(m.Seen.Keys.Concat(m.Noticed.Keys));
        foreach (int l in m.Explored.Keys) s.Add(l);
        return s;
    }

    private static SortedSet<int> DungeonLevels(DungeonState d)
    {
        var s = LevelsOf(d.Rooms.Keys);
        foreach (int l in d.Tally.Keys) s.Add(l);
        return s;
    }

    private static Dictionary<int, byte[]> MapFiles(SharedMap m, int w, int h) =>
        MapLevels(m).ToDictionary(l => l, l => AutomapLevelCodec.Encode(m, l, w, h));

    private static SharedMap MapBack(Dictionary<int, byte[]> files)
    {
        var m = new SharedMap();
        foreach (var (l, f) in files) AutomapLevelCodec.Decode(f, m, l);
        return m;
    }

    private static Dictionary<int, byte[]> DungeonFiles(DungeonState d) =>
        DungeonLevels(d).ToDictionary(l => l, l => DungeonLevelCodec.Encode(d, l));

    private static DungeonState DungeonBack(Dictionary<int, byte[]> files)
    {
        var d = new DungeonState();
        foreach (var (l, f) in files) DungeonLevelCodec.Decode(f, d, l);
        return d;
    }

    private static bool SameFiles(Dictionary<int, byte[]> a, Dictionary<int, byte[]> b) =>
        a.Count == b.Count && a.All(kv => b.TryGetValue(kv.Key, out var o) && o.AsSpan().SequenceEqual(kv.Value));

    // ------------------------------------------------------------------ the primitives

    private static void CodecPrimitiveChecks()
    {
        // ---- varints: LEB128, seven bits a byte, low first ----
        string V(ulong v) { var w = new BinWriter(); w.VarUInt(v); return Hex(w); }
        Check("varint: 0, 127, 128, 300, 16384", $"{V(0)} {V(127)} {V(128)} {V(300)} {V(16384)}", "00 7F 8001 AC02 808001");
        Check("varint: 2^64 - 1 is ten bytes, the last 01", V(ulong.MaxValue), "FFFFFFFFFFFFFFFFFF01");
        string Z(long v) { var w = new BinWriter(); w.VarInt(v); return Hex(w); }
        Check("zig-zag: 0, -1, 1, -2, 2, -64, 64", $"{Z(0)} {Z(-1)} {Z(1)} {Z(-2)} {Z(2)} {Z(-64)} {Z(64)}", "00 01 02 03 04 7F 8001");
        Check("zig-zag: long.MinValue and MaxValue are 2^64 - 1 and - 2",
              $"{BinWriter.ZigZag(long.MinValue) == ulong.MaxValue} {BinWriter.ZigZag(long.MaxValue) == ulong.MaxValue - 1}", "True True");
        var edges = new long[] { 0, 1, -1, 63, -64, 64, -65, int.MaxValue, int.MinValue, (long)int.MaxValue + 1, long.MaxValue, long.MinValue, long.MinValue + 1 };
        int back = 0;
        foreach (long e in edges)
        {
            var w = new BinWriter(); w.VarInt(e); w.VarUInt((ulong)e);
            var r = ReaderOf(w.ToArray());
            if (r.VarInt() == e && r.VarUInt() == (ulong)e && r.AtEnd) back++;
        }
        Check($"varints: {edges.Length} edge values back, signed and unsigned", back, edges.Length);
        Check("varint read: not in its shortest form (80 00) is malformed", Outcome(() => ReaderOf("8000").VarUInt()), "damaged Malformed");
        Check("varint read: past 64 bits (a tenth byte of 02) is malformed", Outcome(() => ReaderOf("FFFFFFFFFFFFFFFFFF02").VarUInt()), "damaged Malformed");
        Check("varint read: eleven bytes is malformed", Outcome(() => ReaderOf("FFFFFFFFFFFFFFFFFF8101").VarUInt()), "damaged Malformed");
        Check("varint read: cut short is malformed", Outcome(() => ReaderOf("80").VarUInt()), "damaged Malformed");
        Check("a 32-bit field holding 2^31 is malformed", Outcome(() => ReaderOf(Z((long)int.MaxValue + 1)).Int32()), "damaged Malformed");
        Check("a 16-bit field holding 32768 is malformed", Outcome(() => ReaderOf(Z(32768)).Int16()), "damaged Malformed");
        Check("a count larger than the bytes left is malformed before anything is made", Outcome(() => ReaderOf("FFFFFFFF0F00").Count()), "damaged Malformed");

        // ---- strings: a byte count and UTF-8 ----
        string S(string s) { var w = new BinWriter(); w.String(s); return Hex(w); }
        Check("string: \"\" and \"Bob\"", $"{S("")} {S("Bob")}", "00 03426F62");
        Check("string: Zo\\u00EB is four bytes of UTF-8", S("Zoë"), "045A6FC3AB");
        var texts = new[] { "", "Bob", "Zoë", "Ébène", "\U0001F468‍\U0001F469‍\U0001F467", "中文名", "a\0b", new string('x', 300), "￿\U0010FFFF" };
        int textsBack = 0;
        foreach (string t in texts)
        {
            var w = new BinWriter(); w.String(t);
            var r = ReaderOf(w.ToArray());
            if (r.String() == t && r.AtEnd) textsBack++;
        }
        Check($"strings: {texts.Length} back exactly (combining marks, a ZWJ family, CJK, NUL, 300 bytes, U+10FFFF)", textsBack, texts.Length);
        Check("string write: a lone surrogate is refused, not written as U+FFFD", Outcome(() => new BinWriter().String("Bo\uD800b")), "refused ArgumentException");
        Check("string read: bytes that are not UTF-8 (C3 28) are malformed", Outcome(() => ReaderOf("02C328").String()), "damaged Malformed");
        Check("string read: an encoded surrogate (ED A0 80) is malformed", Outcome(() => ReaderOf("03EDA080").String()), "damaged Malformed");

        // ---- Currency: the ten-thousandths, zig-zag ----
        string C(VbCurrency c) { var w = new BinWriter(); w.Currency(c); return Hex(w); }
        Check("currency: 1 is 10,000 ten-thousandths (zig-zag 20,000)", C(VbCurrency.FromRaw(10_000)), "A09C01");
        int curBack = 0;
        var curs = new[] { VbCurrency.Zero, VbCurrency.MinValue, VbCurrency.MaxValue, VbCurrency.FromRaw(1), VbCurrency.FromRaw(-1), VbCurrency.FromRaw(10_005_000) };
        foreach (var c in curs) { var w = new BinWriter(); w.Currency(c); if (ReaderOf(w.ToArray()).Currency() == c) curBack++; }
        Check($"currency: {curs.Length} back (its range's ends, 0.0001, -0.0001, 1,000.5)", curBack, curs.Length);
        Check("currency from a decimal: 12.5 and -0.0001 exact", $"{BinWriter.CurrencyRaw(12.5m)} {BinWriter.CurrencyRaw(-0.0001m)} {BinWriter.CurrencyRaw(922337203685477.5807m)}", "125000 -1 9223372036854775807");
        Check("currency from a decimal: a fifth place is refused", Outcome(() => BinWriter.CurrencyRaw(1.23456m)), "refused ArgumentException");
        Check("currency from a decimal: past the range is refused", Outcome(() => BinWriter.CurrencyRaw(922337203685477.5808m)), "refused ArgumentException");
        Check("currency from a decimal: decimal.MaxValue is refused", Outcome(() => BinWriter.CurrencyRaw(decimal.MaxValue)), "refused ArgumentException");

        // ---- doubles: the 8 raw bytes ----
        var bitsOf = new long[]
        {
            0, unchecked((long)0x8000000000000000), BitConverter.DoubleToInt64Bits(double.NaN), 0x7FF8000000000001, 0x7FF0000000000001,
            unchecked((long)0xFFF8000000000000), unchecked((long)0xFFFFFFFFFFFFFFFF), BitConverter.DoubleToInt64Bits(double.PositiveInfinity),
            BitConverter.DoubleToInt64Bits(double.NegativeInfinity), 1, BitConverter.DoubleToInt64Bits(double.MaxValue), BitConverter.DoubleToInt64Bits(41000.25),
        };
        int dblBack = 0;
        foreach (long bits in bitsOf)
        {
            var w = new BinWriter(); w.Double(BitConverter.Int64BitsToDouble(bits));
            if (BitConverter.DoubleToInt64Bits(ReaderOf(w.ToArray()).Double()) == bits) dblBack++;
        }
        Check($"doubles: {bitsOf.Length} back bit for bit (-0, four NaNs, both infinities, the smallest subnormal, MaxValue)", dblBack, bitsOf.Length);
        { var w = new BinWriter(); w.Double(41000.25); Check("double: 41000.25 as its IEEE bytes, little-endian", Hex(w), "000000000805E440"); }

        // ---- bit sets ----
        { var w = new BinWriter(); w.BitSet(new[] { 0, 2, 9 }, 12); Check("bit set: {0, 2, 9} of 12 is 05 02", Hex(w), "0502"); }
        {
            var w = new BinWriter(); var set = Enumerable.Range(0, 900).Where(i => i % 7 == 3).ToList(); w.BitSet(set, 900);
            Check("bit set: 900 bits is 113 bytes and back", $"{w.Length} {ReaderOf(w.ToArray()).BitSet(900).SequenceEqual(set)}", "113 True");
        }
        Check("bit set write: an index past its size is refused", Outcome(() => new BinWriter().BitSet(new[] { 12 }, 12)), "refused ArgumentOutOfRangeException");
        Check("bit set read: a bit set past its size is malformed", Outcome(() => ReaderOf("0510").BitSet(12)), "damaged Malformed");
    }

    // ------------------------------------------------------------------ the container

    private static void CodecContainerChecks()
    {
        Check("container: no sections is the header alone, the checksum SHA-256 of nothing",
              Hex(new ContainerWriter(SaveKind.Store, 1).ToArray()), "4F444A1A0800010000000000E3B0C44298FC1C14");

        // a file to damage: an automap level with something in each section
        var map = new SharedMap();
        map.Merge(2, new[] { (0, 0), (3, 1), (29, 29) }, 30);
        map.Record(2, 4, 4, 30, 3); map.Note(2, 4, 4, 30, 17);
        byte[] good = AutomapLevelCodec.Encode(map, 2, 30, 30);
        string Read(byte[] f) => Outcome(() => AutomapLevelCodec.Decode(f, new SharedMap(), 2));
        Check("container: the file to damage reads", Read(good), "read");

        // every byte of the header flipped: refused, every one; each field as what it is
        var byHeader = new List<string>();
        for (int i = 0; i < Container.HeaderSize; i++)
        {
            var f = (byte[])good.Clone(); f[i] ^= 0xFF;
            byHeader.Add(Read(f));
        }
        Check("container: each of the 20 header bytes flipped is refused", byHeader.Count(o => o != "read"), 20);
        Check("container: a magic byte flipped is BadMagic", string.Join(",", byHeader.Take(4).Distinct()), "damaged BadMagic");
        Check("container: a kind byte flipped is WrongKind", string.Join(",", byHeader.Skip(4).Take(2).Distinct()), "damaged WrongKind");
        Check("container: a kind version byte flipped reads as too new (the checksum covers the payload only)",
              string.Join(",", byHeader.Skip(6).Take(2)), "too new AutomapLevel kind v254/1,too new AutomapLevel kind v65281/1");
        Check("container: a length byte flipped is Truncated or TrailingBytes (more, or less, than follows)",
              byHeader.Skip(8).Take(4).Count(o => o is "damaged Truncated" or "damaged TrailingBytes"), 4);
        Check("container: a checksum byte flipped is BadChecksum", string.Join(",", byHeader.Skip(12).Take(8).Distinct()), "damaged BadChecksum");
        {
            var f = (byte[])good.Clone(); f[6] = 0; f[7] = 0;
            Check("container: kind version 0 is malformed", Read(f), "damaged Malformed");
        }
        {
            var f = (byte[])good.Clone(); BinaryPrimitives.WriteUInt32LittleEndian(f.AsSpan(8), (uint)(good.Length - Container.HeaderSize - 1));
            Check("container: a length one short of the payload is TrailingBytes", Read(f), "damaged TrailingBytes");
        }

        // every byte of the payload flipped, and one bit of each
        int payloadRefused = 0, bitRefused = 0;
        for (int i = Container.HeaderSize; i < good.Length; i++)
        {
            var f = (byte[])good.Clone(); f[i] ^= 0xFF;
            if (Read(f) == "damaged BadChecksum") payloadRefused++;
            f = (byte[])good.Clone(); f[i] ^= (byte)(1 << (i % 8));
            if (Read(f) == "damaged BadChecksum") bitRefused++;
        }
        int payloadBytes = good.Length - Container.HeaderSize;
        Check($"container: each of the {payloadBytes} payload bytes flipped is BadChecksum", payloadRefused, payloadBytes);
        Check($"container: one bit of each payload byte flipped is BadChecksum", bitRefused, payloadBytes);

        // cut short at every length, and one byte too many
        var cuts = Enumerable.Range(0, good.Length).Select(n => Read(good[..n])).ToList();
        Check("container: cut short at each length is damaged (under 4 bytes Truncated, then the magic holds and it is Truncated)",
              $"{cuts.Count(c => c == "damaged Truncated")}/{good.Length}", $"{good.Length}/{good.Length}");
        Check("container: a byte appended is TrailingBytes", Read(good.Append((byte)0).ToArray()), "damaged TrailingBytes");
        Check("container: an empty file is Truncated", Read(Array.Empty<byte>()), "damaged Truncated");

        // not this format at all
        var wrongMagic = (byte[])good.Clone(); wrongMagic[2] = (byte)'K';
        Check("container: magic ODK 0x1A is BadMagic", Read(wrongMagic), "damaged BadMagic");
        Check("container: a 0.1 JSON file is BadMagic", Read(Encoding.UTF8.GetBytes("{\"Explored\":{}}")), "damaged BadMagic");
        Check("container: the 0.1 guild log (Int32 count first) is BadMagic", Read(new byte[] { 2, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }), "damaged BadMagic");
        Check("container: a whole file of another kind is WrongKind", Read(WorldCodec.Encode(3)), "damaged WrongKind");
        Check("container: a kind this version has no number for is WrongKind", Read(Wrap(99, 1, Array.Empty<byte>())), "damaged WrongKind");

        // too new: refused whole, never read with a part dropped
        Check("too new: kind version 2", Read(new ContainerWriter(SaveKind.AutomapLevel, 2).Section(1, 1, b => { b.Count(30); b.Count(30); }).ToArray()),
              "too new AutomapLevel kind v2/1");
        Check("too new: a section id this version does not know",
              Read(new ContainerWriter(SaveKind.AutomapLevel, 1).Section(1, 1, b => { b.Count(30); b.Count(30); }).Section(9, 1, b => b.Byte(0)).ToArray()),
              "too new AutomapLevel section 9 v1/0");
        Check("too new: a known section at version 2",
              Read(new ContainerWriter(SaveKind.AutomapLevel, 1).Section(1, 2, b => { b.Count(30); b.Count(30); }).ToArray()),
              "too new AutomapLevel section 1 v2/1");
        Check("too new: a section too new in a file damaged too is damaged (the checksum first)",
              Read(((Func<byte[]>)(() => { var f = new ContainerWriter(SaveKind.AutomapLevel, 1).Section(1, 2, b => { b.Count(30); b.Count(30); }).ToArray(); f[^1] ^= 1; return f; }))()),
              "damaged BadChecksum");

        // whole and checksummed, but not as a writer of this format writes: malformed
        byte[] Sec(ushort id, ushort ver, params byte[] body)
        {
            var w = new BinWriter(); w.U16(id); w.U16(ver); w.Count(body.Length); w.Bytes(body); return w.ToArray();
        }
        byte[] Cat(params byte[][] parts) => parts.SelectMany(p => p).ToArray();
        var size = Sec(1, 1, 30, 30);
        Check("malformed: sections out of order", Read(Wrap(4, 1, Cat(Sec(3, 1, 0), size))), "damaged Malformed");
        Check("malformed: a section twice", Read(Wrap(4, 1, Cat(size, size))), "damaged Malformed");
        Check("malformed: a section at version 0", Read(Wrap(4, 1, Sec(1, 0, 30, 30))), "damaged Malformed");
        Check("malformed: a section longer than the payload", Read(Wrap(4, 1, Cat(size, new byte[] { 2, 0, 1, 0, 50, 0 }))), "damaged Malformed");
        Check("malformed: a section header cut short", Read(Wrap(4, 1, Cat(size, new byte[] { 2, 0, 1 }))), "damaged Malformed");
        Check("malformed: a section with bytes left unread", Read(Wrap(4, 1, Sec(1, 1, 30, 30, 0))), "damaged Malformed");
        Check("malformed: the automap without its size section", Read(Wrap(4, 1, Array.Empty<byte>())), "damaged Malformed");
        Check("malformed: the world without its section", Outcome(() => WorldCodec.Decode(Wrap(3, 1, Array.Empty<byte>()))), "damaged Malformed");
        Check("container: an unknown kind's file still opens generically (the inspector's view)",
              $"{Container.Read(Wrap(99, 7, Sec(5, 3, 1, 2, 3))).Sections.Count} {Container.Read(Wrap(99, 7, Sec(5, 3, 1, 2, 3))).Sections[0].Version}", "1 3");
        Check("writer: sections out of order are refused",
              Outcome(() => new ContainerWriter(SaveKind.Store, 1).Section(2, 1, _ => { }).Section(1, 1, _ => { })), "refused InvalidOperationException");
    }
}
