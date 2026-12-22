using System.Text.RegularExpressions;

namespace Mordor.Core;

/// <summary>
/// The port's own: the "What's new" box the title shows once after an upgrade. The text is
/// RELEASE_NOTES.md at the top of the repository, bundled into the program - one "## 0.2.2" section
/// per version, the same text the GitHub release carries. The original has nothing like it.
/// </summary>
public static class ReleaseNotes
{
    /// <summary>The key in the saves folder's settings for the last version whose notes were seen.</summary>
    public const string SeenKey = "ReleaseNotesSeen";

    /// <summary>One version's notes: its number as written and its text, markdown as in the file.</summary>
    public sealed record Section(Version Version, string Name, string Text);

    private static readonly Regex Heading = new(@"^##\s+v?(\d+\.\d+\.\d+)\s*$", RegexOptions.Compiled);

    /// <summary>
    /// Every "## x.y.z" section of the file, in file order. Text before the first heading is the
    /// file's own note to whoever writes it, and is no section's.
    /// </summary>
    public static IReadOnlyList<Section> Parse(string markdown)
    {
        var sections = new List<Section>();
        string? name = null;
        var body = new List<string>();
        void Close()
        {
            if (name != null && Version.TryParse(name, out var v))
                sections.Add(new Section(v, name, string.Join("\n", body).Trim('\n', '\r', ' ')));
            body.Clear();
        }
        foreach (string raw in markdown.Replace("\r\n", "\n").Split('\n'))
        {
            var m = Heading.Match(raw.TrimEnd());
            if (m.Success) { Close(); name = m.Groups[1].Value; continue; }
            if (name != null) body.Add(raw.TrimEnd());
        }
        Close();
        return sections;
    }

    /// <summary>
    /// A version as the program reports it ("0.2.2", "0.2.2-beta.1", "0.2.2+abc123") as x.y.z, or
    /// null when it is not one. A test release counts as its release: 0.2.2-beta.1 shows 0.2.2's notes.
    /// </summary>
    public static Version? VersionOf(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        string v = text.Trim();
        int cut = v.IndexOfAny(new[] { '-', '+' });
        if (cut >= 0) v = v[..cut];
        return Version.TryParse(v, out var parsed) && parsed.Build >= 0 ? new Version(parsed.Major, parsed.Minor, parsed.Build) : null;
    }

    /// <summary>
    /// The sections to show, newest first: those after <paramref name="seen"/> up to
    /// <paramref name="current"/>. With nothing seen yet - an upgrade from a version before the box,
    /// or a settings file that lost the key - only the current version's. None for a version the
    /// file has no section for, or one older than what was seen.
    /// </summary>
    public static IReadOnlyList<Section> Unseen(IReadOnlyList<Section> all, string? seen, string current)
    {
        var now = VersionOf(current);
        if (now == null) return Array.Empty<Section>();
        var last = VersionOf(seen);
        return all.Where(s => s.Version <= now && (last == null ? s.Version == now : s.Version > last))
                  .OrderByDescending(s => s.Version).ToList();
    }

    /// <summary>A run of the box's text, and how it is drawn.</summary>
    public sealed record Span(string Text, bool Bold = false, bool Italic = false);

    /// <summary>
    /// The box's lines for these sections, as the file's markdown draws them: <c>**bold**</c>,
    /// <c>*italic*</c> and <c>***bold italic***</c> as such, a link as its words, code marks dropped, a
    /// "- " item a bullet and a nested one indented under it. With more than one version, each is
    /// headed by its number, in bold, and a blank line parts them. An empty line is a blank one.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<Span>> Lines(IReadOnlyList<Section> sections)
    {
        var all = new List<IReadOnlyList<Span>>();
        foreach (var s in sections)
        {
            if (all.Count > 0) all.Add(Array.Empty<Span>());
            if (sections.Count > 1) all.Add(new[] { new Span(s.Name, Bold: true) });
            all.AddRange(Lines(s.Text));
        }
        return all;
    }

    /// <summary>One section's markdown as the box's lines (<see cref="Lines(IReadOnlyList{Section})"/>).</summary>
    public static IReadOnlyList<IReadOnlyList<Span>> Lines(string markdown)
    {
        var lines = new List<IReadOnlyList<Span>>();
        foreach (string raw in markdown.Replace("\r\n", "\n").Split('\n'))
        {
            string line = raw.TrimEnd();
            line = Regex.Replace(line, @"\[([^\]]+)\]\([^)]*\)", "$1");   // [words](url) -> words
            line = line.Replace("`", "");                                     // code: its text
            string lead = "";
            var item = Regex.Match(line, @"^(\s*)[-*]\s+(.*)$");
            if (item.Success)
            {
                lead = item.Groups[1].Value.Length >= 2 ? "      – " : "• ";
                line = item.Groups[2].Value;
            }
            else if (line.StartsWith("  ", StringComparison.Ordinal) && lines.Count > 0)
            {
                lead = "      ";
                line = line.TrimStart();
            }
            var spans = new List<Span>();
            if (lead != "") spans.Add(new Span(lead));
            spans.AddRange(Inline(line));
            lines.Add(spans);
        }
        while (lines.Count > 0 && lines[0].Count == 0) lines.RemoveAt(0);
        while (lines.Count > 0 && lines[^1].Count == 0) lines.RemoveAt(lines.Count - 1);
        return lines;
    }

    private static readonly Regex Emphasis = new(@"(\*\*\*|\*\*|\*)(?=\S)(.+?)(?<=\S)\1", RegexOptions.Compiled);

    /// <summary>A line's text in runs: <c>***x***</c> bold italic, <c>**x**</c> bold, <c>*x*</c> italic, the rest plain.</summary>
    private static IEnumerable<Span> Inline(string text)
    {
        int at = 0;
        foreach (Match m in Emphasis.Matches(text))
        {
            if (m.Index > at) yield return new Span(text[at..m.Index]);
            int stars = m.Groups[1].Length;
            yield return new Span(m.Groups[2].Value, Bold: stars >= 2, Italic: stars != 2);
            at = m.Index + m.Length;
        }
        if (at < text.Length) yield return new Span(text[at..]);
    }

    /// <summary>The box's text for these sections as plain text: the <see cref="Lines(IReadOnlyList{Section})"/>, unformatted.</summary>
    public static string BoxText(IReadOnlyList<Section> sections) => Join(Lines(sections));

    /// <summary>One section's markdown as plain text (<see cref="BoxText"/>).</summary>
    public static string Plain(string markdown) => Join(Lines(markdown));

    private static string Join(IReadOnlyList<IReadOnlyList<Span>> lines) =>
        string.Join("\n", lines.Select(l => string.Concat(l.Select(s => s.Text))));
}
