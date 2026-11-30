using System;
using System.Linq;
using System.Threading.Tasks;
using Mordor.Core;
using Mordor.Core.Storage;

namespace Mordor.App;

/// <summary>
/// The title's part in bringing 0.1 saves into 0.2 (docs/design/SAVES-0.2.md 7): before anything is
/// read for play, a conversion cut short is finished or its staging removed, a 0.1 folder is converted
/// without asking - there is nothing for the player to decide, and 0.2 cannot play 0.1 files - and then
/// told so in one box, and a folder with only 0.1's settings and logs has them tidied into
/// <c>0.1-files/</c>. A 0.2 world with 0.1 progress files beside it is played by neither: the box says
/// so and the game closes, nothing changed. Characters the conversion could not convert cleanly stay
/// 0.1 files in <c>characters/</c>; while <c>characters/</c> holds one, a name clash or a corrupted
/// file, one box names them and the game closes (<see cref="CharactersPlayable"/>). The conversion
/// itself is Mordor.Core's (<see cref="Converter"/>). All of it a port necessity.
/// </summary>
public partial class TitleWindow
{
    /// <summary>
    /// The characters the game does not start with (Storage.CharacterFiles.StartProblems, the owner's
    /// call 2026-11-29): a 0.1 character's file, a name clash, a corrupted file in <c>characters/</c>.
    /// With any, one box names them and offers to open the game editor (<see cref="GameEditorLaunch"/>),
    /// so nobody is locked out, and the game closes either way, writing nothing (the app's start refused the folder, App.RefusesSaves; a lock a conversion took is let
    /// go). True when there are none.
    /// </summary>
    /// <summary>The start box's button that opens the game editor.</summary>
    public const string OpenEditorButton = "Open game editor";

    private async Task<bool> CharactersPlayable()
    {
        var problems = CharacterFiles.StartProblems(SavesDir);
        if (CharacterFiles.StartProblemsText(problems) is not string text) return true;
        WorldLock.ReleaseForGame();
        SafeFile.RefuseWritesUnder(SavesDir);
        CrashLog.Note($"the saves folder {SavesDir} has characters the game does not start with ({string.Join(", ", problems.Select(p => p.File + " " + p.StatusText))}): the game closes");
        // the world is let go already: an editor started now finds it free once this process ends
        if (OriginalBox.CanOwn(this) && await OriginalBox.Ask(this, "Saves", text, OpenEditorButton, "Close"))
            await GameEditorLaunch.Start(this, SavesDir);
        Quit();
        return false;
    }

    /// <summary>The box after a conversion: the saves upgraded, where the 0.1 files are, and what of the player's was left alone.</summary>
    public static string ConvertedText(ConversionReport r)
    {
        string text = "Your save files have been upgraded from the OpenDejenol 0.1 format to the 0.2 format."
                    + $"\n\nYour 0.1 files are kept, unchanged, in the saves folder's {Converter.LegacyFilesName} folder.";
        if (r.NotConverted.Count > 0)
            text += $"\n\nNot upgraded, because they could not be read: {string.Join(", ", r.NotConverted.Select(n => n.File))}. They are kept in {Converter.LegacyFilesName}.";
        if (r.LeftInPlace.Count > 0)
            text += $"\n\nLeft where they were, as they are not files 0.1 wrote: {string.Join(", ", r.LeftInPlace)}.";
        return text;
    }

    /// <summary>The box when a conversion stops: why, and that the 0.1 files have not moved.</summary>
    public static string NotConvertedText(ConversionReport r) =>
        $"Your save files could not be upgraded from the OpenDejenol 0.1 format to the 0.2 format: {r.Problem}.\n\nYour 0.1 files have not been moved or changed. "
        + "OpenDejenol will close now; the upgrade will be tried again at the next start.";

    /// <summary>The line when a conversion cut short is finished at the start (7.1 case 1).</summary>
    public const string ResumedText =
        "The upgrade of your save files from the OpenDejenol 0.1 format to the 0.2 format was cut short last time. It has been finished now.";

    /// <summary>The report of the last conversion made here, for the checks.</summary>
    internal static ConversionReport? LastConversion { get; private set; }

