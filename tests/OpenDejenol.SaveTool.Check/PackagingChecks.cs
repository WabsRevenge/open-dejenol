using OpenDejenol.SaveTool;
using Mordor.Core.Storage.Tool;
using System.Diagnostics;
using System.Text.RegularExpressions;
using Avalonia.Media;
using OpenDejenol.SaveTool.Cli;
using static SaveToolCheck.Checks;

namespace SaveToolCheck;

/// <summary>
/// The tool beside the game (docs/GAME_EDITOR.md, "Packaging"; docs/design/SAVES-0.2.md 10.4): the
/// palette the game's; the projects on the game's .NET and Avalonia, the tool on Mordor.Core and not
/// the game; one version for the three programs; every package script publishing the tool into the
/// game's folder; tools/publish-game-editor.sh's merge run on made-up publish folders - the shared files
/// held to the game's byte for byte, a file the game does not ship and another .NET refused; and the
/// game's main menu and entry point starting the tool.
/// </summary>
internal static class PackagingChecks
{
    public static void Run(string scratch)
    {
        Section("the game editor beside the game: palette, packages, version, packaging (docs/GAME_EDITOR.md)");

        // ---- the palette: each role the tool draws with is the game's (src/Mordor.App/Palette.cs)
        string palette = File.ReadAllText(At("src", "Mordor.App", "Palette.cs"));
        var game = new Dictionary<string, (Color, Color)>(StringComparer.Ordinal);
        foreach (Match m in Regex.Matches(palette, @"public static SolidColorBrush (\w+) \{ get; \} = Add\([^,]+, ""(#[0-9A-Fa-f]+)"", ""(#[0-9A-Fa-f]+)"""))
            game[m.Groups[1].Value] = (Color.Parse(m.Groups[2].Value), Color.Parse(m.Groups[3].Value));
        True("the game's roles read from Palette.cs", game.Count >= 20, $"{game.Count} roles");
        foreach (var (name, (light, dark)) in ToolPalette.Values.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            Check($"the tool's {name} is the game's, Light and Dark", game.TryGetValue(name, out var g) ? g : default, (light, dark));

        // ---- the projects
        string appProj = File.ReadAllText(At("src", "Mordor.App", "Mordor.App.csproj"));
        string toolProj = File.ReadAllText(At("src", "OpenDejenol.SaveTool", "OpenDejenol.SaveTool.csproj"));
        string cliProj = File.ReadAllText(At("src", "OpenDejenol.SaveTool.Cli", "OpenDejenol.SaveTool.Cli.csproj"));
        string shared = File.ReadAllText(At("src", "OpenDejenol.SaveTool.Shared.props"));
        var gamePackages = Packages(appProj);
        var toolPackages = Packages(toolProj);
        True("the tool uses Avalonia", toolPackages.Keys.Any(k => k.StartsWith("Avalonia", StringComparison.Ordinal)));
        foreach (var (pkg, version) in toolPackages)
            Check($"the tool's {pkg} is the game's version", gamePackages.TryGetValue(pkg, out var gv) ? gv : "(not the game's)", version);
        Check("odj-save takes no package of its own", Packages(cliProj).Count, 0);
        Check("the tool references Mordor.Core and nothing else of the port's", References(toolProj), "Mordor.Core");
        True("the tool's program is OpenDejenol.GameEditor, as the game looks for it beside itself (SaveToolLaunch), started from an AppImage with --game-editor",
             toolProj.Contains("<AssemblyName>OpenDejenol.GameEditor</AssemblyName>") && SaveToolLaunch.ToolName == "OpenDejenol.GameEditor" && SaveToolLaunch.ToolArgument == "--game-editor");
        Check("odj-save references Mordor.Core and nothing else of the port's", References(cliProj), "Mordor.Core");
        Check("the tool and odj-save target the game's framework",
              Regex.Match(shared, "<TargetFramework>(.*?)</TargetFramework>").Groups[1].Value, Regex.Match(appProj, "<TargetFramework>(.*?)</TargetFramework>").Groups[1].Value);
        Check("the tool and odj-save say the game's version", (ToolInfo.Version, OdjSave.Version), (Regex.Match(appProj, "<Version>(.*?)</Version>").Groups[1].Value, Regex.Match(appProj, "<Version>(.*?)</Version>").Groups[1].Value));

        // ---- the packages: every one the game ships has the tool in it
        string release = File.ReadAllText(At("tools", "pack-release.sh"));
        string macos = File.ReadAllText(At("tools", "pack-macos.sh"));
        True("pack-release.sh publishes the tool into each runtime's game folder (win-x64, win-arm64, linux-x64)",
             release.Contains("tools/publish-game-editor.sh\" \"$RID\" \"$PUB\"") && release.Contains("pack_one win-x64") && release.Contains("pack_one linux-x64"));
        True("pack-macos.sh publishes it into the app's Contents/MacOS (osx-arm64)", macos.Contains("tools/publish-game-editor.sh\" osx-arm64 \"$PUB\""));
        True("...and checks the app has it", macos.Contains("$APP/Contents/MacOS/OpenDejenol.GameEditor") && macos.Contains("$APP/Contents/MacOS/odj-save"));
        string title = File.ReadAllText(At("src", "Mordor.App", "TitleWindow.axaml"));
        string titleCode = File.ReadAllText(At("src", "Mordor.App", "TitleWindow.axaml.cs"));
        True("the game's main menu has no game editor button (the tool is a program of its own, beside the game)", !title.Contains("SaveTool") && !titleCode.Contains("OnSaveTool"));
        string appCode = File.ReadAllText(At("src", "Mordor.App", "App.axaml.cs"));
        True("the game's first start offers no import of the original's saves: that is the game editor's Import (owner, 2026-11-29)",
             !titleCode.Contains("OfferLegacyImport") && !titleCode.Contains("ImportWindow") && !appCode.Contains("OfferLegacyImport"));
        True("the game's entry point hands --game-editor and --odj-save over (the AppImage's one entry point)",
             File.ReadAllText(At("src", "Mordor.App", "Program.cs")).Contains("SaveToolLaunch.Dispatch(args"));
        string sln = File.ReadAllText(At("Mordor.sln"));
        True("Mordor.sln has the three projects", sln.Contains("src\\OpenDejenol.SaveTool\\OpenDejenol.SaveTool.csproj")
             && sln.Contains("src\\OpenDejenol.SaveTool.Cli\\OpenDejenol.SaveTool.Cli.csproj") && sln.Contains("tests\\OpenDejenol.SaveTool.Check\\OpenDejenol.SaveTool.Check.csproj"));
        True("tools/check.sh runs these checks", File.ReadAllText(At("tools", "check.sh")).Contains("OpenDejenol.SaveTool.Check"));

        // ---- the merge, on made-up publish folders
        string? sh = FindSh();
        if (sh == null) { Note("no sh here to run tools/publish-game-editor.sh: its merge is not run (it runs wherever check.sh does)"); return; }
        string root = Path.Combine(scratch, "publish");
        string Make(string name, bool tool, Action<string>? change = null)
        {
            string dir = Path.Combine(root, name);
            Directory.CreateDirectory(Path.Combine(dir, "runtimes", "win-x64"));
            const string rc = "{\"runtimeOptions\":{\"tfm\":\"net10.0\",\"includedFrameworks\":[{\"name\":\"Microsoft.NETCore.App\",\"version\":\"10.0.1\"}]}}";
            File.WriteAllText(Path.Combine(dir, "Avalonia.Base.dll"), "the same Avalonia");
            File.WriteAllText(Path.Combine(dir, "Mordor.Core.dll"), "the same Mordor.Core");
            File.WriteAllText(Path.Combine(dir, "runtimes", "win-x64", "libSkiaSharp.dll"), "the same Skia");
            if (tool)
                foreach (string p in new[] { "OpenDejenol.GameEditor", "odj-save" })
                {
                    File.WriteAllText(Path.Combine(dir, p + ".exe"), p);
                    File.WriteAllText(Path.Combine(dir, p + ".dll"), p);
                    File.WriteAllText(Path.Combine(dir, p + ".deps.json"), "{}");
                    File.WriteAllText(Path.Combine(dir, p + ".runtimeconfig.json"), rc);
                }
            else
            {
                File.WriteAllText(Path.Combine(dir, "OpenDejenol.exe"), "the game");
                File.WriteAllText(Path.Combine(dir, "OpenDejenol.runtimeconfig.json"), rc);
                File.WriteAllText(Path.Combine(dir, "Velopack.dll"), "the game's own");
            }
            change?.Invoke(dir);
            return dir;
        }
        var merged = Merge(sh, Make("tool", true), Make("game", false));
        True("publish-game-editor.sh --merge: the same shared files merge", merged.Code == 0 && merged.Out.Contains("are the game's, byte for byte"), merged.Out);
        string gameDir = Path.Combine(root, "game");
        True("...the tool's own files copied beside the game", File.Exists(Path.Combine(gameDir, "OpenDejenol.GameEditor.exe")) && File.Exists(Path.Combine(gameDir, "odj-save.runtimeconfig.json")));
        var differs = Merge(sh, Make("tool2", true, d => File.WriteAllText(Path.Combine(d, "Avalonia.Base.dll"), "another Avalonia")), Make("game2", false));
        True("...an Avalonia that is not the game's: refused", differs.Code != 0 && differs.Out.Contains("FAIL") && differs.Out.Contains("Avalonia.Base.dll"), differs.Out);
        Check("...and nothing copied", File.Exists(Path.Combine(root, "game2", "OpenDejenol.GameEditor.exe")), false);
        var extra = Merge(sh, Make("tool3", true, d => File.WriteAllText(Path.Combine(d, "Avalonia.Controls.Extra.dll"), "x")), Make("game3", false));
        True("...a package the game does not ship: refused", extra.Code != 0 && extra.Out.Contains("does not ship"), extra.Out);
        var runtime = Merge(sh, Make("tool4", true, d => File.WriteAllText(Path.Combine(d, "odj-save.runtimeconfig.json"),
            "{\"runtimeOptions\":{\"includedFrameworks\":[{\"name\":\"Microsoft.NETCore.App\",\"version\":\"10.0.2\"}]}}")), Make("game4", false));
        True("...another .NET: refused", runtime.Code != 0 && runtime.Out.Contains("runs on"), runtime.Out);
    }

    private static Dictionary<string, string> Packages(string proj) =>
        Regex.Matches(proj, "<PackageReference Include=\"([^\"]+)\" Version=\"([^\"]+)\"")
            .ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value, StringComparer.Ordinal);

    private static string References(string proj) =>
        string.Join(" ", Regex.Matches(proj, "<ProjectReference Include=\"([^\"]+)\"").Select(m => Path.GetFileNameWithoutExtension(m.Groups[1].Value.Replace('\\', '/'))));

    private static string? FindSh()
    {
        foreach (string dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            foreach (string name in OperatingSystem.IsWindows() ? new[] { "sh.exe" } : new[] { "sh" })
            {
                try { if (File.Exists(Path.Combine(dir, name))) return Path.Combine(dir, name); } catch { }
            }
        }
        string git = @"C:\Program Files\Git\bin\sh.exe";
        return OperatingSystem.IsWindows() && File.Exists(git) ? git : null;
    }

    private static (int Code, string Out) Merge(string sh, string tool, string gameDir)
    {
        var start = new ProcessStartInfo(sh) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        start.ArgumentList.Add(At("tools", "publish-game-editor.sh").Replace('\\', '/'));
        start.ArgumentList.Add("--merge");
        start.ArgumentList.Add(tool.Replace('\\', '/'));
        start.ArgumentList.Add(gameDir.Replace('\\', '/'));
        using var p = Process.Start(start)!;
        string o = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        p.WaitForExit();
        return (p.ExitCode, o);
    }
}
