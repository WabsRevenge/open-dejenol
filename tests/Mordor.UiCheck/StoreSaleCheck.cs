using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Mordor.App;
using Mordor.Core;
using Mordor.Modding;

/// <summary>
/// A sale and a buy in the General Store, as a player sees them: the list stays where it was and the
/// highlight on its row (sub260A 1, FRMCTYS.BAS:548-552, 1011-1016), only the rows that changed are
/// drawn again (the list is not given new rows), a new item's row comes in where it goes; the Items
/// page's row for the slot sold from shows it empty and the other rows are the same rows; the seller's
/// log takes one record and a party member the sale did not touch none. Without mods and with the
/// Quality of Life mod's store columns, whose cells stay as they were on the rows a sale left alone.
/// </summary>
static class StoreSaleCheck
{
    public static int Run(string game)
    {
        Console.WriteLine("\nGeneral Store: a sale and a buy change only the rows they change:");
        int failed = 0;
        void Check(string what, object? got, object? want)
        {
            bool ok = Equals(got, want);
            Console.WriteLine($"  {(ok ? "ok  " : "FAIL")}  {what}" + (ok ? "" : $": got {got}, want {want}"));
            if (!ok) failed++;
        }
        void Pump()
        {
            for (int i = 0; i < 4; i++) { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
        }
        Mdata1.LoadFrom(game); RaceData.LoadFrom(game); GuildData.LoadFrom(game);
        var items = MdrLoader.LoadItems(Path.Combine(game, "MDATA3.MDR"));
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

        foreach (bool withQol in new[] { false, true })
        {
            string tag = withQol ? "QoL's store columns on" : "no mods";
            string scratch = Path.Combine(Path.GetTempPath(), "mordor-uicheck-storesale-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(scratch);
            string? savesWas = Environment.GetEnvironmentVariable(Saves.EnvDir);
            var hostWas = ModHost.Active;
            CityWindow? town = null;
            try
            {
                Environment.SetEnvironmentVariable(Saves.EnvDir, scratch);
                string settings = Path.Combine(scratch, "settings.ini");
                if (withQol) File.WriteAllText(settings, "[Mod:QoL]\nEnabled=True\nStoreSlotColumns=True\n");
                var host = new ModHost(new ModSettingsStore(settings), _ => { });
                if (withQol) { host.Discover(new[] { ModsFolder() }); host.LoadEnabled(); }
                ModHost.Active = host;
                if (withQol && !host.Live.Any(m => m.Id == "QoL")) { Console.WriteLine("  FAIL  the QoL mod did not load"); failed++; continue; }

                var plain = items.Where(i => i.Id > 0 && i.Cursed == 0 && i.Price > 0 && !ItemUse.IsGuildIssued(i)).ToList();
                // what is sold: one item already on the shelf (its count goes up), one that is not (its row comes in)
                var stock = StoreStock.CreateInitial(items);
                var shelfIds = new HashSet<short>();
                foreach (var it in plain.Take(120)) { stock.Add(it.Id, ItemAlignment.Neutral); shelfIds.Add(it.Id); }
                var onShelf = plain[60];
                var offShelf = plain.Skip(120).First(i => !stock.AnyInStock(i.Id));
                stock.Save(scratch);
                Character Member(string name) => new()
                {
                    Name = name, Race = RaceData.All[0].Name, CurHits = 100, MaxHits = 100, GoldOnHand = 1_000,
                    Guilds = { new GuildMembership { Guild = GuildData.All[0].Name, Level = 20, Experience = 2_000_000 } },
                };
                var seller = Member("Seller");
                var other = Member("Bystander");
                seller.Pack[3] = new InventorySlot { ItemId = onShelf.Id, Known = IdLevel.All, Alignment = ItemAlignment.Neutral };
                seller.Pack[4] = new InventorySlot { ItemId = offShelf.Id, Known = IdLevel.All, Alignment = ItemAlignment.Neutral };
                seller.Save(scratch, SaveCause.Created);
                other.Save(scratch, SaveCause.Created);
                var folder = new SaveFolder(scratch);
                int Lines(Character c) => File.ReadAllLines(Path.Combine(folder.CharactersDir, c.Id + ".jsonl")).Length;

                town = new CityWindow(new Party(seller, other), game) { Width = 1400, Height = 1000 };
                town.Show(); Pump();
                typeof(CityWindow).GetMethod("ShowStore", flags)!.Invoke(town, new object?[] { null, new RoutedEventArgs() });
                Pump();
                var page = (ContentControl)typeof(CityWindow).GetProperty("ServicePage", flags)!.GetValue(town)!;
                var grid = page.GetVisualDescendants().OfType<DataGrid>().First();
                var sell = page.GetVisualDescendants().OfType<Button>().First(b => b.Content is TextBlock { Text: "Sell" });
                var idBox = ((Canvas)sell.Parent!).Children.OfType<TextBox>().First();
                var packList = town.FindControl<ListBox>("PackList")!;

                short IdOf(object line) => ((Item)line.GetType().GetProperty("Item")!.GetValue(line)!).Id;
                string InfoOf(object line) => (string)line.GetType().GetProperty("Info")!.GetValue(line)!;
                List<object> Shown() => ((System.Collections.IEnumerable)grid.ItemsSource!).Cast<object>().ToList();
                int TopRow() => grid.GetVisualDescendants().OfType<DataGridRow>().Where(r => r.IsVisible && r.Bounds.Bottom > r.Bounds.Height / 2)
                    .Select(r => r.Index).Where(i => i >= 0).DefaultIfEmpty(0).Min();
                // the modded cells' text of the rows realized, by item (QoL's Slot and Worn)
                Dictionary<short, string> ModCells() => grid.GetVisualDescendants().OfType<DataGridRow>().Where(r => r.DataContext != null)
                    .GroupBy(r => IdOf(r.DataContext!)).ToDictionary(g => g.Key,
                        g => string.Join("|", g.First().GetVisualDescendants().OfType<Border>().Select(b => b.Child).OfType<TextBlock>().Select(t => t.Text)));

                // the list scrolled part way down and a row highlighted, as a player leaves it before selling
                var all = Shown();
                grid.ScrollIntoView(all[^1], null); Pump();
                grid.ScrollIntoView(all[40], null); Pump();
                var litRow = grid.GetVisualDescendants().OfType<DataGridRow>().Where(r => r.IsVisible && r.DataContext != null)
                    .OrderBy(r => r.Index).Skip(2).First();
                var cell = litRow.GetVisualDescendants().OfType<DataGridCell>().First();
                var p = cell.TranslatePoint(new Point(cell.Bounds.Width / 2, cell.Bounds.Height / 2), town)!.Value;
                town.MouseDown(p, MouseButton.Left); town.MouseUp(p, MouseButton.Left); Pump();
                // the row's alignment choice, when it is up: its first button that can be pressed
                string Caption(Button x) => string.Join("", x.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text)).Replace("_", "");
                var pick = page.GetVisualDescendants().OfType<Button>().FirstOrDefault(x => x.IsEffectivelyVisible && x.IsEffectivelyEnabled && Caption(x) is "U" or "G" or "N" or "E");
                if (pick != null)
                {
                    var q = pick.TranslatePoint(new Point(pick.Bounds.Width / 2, pick.Bounds.Height / 2), town)!.Value;
                    town.MouseDown(q, MouseButton.Left); town.MouseUp(q, MouseButton.Left); Pump();
                }
                short litId = grid.SelectedItem is object sel ? IdOf(sel) : (short)-1;

                void Sell(int slot)
                {
                    idBox.Text = (slot + 1).ToString();
                    Pump();
                    sell.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Pump();
                }

                // ---- a sale of an item the shelf has: its count goes up, nothing else is drawn again
                var source = grid.ItemsSource;
                var before = Shown();
                int top = TopRow();
                var cellsBefore = ModCells();
                var packBefore = packList.ItemsSource!.Cast<object>().ToList();
                int sellerLines = Lines(seller), otherLines = Lines(other);
                int at = before.FindIndex(l => IdOf(l) == onShelf.Id);
                string infoBefore = InfoOf(before[at]);
                Sell(3);
                var after = Shown();
                Check($"{tag}: a sale: the list keeps its rows (no new ItemsSource)", ReferenceEquals(grid.ItemsSource, source), true);
                Check($"{tag}: ...every row but the one sold into the very same row it was",
                      Enumerable.Range(0, before.Count).Count(i => !ReferenceEquals(before[i], after[i])), 1);
                Check($"{tag}: ...that row's count up one", InfoOf(after[at]) != infoBefore, true);
                Check($"{tag}: ...the list where it was (its top row) and the highlight on its row", (TopRow(), grid.SelectedItem is object s1 ? IdOf(s1) : (short)-1), (top, litId));
                if (withQol)
                {
                    var cellsAfter = ModCells();
                    Check($"{tag}: ...QoL's cells on the rows left alone as they were",
                          cellsBefore.Where(kv => kv.Key != onShelf.Id && cellsAfter.ContainsKey(kv.Key)).All(kv => cellsAfter[kv.Key] == kv.Value) && cellsBefore.Count > 0, true);
                }
                var packAfter = packList.ItemsSource!.Cast<object>().ToList();
                Check($"{tag}: ...the Items page: slot 4 now empty, the other 39 rows the same rows",
                      (seller.Pack[3] is not { ItemId: > 0 }, Enumerable.Range(0, packBefore.Count).Count(i => !ReferenceEquals(packBefore[i], packAfter[i]))), (true, 1));
                // the bystander changed only by the play clock (sub16F8 counts every member's time): a record of
                // that alone, or none when the clock has not ticked between the two saves
                string? NewSet(Character c, int was) => Lines(c) == was ? null
                    : System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllLines(Path.Combine(folder.CharactersDir, c.Id + ".jsonl"))[^1])!["set"]!.AsObject().Select(kv => kv.Key).Aggregate((a, b) => a + "," + b);
                Check($"{tag}: ...the seller's log one record more; the bystander's at most one, of its play time alone",
                      (Lines(seller) - sellerLines, Lines(other) - otherLines <= 1, NewSet(other, otherLines) is null or "PlaySeconds"), (1, true, true));

                // ---- a sale of an item the shelf has not: its row comes in, in its place, the list where it was
                before = Shown();
                top = TopRow();
                Sell(4);
                after = Shown();
                int inAt = after.FindIndex(l => IdOf(l) == offShelf.Id);
                Check($"{tag}: a sale of an item the shelf lacked: its row comes in, the others kept, the list not given new rows",
                      (ReferenceEquals(grid.ItemsSource, source), after.Count - before.Count, inAt >= 0, after.Where(l => IdOf(l) != offShelf.Id).SequenceEqual(before)), (true, 1, true, true));
                Check($"{tag}: ...the list where it was (its top row, or as far down as it goes) and the highlight on its row",
                      (TopRow() == top || inAt < top, grid.SelectedItem is object s2 ? IdOf(s2) : (short)-1), (true, litId));
            }
            catch (Exception ex) { Console.WriteLine($"  FAIL  {tag}: could not be driven: {ex.GetType().Name}: {ex.Message}"); failed++; }
            finally
            {
                try { town?.Close(); Pump(); } catch { }
                ModHost.Active = hostWas;
                Environment.SetEnvironmentVariable(Saves.EnvDir, savesWas);
                if (new DirectoryInfo(scratch).Parent?.FullName != Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath())))
                    throw new InvalidOperationException("Refusing cleanup outside the store sale test folder.");
                try { Directory.Delete(scratch, true); } catch { }
            }
        }
        return failed;
    }

    /// <summary>The bundled mods beside the build of the game (src/Mods/ShipMods.targets).</summary>
    static string ModsFolder()
    {
        string? root = AppContext.BaseDirectory;
        while (root != null && !File.Exists(Path.Combine(root, "Mordor.sln"))) root = Path.GetDirectoryName(root.TrimEnd(Path.DirectorySeparatorChar));
        string? mods = root == null ? null : new[] { "Release", "Debug" }
            .Select(c => Path.Combine(root, "src", "Mordor.App", "bin", c, "net10.0", "mods"))
            .FirstOrDefault(d => Directory.Exists(Path.Combine(d, "QoL")));
        return mods ?? throw new DirectoryNotFoundException("no build of Mordor.App with its mods folder");
    }
}
