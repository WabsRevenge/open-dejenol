using OpenDejenol.SaveTool;
using System.Collections;
using System.Globalization;
using System.Security.Cryptography;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Mordor.Core;
using Mordor.Core.GameData;
using Mordor.Core.Storage.Tool;
using static SaveToolCheck.Checks;

namespace SaveToolCheck;

/// <summary>
/// The Game data page and its editors (docs/GAME_EDITOR.md, "Game data"), headless, on a 0.2 world and
/// the invented FixtureGame in a game folder of its own: the page shows the game folder and its five
/// tables, with no list, Play on this or name box (there are no copies, 2026-11-29); in each table a
/// field edited and saved in place, the file read back by the game's own MdrLoader with that value and
/// every other byte as it was; a name edited; the refusals - out of range, not whole, read only, a name
/// too long, a race's name - shown in their boxes and keeping Save off; races and guilds saved
/// together; a save over a file saved meanwhile refused; no backup taken; each Read-only case with its
/// reason and no Save; the shared fixture never written. The page and each editor drawn in Light and
/// Dark, saved as PNGs with --shots.
/// </summary>
internal static class GameDataChecks
{
    private static string? _shots;

    private static void Pump()
    {
        for (int i = 0; i < 6; i++) { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
    }

    private static void Theme(string theme)
    {
        ToolPalette.Apply(theme);
        Pump();
    }

    /// <summary>The window drawn and saved (when asked), and its ground held to the game's window colour.</summary>
    private static void Shot(Window w, string name, string theme)
    {
        Pump();
        using var frame = w.CaptureRenderedFrame();
        if (frame == null) { Fail($"{name}: drawn", "no frame was captured"); return; }
        if (_shots != null)
        {
            Directory.CreateDirectory(_shots);
            frame.Save(Path.Combine(_shots, name + ".png"), PngBitmapEncoderOptions.Default);
        }
        using var fb = frame.Lock();
        var bytes = new byte[4];
        System.Runtime.InteropServices.Marshal.Copy(fb.Address + (frame.PixelSize.Height - 3) * fb.RowBytes + 3 * 4, bytes, 0, 4);
        var got = fb.Format == PixelFormat.Rgba8888 ? Color.FromArgb(bytes[3], bytes[0], bytes[1], bytes[2]) : Color.FromArgb(bytes[3], bytes[2], bytes[1], bytes[0]);
        var want = ToolPalette.Values["Window"];
        Check($"{name}: drawn on the game's window ground", got.ToString(), (theme == "Light" ? want.Light : want.Dark).ToString());
    }

    public static void Run(string scratch, string? shots)
    {
        Section("the Game data page and its editors: the game folder's tables edited in place; Read-only and why (OpenDejenol.SaveTool)");
        _shots = shots;
        if (Application.Current == null)
            AppBuilder.Configure<ToolApp>().UseSkia().UseHarfBuzz()
                .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
                .WithInterFont().SetupWithoutStarting();

        string game = Game(scratch);
        string before = SourceState(game);
        // a game folder of its own to edit, so the shared fixture stays as it is
        string edits = Path.Combine(scratch, "game-edits");
        FixtureGame.Write(edits);
        var tw = TestWorld.Make(Path.Combine(scratch, "gamedata-world"));
        string dir = tw.Dir;
        var folder = new SaveFolder(dir);

        using (var zip = ToolWorld.Open(At("tests", "fixtures", "saves-0.1.8.zip"), ApiChecks.Options(game)))
            Check("no Game data page for 0.1 saves in a zip", GameDataPage.For(zip) == null, true);

        using (var world = ToolWorld.Open(dir, ApiChecks.Options(edits)))
        {
            var page = GameDataPage.For(world);
            if (page == null) { Fail("the Game data page", "none was made for a 0.2 world"); return; }
            Check("the page: the game folder, and the editor on it - its six tabs, Save and Discard edits; no buttons to open a window",
                  $"{page.GameDirText.Text} | {string.Join(",", page.Shown?.TableTabs.ItemsSource?.Cast<string>() ?? Array.Empty<string>())} | {string.Join(",", page.GetLogicalDescendants().OfType<Button>().Select(b => b.Content))} | {page.Shown?.Writable}",
                  $"The game folder: {edits}. | Items,Monsters,Spells,Races,Guilds,Dungeon | Save,Discard edits | True");

            // ---- a field of each table, edited and saved, read back by the game's loader
            var plan = new (GameDataKind Kind, int Row, string Field, string Text, double Want)[]
            {
                (GameDataKind.Items, 1, "Att", "77", 77),
                (GameDataKind.Monsters, 2, "Hits", "321", 321),
                (GameDataKind.Spells, 1, "Level", "9", 9),
                (GameDataKind.Races, 1, "BonusPoints", "11", 11),
                (GameDataKind.Guilds, 2, "ExpFactor", "2.5", 2.5),
            };
            foreach (var (kind, row, field, text, want) in plan)
            {
                // the editor on the page, its tab for the table
                var ed = page.Shown;
                if (ed == null) { Fail($"{kind}: the editor", "none is on the page"); continue; }
                ed.ShowTable(kind);
                var layout = GameDataFields.For(kind);
                string path = GameFiles.DataFile(edits, layout.File);
                byte[] was = File.ReadAllBytes(path);
                var f = layout.Field(field)!;
                int at = GameDataTable.FromBytes(was, kind).FieldStart(row, f);
                ed.ShowRecord(row);
                Check($"{kind}: the grid holds every field of the model, record {row} shown", (ed.Lines.Count, ed.Row, ed.Writable), (layout.Fields.Count, row, true));
                Check($"{kind}: {f.Label} of record {row} set to {text}", ed.SetField(field, text), null);
                Check($"{kind}: ...held in memory until Save, Save on", (File.ReadAllBytes(path).AsSpan().SequenceEqual(was), ed.SaveButton.IsEnabled), (true, true));
                Check($"{kind}: ...saved", ed.Save(), null);
                byte[] now = File.ReadAllBytes(path);
                var moved = Enumerable.Range(0, Math.Max(was.Length, now.Length)).Where(i => i >= was.Length || i >= now.Length || was[i] != now[i]).ToList();
                True($"{kind}: ...only the field's own bytes changed", now.Length == was.Length && moved.Count > 0 && moved.All(i => i >= at && i < at + f.Size),
                     $"bytes {string.Join(",", moved.Take(8))} changed, the field is {at}..{at + f.Size - 1}");
                Check($"{kind}: ...{layout.Loader} reads {text}", Loaded(LoadTable(kind, path)[row]!, field), want);
                Check($"{kind}: ...nothing left to save, the success line plain", (ed.HasEdits, ed.SaveButton.IsEnabled, ed.StatusText.Text), (false, false, (string?)$"Saved {layout.File}."));
            }
            Check("no backup taken by any save (the player takes one on the Backups page)", Directory.Exists(folder.BackupsDir) ? Directory.GetFiles(folder.BackupsDir, "*", SearchOption.AllDirectories).Length : 0, 0);

            // ---- a name, the search
            {
                var ed = page.Editor(GameDataKind.Items)!;
                string path = GameFiles.DataFile(edits, "MDATA3.MDR");
                byte[] was = File.ReadAllBytes(path);
                var t = GameDataTable.FromBytes(was, GameDataKind.Items);
                int start = t.RecordStart(3), len = GameDataFields.Items.RecordLength;
                string old = t.Name(3), id3 = t.Text(3, GameDataFields.Items.Field("Id")!);
                ed.SearchBox.Text = old[1..4].ToLowerInvariant();
                Pump();
                True("the search finds a name by a part of it, in any case", ed.Listed.Any(r => r.Row == 3) && ed.Listed.All(r => r.Name.Contains(old[1..4], StringComparison.OrdinalIgnoreCase)),
                     string.Join(", ", ed.Listed.Select(r => r.Name)));
                ed.SearchBox.Text = id3;
                Pump();
                True("...and a record by its Id", ed.Listed.Any(r => r.Row == 3 && r.Key == id3), string.Join(", ", ed.Listed.Select(r => r.Key + " " + r.Name)));
                ed.SearchBox.Text = "no such thing at all";
                Pump();
                Check("...and nothing for what no name holds", ed.Listed.Count, 0);
                ed.SearchBox.Text = "";
                ed.ShowRecord(3);
                Check("Items: the name of record 3 edited", ed.SetField("Name", "Gleaming Blade"), null);
                Check("...the list shows it at once", ed.Listed.First(r => r.Row == 3).Name, "Gleaming Blade");
                Check("...saved", ed.Save(), null);
                byte[] now = File.ReadAllBytes(path);
                Check("...MdrLoader reads the new name, the record's Id and attack as they were",
                      MdrLoader.LoadItems(path)[3] is var it ? $"{it.Name} {it.Id} {it.Att}" : "", $"Gleaming Blade {id3} {t.Number(3, "Att")}");
                True("...nothing outside the record changed", now.Length == was.Length && Enumerable.Range(0, was.Length).Where(i => i < start || i >= start + len).All(i => was[i] == now[i]));
            }

            // ---- refusals
            {
                var ed = page.Editor(GameDataKind.Items)!;
                string path = GameFiles.DataFile(edits, "MDATA3.MDR");
                byte[] was = File.ReadAllBytes(path);
                ed.ShowRecord(1);
                var att = ed.Lines.First(l => l.Field.Name == "Att");
                Check("refused: out of range", ed.SetField("Att", "40000"), "Attack must be from -32768 to 32767.");
                Check("...the box keeps what was typed, the reason beside it, Save off",
                      (att.Box.Text, att.Hint.Text, ed.SaveButton.IsEnabled), ("40000", "Attack must be from -32768 to 32767.", false));
                True("...Save refused while it stands, naming the field", ed.Save()?.Contains("Items 1: Attack") == true);
                ed.ShowRecord(2);
                ed.ShowRecord(1);
                Check("...still there after another record was shown", (att.Box.Text, att.Hint.Text), ("40000", "Attack must be from -32768 to 32767."));
                Check("...put right: taken, Save on", (ed.SetField("Att", "12"), ed.SaveButton.IsEnabled), ((string?)null, true));
                Check("refused: a fraction in a whole-number field", ed.SetField("Price", "1.5"), "Price must be a whole number.");
                Check("refused: not a number", ed.SetField("Swings", "lots"), "Swings must be a number.");
                Check("refused: a read-only field, with why", ed.SetField("Id", "99"),
                      "Id cannot be edited: The saves and the other tables refer to a record by its Id, so it is not edited.");
                var id = ed.Lines.First(l => l.Field.Name == "Id");
                True("...its box read-only and greyed, nothing beside it",
                     id.Box.IsReadOnly && id.Box.Foreground == ToolPalette.Muted && id.Hint.Text == "", id.Hint.Text);
                string HintOf(string field) => ed.Lines.First(l => l.Field.Name == field).Hint.Text ?? "";
                var nameLine = ed.Lines.First(l => l.Field.Type == GameDataFieldType.Name);
                Check("the hints: integer [lo, hi], float, and nothing for a name, whose box takes no more than the record holds",
                      $"{HintOf("Att")}|{ed.Lines.First(l => l.Field.Type == GameDataFieldType.Single && !l.Field.WholeNumber).Hint.Text}|{nameLine.Hint.Text}|{nameLine.Box.MaxLength}",
                      $"integer [-32768, 32767]|float||{GameDataFields.Items.MaxNameLength}");
                var split = ed.Fields.Children.OfType<GridSplitter>().SingleOrDefault();
                True("...a divider between the names and the boxes, the names' column to drag wider, spanning every row",
                     split != null && Grid.GetColumn(split) == 1 && split.ResizeDirection == GridResizeDirection.Columns && Grid.GetRowSpan(split) == ed.Fields.RowDefinitions.Count
                     && ed.Fields.ColumnDefinitions[0].Width.IsAbsolute, $"{split != null}");
                Check("refused: a name too long", ed.SetField("Name", new string('a', GameDataFields.Items.MaxNameLength + 1)),
                      $"A name here is at most {GameDataFields.Items.MaxNameLength} characters.");
                Check("refused: a character the game's files cannot keep", ed.SetField("Name", "Euro €")?.StartsWith("A name cannot hold"), true);
                Check("three refused fields: Save off", (ed.Refused.Count, ed.SaveButton.IsEnabled), (3, false));
                Check("put back as they were: nothing refused", $"{ed.SetField("Price", ed.Table(GameDataKind.Items).Text(1, GameDataFields.Items.Field("Price")!))}"
                      + $"{ed.SetField("Swings", "1")}{ed.SetField("Name", ed.Table(GameDataKind.Items).Name(1))}|{ed.Refused.Count}", "|0");
                Check("...and nothing refused reached the file", File.ReadAllBytes(path).AsSpan().SequenceEqual(was), true);
                ed.Discard();

                var races = page.Editor(GameDataKind.Races)!;
                Check("refused: a race's name (a character keeps it by name)", races.SetField("Name", "Newfolk"),
                      "The name cannot be edited: A character keeps its race and guilds by name, so a renamed one would no longer be found.");
                Check("...its box read-only", races.Lines.First(l => l.Field.Name == "Name").Box.IsReadOnly, true);
            }

            // ---- races and guilds of one file; a save over a file saved meanwhile
            {
                string mdata1 = GameFiles.DataFile(edits, "MDATA1.MDR");
                var ed = page.Editor(GameDataKind.Races)!;
                ed.ShowRecord(0);
                ed.SetField("MaxAge", "150");
                ed.ShowTable(GameDataKind.Guilds);
                ed.ShowRecord(0);
                ed.SetField("QuestPercent", "33");
                Check("races and guilds edited in one editor: saved together", ed.Save(), null);
                Check("...both read back", $"{MdrLoader.LoadRaces(mdata1)[0].MaxAge} {MdrLoader.LoadGuilds(mdata1)[0].QuestPercent}", "150 33");

                string mdata2 = GameFiles.DataFile(edits, "MDATA2.MDR");
                var a = page.Editor(GameDataKind.Spells)!;
                var b = page.Editor(GameDataKind.Spells)!;
                a.ShowRecord(0); b.ShowRecord(0);
                a.SetField("Level", "3");
                b.SetField("Level", "4");
                Check("two editors on one table: the first saves", a.Save(), null);
                string? said = b.Save();
                True("...the second is refused, saying the file changed since it read it", said?.Contains("has changed since this editor read it") == true, said);
                Check("...the first's edit stands", MdrLoader.LoadSpells(mdata2)[0].Level.ToString(CultureInfo.InvariantCulture), "3");
                True("...the second still has its edit, unsaved", b.HasEdits && b.StatusText.Foreground == ToolPalette.Maroon, b.StatusText.Text);
                Check("...Discard edits on, then pressed: its edit let go, the file read again (the first's 3), nothing left to lose",
                      $"{b.DiscardButton.IsEnabled} {Discarded(b)} {b.Table(GameDataKind.Spells).Text(0, GameDataFields.Spells.Field("Level")!)} {b.Unsaved} {b.DiscardButton.IsEnabled}", "True True 3 False False");
            }
        }

        // ---- the Read-only cases, each with its reason on the page's banner and the editor's, and no Save
        string state = SourceState(edits);
        // a world open read-only
        using (var ro = ToolWorld.Open(dir, ApiChecks.Options(edits, readOnly: true)))
        {
            var rp = GameDataPage.For(ro)!;
            var rv = rp.Editor(GameDataKind.Monsters)!;
            Check("a world open read-only: Read-only on the banner and why; the editor read-only, an edit refused with the reason, no Save",
                  (rp.Banner.IsVisible, rp.ReadOnlyWhy, rp.Shown?.Writable, rv.Writable, rv.SetField("Hits", "1") == rv.ReadOnlyWhy, rv.SaveButton.IsVisible, rv.DiscardButton.IsVisible),
                  (true, (string?)"Read-only: It was opened read-only.", (bool?)false, false, true, false, false));
        }
        // a game folder that cannot be written: found by trying
        string m1 = GameFiles.DataFile(edits, "MDATA1.MDR");
        File.SetAttributes(m1, File.GetAttributes(m1) | FileAttributes.ReadOnly);
        try
        {
            using var w = ToolWorld.Open(dir, ApiChecks.Options(edits));
            var page = GameDataPage.For(w)!;
            const string cannot = "Read-only: the game folder cannot be written (MDATA1.MDR is marked read-only.)";
            Check("a game folder that cannot be written: Read-only on the page's banner, and why", (page.Banner.IsVisible, page.BannerText.Text, page.Shown?.Writable), (true, (string?)cannot, (bool?)false));
            var gr = page.Editor(GameDataKind.Races)!;
            Check("...its editor: read-only for that reason, no Save", (gr.Writable, gr.SaveButton.IsVisible, gr.ReadOnlyWhy), (false, false, (string?)cannot));
            Check("...an edit refused, saying why", gr.SetField("BonusPoints", "3"), cannot);
        }
        finally { File.SetAttributes(m1, File.GetAttributes(m1) & ~FileAttributes.ReadOnly); }
        // a world another program has open
        var lockWas = WorldLock.IsRunning;
        try
        {
            File.WriteAllText(folder.LockFile, System.Text.Json.JsonSerializer.Serialize(new WorldLock.Holder(424242, Environment.MachineName, DateTime.UtcNow, DateTime.UtcNow)));
            WorldLock.IsRunning = (pid, _) => pid == 424242;
            using var held = ToolWorld.Open(dir, ApiChecks.Options(edits));
            var hp = GameDataPage.For(held)!;
            Check("a world OpenDejenol has open: Read-only on the banner and why; the editor too, no Save",
                  (hp.Banner.IsVisible, hp.BannerText.Text, hp.Shown!.ReadOnlyWhy, hp.Shown!.SaveButton.IsVisible),
                  (true, (string?)GameDataPage.HeldText, (string?)GameDataPage.HeldText, false));
        }
        finally
        {
            WorldLock.IsRunning = lockWas;
            File.Delete(folder.LockFile);
        }
        Check("...and none of the Read-only cases wrote the game folder", SourceState(edits), state);

        // ---- a world in a zip: the page, the game folder's tables there to edit (the zip is not them)
        string zipPath = Path.Combine(scratch, "gamedata-world.zip");
        if (File.Exists(zipPath)) File.Delete(zipPath);
        System.IO.Compression.ZipFile.CreateFromDirectory(dir, zipPath);
        using (var zw = ToolWorld.Open(zipPath, ApiChecks.Options(edits)))
        {
            var zp = GameDataPage.For(zw);
            Check("a world in a zip: the page, read-only as the world is (Read-only and why)", (zp != null, zp?.Banner.IsVisible, zp?.ReadOnlyWhy?.StartsWith("Read-only: ")), (true, (bool?)true, (bool?)true));
        }
        Check("the shared fixture's files as they were (hash, size, written and created times): only the edited folder was written", SourceState(game), before);

        Pictures(dir, edits);
    }

    /// <summary>The page in the main window and each table's editor, in Light and Dark.</summary>
    private static void Pictures(string dir, string game)
    {
        var main = new ToolMainWindow();
        main.OpenWorld(dir, ApiChecks.Options(game));
        main.Show();
        Pump();
        var tab = main.Pages.Items.OfType<TabItem>().FirstOrDefault(t => t.Header as string == "Game data");
        if (tab?.Content is not GameDataPage page) { Fail("the main window's Game data page", "it is not among the pages"); main.Close(); return; }
        main.Pages.SelectedItem = tab;
        Pump();
        Check("the main window has the Game data page, the world's theme (Light)", ToolPalette.IsLight, true);
        Shot(main, "gamedata-page-light", "Light");
        Theme("Dark");
        Shot(main, "gamedata-page-dark", "Dark");

        // each table on the page's own editor, in Light and Dark
        var ed = page.Shown;
        if (ed == null) { Fail("the Game data page's editor", "none is on the page"); main.Close(); return; }
        var rows = new Dictionary<GameDataKind, int> { [GameDataKind.Items] = 1, [GameDataKind.Monsters] = 2, [GameDataKind.Spells] = 1, [GameDataKind.Races] = 1, [GameDataKind.Guilds] = 0 };
        foreach (var kind in GameDataEditor.Kinds)
        {
            ed.ShowTable(kind);
            ed.ShowRecord(rows[kind]);
            if (kind == GameDataKind.Items) ed.SetField("Att", "40000");   // a refusal, to be seen
            if (kind == GameDataKind.Monsters) ed.SetField("Hits", "250"); // an edit not saved yet
            Pump();
            string name = "gamedata-" + kind.ToString().ToLowerInvariant();
            Theme("Light");
            Shot(main, name + "-light", "Light");
            Theme("Dark");
            Shot(main, name + "-dark", "Dark");
            ed.Discard();
        }
        Theme("Light");

        // edits not saved: kept when the world is read again; leaving the page, or closing, asks first
        ed.ShowTable(GameDataKind.Monsters);
        ed.ShowRecord(2);
        ed.SetField("Hits", "251");
        main.Fill();
        Pump();
        Check("edits not saved: the page kept as it is when the window is filled again (the same editor, its edit)",
              (main.GameDataPageShown == page, page.Shown == ed, ed.HasEdits), (true, true, true));
        var characters = main.Pages.Items[0];
        main.Pages.SelectedItem = characters;
        Pump();
        var box = main.OwnedWindows.LastOrDefault();
        Check("...another page chosen: the Game data page stays, and a box asks Save, Discard or Cancel",
              (main.Pages.SelectedItem == tab, box?.GetLogicalDescendants().OfType<TextBlock>().Any(t => t.Text == ToolMainWindow.UnsavedGameDataText),
               string.Join(",", box?.GetLogicalDescendants().OfType<Button>().Select(b => b.Content as string) ?? Array.Empty<string>())),
              (true, (bool?)true, "Save,Discard,Cancel"));
        Press(box, "Cancel");
        Check("...Cancel: still on the Game data page, the edit still there", (main.Pages.SelectedItem == tab, ed.HasEdits), (true, true));
        main.Pages.SelectedItem = characters;
        Pump();
        Press(main.OwnedWindows.LastOrDefault(), "Discard");
        Check("...Discard: on to the other page, the edit let go, the file as it was", (main.Pages.SelectedItem == characters, ed.Unsaved), (true, false));
        main.Pages.SelectedItem = tab;
        Pump();
        ed.SetField("Hits", "252");
        main.Close();
        Pump();
        Check("closing the window with an edit not saved: the box asks, the window stays", (main.IsVisible, main.OwnedWindows.LastOrDefault()?.GetLogicalDescendants().OfType<TextBlock>().Any(t => t.Text == ToolMainWindow.UnsavedGameDataText)), (true, (bool?)true));
        Press(main.OwnedWindows.LastOrDefault(), "Discard");
        Check("...Discard: the window closes", main.IsVisible, false);
        Pump();
    }

    /// <summary>The button of a box pressed by its words.</summary>
    private static void Press(Window? box, string words)
    {
        if (box?.GetLogicalDescendants().OfType<Button>().FirstOrDefault(b => b.Content as string == words) is Button b)
            b.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        else Fail($"the box's {words}", "there is no such box or button");
        Pump();
    }

    /// <summary>A game folder's five files: hash, size, written and created times.</summary>
    private static string SourceState(string game) =>
        string.Join("; ", GameDataTable.Files.Select(f =>
        {
            var fi = new FileInfo(GameFiles.DataFile(game, f));
            return $"{f} {Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(fi.FullName)))[..16]} {fi.Length} {fi.LastWriteTimeUtc.Ticks} {fi.CreationTimeUtc.Ticks}";
        }));

    private static IList LoadTable(GameDataKind kind, string path) => kind switch
    {
        GameDataKind.Items => MdrLoader.LoadItems(path),
        GameDataKind.Monsters => MdrLoader.LoadMonsters(path),
        GameDataKind.Spells => MdrLoader.LoadSpells(path),
        GameDataKind.Races => MdrLoader.LoadRaces(path),
        _ => MdrLoader.LoadGuilds(path),
    };

    /// <summary>A value of a record the loader made, by the field model's name (<c>Min[2]</c> an element).</summary>
    /// <summary>Discard edits pressed on <paramref name="ed"/>; true once done.</summary>
    private static bool Discarded(GameDataEditor ed)
    {
        ed.DiscardButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        return true;
    }

    private static double Loaded(object record, string field)
    {
        int br = field.IndexOf('[');
        object? v = record.GetType().GetProperty(br < 0 ? field : field[..br])?.GetValue(record);
        if (br >= 0 && v is Array a) v = a.GetValue(int.Parse(field[(br + 1)..^1], CultureInfo.InvariantCulture));
        return v == null ? double.NaN : Convert.ToDouble(v, CultureInfo.InvariantCulture);
    }
}
