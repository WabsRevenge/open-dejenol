using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Mordor.App;
using Mordor.Core;

/// <summary>
/// No game data copies (the owner's call, 2026-11-29; docs/GAME_FILES.md, "Game data"): the Options
/// window offers no Game Data choice, and a saves folder an earlier version left naming a copy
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
