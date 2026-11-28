using System.Buffers.Binary;
using System.Text;

namespace Mordor.Core.Storage.Binary;

/// <summary>
/// The primitives of <see cref="BinWriter"/>, read back. Strict, so that a file reads only one way
/// and writing what was read gives the same bytes: a value that runs past the end, a varint longer
/// than its shortest form or than 64 bits, invalid UTF-8, the unused bits of a bit set not 0 - each
/// is <see cref="SaveDamage.Malformed"/>.
/// </summary>
public sealed class BinReader
{
    private readonly byte[] _buf;
    private int _pos;
    private readonly int _end;
    private readonly string _where;

    public BinReader(byte[] buf, int start, int length, string where)
    {
        _buf = buf; _pos = start; _end = start + length; _where = where;
    }

    public int Remaining => _end - _pos;

    public bool AtEnd => _pos >= _end;

    public SaveFileDamagedException Bad(string what) => new(SaveDamage.Malformed, $"{_where}: {what}");

    private ReadOnlySpan<byte> Take(int n, string what)
    {
        if (n < 0 || n > _end - _pos) throw Bad($"{what} runs past the end");
        var s = _buf.AsSpan(_pos, n);
        _pos += n;
        return s;
    }

    public byte Byte() => Take(1, "a byte")[0];

    /// <summary>Passes over <paramref name="n"/> bytes (a section's body, read on its own).</summary>
    public void Skip(int n) => Take(n, $"{n} bytes");

    public ushort U16() => BinaryPrimitives.ReadUInt16LittleEndian(Take(2, "a 16-bit field"));

    public ulong U64() => BinaryPrimitives.ReadUInt64LittleEndian(Take(8, "a 64-bit field"));

    /// <summary>A character id: 8 bytes, the top four bits 0.</summary>
    public string Id()
    {
        ulong bits = U64();
        if (bits > CharacterId.MaxBits) throw Bad("a character id with bits past its 60");
        return CharacterId.FromBits(bits);
    }

    public ulong VarUInt()
    {
        ulong v = 0;
        for (int i = 0; ; i++)
        {
            if (_pos >= _end) throw Bad("a varint runs past the end");
            byte b = _buf[_pos++];
            if (i == 9 && b > 1) throw Bad("a varint past 64 bits");
            v |= (ulong)(b & 0x7F) << (7 * i);
            if ((b & 0x80) == 0)
            {
                if (b == 0 && i > 0) throw Bad("a varint not in its shortest form");
                return v;
            }
        }
    }

    public long VarInt() => UnZigZag(VarUInt());

    public static long UnZigZag(ulong v) => (long)(v >> 1) ^ -(long)(v & 1);

    /// <summary>A zig-zag varint that must fit an int.</summary>
    public int Int32()
    {
        long v = VarInt();
        if (v < int.MinValue || v > int.MaxValue) throw Bad($"{v} is past a 32-bit field");
        return (int)v;
    }

    /// <summary>A zig-zag varint that must fit a short.</summary>
    public short Int16()
    {
        long v = VarInt();
        if (v < short.MinValue || v > short.MaxValue) throw Bad($"{v} is past a 16-bit field");
        return (short)v;
    }

    /// <summary>
    /// A count of things to come, each at least <paramref name="leastBytes"/> bytes: one larger than
    /// what is left cannot be right, and is refused before anything is made for it.
    /// </summary>
    public int Count(int leastBytes = 1)
    {
        ulong n = VarUInt();
        if (n > int.MaxValue || (leastBytes > 0 && (long)n * leastBytes > Remaining)) throw Bad($"a count of {n} is more than the {Remaining} bytes left can hold");
        return (int)n;
    }

    public string String()
    {
        int n = Count();
        var b = Take(n, "a string");
        try { return BinWriter.Utf8.GetString(b); }
        catch (DecoderFallbackException) { throw Bad("a string that is not UTF-8"); }
    }

    public VbCurrency Currency() => VbCurrency.FromRaw(VarInt());

    public double Double() => BitConverter.Int64BitsToDouble(BinaryPrimitives.ReadInt64LittleEndian(Take(8, "a double")));

    /// <summary>The set indices of a bit set of <paramref name="bits"/> bits, ascending.</summary>
    public List<int> BitSet(int bits)
    {
        if (bits < 0) throw Bad("a bit set of negative size");
        var b = Take((bits + 7) / 8, $"a bit set of {bits} bits");
        if ((bits & 7) != 0 && (b[^1] >> (bits & 7)) != 0) throw Bad("a bit set with bits past its size");
        var set = new List<int>();
        for (int i = 0; i < b.Length; i++)
            for (int k = 0; k < 8; k++)
                if ((b[i] & (1 << k)) != 0) set.Add(i * 8 + k);
        return set;
    }

    /// <summary>Everything read: what is left over is a part this version would drop, and is refused.</summary>
    public void End()
    {
        if (_pos != _end) throw Bad($"{_end - _pos} bytes left unread");
    }
}
