using System;
using Mordor.Core.Storage;

namespace Mordor.App;

/// <summary>
/// The game's side of the world's backups (Mordor.Core.Storage.WorldBackups; docs/design/SAVES-0.2.md
/// 8): the daily backup at the start and at each save point, and the event backups before a
/// character is deleted and before Options' Restore. A port necessity with nothing on screen: the
/// original has no backups of its own but the Options window's. A daily backup that cannot be made
/// is said in crash.log and the game goes on; an event backup that cannot be made stops what it was
/// to protect.
/// </summary>
internal static class GameBackups
{
    /// <summary>At the start, once the world is this game's (world.lock taken): a crash's half-written zip removed, and a daily backup when one is due.</summary>
    public static void AtStart(string savesDir, string version)
    {
        WorldBackups.WrittenBy = version;
        Daily("at the start", () => WorldBackups.AtStart(savesDir, DateTime.Now));
    }

    /// <summary>At a save point (back in town, the game ending; <c>ModHost.SavePointReached</c>'s moments), the saves on disk: a daily backup when one is due, or the 5 MB cap's check.</summary>
    public static void AtSavePoint(string savesDir) =>
        Daily("at a save point", () => WorldBackups.AtSavePoint(savesDir, DateTime.Now));

    private static void Daily(string when, Func<WorldBackups.DailyResult> run)
    {
        try
        {
            var r = run();
            if (r.NotCompacted.Count > 0) CrashLog.Note($"backups {when}: {r}");
        }
        catch (Exception ex)
        {
            CrashLog.Note($"backups {when}: no daily backup was made - {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>An event backup of the world before <paramref name="what"/> (<see cref="WorldBackups.Events"/>): null when it was made (or there was nothing to keep), else why not, for the caller to say and stop.</summary>
    public static string? Before(string savesDir, string what)
    {
        try
        {
            WorldBackups.TakeEvent(savesDir, what, DateTime.Now);
            return null;
        }
        catch (Exception ex)
        {
            CrashLog.Note($"backups: no before-{what} backup could be made - {ex.GetType().Name}: {ex.Message}");
            return ex.Message;
        }
    }
}
