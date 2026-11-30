using System.Text.Json;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using Mordor.Core;
using Mordor.Core.Storage.Tool;
using OpenDejenol.SaveTool;
using static SaveToolCheck.Checks;

namespace SaveToolCheck;

/// <summary>
/// The editor's windows in Avalonia's headless platform (docs/GAME_EDITOR.md, "The editor"): the main
/// window with the game data chosen and the new pages (Parties, World, Mods, Backups); the character
/// editor's every page, a save made through it and a refusal shown in it; the World page's every part;
/// the upgrade box on a 0.1 character, with and without a name to ask; Import... bringing the
/// original's saves into an empty folder. Each drawn in Light and in Dark on the game's window ground,
/// and saved as a PNG when asked (--shots).
/// </summary>
internal static class EditorWindowChecks
{
    private static void Pump() => WindowChecks.Pump();
    private static string? _shots;

    private static TabItem? PageOf(ToolMainWindow main, string header) =>
        main.Pages.Items.OfType<TabItem>().FirstOrDefault(t => t.Header as string == header);

    private static T? Inner<T>(TabItem? tab) where T : class => (tab?.Content as Border)?.Child as T;

    private static void Both(Window w, string name, Action? between = null)
    {
        WindowChecks.Theme("Light");
        between?.Invoke();
        WindowChecks.Ground(name, WindowChecks.Shot(w, name + "-light", into: _shots), "Light");
        WindowChecks.Theme("Dark");
        between?.Invoke();
        WindowChecks.Ground(name, WindowChecks.Shot(w, name + "-dark", into: _shots), "Dark");
    }

