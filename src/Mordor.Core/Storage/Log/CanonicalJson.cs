using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Mordor.Core.Storage.Log;

/// <summary>
/// RFC 8785, the JSON Canonicalization Scheme, and the character hash made from it
/// (docs/design/SAVES-0.2.md 4.4; docs/CHARACTER_LOG.md). Members sorted by UTF-16
/// code units, no whitespace, strings with the minimal escapes, numbers as ECMAScript's
/// Number.prototype.toString writes the double they read as. One addition the RFC leaves to the
/// application: a member whose value is null is left out, so null and absent hash the same (4.1).
///
/// Numbers go through doubles because the RFC says so, and so a number with more significant
/// digits than a double holds (about 15 to 17; a Currency above about 10^11 with its four decimal
/// places, a long above 2^53) hashes as the nearest double. Nothing is lost by it: the log keeps
/// every number as written (<see cref="JNumber.Literal"/>) and compares numbers by their decimal
/// value (<see cref="JNumber.Exact"/>), so only the hash's check is coarser there. A number no
/// double can hold at all (beyond about 1.8e308) is refused, as the RFC requires.
/// </summary>
public static class CanonicalJson
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>The canonical text of a tree. <see cref="ArgumentException"/> for what JCS cannot write.</summary>
    public static string Text(JNode node) => node.Canonical;

    /// <summary>The canonical form as UTF-8, the bytes the hash is taken of.</summary>
    public static byte[] Utf8(JNode node) => StrictUtf8.GetBytes(Text(node));

    /// <summary>The character hash: SHA-256 of the canonical UTF-8, its first 8 bytes as 16 lower-case hex digits.</summary>
    public static string Hash(JNode node) => HashOf(Utf8(node));

    /// <summary>The first 8 bytes of SHA-256 of some bytes, as 16 lower-case hex digits.</summary>
    public static string HashOf(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes).AsSpan(0, 8));

    /// <summary>A number's canonical text: its literal read as a double (round to nearest, ties to even), then <see cref="Number(double)"/>.</summary>
    public static string Number(JNumber n)
    {
        double d = double.Parse(n.Literal, NumberStyles.Float, CultureInfo.InvariantCulture);
        if (!double.IsFinite(d)) throw new ArgumentException($"the number {n.Literal} is beyond what a double holds; RFC 8785 cannot write it");
        return Number(d);
    }

    /// <summary>
    /// ECMAScript's Number::toString (ECMA-262, Number.prototype.toString with radix 10), as RFC 8785
    /// 3.2.2.3 requires: the shortest digits that read back as the same double, then written plain
    /// for exponents from -6 to 20 and in e-notation outside them. NaN and the infinities are
    /// refused.
    /// </summary>
    public static string Number(double d)
    {
        if (!double.IsFinite(d)) throw new ArgumentException("NaN and the infinities are not JSON; RFC 8785 refuses them");
        if (d == 0) return "0";   // and minus zero
        if (d < 0) return "-" + Number(-d);

        // .NET's "R" is the shortest round-tripping text (since .NET Core 3.0); only its digits and
        // the power of ten are used, ECMAScript's layout is put on them below.
        var (_, s, e) = JNumber.Decompose(d.ToString("R", CultureInfo.InvariantCulture));
        int k = s.Length;
        long n = e + k;   // the value is 0.s * 10^n, ECMA-262's n
        var sb = new StringBuilder();
        if (k <= n && n <= 21) sb.Append(s).Append('0', (int)(n - k));
        else if (0 < n && n <= 21) sb.Append(s, 0, (int)n).Append('.').Append(s, (int)n, k - (int)n);
        else if (-6 < n && n <= 0) sb.Append("0.").Append('0', (int)-n).Append(s);
        else
        {
            sb.Append(s[0]);
            if (k > 1) sb.Append('.').Append(s, 1, k - 1);
            long p = n - 1;
            sb.Append('e').Append(p < 0 ? '-' : '+').Append(Math.Abs(p).ToString(CultureInfo.InvariantCulture));
        }
        return sb.ToString();
    }
}
