using System.IO.Compression;
using System.Security.Cryptography;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Mordor.App;
using Mordor.Core;

/// <summary>
/// The title on a saves folder this version must not play (docs/design/SAVES-0.2.md 7.1, 10.2), with
/// the real TitleWindow and the app's own start-up gate (App.RefusesSaves):
/// <list type="bullet">
/// <item>a 0.1 folder - the permanent 0.1.8 fixture, unpacked - is refused with the box saying the
/// saves are from 0.1 and the conversion is to come, and is left exactly as it was: every file's
/// bytes, size and time, and no file or folder added (no journal, no logs/, no lock, no marker);</item>
/// <item>a 0.2 world another game has open (its world.lock, a live process on this machine) is
/// refused with the box naming that game, and left as it was too.</item>
/// </list>
/// Only scratch folders.
/// </summary>
static class SavesTitleCheck
{
    static int _failed;

    public static int Run(string game)
    {
        Console.WriteLine("\nthe title on saves it must not play: a 0.1 folder, a world open in another game:");
        _failed = 0;
        string root = Path.Combine(Path.GetTempPath(), "mordor-uicheck-savestitle-" + Guid.NewGuid().ToString("N"));
        string? savesWas = Environment.GetEnvironmentVariable(Saves.EnvDir);
        string gameWas = TitleWindow.GameDir;
        var runningWas = WorldLock.IsRunning;
        var opened = new List<Window>();
        using var watch = Window.WindowOpenedEvent.AddClassHandler<Window>((w, _) => opened.Add(w));
        try
        {
            Mdata1.LoadFrom(game); RaceData.LoadFrom(game); GuildData.LoadFrom(game);
            TitleWindow.GameDir = game;
            WorldLock.ReleaseForGame();

            // ---- a 0.1 folder: the 0.1.8 fixture, unpacked (one of the case twins left out, as Windows must)
            string v01 = Directory.CreateDirectory(Path.Combine(root, "v01")).FullName;
            string? zip = Fixture("saves-0.1.8.zip");
            if (zip == null) return Fail("the 0.1.8 fixture (tests/fixtures/saves-0.1.8.zip) is not to be found");
            Unpack(zip, v01);
            string before = TreeState(v01);
            Environment.SetEnvironmentVariable(Saves.EnvDir, v01);
            Check("the folder is told as 0.1's", new SaveFolder(v01).Detect(), SaveFolder.Kind.V01);
            Check("the app's start refuses it: no journal, no mods (App.RefusesSaves)", App.RefusesSaves(game), true);
            string said = TitleBox(opened, "Saves");
            Check("the title says the saves are from 0.1 and the conversion is to come, and changes nothing",
                  said.Contains("Your saves are from OpenDejenol 0.1") && said.Contains("not ready yet") && said.Contains("Nothing has been changed"), true);
            Check("... the folder exactly as it was: every file's bytes, size and time, nothing added", TreeState(v01) == before, true);
            Check("... no world.lock, no logs/, no config/, no marker of 0.2",
                  $"{File.Exists(new SaveFolder(v01).LockFile)} {Directory.Exists(new SaveFolder(v01).LogsDir)} {Directory.Exists(new SaveFolder(v01).ConfigDir)} {SaveFormat.Read(v01).Format}",
                  "False False False 1");
            SafeFile.ClearRefused();

            // ---- a 0.2 world another game has open: its lock, a live process of this machine
            string open = Directory.CreateDirectory(Path.Combine(root, "open")).FullName;
            File.WriteAllText(new SaveFolder(open).FormatFile, "{\"Format\":2,\"WrittenBy\":\"other\"}");
            const int OtherPid = 424242;
            var other = new WorldLock.Holder(OtherPid, Environment.MachineName, DateTime.UtcNow.AddMinutes(-30), DateTime.UtcNow.AddSeconds(-20));
            File.WriteAllText(new SaveFolder(open).LockFile, System.Text.Json.JsonSerializer.Serialize(other));
            WorldLock.IsRunning = (pid, _) => pid == OtherPid;
            string openBefore = TreeState(open);
            Environment.SetEnvironmentVariable(Saves.EnvDir, open);
            Check("a world another game has open is not refused at the start: it is the title's lock that stops it", App.RefusesSaves(game), false);
            said = TitleBox(opened, "Saves");
            Check("the title says the saves are open in another OpenDejenol, which one, and that nothing changed",
                  said.Contains("open in another OpenDejenol") && said.Contains($"process {OtherPid} on {Environment.MachineName}") && said.Contains("Nothing has been changed"), true);
            Check("... the folder as it was, the other game's lock untouched", TreeState(open) == openBefore, true);
            Check("... and this game holds no lock", WorldLock.Held, null);

            // ---- the same world once the other game has gone: taken, the lock this game's
            WorldLock.IsRunning = (_, _) => false;
            var title = new TitleWindow();
            title.Show();
            WaitFor(() => WorldLock.Held != null, 10);
            Check("the other game gone (its process not running): the world is taken, the lock this process's",
                  WorldLock.Read(open)?.Pid == Environment.ProcessId, true);
            CloseAll(opened);
            WorldLock.ReleaseForGame();
            Check("... and let go, the lock gone", File.Exists(new SaveFolder(open).LockFile), false);
        }
        catch (Exception ex) { Fail("the checks could not be driven: " + (ex.InnerException ?? ex)); }
        finally
        {
            CloseAll(opened);
            WorldLock.IsRunning = runningWas;
            WorldLock.ReleaseForGame();
            SafeFile.ClearRefused();
            TitleWindow.GameDir = gameWas;
            Environment.SetEnvironmentVariable(Saves.EnvDir, savesWas);
            if (Path.GetFileName(root).StartsWith("mordor-uicheck-savestitle-", StringComparison.Ordinal))
                try { Directory.Delete(root, true); } catch { }
        }
        Console.WriteLine(_failed == 0 ? "  the title refused both, changing nothing" : $"  {_failed} title check(s) FAILED");
        return _failed;
    }

