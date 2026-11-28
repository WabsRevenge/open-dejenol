using System.Globalization;
using System.Text;
using Mordor.Core;

public static partial class SelfCheckProbe
{
    /// <summary>
    /// The 0.2 name rules (NameRules; docs/design/SAVES-0.2.md section 6, docs/GAME_FILES.md
    /// "Character names"): a table of names, each with what Clean must make of it, then the keys.
    /// Every name is written with escapes, so the check reads the same in any editor, and the
    /// output shows only ASCII. Nothing here depends on the system's culture: the keys are held
    /// under tr-TR as well, where a culture's own upper case of i would differ.
    /// </summary>
    private static void NameRulesChecks()
    {
        Console.WriteLine("\nthe 0.2 name rules (NameRules; the original: cmdSave_Click, CHARCREA.BAS:125-130)");

        // what a name is shown as in the output: ASCII kept, everything else as U+XXXX
        static string Esc(string s)
        {
            var b = new StringBuilder();
            foreach (Rune r in s.EnumerateRunes()) b.Append(r.Value is >= 0x20 and < 0x7F ? ((char)r.Value).ToString() : $"<U+{r.Value:X4}>");
            return b.ToString();
        }
        static string Rep(string s, int n) => string.Concat(Enumerable.Repeat(s, n));

        const string Family = "\U0001F468\u200D\U0001F469\u200D\U0001F467";   // man ZWJ woman ZWJ girl: one grapheme, 18 bytes
        const string England = "\U0001F3F4\U000E0067\U000E0062\U000E0065\U000E006E\U000E0067\U000E007F";   // black flag + tags g b e n g + cancel tag: one grapheme, 28 bytes
        const string Scotland = "\U0001F3F4\U000E0067\U000E0062\U000E0073\U000E0063\U000E0074\U000E007F";
        const string Grin = "\U0001F600";                                        // one grapheme, 4 bytes
        const string GTilde = "g\u0303";                                         // no precomposed form: two code points, 3 bytes

        // ---- the table: raw name, the problem, and for an accepted one the name stored ----
        var cases = new (string What, string? Raw, NameProblem Want, string? Stored)[]
        {
            // trimmed at both ends, ASCII and Unicode White_Space alike; inside, spaces stay
            ("trim: ASCII spaces", "  Bob  ", NameProblem.None, "Bob"),
            ("trim: NBSP, ideographic space, em space, tab", "\u00A0\u3000Bob\u2003\t", NameProblem.None, "Bob"),
            ("trim: line breaks at the ends", "\r\nBob\u2028\n", NameProblem.None, "Bob"),
            ("inner spaces kept (ASCII and NBSP)", "Bob van\u00A0Dyke", NameProblem.None, "Bob van\u00A0Dyke"),
            ("ZWSP is not White_Space: not trimmed, refused", "\u200BBob", NameProblem.Invisible, null),
            // empty
            ("empty", "", NameProblem.Empty, null),
            ("null", null, NameProblem.Empty, null),
            ("only spaces (ASCII and Unicode)", " \u00A0\u3000\u2009 ", NameProblem.Empty, null),
            // NFC
            ("NFC: decomposed E-acute stored composed", "E\u0301be\u0300ne", NameProblem.None, "\u00C9b\u00E8ne"),
            ("NFC: composed stays composed", "\u00C9b\u00E8ne", NameProblem.None, "\u00C9b\u00E8ne"),
            // the original's two
            ("| refused (the original's)", "Bo|b", NameProblem.Bar, null),
            ("\" refused (the original swallows it)", "Bo\"b", NameProblem.Quote, null),
            ("| before anything else wrong", "B\u0007o|b", NameProblem.Bar, null),
            // Cc
            ("Cc: BEL", "Bo\u0007b", NameProblem.Control, null),
            ("Cc: ESC", "Bo\u001Bb", NameProblem.Control, null),
            ("Cc: inner tab", "Bo\tb", NameProblem.Control, null),
            ("Cc: DEL", "Bo\u007Fb", NameProblem.Control, null),
            ("Cc: C1 0x80 (a Latin-1 read of 1252's euro)", "Bo\u0080b", NameProblem.Control, null),
            ("Cc: NUL", "Bo\0b", NameProblem.Control, null),
            // line breaks inside
            ("line break: LF", "Bo\nb", NameProblem.LineBreak, null),
            ("line break: CR LF", "Bo\r\nb", NameProblem.LineBreak, null),
            ("line break: NEL", "Bo\u0085b", NameProblem.LineBreak, null),
            ("Zl: line separator", "Bo\u2028b", NameProblem.LineBreak, null),
            ("Zp: paragraph separator", "Bo\u2029b", NameProblem.LineBreak, null),
            // Cf
            ("Cf: zero-width space", "Bo\u200Bb", NameProblem.Invisible, null),
            ("Cf: soft hyphen", "Bo\u00ADb", NameProblem.Invisible, null),
            ("Cf: BOM at the start", "\uFEFFBob", NameProblem.Invisible, null),
            ("Cf: word joiner", "Bo\u2060b", NameProblem.Invisible, null),
            ("Cf: LRE (U+202A)", "Bo\u202Ab", NameProblem.Invisible, null),
            ("Cf: RLO (U+202E)", "Bo\u202Eb", NameProblem.Invisible, null),
            ("Cf: LRI (U+2066)", "Bo\u2066b", NameProblem.Invisible, null),
            ("Cf: PDI (U+2069)", "Bo\u2069b", NameProblem.Invisible, null),
            ("Cf: LRM (U+200E)", "Bo\u200Eb", NameProblem.Invisible, null),
            // Cs
            ("Cs: a lone high surrogate", "Bo\uD800b", NameProblem.NotText, null),
            ("Cs: a lone low surrogate at the end", "Bob\uDC00", NameProblem.NotText, null),
            ("Cs: a pair the wrong way round", "Bo\uDC00\uD800b", NameProblem.NotText, null),
            // Co
            ("Co: private use U+E000", "Bo\uE000b", NameProblem.PrivateUse, null),
            ("Co: plane-15 private use", "Bo\U000F0000b", NameProblem.PrivateUse, null),
            // Cn
            ("Cn: unassigned U+0378", "Bo\u0378b", NameProblem.Unassigned, null),
            ("Cn: noncharacter U+FFFF", "Bo\uFFFFb", NameProblem.Unassigned, null),
            ("Cn: noncharacter U+FDD0", "Bo\uFDD0b", NameProblem.Unassigned, null),
            // ZWJ and ZWNJ allowed inside
            ("ZWJ: a family emoji", Family, NameProblem.None, Family),
            ("ZWJ: the family in a name", "Bob " + Family, NameProblem.None, "Bob " + Family),
            // the tag characters that spell a subdivision flag (allowed 2026-11-28)
            ("tag: the England flag", England, NameProblem.None, England),
            ("tag: the Scotland flag in a name", "Ada " + Scotland, NameProblem.None, "Ada " + Scotland),
            ("ZWNJ: Persian mi-khaham", "\u0645\u06CC\u200C\u062E\u0648\u0627\u0647\u0645", NameProblem.None, "\u0645\u06CC\u200C\u062E\u0648\u0627\u0647\u0645"),
            ("a flag (two regional indicators)", "\U0001F1EB\U0001F1F7", NameProblem.None, "\U0001F1EB\U0001F1F7"),
            ("Greek with breathing and accent", "\u1F08\u03C7\u03B9\u03BB\u03BB\u03B5\u03CD\u03C2", NameProblem.None, "\u1F08\u03C7\u03B9\u03BB\u03BB\u03B5\u03CD\u03C2"),
            ("CJK", "\u674E\u5C0F\u9F8D", NameProblem.None, "\u674E\u5C0F\u9F8D"),
            ("punctuation only is visible", "?!", NameProblem.None, "?!"),
            ("a symbol only is visible", "\u2620", NameProblem.None, "\u2620"),
            ("look-alikes allowed: Cyrillic o in Bob", "B\u043Eb", NameProblem.None, "B\u043Eb"),
            // no visible character
            ("only a ZWJ", "\u200D", NameProblem.NoVisible, null),
            ("only tag characters", "\U000E0067\U000E007F", NameProblem.NoVisible, null),
            ("only ZWNJ, space, ZWJ", "\u200C \u200D", NameProblem.NoVisible, null),
            ("only a combining acute", "\u0301", NameProblem.NoVisible, null),
            ("only a variation selector", "\uFE0F", NameProblem.NoVisible, null),
            // length: 30 graphemes, 120 UTF-8 bytes
            ("30 ASCII letters", Rep("a", 30), NameProblem.None, Rep("a", 30)),
            ("31 ASCII letters", Rep("a", 31), NameProblem.TooLong, null),
            ("30 two-code-point graphemes (90 bytes)", Rep(GTilde, 30), NameProblem.None, Rep(GTilde, 30)),
            ("31 two-code-point graphemes (93 bytes)", Rep(GTilde, 31), NameProblem.TooLong, null),
            ("30 decomposed e-acutes compose to 30", Rep("e\u0301", 30), NameProblem.None, Rep("\u00E9", 30)),
            ("31 decomposed e-acutes are 31", Rep("e\u0301", 31), NameProblem.TooLong, null),
            ("spaces trimmed before counting", "  " + Rep("a", 30) + "  ", NameProblem.None, Rep("a", 30)),
            ("30 emoji, 120 bytes: both at the cap", Rep(Grin, 30), NameProblem.None, Rep(Grin, 30)),
            ("29 emoji and g-tilde-grave: 30, 121 bytes", Rep(Grin, 29) + "g\u0303\u0300", NameProblem.TooManyBytes, null),
            ("6 families: 6 graphemes, 108 bytes", Rep(Family, 6), NameProblem.None, Rep(Family, 6)),
            ("7 families: 7 graphemes, 126 bytes", Rep(Family, 7), NameProblem.TooManyBytes, null),
            ("31 families: too long comes first", Rep(Family, 31), NameProblem.TooLong, null),
        };
        foreach (var (what, raw, want, stored) in cases)
        {
            var (name, problem) = NameRules.Clean(raw);
            if (want == NameProblem.None)
                Check("names: " + what, $"{problem} [{Esc(name)}]", $"{want} [{Esc(stored!)}]");
            else
                Check("names: " + what, problem, want);
        }
        Check("names: an accepted name is clean again unchanged",
              cases.Where(c => c.Want == NameProblem.None).Count(c => NameRules.Clean(c.Stored) == (c.Stored!, NameProblem.None)),
              cases.Count(c => c.Want == NameProblem.None));
        Check("names: the lengths the table leans on", $"{new StringInfo(Family).LengthInTextElements} {Encoding.UTF8.GetByteCount(Family)} "
              + $"{new StringInfo(Rep(Grin, 29) + "g\u0303\u0300").LengthInTextElements} {Encoding.UTF8.GetByteCount(Rep(Grin, 29) + "g\u0303\u0300")}",
              "1 18 30 121");
        Check("names: every problem has a box", Enum.GetValues<NameProblem>().Count(p => p == NameProblem.None || NameRules.Box(p).Text.Length > 0),
              Enum.GetValues<NameProblem>().Length);

        // ---- one name, one key ----
        var pairs = new (string What, string A, string B, bool Same)[]
        {
            ("Bob and BOB", "Bob", "BOB", true),
            ("bob and Bob with a space after", "bob", "Bob ", true),
            ("E-acute-b-e-grave-ne and its capitals", "\u00C9b\u00E8ne", "\u00C9B\u00C8NE", true),
            ("decomposed lower case and composed capitals", "E\u0301be\u0300ne", "\u00C9B\u00C8NE", true),
            ("composed and decomposed", "\u00C9b\u00E8ne", "E\u0301be\u0300ne", true),
            ("Greek sigma, final and capital", "\u039F\u03B4\u03C5\u03C3\u03C3\u03B5\u03CD\u03C2", "\u039F\u0394\u03A5\u03A3\u03A3\u0395\u038E\u03A3", true),
            ("i and I, whatever the culture", "istanbul", "ISTANBUL", true),
            ("Latin a and Cyrillic a are two names", "a", "\u0430", false),
            ("Bob and Bob with a Cyrillic o", "Bob", "B\u043Eb", false),
            ("Strasse with sharp s and STRASSE: two names (accepted)", "Stra\u00DFe", "STRASSE", false),
            ("Bob and Bobby", "Bob", "Bobby", false),
        };
        void Keys(string under)
        {
            foreach (var (what, a, b, same) in pairs)
                Check($"keys{under}: {what}", NameRules.Same(a, b), same);
            Check($"keys{under}: Bob's key", NameRules.Key("Bob"), "BOB");
            Check($"keys{under}: istanbul's key", NameRules.Key("istanbul"), "ISTANBUL");
        }
        Keys("");
        var cultureWas = CultureInfo.CurrentCulture;
        CultureInfo? turkish = null;
        try { turkish = CultureInfo.GetCultureInfo("tr-TR"); } catch (CultureNotFoundException) { }
        if (turkish == null || turkish.TextInfo.ToUpper('i') == 'I')
            Console.WriteLine("  note  tr-TR has no dotted capital on this system (invariant globalization): the keys were held under one culture only");
        else
        {
            try { CultureInfo.CurrentCulture = turkish; Keys(" under tr-TR"); }
            finally { CultureInfo.CurrentCulture = cultureWas; }
        }
        Check("keys: Same agrees with OrdinalIgnoreCase on the cleaned names",
              pairs.Count(p => NameRules.Same(p.A, p.B) == string.Equals(NameRules.Clean(p.A).Name, NameRules.Clean(p.B).Name, StringComparison.OrdinalIgnoreCase)),
              pairs.Length);
        Check("keys: E-acute-b-e-grave-ne composed and decomposed: one stored name, one key",
              (NameRules.Clean("E\u0301be\u0300ne").Name == NameRules.Clean("\u00C9b\u00E8ne").Name, NameRules.Key("E\u0301be\u0300ne") == NameRules.Key("\u00C9b\u00E8ne")),
              (true, true));

        // ---- the original's boxes, word for word ----
        string Norm(string s) => s.Replace("\r\n", "\n");
        string cc = Norm(Decompiled("decompiled", "CHARCREA.BAS"));
        var (emptyTitle, emptyText) = NameRules.Box(NameProblem.Empty);
        var (barTitle, barText) = NameRules.Box(NameProblem.Bar);
        Check("CHARCREA.BAS:125-127: an empty name, the original's box",
              cc.Contains($"    If  txtName.Text = \"\" Then\n        l0098 = MsgBox(\"{emptyText}\", 64, \"{emptyTitle}\")\n        Exit Sub\n"), true);
        Check("CHARCREA.BAS:128-130: a |, the original's box",
              cc.Contains($"    ElseIf InStr(txtName.Text, \"|\") <> False Then\n        MsgBox \"{barText}\", mc00A4, \"{barTitle}\"\n        Exit Sub\n"), true);
        Check("CHARCREA.BAS:416-419: txtName_KeyPress swallows \" (34)",
              cc.Contains("Sub txtName_KeyPress (KeyAscii As Integer)\n    If  KeyAscii = 34 Then\n        KeyAscii = False\n    End If\n"), true);
        string main = Norm(Decompiled("decompiled", "MAIN.TXT"));
        Check("MAIN.TXT:305-306: the name is String * 30", main.Contains($"Type T5810\n  M548B As String * {NameRules.MaxLength}\n"), true);
    }
}