    public static void Run(string scratch, string? shots)
    {
        Section("the editor's windows, headless, in Light and Dark (OpenDejenol.SaveTool)");
        WindowChecks.Setup();
        _shots = shots;
        string game = Game(scratch);
        var ew = EditorWorld.Make(Path.Combine(scratch, "editor-window-world"), game);
        var options = new ToolOptions { By = "Game Editor test", GameDir = game, Clock = () => new DateTime(2026, 11, 28, 14, 0, 0, DateTimeKind.Utc) };

        var main = new ToolMainWindow();
        main.OpenWorld(ew.Dir, options);
        main.Show();
        Pump();
        Check("the main window reads the game data from the game folder given", main.GameData?.Folder, game);
        True("...and says so on its header", main.GameDataText.Text?.Contains(game) == true, main.GameDataText.Text);
        Check("the editor's pages beside Characters", string.Join(", ", main.Pages.Items.OfType<TabItem>().Select(t => t.Header)), "Characters, Game data, Parties, World, Mods, Backups");
        var rows = main.CharacterList.ItemsSource!.Cast<ToolMainWindow.Row>().ToList();
        main.CharacterList.SelectedItem = rows.First(r => r.Id == ew.Id("Mira"));
        Pump();
        Check("Mira chosen: a double-click edits, Delete on, Upgrade off; Import... off (the world has characters)", (main.CanEdit, main.DeleteButton.IsEnabled, main.UpgradeButton.IsEnabled, main.ImportButton.IsEnabled), (true, true, false, false));
        Both(main, "editor-main");
        main.CharacterList.SelectedItem = rows.First(r => r.Id == "kaizen.json");
        Pump();
        Check("Old Bran's 0.1 file: Upgrade and Delete on, no editing", (main.UpgradeButton.IsEnabled, main.DeleteButton.IsEnabled, main.CanEdit), (true, true, false));
        main.CharacterList.RaiseEvent(new Avalonia.Input.TappedEventArgs(Avalonia.Input.InputElement.DoubleTappedEvent, null!));
        Pump();
        Check("...a double-click on it opens no editor (Edit is off)", main.OwnedWindows.OfType<CharacterEditWindow>().Count(), 0);

        // ---- the upgrade box: the rename box's check, a name asked only when one is needed, the shared file's warning
        var up = new UpgradeDialog(main.World!, main.Selected!);
        up.Show(main);
        Pump();
        True("the upgrade box for Old Bran (kaizen.json): no name asked, the Kaizen mod's warning, Upgrade on",
             !up.NameBox.IsVisible && up.Warning.IsVisible && up.Warning.Text == "Its file was shared with the Kaizen mod's file; its progress may have been overwritten." && up.UpgradeButton.IsEnabled
             && (up.UpgradeButton.Content as string) == "Upgrade", up.Warning.Text);
        Both(up, "upgrade-shared");
        var ru = up.Commit();
        True("...Upgrade: a 0.2 log now, the box closed", ru.Ok && !up.IsVisible, ru.Text);
        main.Fill();
        Pump();
        rows = main.CharacterList.ItemsSource!.Cast<ToolMainWindow.Row>().ToList();
        Check("...listed as Old Bran, v0.2, OK", rows.FirstOrDefault(r => r.Id == ru.NewId) is { } nb ? (nb.Name, nb.Version, nb.Status) : default, ("Old Bran", "v0.2", "OK"));
        main.CharacterList.SelectedItem = rows.First(r => r.Id == "TOBIN.json");
        Pump();
        var up2 = new UpgradeDialog(main.World!, main.Selected!);
        up2.Show(main);
        Pump();
        True("the upgrade box for TOBIN, whose name Tobin has: the name asked, said taken, Upgrade off, no warning",
             up2.NameBox.IsVisible && !up2.Warning.IsVisible && up2.Verdict.Text?.Contains("taken") == true && !up2.UpgradeButton.IsEnabled, up2.Verdict.Text);
        Both(up2, "upgrade-name");
        up2.NameBox.Text = "Tobias";
        Pump();
        True("...a free name: Upgrade on", up2.UpgradeButton.IsEnabled && up2.Verdict.Text?.StartsWith("\"Tobias\" is free.") == true, up2.Verdict.Text);
        var ru2 = up2.Commit();
        True("...upgraded as Tobias", ru2.Ok, ru2.Text);
        main.Fill();
        Pump();
        rows = main.CharacterList.ItemsSource!.Cast<ToolMainWindow.Row>().ToList();
        main.CharacterList.SelectedItem = rows.First(r => r.Id == ew.Id("Mira"));
        Pump();

        // ---- the character editor, every page
        main.CharacterList.SelectedItem = rows.First(r => r.Id == ew.Id("Mira"));
        Pump();
        main.CharacterList.RaiseEvent(new Avalonia.Input.TappedEventArgs(Avalonia.Input.InputElement.DoubleTappedEvent, null!));
        Pump();
        var tapped = main.OwnedWindows.OfType<CharacterEditWindow>().ToList();
        Check("a double-click on Mira opens her editor", tapped.Count, 1);
        foreach (var w in tapped) w.Close();
        Pump();
        var e = main.OpenEditor();
        if (e == null) { Fail("the character editor", "it did not open"); return; }
        e.Show(main);
        Pump();
        Check("the editor's pages", string.Join(", ", e.Tabs.Items.OfType<TabItem>().Select(t => t.Header)), "Stats and gold, Guilds, Pack, Bank, Location, Ailments, Companions, Raw JSON");
        Check("...Mira's stats and gold in its boxes", (e.StatBoxes[1].Text, e.GoldBox.Text), ("13", "1,500"));
        var statTexts = e.Tabs.Items.OfType<TabItem>().First().GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").ToList();
        Check("...each stat's range said as \"X to Y\" alone", statTexts.Count(t => System.Text.RegularExpressions.Regex.IsMatch(t, @"^\d+ to \d+$")), 6);
        True("...no race name, Currency or rule notes on the page, nothing on the foot line", !statTexts.Any(t => t.StartsWith("a ") || t.Contains("Currency") || t.Contains("held to")) && e.Verdict.Text == "", e.Verdict.Text);
        Check("...the Ailments page's State: Alive, Dead and Stone offered, Alive chosen", $"{string.Join(",", e.LifeBox.ItemsSource!.Cast<Life>())} {e.LifeBox.SelectedItem}", "Alive,Dead,Stone Alive");
        Check("...her race and alignment in their boxes, every MDATA1 race offered", $"{e.RaceBox.SelectedItem} {e.AlignmentBox.SelectedItem} {e.RaceBox.ItemsSource!.Cast<string>().Count()}", $"{e.Draft.Race} {e.Draft.Alignment} {RaceData.All.Count}");
        var otherRace = RaceData.All.First(r => r.Name != e.Draft.Race);
        e.RaceBox.SelectedItem = otherRace.Name;
        Pump();
        Check("...another race chosen: the ranges are that race's", e.StatRanges[0].Text, $"{otherRace.Min[0]} to {otherRace.Max[0] + 5}");
        e.RaceBox.SelectedItem = e.Draft.Race;
        Pump();
        // whole gold only: a fraction refused in the window before anything is written
        e.GoldBox.Text = "12.5";
        True("...gold 12.5: refused, \"Gold is a whole number.\"", e.Commit() == null && e.Verdict.Text == "Gold is a whole number." && e.IsVisible, e.Verdict.Text);
        e.GoldBox.Text = "1,500";
        e.Verdict.Text = "";
        // the guilds: all of MDATA1's, in its order, with a status; the buttons greyed where they do nothing
        var guildRows = e.GuildRows();
        Check("...the Guilds page lists every guild in MDATA1's order", string.Join(",", guildRows.Select(r => r.Guild)), string.Join(",", GuildData.All.Select(g => g.Name)));
        Check("...exactly one active, her first guild", string.Join(",", guildRows.Where(r => r.Status == CharacterEditWindow.GuildRow.ActiveStatus).Select(r => r.Guild)), e.Draft.Guilds[0].Guild);
        Check("...members and not joined as the draft has them", guildRows.Count(r => r.Status != CharacterEditWindow.GuildRow.NotJoinedStatus), e.Draft.Guilds.Count);
        var notJoined = guildRows.First(r => r.M == null);
        e.GuildList.SelectedIndex = guildRows.IndexOf(notJoined);
        Pump();
        Check("...a guild not joined chosen: Join on; Set, Make active, Leave off", (e.GuildJoin.IsEnabled, e.GuildSet.IsEnabled, e.GuildMakeActive.IsEnabled, e.GuildLeave.IsEnabled), (true, false, false, false));
        e.GuildJoin.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Pump();
        Check("...Join: a member at level 1, in the same place on the list, Join off now, Make active and Leave on",
              (e.GuildRows().First(r => r.Guild == notJoined.Guild) is { Status: CharacterEditWindow.GuildRow.MemberStatus, M.Level: 1 }, e.GuildList.SelectedIndex, e.GuildJoin.IsEnabled, e.GuildMakeActive.IsEnabled, e.GuildLeave.IsEnabled),
              (true, guildRows.IndexOf(notJoined), false, true, true));
        e.GuildList.SelectedIndex = e.GuildRows().FindIndex(r => r.IsActive);
        Pump();
        Check("...the active guild chosen: Set on; Join, Make active, Leave off", (e.GuildSet.IsEnabled, e.GuildJoin.IsEnabled, e.GuildMakeActive.IsEnabled, e.GuildLeave.IsEnabled), (true, false, false, false));
        e.GuildList.SelectedIndex = guildRows.IndexOf(notJoined);
        Pump();
        e.GuildLeave.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Pump();
        Check("...Leave: not joined again, the draft's guilds as they were", (e.GuildRows().First(r => r.Guild == notJoined.Guild).Status, e.Draft.Guilds.Count), (CharacterEditWindow.GuildRow.NotJoinedStatus, guildRows.Count(r => r.M != null)));
        Check("...her pack's forty slots, the worn dagger marked", e.PackList.ItemsSource!.Cast<CharacterEditWindow.SlotRow>().Count(), 40);
        True("...the worn dagger marked", e.PackList.ItemsSource!.Cast<CharacterEditWindow.SlotRow>().Any(r => r.Slot == 1 && r.Item == "Test Dagger" && r.Note.Contains("worn")));
        string[] names = { "stats", "guilds", "pack", "bank", "location", "ailments", "companions", "raw" };
        for (int i = 0; i < names.Length; i++)
        {
            e.Tabs.SelectedIndex = i;
            Pump();
            Both(e, "edit-" + names[i]);
        }
        // a refusal stays in the window
        string xWas = e.XBox.Text ?? "";
        e.XBox.Text = "999";
        Pump();
        var refused = e.Commit();
        True("a square off the level saved from the editor: refused before the confirmation, said in the window", refused == null && e.Verdict.Text?.Contains("(999,") == true && e.IsVisible, e.Verdict.Text);
        Check("...the editor's buttons: Save and Cancel", string.Join(",", e.GetVisualDescendants().OfType<Button>().Select(b => b.Content as string).Where(s => s is "Save" or "Cancel" or "Close")), "Save,Cancel");
        Both(e, "edit-refused");
        // then a save through it: gold, and a sword put in the pack
        e.XBox.Text = xWas;
        e.GoldBox.Text = "2,750";
        e.Tabs.SelectedIndex = 2;
        var pp = e.PackPage;
        Check("...the pack's columns: an Identified one", string.Join(",", pp.List.Parent is Border { Parent: DockPanel dp } ? dp.GetLogicalDescendants().OfType<TextBlock>().Take(6).Select(t => t.Text) : Array.Empty<string>()), "Slot,Item,Alignment,Identified,Charges,");
        pp.List.SelectedIndex = 1;
        Pump();
        Check("...the worn dagger chosen: shown in the boxes, and open to change", $"{pp.Item.Chosen?.Name} {pp.Set.IsEnabled} {pp.Empty.IsEnabled} {pp.Align.IsEnabled} {pp.Known.IsEnabled} {pp.Charges.IsEnabled}", "Test Dagger True True True True True");
        pp.List.SelectedIndex = 0;
        Pump();
        Check("...the hands chosen: nothing to change", $"{pp.Set.IsEnabled} {pp.Empty.IsEnabled} {pp.Align.IsEnabled}", "False False False");
        pp.List.SelectedIndex = 5;
        Pump();
        Check("...an empty slot chosen: the boxes clear, Set on, Empty off", $"{pp.Item.Chosen == null} [{pp.Charges.Text}] {pp.Known.SelectedItem == null} {pp.Set.IsEnabled} {pp.Empty.IsEnabled}", "True [] True True False");
        pp.Item.Search.Text = "Test Sword";
        Pump();
        pp.Item.Matches.SelectedIndex = 0;
        Pump();
        Check("...the sword picked: the first alignment MDATA3 gives it, Completely identified; every alignment offered",
              $"{pp.Align.SelectedItem} {pp.Known.SelectedItem} {pp.Align.ItemsSource!.Cast<ItemAlignment>().Count()}",
              $"{ItemAlignments.All.First(a => ToolGameData.AllowsAlignment(pp.Item.Chosen!, a))} {IdLevel.All} {ItemAlignments.All.Count()}");
        pp.Set.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Pump();
        True("...Set: the sword put in slot 5, unworn, completely identified", e.Draft.Pack[5] is { ItemId: 3, Known: IdLevel.All, Equipped: false }, $"{e.Draft.Pack[5]?.ItemId} {e.Draft.Pack[5]?.Known}");
        pp.List.SelectedIndex = 4;
        Pump();
        pp.List.SelectedIndex = 5;
        Pump();
        var sword = e.Draft.Pack[5]!;
        Check("...slot 5 chosen again: the sword, its alignment, Completely and its charges in the boxes, Empty on",
              $"{pp.Item.Chosen?.Id} {pp.Align.SelectedItem} {pp.Known.SelectedItem} {pp.Charges.Text} {pp.Empty.IsEnabled}",
              $"3 {sword.Alignment} {IdLevel.All} {sword.Charges} True");
        var otherAlign = pp.Align.ItemsSource!.Cast<ItemAlignment>().Last();
        pp.Align.SelectedItem = otherAlign;
        pp.Known.SelectedItem = IdLevel.Mostly;
        pp.Set.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Pump();
        True("...its alignment and identification changed and Set: the same sword, the row saying Mostly",
             e.Draft.Pack[5] is { ItemId: 3, Known: IdLevel.Mostly } s5 && s5.Alignment == otherAlign && s5.SlotCursed == sword.SlotCursed
             && pp.List.ItemsSource!.Cast<CharacterEditWindow.SlotRow>().ElementAt(5).Known == "Mostly",
             $"{e.Draft.Pack[5]?.Alignment} {e.Draft.Pack[5]?.Known}");
        // the confirmation lists every change, one a line, before anything is written
        int linesBefore = File.ReadAllLines(ew.LogPath("Mira")).Length;
        var pending = e.Pending();
        Check("...Save's confirmation: who, then each change",
              pending == null ? null : e.ConfirmText(pending),
              $"These changes will be applied to Mira ({ew.Id("Mira")}):\n- Gold on hand: 1,500 → 2,750\n- Pack slot 5: (empty) → Test Sword, {otherAlign}, mostly identified, {sword.Charges} charges");
        Check("...nothing written by it", File.ReadAllLines(ew.LogPath("Mira")).Length, linesBefore);
        var saved = e.Commit();
        True("...Save: written, the window closed", saved is { Ok: true } && !e.IsVisible, saved?.Text);
        using (var doc = JsonDocument.Parse(File.ReadAllLines(ew.LogPath("Mira"))[^1]))
            Check("...one record, detail \"gold, pack\"", (doc.RootElement.GetProperty("cause").GetString(), doc.RootElement.GetProperty("detail").GetString()), ("edited in Save Tool", "gold, pack"));
        main.Fill();
        Pump();

        // ---- the name, in the editor: checked as typed, confirmed, then the rename record
        rows = main.CharacterList.ItemsSource!.Cast<ToolMainWindow.Row>().ToList();
        main.CharacterList.SelectedItem = rows.First(r => r.Id == ru2.NewId);
        Pump();
        var en = main.OpenEditor();
        if (en == null) { Fail("the editor on Tobias", "it did not open"); return; }
        en.Show(main);
        Pump();
        Check("Tobias's editor: his name in the box, nothing said", (en.NameBox.Text, en.NameVerdict.Text), ("Tobias", ""));
        en.NameBox.Text = "mira";
        Pump();
        True("...\"mira\": taken by Mira, ignoring case", en.NameVerdict.Text?.Contains("Mira") == true, en.NameVerdict.Text);
        en.NameBox.Text = "To|bias";
        Pump();
        Check("...\"To|bias\": the game's own box", en.NameVerdict.Text, NameRules.Box(NameProblem.Bar).Text);
        True("...Save with it: refused, nothing asked", en.Pending() == null && en.Verdict.Text == NameRules.Box(NameProblem.Bar).Text, en.Verdict.Text);
        en.NameBox.Text = "  Tobiah ";
        Pump();
        Check("...\"  Tobiah \": free, stored without its spaces; the last refusal cleared", (en.NameVerdict.Text, en.Verdict.Text), ("\"Tobiah\" is free.", ""));
        Both(en, "edit-name");
        var renaming = en.Pending();
        Check("...the confirmation: the rename alone", renaming == null ? null : string.Join("|", renaming), "Name: Tobias → Tobiah");
        var rn = en.Commit();
        True("...Save: renamed, the window closed", rn is { Ok: true } && !en.IsVisible, rn?.Text);
        main.Fill();
        Pump();
        Check("...the list shows Tobiah", main.CharacterList.ItemsSource!.Cast<ToolMainWindow.Row>().First(r => r.Id == ru2.NewId).Name, "Tobiah");

        // ---- Parties
        main.Pages.SelectedItem = PageOf(main, "Parties");
        Pump();
        var parties = Inner<PartiesPage>(PageOf(main, "Parties"));
        Check("Parties: Mira's party listed, with Tobin", parties?.List.ItemsSource?.Cast<PartyView>().Select(p => $"{p.LeaderName}: {string.Join(",", p.Members.Select(m => m.Name))}").FirstOrDefault(), "Mira: Tobin");
        Both(main, "page-parties");
        if (parties != null)
        {
            parties.Members[1].SelectedIndex = parties.Members[1].ItemsSource!.Cast<object>().ToList().FindIndex(x => x.ToString()!.Contains("Pell"));
            var r = parties.Save();
            True("...Pell added to it from the page", r is { Ok: true }, r?.Text);
        }

        // ---- World, every part
        main.Fill();
        main.Pages.SelectedItem = PageOf(main, "World");
        Pump();
        var world = Inner<WorldPage>(PageOf(main, "World"));
        if (world == null) { Fail("the World page", "it is not there"); return; }
        Check("World: the automap's level 1 drawn, 3 squares explored", world.Grid.View?.Explored.Count, 3);
        // the rooms of level 1 on its map: room 3 holds two rats (EditorWorld); a click on one of its squares says so, its squares lit
        var lv1 = main.GameData!.Level(1)!;
        int sq3 = Enumerable.Range(0, lv1.Width * lv1.Height).First(i => lv1.Fields[i].AreaId == 3);
        world.RoomGrid.Chosen = (sq3 % lv1.Width, sq3 / lv1.Width);
        Pump();
        True("...the rooms: the level drawn, the rooms holding something shaded, a click on room 3 says its two rats and lights its squares",
             world.RoomGrid.View?.Width == lv1.Width && world.RoomGrid.Marked?.Contains(sq3) == true && world.RoomText.Text?.StartsWith("Room 3,") == true
             && world.RoomText.Text.Contains("standing: 2 Fixture Rat") && world.RoomGrid.Highlight?.Count == Enumerable.Range(0, lv1.Width * lv1.Height).Count(i => lv1.Fields[i].AreaId == 3), world.RoomText.Text);
        Check("...the store's shelves by item", world.StoreList.ItemsSource?.Cast<WorldPage.ShelfRow>().Count(), 2);
        Check("...the Library's records", world.LibraryList.ItemsSource?.Cast<WorldPage.LibraryRow>().Select(r => r.What).Order().FirstOrDefault(), "Fixture Rat");
        Check("...the Hall's twelve records", world.HallList.ItemsSource?.Cast<WorldPage.HallRow>().Count(), 12);
        Check("...the guildmasters: the Nomads Mira's", world.MasterList.ItemsSource?.Cast<WorldPage.MasterRow>().First().Holder, "Mira");
        Check("...the pens: one line a creature, its Good, Neutral and Evil counts", world.PenList.ItemsSource?.Cast<WorldPage.PenRow>().Select(r => $"{r.Name} {string.Join(",", r.Counts)}").Single(),
              "Fixture Goblin " + string.Join(",", new[] { ItemAlignment.Good, ItemAlignment.Neutral, ItemAlignment.Evil }.Select(a => main.World!.Pens(out _)!.Entries.Where(e => e.Align == a).Sum(e => e.Count))));
        Check("...the guild log's lines", world.LogList.ItemsSource?.Cast<WorldPage.LogRow>().Count(), 3);
        // the store offers every alignment (the game world's rules are the player's to break), and no page states a rule
        var alignBoxes = world.GetLogicalDescendants().OfType<ComboBox>().Where(c => c.ItemsSource is IEnumerable<ItemAlignment>).ToList();
        Check("...the store's alignments: all four; the pens': Good, Neutral, Evil",
              string.Join(" | ", alignBoxes.Select(c => string.Join(",", ((IEnumerable<ItemAlignment>)c.ItemsSource!).Select(a => a.ToString())))),
              $"{string.Join(",", ItemAlignments.All)} | Good,Neutral,Evil");
        True("...Library, Hall of Records and Guildmasters: no note under their buttons; Restore to default, not Put back",
             !world.GetLogicalDescendants().OfType<TextBlock>().Any(t => t.Text is string s && (s.StartsWith("Forgetting a record") || s.StartsWith("Puts the")))
             && world.GetLogicalDescendants().OfType<Button>().Count(b => b.Content as string == "Restore to default") == 2
             && !world.GetLogicalDescendants().OfType<Button>().Any(b => b.Content as string == "Put back"));
        True("...no note of a shelf's or a pen's limit", !world.GetLogicalDescendants().OfType<TextBlock>().Any(t => t.Text is string s && (s.Contains("A shelf holds") || s.Contains("A pen holds"))));
        world.Grid.Chosen = (2, 2);
        world.Tabs.SelectedIndex = 0;
        Pump();
        True("...a square said in words, no flag number, no note under the buttons",
             world.SquareText.Text?.StartsWith("(2, 2): explored") == true && world.SquareText.Text?.Contains("0x") == false
             && !world.GetLogicalDescendants().OfType<TextBlock>().Any(t => t.Text is string s && s.StartsWith("The automap is the world")), world.SquareText.Text);
        Check("...the flags' words", AutomapGrid.Words((1L << Floor.WALL_EAST) | (1L << Floor.DOOR_NORTH) | (1L << Floor.STAIRS_UP)), "wall east, door north, stairs up");
        True("...the map's squares as large as its room allows, larger than the smallest", world.Grid.Cell > AutomapGrid.MinCell, $"{world.Grid.Cell}");
        string[] parts = { "automap", "rooms", "store", "library", "hall", "guildmasters", "pens", "guildlog" };
        for (int i = 0; i < parts.Length; i++)
        {
            world.Tabs.SelectedIndex = i;
            Pump();
            Both(main, "page-world-" + parts[i]);
        }

        // ---- Mods, Backups
        main.Pages.SelectedItem = PageOf(main, "Mods");
        Pump();
        var mods = Inner<ModsPage>(PageOf(main, "Mods"));
        True("Mods: kaizen.json listed and shown", mods?.Raw.Text?.Contains("\"Version\":2") == true, mods?.Raw.Text);
        Both(main, "page-mods");
        main.Pages.SelectedItem = PageOf(main, "Backups");
        Pump();
        var backups = Inner<BackupsPage>(PageOf(main, "Backups"));
        Check("Backups: none taken by the edits, the Backup button on", (backups?.List.ItemsSource?.Cast<BackupFile>().Count(), backups?.Preview.Text, backups?.TakeButton.IsEnabled, backups?.TakeButton.Content as string), ((int?)0, (string?)"No backups yet.", (bool?)true, (string?)"Backup"));
        if (backups != null)
        {
            var tk = backups.Take(main.World!);
            Pump();
            True("...Backup: the game's daily backup, listed and chosen, said", tk.Ok && backups.List.ItemsSource!.Cast<BackupFile>().Count() == 1
                 && backups.List.SelectedItem is BackupFile { Kind: "daily" } && backups.Preview.Text?.StartsWith("Backup taken: daily-") == true, backups.Preview.Text);
        }
        Both(main, "page-backups");

        // ---- Import...: the original's saves into a saves folder with no world yet, in the convert box
        main.Pages.SelectedIndex = 0;
        string empty = Directory.CreateDirectory(Path.Combine(scratch, "editor-window-import")).FullName;
        string data = Path.Combine(scratch, "editor-window-original-data");
        System.IO.Compression.ZipFile.ExtractToDirectory(At("tests", "fixtures", "original-data.zip"), data);
        main.OpenWorld(empty, options);
        Pump();
        Check("an empty saves folder opened, the game folder chosen: Import... on", (main.World?.Kind, main.ImportButton.IsEnabled), ((WorldKind?)WorldKind.Empty, true));
        var imp = new ConvertDialog(main.World!, "Game Editor test", importFrom: data);
        imp.Show(main);
        Pump();
        True("the import box: ready, into this folder, Import on", imp.ConvertButton.IsEnabled && (imp.ConvertButton.Content as string) == "Import" && imp.Destination.Text == empty && imp.Verdict.Text?.StartsWith("Ready to import") == true, imp.Verdict.Text);
        var first = imp.Run();
        Pump();
        True("...Import: the names the world cannot hold asked for in the box, as the convert box asks them, nothing written",
             first.Status == ConvertStatus.RenamesNeeded && first.Renames.Count > 0 && first.Renames.All(n => imp.GetVisualDescendants().OfType<TextBox>().Any(t => t.Text == n.Name))
             && !Directory.Exists(Path.Combine(empty, SaveFolder.CharactersName)), imp.Verdict.Text);
        Both(imp, "import-names");
        int n = 0;
        foreach (var box in imp.GetVisualDescendants().OfType<TextBox>().Where(t => first.Renames.Any(r => r.Name == t.Text)).ToList()) box.Text = "Imported" + n++;
        Pump();
        var done = imp.Run();
        True("...each given one: imported, the box saying so", done.Status == ConvertStatus.Done && imp.Imported && imp.Verdict.Text?.StartsWith("Imported") == true, done.Error ?? imp.Verdict.Text);
        imp.Close();
        main.OpenWorld(empty, options);
        Pump();
        rows = main.CharacterList.ItemsSource!.Cast<ToolMainWindow.Row>().ToList();
        Check("...the folder opened again: a 0.2 world, its characters all OK and v0.2, Import... off now",
              (main.World?.Kind, rows.Count > 2 && rows.All(r => r.Status == "OK" && r.Version == "v0.2"), main.ImportButton.IsEnabled), ((WorldKind?)WorldKind.V02, true, false));
        True("...a world the check finds nothing in: nothing shown above the list", !main.Problems.IsVisible && main.Report is { Findings.Count: 0 },
             string.Join(" | ", main.Report?.Findings.Select(f => f.ToString()) ?? Array.Empty<string>()));
        main.Close();
        Pump();
    }

    private static Button? FindButton(Control root, string text)
    {
        if (root is Button b && b.Content as string == text) return b;
        IEnumerable<Control> kids = root switch
        {
            Panel p => p.Children,
            ContentControl cc when cc.Content is Control c => new[] { c },
            Decorator d when d.Child is Control c => new[] { c },
            ItemsControl ic => ic.Items.OfType<Control>(),
            _ => Array.Empty<Control>(),
        };
        if (root is TabControl tc) kids = tc.Items.OfType<TabItem>().Select(t => t.Content).OfType<Control>();
        if (root is ScrollViewer sv && sv.Content is Control svc) kids = new[] { svc };
        foreach (var k in kids)
            if (FindButton(k, text) is Button found) return found;
        return null;
    }
}
