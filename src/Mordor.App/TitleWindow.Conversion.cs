using System;
using System.Linq;
using System.Threading.Tasks;
using Mordor.Core;
using Mordor.Core.Storage;

namespace Mordor.App;

/// <summary>
/// The title's part in bringing 0.1 saves into 0.2 (docs/design/SAVES-0.2.md 7): before anything is
/// read for play, a conversion cut short is finished or its staging removed, a 0.1 folder is offered
/// the conversion - "Convert" or "Not now", which closes the game, since 0.2 cannot play 0.1 files -
/// and a folder with only 0.1's settings and logs has them tidied into <c>0.1-files/</c>. At the menu,
/// the characters held back for the Save Tool and any stray 0.1 files are said with the save notices.
/// The conversion itself is Mordor.Core's (<see cref="Converter"/>). All of it a port necessity.
/// </summary>
public partial class TitleWindow
{
    /// <summary>The offer (7.2).</summary>
    public const string ConvertOfferText =
        "Your saves are from OpenDejenol 0.1. 0.2 keeps them in a new form. Convert them now?\n\n"
        + "A copy of your 0.1 files is kept in the saves folder's 0.1-files folder.";

    /// <summary>The offer's buttons: the first converts, the second closes the game.</summary>
    public const string ConvertButton = "Convert", NotNowButton = "Not now";

    /// <summary>The box after a conversion: where the 0.1 files and the backup are, and what of the player's was left alone.</summary>
    public static string ConvertedText(ConversionReport r)
    {
        string text = $"Your saves have been converted: {r.Characters.Count} character{(r.Characters.Count == 1 ? "" : "s")}."
                    + $"\n\nYour 0.1 files are kept, unchanged, in the saves folder's {Converter.LegacyFilesName} folder"
                    + (r.Backup != null ? $", and a backup of them is in {r.Backup}." : ".");
        if (r.NotConverted.Count > 0)
            text += $"\n\nNot converted, because they could not be read: {string.Join(", ", r.NotConverted.Select(n => n.File))}. They are kept in {Converter.LegacyFilesName}.";
        if (r.LeftInPlace.Count > 0)
            text += $"\n\nLeft where they were, as they are not files 0.1 wrote: {string.Join(", ", r.LeftInPlace)}.";
        if (r.File != null) text += $"\n\nWhat was done is in {r.File}.";
        return text;
    }

    /// <summary>The box when a conversion stops: why, and that the 0.1 files have not moved.</summary>
    public static string NotConvertedText(ConversionReport r) =>
        $"Your saves could not be converted: {r.Problem}.\n\nYour 0.1 files have not been moved or changed. "
        + "OpenDejenol will close now; the conversion will be offered again at the next start.";

    /// <summary>The line when a conversion cut short is finished at the start (7.1 case 1).</summary>
    public const string ResumedText =
        "The conversion of your saves from OpenDejenol 0.1 was cut short last time. It has been finished now.";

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
                return await OfferConversion(dir);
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

    /// <summary>The offer, and on "Convert" the conversion in place (7.2, 7.3).</summary>
    private async Task<bool> OfferConversion(string dir)
    {
        bool convert = await OriginalBox.Ask(this, "Saves", ConvertOfferText, ConvertButton, NotNowButton);
        if (!convert || !OriginalBox.CanOwn(this)) { Quit(); return false; }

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
                $"The conversion of your saves from OpenDejenol 0.1 was cut short last time, and could not be finished: {failed}.\n\n"
                + "Nothing more has been changed. Your 0.1 files are in the saves folder, some of them in its 0.1-files folder, "
                + "and all of them in the backup in its backups folder.");
            Quit();
            return false;
        }
        App.SavesReady(GameDir);
        await OriginalBox.Tell(this, "Saves", ResumedText);
        return OriginalBox.CanOwn(this);
    }

    /// <summary>The characters held back for the Save Tool (7.4) and stray 0.1 files (7.5), queued for the menu's save notices.</summary>
    private void QueueConversionNotices()
    {
        if (Converter.Survey(SavesDir) != SavesState.World) return;
        // the held-back characters are told by the scan of characters/ itself (Storage.CharacterFiles.Scan), once
        Converter.TellStrayFiles(SavesDir);
    }
}
