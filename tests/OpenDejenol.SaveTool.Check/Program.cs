using SaveToolCheck;

// The game editor's checks (docs/GAME_EDITOR.md): its library in Mordor.Core (Storage/Tool), odj-save, the
// tool's windows headless, and its packaging. No game folder is needed or read: the worlds are made
// here by the game's own writers, the 0.1 saves are the permanent fixtures (tests/fixtures) and the
// races and guilds the invented FixtureGame's. Only scratch folders are written.
//
//   OpenDejenol.SaveTool.Check [--shots <dir>]     exit code 1 if anything failed
//     --shots: the windows' pictures (Light and Dark) saved there as PNGs
//     --only api|cli|windows|gamedata|packaging|editor|editor-windows|compaction|conversion: one part alone

string? shots = null, only = null;
for (int i = 0; i < args.Length; i++)
{
    if (args[i] == "--shots" && i + 1 < args.Length) shots = args[++i];
    else if (args[i] == "--only" && i + 1 < args.Length) only = args[++i];
    else if (Directory.Exists(args[i])) { }   // a game folder, as the other suites are given: not needed here
    else { Console.WriteLine($"  FAIL  no argument {args[i]}"); return 1; }
}

string scratch = Path.Combine(Path.GetTempPath(), "odj-savetool-check-" + Guid.NewGuid().ToString("N")[..8]);
Directory.CreateDirectory(scratch);
// never the machine's own settings or game folder: the tool's game-folder setting is a scratch file, and no game folder is found by itself
Mordor.Core.Storage.Tool.ToolGameData.SettingsFile = Path.Combine(scratch, "gameeditor.ini");
OpenDejenol.SaveTool.ToolMainWindow.DefaultGameDir = () => null;
try
{
    if (only is null or "packaging") PackagingChecks.Run(scratch);
    if (only is null or "api") ApiChecks.Run(scratch);
    if (only is null or "cli") CliChecks.Run(scratch);
    if (only is null or "windows") WindowChecks.Run(scratch, shots);
    if (only is null or "gamedata") GameDataChecks.Run(scratch, shots);
    if (only is null or "gamedata" or "dungeon") DungeonChecks.Run(scratch, shots);
    if (only is null or "editor") EditorChecks.Run(scratch);
    if (only is null or "editor-windows") EditorWindowChecks.Run(scratch, shots);
    if (only is null or "compaction") CompactionChecks.Run(scratch);
    if (only is null or "conversion") ConversionChecks.Run(scratch);
}
catch (Exception e)
{
    Checks.Fail("the checks themselves", $"{e.GetType().Name}: {e.Message}\n{e.StackTrace}");
}
finally
{
    Checks.Scrub(scratch);
}
Console.WriteLine();
Console.WriteLine(Checks.Failed == 0 ? $"the game editor: all {Checks.Passed} checks passed" : $"the game editor: {Checks.Failed} FAILED of {Checks.Passed + Checks.Failed}");
return Checks.Failed == 0 ? 0 : 1;
