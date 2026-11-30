using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Mordor.App;
using Mordor.Core;

/// <summary>
/// The Options window (docs/GAME_FILES.md, "Game data"; docs/GAME_EDITOR.md, "Starting it"): no Game Data
/// choice (no game data copies, the owner's call, 2026-11-29), and Open game editor where File Backups
/// stood (2026-11-30), its start caught rather than made; and a saves folder an earlier version left naming a copy
/// (<c>[Game data] Copy=</c> in settings.ini, with the copy's folder still there) plays on the game
/// folder's own files, without a word. Headless, on the invented fixture and scratch folders only.
/// </summary>
static class GameDataOptionsCheck
{
    static int _failed;

    static void Check(string what, object? got, object? want)
    {
        bool ok = got?.ToString() == want?.ToString();
        if (!ok) _failed++;
        Console.WriteLine($"  {(ok ? "ok  " : "FAIL")}  {what,-60} got {got}, want {want}");
    }

    static void Pump()
    {
        for (int i = 0; i < 4; i++) { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
    }

    public static int Run(string _)
    {
        Console.WriteLine("\nno game data copies: no Game Data choice in Options, an old copy setting ignored:");
        _failed = 0;
        string root = Path.Combine(Path.GetTempPath(), "mordor-uicheck-gamedata-" + Guid.NewGuid().ToString("N"));
        string game = Path.Combine(root, "game"), saves = Path.Combine(root, "saves");
        string? savesWas = Environment.GetEnvironmentVariable(Saves.EnvDir);
        OptionsWindow? open = null;
        try
        {
            FixtureGame.Write(game);
            Directory.CreateDirectory(saves);
            Environment.SetEnvironmentVariable(Saves.EnvDir, saves);
            Mdata1.LoadFrom(game); RaceData.LoadFrom(game); GuildData.LoadFrom(game);

            // what an earlier version left: a copy's folder and the setting naming it
            string copyDir = Path.Combine(saves, "gamedata", "Hard mode");
            Directory.CreateDirectory(copyDir);
            File.Copy(GameFiles.DataFile(game, "MDATA3.MDR"), Path.Combine(copyDir, "MDATA3.MDR"));
            var folder = new SaveFolder(saves);
            Directory.CreateDirectory(Path.GetDirectoryName(folder.SettingsFile)!);
            File.WriteAllText(folder.SettingsFile, "[Game data]\r\nCopy=Hard mode\r\n");
            Check("an old copy setting: the game folder's own file is read", GameFiles.DataFile(game, "MDATA3.MDR"), Path.Combine(game, "MDATA3.MDR"));

            open = new OptionsWindow(new GameOptions(), game);
            open.Show(); Pump();
            Check("Options: no Game Data group, no box offering the game's own files",
                  open.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Game Data")
                  || open.GetVisualDescendants().OfType<ComboBox>().Any(b => b.ItemsSource is IEnumerable<string> s && s.Contains("The game's own files")),
                  false);

            // the Game Editor group where File Backups stood (the owner's call, 2026-11-30): Open game editor, no Backup or Restore
            var captions = open.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").ToList();
            var buttons = open.GetVisualDescendants().OfType<Button>().Select(b => b.Content as string ?? "").ToList();
            Check("Options: a Game Editor group with Open game editor alone (no Import Original Saves...: the editor's Import), no File Backups, Backup, Restore or last backup",
                  $"{captions.Contains("Game Editor")} {buttons.Contains("Open game editor")} {buttons.Contains("Import Original Saves...")} "
                  + $"{captions.Contains("File Backups")} {buttons.Contains("Backup")} {buttons.Contains("Restore")} {captions.Any(t => t.StartsWith("Last Backup"))}",
                  "True True False False False False False");
            Check("... Open game editor on at the main menu", open.OpenEditorButton?.IsEnabled, true);
            open.Close(); Pump();
            open = new OptionsWindow(new GameOptions(), game, inGame: true);
            open.Show(); Pump();
            Check("... and off in a game, as Backup and Restore were", open.OpenEditorButton?.IsEnabled, false);

            // the start Open game editor makes, caught rather than made: the editor beside the game, on this world, told to wait for the game
            string fakeBase = Directory.CreateDirectory(Path.Combine(root, "editor-beside")).FullName;
            string exe = Mordor.Core.Storage.Tool.SaveToolLaunch.ProgramFile(Mordor.Core.Storage.Tool.SaveToolLaunch.ToolName, OperatingSystem.IsWindows());
            string baseWas = GameEditorLaunch.BaseDir;
            var starterWas = GameEditorLaunch.Starter;
            try
            {
                GameEditorLaunch.BaseDir = fakeBase;
                Check("... no editor beside the game: no start", GameEditorLaunch.StartFor(saves) == null, true);
                File.WriteAllText(Path.Combine(fakeBase, exe), "");
                System.Diagnostics.ProcessStartInfo? started = null;
                GameEditorLaunch.Starter = s => { started = s; return true; };
                var t = GameEditorLaunch.Start(open, saves);
                for (int i = 0; i < 20 && !t.IsCompleted; i++) Pump();
                Check("... with one: started on this world, told to wait for the game, which then closes",
                      $"{t.IsCompleted && t.Result} {(started == null ? "none" : Path.GetFileName(started.FileName) + " " + string.Join(" ", started.ArgumentList))}",
                      $"True {exe} --world {saves} --wait-for {Environment.ProcessId}");
            }
            finally { GameEditorLaunch.BaseDir = baseWas; GameEditorLaunch.Starter = starterWas; }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"  FAIL  the check threw {ex.GetType().Name}: {ex.Message}");
            _failed++;
        }
        finally
        {
            try { open?.Close(); Pump(); } catch { }
            Environment.SetEnvironmentVariable(Saves.EnvDir, savesWas);
            try { Directory.Delete(root, true); } catch { }
        }
        return _failed;
    }
}
