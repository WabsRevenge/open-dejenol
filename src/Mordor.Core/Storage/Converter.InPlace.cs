using System.Text.Json;

namespace Mordor.Core.Storage;

/// <summary>What a saves folder is, as the game's start finds it (docs/design/SAVES-0.2.md 7.1), in the order it looks.</summary>
public enum SavesState
{
    /// <summary>Nothing of a world and nothing 0.1 wrote: a fresh 0.2 world (or no folder yet).</summary>
    Fresh,
    /// <summary>A conversion was cut short after its plan was written: the next start finishes it, without asking (7.1 case 1).</summary>
    PlanCutShort,
    /// <summary>A conversion was cut short while staging, before anything moved: its staging folder is removed (case 2).</summary>
    StagingCutShort,
    /// <summary>A 0.2 world: <c>saves-format.json</c> says Format 2 (case 3).</summary>
    World,
    /// <summary>A 0.2 world with 0.1 progress files at its top as well (a game from before 0.1.7, or files copied in): the start refuses it until the player sorts it out (7.5).</summary>
    Mixed,
    /// <summary>A newer game's: its marker's Format is above this game's.</summary>
    TooNew,
    /// <summary>0.1 progress at the top - characters, the roster, the automap, ... (case 4): converted at the start, without asking.</summary>
    V01,
    /// <summary>Only 0.1's settings and logs (and the mods' files): no progress to convert, the files tidied away (case 5).</summary>
    V01Leftovers,
}

/// <summary>A saves folder's top level sorted (7.3, "0.1's own files, and the player's").</summary>
public sealed class SortedEntries
{
    /// <summary>What 0.1 itself wrote, which a conversion moves into <c>0.1-files/</c>: paths relative to the folder ('/' between the parts; a <c>BACKUP/before-import-...</c> folder may be one).</summary>
    public List<string> Own { get; } = new();
    /// <summary>Everything else at the top, by name: the player's, left where it is.</summary>
    public List<string> Players { get; } = new();
    /// <summary>The 0.2 game's and the converter's own at the top (<c>backups/</c>, <c>world.lock</c>), neither 0.1's nor the player's.</summary>
    public List<string> Ours { get; } = new();
}

public static partial class Converter
{
    /// <summary>The staging folder of a conversion in place, at the top of the saves folder.</summary>
    public const string StagingName = ".converting";
    /// <summary>The file a staging folder is begun with, which says the folder is the converter's.</summary>
    public const string StagingMarkName = ".staging";
    /// <summary>The plan, in the staging folder: the moves still to make (7.3 step 6).</summary>
    public const string PlanName = "plan.json";
    /// <summary>The backup's "what": <c>backups/before-conversion-&lt;stamp&gt;.zip</c>.</summary>
    public const string BackupWhat = WorldBackups.Events.Conversion;

    /// <summary>The names the 0.2 world takes at the top of the folder, which the player's own entries may not have.</summary>
    private static readonly string[] TopNames =
    {
        SaveFolder.CharactersName, SaveFolder.WorldName, SaveFolder.ModsName, SaveFolder.ConfigName, SaveFolder.LogsName,
        LegacyFilesName, StagingName,
    };

    public static string StagingDir(string dir) => Path.Combine(dir, StagingName);
    public static string PlanFile(string dir) => Path.Combine(StagingDir(dir), PlanName);
    private static string StagingMark(string dir) => Path.Combine(StagingDir(dir), StagingMarkName);

    // ------------------------------------------------------------------ what is there

    /// <summary>What the folder is (7.1): only reads.</summary>
    public static SavesState Survey(string dir)
    {
        try
        {
            if (!Directory.Exists(dir)) return SavesState.Fresh;
            if (File.Exists(PlanFile(dir))) return SavesState.PlanCutShort;
            if (File.Exists(StagingMark(dir))) return SavesState.StagingCutShort;
            var (format, _) = SaveFormat.Read(dir);
            if (format > SaveFormat.Current) return SavesState.TooNew;
            if (format >= SaveFormat.Current) return ProgressFiles(dir).Count > 0 ? SavesState.Mixed : SavesState.World;
            if (ProgressFiles(dir).Count > 0) return SavesState.V01;
            return Sort(dir).Own.Count > 0 ? SavesState.V01Leftovers : SavesState.Fresh;
        }
        catch { return SavesState.Fresh; }
    }

