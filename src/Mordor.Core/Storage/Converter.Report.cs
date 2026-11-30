using System.Globalization;
using System.Text;

namespace Mordor.Core.Storage;

/// <summary>How a conversion is made: the version written, the clock, the ids, and the tests' fault hook.</summary>
public sealed class ConverterOptions
{
    /// <summary>The version that converts: the marker's <c>WrittenBy</c> and each log's <c>by</c>.</summary>
    public string By { get; init; } = "";

    /// <summary>The clock (local time) the stamps and the logs' times are taken from.</summary>
    public Func<DateTime> Clock { get; init; } = () => DateTime.Now;

    /// <summary>Where the characters' ids are drawn from (<see cref="CharacterIdSource.Default"/> when null).</summary>
    public CharacterIdSource? Ids { get; init; }

    /// <summary>
    /// A test seam: called with the name of each step as it is done ("backed up", "read", "staged",
    /// "verified", "planned", "moved &lt;path&gt;", "committed", "cleaned"). An exception thrown from it
    /// stops the conversion there, as a crash or a power cut would; nothing is tidied after it.
    /// </summary>
    public Action<string>? Fault { get; init; }

    /// <summary>
    /// New names for the converted copy (docs/design/SAVES-0.2.md 10.3, the tool's and odj-save's
    /// <c>--rename</c>), by the source's file name for a character (a 0.1 <c>Bob.json</c>, the original's
    /// <c>MDATA4.MDR record 5</c>) or by its id. Each is given after the ids are drawn and the references
    /// resolved, and the exact matches of the old name in the Hall of Records and the Library's finders,
    /// and the guildmasters the character holds, follow it. None at the title's conversion.
    /// </summary>
    public IReadOnlyDictionary<string, string> Renames { get; init; } = new Dictionary<string, string>();

    /// <summary>
    /// Write nothing while a character still needs a new name (<see cref="ConversionOutcome.RenamesNeeded"/>):
    /// the tool's and odj-save's conversions into a new folder, which ask for the names instead
    /// (10.3). Without it such characters are kept as their 0.1 files (7.4).
    /// </summary>
    public bool StopForRenames { get; init; }

    public static readonly ConverterOptions Default = new();
}

/// <summary>How a conversion ended.</summary>
public enum ConversionOutcome
{
    /// <summary>Not run (yet).</summary>
    None,
    /// <summary>Converted, read back and found equal; in place, every move done.</summary>
    Converted,
    /// <summary>The source could not be read at all (not there, not a folder or zip of 0.1 saves).</summary>
    SourceUnreadable,
    /// <summary>The destination is not empty: a conversion never writes over anything.</summary>
    DestinationNotEmpty,
    /// <summary>What was written did not read back as the world that was read: nothing kept, nothing moved.</summary>
    NotVerified,
    /// <summary>In place: an entry of the player's has a name the conversion needs at the top (a folder called <c>config</c>, say). Nothing moved.</summary>
    NameTaken,
    /// <summary>In place: another game has the world open (world.lock). Nothing done.</summary>
    WorldOpen,
    /// <summary>Into a new folder for the tool (<see cref="ConverterOptions.StopForRenames"/>): characters need a new name first (<see cref="ConversionReport.NeedRename"/>). Nothing written.</summary>
    RenamesNeeded,
    /// <summary>Something failed that should not (a disk full, no access): <see cref="ConversionReport.Problem"/> says what.</summary>
    Failed,
}

/// <summary>What became of one character in a conversion (docs/design/SAVES-0.2.md 7.4).</summary>
public enum ConvertedStatus
{
    /// <summary>Converted, and playable.</summary>
    Ok,
    /// <summary>Its name breaks the name rules or is another's ignoring case: not converted, its 0.1 file kept in <c>characters/</c> for the game editor's Upgrade (or, for the tool's conversions into a new folder, a new name asked for).</summary>
    NeedsRename,
    /// <summary>Its 0.1 file was a world or mod file's too: not converted, its 0.1 file kept in <c>characters/</c> for the game editor's Upgrade.</summary>
    SharedFile,
}

/// <summary>One character the conversion met, as the report lists it: its id ("" when it is kept as its 0.1 file), and the file it is kept as then.</summary>
public sealed record ConvertedCharacter(string Id, string Name, string FileName, ConvertedStatus Status, IReadOnlyList<string> Reasons)
{
    /// <summary>The file name in <c>characters/</c> its 0.1 file is kept under (<see cref="SavedCharacter.KeptAs"/>); null when it is converted.</summary>
    public string? KeptAs { get; init; }
}

/// <summary>
/// What a conversion did (docs/design/SAVES-0.2.md 7.3, 10.3): the counts, every character and what
/// became of it, those kept as their 0.1 files with their reasons, what was not converted and why,
/// the 0.1 entries moved and the player's left where they are, and the notes of the read. Written as
/// text to <c>logs/conversion-&lt;stamp&gt;.txt</c> of the converted world.
/// </summary>
public sealed class ConversionReport
{
    public string Source { get; set; } = "";
    public string Destination { get; set; } = "";
    /// <summary>When the conversion began (local time).</summary>
    public DateTime Started { get; set; }
    public string By { get; set; } = "";
    /// <summary>What the source was: <see cref="Converter.FromKind"/> ("0.1") or "original".</summary>
    public string FromKind { get; set; } = Converter.FromKind;
    /// <summary>The 0.1 version the source says wrote it ("0.1.8"), "" when it does not say.</summary>
    public string FromVersion { get; set; } = "";
    /// <summary>In place, in the player's saves folder (rather than into an empty folder).</summary>
    public bool InPlace { get; set; }

    public ConversionOutcome Outcome { get; set; }
    /// <summary>Why it did not finish, in a sentence; null when it did.</summary>
    public string? Problem { get; set; }

