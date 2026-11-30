using System.Globalization;
using System.Text;

namespace Mordor.Core;

/// <summary>Why <see cref="NameRules.Clean"/> refused a name; <see cref="None"/> when it did not.</summary>
public enum NameProblem
{
    None,
    /// <summary>Nothing left once the spaces at either end are gone.</summary>
    Empty,
    /// <summary>A <c>|</c> in it (the original's own refusal).</summary>
    Bar,
    /// <summary>A <c>"</c> in it (the original swallows the key).</summary>
    Quote,
    /// <summary>A control character (General Category Cc) other than a line break.</summary>
    Control,
    /// <summary>A line break inside it: CR, LF, NEL (Cc) or a line or paragraph separator (Zl, Zp).</summary>
    LineBreak,
    /// <summary>An invisible format character (Cf) other than ZWJ and ZWNJ.</summary>
    Invisible,
    /// <summary>A lone surrogate (Cs): the text is not valid UTF-16.</summary>
    NotText,
    /// <summary>A private-use character (Co).</summary>
    PrivateUse,
    /// <summary>A code point this system's Unicode does not know (Cn), noncharacters among them.</summary>
    Unassigned,
    /// <summary>No letter, number, punctuation or symbol: only spaces, joiners and marks.</summary>
    NoVisible,
    /// <summary>More than <see cref="NameRules.MaxLength"/> user-perceived characters.</summary>
    TooLong,
    /// <summary>More than <see cref="NameRules.MaxBytes"/> bytes in UTF-8.</summary>
    TooManyBytes,
}

/// <summary>
/// The port's rules for a character's name, from 0.2 (docs/design/SAVES-0.2.md section 6;
/// docs/GAME_FILES.md, "Character names"). One cleaning, <see cref="Clean"/>, and one comparison,
/// <see cref="Same"/> (through <see cref="Key"/>), for character creation, the tool's rename, the
/// converter and the load-time check alike. Built on .NET's own functions only: no Unicode table
/// of the port's.
///
/// The original refuses only an empty name and a <c>|</c> in <c>cmdSave_Click</c>
/// (CHARCREA.BAS:125-130) and swallows <c>"</c> in <c>txtName_KeyPress</c> (CHARCREA.BAS:416-423),
/// in a field of <c>String * 30</c> (MAIN.TXT:306). The rest is the port's, decided for 0.2
/// (docs/FIDELITY.md). Character creation uses it (CharacterCreationWindow, which also swallows a
/// typed <c>"</c> as the original does), and so do the load-time checks of characters/
/// (Storage.CharacterFiles: a stored name it would not store as it is is held back for the game editor).
/// </summary>
public static class NameRules
{
    /// <summary>The most user-perceived characters (grapheme clusters) a name may have: the original's field is 30.</summary>
    public const int MaxLength = 30;

    /// <summary>The most UTF-8 bytes a name may take, whatever its script.</summary>
    public const int MaxBytes = 120;

    const char Zwnj = '\u200C', Zwj = '\u200D';

    /// <summary>
    /// The name as it is stored, and why it is refused if it is. In order: normalised to NFC,
    /// trimmed of Unicode White_Space at both ends (<see cref="string.Trim()"/>), then refused when
    /// empty, for a <c>|</c> or a <c>"</c>, for any code point of General Category Cc, Cf (but ZWJ
    /// and ZWNJ), Cs, Co, Cn, Zl or Zp, for having no letter, number, punctuation or symbol, and
    /// for more than <see cref="MaxLength"/> grapheme clusters or <see cref="MaxBytes"/> UTF-8 bytes.
    /// <para>When the problem is <see cref="NameProblem.None"/>, <c>Name</c> is the name to store;
    /// otherwise it is the text as far as the cleaning got (normalised and trimmed when it could
    /// be), for showing only.</para>
    /// </summary>
    public static (string Name, NameProblem Problem) Clean(string? raw)
    {
        string s = raw ?? "";
        // a lone surrogate is not text: Normalize would throw on it, and EnumerateRunes would read it as U+FFFD
        if (HasLoneSurrogate(s)) return (s.Trim(), NameProblem.NotText);
        try { s = s.Normalize(NormalizationForm.FormC); }
        catch (ArgumentException) { return (s.Trim(), NameProblem.NotText); }
        s = s.Trim();

        if (s.Length == 0) return (s, NameProblem.Empty);
        if (s.Contains('|')) return (s, NameProblem.Bar);
        if (s.Contains('"')) return (s, NameProblem.Quote);

        bool visible = false;
        foreach (Rune r in s.EnumerateRunes())
        {
            var problem = ProblemOf(r);
            if (problem != NameProblem.None) return (s, problem);
            if (IsVisible(Rune.GetUnicodeCategory(r))) visible = true;
        }
        if (!visible) return (s, NameProblem.NoVisible);

        if (new StringInfo(s).LengthInTextElements > MaxLength) return (s, NameProblem.TooLong);
        if (Encoding.UTF8.GetByteCount(s) > MaxBytes) return (s, NameProblem.TooManyBytes);
        return (s, NameProblem.None);
    }