    /// <summary>
    /// The files of 0.1 progress at the top of the folder (7.1 case 4, and the stray files of 7.5):
    /// <c>roster.json</c>, <c>automap.json</c>, <c>dungeon*.json</c>, <c>MDATA9.MDR</c>, <c>library.json</c>,
    /// <c>records.json</c>, <c>store.json</c>, <c>confinement.json</c>, <c>guildmasters.json</c>,
    /// <c>party-*.json</c>, or any <c>*.json</c> that parses with a name. Not the settings, the logs or the
    /// marker. Bare names, sorted. Only reads.
    /// </summary>
    public static List<string> ProgressFiles(string dir)
    {
        var found = new List<string>();
        try
        {
            if (!Directory.Exists(dir)) return found;
            foreach (string f in Directory.GetFiles(dir))
            {
                string name = Path.GetFileName(f);
                bool json = name.EndsWith(SaveFolder.V01.CharacterExtension, StringComparison.OrdinalIgnoreCase);
                bool progress = (SaveFolder.V01.IsWorldFileName(name) && !name.Equals(SaveFolder.FormatName, StringComparison.OrdinalIgnoreCase))
                             || (json && name.StartsWith("dungeon", StringComparison.OrdinalIgnoreCase))
                             || name.Equals(SaveFolder.V01.GuildLogName, StringComparison.OrdinalIgnoreCase)
                             || SaveFolder.V01.IsPartyFileName(name)
                             || (json && !name.Equals(SaveFolder.FormatName, StringComparison.OrdinalIgnoreCase) && HasName(f));
                if (progress) found.Add(name);
            }
        }
        catch { }
        found.Sort(StringComparer.Ordinal);
        return found;
    }

