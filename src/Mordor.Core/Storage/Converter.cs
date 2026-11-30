using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Mordor.Core.Storage.Binary;
using Mordor.Core.Storage.Log;

namespace Mordor.Core.Storage;

/// <summary>
/// The converter from 0.1 saves to the 0.2 world (docs/design/SAVES-0.2.md 7, 10.3), one code for the
/// game's first start and for the game editor and its CLI:
/// <list type="bullet">
/// <item><see cref="Convert"/>: a 0.1 folder or zip into an empty folder, never over anything. The
/// source is only read.</item>
/// <item><see cref="ConvertInPlace"/>: the player's own saves folder, the 0.2 world taking its top
/// level and the files 0.1 wrote moving, unchanged, into <c>0.1-files/</c>, after a checked backup,
/// through a staging folder and a written plan that the next start finishes after a crash
/// (<see cref="Survey"/>, <see cref="Resume"/>).</item>
/// </list>
/// Both read the source with <see cref="V01Reader"/> (no side effects), give every character an id and
/// resolve the world's references (<see cref="SaveWorld.AssignIds"/>), hold to the name rules
/// (<see cref="Prepare"/>, 7.4), write the 0.2 files, read them back with <see cref="V02Reader"/> and
/// compare them with what was read, field by field, before anything is kept or moved. What happened is
/// a <see cref="ConversionReport"/>, written to <c>logs/conversion-&lt;stamp&gt;.txt</c>.
///
/// The game's tables (MDATA1) must be loaded first, as for play: a character whose race or guild is
/// not in them does not read, and is not converted.
/// </summary>
public static partial class Converter
{
    /// <summary>The cause of a converted character's first log record (the approved vocabulary, 4.5).</summary>
    public const string Cause = SaveCause.ConvertedFrom01;

    /// <summary>The folder at the top of a converted saves folder that keeps what 0.1 wrote, unchanged (<see cref="SaveFolder.LegacyFilesName"/>).</summary>
    public const string LegacyFilesName = SaveFolder.LegacyFilesName;

    /// <summary>The marker's <c>ConvertedFrom.Kind</c>.</summary>
    public const string FromKind = "0.1";

    /// <summary>The conversion's report, in <c>logs/</c>: <c>conversion-yyyyMMdd-HHmmss.txt</c>.</summary>
    public const string ReportPrefix = "conversion-";

