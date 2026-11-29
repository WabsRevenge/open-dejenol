namespace Mordor.Core.Storage.Tool;

/// <summary>
/// The converters this build has, one for each direction of docs/design/SAVES-0.2.md 10.3, each the
/// game's own reader and writer for its forms with the model between them (<see cref="SaveWorld"/>):
/// <list type="bullet">
/// <item>0.1 to 0.2: step 7's <see cref="Converter"/> (into a new folder; in place with no destination);</item>
/// <item>the original to 0.2: <see cref="OriginalReader"/>, then the same converter's 0.2 writer
/// (<see cref="Converter.ConvertWorld"/>), each first line "imported from the original";</item>
/// <item>0.2 to 0.1: <see cref="V02Reader"/>, then step 11's <see cref="V01Writer"/>;</item>
/// <item>0.2 to the original: <see cref="V02Reader"/>, then step 11's <see cref="OriginalWriter"/> -
/// not yet checked against the original game itself (<see cref="OriginalUnverified"/>);</item>
/// <item>the original to 0.1: <see cref="OriginalReader"/>, then <see cref="V01Writer"/>.</item>
/// </list>
/// Each reads the source only, writes only into an empty folder, and has the output read back and
/// compared with the model before it says done. A character the target cannot hold under its name
/// needs a new one (<see cref="ConvertRequest.Renames"/>, by the source's file name - a 0.1
/// <c>Bob.json</c>, the original's <c>MDATA4.MDR record 5</c> - or for a 0.2 source by its id): until
/// every one has one, nothing is written and the outcome is <see cref="ConvertStatus.RenamesNeeded"/>.
/// </summary>
public static class BuiltInConverters
{
    /// <summary>
    /// Said with every conversion to the original's DATA: the writer is tested against the port's
    /// own reading of the original's files, but a run of the original game itself on a converted
    /// folder (under OTVDM, docs/RUNNING-THE-ORIGINAL.md) is still to be done.
    /// </summary>
    public const string OriginalUnverified =
        "Not yet verified against the original game: the original's DATA written here reads back in OpenDejenol, "
        + "but has not yet been tried in the original Mordor itself. Keep your 0.2 saves.";

    public static IReadOnlyList<IWorldConverter> All { get; } = new IWorldConverter[]
    {
        new Direction(SaveForms.V01, SaveForms.V02, V01ToV02),
        new Direction(SaveForms.Original, SaveForms.V02, OriginalToV02),
        new Direction(SaveForms.V02, SaveForms.V01, V02ToV01),
        new Direction(SaveForms.V02, SaveForms.Original, V02ToOriginal),
        new Direction(SaveForms.Original, SaveForms.V01, OriginalToV01),
    };

    private sealed class Direction(string from, string to, Func<ConvertRequest, ConvertOutcome> run) : IWorldConverter
    {
        public string From { get; } = from;
        public string To { get; } = to;
        public ConvertOutcome Convert(ConvertRequest request)
        {
            try { return run(request); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                return new ConvertOutcome { Status = ConvertStatus.SourceUnreadable, Error = $"{e.GetType().Name}: {e.Message}. Nothing was written." };
            }
        }
    }

    // ------------------------------------------------------------------ the tables a form needs

    /// <summary>MDATA1's races and guilds, which a 0.1 or original character is read against, from the game folder when they are not read yet. Null when they are there; else why not.</summary>
    private static string? NeedRaces(string? gameDir)
    {
        if (RaceData.All.Count > 0) return null;
        if (string.IsNullOrEmpty(gameDir)) return "a character's race and guilds are read from the game's MDATA1: give the game folder";
        Mdata1.LoadFrom(gameDir); RaceData.LoadFrom(gameDir); GuildData.LoadFrom(gameDir);
        return null;
    }

    /// <summary>The game's items and monsters, which the original's records are read and written against; null with why when there is no game folder.</summary>
    private static OriginalTables? Tables(ConvertRequest r, out string why)
    {
        why = "the original's records are read and written against the game's MDATA3 and MDATA5: give the game folder";
        return string.IsNullOrEmpty(r.GameDir) ? null : OriginalTables.FromGameFolder(r.GameDir);
    }

    private static ConvertOutcome Unreadable(string why) => new() { Status = ConvertStatus.SourceUnreadable, Error = why + ". Nothing was written." };

    // ------------------------------------------------------------------ into 0.2

    private static ConverterOptions Options(ConvertRequest r) => new()
    {
        By = r.By,
        Renames = r.Renames,
        StopForRenames = true,
    };

    private static ConvertOutcome V01ToV02(ConvertRequest r)
    {
        if (NeedRaces(r.GameDir) is string noRaces) return Unreadable(noRaces);
        var report = new ConversionReport();
        // in place, as the title converts: a character not converted cleanly stays its 0.1 file in characters/ (7.4)
        var outcome = r.Destination == null
            ? Converter.ConvertInPlace(r.Source, new ConverterOptions { By = r.By, Renames = r.Renames }, report)
            : Converter.Convert(r.Source, r.Destination, Options(r), report);
        return FromReport(outcome, report);
    }

