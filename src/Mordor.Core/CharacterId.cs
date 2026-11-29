using System.Security.Cryptography;

namespace Mordor.Core;

/// <summary>
/// A character's id in the 0.2 saves (docs/design/SAVES-0.2.md 3.1): twelve characters of lower-case
/// Crockford base32 - <c>0-9a-z</c> without <c>i l o u</c> - holding 60 bits, the first character the
/// top five. Lower case only, so no file system can take two ids for one; no punctuation, so no
/// system reserves one. Given at creation, at conversion and when a 0.1 character is upgraded or the
/// original's saves imported, and never changed afterwards: a rename keeps it.
///
/// The alphabet is in ascending ASCII order, so two ids compare ordinally as their bits compare
/// numerically, and the binary world files store an id as its 60 bits in 8 bytes.
/// </summary>
public static class CharacterId
{
    /// <summary>Characters in an id.</summary>
    public const int Length = 12;

    /// <summary>Bits an id holds: five a character.</summary>
    public const int Bits = 5 * Length;

    /// <summary>The largest value an id holds, 2^60 - 1.</summary>
    public const ulong MaxBits = (1UL << Bits) - 1;

    /// <summary>Crockford's base32 in lower case, in value order: 0 is '0', 31 is 'z'.</summary>
    public const string Alphabet = "0123456789abcdefghjkmnpqrstvwxyz";

    /// <summary>The id of 60 bits.</summary>
    public static string FromBits(ulong bits)
    {
        if (bits > MaxBits) throw new ArgumentOutOfRangeException(nameof(bits), bits, "an id holds 60 bits");
        Span<char> s = stackalloc char[Length];
        for (int i = Length - 1; i >= 0; i--) { s[i] = Alphabet[(int)(bits & 31)]; bits >>= 5; }
        return new string(s);
    }

    /// <summary>The 60 bits of an id; false for anything that is not one, exactly as written (no upper case, no look-alikes, no padding).</summary>
    public static bool TryToBits(string? id, out ulong bits)
    {
        bits = 0;
        if (id == null || id.Length != Length) return false;
        foreach (char ch in id)
        {
            int v = ch < 128 ? Alphabet.IndexOf(ch) : -1;
            if (v < 0) return false;
            bits = (bits << 5) | (uint)v;
        }
        return true;
    }

    /// <summary>The 60 bits of an id; throws <see cref="FormatException"/> for anything else.</summary>
    public static ulong ToBits(string id) =>
        TryToBits(id, out ulong b) ? b : throw new FormatException($"\"{id}\" is not a character id: twelve of {Alphabet}");

    /// <summary>Whether this is an id, exactly as written.</summary>
    public static bool IsValid(string? id) => TryToBits(id, out _);
}

/// <summary>
/// Where new character ids come from: 60 random bits from <see cref="RandomNumberGenerator"/>
/// (<see cref="Crypto"/>), or, for a test, a seeded <see cref="Random"/> (<see cref="Seeded"/>) that
/// draws the same ids every run. <see cref="Default"/> is the one the game draws from, and the test
/// seam: a check may put a seeded source there and must put the old one back.
/// </summary>
public sealed class CharacterIdSource
{
    private readonly Random? _seeded;
    private readonly object _lock = new();

    private CharacterIdSource(Random? seeded) => _seeded = seeded;

    /// <summary>Random bits from the system's generator.</summary>
    public static CharacterIdSource Crypto { get; } = new(null);

    /// <summary>The same ids, in the same order, for the same seed.</summary>
    public static CharacterIdSource Seeded(int seed) => new(new Random(seed));

    /// <summary>The source the game's own id draws use (creation, conversion); <see cref="Crypto"/> unless a test has put another.</summary>
    public static CharacterIdSource Default { get; set; } = Crypto;

    /// <summary>How many draws <see cref="Next"/> makes before it gives up on a <c>taken</c> that refuses everything.</summary>
    public const int MaxDraws = 1000;

    /// <summary>
    /// A new id: drawn again while <paramref name="taken"/> says it is in use (3.1: 60 bits makes that
    /// theoretical, but a hand-copied world can hold anything). Throws
    /// <see cref="InvalidOperationException"/> after <see cref="MaxDraws"/> refusals.
    /// </summary>
    public string Next(Func<string, bool>? taken = null)
    {
        for (int i = 0; i < MaxDraws; i++)
        {
            string id = CharacterId.FromBits(Draw());
            if (taken == null || !taken(id)) return id;
        }
        throw new InvalidOperationException($"no free character id in {MaxDraws} draws");
    }

    private ulong Draw()
    {
        Span<byte> b = stackalloc byte[8];
        if (_seeded == null) RandomNumberGenerator.Fill(b);
        else lock (_lock) _seeded.NextBytes(b);
        return global::System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(b) & CharacterId.MaxBits;
    }
}
