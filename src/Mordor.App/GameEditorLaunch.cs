using System;
using System.Diagnostics;
using System.Threading.Tasks;
using Avalonia.Controls;
using Mordor.Core;
using Mordor.Core.Storage.Tool;

namespace Mordor.App;

/// <summary>
/// Not the original's: the game editor (the Save Tool, docs/SAVE_TOOL.md) started from the game - from
/// Options' Open game editor, and from the start's box when a character stops the game starting
/// (TitleWindow.CharactersPlayable), so nobody is locked out of their saves. The editor is a program of
/// its own beside the game (<see cref="SaveToolLaunch.ToolStart"/>): started first, told to wait for this
/// process to end so it finds the world free (world.lock), and then the game lets go and closes. From a
/// Linux AppImage it is started through the AppImage, keeping a mount of its own.
/// </summary>
public static class GameEditorLaunch
{
    /// <summary>The boxes' title.</summary>
    public const string Title = "Game editor";

    /// <summary>Options' box before the game closes for the editor.</summary>
    public const string AskText = "OpenDejenol will close and open the game editor.";

    /// <summary>The box when the editor is not beside the game (a build folder without it).</summary>
    public const string MissingText =
        "The game editor is not beside the game here. It comes with every package of OpenDejenol; a build of the game alone does not have it.";

    /// <summary>Where the editor is looked for: beside the game's program. The checks point it at a folder of their own.</summary>
    public static string BaseDir { get; set; } = AppContext.BaseDirectory;

    /// <summary>How a start is made; true when the editor started. The checks put their own in, to see the start without making it.</summary>
    public static Func<ProcessStartInfo, bool> Starter { get; set; } = start =>
    {
        using var p = Process.Start(start);
        return p != null;
    };

    /// <summary>How the editor would be started on <paramref name="savesDir"/> by this process, or null when it is not there.</summary>
    public static ProcessStartInfo? StartFor(string savesDir) =>
        SaveToolLaunch.ToolStart(BaseDir, savesDir, Environment.ProcessId, Environment.GetEnvironmentVariable("APPIMAGE"));

    /// <summary>The editor started on <paramref name="savesDir"/>: true when it was, else false with why said over <paramref name="owner"/>.</summary>
    public static async Task<bool> Start(Window owner, string savesDir)
    {
        var start = StartFor(savesDir);
        if (start == null) { await OriginalBox.Tell(owner, Title, MissingText); return false; }
        try
        {
            if (Starter(start)) return true;
            await OriginalBox.Tell(owner, Title, "The game editor could not be started.");
        }
        catch (Exception ex)
        {
            CrashLog.Write("starting the game editor", ex);
            await OriginalBox.Tell(owner, Title, "The game editor could not be started: " + ex.Message);
        }
        return false;
    }
}