    /// <summary>
    /// The form two names are compared in: NFC, trimmed, then <see cref="string.ToUpperInvariant"/>,
    /// the simple, culture-invariant case mapping that <see cref="StringComparison.OrdinalIgnoreCase"/>
    /// also uses. <c>Bob</c> and <c>BOB</c>, <c>Ébène</c> and <c>ÉBÈNE</c> have one key; <c>Straße</c>
    /// and <c>STRASSE</c> do not (ß has no one-letter capital), nor do a Latin <c>a</c> and a
    /// Cyrillic <c>а</c>. The same whatever the system's culture.
    /// </summary>
    public static string Key(string? name)
    {
        string s = name ?? "";
        if (!HasLoneSurrogate(s))
        {
            try { s = s.Normalize(NormalizationForm.FormC); }
            catch (ArgumentException) { }
        }
        return s.Trim().ToUpperInvariant();
    }

    /// <summary>Whether two names are the same name: their <see cref="Key"/>s are equal, ordinally.</summary>
    public static bool Same(string? a, string? b) => string.Equals(Key(a), Key(b), StringComparison.Ordinal);

    /// <summary>
    /// The refusal box for a problem: its title and its text. The empty name's and the <c>|</c>'s
    /// are the original's (CHARCREA.BAS:126, 129); the <c>"</c>'s follows the <c>|</c>'s, and the
    /// rest are the port's, in the original's "Sorry!" box.
    /// </summary>
    public static (string Title, string Text) Box(NameProblem problem) => problem switch
    {
        NameProblem.None => ("", ""),
        NameProblem.Empty => ("NO NAME!", "No Name Defined!"),
        NameProblem.Bar => ("Sorry!", "The character '|' is not allowed in a Character name."),
        NameProblem.Quote => ("Sorry!", "The character '\"' is not allowed in a Character name."),
        NameProblem.Control => ("Sorry!", "Control characters are not allowed in a Character name."),
        NameProblem.LineBreak => ("Sorry!", "Line breaks are not allowed in a Character name."),
        NameProblem.Invisible => ("Sorry!", "Invisible characters are not allowed in a Character name."),
        NameProblem.NotText => ("Sorry!", "This Character name is not valid text."),
        NameProblem.PrivateUse => ("Sorry!", "Private-use characters are not allowed in a Character name."),
        NameProblem.Unassigned => ("Sorry!", "Characters unknown to this system are not allowed in a Character name."),
        NameProblem.NoVisible => ("Sorry!", "A Character name needs at least one letter, number or symbol."),
        NameProblem.TooLong => ("Sorry!", $"A Character name may be at most {MaxLength} characters long."),
        NameProblem.TooManyBytes => ("Sorry!", "This Character name is too long to be saved."),
        _ => throw new ArgumentOutOfRangeException(nameof(problem)),
    };

    /// <summary>The refusal a single code point earns, or <see cref="NameProblem.None"/>.</summary>
    static NameProblem ProblemOf(Rune r)
    {
        if (r.Value is '\r' or '\n' or 0x85) return NameProblem.LineBreak;
        return Rune.GetUnicodeCategory(r) switch
        {
            UnicodeCategory.Control => NameProblem.Control,
            UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator => NameProblem.LineBreak,
            // ZWJ and ZWNJ, and the tag characters (U+E0020-E007F) that spell a subdivision flag such as
            // England or Scotland after a black flag: the owner allowed both (2026-11-28)
            UnicodeCategory.Format => r.Value is Zwj or Zwnj or (>= 0xE0020 and <= 0xE007F) ? NameProblem.None : NameProblem.Invisible,
            UnicodeCategory.Surrogate => NameProblem.NotText,
            UnicodeCategory.PrivateUse => NameProblem.PrivateUse,
            UnicodeCategory.OtherNotAssigned => NameProblem.Unassigned,
            _ => NameProblem.None,
        };
    }

    /// <summary>A letter, number, punctuation or symbol (L, N, P, S): something that shows.</summary>
    static bool IsVisible(UnicodeCategory c) => c switch
    {
        UnicodeCategory.UppercaseLetter or UnicodeCategory.LowercaseLetter or UnicodeCategory.TitlecaseLetter
            or UnicodeCategory.ModifierLetter or UnicodeCategory.OtherLetter => true,
        UnicodeCategory.DecimalDigitNumber or UnicodeCategory.LetterNumber or UnicodeCategory.OtherNumber => true,
        UnicodeCategory.ConnectorPunctuation or UnicodeCategory.DashPunctuation or UnicodeCategory.OpenPunctuation
            or UnicodeCategory.ClosePunctuation or UnicodeCategory.InitialQuotePunctuation
            or UnicodeCategory.FinalQuotePunctuation or UnicodeCategory.OtherPunctuation => true,
        UnicodeCategory.MathSymbol or UnicodeCategory.CurrencySymbol or UnicodeCategory.ModifierSymbol
            or UnicodeCategory.OtherSymbol => true,
        _ => false,
    };

    static bool HasLoneSurrogate(string s)
    {
        for (int i = 0; i < s.Length; i++)
        {
            if (char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])) { i++; continue; }
            if (char.IsSurrogate(s[i])) return true;
        }
        return false;
    }
}