    /// <summary>A .json that parses as an object with a non-blank Name (as 0.1 tells a character's file). Only reads.</summary>
    private static bool HasName(string path)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
            return doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("Name", out var n) && n.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(n.GetString());
        }
        catch { return false; }
    }

    /// <summary>
    /// A top-level .json 0.1 takes for a character (<see cref="Roster.Saved"/>, <see cref="V01Reader"/>):
    /// one that reads with a name, or one that will not read at all (a damaged character's). One that
    /// reads without a name (another mod's file, a hand-made file) is not.
    /// </summary>
    private static bool TakenForCharacter(string path)
    {
        try
        {
            var raw = Character.ParseRaw(File.ReadAllText(path));
            return !string.IsNullOrWhiteSpace(raw.Name);
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
        catch { return true; }
    }

    /// <summary>The fixed names 0.1 writes at the top (the world's files, the guild log's, settings and logs, the bundled mods').</summary>
    private static bool OwnName(string name) =>
        SaveFolder.V01.IsWorldFileName(name) || SaveFolder.V01.IsDungeonLevelFile(name) || SaveFolder.V01.IsPartyFileName(name)
        || ModNames.ContainsKey(name)
        || name.Equals(SaveFolder.V01.GuildLogName, StringComparison.OrdinalIgnoreCase)
        || name.Equals(SaveFolder.V01.GuildLogBackupName, StringComparison.OrdinalIgnoreCase)
        || name.Equals(SaveFolder.V01.GuildLogTextName, StringComparison.OrdinalIgnoreCase)
        || name.Equals(SaveFolder.V01.SettingsName, StringComparison.OrdinalIgnoreCase)
        || name.Equals(SaveFolder.V01.JournalName, StringComparison.OrdinalIgnoreCase)
        || name.Equals(SaveFolder.V01.ModsLogName, StringComparison.OrdinalIgnoreCase)
        || IsKeptDungeon(name);

    /// <summary>dungeon.json.old, .old2 and on: the single dungeon.json a 0.1 split kept.</summary>
    private static bool IsKeptDungeon(string name)
    {
        string old = SaveFolder.V01.DungeonKeptName(1);
        return name.StartsWith(old, StringComparison.OrdinalIgnoreCase) && name[old.Length..].All(char.IsAsciiDigit);
    }

    /// <summary>A leftover of a 0.1 file: SafeFile's <c>.tmp</c>, the <c>.bad-&lt;stamp&gt;</c> the Library and the mods set aside, a <c>.good</c>. The file it is of, or null.</summary>
    private static string? LeftoverOf(string name)
    {
        if (name.EndsWith(SafeFile.TempSuffix, StringComparison.OrdinalIgnoreCase)) return name[..^SafeFile.TempSuffix.Length];
        if (name.EndsWith(".good", StringComparison.OrdinalIgnoreCase)) return name[..^".good".Length];
        int bad = name.IndexOf(".bad-", StringComparison.OrdinalIgnoreCase);
        return bad > 0 ? name[..bad] : null;
    }

    /// <summary>
    /// The folder's top level sorted (7.3): 0.1's own - its fixed files, every other <c>*.json</c> it takes
    /// for a character, their leftovers, the marker when it is not Format 2, <c>last-good/</c> and
    /// <c>damaged/</c>, and <c>BACKUP/</c> (whole when it holds only the import's
    /// <c>before-import-&lt;stamp&gt;</c> folders, else just those) - and the player's, the rest. Only reads.
    /// </summary>
    public static SortedEntries Sort(string dir)
    {
        var s = new SortedEntries();
        foreach (string d in Directory.GetDirectories(dir).Order(StringComparer.Ordinal))
        {
            string name = Path.GetFileName(d);
            if (name.Equals(SaveFolder.V01.LastGoodName, StringComparison.OrdinalIgnoreCase) || name.Equals(SaveFolder.V01.DamagedName, StringComparison.OrdinalIgnoreCase))
                s.Own.Add(name);
            else if (name.Equals(SaveFolder.V01.BackupName, StringComparison.OrdinalIgnoreCase))
            {
                var imports = Directory.GetDirectories(d).Select(Path.GetFileName).OfType<string>()
                    .Where(n => n.StartsWith(SaveFolder.BeforeImportPrefix, StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal).ToList();
                if (Directory.GetFileSystemEntries(d).Length == imports.Count) s.Own.Add(name);
                else
                {
                    foreach (string i in imports) s.Own.Add(name + "/" + i);
                    s.Players.Add(name);
                }
            }
            else if (name.Equals(SaveFolder.BackupsName, StringComparison.Ordinal) || name.Equals(StagingName, StringComparison.Ordinal) && File.Exists(StagingMark(dir)))
                s.Ours.Add(name);
            else s.Players.Add(name);
        }
        var files = Directory.GetFiles(dir).Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal).ToList();
        var characters = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string name in files)
            if (name.EndsWith(SaveFolder.V01.CharacterExtension, StringComparison.OrdinalIgnoreCase) && !OwnName(name) && TakenForCharacter(Path.Combine(dir, name)))
                characters.Add(name);
        foreach (string name in files)
        {
            if (name.Equals(SaveFolder.LockName, StringComparison.Ordinal)) { s.Ours.Add(name); continue; }
            if (name.Equals(SaveFolder.FormatName, StringComparison.OrdinalIgnoreCase))
            {
                // a 0.1 marker is 0.1's; a 0.2 one is the world's own
                if (SaveFormat.Read(dir).Format < SaveFormat.Current) s.Own.Add(name); else s.Ours.Add(name);
                continue;
            }
            string? of = LeftoverOf(name);
            bool own = OwnName(name) || characters.Contains(name)
                    || (of != null && (OwnName(of) || of.Equals(SaveFolder.FormatName, StringComparison.OrdinalIgnoreCase) || characters.Contains(of)
                                       || (of.EndsWith(SaveFolder.V01.CharacterExtension, StringComparison.OrdinalIgnoreCase) && files.Contains(of, StringComparer.OrdinalIgnoreCase) && TakenForCharacter(Path.Combine(dir, of)))));
            (own ? s.Own : s.Players).Add(name);
        }
        s.Own.Sort(StringComparer.Ordinal);
        return s;
    }

    // ------------------------------------------------------------------ the conversion in place

    /// <summary>The plan of a conversion in place: the moves, in order, and the report they finish.</summary>
    public sealed record Plan(int Format, List<Move> Moves, string? Report);

    /// <summary>One rename inside the saves folder, both paths relative to it ('/' between the parts).</summary>
    public sealed record Move(string From, string To);

    private static void Fault(ConverterOptions o, string step) => o.Fault?.Invoke(step);

    /// <summary>
    /// The player's saves folder <paramref name="dir"/>, a 0.1 one, converted where it is
    /// (docs/design/SAVES-0.2.md 7.3). The caller holds the world (world.lock) or it is nobody's; another
    /// game's lock stops it. In order:
    /// <list type="number">
    /// <item>The top level sorted (<see cref="Sort"/>) and 0.1's own entries zipped into
    /// <c>backups/before-conversion-&lt;stamp&gt;.zip</c>, an event backup of those entries checked against its manifest (<see cref="WorldBackups.TakeEntries"/>).</item>
    /// <item>The folder read with <see cref="V01Reader"/>, which changes nothing.</item>
    /// <item>The model made ready (<see cref="Prepare"/>).</item>
    /// <item>The 0.2 world written into <c>.converting/</c> (its <c>.staging</c> mark first), with the
    /// report in its <c>logs/</c>.</item>
    /// <item>Read back and compared (<see cref="Verify"/>); a difference removes the staging folder and
    /// stops, nothing at the top changed.</item>
    /// <item>No entry of the player's may have a name the world needs at the top (<c>config</c>,
    /// <c>logs</c>, <c>0.1-files</c>, ...): one that does stops it, nothing moved. Then the plan written
    /// (<c>.converting/plan.json</c>, through SafeFile): 0.1's own entries into <c>0.1-files/</c>, then
    /// the staged ones to the top, <c>saves-format.json</c> last.</item>
    /// <item>The plan carried out (<see cref="RunPlan"/>): one rename each, the marker's arrival the
    /// commit; then the plan and the staging folder removed.</item>
    /// </list>
    /// A crash before the plan leaves the top level as it was, and the next start removes the staging
    /// folder and converts again; from the plan on, the next start finishes it
    /// (<see cref="Resume"/>). Nothing is deleted but the converter's own staging folder and plan. Fills
    /// <paramref name="report"/> and answers its outcome; an injected fault (<see cref="ConverterOptions.Fault"/>)
    /// is let through, as a crash.
    /// </summary>
    public static ConversionOutcome ConvertInPlace(string dir, ConverterOptions? options, ConversionReport report)
    {
        options ??= ConverterOptions.Default;
        report.Source = dir;
        report.Destination = dir;
        report.InPlace = true;
        report.Started = options.Clock();
        report.By = options.By;
        if (WorldLock.Read(dir) is WorldLock.Holder h && WorldLock.HeldByOther(h, DateTime.UtcNow))
            return Stop(report, ConversionOutcome.WorldOpen, $"these saves are open in another OpenDejenol ({h.Describe()})");

        SortedEntries sorted;
        try { sorted = Sort(dir); }
        catch (Exception e) { return Stop(report, ConversionOutcome.SourceUnreadable, $"{dir} could not be listed: {e.Message}"); }
        if (Taken(sorted, Array.Empty<string>()) is string taken)
            return Stop(report, ConversionOutcome.NameTaken, taken);

        // 1. the backup, before anything moves
        try { report.Backup = Path.GetRelativePath(dir, WorldBackups.TakeEntries(dir, WorldBackups.Events.Conversion, sorted.Own, report.Started).Path).Replace(Path.DirectorySeparatorChar, '/'); }
        catch (Exception e) { return Stop(report, ConversionOutcome.Failed, $"the backup of the 0.1 files could not be made: {e.Message}"); }
        Fault(options, "backed up");

        // 2. the read, and 3. the model
        SaveWorld w;
        try { w = V01Reader.ReadFolder(dir); }
        catch (Exception e) { return Stop(report, ConversionOutcome.SourceUnreadable, $"{dir} could not be read: {e.Message}"); }
        // what the 0.2 game and this conversion put there themselves is nobody's oddity
        w.Notes.RemoveAll(n => sorted.Ours.Contains(n.Subject, StringComparer.Ordinal));
        if (Refused(w) is string refused) return Stop(report, ConversionOutcome.SourceUnreadable, refused);
        Fault(options, "read");
        Prepare(w, options, report);
        report.Moved.AddRange(sorted.Own);
        report.LeftInPlace.AddRange(sorted.Players);

        // 4. staged, 5. verified
        string staging = StagingDir(dir);
        try
        {
            Directory.CreateDirectory(staging);
            SafeFile.WriteAllText(StagingMark(dir), $"OpenDejenol {options.By}: a conversion of these saves from 0.1, staged here. Removed when it is done.\n");
            Write(w, staging, options, report);
            Fault(options, "staged");
            if (Verify(w, staging) is string differs)
            {
                DiscardStaging(dir);
                return Stop(report, ConversionOutcome.NotVerified, "what was written did not read back as what was read: " + differs);
            }
            Fault(options, "verified");
            report.Outcome = ConversionOutcome.Converted;
            WriteReport(staging, report, options);
        }
        catch (Exception e) when (e is not FaultException)
        {
            DiscardStaging(dir);
            return Stop(report, ConversionOutcome.Failed, $"{e.GetType().Name}: {e.Message}");
        }

        // 6. nothing of the player's in the way, then the plan
        var staged = Directory.GetFileSystemEntries(staging).Select(Path.GetFileName).OfType<string>()
            .Where(n => n != StagingMarkName && n != PlanName).ToList();
        try { sorted = Sort(dir); }
        catch (Exception e) { DiscardStaging(dir); return Stop(report, ConversionOutcome.Failed, $"{dir} could not be listed: {e.Message}"); }
        if (Taken(sorted, staged) is string inTheWay)
        {
            DiscardStaging(dir);
            report.Outcome = ConversionOutcome.None;
            return Stop(report, ConversionOutcome.NameTaken, inTheWay);
        }
        var moves = sorted.Own.Select(p => new Move(p, LegacyFilesName + "/" + p)).ToList();
        moves.AddRange(staged.Where(n => n != SaveFolder.FormatName).Order(StringComparer.Ordinal).Select(n => new Move(StagingName + "/" + n, n)));
        if (staged.Contains(SaveFolder.FormatName)) moves.Add(new Move(StagingName + "/" + SaveFolder.FormatName, SaveFolder.FormatName));
        var plan = new Plan(1, moves, report.File);
        try { SafeFile.WriteAllText(PlanFile(dir), JsonSerializer.Serialize(plan, PlanJson)); }
        catch (Exception e) when (e is not FaultException)
        {
            DiscardStaging(dir);
            return Stop(report, ConversionOutcome.Failed, $"the plan could not be written: {e.Message}");
        }
        Fault(options, "planned");

        // 7 to 9. the moves, the commit, the tidying
        RunPlan(dir, plan, options, report.Notes);
        return report.Outcome;
    }

    private static readonly JsonSerializerOptions PlanJson = new() { WriteIndented = true };

    /// <summary>What a test's fault hook throws: a crash, never caught as a failure by the converter.</summary>
    public sealed class FaultException(string step) : Exception($"fault injected at \"{step}\"");

    /// <summary>
    /// Why the conversion cannot put the 0.2 world at the top: an entry of the player's has a name it
    /// needs (case ignored, as Windows and macOS do). Null when nothing is in the way.
    /// </summary>
    private static string? Taken(SortedEntries sorted, IEnumerable<string> staged)
    {
        var needed = new HashSet<string>(TopNames.Concat(staged), StringComparer.OrdinalIgnoreCase);
        var inTheWay = sorted.Players.Where(needed.Contains).ToList();
        if (inTheWay.Count == 0) return null;
        return $"your saves folder has {(inTheWay.Count == 1 ? "an entry" : "entries")} of your own named {string.Join(", ", inTheWay.Select(n => "\"" + n + "\""))}, "
             + "which the converted saves need; rename or move " + (inTheWay.Count == 1 ? "it" : "them") + " first";
    }

    /// <summary>
    /// The plan carried out: each move made when its source is there and its destination is not, and
    /// passed over when it has been made already; the plan and the staging folder removed after. A
    /// move that cannot be made either way is noted (<paramref name="notes"/>) and left. Throws only an
    /// injected fault.
    /// </summary>
    private static void RunPlan(string dir, Plan plan, ConverterOptions o, List<string> notes)
    {
        // a path a later move brings something to: the 0.1 marker leaves saves-format.json for 0.1-files
        // before the 0.2 one arrives there, so finding both is that move made, not a clash
        var arriving = new HashSet<string>(plan.Moves.Select(m => m.To), StringComparer.OrdinalIgnoreCase);
        foreach (var m in plan.Moves)
        {
            string from = Path.Combine(dir, m.From.Replace('/', Path.DirectorySeparatorChar));
            string to = Path.Combine(dir, m.To.Replace('/', Path.DirectorySeparatorChar));
            bool fromThere = File.Exists(from) || Directory.Exists(from);
            bool toThere = File.Exists(to) || Directory.Exists(to);
            if (fromThere && !toThere)
            {
                try
                {
                    if (Path.GetDirectoryName(to) is { Length: > 0 } parent) Directory.CreateDirectory(parent);
                    if (Directory.Exists(from)) Directory.Move(from, to); else File.Move(from, to);
                }
                catch (Exception e) { notes.Add($"{m.From} could not be moved to {m.To}: {e.Message}; it is left where it is"); }
            }
            else if (fromThere && toThere && !arriving.Contains(m.From)) notes.Add($"{m.From} was not moved: {m.To} is there already; both are left as they are");
            else if (!fromThere && !toThere) notes.Add($"{m.From} was not there to be moved to {m.To}");
            Fault(o, "moved " + m.From);
        }
        Fault(o, "committed");
        try
        {
            File.Delete(PlanFile(dir));
            File.Delete(StagingMark(dir));
            Directory.Delete(StagingDir(dir));   // only when empty: anything left in it stays
        }
        catch (Exception e) { notes.Add($"{StagingName} could not be tidied away: {e.Message}"); }
        Fault(o, "cleaned");
    }

    /// <summary>
    /// A conversion cut short after its plan (7.1 case 1) finished: <see cref="RunPlan"/> on the plan
    /// as written, and a line added to its report saying so. Answers what was noted on the way, or
    /// null when there is no plan to finish. Throws on a plan that will not read (nothing is moved then).
    /// </summary>
    public static List<string>? Resume(string dir, ConverterOptions? options = null)
    {
        options ??= ConverterOptions.Default;
        string file = PlanFile(dir);
        if (!File.Exists(file)) return null;
        var plan = JsonSerializer.Deserialize<Plan>(File.ReadAllText(file)) ?? throw new InvalidDataException($"{file} holds no plan");
        if (plan.Moves == null) throw new InvalidDataException($"{file} holds no moves");
        var notes = new List<string>();
        RunPlan(dir, plan, options, notes);
        if (plan.Report != null)
        {
            string report = Path.Combine(dir, plan.Report.Replace('/', Path.DirectorySeparatorChar));
            try
            {
                if (File.Exists(report))
                    SafeFile.WriteAllText(report, SafeFile.ReadAllText(report)
                        + $"\nThe conversion was cut short and finished at the next start, {options.Clock():yyyy-MM-dd HH:mm:ss}."
                        + string.Concat(notes.Select(n => "\n  " + n)) + "\n");
            }
            catch { }
        }
        return notes;
    }

    /// <summary>
    /// A staging folder with no plan (7.1 case 2) removed: the converter's own, told by its
    /// <c>.staging</c> mark, and holding no progress. A folder of that name without the mark is not
    /// touched. Answers whether one was removed.
    /// </summary>
    public static bool DiscardStaging(string dir)
    {
        try
        {
            if (!File.Exists(StagingMark(dir)) || File.Exists(PlanFile(dir))) return false;
            Directory.Delete(StagingDir(dir), recursive: true);
            return true;
        }
        catch { return false; }
    }

    /// <summary>
    /// A folder with no 0.1 progress but 0.1's settings, logs or mods' files (7.1 case 5) tidied: the
    /// settings copied to <c>config/settings.ini</c> (when there is none there yet), and 0.1's own
    /// entries moved into <c>0.1-files/</c>, each only when nothing of that name is there already.
    /// Answers what was moved.
    /// </summary>
    public static List<string> TidyLeftovers(string dir)
    {
        var moved = new List<string>();
        var f = new SaveFolder(dir);
        string settings = Path.Combine(dir, SaveFolder.V01.SettingsName);
        if (File.Exists(settings) && !File.Exists(f.SettingsFile)) SafeFile.Copy(settings, f.SettingsFile);
        foreach (string own in Sort(dir).Own)
        {
            string from = Path.Combine(dir, own.Replace('/', Path.DirectorySeparatorChar));
            string to = Path.Combine(dir, LegacyFilesName, own.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(to) || Directory.Exists(to)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            if (Directory.Exists(from)) Directory.Move(from, to); else File.Move(from, to);
            moved.Add(own);
        }
        return moved;
    }
}
