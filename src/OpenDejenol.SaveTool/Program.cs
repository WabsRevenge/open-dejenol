using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Mordor.Core;
using Mordor.Core.Storage.Tool;

namespace OpenDejenol.SaveTool;

/// <summary>
/// The Save Tool's start (docs/SAVE_TOOL.md):
/// <code>
/// OpenDejenol.SaveTool [--world &lt;saves folder or zip&gt;] [--wait-for &lt;process id&gt;]
/// </code>
/// With no world named it opens the saves folder the game uses (Saves.DirFor of the game folder the
/// game would find), when there is one. <c>--wait-for</c> is the game's, when its main menu starts the
/// tool and closes: the tool waits for that process to end (at most 15 seconds) before it reads the
/// world's lock.
/// </summary>
public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        string? world = null;
        int? waitFor = null;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == SaveToolLaunch.WorldOption && i + 1 < args.Length) world = args[++i];
            else if (args[i] == SaveToolLaunch.WaitOption && i + 1 < args.Length
                     && int.TryParse(args[++i], NumberStyles.None, CultureInfo.InvariantCulture, out int pid)) waitFor = pid;
            else if (!args[i].StartsWith("--", StringComparison.Ordinal)) world = args[i];
        }
        if (waitFor is int p) WaitFor(p, TimeSpan.FromSeconds(15));
        ToolApp.StartWorld = world ?? DefaultWorld();
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        return 0;
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<ToolApp>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();

    /// <summary>The saves folder the game would use, when it has a world or 0.1 saves in it; else null.</summary>
    public static string? DefaultWorld()
    {
        try
        {
            string? game = GameFolder.Resolve().Found?.Dir;
            string dir = game != null ? Saves.DirFor(game) : Saves.PerUserDir;
            return Directory.Exists(dir) && Directory.EnumerateFileSystemEntries(dir).Any() ? dir : null;
        }
        catch { return null; }
    }

    private static void WaitFor(int pid, TimeSpan limit)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            p.WaitForExit(limit);
        }
        catch { }   // already gone
    }
}