    /// <summary>Every character converted, in the source's file-name order.</summary>
    public List<ConvertedCharacter> Characters { get; } = new();
    /// <summary>Files 0.1 took for characters that did not read as one: not converted, and why.</summary>
    public List<(string File, string Reason)> NotConverted { get; } = new();
    /// <summary>The world files written (paths relative to the world, '/' between the parts).</summary>
    public List<string> WorldFiles { get; } = new();
    /// <summary>In place: the entries 0.1 itself wrote, moved into <c>0.1-files/</c>.</summary>
    public List<string> Moved { get; } = new();
    /// <summary>In place: the entries at the top of the folder that 0.1 did not write, left where they are.</summary>
    public List<string> LeftInPlace { get; } = new();
    /// <summary>What was odd in the source (<see cref="SaveWorld.Notes"/>) and what the conversion itself noted.</summary>
    public List<string> Notes { get; } = new();
    /// <summary>The backup taken before anything moved (in place), relative to the saves folder.</summary>
    public string? Backup { get; set; }
    /// <summary>Where this report was written, relative to the world; null until it is.</summary>
    public string? File { get; set; }

    public IEnumerable<ConvertedCharacter> NeedRename => Characters.Where(c => c.Status == ConvertedStatus.NeedsRename);
    /// <summary>The characters kept as their 0.1 files in <c>characters/</c>.</summary>
    public IEnumerable<ConvertedCharacter> Kept => Characters.Where(c => c.KeptAs != null);
    public IEnumerable<ConvertedCharacter> Playable => Characters.Where(c => c.Status == ConvertedStatus.Ok);

    /// <summary>The report as the text file holds it.</summary>
    public string ToText()
    {
        var sb = new StringBuilder();
        void Line(string s = "") => sb.Append(s).Append('\n');
        string Stamp(DateTime t) => t.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        Line($"OpenDejenol: saves converted from {(FromKind == Converter.FromKind ? "0.1" : "the original game")} to 0.2");
        Line();
        Line($"When:      {Stamp(Started)}");
        Line($"By:        OpenDejenol {By}");
        Line($"From:      {Source}{(FromVersion != "" ? $" (written by OpenDejenol {FromVersion})" : "")}");
        Line($"To:        {Destination}{(InPlace ? " (in place: the 0.1 files moved into 0.1-files)" : "")}");
        Line($"Outcome:   {Outcome}{(Problem != null ? ": " + Problem : "")}");
        if (Backup != null) Line($"Backup:    {Backup} (every 0.1 file, taken before anything moved)");
        Line();
        Line($"Characters converted: {Playable.Count()}; kept as 0.1 files: {Kept.Count()}");
        Line($"Not converted: {NotConverted.Count}");
        Line($"World files written: {WorldFiles.Count}");
        if (InPlace) Line($"0.1 entries moved into 0.1-files: {Moved.Count}; left where they were: {LeftInPlace.Count}");

        if (Kept.Any())
        {
            Line();
            Line("Kept as their 0.1 files in characters/ (upgrade them in the OpenDejenol Game Editor):");
            foreach (var c in Kept) Line($"  {Quote(c.Name)} (from {c.FileName}, kept as {SaveFolder.CharactersName}/{c.KeptAs}): {string.Join("; ", c.Reasons)}");
        }
        else if (NeedRename.Any())
        {
            Line();
            Line("Need a new name for the converted copy:");
            foreach (var c in NeedRename) Line($"  {Quote(c.Name)} (from {c.FileName}): {string.Join("; ", c.Reasons)}");
        }
        if (NotConverted.Count > 0)
        {
            Line();
            Line("Not converted (the file is kept as it was" + (InPlace ? ", in 0.1-files" : "") + "):");
            foreach (var (file, reason) in NotConverted) Line($"  {file}: {reason}");
        }
        Line();
        Line("Characters:");
        foreach (var c in Characters) Line(c.KeptAs == null ? $"  {c.Id}  {Quote(c.Name)}  from {c.FileName}  {c.Status}" : $"  (kept)        {Quote(c.Name)}  from {c.FileName}  {c.Status}");
        if (WorldFiles.Count > 0)
        {
            Line();
            Line("World files:");
            foreach (string f in WorldFiles) Line("  " + f);
        }
        if (InPlace)
        {
            Line();
            Line("Moved into 0.1-files, unchanged:");
            foreach (string m in Moved) Line("  " + m);
            Line();
            Line("Left where they were (not files 0.1 wrote; yours to keep or remove):");
            if (LeftInPlace.Count == 0) Line("  (none)");
            foreach (string m in LeftInPlace) Line("  " + m);
        }
        if (Notes.Count > 0)
        {
            Line();
            Line("Notes:");
            foreach (string n in Notes) Line("  " + n);
        }
        return sb.ToString();
    }

    /// <summary>A name as the report shows it: quoted, any character that does not show (a zero-width space, a control) as its code.</summary>
    public static string Quote(string name)
    {
        var sb = new StringBuilder("\"");
        foreach (var r in name.EnumerateRunes())
        {
            var cat = System.Text.Rune.GetUnicodeCategory(r);
            bool hidden = cat is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.Surrogate
                              or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned
                              or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator;
            // ZWJ and ZWNJ join what is beside them, as names may (NameRules): left as they are
            if (hidden && r.Value is not (0x200C or 0x200D)) sb.Append($"<U+{r.Value:X4}>");
            else sb.Append(r.ToString());
        }
        return sb.Append('"').ToString();
    }

    public override string ToString() => $"{Outcome}: {Characters.Count} characters ({Playable.Count()} converted, {Kept.Count()} kept as 0.1, {NeedRename.Count()} needing a name), {NotConverted.Count} not converted";
}
