using Mordor.Core;

namespace SaveToolCheck;

/// <summary>The check lines, as the other suites print them: "  ok    what" and "  FAIL  what: got, want".</summary>
internal static class Checks
{
    public static int Passed, Failed;

    public static void Section(string heading)
    {
        Console.WriteLine();
        Console.WriteLine(heading);
    }

    public static bool Check(string what, object? got, object? want)
    {
        bool ok = Equals(got, want);
        if (ok) { Passed++; Console.WriteLine($"  ok    {what}"); }
        else { Failed++; Console.WriteLine($"  FAIL  {what}: got {Show(got)}, want {Show(want)}"); }
        return ok;
    }

    public static bool True(string what, bool ok, string? detail = null)
    {
        if (ok) { Passed++; Console.WriteLine($"  ok    {what}"); }
        else { Failed++; Console.WriteLine($"  FAIL  {what}{(detail != null ? ": " + detail : "")}"); }
        return ok;
    }

    public static void Fail(string what, string why)
    {
        Failed++;
        Console.WriteLine($"  FAIL  {what}: {why}");
    }

    public static void Note(string text) => Console.WriteLine($"        {text}");

    private static string Show(object? v) => v switch
    {
        null => "null",
        string s => "\"" + s + "\"",
        _ => v.ToString() ?? "",
    };

    /// <summary>The root of the source tree these checks were built in (the folder holding Mordor.sln).</summary>
    public static string Root { get; } = FindRoot();

    private static string FindRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "Mordor.sln"))) return d.FullName;
        throw new DirectoryNotFoundException("no Mordor.sln above " + AppContext.BaseDirectory);
    }

    public static string At(params string[] parts) => Path.GetFullPath(Path.Combine(new[] { Root }.Concat(parts).ToArray()));

    /// <summary>A scratch folder of this run's, removed (read-only marks taken off first); never anything outside the temp folder.</summary>
    public static void Scrub(string dir)
    {
        string temp = Path.GetFullPath(Path.GetTempPath());
        string full = Path.GetFullPath(dir);
        if (!full.StartsWith(temp, StringComparison.OrdinalIgnoreCase) || !Path.GetFileName(full).StartsWith("odj-savetool-check-", StringComparison.Ordinal))
            throw new InvalidOperationException("refusing to remove " + full);
        WorldLock.ReleaseForGame();
        for (int attempt = 0; attempt < 5 && Directory.Exists(full); attempt++)
        {
            try
            {
                foreach (var f in Directory.EnumerateFiles(full, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
                Directory.Delete(full, true);
            }
            catch { Thread.Sleep(200); }
        }
    }

    /// <summary>The FixtureGame written once into the scratch folder and its races, guilds and items loaded (the 0.1 fixtures' characters are of them).</summary>
    public static string Game(string scratch)
    {
        string game = Path.Combine(scratch, "game");
        if (!Directory.Exists(game))
        {
            FixtureGame.Write(game);
            Mdata1.LoadFrom(game); RaceData.LoadFrom(game); GuildData.LoadFrom(game);
        }
        return game;
    }
}
