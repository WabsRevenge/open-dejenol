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
using Mordor.Core.Storage.Tool;

/// <summary>
/// The title on a saves folder this version must not play (docs/design/SAVES-0.2.md 7.1, 10.2), with
/// the real TitleWindow and the app's own start-up gate (App.RefusesSaves):
/// <list type="bullet">
/// <item>a 0.1 folder - the permanent 0.1.8 fixture, unpacked, on the invented FixtureGame whose
/// tables its characters are of - is refused by the app's start (no journal, no mods);</item>
/// <item>a 0.2 folder with a 0.1 file beside it is refused too, and the title says so and closes,
/// the folder exactly as it was: every file's bytes, size and time, and no file or folder added;</item>
/// <item>the 0.1 folder at the title is converted in place without asking, one box says the saves were
/// upgraded and what was left where it was, the characters it could not convert cleanly stay 0.1 files,
/// and the start then stops on them in one box naming them, writing nothing more;</item>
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

            // ---- a 0.1 character's file copied into a 0.2 world's characters/ (owner, 2026-11-29): the start stops on it, nothing written
            string copied = Directory.CreateDirectory(Path.Combine(root, "copied")).FullName;
            File.WriteAllText(new SaveFolder(copied).FormatFile, "{\"Format\":2,\"WrittenBy\":\"other\"}");
            Directory.CreateDirectory(new SaveFolder(copied).CharactersDir);
            File.Copy(Path.Combine(v01, "Brenna.json"), Path.Combine(new SaveFolder(copied).CharactersDir, "Brenna.json"));
            string copiedBefore = TreeState(copied);
            Environment.SetEnvironmentVariable(Saves.EnvDir, copied);
            Check("a 0.1 character's file in a 0.2 world's characters/: refused at the start (no journal, no mods)", App.RefusesSaves(fixtureGame), true);
            (said, buttons) = TitleAsk(opened, "Saves", "Close");
            Check("the title names her as a v0.1 character, says to open the game editor, and closes",
                  said.Contains("This character needs to be fixed before OpenDejenol can start: Brenna (v0.1).")
                  && said.Contains("Open the game editor to fix it, then start OpenDejenol again. OpenDejenol will close now."), true);
            Check("... two buttons: Open game editor, and Close", buttons, $"{TitleWindow.OpenEditorButton},Close");
            Check("... Close: the folder exactly as it was, no lock taken", $"{TreeState(copied) == copiedBefore} {WorldLock.Held == null}", "True True");
            SafeFile.ClearRefused();
            // Open game editor: the editor started on this world and told to wait for the game, the game closing; nothing is started here
            // (the start is caught: a stand-in editor beside a stand-in game folder)
            string fakeBase = Directory.CreateDirectory(Path.Combine(root, "editor-beside")).FullName;
            File.WriteAllText(Path.Combine(fakeBase, SaveToolLaunch.ProgramFile(SaveToolLaunch.ToolName, OperatingSystem.IsWindows())), "");
            string baseWas = GameEditorLaunch.BaseDir;
            var starterWas = GameEditorLaunch.Starter;
            System.Diagnostics.ProcessStartInfo? started = null;
            GameEditorLaunch.BaseDir = fakeBase;
            GameEditorLaunch.Starter = s => { started = s; return true; };
            try { (said, buttons) = TitleAsk(opened, "Saves", TitleWindow.OpenEditorButton); WaitFor(() => started != null, 10); }
            finally { GameEditorLaunch.BaseDir = baseWas; GameEditorLaunch.Starter = starterWas; }
            Check("... Open game editor: the editor beside the game started on this world, told to wait for this process",
                  started == null ? "none" : $"{Path.GetFileName(started.FileName)} {string.Join(" ", started.ArgumentList)}",
                  $"{SaveToolLaunch.ProgramFile(SaveToolLaunch.ToolName, OperatingSystem.IsWindows())} {SaveToolLaunch.WorldOption} {copied} {SaveToolLaunch.WaitOption} {Environment.ProcessId}");
            Check("... the folder exactly as it was, no lock taken", $"{TreeState(copied) == copiedBefore} {WorldLock.Held == null}", "True True");
            SafeFile.ClearRefused();

            // ---- the 0.1 folder at the start: converted without asking, then the menu's box about the held-back characters
            string conv = Directory.CreateDirectory(Path.Combine(root, "convert")).FullName;
            Unpack(zip, conv);
            Environment.SetEnvironmentVariable(Saves.EnvDir, conv);
            Check("a second 0.1 folder refused at the start, for the title to convert", App.RefusesSaves(fixtureGame), true);
            ConvertThroughTitle(opened, conv);
            SaveJournal.Detach();
            WorldLock.ReleaseForGame();
            // the rest of the path end to end, on the fixture game's tables still: the tool upgrades, the game plays on
            EndToEnd(conv, opened);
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
    /// on this file system its bob.json and Bob.json are one file, so Bob is no twin): the game
    /// closed and the world free, the game editor's library upgrades the 0.1 character Sa"ra (whose
    /// name has a character names may not have) as Sara (no backup taken), and the other three;
    /// the game then starts on the folder, and lists and
    /// loads her; her save appends a record with its cause; a daily backup is taken at a save point and
    /// compacts her log to one line naming it; the game's next save goes on from there; and the tool's
    /// history shows every record from her upgrade on, reading the ones before the compaction from
    /// that backup. Run with the fixture game's tables still read.
    /// </summary>
    static void EndToEnd(string dir, List<Window> opened)
    {
        CharacterFiles.ForgetAll();
        // the game has closed; the game editor is a program of its own, which writes there
        SafeFile.ClearRefused();
        string id;
        using (var tool = Mordor.Core.Storage.Tool.ToolWorld.Open(dir, new Mordor.Core.Storage.Tool.ToolOptions { By = "Game Editor check" }))
        {
            Check("end to end: the game editor opens the world the title converted, read-write (the game has let it go)", $"{tool.Kind} {tool.ReadOnly}", "V02 False");
            tool.GameData = Mordor.Core.Storage.Tool.ToolGameData.Load(TitleWindow.GameDir);
            var sara = tool.Characters.FirstOrDefault(c => c.Name == "Sa\"ra");
            if (sara == null) { Fail("end to end: no Sa\"ra among the tool's characters"); return; }
            Check("... Sa\"ra is there as her 0.1 file, a v0.1 character", $"{sara.Id} {sara.Version} {sara.StatusText}", "Sara.json v0.1 v0.1");
            Check("... her own name the rules refuse: the upgrade asks a new one", tool.CheckName(sara.Id, sara.Name).Ok, false);
            var upgraded = tool.Upgrade(sara.Id, "Sara");
            Check("... upgraded as Sara through the tool's API: a 0.2 log of one record, no backup taken (the player takes one), her 0.1 file gone",
                  $"{upgraded.Ok} {upgraded.Seq} {upgraded.Backup == null} {File.Exists(Path.Combine(new SaveFolder(dir).CharactersDir, "Sara.json"))}",
                  "True 0 True False");
            id = upgraded.NewId ?? "";
            // the other three the start stops on, upgraded too: two with new names, kaizen with its own
            foreach (var (file, name) in new[] { ("Ze​ro.json", (string?)"Zero"), ("Abcdefghijklmnopqrstuvwxyzabcde.json", "Abcdefghij"), ("kaizen.json", null) })
            {
                var r = tool.Upgrade(file, name);
                if (!r.Ok) Fail($"end to end: {file} not upgraded: {r.Text}");
            }
            Check("... the tool lists every character OK now", string.Join(",", tool.Characters.Where(c => c.Status != Mordor.Core.Storage.Tool.ToolCharacterStatus.Ok).Select(c => c.Name)), "");
        }
        string log = new SaveFolder(dir).CharacterFile(id);

        // the game: it starts now, and lists, loads and saves her with a cause
        Check("... the game's start no longer refuses the folder", App.RefusesSaves(TitleWindow.GameDir), false);
        var title = new TitleWindow();
        title.Show();
        WaitFor(() => WorldLock.Held != null || opened.Any(w => w.IsVisible && w.Title == "Saves"), 30);
        Check("... the title starts on it: the world taken, no box stopping it", $"{WorldLock.Held != null} {opened.Any(w => w.IsVisible && w.Title == "Saves")}", "True False");
        CloseAll(opened);
        SaveJournal.Detach();
        WorldLock.ReleaseForGame();
        CharacterFiles.ForgetAll();
        var ch = Roster.Saved(dir).Select(p => p.Ch).FirstOrDefault(c => c.Id == id);
        SaveRecovery.TakeNotices();
        Check("... the game lists her and loads her by her new name, not held back", $"{ch?.Name} {CharacterFiles.IsHeldBack(id)}", "Sara False");
        if (ch == null) return;
        ch.Kills++;
        ch.Save(dir, SaveCause.FightWon);
        var read = Mordor.Core.Storage.Log.LogReader.Read(File.ReadAllBytes(log), id);
        Check("... her save appends a record with its cause", $"{read.Ok} {read.Entries.Count} {read.Entries[^1].Cause}", $"True 2 {SaveCause.FightWon}");

        // a save point a day and more after the start's backup: the daily backup, then the compaction
        var daily = WorldBackups.AtSavePoint(dir, DateTime.Now.AddDays(2));
        var compacted = Mordor.Core.Storage.Log.LogReader.Read(File.ReadAllBytes(log), id);
        Check("... a daily backup taken at a save point, her log compacted against it",
              $"{daily.Outcome} {daily.Compacted.Contains(id)} {WorldBackups.Verify(daily.Backup?.Path ?? "") ?? "sound"}", "Taken True sound");
        Check("... to one line, cause \"compacted\", its history naming that backup, at the seq it had",
              $"{compacted.Entries.Count} {compacted.Entries[0].Cause} {compacted.Entries[0].History == daily.Backup?.Name} {compacted.Seq}",
              $"1 {SaveCause.Compacted} True 1");
        ch.Kills++;
        ch.Save(dir, SaveCause.ArrivalInTown);
        var after = Mordor.Core.Storage.Log.LogReader.Read(File.ReadAllBytes(log), id);
        Check("... and the game's next save goes on from it", $"{after.Ok} {after.Entries.Count} {after.Seq} {after.Entries[^1].Cause}", $"True 2 2 {SaveCause.ArrivalInTown}");

        // the tool's history: every record, the ones before the compaction read from the daily backup
        CharacterFiles.ForgetAll();
        using (var tool = Mordor.Core.Storage.Tool.ToolWorld.Open(dir, new Mordor.Core.Storage.Tool.ToolOptions { ReadOnly = true }))
        {
            var h = tool.History(id);
            Check("... the tool's history: every record from her upgrade on, read through the backup",
                  h == null ? "none" : string.Join(" | ", h.Records.Select(r => $"{r.Seq} {r.Entry.Cause}{(r.Entry.Detail is string d && r.Entry.Cause == SaveCause.EditedInSaveTool ? " " + d : "")}")) + $" | from {string.Join(",", h?.FromBackups ?? Array.Empty<string>())}",
                  $"0 {SaveCause.ConvertedFrom01} | 1 {SaveCause.FightWon} | 2 {SaveCause.ArrivalInTown} | from {daily.Backup?.Name}");
            Check("... her first record: converted from 0.1, the detail her 0.1 file, Sara.json, her name Sara",
                  $"{h?.Records.FirstOrDefault()?.Entry.Detail} {h?.StateText(0)?.Contains("\"Name\": \"Sara\"")}", "Sara.json True");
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
    /// naming 0.1-files and the player's entries left where they were, then the box the start stops on,
    /// naming the four characters left as 0.1 files, and the game closing, writing nothing more.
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
        Check("... the characters it could not convert cleanly left as their 0.1 files in characters/ (Sa\"ra's among them)",
              string.Join(",", Directory.GetFiles(new SaveFolder(dir).CharactersDir, "*.json").Select(Path.GetFileName).Order(StringComparer.Ordinal)),
              "Abcdefghijklmnopqrstuvwxyzabcde.json,Sara.json,Ze​ro.json,kaizen.json");
        string converted = TreeState(dir, without: SaveFolder.LockName);
        Press(done, "OK");
        // then the start stops on them: one box, naming them, and the game closes, writing nothing
        Window? refused = null;
        WaitFor(() => (refused = opened.LastOrDefault(w => w.IsVisible && w.Title == "Saves" && w != done)) != null, 30);
        if (refused == null) { Fail("no box came up naming the characters the start stops on"); CloseAll(opened); return; }
        var (stops, stopButtons) = Read(refused);
        Check("the start stops: one box names the four 0.1 characters, Sa\"ra among them, and says to open the game editor",
              stops.Contains("These characters need to be fixed before OpenDejenol can start: ") && stops.Contains("Sa\"ra (v0.1)") && stops.Contains("Ze<U+200B>ro (v0.1)")
              && stops.Contains("Abcdefghijklmnopqrstuvwxyzabcde (v0.1)") && stops.Contains("kaizen (v0.1)")
              && stops.Contains("Open the game editor to fix them, then start OpenDejenol again. OpenDejenol will close now."), true);
        Check("... two buttons: Open game editor, and Close", stopButtons, $"{TitleWindow.OpenEditorButton},Close");
        Press(refused, "Close");
        Pump();
        Check("... the lock let go, nothing else written after the conversion", $"{WorldLock.Held == null} {TreeState(dir, without: SaveFolder.LockName) == converted}", "True True");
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
    static string TreeState(string dir, string? without = null) =>
        string.Join("\n", Directory.GetFileSystemEntries(dir, "*", SearchOption.AllDirectories).Where(p => without == null || Path.GetFileName(p) != without)
            .OrderBy(p => p, StringComparer.Ordinal).Select(p =>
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