    /// <summary>The bundled mods whose 0.1 files a character may have shared, by file name, as the player knows them.</summary>
    private static readonly Dictionary<string, string> ModNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["cartographer.json"] = "Cartographer", ["dpsmeter.json"] = "DPS Meter", ["kaizen.json"] = "Kaizen", ["icloudsaves.json"] = "iCloud Saves",
    };

    internal static string Stamp(DateTime t) => t.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);

    // ------------------------------------------------------------------ into an empty folder

    /// <summary>
    /// A 0.1 saves folder, or a zip of one (<paramref name="source"/>), converted into
    /// <paramref name="destination"/>, which must not be there or be empty: the world's files
    /// (<c>saves-format.json</c>, <c>characters/</c>, <c>world/</c>, an empty <c>mods/</c>), the 0.1
    /// <c>settings.ini</c> copied to <c>config/</c>, and the report in <c>logs/</c>. Read back and compared
    /// before it is done; one that does not compare is removed again. The source is only read. Fills
    /// <paramref name="report"/> and answers its outcome. Never throws.
    /// </summary>
    public static ConversionOutcome Convert(string source, string destination, ConverterOptions? options, ConversionReport report)
    {
        options ??= ConverterOptions.Default;
        report.Source = source;
        report.Destination = destination;
        report.Started = options.Clock();
        report.By = options.By;
        try
        {
            if (File.Exists(destination) || (Directory.Exists(destination) && Directory.EnumerateFileSystemEntries(destination).Any()))
                return Stop(report, ConversionOutcome.DestinationNotEmpty, $"{destination} is not empty; a conversion only writes into an empty folder");
            SaveWorld w;
            try { w = V01Reader.Read(source); }
            catch (Exception e) { return Stop(report, ConversionOutcome.SourceUnreadable, $"{source} could not be read: {e.Message}"); }
            if (Refused(w) is string why) return Stop(report, ConversionOutcome.SourceUnreadable, why);
            return ConvertWorld(w, destination, options, report, FromKind, Cause);
        }
        catch (Exception e)
        {
            return Stop(report, ConversionOutcome.Failed, $"{e.GetType().Name}: {e.Message}");
        }
    }

    /// <summary>
    /// A world already read - 0.1's by <see cref="Convert"/>, the original's by <c>OriginalReader</c> -
    /// written as a 0.2 world into <paramref name="destination"/> (not there, or empty) as
    /// <see cref="Convert"/> writes one: made ready (<see cref="Prepare"/>: ids, references, names, the
    /// renames asked for), each character a one-line log with <paramref name="cause"/> and its source
    /// file as detail, the marker saying it came from <paramref name="fromKind"/>; read back and
    /// compared, and removed again when it does not compare. Never throws.
    /// </summary>
    public static ConversionOutcome ConvertWorld(SaveWorld w, string destination, ConverterOptions? options, ConversionReport report,
                                                 string fromKind, string cause)
    {
        options ??= ConverterOptions.Default;
        if (report.Source == "") report.Source = w.Source;
        report.Destination = destination;
        if (report.Started == default) report.Started = options.Clock();
        report.FromKind = fromKind;
        report.By = options.By;
        try
        {
            if (File.Exists(destination) || (Directory.Exists(destination) && Directory.EnumerateFileSystemEntries(destination).Any()))
                return Stop(report, ConversionOutcome.DestinationNotEmpty, $"{destination} is not empty; a conversion only writes into an empty folder");
            Prepare(w, options, report);
            if (options.StopForRenames && report.NeedRename.Any())
                return Stop(report, ConversionOutcome.RenamesNeeded,
                    $"{report.NeedRename.Count()} character(s) need a new name for the converted copy: "
                    + string.Join("; ", report.NeedRename.Select(c => $"{c.FileName} {ConversionReport.Quote(c.Name)} {string.Join(", ", c.Reasons)}")));

            bool made = !Directory.Exists(destination);
            Directory.CreateDirectory(destination);
            try
            {
                Write(w, destination, options, report, fromKind, cause);
                if (Verify(w, destination) is string differs)
                {
                    Unwrite(destination, made);
                    return Stop(report, ConversionOutcome.NotVerified, "what was written did not read back as what was read: " + differs);
                }
                report.Outcome = ConversionOutcome.Converted;
                WriteReport(destination, report, options);
                return report.Outcome;
            }
            catch
            {
                Unwrite(destination, made);
                throw;
            }
        }
        catch (Exception e)
        {
            return Stop(report, ConversionOutcome.Failed, $"{e.GetType().Name}: {e.Message}");
        }
    }

    private static ConversionOutcome Stop(ConversionReport r, ConversionOutcome outcome, string problem)
    {
        r.Outcome = outcome;
        r.Problem = problem;
        return outcome;
    }

    /// <summary>Why a read source is not one to convert from 0.1: a newer layout's marker. Null when it is.</summary>
    private static string? Refused(SaveWorld w) =>
        w.Format > SaveFolder.V01.Format
            ? $"{w.Source} is not a 0.1 saves folder: its saves-format.json says layout {w.Format}{(w.WrittenBy != "" ? $", written by {w.WrittenBy}" : "")}"
            : null;

    /// <summary>The entries a failed conversion into <paramref name="dir"/> made, removed again: only the world's own names, and the folder if this made it.</summary>
    private static void Unwrite(string dir, bool made)
    {
        try
        {
            foreach (string name in new[] { SaveFolder.CharactersName, SaveFolder.WorldName, SaveFolder.ModsName, SaveFolder.ConfigName, SaveFolder.LogsName })
            {
                string d = Path.Combine(dir, name);
                if (Directory.Exists(d)) Directory.Delete(d, recursive: true);
            }
            string marker = Path.Combine(dir, SaveFolder.FormatName);
            if (File.Exists(marker)) File.Delete(marker);
            if (made && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
        }
        catch { }
    }

    // ------------------------------------------------------------------ the model made ready

    /// <summary>
    /// The read world made ready to write (docs/design/SAVES-0.2.md 7.3 step 3, 7.4), and every
    /// character's fate put in <paramref name="report"/>:
    /// <list type="bullet">
    /// <item>A world or bundled mod's file that holds no character, but whose <c>last-good/</c> copy
    /// does, has its character back from that copy (the mod wrote over the character's file).</item>
    /// <item>Ids given and references resolved (<see cref="SaveWorld.AssignIds"/>).</item>
    /// <item>Each name cleaned by the name rules (<see cref="NameRules.Clean"/>): one they keep is stored
    /// cleaned; one they refuse is kept as it was and the character <b>needs a rename</b>, with the
    /// reason. Two names the same ignoring case (<see cref="NameRules.Key"/>) both need one.</item>
    /// <item>A character that needs a rename, or whose 0.1 file had a world or mod file's name
    /// (<see cref="SharedWarning"/>), is <b>not converted but kept</b> (the owner's call, 2026-11-29): its
    /// 0.1 file goes into <c>characters/</c> as it is (<see cref="SavedCharacter.KeptAs"/>), for the Save
    /// Tool's Upgrade; it has no id, and the world's references to it are dropped (its roster slot left
    /// blank, its parties, a body carried; a guildmaster it was stays a name only), each said in a note.</item>
    /// <item>A file that did not read as a character is <b>not converted</b>, with the reason.</item>
    /// </list>
    /// Nothing is read or written here.
    /// </summary>
    public static void Prepare(SaveWorld w, ConverterOptions? options, ConversionReport report)
    {
        options ??= ConverterOptions.Default;
        report.FromVersion = w.WrittenBy;
        // a mod or world file a mod wrote its own data over: the character's last good copy, if 0.1 kept one
        foreach (var good in w.LastGood.Where(g => g.Status == CharacterStatus.Ok))
        {
            string name = good.FileName[(good.FileName.LastIndexOf('/') + 1)..];
            if (!SharesWorldOrModName(name) || !w.Entries.ContainsKey(name) || w.CharacterIn(name) != null) continue;
            if (w.Characters.Any(c => c.Status == CharacterStatus.Ok && string.Equals(c.Name, good.Name, StringComparison.Ordinal))) continue;
            w.Characters.Add(good);
            w.Notes.Add(new SaveNote(SaveNoteKind.CharacterInModFile, name,
                $"holds its own data, not the character \"{good.Name}\" who shared it: the character is converted from its last good copy, {good.FileName}"));
        }
        w.AssignIds(options.Ids);
        Rename(w, options.Renames, report);

        var reasons = new Dictionary<SavedCharacter, List<string>>();
        foreach (var c in w.Characters)
        {
            if (c.Status != CharacterStatus.Ok || c.Character == null)
            {
                report.NotConverted.Add((c.FileName, c.Reason ?? "did not read as a character"));
                continue;
            }
            var why = reasons[c] = new List<string>();
            var ch = c.Character;
            var (clean, problem) = NameRules.Clean(ch.Name);
            if (problem == NameProblem.None)
            {
                if (clean != ch.Name)
                {
                    w.Notes.Add(new SaveNote(SaveNoteKind.FileNameNotTheRule, c.FileName,
                        $"the name {ConversionReport.Quote(ch.Name)} is stored as the name rules store it: {ConversionReport.Quote(clean)}"));
                    RenameHeld(w, ch.Id, clean);
                    ch.Name = clean;
                }
            }
            else why.Add(RenameReason(problem));
        }
        // two names the same ignoring case: every one of them needs a new name
        foreach (var same in reasons.Keys.GroupBy(c => NameRules.Key(c.Character!.Name), StringComparer.Ordinal).Where(g => g.Count() > 1))
        {
            string all = string.Join(", ", same.Select(c => ConversionReport.Quote(c.Character!.Name)));
            foreach (var c in same) reasons[c].Add($"has the same name as another character, ignoring case ({all})");
        }
        var kept = new HashSet<string>(StringComparer.Ordinal);
        var keptNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in w.Characters.Where(reasons.ContainsKey))
        {
            var why = reasons[c];
            string? shared = SharedReason(c.FileName);
            var status = why.Count > 0 ? ConvertedStatus.NeedsRename : shared != null ? ConvertedStatus.SharedFile : ConvertedStatus.Ok;
            if (shared != null) why.Add(shared);
            string id = c.Id!;
            if (status != ConvertedStatus.Ok)
            {
                c.KeptAs = KeptName(c.FileName, keptNames);
                kept.Add(id);
                c.Id = null;
                c.Character!.Id = null;
                w.Notes.Add(new SaveNote(SaveNoteKind.KeptAsV01, c.FileName, $"kept as the 0.1 file {SaveFolder.CharactersName}/{c.KeptAs}, for the game editor's Upgrade"));
            }
            report.Characters.Add(new ConvertedCharacter(c.KeptAs == null ? id : "", c.Character!.Name, c.FileName, status, why) { KeptAs = c.KeptAs });
        }
        DropReferences(w, kept);
        foreach (var n in w.Notes) report.Notes.Add(n.ToString());
    }

    /// <summary>The name a kept 0.1 file has in <c>characters/</c>: its own, or with "-2" and on before ".json" when another kept file has it ignoring case (a zip can hold Bob.json and bob.json).</summary>
    private static string KeptName(string fileName, HashSet<string> taken)
    {
        string name = fileName[(fileName.LastIndexOf('/') + 1)..];
        string stem = Path.GetFileNameWithoutExtension(name), ext = Path.GetExtension(name);
        for (int n = 2; !taken.Add(name); n++) name = $"{stem}-{n}{ext}";
        return name;
    }

    /// <summary>
    /// The world's references to the characters kept as 0.1 files, which have no id: a roster slot
    /// left blank, a party they lead dropped and they out of the others, a body carried put down, a
    /// guildmaster kept as a name only. Each said in a note.
    /// </summary>
    private static void DropReferences(SaveWorld w, HashSet<string> kept)
    {
        if (kept.Count == 0) return;
        void Note(string subject, string text) => w.Notes.Add(new SaveNote(SaveNoteKind.UnresolvedName, subject, text));
        if (w.RosterIds != null)
            for (int i = 0; i < w.RosterIds.Count; i++)
                if (w.RosterIds[i] is string id && kept.Contains(id)) { w.RosterIds[i] = null; Note($"roster slot {i + 1}", "its character is kept as a 0.1 file: a blank slot"); }
        if (w.PartiesById != null)
            foreach (string leader in w.PartiesById.Keys.ToList())
            {
                if (kept.Contains(leader)) { w.PartiesById.Remove(leader); Note("parties", "a party whose leader is kept as a 0.1 file: dropped"); continue; }
                int before = w.PartiesById[leader].Count;
                w.PartiesById[leader].RemoveAll(kept.Contains);
                if (w.PartiesById[leader].Count < before) Note("parties", "a member kept as a 0.1 file: dropped from the party");
            }
        foreach (var c in Converted(w))
            if (c.Character!.CarryingCharacterId is string carried && kept.Contains(carried))
            {
                c.Character.CarryingCharacter = "";
                Note(c.FileName, "the body carried is kept as a 0.1 file: put down");
            }
        if (w.Guildmasters != null)
            foreach (var (g, h) in w.Guildmasters.Held.OrderBy(kv => kv.Key))
                if (h?.Id is string id && kept.Contains(id)) { h.Id = null; Note($"{SaveFolder.V01.GuildmastersName} guild {g}", "its master is kept as a 0.1 file: kept as a name only"); }
    }

    /// <summary>The 0.1 file's name was a world file's or a bundled mod's, so another file of the game wrote over it too.</summary>
    private static bool SharesWorldOrModName(string fileName) =>
        ModNames.ContainsKey(fileName) || SaveFolder.V01.IsWorldFileName(fileName) || SaveFolder.V01.IsDungeonLevelFile(fileName);

    /// <summary>Why a character from this 0.1 file (a top-level one, or a <c>last-good/</c> copy) is not converted cleanly because its file was a world or mod file's too, or null (7.4).</summary>
    private static string? SharedReason(string path)
    {
        string name = path[(path.LastIndexOf('/') + 1)..];
        bool fromLastGood = path.Contains('/');
        if (ModNames.TryGetValue(name, out string? mod))
            return fromLastGood
                ? $"its file was shared with the {mod} mod's file, which the mod wrote over; this is its last good copy, which may be older than its last play"
                : $"its file was shared with the {mod} mod's file; its progress may have been overwritten";
        if (SaveFolder.V01.IsWorldFileName(name) || SaveFolder.V01.IsDungeonLevelFile(name))
            return fromLastGood
                ? $"its file was shared with the world's {name}, which the game wrote over; this is its last good copy, which may be older than its last play"
                : $"its file was shared with the world's {name}; its progress may have been overwritten";
        return null;
    }

    /// <summary>
    /// What the game editor's Upgrade says of a 0.1 file in <c>characters/</c> named <paramref name="fileName"/>
    /// (<c>kaizen.json</c>): "its file was shared with the Kaizen mod's file; its progress may have been
    /// overwritten", and the like for a world file's name; null for any other name.
    /// </summary>
    public static string? SharedWarning(string fileName) => SharedReason(Path.GetFileName(fileName));

    /// <summary>What the report and the game editor say of a name the rules refuse (7.4).</summary>
    public static string RenameReason(NameProblem problem) => problem switch
    {
        NameProblem.TooLong => $"is longer than {NameRules.MaxLength} characters",
        NameProblem.TooManyBytes => "is too long to be saved",
        NameProblem.Empty => "has no name",
        NameProblem.NoVisible => "has no letter, number or symbol",
        _ => "has a character names may not have",
    };

    /// <summary>
    /// The new names asked for (<see cref="ConverterOptions.Renames"/>, by the source's file name or the
    /// id) given in the model: the character's name, the guildmasters it holds by id, and the exact
    /// matches of the old name in the Hall of Records and the Library's finders (history kept as name
    /// text, 3.2). Each is said in the report's notes. The names are checked after, as every name is.
    /// </summary>
    private static void Rename(SaveWorld w, IReadOnlyDictionary<string, string> renames, ConversionReport report)
    {
        if (renames.Count == 0) return;
        foreach (var c in w.Characters.Where(c => c.Status == CharacterStatus.Ok && c.Character != null))
        {
            if (!renames.TryGetValue(c.FileName, out var to) && (c.Id == null || !renames.TryGetValue(c.Id, out to))) continue;
            string old = c.Character!.Name;
            if (to == old) continue;
            c.Character.Name = to;
            RenameHeld(w, c.Id, to);
            int records = 0, finders = 0;
            if (w.Records != null)
                foreach (var r in w.Records.Records.Values)
                    if (r != null && string.Equals(r.Holder, old, StringComparison.Ordinal)) { r.Holder = to; records++; }
            if (w.Library != null)
                foreach (var e in w.Library.Entries.Values)
                    if (e != null && string.Equals(e.Name, old, StringComparison.Ordinal)) { e.Name = to; finders++; }
            report.Notes.Add($"{c.FileName}: renamed {ConversionReport.Quote(old)} to {ConversionReport.Quote(to)} in the converted copy"
                             + (records + finders > 0 ? $" ({records} Hall of Records holder(s) and {finders} Library finder(s) with it)" : ""));
        }
    }

    /// <summary>A guildmaster who is this character shows the name it is stored under.</summary>
    private static void RenameHeld(SaveWorld w, string? id, string name)
    {
        if (id == null || w.Guildmasters == null) return;
        foreach (var h in w.Guildmasters.Held.Values)
            if (h != null && h.Id == id) h.Name = name;
    }

    // ------------------------------------------------------------------ writing

    /// <summary>
    /// The character as its log holds it: its stored fields as the game serialises them, without the
    /// id and format, which the log's first line carries (docs/CHARACTER_LOG.md). The same as the
    /// game's own log writer makes it: <see cref="CharacterFiles.ToLogNode"/> itself.
    /// </summary>
    public static JsonObject LogNode(Character c) => CharacterFiles.ToLogNode(c);

    /// <summary>
    /// The prepared world written into <paramref name="dir"/> as 0.2 files: every converted character's
    /// one-line log (cause <see cref="Cause"/>, detail its 0.1 file), the world's binary files, an empty
    /// <c>mods/</c>, the 0.1 settings.ini as <c>config/settings.ini</c>, and <c>saves-format.json</c> last.
    /// The world files written are listed in <paramref name="report"/>.
    /// </summary>
    internal static void Write(SaveWorld w, string dir, ConverterOptions o, ConversionReport report, string fromKind = FromKind, string cause = Cause)
    {
        var f = new SaveFolder(dir);
        var logOptions = new CharacterLogOptions { Clock = () => o.Clock().ToUniversalTime(), By = o.By == "" ? null : o.By };
        Directory.CreateDirectory(f.CharactersDir);
        foreach (var c in Converted(w))
            CharacterLog.Create(Path.Combine(f.CharactersDir, c.Id + CharacterLog.Extension), c.Id!, LogNode(c.Character!), cause, c.FileName, logOptions);
        // the characters not converted cleanly: their 0.1 files as they are, for the game editor's Upgrade
        foreach (var c in w.Characters.Where(c => c.KeptAs != null))
            SafeFile.WriteAllBytes(Path.Combine(f.CharactersDir, c.KeptAs!), w.Entries[c.FileName]);

        Directory.CreateDirectory(f.WorldDir);
        void Put(string path, byte[] bytes) => SafeFile.WriteAllBytes(path, bytes);
        Put(f.RosterFile, RosterCodec.Encode(w.RosterIds ?? new List<string?>()));
        Put(f.PartiesFile, PartiesCodec.Encode(w.PartiesById ?? new SortedDictionary<string, List<string>>()));
        if (w.Dungeon is DungeonState d)
        {
            Put(f.WorldStateFile, WorldCodec.Encode(d.DeepestReached));
            foreach (int level in DungeonLevels(d)) Put(f.DungeonLevelFile(level), DungeonLevelCodec.Encode(d, level));
        }
        // the automap's own save, which gives each level its size; a map read from 0.1 writes every level
        if (w.Automap is SharedMap map) map.Save(dir);
        if (w.Library != null) Put(f.LibraryFile, LibraryCodec.Encode(w.Library));
        if (w.Records != null) Put(f.RecordsFile, RecordsCodec.Encode(w.Records));
        if (w.Store != null) Put(f.StoreFile, StoreCodec.Encode(w.Store));
        if (w.Confinement != null) Put(f.ConfinementFile, ConfinementCodec.Encode(w.Confinement));
        if (w.Guildmasters != null) Put(f.GuildmastersFile, GuildmastersCodec.Encode(w.Guildmasters));
        if (w.GuildLog != null) Put(f.GuildLogFile, GuildLogCodec.Encode(w.GuildLog));
        foreach (string file in Directory.GetFiles(f.WorldDir, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
            report.WorldFiles.Add(Path.GetRelativePath(dir, file).Replace('\\', '/'));

        // the mods' folders begin empty: each bundled mod brings its own 0.1 file over itself (9.2)
        Directory.CreateDirectory(f.ModsDir);
        if (w.Entries.TryGetValue(SaveFolder.V01.SettingsName, out var settings)) Put(f.SettingsFile, settings);
        Put(f.FormatFile, Marker(o.By, w.WrittenBy, o.Clock(), fromKind));
    }

    /// <summary>The characters a conversion writes: every one that read and has an id, in the source's order.</summary>
    internal static IEnumerable<SavedCharacter> Converted(SaveWorld w) =>
        w.Characters.Where(c => c.Status == CharacterStatus.Ok && c.Character != null && c.Id != null);

    /// <summary>The levels a dungeon holds anything for: its tallies' and its rooms' (in the game's own key form).</summary>
    internal static SortedSet<int> DungeonLevels(DungeonState d)
    {
        var levels = new SortedSet<int>(d.Tally.Keys);
        foreach (var (k, room) in d.Rooms)
            if (room != null && Keys.Pair(k, out int level, out _)) levels.Add(level);
        return levels;
    }

    /// <summary>The 0.2 marker of a converted world (docs/design/SAVES-0.2.md 3.3).</summary>
    internal static byte[] Marker(string by, string fromVersion, DateTime now, string fromKind = FromKind)
    {
        var marker = new JsonObject
        {
            ["Format"] = SaveFormat.Current,
            ["WrittenBy"] = by,
            ["ConvertedFrom"] = new JsonObject
            {
                ["Kind"] = fromKind,
                ["WrittenBy"] = fromVersion,
                ["At"] = now.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
            },
        };
        return System.Text.Encoding.UTF8.GetBytes(marker.ToJsonString());
    }

    /// <summary>The report written to <c>logs/conversion-&lt;stamp&gt;.txt</c> of <paramref name="dir"/> (a second one the same second gets "-2").</summary>
    internal static void WriteReport(string dir, ConversionReport report, ConverterOptions o)
    {
        string logs = new SaveFolder(dir).LogsDir;
        string name = ReportPrefix + Stamp(report.Started);
        string path = Path.Combine(logs, name + ".txt");
        for (int n = 2; File.Exists(path); n++) path = Path.Combine(logs, $"{name}-{n}.txt");
        report.File = SaveFolder.LogsName + "/" + Path.GetFileName(path);
        SafeFile.WriteAllText(path, report.ToText());
    }
}