    private static ConvertOutcome OriginalToV02(ConvertRequest r)
    {
        if (r.Destination == null) return Unreadable("the original's saves are converted into a new folder, never in place");
        if (NeedRaces(r.GameDir) is string noRaces) return Unreadable(noRaces);
        if (Tables(r, out var noTables) is not OriginalTables t) return Unreadable(noTables);
        var w = OriginalReader.Read(r.Source, t);
        var report = new ConversionReport { Source = r.Source };
        return FromReport(Converter.ConvertWorld(w, r.Destination, Options(r), report, SaveForms.Original, SaveCause.ImportedFromOriginal), report);
    }

    /// <summary>A conversion into 0.2 as the tool and odj-save say it.</summary>
    private static ConvertOutcome FromReport(ConversionOutcome outcome, ConversionReport report)
    {
        var lines = report.ToText().Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList();
        return outcome switch
        {
            ConversionOutcome.Converted => new ConvertOutcome { Status = ConvertStatus.Done, Report = lines },
            ConversionOutcome.RenamesNeeded => new ConvertOutcome
            {
                Status = ConvertStatus.RenamesNeeded,
                Renames = report.NeedRename.Select(c => new NeededRename(c.FileName, c.Name, string.Join("; ", c.Reasons))).ToList(),
                Report = lines,
                Error = report.Problem,
            },
            ConversionOutcome.NotVerified => new ConvertOutcome { Status = ConvertStatus.OutputDidNotVerify, Report = lines, Error = report.Problem },
            _ => new ConvertOutcome { Status = ConvertStatus.SourceUnreadable, Report = lines, Error = report.Problem },
        };
    }

    // ------------------------------------------------------------------ out of 0.2, and the original to 0.1

    private static ConvertOutcome V02ToV01(ConvertRequest r)
    {
        if (r.Destination == null) return Unreadable("a conversion out of 0.2 writes into a new folder");
        if (NeedRaces(r.GameDir) is string noRaces) return Unreadable(noRaces);
        var w = V02Reader.Read(r.Source);
        w.RosterIds ??= new List<string?>();
        return FromResult(V01Writer.Write(w, r.Destination, WriterOptions(r, w)), w, null);
    }

    private static ConvertOutcome V02ToOriginal(ConvertRequest r)
    {
        if (r.Destination == null) return Unreadable("a conversion out of 0.2 writes into a new folder");
        if (NeedRaces(r.GameDir) is string noRaces) return Unreadable(noRaces);
        if (Tables(r, out var noTables) is not OriginalTables t) return Unreadable(noTables);
        var w = V02Reader.Read(r.Source);
        w.RosterIds ??= new List<string?>();
        return FromResult(OriginalWriter.Write(w, r.Destination, t, WriterOptions(r, w)), w, OriginalUnverified);
    }

    private static ConvertOutcome OriginalToV01(ConvertRequest r)
    {
        if (r.Destination == null) return Unreadable("the original's saves are converted into a new folder, never in place");
        if (NeedRaces(r.GameDir) is string noRaces) return Unreadable(noRaces);
        if (Tables(r, out var noTables) is not OriginalTables t) return Unreadable(noTables);
        var w = OriginalReader.Read(r.Source, t);
        w.AssignIds();
        return FromResult(V01Writer.Write(w, r.Destination, WriterOptions(r, w)), w, null);
    }

    /// <summary>The renames asked for, by id as step 11's writers take them: a key that is a character's source file name stands for its id.</summary>
    private static ConversionOptions WriterOptions(ConvertRequest r, SaveWorld w)
    {
        var o = new ConversionOptions();
        foreach (var (key, name) in r.Renames)
            o.Renames[w.Characters.FirstOrDefault(c => c.Id != null && c.FileName == key)?.Id ?? key] = name;
        return o;
    }

    /// <summary>A step 11 writer's result as the tool and odj-save say it; renames keyed as they were asked for (the id for a 0.2 source, else the source's file name).</summary>
    private static ConvertOutcome FromResult(ConversionResult result, SaveWorld w, string? warning)
    {
        var lines = result.Report();
        if (warning != null) lines.Insert(0, "WARNING: " + warning);
        string Key(string id) =>
            w.Characters.FirstOrDefault(c => c.Id == id) is { } c && !c.FileName.StartsWith(SaveFolder.CharactersName + "/", StringComparison.Ordinal) ? c.FileName : id;
        return result.Status switch
        {
            ConversionStatus.Done => new ConvertOutcome { Status = ConvertStatus.Done, Report = lines },
            ConversionStatus.RenamesNeeded => new ConvertOutcome
            {
                Status = ConvertStatus.RenamesNeeded,
                Renames = result.Renames.Select(n => new NeededRename(Key(n.Id), n.Name, n.Reason)).ToList(),
                Report = lines,
            },
            _ => new ConvertOutcome { Status = ConvertStatus.OutputDidNotVerify, Report = lines, Error = string.Join("; ", result.Mismatches) },
        };
    }
}