    /// <summary>
    /// What the saves folder needs before the menu (7.1). True to go on to the menu; false when the game
    /// is closing. <paramref name="tablesRead"/>: the game's tables are loaded (without them no character
    /// reads, so nothing is converted - the start goes on to the "Error reading" box and closes, the
    /// folder still refused).
    /// </summary>
    private async Task<bool> OpenSaves(bool tablesRead)
    {
        string dir = SavesDir;
        var state = Converter.Survey(dir);
        if (state == SavesState.StagingCutShort)
        {
            // the converter's own staging, holding no progress: removed, and the start goes on (7.1 case 2)
            SafeFile.AllowWritesUnder(dir);
            if (Converter.DiscardStaging(dir)) CrashLog.Note($"a conversion of {dir} cut short before it moved anything: its staging folder was removed");
            SafeFile.RefuseWritesUnder(dir);
            state = Converter.Survey(dir);
        }
        switch (state)
        {
            case SavesState.PlanCutShort:
                return await FinishConversion(dir);
            case SavesState.V01:
                if (!tablesRead) return true;
                return await ConvertSaves(dir);
            case SavesState.Mixed:
                // 0.1 progress files beside a 0.2 world (7.5): neither is played; nothing is changed
                var stray = Converter.ProgressFiles(dir);
                CrashLog.Note($"the saves folder {dir} has 0.1 files beside its 0.2 saves ({string.Join(", ", stray)}): the game closes, nothing changed");
                await OriginalBox.Tell(this, "Saves", Converter.MixedText(dir, stray));
                Quit();
                return false;
            case SavesState.V01Leftovers:
                SafeFile.AllowWritesUnder(dir);
                try
                {
                    var moved = Converter.TidyLeftovers(dir);
                    if (moved.Count > 0) CrashLog.Note($"0.1's settings and logs moved into {Converter.LegacyFilesName}: {string.Join(", ", moved)}");
                }
                catch (Exception ex) { CrashLog.Write("tidying 0.1's settings into 0.1-files", ex); }
                App.SavesReady(GameDir);
                return true;
            default:
                return true;
        }
    }

    /// <summary>The conversion in place, without asking, then the box saying the saves were upgraded (7.2, 7.3).</summary>
    private async Task<bool> ConvertSaves(string dir)
    {
        SafeFile.AllowWritesUnder(dir);
        if (!WorldLock.TakeForGame(dir, out var holder, out string? lockError))
        {
            SafeFile.RefuseWritesUnder(dir);
            await OriginalBox.Tell(this, "Saves", WorldOpenText(holder!));
            Quit();
            return false;
        }
        if (lockError != null) CrashLog.Note($"world.lock could not be written ({lockError}); the conversion goes on without it");
        var report = new ConversionReport();
        var options = new ConverterOptions { By = Updates.Version };
        ConversionOutcome outcome;
        try { outcome = await Task.Run(() => Converter.ConvertInPlace(dir, options, report)); }
        catch (Exception ex)
        {
            CrashLog.Write("converting the 0.1 saves", ex);
            report.Outcome = outcome = ConversionOutcome.Failed;
            report.Problem ??= ex.Message;
        }
        LastConversion = report;
        CrashLog.Note($"conversion of {dir} from 0.1: {report}" + (report.Problem != null ? $" ({report.Problem})" : ""));
        if (outcome != ConversionOutcome.Converted || Converter.Survey(dir) != SavesState.World)
        {
            WorldLock.ReleaseForGame();
            SafeFile.RefuseWritesUnder(dir);
            if (report.Problem == null) report.Problem = "the converted saves are not complete";
            if (OriginalBox.CanOwn(this)) await OriginalBox.Tell(this, "Saves", NotConvertedText(report));
            Quit();
            return false;
        }
        App.SavesReady(GameDir);
        if (OriginalBox.CanOwn(this)) await OriginalBox.Tell(this, "Saves", ConvertedText(report));
        return OriginalBox.CanOwn(this);
    }

    /// <summary>A conversion cut short after its plan, finished without asking, with a line saying so (7.1 case 1).</summary>
    private async Task<bool> FinishConversion(string dir)
    {
        SafeFile.AllowWritesUnder(dir);
        if (!WorldLock.TakeForGame(dir, out var holder, out string? lockError))
        {
            SafeFile.RefuseWritesUnder(dir);
            await OriginalBox.Tell(this, "Saves", WorldOpenText(holder!));
            Quit();
            return false;
        }
        if (lockError != null) CrashLog.Note($"world.lock could not be written ({lockError}); the conversion is finished without it");
        string? failed = null;
        try
        {
            var notes = Converter.Resume(dir, new ConverterOptions { By = Updates.Version }) ?? new();
            CrashLog.Note($"a conversion of {dir} cut short was finished" + string.Concat(notes.Select(n => "; " + n)));
            if (Converter.Survey(dir) != SavesState.World) failed = "the converted saves are not complete";
        }
        catch (Exception ex)
        {
            CrashLog.Write("finishing a conversion cut short", ex);
            failed = ex.Message;
        }
        if (failed != null)
        {
            WorldLock.ReleaseForGame();
            SafeFile.RefuseWritesUnder(dir);
            await OriginalBox.Tell(this, "Saves",
                $"The upgrade of your save files from the OpenDejenol 0.1 format to the 0.2 format was cut short last time, and could not be finished: {failed}.\n\n"
                + "Nothing more has been changed. Your 0.1 files are in the saves folder, some of them in its 0.1-files folder, "
                + "and all of them in the backup in its backups folder.");
            Quit();
            return false;
        }
        App.SavesReady(GameDir);
        await OriginalBox.Tell(this, "Saves", ResumedText);
        return OriginalBox.CanOwn(this);
    }
}
