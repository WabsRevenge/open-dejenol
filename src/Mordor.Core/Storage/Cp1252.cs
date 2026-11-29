namespace Mordor.Core.Storage;

/// <summary>
/// Windows-1252, the ANSI code page the 1995 game's strings are in (docs/design/SAVES-0.2.md 6.3),
/// with its own 32-entry table for 0x80-0x9F so that nothing depends on the CodePages encoding
/// provider (the browser build has none). 0x00-0x7F and 0xA0-0xFF are the same code points as
/// Latin-1; 0x80-0x9F are the typographic characters (euro sign, curly quotes, dashes, ...), except
/// the five bytes 1252 leaves undefined - 0x81, 0x8D, 0x8F, 0x90, 0x9D - which read as the C1
/// control of the same number, as Latin-1 reads them (and Windows' own conversion does), so a name
/// holding one is refused by <see cref="NameRules"/> and needs a rename.
/// </summary>
public static class Cp1252
{
    /// <summary>0x80-0x9F: the character each byte stands for; an undefined byte its C1 control.</summary>
    private static readonly char[] High =
    {
        '€', '\u0081', '‚', 'ƒ', '„', '…', '†', '‡', // 80-87
        'ˆ', '‰', 'Š', '‹', 'Œ', '\u008D', 'Ž', '\u008F', // 88-8F
        '\u0090', '‘', '’', '“', '”', '•', '–', '—', // 90-97
        '˜', '™', 'š', '›', 'œ', '\u009D', 'ž', 'Ÿ', // 98-9F
    };

    private static readonly Dictionary<char, byte> Back = Enumerable.Range(0, High.Length)
        .ToDictionary(i => High[i], i => (byte)(0x80 + i));

    /// <summary>The five bytes Windows-1252 does not define.</summary>
    public static readonly IReadOnlyList<byte> Undefined = new byte[] { 0x81, 0x8D, 0x8F, 0x90, 0x9D };

    /// <summary>Bytes as the game's text: every byte one character.</summary>
    public static string Decode(ReadOnlySpan<byte> bytes)
    {
        var chars = new char[bytes.Length];
        for (int i = 0; i < bytes.Length; i++)
        {
            byte b = bytes[i];
            chars[i] = b is >= 0x80 and <= 0x9F ? High[b - 0x80] : (char)b;
        }
        return new string(chars);
    }

    /// <summary>
    /// The byte for one UTF-16 code unit, or null when 1252 has none for it. With
    /// <paramref name="undefinedToo"/>, the five C1 controls that stand for the undefined bytes
    /// (as <see cref="Decode"/> reads them) are given those bytes back.
    /// </summary>
    public static byte? ByteOf(char c, bool undefinedToo)
    {
        if (c < 0x80 || c is >= ' ' and <= 'ÿ') return (byte)c;
        if (Back.TryGetValue(c, out byte b) && (undefinedToo || !Undefined.Contains(b))) return b;
        return null;
    }

    /// <summary>
    /// <paramref name="text"/> as 1252 bytes, or false and the characters 1252 has no byte for (each
    /// once, in order; an undefined byte's control among them).
    /// </summary>
    public static bool TryEncode(string text, out byte[] bytes, out List<string> missing)
    {
        missing = new List<string>();
        var list = new List<byte>(text.Length);
        foreach (var rune in text.EnumerateRunes())
        {
            byte? b = rune.IsBmp ? ByteOf((char)rune.Value, undefinedToo: false) : null;
            if (b is byte ok) list.Add(ok);
            else if (!missing.Contains(rune.ToString())) missing.Add(rune.ToString());
        }
        bytes = list.ToArray();
        return missing.Count == 0;
    }

    /// <summary>
    /// <paramref name="text"/> as 1252 bytes, each character 1252 has no byte for written as <c>?</c>
    /// (a character outside the Basic Multilingual Plane, a surrogate pair, is one <c>?</c>); the five
    /// controls <see cref="Decode"/> gives for the undefined bytes go back to those bytes, so text read
    /// from the original is written back as it was. <paramref name="replaced"/> counts the <c>?</c>s.
    /// </summary>
    public static byte[] EncodeLossy(string text, out int replaced)
    {
        replaced = 0;
        var list = new List<byte>(text.Length);
        foreach (var rune in text.EnumerateRunes())
        {
            byte? b = rune.IsBmp ? ByteOf((char)rune.Value, undefinedToo: true) : null;
            if (b is byte ok) list.Add(ok);
            else { list.Add((byte)'?'); replaced++; }
        }
        return list.ToArray();
    }
}
