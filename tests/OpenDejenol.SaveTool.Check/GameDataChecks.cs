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
/// The Game data page and its editors (docs/SAVE_TOOL.md, "Game data"), headless, on a 0.2 world and
/// the invented FixtureGame: no name box, Make or Delete; copies the player made (folders under
/// gamedata/, one holding only MDATA3 and a set.json from before) listed and chosen; in each of the
/// five tables a field edited through the editor and saved, the file read back by the game's
/// own MdrLoader with that value and every other byte as it was; a name edited; the refusals - out of
/// range, not whole, read only, a name too long, a race's name - shown in their boxes and keeping Save
/// off; races and guilds saved together; a save over a file saved meanwhile refused; the game folder's
/// own files never written but by an edit saved (hash, size and times the same at the end); a world
/// open read-only changing nothing; the game folder edited in place, and each Read-only case with why. The page and each editor drawn in Light and Dark, saved as PNGs
/// with --shots.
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
        Section("the Game data page and its editors: copies the player made, chosen, edited; the game folder edited in place; Read-only and why (OpenDejenol.SaveTool)");
        _shots = shots;
        if (Application.Current == null)
            AppBuilder.Configure<ToolApp>().UseSkia().UseHarfBuzz()
                .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
                .WithInterFont().SetupWithoutStarting();

        string game = Game(scratch);
        string before = SourceState(game);
        var tw = TestWorld.Make(Path.Combine(scratch, "gamedata-world"));
        string dir = tw.Dir;
        var folder = new SaveFolder(dir);

        using (var zip = ToolWorld.Open(At("tests", "fixtures", "saves-0.1.8.zip"), ApiChecks.Options(game)))
            Check("no Game data page for 0.1 saves in a zip", GameDataPage.For(zip) == null, true);

        using (var world = ToolWorld.Open(dir, ApiChecks.Options(game)))
        {
            var page = GameDataPage.For(world);
            if (page == null) { Fail("the Game data page", "none was made for a 0.2 world"); return; }
            Check("the page lists the game folder's own files, played on, and no copy yet",
                  string.Join("|", page.Rows.Select(r => $"{r.Name} {r.Played} {r.Copy == null}")), "The game folder's own files True True");

            // ---- the copies: folders the player made, the tool neither makes nor deletes one
            Check("the page has no name box, no Make and no Delete: its buttons are Play on this and the tables",
                  $"{page.GetLogicalDescendants().OfType<TextBox>().Count()} {string.Join(",", page.GetLogicalDescendants().OfType<Button>().Select(b => b.Content))}",
                  "0 Play on this,Items,Monsters,Spells,Races,Guilds");
            Check("...one line says where a copy goes", page.WhereText.Text,
                  $"A copy is a folder you make in {folder.GameDataDir}{Path.DirectorySeparatorChar}, holding the MDATA files to change, copied from the game folder.");
            CopyIn(game, dir, "My edits");
            CopyIn(game, dir, "Hard mode");
            string other = Path.Combine(scratch, "game-other");
            FixtureGame.Write(other);
            var b2 = File.ReadAllBytes(Path.Combine(other, "MDATA2.MDR"));
            b2[^1] ^= 0x5A;
            File.WriteAllBytes(Path.Combine(other, "MDATA2.MDR"), b2);
            CopyIn(other, dir, "From elsewhere");
            string partDir = CopyIn(game, dir, "Items only", "MDATA3.MDR");
            File.WriteAllText(Path.Combine(partDir, "set.json"), "{ \"Format\": 1 }");
            page.Fill();
            Check("the copies the player made listed by name", string.Join("|", page.Rows.Skip(1).Select(r => r.Name)), "From elsewhere|Hard mode|Items only|My edits");
            page.CopyList.SelectedItem = page.Rows.First(r => r.Name == "Items only");
            Pump();
            Check("a copy holding only MDATA3: only its Items table opens, and it says what it holds",
                  $"{string.Join(",", page.OpenButtons.Where(b => b.Value.IsEnabled).Select(b => b.Key))} {page.DetailText.Text?.Contains("It holds MDATA3.MDR.")}", "Items True");
            Check("...chosen with Play on this", $"{page.Choose("Items only")}|{GameDataCopy.Chosen(dir)}", "|Items only");
            Check("...the set.json from before left as it was", File.ReadAllText(Path.Combine(partDir, "set.json")), "{ \"Format\": 1 }");
            string copyDir = folder.GameDataCopyDir("My edits");

            // ---- choosing
            Check("Play on \"My edits\": the setting says so", $"{page.Choose("My edits")}|{GameDataCopy.Chosen(dir)}", "|My edits");
            Check("...and the list marks it, and only it", string.Join(",", page.Rows.Where(r => r.Played).Select(r => r.Name)), "My edits");
            Check("Play on the game folder's own files again", $"{page.Choose("")}|{GameDataCopy.Chosen(dir)}|{page.Rows[0].Played}", "||True");
            page.Choose("My edits");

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
                var ed = page.Editor("My edits", kind);
                if (ed == null) { Fail($"{kind}: the editor", "none was made"); continue; }
                var layout = GameDataFields.For(kind);
                string path = Path.Combine(copyDir, layout.File);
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
                Check($"{kind}: ...nothing left to save", (ed.HasEdits, ed.SaveButton.IsEnabled), (false, false));
            }
            Check("no backup taken by any save (the player takes one on the Backups page)", Directory.Exists(folder.BackupsDir) ? Directory.GetFiles(folder.BackupsDir, "*", SearchOption.AllDirectories).Length : 0, 0);

            // ---- a name, the search
            {
                var ed = page.Editor("My edits", GameDataKind.Items)!;
                string path = Path.Combine(copyDir, "MDATA3.MDR");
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
                var ed = page.Editor("My edits", GameDataKind.Items)!;
                string path = Path.Combine(copyDir, "MDATA3.MDR");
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
                Check("the hints: Integer [lo, hi], float, and nothing for a name, whose box takes no more than the record holds",
                      $"{HintOf("Att")}|{ed.Lines.First(l => l.Field.Type == GameDataFieldType.Single && !l.Field.WholeNumber).Hint.Text}|{nameLine.Hint.Text}|{nameLine.Box.MaxLength}",
                      $"Integer [-32768, 32767]|float||{GameDataFields.Items.MaxNameLength}");
                Check("refused: a name too long", ed.SetField("Name", new string('a', GameDataFields.Items.MaxNameLength + 1)),
                      $"A name here is at most {GameDataFields.Items.MaxNameLength} characters.");
                Check("refused: a character the game's files cannot keep", ed.SetField("Name", "Euro €")?.StartsWith("A name cannot hold"), true);
                Check("three refused fields: Save off", (ed.Refused.Count, ed.SaveButton.IsEnabled), (3, false));
                Check("put back as they were: nothing refused", $"{ed.SetField("Price", ed.Table(GameDataKind.Items).Text(1, GameDataFields.Items.Field("Price")!))}"
                      + $"{ed.SetField("Swings", "1")}{ed.SetField("Name", ed.Table(GameDataKind.Items).Name(1))}|{ed.Refused.Count}", "|0");
                Check("...and nothing refused reached the file", File.ReadAllBytes(path).AsSpan().SequenceEqual(was), true);
                ed.Discard();

                var races = page.Editor("My edits", GameDataKind.Races)!;
                Check("refused: a race's name (a character keeps it by name)", races.SetField("Name", "Newfolk"),
                      "The name cannot be edited: A character keeps its race and guilds by name, so a renamed one would no longer be found.");
                Check("...its box read-only", races.Lines.First(l => l.Field.Name == "Name").Box.IsReadOnly, true);
            }

            // ---- races and guilds of one file; a save over a file saved meanwhile
            {
                string mdata1 = Path.Combine(copyDir, "MDATA1.MDR");
                var ed = page.Editor("My edits", GameDataKind.Races)!;
                ed.ShowRecord(0);
                ed.SetField("MaxAge", "150");
                ed.ShowTable(GameDataKind.Guilds);
                ed.ShowRecord(0);
                ed.SetField("QuestPercent", "33");
                Check("races and guilds edited in one editor: saved together", ed.Save(), null);
                Check("...both read back", $"{MdrLoader.LoadRaces(mdata1)[0].MaxAge} {MdrLoader.LoadGuilds(mdata1)[0].QuestPercent}", "150 33");

                string mdata2 = Path.Combine(copyDir, "MDATA2.MDR");
                var a = page.Editor("My edits", GameDataKind.Spells)!;
                var b = page.Editor("My edits", GameDataKind.Spells)!;
                a.ShowRecord(0); b.ShowRecord(0);
                a.SetField("Level", "3");
                b.SetField("Level", "4");
                Check("two editors on one copy: the first saves", a.Save(), null);
                string? said = b.Save();
                True("...the second is refused, saying the file changed since it read it", said?.Contains("has changed since this editor read it") == true, said);
                Check("...the first's edit stands", MdrLoader.LoadSpells(mdata2)[0].Level.ToString(CultureInfo.InvariantCulture), "3");
                True("...the second still has its edit, unsaved", b.HasEdits && b.StatusText.Foreground == ToolPalette.Maroon, b.StatusText.Text);
                b.Discard();
            }

            // ---- a world open read-only changes nothing
            using (var ro = ToolWorld.Open(dir, ApiChecks.Options(game, readOnly: true)))
            {
                var rp = GameDataPage.For(ro)!;
                Check("a world open read-only: Play on refused", rp.Choose("")?.StartsWith("This world is open read-only"), true);
                var rv = rp.Editor("My edits", GameDataKind.Monsters)!;
                Check("...its copies shown read-only", (rv.Writable, rv.SetField("Hits", "1") == rv.ReadOnlyWhy, rv.Save() == rv.ReadOnlyWhy), (false, true, true));
                Check("...the game folder too, with the same reason on its banner", (rp.Editor(null, GameDataKind.Items)!.Writable, rp.GameFolderReadOnlyWhy), (false, (string?)"Read-only: It was opened read-only."));
                Check("...and nothing changed", $"{GameDataCopy.Chosen(dir)} {GameDataCopy.List(dir).Count}", "My edits 4");
            }
        }
        Check("after all of it the game folder's files are as they were (hash, size, written and created times): only an edit saved writes them", SourceState(game), before);

        GameFolderInPlace(scratch, game, dir);

        Pictures(dir, game);
        Check("the game folder's files as they were after the pictures too", SourceState(game), before);
    }

    /// <summary>
    /// The game folder's own files edited in place (the owner's call, 2026-11-29), on a game folder of its
    /// own: saved, read back by the game's loader, no backup taken; and
    /// each Read-only case with its reason on the page's banner and the editor's, and no Save - a game
    /// folder that cannot be written, a world another program has open, a world in a zip.
    /// </summary>
    private static void GameFolderInPlace(string scratch, string game, string copiesWorld)
    {
        string gameEdit = Path.Combine(scratch, "game-inplace");
        FixtureGame.Write(gameEdit);
        var tw = TestWorld.Make(Path.Combine(scratch, "gamedata-inplace-world"));
        var backups = new SaveFolder(tw.Dir).BackupsDir;
        string mdata3 = GameFiles.RealDataFile(gameEdit, "MDATA3.MDR");
        using (var w = ToolWorld.Open(tw.Dir, ApiChecks.Options(gameEdit)))
        {
            var page = GameDataPage.For(w)!;
            page.CopyList.SelectedItem = page.Rows[0];
            Pump();
            Check("the game folder's own files: no Read-only banner, the tables to edit", (page.Banner.IsVisible, page.OpenCaption.Text, page.GameDirText.Text), (false, (string?)"Edit the tables:", (string?)$"The game folder: {gameEdit}."));
            var ge = page.Editor(null, GameDataKind.Items)!;
            Check("...its editor: open to edit, with Save, no banner", (ge.Writable, ge.SaveButton.IsVisible, ge.Banner.Text), (true, true, (string?)""));
            byte[] old = File.ReadAllBytes(mdata3);
            ge.ShowRecord(1);
            Check("...an edit taken", ge.SetField("Att", "55"), null);
            Check("...and saved in place", ge.Save(), null);
            Check("...the game's loader reads it back from the game folder", Loaded(MdrLoader.LoadItems(mdata3)[1], "Att"), 55.0);
            True("...no backup taken, the success line plain", !Directory.Exists(backups) || Directory.GetFiles(backups, "*", SearchOption.AllDirectories).Length == 0, string.Join(", ", Directory.Exists(backups) ? Directory.GetFiles(backups, "*", SearchOption.AllDirectories) : Array.Empty<string>()));
            Check("...the success line", ge.StatusText.Text, "Saved MDATA3.MDR.");
            ge.Close();

            // a game folder that cannot be written: found by trying
            string mdata1 = GameFiles.RealDataFile(gameEdit, "MDATA1.MDR");
            File.SetAttributes(mdata1, File.GetAttributes(mdata1) | FileAttributes.ReadOnly);
            try
            {
                page.Fill();
                page.CopyList.SelectedItem = page.Rows[0];
                Pump();
                const string cannot = "Read-only: the game folder cannot be written (MDATA1.MDR is marked read-only.)";
                Check("a game folder that cannot be written: Read-only on the page's banner, and why", (page.Banner.IsVisible, page.BannerText.Text, page.OpenCaption.Text), (true, (string?)cannot, (string?)"View the tables:"));
                var gr = page.Editor(null, GameDataKind.Races)!;
                Check("...its editor: Read-only on its banner, no Save", (gr.Writable, gr.SaveButton.IsVisible, gr.Banner.Text), (false, false, (string?)cannot));
                Check("...an edit refused, saying why", gr.SetField("BonusPoints", "3"), cannot);
            }
            finally { File.SetAttributes(mdata1, File.GetAttributes(mdata1) & ~FileAttributes.ReadOnly); }
        }

        // a world another program has open: its copies and the game folder
        CopyIn(gameEdit, tw.Dir, "Mine");
        var was = WorldLock.IsRunning;
        try
        {
            File.WriteAllText(new SaveFolder(tw.Dir).LockFile, System.Text.Json.JsonSerializer.Serialize(new WorldLock.Holder(424242, Environment.MachineName, DateTime.UtcNow, DateTime.UtcNow)));
            WorldLock.IsRunning = (pid, _) => pid == 424242;
            using var held = ToolWorld.Open(tw.Dir, ApiChecks.Options(gameEdit));
            var hp = GameDataPage.For(held)!;
            foreach (var row in hp.Rows)
            {
                hp.CopyList.SelectedItem = row;
                Pump();
                Check($"a world OpenDejenol has open, {row.Name}: Read-only on the banner, and why", (hp.Banner.IsVisible, hp.BannerText.Text), (true, (string?)GameDataPage.HeldText));
            }
            Check("...the game folder's editor and the copy's: read-only, the same reason, no Save",
                  (hp.Editor(null, GameDataKind.Items)!.Banner.Text, hp.Editor("Mine", GameDataKind.Items)!.Banner.Text, hp.Editor("Mine", GameDataKind.Items)!.SaveButton.IsVisible),
                  ((string?)GameDataPage.HeldText, (string?)GameDataPage.HeldText, false));
        }
        finally
        {
            WorldLock.IsRunning = was;
            File.Delete(new SaveFolder(tw.Dir).LockFile);
        }

        // a world in a zip: its copies are read from the zip, and only shown
        string zipPath = Path.Combine(scratch, "gamedata-world.zip");
        if (File.Exists(zipPath)) File.Delete(zipPath);
        System.IO.Compression.ZipFile.CreateFromDirectory(copiesWorld, zipPath);
        using (var zw = ToolWorld.Open(zipPath, ApiChecks.Options(game)))
        {
            var zp = GameDataPage.For(zw);
            if (zp == null) { Fail("a world in a zip: the Game data page", "none was made"); return; }
            Check("a world in a zip: the page, its copies listed from the zip, the one played on marked",
                  $"{string.Join("|", zp.Rows.Skip(1).Select(r => r.Name))} {zp.Rows.First(r => r.Played).Name}", "From elsewhere|Hard mode|Items only|My edits My edits");
            zp.CopyList.SelectedItem = zp.Rows.First(r => r.Name == "Items only");
            Pump();
            Check("...a copy: Read-only on the banner, and why; only what it holds opens; no Play on this; no line on where copies go",
                  (zp.Banner.IsVisible, zp.BannerText.Text, string.Join(",", zp.OpenButtons.Where(b => b.Value.IsEnabled).Select(b => b.Key)), zp.ChooseButton.IsEnabled, zp.WhereText.IsVisible),
                  (true, (string?)GameDataPage.ZipText, "Items", false, false));
            var zv = zp.Editor("My edits", GameDataKind.Monsters)!;
            Check("...its editor: the zip's records, Read-only and why, no Save",
                  (zv.Listed.Count, zv.Writable, zv.SaveButton.IsVisible, zv.Banner.Text),
                  (MdrLoader.LoadMonsters(GameFiles.RealDataFile(game, "MDATA5.MDR")).Count, false, false, (string?)GameDataPage.ZipText));
            zp.CopyList.SelectedItem = zp.Rows[0];
            Pump();
            Check("...the game folder too (a zip has no saves folder to keep the files it would replace)", (zp.BannerText.Text, zp.Editor(null, GameDataKind.Items)!.Writable), ((string?)GameDataPage.ZipText, false));
        }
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
        page.CopyList.SelectedItem = page.Rows.First(r => r.Name == "My edits");
        Pump();
        Check("the main window has the Game data page, the world's theme (Light)", ToolPalette.IsLight, true);
        Shot(main, "gamedata-copies-light", "Light");
        Theme("Dark");
        Shot(main, "gamedata-copies-dark", "Dark");

        var rows = new Dictionary<GameDataKind, int> { [GameDataKind.Items] = 1, [GameDataKind.Monsters] = 2, [GameDataKind.Spells] = 1, [GameDataKind.Races] = 1, [GameDataKind.Guilds] = 0 };
        foreach (var kind in GameDataEditor.Kinds)
        {
            var ed = page.Editor("My edits", kind)!;
            ed.Show(main);
            ed.ShowRecord(rows[kind]);
            if (kind == GameDataKind.Items) ed.SetField("Att", "40000");   // a refusal, to be seen
            if (kind == GameDataKind.Monsters) ed.SetField("Hits", "250"); // an edit not saved yet
            string name = "gamedata-" + kind.ToString().ToLowerInvariant();
            Theme("Light");
            Shot(ed, name + "-light", "Light");
            Theme("Dark");
            Shot(ed, name + "-dark", "Dark");
            ed.Discard();
            ed.Close();
        }
        var gv = page.Editor(null, GameDataKind.Items)!;
        gv.Show(main);
        gv.ShowRecord(1);
        Theme("Light");
        Shot(gv, "gamedata-game-items-light", "Light");
        gv.Close();
        main.Close();
        Pump();
    }

    /// <summary>
    /// A copy made as the player makes one: the folder <c>gamedata/&lt;name&gt;/</c> in the world and the
    /// game folder's <paramref name="files"/> (all five when none are named) copied into it. Its folder.
    /// </summary>
    private static string CopyIn(string game, string world, string name, params string[] files)
    {
        string d = new SaveFolder(world).GameDataCopyDir(name);
        Directory.CreateDirectory(d);
        foreach (string f in files.Length > 0 ? files : GameDataCopy.Files) File.Copy(GameFiles.RealDataFile(game, f), Path.Combine(d, f));
        return d;
    }

    /// <summary>The game folder's five files: hash, size, written and created times.</summary>
    private static string SourceState(string game) =>
        string.Join("; ", GameDataCopy.Files.Select(f =>
        {
            var fi = new FileInfo(GameFiles.RealDataFile(game, f));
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
    private static double Loaded(object record, string field)
    {
        int br = field.IndexOf('[');
        object? v = record.GetType().GetProperty(br < 0 ? field : field[..br])?.GetValue(record);
        if (br >= 0 && v is Array a) v = a.GetValue(int.Parse(field[(br + 1)..^1], CultureInfo.InvariantCulture));
        return v == null ? double.NaN : Convert.ToDouble(v, CultureInfo.InvariantCulture);
    }
}
