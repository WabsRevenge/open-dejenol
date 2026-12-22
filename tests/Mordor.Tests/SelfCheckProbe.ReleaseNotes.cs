using System.Text.RegularExpressions;
using Mordor.Core;

public static partial class SelfCheckProbe
{
    /// <summary>
    /// The port's own "What's new" box (ReleaseNotes): which sections it shows, how it reads the
    /// markdown, and that RELEASE_NOTES.md has a section for the version being built - so a release
    /// cannot go out without its notes.
    /// </summary>
    private static void ReleaseNotesChecks()
    {
        Console.WriteLine("\nthe \"What's new\" box: RELEASE_NOTES.md and the sections shown after an update");
        const string file = "intro, no section's\n\n## 0.3.0\n\nThird.\n\n## 0.2.2\n\n- **Bold:** a [link](https://x) and `code`\n  - nested\n\n## 0.2.1\n\nFirst.\n";
        var all = ReleaseNotes.Parse(file);
        Check("Parse: the ## x.y.z sections in file order, the intro in none",
              string.Join(",", all.Select(s => s.Name)) + "|" + all[2].Text, "0.3.0,0.2.2,0.2.1|First.");
        string Shown(string? seen, string current) => string.Join(",", ReleaseNotes.Unseen(all, seen, current).Select(s => s.Name));
        Check("an upgrade from before the box (nothing seen) shows the current version's alone", Shown("", "0.2.2"), "0.2.2");
        Check("versions skipped are shown too, newest first, none past the current", Shown("0.2.0", "0.2.2"), "0.2.2,0.2.1");
        Check("nothing once the current version is seen, or after a downgrade", Shown("0.2.2", "0.2.2") + "|" + Shown("0.3.0", "0.2.2"), "|");
        Check("a test release reads as its release; a build's +commit is dropped",
              Shown("0.2.1", "0.2.2-beta.1") + "|" + Shown("0.2.1+abc", "0.2.2+def"), "0.2.2|0.2.2");
        Check("a version the file has no section for shows nothing", Shown("0.2.2", "0.2.9"), "");
        Check("the box's text: bold, code and links plain, items bulleted, a nested one indented",
              ReleaseNotes.Plain(all[1].Text), "• Bold: a link and code\n      – nested");
        Check("a bold italic heading (***Mod***) plain too, no star left over",
              ReleaseNotes.Plain("**Mod updates**\n***Quality of Life 1.16.0***\n- An item"), "Mod updates\nQuality of Life 1.16.0\n• An item");
        static string Marked(IReadOnlyList<IReadOnlyList<ReleaseNotes.Span>> lines) =>
            string.Join("|", lines.Select(l => string.Concat(l.Select(s => (s.Bold ? "B" : "") + (s.Italic ? "I" : "") + "[" + s.Text + "]"))));
        Check("the box draws it as GitHub does: bold, italic and bold italic, the bullet plain",
              Marked(ReleaseNotes.Lines("**Bugs**\n***Quality of Life***\n- a *new* mod, **not** 2 * 3")),
              "B[Bugs]|BI[Quality of Life]|[• ][a ]I[new][ mod, ]B[not][ 2 * 3]");
        Check("more than one version: each headed by its number, in bold, a blank line between",
              Marked(ReleaseNotes.Lines(ReleaseNotes.Unseen(all, "0.2.0", "0.2.2"))).Split('|').Take(3).Aggregate((p, q) => p + "|" + q) + " ... " + Marked(ReleaseNotes.Lines(ReleaseNotes.Unseen(all, "0.2.0", "0.2.2"))).Split('|')[^2],
              "B[0.2.2]|[• ]B[Bold:][ a link and code]|[      – ][nested] ... B[0.2.1]");
        Check("more than one version: each headed by its number",
              ReleaseNotes.BoxText(ReleaseNotes.Unseen(all, "0.2.0", "0.2.2")), "0.2.2\n• Bold: a link and code\n      – nested\n\n0.2.1\nFirst.");

        // ---- the file and the build ----
        string notes = PortSource("RELEASE_NOTES.md");
        string csproj = PortSource("src", "Mordor.App", "Mordor.App.csproj");
        string version = Regex.Match(csproj, @"<Version>([^<]+)</Version>").Groups[1].Value;
        var sections = ReleaseNotes.Parse(notes);
        var current = ReleaseNotes.VersionOf(version);
        Check($"RELEASE_NOTES.md has a section for the project's version ({version}), not empty",
              sections.Any(s => s.Version == current && s.Text.Length > 0), true);
        Check("RELEASE_NOTES.md: each version once, newest first",
              sections.Select(s => s.Version).SequenceEqual(sections.Select(s => s.Version).Distinct().OrderByDescending(v => v)), true);
        Check("the program carries the file, under the name the title reads",
              csproj.Contains("<EmbeddedResource Include=\"..\\..\\RELEASE_NOTES.md\" LogicalName=\"RELEASE_NOTES.md\" />")
              && PortSource("src", "Mordor.App", "TitleWindow.axaml.cs").Contains("GetManifestResourceStream(\"RELEASE_NOTES.md\")"), true);
    }
}
