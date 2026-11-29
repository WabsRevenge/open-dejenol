using System.Diagnostics;

namespace OpenDejenol.SaveTool;

/// <summary>
/// "Show file": the system's file manager opened on a file, the file chosen where the system can do that
/// (Windows Explorer's <c>/select,</c>, macOS Finder's <c>open -R</c>); on Linux the folder holding it
/// (<c>xdg-open</c>, which cannot choose a file). The start is built apart from its launch so a check can
/// read it without opening anything.
/// </summary>
internal static class FileReveal
{
    /// <summary>How the file manager is started on <paramref name="path"/> on this system.</summary>
    public static ProcessStartInfo StartFor(string path) =>
        StartFor(path, OperatingSystem.IsWindows(), OperatingSystem.IsMacOS());

    /// <summary><see cref="StartFor(string)"/> for a given system.</summary>
    public static ProcessStartInfo StartFor(string path, bool windows, bool macOS)
    {
        string full = Path.GetFullPath(path);
        if (windows)
            // explorer takes "/select,<path>" as one argument, the path quoted
            return new ProcessStartInfo("explorer.exe", $"/select,\"{full}\"") { UseShellExecute = false };
        var psi = new ProcessStartInfo(macOS ? "open" : "xdg-open") { UseShellExecute = false };
        if (macOS) psi.ArgumentList.Add("-R");
        psi.ArgumentList.Add(macOS ? full : Path.GetDirectoryName(full) ?? full);
        return psi;
    }

    /// <summary>The file manager opened on <paramref name="path"/>; null when it was, else why not.</summary>
    public static string? Show(string path)
    {
        try
        {
            if (!File.Exists(path)) return $"{path} is not there any more.";
            Process.Start(StartFor(path))?.Dispose();
            return null;
        }
        catch (Exception e) { return $"The file could not be shown: {e.Message}"; }
    }
}
