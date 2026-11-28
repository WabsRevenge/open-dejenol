using System.Globalization;

namespace Mordor.Core.Storage.Binary;

/// <summary>
/// The 0.1 world's string keys ("level:index", "itemId:alignment", "mr:index"), taken apart only
/// when they are in the one form the game itself builds (<c>$"{a}:{b}"</c> in the invariant
/// culture), so that putting one back together gives the same key: "5:3" is (5, 3), but "05:3",
/// "+5:3" or "-0:3" are not, since the game never makes and never looks one up.
/// </summary>
internal static class Keys
{
    public static bool Int(ReadOnlySpan<char> s, out int v) =>
        int.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out v)
        && s.SequenceEqual(v.ToString(CultureInfo.InvariantCulture));

    /// <summary>"a:b", both ints in the game's own form.</summary>
    public static bool Pair(string key, out int a, out int b)
    {
        a = b = 0;
        int colon = key.IndexOf(':');
        return colon > 0 && Int(key.AsSpan(0, colon), out a) && Int(key.AsSpan(colon + 1), out b);
    }

    public static string Pair(int a, int b) => a.ToString(CultureInfo.InvariantCulture) + ":" + b.ToString(CultureInfo.InvariantCulture);

    /// <summary>"prefix" then an int in the game's own form.</summary>
    public static bool Prefixed(string key, string prefix, out int v)
    {
        v = 0;
        return key.StartsWith(prefix, StringComparison.Ordinal) && Int(key.AsSpan(prefix.Length), out v);
    }
}
