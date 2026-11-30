using OpenDejenol.SaveTool;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Mordor.Core;
using Mordor.Core.GameData;
using Mordor.Core.Storage;
using Mordor.Core.Storage.Tool;
using static SaveToolCheck.Checks;

namespace SaveToolCheck;

/// <summary>
/// The game data editor's Dungeon tab (docs/GAME_EDITOR.md, "Game data"), headless, on the invented
/// FixtureGame in a game folder of its own: a square's features ticked, its room changed, a room's
/// spawn kinds and lair, a teleporter and a chute changed, one emptied and an empty slot filled again;
/// a room the level cannot hold refused and Save off until put right; saved in place, read back by the
/// game's own MdrLoader.LoadDungeon with those values, every other byte of MDATA11 as it was (the same
/// edits made over the bytes read give the file byte for byte); Read-only with no Save on a world
/// open read-only. The tab drawn in Light and Dark, saved as PNGs with --shots.
/// </summary>
internal static class DungeonChecks
{
    private static string? _shots;

    private static void Pump()
    {
        for (int i = 0; i < 6; i++) { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
    }

    private static void Shot(Window w, string name, string theme)
    {
        ToolPalette.Apply(theme);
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
        Section("the game data editor's Dungeon tab: MDATA11 edited in place, square by square (OpenDejenol.SaveTool)");
        _shots = shots;
        if (Application.Current == null)
            AppBuilder.Configure<ToolApp>().UseSkia().UseHarfBuzz()
                .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
                .WithInterFont().SetupWithoutStarting();

        string game = Path.Combine(scratch, "game-dungeon");
        FixtureGame.Write(game);
        string mdata11 = GameFiles.DataFile(game, DungeonTable.File);
        byte[] before = File.ReadAllBytes(mdata11);
        var verdictBefore = GameFiles.Check(game).Verdict;
        var tw = TestWorld.Make(Path.Combine(scratch, "dungeon-world"));

        Check("the dungeon read as the loader reads it: levels, sizes, teleporters and chutes",
              string.Join(" ", DungeonTable.FromBytes(before).Levels.Select(l => $"{l.Width}x{l.Height}/{l.TeleporterSlots}/{l.ChuteSlots}")),
              string.Join(" ", MdrLoader.LoadDungeon(mdata11).Select(f => $"{f.Width}x{f.Height}/{f.Teleporters.Count}/{f.Chutes.Count}")));
        Check("...an unchanged dungeon's bytes the file's", DungeonTable.FromBytes(before).Bytes().AsSpan().SequenceEqual(before), true);
        // the game's own MDATA11 ends 14 bytes into its last record (the last chute slot of level 15): the
        // loader reads what is missing as zeros, and so does the editor; it keeps the file that long
        byte[] cut = before[..^14];
        var shortTable = DungeonTable.FromBytes(cut);
        Check("a file that ends part way through its last record: read, the missing bytes zeros, its length kept",
              $"{shortTable.Levels.Count} {shortTable.Bytes().Length}", $"{DungeonTable.FromBytes(before).Levels.Count} {cut.Length}");

        // the same edits made over the bytes read, to hold the saved file to byte for byte
        var expected = DungeonTable.FromBytes(before);

        using (var world = ToolWorld.Open(tw.Dir, ApiChecks.Options(game)))
        {
            var page = GameDataPage.For(world);
            if (page == null) { Fail("the Game data page", "none was made"); return; }
            // the page's own editor, in a window as the main window shows it, its Dungeon tab chosen
            var ed = page.Shown;
            ed?.ShowDungeon();
            if (ed?.Dungeon == null) { Fail("the Dungeon tab", ed == null ? "no editor on the page" : "it did not open"); return; }
            var host = new Window { Width = 1000, Height = 700, Content = page };
            ToolApp.Dress(host);
            host.Show();
            Pump();
            var d = ed.Dungeon;
            Check("...the editor opened on its Dungeon tab, after the five tables", $"{ed.TableTabs.SelectedItem} {string.Join(",", ed.TableTabs.ItemsSource!.Cast<string>())} {ed.ShowingDungeon}", "Dungeon Items,Monsters,Spells,Races,Guilds,Dungeon True");
            Check("...level 1 drawn, no square chosen yet", (d.Map.View?.Width, d.SquareHeading.Text), ((int?)d.Table.Levels[0].Width, (string?)"Click a square."));
            Check("...the features and the room off until a square is chosen", (d.Features[Floor.PIT].IsEnabled, d.Spawns[MonsterKind.Dragon].IsEnabled, ed.SaveButton.IsEnabled), (false, false, false));

            // ---- a square: a feature ticked, its room changed
            d.Map.Chosen = (2, 2);
            Pump();
            long flags = d.Table.Flags(1, 2, 2);
            Check("square (2, 2): its features ticked as the file has them", d.Features.Where(kv => kv.Value.IsChecked == true).Select(kv => kv.Key).Aggregate(0L, (a, b) => a | (1L << b)), flags);
            bool pitWas = d.Features[Floor.PIT].IsChecked == true;
            d.Features[Floor.PIT].IsChecked = !pitWas;
            Pump();
            expected.SetFlag(1, 2, 2, Floor.PIT, !pitWas);
            Check("...pit ticked: in the bytes, the map drawn from them, Save on", (d.Table.Flags(1, 2, 2) == expected.Flags(1, 2, 2), d.Map.View!.Seen[2 * d.Table.Levels[0].Width + 2] == expected.Flags(1, 2, 2), ed.SaveButton.IsEnabled), (true, true, true));
            int roomWas = d.Table.AreaId(1, 2, 2);
            int roomNow = roomWas == 4 ? 3 : 4;
            Check("...its room: shown, \"integer [0, 200]\" beside it", (d.RoomBox.Text, d.RoomHint.Text), ((string?)roomWas.ToString(), (string?)"integer [0, 200]"));
            Check("...a room the level has no record for: refused, kept in its box, Save off", (d.SetRoom("201"), d.HasRefused, ed.SaveButton.IsEnabled),
                  ((string?)"A room is 0 to 200: the level holds 201 room records.", true, false));
            Check("...not a number: refused", d.SetRoom("x"), "The room is a whole number.");
            d.RoomBox.Text = roomNow.ToString();
            Pump();
            expected.SetAreaId(1, 2, 2, roomNow);
            Check("...room " + roomNow + ": taken, Save on again", (d.Table.AreaId(1, 2, 2), d.HasRefused, ed.SaveButton.IsEnabled), ((short)roomNow, false, true));

            // ---- the room: a spawn kind and the lair
            int mask = d.Table.Area(1, roomNow).SpawnMask;
            bool dragonWas = (mask & (1 << (int)MonsterKind.Dragon)) != 0;
            Check("room " + roomNow + ": its spawn kinds ticked as the file has them", d.Spawns[MonsterKind.Dragon].IsChecked == true, dragonWas);
            d.Spawns[MonsterKind.Dragon].IsChecked = !dragonWas;
            Pump();
            expected.SetSpawnMask(1, roomNow, dragonWas ? mask & ~(1 << (int)MonsterKind.Dragon) : mask | (1 << (int)MonsterKind.Dragon));
            Check("...Dragon toggled", d.Table.Area(1, roomNow).SpawnMask, expected.Area(1, roomNow).SpawnMask);
            var lair = d.LairBox.ItemsSource!.Cast<DungeonPane.LairChoice>().First(c => c.Id > 0 && c.Id != d.Table.Area(1, roomNow).Lair);
            d.LairBox.SelectedItem = lair;
            Pump();
            expected.SetLair(1, roomNow, lair.Id);
            Check("...a lair chosen by name: its Id written", d.Table.Area(1, roomNow).Lair, lair.Id);

            // ---- level 2: its teleporter and chute
            d.LevelBox.SelectedItem = 2;
            Pump();
            var tps = d.Teleporters.ItemsSource!.Cast<DungeonPane.TeleporterRow>().ToList();
            var chs = d.Chutes.ItemsSource!.Cast<DungeonPane.ChuteRow>().ToList();
            Check("level 2: its teleporter and chute listed, squares from 0 as the map counts them", $"{string.Join("; ", tps)} | {string.Join("; ", chs)}", "(8, 16) to (14, 13) on level 2 | (3, 15), 1 level down");
            d.Map.Chosen = (5, 5);
            Pump();
            Check("...every teleporter and chute slot used: Add here off", (d.AddTeleporter.IsEnabled, d.AddChute.IsEnabled), (false, false));
            d.Teleporters.SelectedItem = tps[0];
            Pump();
            Check("...a teleporter chosen into its boxes", string.Join(",", d.TeleporterBoxes.Select(b => b.Text)), "8,16,14,13,2");
            d.TeleporterBoxes[2].Text = "20";
            d.TeleporterBoxes[4].Text = "3";
            Check("...sent to (20, 13) on level 3: Set", d.SetTeleporter(), true);
            expected.SetTeleporter(2, 0, new DungeonTable.Teleporter(9, 17, 21, 14, 3));
            d.TeleporterBoxes[0].Text = "99999";
            Check("...a square past what the file holds: refused", (d.SetTeleporter(), d.Verdict.Text), (false, (string?)"Its square is an integer [-32769, 32766]."));
            d.Chutes.SelectedItem = d.Chutes.ItemsSource!.Cast<DungeonPane.ChuteRow>().First();
            Pump();
            d.ChuteBoxes[2].Text = "2";
            Check("...the chute two levels down: Set", d.SetChute(), true);
            expected.SetChute(2, 0, new DungeonTable.Chute(4, 16, 2));
            // emptied, then the empty slot filled at the chosen square
            d.Chutes.SelectedItem = d.Chutes.ItemsSource!.Cast<DungeonPane.ChuteRow>().First();
            d.RemoveChute();
            Pump();
            Check("...the chute removed: none listed, Add here on", (d.Chutes.ItemsSource!.Cast<object>().Count(), d.AddChute.IsEnabled), (0, true));
            Check("...Add here: a chute at (5, 5), one level down", (d.AddChuteHere(), string.Join("; ", d.Chutes.ItemsSource!.Cast<object>())), (true, "(5, 5), 1 level down"));
            expected.SetChute(2, 0, new DungeonTable.Chute(6, 6, 1));

            // ---- saved in place, read back by the game's loader, every other byte as it was
            Check("Save: written", ed.Save(), null);
            byte[] after = File.ReadAllBytes(mdata11);
            Check("...the file byte for byte the bytes read with the same edits made: every other byte as it was", after.AsSpan().SequenceEqual(expected.Bytes()), true);
            var changed = Enumerable.Range(0, before.Length).Where(i => before[i] != after[i]).Select(i => i / DungeonTable.RecordLength + 1).Distinct().Count();
            True("...only the records edited changed (a square, two rooms' records at most, a teleporter, a chute)", changed > 0 && changed <= 5, changed.ToString());
            var floors = MdrLoader.LoadDungeon(mdata11);
            var one = floors[0];
            int w1 = one.Width;
            Check("...read back by MdrLoader: the square's pit and room", ((one.Fields[2 * w1 + 2].Flags & (1L << Floor.PIT)) != 0, one.Fields[2 * w1 + 2].AreaId), (!pitWas, (short)roomNow));
            Check("...the room's lair and Dragon", (one.Areas[roomNow].LairId, (one.Areas[roomNow].SpawnMask & (1 << (int)MonsterKind.Dragon)) != 0), (lair.Id, !dragonWas));
            Check("...level 2's teleporter and chute", ($"{floors[1].Teleporters[0].X2},{floors[1].Teleporters[0].Z2}", $"{floors[1].Chutes[0].X},{floors[1].Chutes[0].Y},{floors[1].Chutes[0].Depth}"), ("21,3", "6,6,1"));
            Check("...nothing left to save", (ed.HasEdits, ed.SaveButton.IsEnabled), (false, false));
            Check("...the game still reads it as the same game (full or shareware) as before", GameFiles.Check(game).Verdict, verdictBefore);
            d.LevelBox.SelectedItem = 1;
            d.Map.Chosen = (2, 2);
            Shot(host, "gamedata-dungeon-light", "Light");
            Shot(host, "gamedata-dungeon-dark", "Dark");
            ToolPalette.Apply("Light");
            ed.Discard();
            host.Close();
        }

        // ---- Read-only: a world open read-only shows the dungeon, nothing to tick, no Save
        using (var ro = ToolWorld.Open(tw.Dir, ApiChecks.Options(game, readOnly: true)))
        {
            var page = GameDataPage.For(ro)!;
            var ed = page.Shown!;
            ed.ShowDungeon();
            Pump();
            var d = ed.Dungeon!;
            d.Map.Chosen = (2, 2);
            Pump();
            True("a world open read-only: the Dungeon tab with the page's Read-only banner, the boxes off, no Save",
                 page.Banner.IsVisible && page.BannerText.Text?.StartsWith("Read-only") == true && !d.Features[Floor.PIT].IsEnabled && !d.Spawns[MonsterKind.Dragon].IsEnabled
                 && !d.LairBox.IsEnabled && d.RoomBox.IsReadOnly && !ed.SaveButton.IsVisible, page.BannerText.Text);
        }
        Check("...and the file not written by it", File.ReadAllBytes(mdata11).AsSpan().SequenceEqual(expected.Bytes()), true);
    }
}
