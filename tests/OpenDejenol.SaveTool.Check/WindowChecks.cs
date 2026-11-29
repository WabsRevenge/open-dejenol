using OpenDejenol.SaveTool;
using System.IO.Compression;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Mordor.Core;
using Mordor.Core.Storage.Tool;
using static SaveToolCheck.Checks;

namespace SaveToolCheck;

/// <summary>
/// The Save Tool's windows in Avalonia's headless platform, with the tool's own application (its
/// Fluent theme and accent): the main window on a 0.2 world, read-only on a locked one and on 0.1
/// saves; the rename box refusing and accepting, and renaming; the history of a character and of a
/// corrupted log, "as at" and Show file; the check's window; the convert box. Each drawn in
/// Light and in Dark, its ground held to the game's role colour, and saved as a PNG when asked.
/// </summary>
internal static class WindowChecks
{
    private static string? _shots;

    private static bool _setUp;

    /// <summary>The tool's application on Avalonia's headless platform, once per run.</summary>
    internal static void Setup()
    {
        if (_setUp) return;
        _setUp = true;
        AppBuilder.Configure<ToolApp>()
            .UseSkia()
            .UseHarfBuzz()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .WithInterFont()
            .SetupWithoutStarting();
    }

    internal static void Pump()
    {
        for (int i = 0; i < 6; i++) { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
    }

    /// <summary>The window drawn: its picture saved (when asked) and the colour at a point of its own ground.</summary>
    internal static Color? Shot(Window w, string name, Point? groundAt = null, string? into = null)
    {
        string? shots = into ?? _shots;
        Pump();
        using var frame = w.CaptureRenderedFrame();
        if (frame == null) { Fail($"{name}: drawn", "no frame was captured"); return null; }
        if (shots != null)
        {
            Directory.CreateDirectory(shots);
            frame.Save(Path.Combine(shots, name + ".png"), PngBitmapEncoderOptions.Default);
        }
        var at = groundAt ?? new Point(3, frame.PixelSize.Height - 3);
        return Pixel(frame, (int)at.X, (int)at.Y);
    }

    private static Color Pixel(WriteableBitmap bmp, int x, int y)
    {
        using var fb = bmp.Lock();
        var bytes = new byte[4];
        System.Runtime.InteropServices.Marshal.Copy(fb.Address + y * fb.RowBytes + x * 4, bytes, 0, 4);
        return fb.Format == PixelFormat.Rgba8888
            ? Color.FromArgb(bytes[3], bytes[0], bytes[1], bytes[2])
            : Color.FromArgb(bytes[3], bytes[2], bytes[1], bytes[0]);
    }

    internal static void Theme(string theme)
    {
        ToolPalette.Apply(theme);
        Pump();
    }

    internal static void Ground(string what, Color? got, string theme)
    {
        var want = ToolPalette.Values["Window"];
        Check($"{what}: drawn on the game's window ground in {theme}", got?.ToString(), (theme == "Light" ? want.Light : want.Dark).ToString());
    }

    public static void Run(string scratch, string? shots)
    {
        Section("the Save Tool's windows, headless, in Light and Dark (OpenDejenol.SaveTool)");
        _shots = shots;
        Setup();

        var tw = TestWorld.Make(Path.Combine(scratch, "window-world"));
        var main = new ToolMainWindow();
        main.OpenWorld(tw.Dir, ApiChecks.Options());
        main.Show();
        Pump();
        Check("the main window opens the world, read-write", (main.World?.Kind, main.World?.ReadOnly), ((WorldKind?)WorldKind.V02, (bool?)false));
        Check("...in the world's own theme (config/settings.ini: Light)", ToolPalette.IsLight, true);
        Check("...no read-only banner", main.Banner.IsVisible, false);
        var rows = main.CharacterList.ItemsSource!.Cast<ToolMainWindow.Row>().ToList();
        Check("...every character listed", rows.Count, 11);
        Check("...with its id, name, version and status", rows.Any(r => r.Id == tw.Id("Bob") && r.Name == "Bob" && r.Version == "v0.2" && r.Status == "Name clash"), true);
        Check("...and its records", rows.First(r => r.Id == tw.Id("Aldric")).Records, "5");
        True("the top row: Open folder..., Check, Convert..., Import..., Game folder...; per character: Rename, Upgrade, Edit, Delete, History; no Clear Review, no Bring in",
             string.Join(",", main.GetVisualDescendants().OfType<Button>().Select(b => b.Content as string).Where(s => s != null))
                 == "Open folder...,Check,Convert...,Import...,Game folder...,Rename...,Upgrade...,Edit...,Delete...,History...",
             string.Join(",", main.GetVisualDescendants().OfType<Button>().Select(b => b.Content as string)));
        Check("the columns: Id, Name, Version, Status, Records, Last saved",
              string.Join(",", main.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).Where(t => t is "Id" or "Name" or "Version" or "Status" or "Records" or "Last saved (UTC)")),
              "Id,Name,Version,Status,Records,Last saved (UTC)");
        main.CharacterList.SelectedItem = rows.First(r => r.Id == tw.Id("Aldric"));
        Pump();
        Check("an OK character: nothing said beside the list", main.DetailText.Text, "");
        main.CharacterList.SelectedItem = rows.First(r => r.Id == tw.Id("Bob"));
        Pump();
        True("choosing Bob shows why his name clashes", main.DetailText.Text?.Contains("BOB") == true, main.DetailText.Text);
        Check("...Rename is on, Upgrade off", (main.RenameButton.IsEnabled, main.UpgradeButton.IsEnabled), (true, false));
        Ground("the main window", Shot(main, "main-light"), "Light");
        Theme("Dark");
        Ground("the main window", Shot(main, "main-dark"), "Dark");
        main.CharacterList.SelectedItem = rows.First(r => r.Id == tw.Id("Gone"));
        Pump();
        Check("a corrupted log: Rename off, History on (to see where it broke)", (main.RenameButton.IsEnabled, main.HistoryButton.IsEnabled), (false, true));
        var wren = rows.First(r => r.Id == "Wren.json");
        main.CharacterList.SelectedItem = wren;
        Pump();
        Check("Wren.json: v0.1 in maroon, status v0.1 in maroon; Upgrade on, Rename and History off",
              (wren.Version, wren.Status, wren.Ink == ToolPalette.Maroon, main.UpgradeButton.IsEnabled, main.RenameButton.IsEnabled, main.HistoryButton.IsEnabled),
              ("v0.1", "v0.1", true, true, false, false));
        True("every status but OK in maroon", rows.All(r => (r.Status == "OK") == (r.Ink != ToolPalette.Maroon)), string.Join(", ", rows.Select(r => $"{r.Name} {r.Status}")));
        Check("Import... off: the world has characters already", main.ImportButton.IsEnabled, false);

        // ---- the rename box
        main.CharacterList.SelectedItem = rows.First(r => r.Id == tw.Id("Bob"));
        Pump();
        var d = new RenameDialog(main.World!, main.Selected!);
        d.Show(main);
        Pump();
        True("the rename box at the character's own name: Rename off, nothing said, no option or note",
             !d.RenameButton.IsEnabled && string.IsNullOrEmpty(d.Verdict.Text) && !d.GetVisualDescendants().OfType<CheckBox>().Any()
             && !d.GetVisualDescendants().OfType<TextBlock>().Any(tb => tb.Text is string s && (s.Contains("nowhere") || s.Contains("written as") || s.Contains("name already"))), d.Verdict.Text);
        d.NameBox.Text = "bob";
        Pump();
        True("the rename box: \"bob\" is taken by BOB, ignoring case", d.Verdict.Text?.Contains("BOB") == true && !d.RenameButton.IsEnabled, d.Verdict.Text);
        Ground("the rename box", Shot(d, "rename-taken-dark"), "Dark");
        d.NameBox.Text = "Bo|b";
        Pump();
        Check("...\"Bo|b\": the game's own box", d.Verdict.Text, NameRules.Box(NameProblem.Bar).Text);
        d.NameBox.Text = "  Robert ";
        Pump();
        True("...\"  Robert \": free, stored without its spaces", d.Verdict.Text?.StartsWith("\"Robert\" is free.") == true && d.RenameButton.IsEnabled, d.Verdict.Text);
        Theme("Light");
        Ground("the rename box", Shot(d, "rename-free-light"), "Light");
        var r = d.Commit();
        True("...Rename: renamed", r.Ok, r.Text);
        main.Fill();
        Pump();
        rows = main.CharacterList.ItemsSource!.Cast<ToolMainWindow.Row>().ToList();
        Check("the list shows Robert, OK", rows.First(x => x.Id == tw.Id("Bob")) is var bob ? (bob.Name, bob.Status) : default, ("Robert", "OK"));
        Check("...and BOB is OK too now", rows.First(x => x.Id == tw.Id("BOB")).Status, "OK");
        Check("...the log has the rename record", JsonDocument.Parse(File.ReadAllLines(tw.LogPath("Bob"))[^1]).RootElement.GetProperty("cause").GetString(), "edited in Save Tool");

        // ---- the history
        main.CharacterList.SelectedItem = rows.First(x => x.Id == tw.Id("Aldric"));
        Pump();
        var hw = main.HistorySelected();
        if (hw == null) { Fail("the history window", "it did not open"); return; }
        Pump();
        Check("the history lists Aldric's five records, the newest first", hw.Records.ItemsSource!.Cast<HistoryRecord>().Select(x => x.Seq).ToArray().SequenceEqual(new long[] { 4, 3, 2, 1, 0 }), true);
        hw.Records.SelectedIndex = 2;   // seq 2, the Tome
        Pump();
        True("...the Tome's record: the stat by name, old and new", hw.Changes.Text?.Contains("Stats[Int]: 11 -> 12") == true && hw.Changes.Text.Contains("item used (Tome of Intelligence)"), hw.Changes.Text);
        Ground("the history window", Shot(hw, "history-light"), "Light");
        Theme("Dark");
        Ground("the history window", Shot(hw, "history-dark"), "Dark");
        var page = hw.ShowAsAt();
        True("\"as at\" this record: Aldric with Int 12 and his gold then", page?.Content is TextBox { Text: var t } && t!.Contains("\"GoldOnHand\": 742.5") && t.Contains("\"Name\": \"Aldric\""));
        if (page != null) { Shot(page, "as-at-dark"); page.Close(); }
        Check("\"Show file\": the button names the log file, and it is the character's log", (hw.ShowFileButton.Content, hw.LogFile), ((object?)$"Show file ({tw.Id("Aldric")}.jsonl)", tw.LogPath("Aldric")));
        var onWindows = FileReveal.StartFor(tw.LogPath("Aldric"), windows: true, macOS: false);
        var onMac = FileReveal.StartFor(tw.LogPath("Aldric"), windows: false, macOS: true);
        var onLinux = FileReveal.StartFor(tw.LogPath("Aldric"), windows: false, macOS: false);
        Check("...Windows: Explorer with the file chosen", (onWindows.FileName, onWindows.Arguments), ("explorer.exe", $"/select,\"{Path.GetFullPath(tw.LogPath("Aldric"))}\""));
        Check("...macOS: Finder with the file chosen", (onMac.FileName, string.Join(" ", onMac.ArgumentList)), ("open", "-R " + Path.GetFullPath(tw.LogPath("Aldric"))));
        Check("...Linux: the folder holding it", (onLinux.FileName, string.Join(" ", onLinux.ArgumentList)), ("xdg-open", Path.GetDirectoryName(Path.GetFullPath(tw.LogPath("Aldric")))));
        Check("...a file gone: said, nothing started", FileReveal.Show(Path.Combine(scratch, "gone.jsonl"))?.Contains("is not there any more"), true);
        hw.Close();
        main.CharacterList.SelectedItem = rows.First(x => x.Id == tw.Id("Gone"));
        Pump();
        var hg = main.HistorySelected();
        True("a corrupted log's history: the banner says where it broke", hg?.Banner.IsVisible == true && hg.Banner.Text!.Contains("line 2"), hg?.Banner.Text);
        if (hg != null) { Shot(hg, "history-corrupt-dark"); hg.Close(); }

        // ---- the check
        var cw = new CheckWindow(main.World!, main.World!.Check());
        cw.Show(main);
        True("the check's window: problems found, the corrupted log among them",
             cw.Summary.Text?.Contains("problem") == true && cw.Findings.ItemsSource!.Cast<CheckFinding>().Any(x => x.Area == "logs"), cw.Summary.Text);
        Ground("the check's window", Shot(cw, "check-dark"), "Dark");
        cw.Close();
        d.Close();

        // ---- read-only: the world held by a game
        main.World!.Dispose();
        var was = WorldLock.IsRunning;
        try
        {
            File.WriteAllText(new SaveFolder(tw.Dir).LockFile, JsonSerializer.Serialize(new WorldLock.Holder(424242, Environment.MachineName, DateTime.UtcNow, DateTime.UtcNow)));
            WorldLock.IsRunning = (pid, _) => pid == 424242;
            main.OpenWorld(tw.Dir, ApiChecks.Options());
            Pump();
            main.CharacterList.SelectedItem = main.CharacterList.ItemsSource!.Cast<ToolMainWindow.Row>().First(x => x.Id == tw.Id("Zed​"));
            Pump();
            True("a world a game has open: the read-only banner, naming it", main.Banner.IsVisible && main.BannerText.Text?.Contains("process 424242") == true, main.BannerText.Text);
            Check("...Rename off", main.RenameButton.IsEnabled, false);
            Theme("Light");
            Ground("the main window, read-only", Shot(main, "main-readonly-light"), "Light");
        }
        finally
        {
            WorldLock.IsRunning = was;
            File.Delete(new SaveFolder(tw.Dir).LockFile);
        }

        // ---- 0.1 saves, and the convert box
        string game = Game(scratch);
        // the window opens folders only (2026-11-29): a zip is told to be extracted first, nothing opened
        string fixtureZip = At("tests", "fixtures", "saves-0.1.8.zip");
        main.OpenWorld(fixtureZip, ApiChecks.Options(game));
        Pump();
        Check("a zip: not opened, the window says to extract it to a folder first", (main.World == null, main.KindText.Text), (true, ToolUi.ZipRefusedText));
        True("...and the window has no Open zip button", !main.GetVisualDescendants().OfType<Button>().Any(b => (b.Content as string ?? "").Contains("zip", StringComparison.OrdinalIgnoreCase)));
        // the fixture extracted as a player would on this machine: where the file system ignores case,
        // bob.json and Bob.json are one file, the first kept
        string v01Dir = Directory.CreateDirectory(Path.Combine(scratch, "saves-0.1.8")).FullName;
        using (var z = ZipFile.OpenRead(fixtureZip))
            foreach (var entry in z.Entries.Where(en => en.Name != ""))
            {
                string to = Path.Combine(v01Dir, entry.FullName.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                if (!File.Exists(to)) entry.ExtractToFile(to);
            }
        main.OpenWorld(v01Dir, ApiChecks.Options(game));
        Pump();
        var v01 = main.CharacterList.ItemsSource!.Cast<ToolMainWindow.Row>().ToList();
        Check("0.1 saves: read-only, a 0.1 world", (main.World?.Kind, main.Banner.IsVisible), ((WorldKind?)WorldKind.V01, true));
        var needing = v01.FirstOrDefault(x => x.Status == "Name clash");
        True("...their characters as the conversion meets them: some need a rename",
             needing != null, string.Join(", ", v01.Select(x => $"{x.Id} {x.Status}")));
        Theme("Dark");
        Ground("the main window on 0.1 saves", Shot(main, "main-v01-dark"), "Dark");
        var cd = new ConvertDialog(main.World!, "test");
        cd.Show(main);
        Pump();
        True("the convert box: an empty folder asked for first", cd.Verdict.Text?.Contains("empty folder") == true && !cd.ConvertButton.IsEnabled, cd.Verdict.Text);
        cd.Destination.Text = Path.Combine(scratch, "convert-into");
        Pump();
        True("...then the names still needed", needing != null && cd.Verdict.Text?.Contains(needing.Id) == true && !cd.ConvertButton.IsEnabled, cd.Verdict.Text);
        Ground("the convert box", Shot(cd, "convert-dark"), "Dark");
        cd.Close();
        main.Close();
        Pump();
        Check("closing the window lets go of the world", File.Exists(new SaveFolder(tw.Dir).LockFile), false);
    }
}
