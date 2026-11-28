using System.Buffers.Binary;
using System.Text;

namespace Mordor.Core.Storage.Binary;

/// <summary>
/// The primitives of the binary world files (docs/SAVE_FORMAT.md, "Values"), written into a
/// growing buffer: little-endian fixed widths, unsigned LEB128 varints, zig-zag for signed ones,
/// strings as a varint byte count and UTF-8, VB Currency as its ten-thousandths, a double as its
/// 8 raw bytes, and bit sets. Anything that would not read back as the same value is refused with
/// an <see cref="ArgumentException"/> rather than written changed.
/// </summary>
public sealed class BinWriter
{
    private byte[] _buf = new byte[256];
    private int _len;

    /// <summary>Strict: a lone surrogate is refused, not written as U+FFFD.</summary>
    internal static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public int Length => _len;

    public byte[] ToArray() => _buf.AsSpan(0, _len).ToArray();

    internal ReadOnlySpan<byte> Written => _buf.AsSpan(0, _len);

    private Span<byte> Grow(int n)
    {
        if (_len + n > _buf.Length) Array.Resize(ref _buf, Math.Max(_buf.Length * 2, _len + n));
        var s = _buf.AsSpan(_len, n);
        _len += n;
        return s;
    }

    public void Byte(byte b) => Grow(1)[0] = b;

    public void Bytes(ReadOnlySpan<byte> b) => b.CopyTo(Grow(b.Length));

    public void U16(ushort v) => BinaryPrimitives.WriteUInt16LittleEndian(Grow(2), v);

    public void U32(uint v) => BinaryPrimitives.WriteUInt32LittleEndian(Grow(4), v);

    public void U64(ulong v) => BinaryPrimitives.WriteUInt64LittleEndian(Grow(8), v);

    /// <summary>A character id (<see cref="CharacterId"/>) as its 60 bits in 8 bytes, little-endian; anything that is not an id is refused.</summary>
    public void Id(string id)
    {
        if (!CharacterId.TryToBits(id, out ulong bits)) throw new ArgumentException($"\"{id}\" is not a character id", nameof(id));
        U64(bits);
    }

    /// <summary>Unsigned LEB128: seven bits a byte, low first, the top bit set on every byte but the last.</summary>
    public void VarUInt(ulong v)
    {
        while (v >= 0x80) { Byte((byte)(v | 0x80)); v >>= 7; }
        Byte((byte)v);
    }

    /// <summary>A signed value, zig-zag (0, -1, 1, -2, ... as 0, 1, 2, 3, ...) and then LEB128.</summary>
    public void VarInt(long v) => VarUInt(ZigZag(v));

    public static ulong ZigZag(long v) => (ulong)((v << 1) ^ (v >> 63));

    /// <summary>A count or other non-negative number held in an int.</summary>
    public void Count(int n)
    {
        if (n < 0) throw new ArgumentOutOfRangeException(nameof(n), n, "a count cannot be negative");
        VarUInt((ulong)n);
    }

    /// <summary>The byte count as a varint, then the UTF-8. A null is refused: the codecs decide what one means.</summary>
    public void String(string s)
    {
        ArgumentNullException.ThrowIfNull(s);
        byte[] b;
        try { b = Utf8.GetBytes(s); }
        catch (EncoderFallbackException e) { throw new ArgumentException($"not writable as UTF-8 (a lone surrogate at {e.Index}): the text would not read back the same", nameof(s), e); }
        Count(b.Length);
        Bytes(b);
    }

    /// <summary>A Currency as its exact ten-thousandths, zig-zag.</summary>
    public void Currency(VbCurrency c) => VarInt(c.Raw);

    /// <summary>
    /// A decimal that holds a Currency (a room's Fight.Gold): exact, or refused - a fifth decimal
    /// place or a figure past the Currency's range would not read back the same.
    /// </summary>
    public void Currency(decimal m) => VarInt(CurrencyRaw(m));

    public static long CurrencyRaw(decimal m)
    {
        decimal scaled;
        try { scaled = m * VbCurrency.Scale; }
        catch (OverflowException) { scaled = decimal.MaxValue; }
        if (scaled != decimal.Truncate(scaled) || scaled < long.MinValue || scaled > long.MaxValue)
            throw new ArgumentException($"{m} is not a Currency (four decimal places, within its range): it would not read back the same", nameof(m));
        return (long)scaled;
    }

    /// <summary>The 8 bytes of the IEEE double, little-endian: every value, NaNs and -0 among them, bit for bit.</summary>
    public void Double(double d) => BinaryPrimitives.WriteInt64LittleEndian(Grow(8), BitConverter.DoubleToInt64Bits(d));

    /// <summary>
    /// A set of indices below <paramref name="bits"/> as ceil(bits / 8) bytes, index i in byte i / 8 at
    /// bit i % 8 (low bit first); the unused high bits of the last byte are 0.
    /// </summary>
    public void BitSet(IEnumerable<int> set, int bits)
    {
        if (bits < 0) throw new ArgumentOutOfRangeException(nameof(bits));
        var b = Grow((bits + 7) / 8);
        b.Clear();
        foreach (int i in set)
        {
            if (i < 0 || i >= bits) throw new ArgumentOutOfRangeException(nameof(set), i, $"an index outside the set's {bits} bits");
            b[i >> 3] |= (byte)(1 << (i & 7));
        }
    }
}
