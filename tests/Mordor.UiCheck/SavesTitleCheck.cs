using System.IO.Compression;
using System.Security.Cryptography;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Mordor.App;
using Mordor.Core;
using Mordor.Core.Storage;

/// <summary>
/// The title on a saves folder this version must not play (docs/design/SAVES-0.2.md 7.1, 10.2), with
/// the real TitleWindow and the app's own start-up gate (App.RefusesSaves):
/// <list type="bullet">
/// <item>a 0.1 folder - the permanent 0.1.8 fixture, unpacked, on the invented FixtureGame whose
/// tables its characters are of - is refused by the app's start (no journal, no mods);</item>
/// <item>a 0.2 folder with a 0.1 file beside it is refused too, and the title says so and closes,
/// the folder exactly as it was: every file's bytes, size and time, and no file or folder added;</item>
/// <item>the 0.1 folder at the title is converted in place without asking, one box says the saves were
/// upgraded and what was left where it was, and the menu then shows the one box naming the characters
/// held back for the Save Tool;</item>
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
        Console.WriteLine("\nthe title on saves it cannot play as they are: a 0.1 folder (converted without asking), 0.1 files beside 0.2 saves, a world open in another game:");
        _failed = 0;
        string root = Path.Combine(Path.GetTempPath(), "mordor-uicheck-savestitle-" + Guid.NewGuid().ToString("N"));
        string? savesWas = Environment.GetEnvironmentVariable(Saves.EnvDir);
        string gameWas = TitleWindow.GameDir;
        var runningWas = WorldLock.IsRunning;
        var hostWas = Mordor.Modding.ModHost.Active;
        var modTagWas = Saves.ModTag;
        string? modsWas = Environment.GetEnvironmentVariable("MORDOR_MODS");
        var opened = new List<Window>();
        using var watch = Window.WindowOpenedEvent.AddClassHandler<Window>((w, _) => opened.Add(w));
        try
        {
            // the fixture's characters are of the invented FixtureGame's races and guilds: the title reads its tables
            string fixtureGame = Path.Combine(root, "game");
            FixtureGame.Write(fixtureGame);
            Mdata1.LoadFrom(fixtureGame); RaceData.LoadFrom(fixtureGame); GuildData.LoadFrom(fixtureGame);
            TitleWindow.GameDir = fixtureGame;
            WorldLock.ReleaseForGame();
            // no mod is found from the scratch game (App.SavesReady starts the mods after a conversion)
            Environment.SetEnvironmentVariable("MORDOR_MODS", Directory.CreateDirectory(Path.Combine(root, "no-mods")).FullName);

            // ---- a 0.1 folder: the 0.1.8 fixture, unpacked (one of the case twins left out, as Windows must)
            string v01 = Directory.CreateDirectory(Path.Combine(root, "v01")).FullName;
            string? zip = Fixture("saves-0.1.8.zip");
            if (zip == null) return Fail("the 0.1.8 fixture (tests/fixtures/saves-0.1.8.zip) is not to be found");
            Unpack(zip, v01);
            Environment.SetEnvironmentVariable(Saves.EnvDir, v01);
            Check("the folder is told as 0.1's", new SaveFolder(v01).Detect(), SaveFolder.Kind.V01);
            Check("the app's start refuses it: no journal, no mods (App.RefusesSaves)", App.RefusesSaves(fixtureGame), true);
            SafeFile.ClearRefused();

            // ---- 0.1 progress files beside a 0.2 world (7.5): the start refuses it, the title says so and closes, nothing changed
            string mixed = Directory.CreateDirectory(Path.Combine(root, "mixed")).FullName;
            File.WriteAllText(new SaveFolder(mixed).FormatFile, "{\"Format\":2,\"WrittenBy\":\"other\"}");
            File.Copy(Path.Combine(v01, "roster.json"), Path.Combine(mixed, "roster.json"));
            string mixedBefore = TreeState(mixed);
            Environment.SetEnvironmentVariable(Saves.EnvDir, mixed);
            Check("0.1 files beside 0.2 saves: Mixed, refused at the start (no journal, no mods)",
                  $"{Converter.Survey(mixed)} {App.RefusesSaves(fixtureGame)}", "Mixed True");
            var (said, buttons) = TitleAsk(opened, "Saves", "OK");
            Check("the title says the folder has saves in both formats, names the 0.1 files, and closes",
                  said.Contains("saves in both the 0.1 format and the 0.2 format") && said.Contains("0.1 files: roster.json") && said.Contains("OpenDejenol will close now"), true);
            Check("... one button, OK", buttons, "OK");
            Check("... the folder exactly as it was, no lock taken", $"{TreeState(mixed) == mixedBefore} {WorldLock.Held == null}", "True True");
            SafeFile.ClearRefused();

            // ---- the 0.1 folder at the start: converted without asking, then the menu's box about the held-back characters
            string conv = Directory.CreateDirectory(Path.Combine(root, "convert")).FullName;
            Unpack(zip, conv);
            Environment.SetEnvironmentVariable(Saves.EnvDir, conv);
            Check("a second 0.1 folder refused at the start, for the title to convert", App.RefusesSaves(fixtureGame), true);
            ConvertThroughTitle(opened, conv);
            SaveJournal.Detach();
            WorldLock.ReleaseForGame();
            // the rest of the path end to end, on the fixture game's tables still: the tool renames, the game plays on
            EndToEnd(conv);
            SafeFile.ClearRefused();
            Mdata1.LoadFrom(game); RaceData.LoadFrom(game); GuildData.LoadFrom(game);
            TitleWindow.GameDir = game;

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
            SaveJournal.Detach();
            Mordor.Modding.ModHost.Active = hostWas;
            Saves.ModTag = modTagWas;
            Environment.SetEnvironmentVariable("MORDOR_MODS", modsWas);
            Mdata1.LoadFrom(game); RaceData.LoadFrom(game); GuildData.LoadFrom(game);
            WorldLock.IsRunning = runningWas;
            WorldLock.ReleaseForGame();
            SafeFile.ClearRefused();
            TitleWindow.GameDir = gameWas;
            Environment.SetEnvironmentVariable(Saves.EnvDir, savesWas);
            if (Path.GetFileName(root).StartsWith("mordor-uicheck-savestitle-", StringComparison.Ordinal))
                try { Directory.Delete(root, true); } catch { }
        }
        Console.WriteLine(_failed == 0 ? "  the title converted a 0.1 folder without asking, refused 0.1 files beside 0.2 saves and a world open elsewhere, changing nothing it should not" : $"  {_failed} title check(s) FAILED");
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

    /// <summary>A TitleWindow opened, its first box with this title read, the button <paramref name="press"/> pressed, the windows closed; the box's text and its buttons.</summary>
    static (string Text, string Buttons) TitleAsk(List<Window> opened, string boxTitle, string press)
    {
        var title = new TitleWindow();
        title.Show();
        Window? box = null;
        WaitFor(() => (box = opened.LastOrDefault(w => w.IsVisible && w.Title == boxTitle)) != null, 15);
        if (box == null) { Fail($"no \"{boxTitle}\" box came up"); CloseAll(opened); return ("", ""); }
        var (text, buttons) = Read(box);
        Press(box, press);
        Pump();
        CloseAll(opened);
        return (text, buttons);
    }


    /// <summary>
    /// The whole 0.2 saves path, end to end, on the folder the title just converted (the 0.1.8 fixture;
    /// on this file system its bob.json and Bob.json are one file, so Bob is not held back): the game
    /// closed and the world free, the Save Tool's library renames a held-back character (Sa"ra, whose
    /// name has a character names may not have) after its before-edit backup; the game then lists and
    /// loads her; her save appends a record with its cause; a daily backup is taken at a save point and
    /// compacts her log to one line naming it; the game's next save goes on from there; and the tool's
    /// history shows every record, the rename among them, reading the ones before the compaction from
    /// that backup. Run with the fixture game's tables still read.
    /// </summary>
    static void EndToEnd(string dir)
    {
        CharacterFiles.ForgetAll();
        string id;
        using (var tool = Mordor.Core.Storage.Tool.ToolWorld.Open(dir, new Mordor.Core.Storage.Tool.ToolOptions { By = "Save Tool check" }))
        {
            Check("end to end: the Save Tool opens the world the title converted, read-write (the game has let it go)", $"{tool.Kind} {tool.ReadOnly}", "V02 False");
            var sara = tool.Characters.FirstOrDefault(c => c.Name == "Sa\"ra");
            if (sara == null) { Fail("end to end: no Sa\"ra among the tool's characters"); return; }
            id = sara.Id;
            Check("... Sa\"ra waits there for a new name", sara.Status, Mordor.Core.Storage.Tool.ToolCharacterStatus.NeedsRename);
            var renamed = tool.Rename(id, "Sara", rewriteReferences: true);
            Check("... renamed Sara through the tool's API: one record, after a before-edit backup",
                  $"{renamed.Ok} {renamed.Seq} {Path.GetFileName(renamed.Backup ?? "").StartsWith("before-edit-", StringComparison.Ordinal)}", "True 1 True");
        }
        string log = new SaveFolder(dir).CharacterFile(id);

        // the game: listed, loaded, saved with a cause
        CharacterFiles.ForgetAll();
        var ch = Roster.Saved(dir).Select(p => p.Ch).FirstOrDefault(c => c.Id == id);
        SaveRecovery.TakeNotices();
        Check("... the game lists her and loads her by her new name, no longer held back", $"{ch?.Name} {CharacterFiles.IsHeldBack(id)}", "Sara False");
        if (ch == null) return;
        ch.Kills++;
        ch.Save(dir, SaveCause.FightWon);
        var read = Mordor.Core.Storage.Log.LogReader.Read(File.ReadAllBytes(log), id);
        Check("... her save appends a record with its cause", $"{read.Ok} {read.Entries.Count} {read.Entries[^1].Cause}", $"True 3 {SaveCause.FightWon}");

        // a save point a day and more after the start's backup: the daily backup, then the compaction
        var daily = WorldBackups.AtSavePoint(dir, DateTime.Now.AddDays(2));
        var compacted = Mordor.Core.Storage.Log.LogReader.Read(File.ReadAllBytes(log), id);
        Check("... a daily backup taken at a save point, her log compacted against it",
              $"{daily.Outcome} {daily.Compacted.Contains(id)} {WorldBackups.Verify(daily.Backup?.Path ?? "") ?? "sound"}", "Taken True sound");
        Check("... to one line, cause \"compacted\", its history naming that backup, at the seq it had",
              $"{compacted.Entries.Count} {compacted.Entries[0].Cause} {compacted.Entries[0].History == daily.Backup?.Name} {compacted.Seq}",
              $"1 {SaveCause.Compacted} True 2");
        ch.Kills++;
        ch.Save(dir, SaveCause.ArrivalInTown);
        var after = Mordor.Core.Storage.Log.LogReader.Read(File.ReadAllBytes(log), id);
        Check("... and the game's next save goes on from it", $"{after.Ok} {after.Entries.Count} {after.Seq} {after.Entries[^1].Cause}", $"True 2 3 {SaveCause.ArrivalInTown}");

        // the tool's history: every record, the ones before the compaction read from the daily backup
        CharacterFiles.ForgetAll();
        using (var tool = Mordor.Core.Storage.Tool.ToolWorld.Open(dir, new Mordor.Core.Storage.Tool.ToolOptions { ReadOnly = true }))
        {
            var h = tool.History(id);
            Check("... the tool's history: every record from her conversion on, the rename among them, read through the backup",
                  h == null ? "none" : string.Join(" | ", h.Records.Select(r => $"{r.Seq} {r.Entry.Cause}{(r.Entry.Detail is string d && r.Entry.Cause == SaveCause.EditedInSaveTool ? " " + d : "")}")) + $" | from {string.Join(",", h?.FromBackups ?? Array.Empty<string>())}",
                  $"0 {SaveCause.ConvertedFrom01} | 1 {SaveCause.EditedInSaveTool} renamed | 2 {SaveCause.FightWon} | 3 {SaveCause.ArrivalInTown} | from {daily.Backup?.Name}");
            Check("... the rename's change: the name, from Sa\"ra to Sara",
                  h?.Records.FirstOrDefault(r => r.Seq == 1)?.Changes.FirstOrDefault(c => c.Field == "Name")?.ToString(), "Name: \"Sa\\\"ra\" -> \"Sara\"");
        }
        CharacterFiles.ForgetAll();
    }
    static (string Text, string Buttons) Read(Window box) =>
        (string.Join("\n", box.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).Where(t => !string.IsNullOrWhiteSpace(t))),
         string.Join(",", box.GetVisualDescendants().OfType<Button>().Select(ButtonText).Where(t => t != "")));

    static void Press(Window box, string caption)
    {
        var b = box.GetVisualDescendants().OfType<Button>().FirstOrDefault(x => ButtonText(x) == caption);
        if (b != null) b.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        else { Fail($"the box \"{box.Title}\" has no {caption} button"); box.Close(); }
    }

    /// <summary>
    /// The unpacked 0.1.8 fixture at the start: converted in place without asking, the one box after it
    /// naming 0.1-files and the player's entries left where they were, and then at the menu
    /// the one box about the characters held back for the Save Tool.
    /// </summary>
    static void ConvertThroughTitle(List<Window> opened, string dir)
    {
        var title = new TitleWindow();
        title.Show();
        Window? done = null;
        WaitFor(() => (done = opened.LastOrDefault(w => w.IsVisible && w.Title == "Saves")) != null, 90);
        if (done == null) { Fail("no box came up after the conversion"); CloseAll(opened); return; }
        var (said, doneButtons) = Read(done);
        Check("converted without asking: the one box says the saves were upgraded, the 0.1 files kept in 0.1-files, and what was left where it was",
              said.Contains("Your save files have been upgraded from the OpenDejenol 0.1 format to the 0.2 format.") && said.Contains("0.1-files folder")
              && said.Contains("Left where they were, as they are not files 0.1 wrote: BACKUP-OLD, notes.txt, thirdparty.json."), true);
        Check("... one button, OK", doneButtons, "OK");
        Check("... and the folder is a 0.2 world, the 0.1 files in 0.1-files, the game holding its lock",
              $"{Converter.Survey(dir)} {Directory.Exists(Path.Combine(dir, Converter.LegacyFilesName))} {File.Exists(Path.Combine(dir, Converter.LegacyFilesName, "roster.json"))} {WorldLock.Read(dir)?.Pid == Environment.ProcessId}",
              "World True True True");
        Press(done, "OK");
        // on to the menu: its boxes answered until the save notices say who is held back
        var notices = new List<string>();
        var answered = new HashSet<Window> { done };
        WaitFor(() =>
        {
            var box = opened.LastOrDefault(w => w.IsVisible && w is not TitleWindow && !answered.Contains(w));
            if (box == null) return false;
            answered.Add(box);
            if (box.Title == "Save File") notices.Add(Read(box).Text);
            Press(box, "OK");
            return notices.Any(n => n.Contains("need a new name"));
        }, 30);
        string held = notices.FirstOrDefault(n => n.Contains("need a new name")) ?? "";
        Check("at the menu, one box: 3 characters need a new name, named, and the Save Tool to rename them",
              held.Contains("3 characters need a new name before they can be played: ") && held.Contains("Sa\"ra") && held.Contains("Ze<U+200B>ro")
              && held.Contains("Abcdefghijklmnopqrstuvwxyzabcde") && held.Contains("Open the OpenDejenol Save Tool to rename them."), true);
        Check("... and in the same box the character to be looked at",
              held.Contains("1 character needs to be looked at before it can be played: kaizen. Open the OpenDejenol Save Tool to review it."), true);
        CloseAll(opened);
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
