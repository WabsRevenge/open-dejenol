using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Mordor.App;
using Mordor.Core;
using Mordor.Core.GameData;

/// <summary>
/// The Options window's Game Data choice (docs/GAME_FILES.md, "Game data copies"), headless, on the
/// invented fixture and a scratch saves folder: with no copy it offers the game's own files alone,
/// greyed; with a copy it offers it, and OK writes <c>[Game data] Copy=</c> so GameFiles.DataFile
/// answers the copy; Cancel writes nothing; in a game it is greyed, as Backup and Restore are; and the
/// game's own files can be chosen back. Only scratch folders.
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

    /// <summary>The Game Data box of an Options window: the one ComboBox offering the game's own files.</summary>
    static ComboBox? Choice(Window w) =>
        w.GetVisualDescendants().OfType<ComboBox>()
         .FirstOrDefault(b => b.ItemsSource is IEnumerable<string> s && s.Contains("The game's own files"));

    static string Items(ComboBox? b) => b?.ItemsSource is IEnumerable<string> s ? string.Join("|", s) : "(none)";

    /// <summary>The window's OK, as its button does it (Accept, then Close).</summary>
    static void Ok(OptionsWindow w)
    {
        typeof(OptionsWindow).GetMethod("Accept", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(w, null);
        w.Close(); Pump();
    }

    public static int Run(string _)
    {
        Console.WriteLine("\nthe Options window's Game Data choice: the game's own files or a copy, taken by OK:");
        _failed = 0;
        string root = Path.Combine(Path.GetTempPath(), "mordor-uicheck-gamedata-" + Guid.NewGuid().ToString("N"));
        string game = Path.Combine(root, "game"), saves = Path.Combine(root, "saves");
        string? savesWas = Environment.GetEnvironmentVariable(Saves.EnvDir);
        string? testWas = Environment.GetEnvironmentVariable("MORDOR_TEST");
        OptionsWindow? open = null;
        try
        {
            FixtureGame.Write(game);
            Directory.CreateDirectory(saves);
            Environment.SetEnvironmentVariable(Saves.EnvDir, saves);
            // OK writes the settings only outside the smoke tests' MORDOR_TEST; here they are scratch
            Environment.SetEnvironmentVariable("MORDOR_TEST", null);
            Mdata1.LoadFrom(game); RaceData.LoadFrom(game); GuildData.LoadFrom(game);

            open = new OptionsWindow(new GameOptions(), game);
            open.Show(); Pump();
            var box = Choice(open);
            Check("no copy: the game's own files alone, greyed", $"{Items(box)} {box?.SelectedIndex} {box?.IsEnabled}", "The game's own files 0 False");
            open.Close(); Pump(); open = null;

            // a copy made as the player makes one: a folder under gamedata/ and the files copied into it
            string copyDir = new SaveFolder(saves).GameDataCopyDir("Hard mode");
            Directory.CreateDirectory(copyDir);
            foreach (string f in GameDataCopy.Files) File.Copy(GameFiles.RealDataFile(game, f), Path.Combine(copyDir, f));
            open = new OptionsWindow(new GameOptions(), game);
            open.Show(); Pump();
            box = Choice(open);
            Check("a copy made: offered after the game's own files, which stay chosen", $"{Items(box)} {box?.SelectedIndex} {box?.IsEnabled}", "The game's own files|Hard mode 0 True");
            if (box != null) box.SelectedIndex = 1;
            Pump();
            open.Close(); Pump(); open = null;
            Check("... picked and cancelled: nothing written", $"'{GameDataCopy.Chosen(saves)}' {GameFiles.DataFile(game, "MDATA3.MDR") == GameFiles.RealDataFile(game, "MDATA3.MDR")}", "'' True");

            open = new OptionsWindow(new GameOptions(), game);
            open.Show(); Pump();
            box = Choice(open);
            if (box != null) box.SelectedIndex = 1;
            Pump();
            Ok(open);
            Check("... picked and OK: the setting names it, DataFile answers it, the title is told to reload",
                  $"'{GameDataCopy.Chosen(saves)}' {GameFiles.DataFile(game, "MDATA3.MDR") == Path.Combine(new SaveFolder(saves).GameDataCopyDir("Hard mode"), "MDATA3.MDR")} {open.GameDataChanged}",
                  "'Hard mode' True True");
            open = null;

            open = new OptionsWindow(new GameOptions(), game, inGame: true);
            open.Show(); Pump();
            box = Choice(open);
            Check("in a game: the copy shown chosen, greyed", $"{box?.SelectedIndex} {box?.IsEnabled}", "1 False");
            Ok(open);
            Check("... and OK there changes nothing", $"'{GameDataCopy.Chosen(saves)}' {open.GameDataChanged}", "'Hard mode' False");
            open = null;

            open = new OptionsWindow(new GameOptions(), game);
            open.Show(); Pump();
            box = Choice(open);
            if (box != null) box.SelectedIndex = 0;
            Pump();
            Ok(open);
            Check("the game's own files chosen back with OK", $"'{GameDataCopy.Chosen(saves)}' {GameFiles.DataFile(game, "MDATA3.MDR") == GameFiles.RealDataFile(game, "MDATA3.MDR")}", "'' True");
            open = null;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"  FAIL  the Game Data choice threw {ex.GetType().Name}: {ex.Message}");
            _failed++;
        }
        finally
        {
            try { open?.Close(); Pump(); } catch { }
            Environment.SetEnvironmentVariable(Saves.EnvDir, savesWas);
            Environment.SetEnvironmentVariable("MORDOR_TEST", testWas);
            try { Directory.Delete(root, true); } catch { }
        }
        return _failed;
    }
}