    /// <summary>A TitleWindow opened, its first box with this title read and answered OK, the window closed; the box's text.</summary>
    static string TitleBox(List<Window> opened, string boxTitle)
    {
        var title = new TitleWindow();
        title.Show();
        Window? box = null;
        WaitFor(() => (box = opened.LastOrDefault(w => w.IsVisible && w.Title == boxTitle)) != null, 15);
        if (box == null) { Fail($"no \"{boxTitle}\" box came up"); CloseAll(opened); return ""; }
        string text = string.Join("\n", box.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).Where(t => !string.IsNullOrWhiteSpace(t)));
        var ok = box.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => ButtonText(b) == "OK");
        if (ok != null) ok.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        else box.Close();
        Pump();
        CloseAll(opened);
        return text;
    }

    static string ButtonText(Button b)
    {
        string? s = b.Content switch
        {
            string t => t,
            AccessText t => t.Text,
            TextBlock t => t.Text,
            AccessCaption c => c.Text,
            _ => null,
        };
        return (s ?? "").Replace("_", "").Replace("&", "");
    }

    static void CloseAll(List<Window> opened)
    {
        foreach (var w in opened.ToArray().Reverse()) { try { if (w.IsVisible) w.Close(); } catch { } }
        Pump();
        opened.Clear();
    }

    /// <summary>Every file and folder under <paramref name="dir"/>: its path, and a file's size, time and SHA-256.</summary>
    static string TreeState(string dir) =>
        string.Join("\n", Directory.GetFileSystemEntries(dir, "*", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.Ordinal).Select(p =>
            File.Exists(p)
                ? $"{Path.GetRelativePath(dir, p)} {new FileInfo(p).Length} {File.GetLastWriteTimeUtc(p).Ticks} {Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(p)))}"
                : $"{Path.GetRelativePath(dir, p)}/"));

    /// <summary>The zip's entries into <paramref name="to"/>, a name already there in another case left out (a case twin).</summary>
    static void Unpack(string zip, string to)
    {
        using var z = ZipFile.OpenRead(zip);
        foreach (var e in z.Entries)
        {
            if (e.FullName.EndsWith('/')) { Directory.CreateDirectory(Path.Combine(to, e.FullName)); continue; }
            string dest = Path.Combine(to, e.FullName.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            if (Directory.GetFiles(Path.GetDirectoryName(dest)!).Any(f => string.Equals(Path.GetFileName(f), Path.GetFileName(dest), StringComparison.OrdinalIgnoreCase))) continue;
            e.ExtractToFile(dest);
        }
    }

    static string? Fixture(string name)
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
        {
            string p = Path.Combine(d.FullName, "tests", "fixtures", name);
            if (File.Exists(p)) return p;
        }
        return null;
    }

    static void Pump(int times = 6)
    {
        for (int i = 0; i < times; i++) { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
    }

    static bool WaitFor(Func<bool> done, double seconds)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            Pump(2);
            if (done()) return true;
            if (clock.Elapsed.TotalSeconds > seconds) return false;
            Thread.Sleep(5);
        }
    }

    static void Check(string what, object? got, object? want)
    {
        bool ok = Equals(got, want);
        Console.WriteLine($"  {(ok ? "ok  " : "FAIL")}  {what}{(ok ? "" : $": got {got}, want {want}")}");
        if (!ok) _failed++;
    }

    static int Fail(string what)
    {
        Console.WriteLine($"  FAIL  {what}");
        return ++_failed;
    }
}
