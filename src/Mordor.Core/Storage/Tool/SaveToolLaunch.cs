using System.Diagnostics;

namespace Mordor.Core.Storage.Tool;

/// <summary>
/// How the game starts the game editor, and how its one entry point hands over to it (docs/GAME_EDITOR.md,
/// "Starting it"; docs/design/SAVES-0.2.md 10.4). The tool and <c>odj-save</c> are published into the
/// game's own folder (macOS: the app's <c>Contents/MacOS</c>), so they are found beside the game's
/// program. A Linux AppImage has one entry point, the game: started as <c>OpenDejenol.Game.AppImage
/// --game-editor</c> (or <c>--odj-save ...</c>) the game runs the tool beside it in its own mount and
/// waits for it (<see cref="Dispatch"/>); and the game starts the tool through the AppImage the same
/// way, so the tool keeps a mount of its own when the game has closed.
/// </summary>
public static class SaveToolLaunch
{
    /// <summary>The game's argument that starts the game editor in its place.</summary>
    public const string ToolArgument = "--game-editor";
    /// <summary>The game's argument that runs <c>odj-save</c> in its place, with the arguments after it.</summary>
    public const string CliArgument = "--odj-save";

    /// <summary>The tool's program name, without .exe.</summary>
    public const string ToolName = "OpenDejenol.GameEditor";
    /// <summary>The CLI's program name, without .exe.</summary>
    public const string CliName = "odj-save";

    /// <summary>The tool's arguments: the world to open, and a process to wait for (the game, closing) before the lock is read.</summary>
    public const string WorldOption = "--world";
    public const string WaitOption = "--wait-for";

    /// <summary>A program's file name on this system: with .exe on Windows.</summary>
    public static string ProgramFile(string name, bool windows) => windows ? name + ".exe" : name;

    /// <summary>The tool's (or the CLI's) program beside the game's, or null when it is not there.</summary>
    public static string? Beside(string baseDir, string name, bool? windows = null)
    {
        string path = Path.Combine(baseDir, ProgramFile(name, windows ?? OperatingSystem.IsWindows()));
        return File.Exists(path) ? path : null;
    }

    /// <summary>
    /// How the game starts the tool on <paramref name="savesDir"/>, after it lets go of the world:
    /// through the AppImage when the game runs from one (<paramref name="appImage"/>, its
    /// <c>APPIMAGE</c>), else the program beside the game's. Null when the tool is not there.
    /// </summary>
    public static ProcessStartInfo? ToolStart(string baseDir, string savesDir, int gamePid, string? appImage, bool? windows = null)
    {
        ProcessStartInfo start;
        if (!string.IsNullOrEmpty(appImage) && File.Exists(appImage))
        {
            start = new ProcessStartInfo(appImage);
            start.ArgumentList.Add(ToolArgument);
        }
        else if (Beside(baseDir, ToolName, windows) is string exe) start = new ProcessStartInfo(exe);
        else return null;
        start.UseShellExecute = false;
        start.WorkingDirectory = baseDir;
        start.ArgumentList.Add(WorldOption);
        start.ArgumentList.Add(savesDir);
        start.ArgumentList.Add(WaitOption);
        start.ArgumentList.Add(gamePid.ToString(System.Globalization.CultureInfo.InvariantCulture));
        return start;
    }

    /// <summary>
    /// The game's first look at its arguments: <see cref="ToolArgument"/> or <see cref="CliArgument"/>
    /// first runs that program from <paramref name="baseDir"/> with the rest of the arguments, its
    /// input and output the game's, waits for it and answers its exit code; anything else answers
    /// null and the game starts as always. 127 when the program is not there.
    /// </summary>
    public static int? Dispatch(string[] args, string baseDir)
    {
        if (args.Length == 0 || args[0] is not (ToolArgument or CliArgument)) return null;
        string name = args[0] == ToolArgument ? ToolName : CliName;
        if (Beside(baseDir, name) is not string exe)
        {
            Console.Error.WriteLine($"{ProgramFile(name, OperatingSystem.IsWindows())} is not beside the game in {baseDir}");
            return 127;
        }
        var start = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Environment.CurrentDirectory };
        foreach (string a in args.Skip(1)) start.ArgumentList.Add(a);
        using var p = Process.Start(start);
        if (p == null) return 127;
        p.WaitForExit();
        return p.ExitCode;
    }
}
