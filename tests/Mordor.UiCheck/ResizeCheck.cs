using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Mordor.App;
using Mordor.Core;
using Mordor.Modding;

/// <summary>
/// Free window sizes, the Quality of Life mod's (1.15.0), through the mod API's
/// <see cref="ModUI.FreeResize"/>: Objects &amp; Spells and Party Information, which the original holds to
/// their proportions (FRMCHAR3.BAS:419-429, FRMGROUP.BAS:112-121), dragged to any height. The base game,
/// with no mod or with the setting off, keeps the original's ratio. Held here:
/// <list type="bullet">
/// <item>with no mod the grip gives all four proportioned windows - the character window, the Dungeon,
/// Objects &amp; Spells and Party Information - the height their width asks for, in a frame of their own and
/// in the town;</item>
/// <item>with the setting on, the grip drags the two freed windows to any height, the height is saved and
/// opened again as dragged, and the character window's and the Dungeon's still follow their width;
/// unticked, the two are held to their proportions again at once;</item>
/// <item>freed, a tall Objects &amp; Spells shows more pack rows than at its default size, a wide one fills its
/// width; Party Information spreads its rows down a tall window and gives a wide one's room to the names;
/// at a short-wide and a tall-narrow shape (and the default, tall and wide), in both themes, no text in
/// either window is cut short or runs past the window (<see cref="LayoutCheck"/>) and no two controls
/// overlap - and so with the mod's Party Information columns;</item>
/// <item>the General Store, a Fixed Double form with no grip in the base game, freed: a grip, no smaller than
/// its form, more Buy list rows in a taller window and the width to the list in a wider one, nothing cut or run
/// together; unticked with it open, its form's size again; and, with the mod's Slot and Worn columns on and off,
/// dragged larger, then shut by its EXIT, the columns switched, the town shut, or the setting toggled, it opens
/// at the size it has with the page laid out for it - not a form-sized page centred in the larger window.</item>
/// </list>
/// With MORDOR_RESIZE_SHOTS set to a folder, each window at the default, tall and wide shapes is saved
/// there as drawn, &lt;Theme&gt;-&lt;window&gt;-&lt;shape&gt;.png (the Store at its form's size, tall and wide), for a look by eye.
/// </summary>
static class ResizeCheck
{
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    static int _failed;
    static void Check(string what, object? got, object? want)
    {
        bool ok = Equals(got, want);
        Console.WriteLine($"  {(ok ? "ok  " : "FAIL")}  {what}" + (ok ? "" : $": got {got}, want {want}"));
        if (!ok) _failed++;
    }

    // the town's own figures for Party Information and the character window, internal to the game
    static object Of(Type t, string name) => t.GetField(name, Any) is FieldInfo f ? (f.IsLiteral ? f.GetRawConstantValue()! : f.GetValue(null)!) : t.GetProperty(name, Any)!.GetValue(null)!;
    static Size PartyDrawnAt => (Size)Of(typeof(CityWindow), "PartyDrawnAt");
    static Size CharacterDrawnAt => (Size)Of(typeof(CityWindow), "CharacterDrawnAt");
    static double PartyRowHeight => (double)Of(typeof(CityWindow), "PartyRowHeight");
    static double PartyGrowthX => (double)Of(typeof(CityWindow), "PartyGrowthX");
    static double[] PartyColumns => (double[])Of(typeof(CityWindow), "PartyColumns");
    static double PartyRightRoom => (double)Of(typeof(App).Assembly.GetType("Mordor.App.ModSlots")!, "PartyRightRoom");

    /// <summary>The Quality of Life mod's key for Free window sizes, and for its two Party Information columns.</summary>
    const string FreeResize = "FreeResize";
    static readonly string[] Columns = { "XpToNextColumn", "HpSpBars" };
    /// <summary>The Quality of Life mod's key for the Store's Slot and Worn columns.</summary>
    const string StoreSlotColumns = "StoreSlotColumns";

    static void Pump()
    {
        for (int i = 0; i < 6; i++) { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
    }

    static string Size2(double a, double b) => $"{a:0.#}x{b:0.#}";

    /// <summary>The grip at a child's lower right corner dragged by a pointer, in <paramref name="top"/>'s coordinates.</summary>
    static void Drag(Window top, MdiChild child, double dx, double dy)
    {
        var corner = child.TranslatePoint(new Point(child.Bounds.Width - 5, child.Bounds.Height - 5), top)!.Value;
        top.MouseDown(corner, MouseButton.Left); Pump();
        top.MouseMove(corner + new Point(dx / 2, dy / 2)); Pump();
        top.MouseMove(corner + new Point(dx, dy)); Pump();
        top.MouseUp(corner + new Point(dx, dy), MouseButton.Left); Pump();
        Thread.Sleep(600);   // the next press is not a double click
    }

    public static int Run(string game)
    {
        Console.WriteLine("\nFree window sizes (the Quality of Life mod, ModUI.FreeResize); with no mod the original's proportions:");
        _failed = 0;
        Check("the original's four windows held to their proportions, in the base game as in the original",
              string.Join(",", Enum.GetValues<GameWindow>().Where(WindowLayout.KeepsAspect)), "Character,ObjectsAndSpells,Dungeon,Group");
        Check("a mod may free two of them, the ones whose contents have a layout for any shape",
              string.Join(",", Enum.GetValues<GameWindow>().Where(MdiFrame.Freeable)), "ObjectsAndSpells,Group");

        Mdata1.LoadFrom(game); RaceData.LoadFrom(game); GuildData.LoadFrom(game);
        var items = MdrLoader.LoadItems(Path.Combine(game, "MDATA3.MDR"));
        var theme = typeof(App).Assembly.GetType("Mordor.App.ThemeSelection")!;
        var choice = theme.GetNestedType("Choice", Any)!;
        var choiceField = theme.GetField("_choice", Any)!;
        object themeWas = choiceField.GetValue(null)!;
        // taken straight, not chosen: choosing writes settings.ini
        void Theme(string c) { choiceField.SetValue(null, Enum.Parse(choice, c)); theme.GetMethod("Apply", Any)!.Invoke(null, null); Pump(); }

        string scratch = Path.Combine(Path.GetTempPath(), "mordor-uicheck-resize-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(scratch);
        var envWas = new[] { Saves.EnvDir, GameFolder.EnvIni }.ToDictionary(k => k, Environment.GetEnvironmentVariable);
        var hostWas = ModHost.Active;
        string? shots = Environment.GetEnvironmentVariable("MORDOR_RESIZE_SHOTS");
        try
        {
            Environment.SetEnvironmentVariable(Saves.EnvDir, scratch);
            Environment.SetEnvironmentVariable(GameFolder.EnvIni, Path.Combine(scratch, "launch.ini"));
            var plain = new ModHost(new ModSettingsStore(Path.Combine(scratch, "settings.ini")), _ => { });
            var qol = ContrastCheck.QolHost(scratch);
            var qolMod = qol.Live.Single(m => m.Id == "QoL");
            Check("the Quality of Life mod's Free window sizes is on by default", qolMod.Settings.Get(FreeResize), true);

            ModHost.Active = plain;
            Grips(plain, qol, qolMod);

            Character Hero(string name, int hits)
            {
                var c = new Character
                {
                    Name = name, Race = RaceData.All[0].Name, CurHits = hits, MaxHits = 100, CurSpellPoints = 20, MaxSpellPoints = 20, GoldOnHand = 1000,
                    Guilds = { new GuildMembership { Guild = GuildData.All[0].Name, Level = 20, Experience = 2_000_000 } },
                };
                int slot = 1;
                foreach (var it in items.Where(i => i.Id > 0 && i.Cursed == 0 && !ItemUse.IsGuildIssued(i)).Take(12))
                    c.Pack[slot++] = new InventorySlot { ItemId = it.Id, Known = IdLevel.All };
                return c;
            }
            Party Four() => new(Hero("Ada", 100), Hero("Borin", 55), Hero("Cyrene", 9), Hero("Dunstan", 100));

            // the base game: no mod, and the mod with the setting off
            Theme("Dark");
            ModHost.Active = plain;
            HeldInTown(game, "no mod", Four());
            StoreHeld(game, "no mod", Four());
            ModHost.Active = qol;
            qolMod.Settings.Set(FreeResize, false);
            HeldInTown(game, "Free window sizes off", Four());
            StoreHeld(game, "Free window sizes off", Four());
            qolMod.Settings.Set(FreeResize, true);

            // freed, the mod's Party Information columns off, so the rows are the form's own
            foreach (var k in Columns) qolMod.Settings.Set(k, false);
            foreach (string look in new[] { "Light", "Dark" })
            {
                Theme(look);
                Town(game, look, Four, shots, withMods: false);
            }
            // and with them (ShrinkToFit.ExtraWidth): the window as wide as ever, the drawing wider, and
            // still nothing cut or run together at any shape
            foreach (var k in Columns) qolMod.Settings.Set(k, true);
            Theme("Dark");
            Town(game, "Dark", () => new Party(Hero("Ada", 100), Hero("Borin", 55)), shots, withMods: true);
            // the General Store, freed, with the mod's own Slot and Worn columns as it has them by default
            foreach (string look in new[] { "Light", "Dark" })
            {
                Theme(look);
                Store(game, look, Four(), shots, qolMod);
            }
        }
        catch (Exception ex) { Check("the town could be driven", (ex.InnerException ?? ex).GetType().Name + ": " + (ex.InnerException ?? ex).Message, ""); }
        finally
        {
            ModHost.Active = hostWas;
            choiceField.SetValue(null, themeWas);
            theme.GetMethod("Apply", Any)!.Invoke(null, null);
            foreach (var (k, v) in envWas) Environment.SetEnvironmentVariable(k, v);
            Pump();
            try { Directory.Delete(scratch, true); } catch { }
        }
        return _failed;
    }

    /// <summary>
    /// The grip, dragged by a pointer on each of the four proportioned windows MdiFrame.Adopt makes as the
    /// town and the dungeon make them: with no mod, with the mod's setting on, and with it off again.
    /// </summary>
    static void Grips(ModHost plain, ModHost qol, LoadedMod qolMod)
    {
        var host = new MdiHost();
        var top = new Window { Width = 1400, Height = 1100, Content = host };
        top.Show(); Pump();
        try
        {
            var frame = new MdiFrame(host);
            var party = new ElasticCanvas { DrawnHeight = PartyDrawnAt.Height };
            var made = new (GameWindow Which, MdiChild Child)[]
            {
                (GameWindow.Character, frame.Adopt(GameWindow.Character, "Character", new Border(), CharacterDrawnAt)),
                (GameWindow.Dungeon, frame.Adopt(GameWindow.Dungeon, "Dungeon", new Border())),
                (GameWindow.ObjectsAndSpells, frame.Adopt(GameWindow.ObjectsAndSpells, "Objects & Spells", new Border(), ObjectsForm.Client)),
                (GameWindow.Group, frame.Adopt(GameWindow.Group, "Party Information", party, PartyDrawnAt, grow: true)),
            };
            var fit = (ShrinkToFit)made[3].Child.Body!;
            void Through(string mode, bool freed)
            {
                foreach (var (which, child) in made)
                {
                    foreach (var (_, other) in made) other.IsVisible = other == child;
                    var (dw, dh) = WindowLayout.Default(which);
                    child.PlaceAt(new Rect(30, 30, dw, dh)); Pump();
                    Drag(top, child, 40, 200);
                    double w = child.Width, h = child.Height;
                    bool free = freed && MdiFrame.Freeable(which);
                    Check($"{mode}: {which}: the grip dragged 40 across and 200 down " + (free ? "gives it both" : "gives the width, the height following it"),
                          Size2(w, h), free ? Size2(dw + 40, dh + 200) : Size2(dw + 40, WindowLayout.AspectHeight(which, dw + 40)));
                    Drag(top, child, 0, 150);
                    Check($"{mode}: {which}: dragged 150 straight down " + (free ? "it is that much taller" : "nothing changes"),
                          Size2(child.Width, child.Height), free ? Size2(w, h + 150) : Size2(w, h));
                    if (!free) continue;
                    Drag(top, child, 0, -(h + 150));
                    Check($"{mode}: {which}: dragged far up, it stops at its floor, half the default", child.Height, Math.Max(22, WindowLayout.Minimum(which).H));
                    child.PlaceAt(new Rect(30, 30, w, h + 150)); Pump();
                }
                Check($"{mode}: Party Information's drawing zoomed " + (freed ? "by the smaller ratio" : "by the width, as Form_Resize zooms it"), fit.ByWidth, !freed);
            }

            ModHost.Active = plain;
            frame.FollowMods();
            Through("no mod", freed: false);

            ModHost.Active = qol;
            frame.FollowMods();
            Through("Free window sizes on", freed: true);
            // the free heights are saved and opened again as dragged; a placement saved at the old
            // proportion stays as it is
            var leader = new Character { Name = "Grip" };
            leader.Windows = WindowLayout.Fresh();
            frame.Save(new[] { leader });
            var os = leader.WindowFor(GameWindow.ObjectsAndSpells);
            var gr = leader.WindowFor(GameWindow.Group);
            var (ow, oh) = WindowLayout.Default(GameWindow.ObjectsAndSpells);
            var (gw, gh) = WindowLayout.Default(GameWindow.Group);
            Check("saved: Objects & Spells' and Party Information's free heights",
                  $"{os.Height:0.#} {gr.Height:0.#}", $"{oh + 350:0.#} {gh + 350:0.#}");
            foreach (var (_, c) in made) c.PlaceAt(new Rect(0, 0, 100, 100));
            frame.Apply(leader, null); Pump();
            Check("opened again: the free heights as saved",
                  $"{made[2].Child.Height:0.#} {made[3].Child.Height:0.#}", $"{oh + 350:0.#} {gh + 350:0.#}");
            Check("opened again: the character window's and the Dungeon's heights still from their widths",
                  $"{made[0].Child.Height:0.#} {made[1].Child.Height:0.#}",
                  $"{WindowLayout.AspectHeight(GameWindow.Character, made[0].Child.Width):0.#} {WindowLayout.AspectHeight(GameWindow.Dungeon, made[1].Child.Width):0.#}");
            os.Width = ow * 1.3; os.Height = oh * 1.3;
            gr.Width = gw * 1.3; gr.Height = gh * 1.3;
            frame.Apply(leader, null); Pump();
            Check("a placement saved at the form's proportion opens as it was",
                  $"{Size2(made[2].Child.Width, made[2].Child.Height)} {Size2(made[3].Child.Width, made[3].Child.Height)}",
                  $"{Size2(ow * 1.3, oh * 1.3)} {Size2(gw * 1.3, gh * 1.3)}");

            // unticked: held again at once, each at the height its width asks for
            foreach (var (_, c) in made) c.IsVisible = true;
            made[2].Child.PlaceAt(new Rect(30, 30, ow, oh + 300));
            made[3].Child.PlaceAt(new Rect(30, 30, gw, gh + 300)); Pump();
            qolMod.Settings.Set(FreeResize, false);
            frame.FollowMods(); Pump();
            Check("Free window sizes unticked: Objects & Spells and Party Information back to the height their width asks for",
                  $"{made[2].Child.Height:0.#} {made[3].Child.Height:0.#}",
                  $"{WindowLayout.AspectHeight(GameWindow.ObjectsAndSpells, ow):0.#} {WindowLayout.AspectHeight(GameWindow.Group, gw):0.#}");
            Through("Free window sizes off", freed: false);
            qolMod.Settings.Set(FreeResize, true);
            frame.FollowMods(); Pump();
            Check("ticked again: freed again", (made[2].Child.AspectHeight == null, made[3].Child.AspectHeight == null, fit.ByWidth).ToString(), (true, true, false).ToString());
        }
        finally { top.Close(); Pump(); ModHost.Active = plain; }
    }

    /// <summary>
    /// The town in the base game (no mod, or the mod's setting off): the real Objects &amp; Spells and Party
    /// Information windows' grips give the height their width asks for, and Party Information zooms by
    /// the width with its rows as the form lays them.
    /// </summary>
    static void HeldInTown(string game, string mode, Party party)
    {
        CityWindow? town = null;
        try
        {
            town = new CityWindow(party, game) { Width = 1400, Height = 1000 };
            town.Show(); Pump();
            T Get<T>(string name) => (T)typeof(CityWindow).GetField(name, Any)!.GetValue(town)!;
            var host = town.FindControl<MdiHost>("Host")!;
            var rows = town.FindControl<StackPanel>("PartyRows")!;
            var header = town.FindControl<Grid>("PartyHeader")!;
            foreach (var (which, child) in new[] { (GameWindow.ObjectsAndSpells, Get<MdiChild>("_sheetChild")), (GameWindow.Group, Get<MdiChild>("_partyChild")) })
            {
                foreach (var w in host.Windows) w.IsVisible = w == child;
                child.Minimised = false; child.Maximised = false;
                host.BringToFront(child);
                var (dw, dh) = WindowLayout.Default(which);
                child.PlaceAt(new Rect(20, 20, dw, dh)); Pump();
                Drag(town, child, 60, 250);
                Check($"town, {mode}: {which}: the grip gives the width, the height following it (the original's Form_Resize)",
                      Size2(child.Width, child.Height), Size2(dw + 60, WindowLayout.AspectHeight(which, dw + 60)));
                if (which == GameWindow.Group)
                    Check($"town, {mode}: Party Information zoomed by the width, its rows as the form lays them, no room across",
                          (((ShrinkToFit)child.Body!).ByWidth, rows.Spacing, header.ColumnDefinitions[0].Width.Value).ToString(),
                          (true, 0d, PartyColumns[0] * PartyGrowthX).ToString());
            }
        }
        catch (Exception ex) { Check($"town, {mode}: could be driven", (ex.InnerException ?? ex).GetType().Name + ": " + (ex.InnerException ?? ex).Message, ""); }
        finally { try { town?.Close(); Pump(); } catch { } }
    }

    /// <summary>
    /// The General Store, a Fixed Double form the original does not let be resized (frmCityStore, BorderStyle
    /// 3). With no mod, or the setting off, it is its form's size and has no grip; freed, it drags to any size
    /// its form's or larger, the Buy Items list showing more rows in a taller window and taking a wider one's
    /// width, with nothing cut short or run together.
    /// </summary>
    static void Store(string game, string look, Party party, string? shots, LoadedMod qolMod)
    {
        CityWindow? town = null;
        try
        {
            town = new CityWindow(party, game) { Width = 1400, Height = 1000 };
            town.Show(); Pump();
            var host = town.FindControl<MdiHost>("Host")!;
            foreach (var w in host.Windows) w.IsVisible = false;
            typeof(CityWindow).GetMethod("ShowStore", Any)!.Invoke(town, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
            for (int i = 0; i < 3; i++) Pump();
            var services = (System.Collections.IList)typeof(CityWindow).GetField("_services", Any)!.GetValue(town)!;
            object svc = services.Cast<object>().Single(s => Equals(s.GetType().GetField("Key")!.GetValue(s), GameWindow.GeneralStore));
            var child = (MdiChild)svc.GetType().GetField("Child")!.GetValue(svc)!;
            var grid = child.GetVisualDescendants().OfType<DataGrid>().First();
            bool Grip() => ((Border)typeof(MdiChild).GetField("_grip", Any)!.GetValue(child)!).IsVisible;
            int Rows() => (int)Math.Floor((grid.GetVisualDescendants().OfType<DataGridRowsPresenter>().FirstOrDefault()?.Bounds.Height ?? 0) / grid.RowHeight + 0.01);
            double fw = child.Bounds.Width, fh = child.Bounds.Height;
            Check($"{look}: the General Store freed: a grip, and no smaller than its form ({fw:0}x{fh:0})",
                  (Grip(), child.MinWidth, child.MinHeight).ToString(), (true, fw, fh).ToString());
            int formRows = Rows();
            foreach (var (name, sw, sh) in new[] { ("default", 1.0, 1.0), ("tall", 1.0, 1.6), ("wide", 1.6, 1.0), ("large", 1.6, 1.6) })
            {
                double w = Math.Round(fw * sw), h = Math.Round(fh * sh);
                child.PlaceAt(new Rect(20, 20, w, h));
                Pump(); Pump();
                string at = $"{look}: the General Store {name} ({w:0}x{h:0})";
                Check($"{at}: kept at that size", Size2(child.Bounds.Width, child.Bounds.Height), Size2(w, h));
                Weigh(at, town, child, null);
                int rows = Rows();
                if (sh > 1) Check($"{at}: more rows in the Buy list than at its form's size ({formRows})", rows > formRows, true);
                if (sw > 1)
                    Check($"{at}: the Buy list takes the width", grid.Bounds.Width >= w - fw + 200, true);
                if (shots != null && name != "large") Shoot(town, child, Path.Combine(shots, $"{look}-store-{name}.png"));
            }
            // dragged by its grip, and the size kept when it is shut and opened again
            child.PlaceAt(new Rect(20, 20, fw, fh)); Pump();
            Drag(town, child, 100, 150);
            Check($"{look}: the General Store's grip drags it larger", Size2(child.Bounds.Width, child.Bounds.Height), Size2(fw + 100, fh + 150));
            Drag(town, child, -300, -300);
            Check($"{look}: ... and never smaller than its form", Size2(child.Bounds.Width, child.Bounds.Height), Size2(fw, fh));
            // unticked with it open: back to its form's size, and no grip
            child.PlaceAt(new Rect(20, 20, fw + 100, fh + 150)); Pump();
            qolMod.Settings.Set(FreeResize, false);
            for (int i = 0; i < 3; i++) Pump();
            Check($"{look}: Free window sizes unticked with the Store open: its form's size again, no grip",
                  (Size2(child.Bounds.Width, child.Bounds.Height), Grip(), Rows()).ToString(), (Size2(fw, fh), false, formRows).ToString());
            qolMod.Settings.Set(FreeResize, true);
            for (int i = 0; i < 3; i++) Pump();

            // The page laid out for the size the window has, however it came to it: the Buy list and its
            // panel as much wider and taller than at the form's size as the window is, so each keeps the
            // same margins to the window's four sides as at the form's size - not a form-sized page centred
            // in a larger window. The form's size is the window's floor (MinWidth, MinHeight: its form's
            // client and frame, and a mod's columns); a mod's columns widen the list and keep the margins too.
            MdiChild StoreChild()
            {
                var open = (System.Collections.IList)typeof(CityWindow).GetField("_services", Any)!.GetValue(town)!;
                object s = open.Cast<object>().Single(x => Equals(x.GetType().GetField("Key")!.GetValue(x), GameWindow.GeneralStore));
                return (MdiChild)s.GetType().GetField("Child")!.GetValue(s)!;
            }
            DataGrid List(MdiChild c) => c.GetVisualDescendants().OfType<DataGrid>().First();
            // the list's and the panel's margins to the window's left, top, right and bottom
            double[] Margins(MdiChild c)
            {
                var g = List(c);
                var p = (Control)((Control)g.Parent!).Parent!;
                return new[] { g, p }.SelectMany(x =>
                {
                    var r = new Rect(x.TranslatePoint(default, c) ?? default, x.Bounds.Size);
                    return new[] { r.X, r.Y, c.Bounds.Width - r.Right, c.Bounds.Height - r.Bottom };
                }).ToArray();
            }
            string Show(double[] m) => $"list {m[0]:0},{m[1]:0},{m[2]:0},{m[3]:0} panel {m[4]:0},{m[5]:0},{m[6]:0},{m[7]:0}";
            string Laid(MdiChild c, double[] form) =>
                $"list {List(c).Bounds.Width:0}x{List(c).Bounds.Height:0} in {c.Bounds.Width:0}x{c.Bounds.Height:0}, margins {Show(Margins(c))}, at the form size {Show(form)}";
            bool Fits(MdiChild c, double[] form) => Margins(c).Zip(form).All(p => Math.Abs(p.First - p.Second) < 1.01);
            void Exit(MdiChild c)
            {
                var exit = c.GetVisualDescendants().OfType<Button>().Single(b => b.IsEffectivelyVisible && b.Content is TextBlock { Text: "EXIT" });
                exit.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                for (int i = 0; i < 3; i++) Pump();
            }
            void Open()
            {
                typeof(CityWindow).GetMethod("ShowStore", Any)!.Invoke(town, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
                for (int i = 0; i < 3; i++) Pump();
            }
            foreach (bool cols in new[] { true, false })
            {
                qolMod.Settings.Set(StoreSlotColumns, cols);
                for (int i = 0; i < 3; i++) Pump();
                string pass = $"{look}, the Slot and Worn columns {(cols ? "on" : "off")}";
                // shut and opened again, and put at the form's size these columns give
                Exit(StoreChild()); Open();
                var c = StoreChild();
                c.PlaceAt(new Rect(20, 20, c.MinWidth, c.MinHeight)); Pump(); Pump();
                double mw = c.MinWidth, mh = c.MinHeight;
                var form = Margins(c);
                double listW = List(c).Bounds.Width, listH = List(c).Bounds.Height;
                Check($"{pass}: the Store at its form's size ({mw:0}x{mh:0})", Size2(c.Bounds.Width, c.Bounds.Height), Size2(mw, mh));
                Drag(town, c, 120, 90);
                Check($"{pass}: dragged 120 across and 90 down, laid out for it: {Laid(c, form)}", Fits(c, form), true);
                Exit(c); Open();
                c = StoreChild();
                Check($"{pass}: shut by its EXIT and opened again: the size it was dragged to", Size2(c.Bounds.Width, c.Bounds.Height), Size2(mw + 120, mh + 90));
                Check($"{pass}: ... and the page laid out for it, not its form's size in the middle: {Laid(c, form)}", Fits(c, form), true);
                Check($"{pass}: ... the Buy list 120 wider and 90 taller than at the form's size",
                      Size2(Math.Round(List(c).Bounds.Width - listW), Math.Round(List(c).Bounds.Height - listH)), Size2(120, 90));
                // the mod's columns switched the other way with it open at that size, and back
                qolMod.Settings.Set(StoreSlotColumns, !cols);
                for (int i = 0; i < 3; i++) Pump();
                Check($"{pass}: the columns switched {(cols ? "off" : "on")} with it open, laid out for the size it has: {Laid(StoreChild(), form)}", Fits(StoreChild(), form), true);
                qolMod.Settings.Set(StoreSlotColumns, cols);
                for (int i = 0; i < 3; i++) Pump();
                c = StoreChild();
                Check($"{pass}: ... and back {(cols ? "on" : "off")}: the size it was dragged to, laid out for it: {Laid(c, form)}",
                      (Size2(c.Bounds.Width, c.Bounds.Height), Fits(c, form)).ToString(), (Size2(mw + 120, mh + 90), true).ToString());
                // the whole town shut (its placements saved to the party) and opened again
                town.Close(); Pump();
                town = new CityWindow(party, game) { Width = 1400, Height = 1000 };
                town.Show(); Pump();
                foreach (var w in town.FindControl<MdiHost>("Host")!.Windows) w.IsVisible = false;
                Open();
                c = StoreChild();
                Check($"{pass}: the town shut and opened again, the Store opened: the size it was dragged to", Size2(c.Bounds.Width, c.Bounds.Height), Size2(mw + 120, mh + 90));
                Check($"{pass}: ... and the page laid out for it: {Laid(c, form)}", Fits(c, form), true);
                // the setting unticked and ticked again with it open: laid out for the size it comes back at
                qolMod.Settings.Set(FreeResize, false);
                for (int i = 0; i < 3; i++) Pump();
                c = StoreChild();
                Check($"{pass}: Free window sizes unticked with it open: its form's size, laid out for it: {Laid(c, form)}",
                      (Size2(c.Bounds.Width, c.Bounds.Height), Fits(c, form)).ToString(), (Size2(mw, mh), true).ToString());
                qolMod.Settings.Set(FreeResize, true);
                for (int i = 0; i < 3; i++) Pump();
                c = StoreChild();
                Check($"{pass}: ... and ticked again ({c.Bounds.Width:0}x{c.Bounds.Height:0}): laid out for the size it has: {Laid(c, form)}", Fits(c, form), true);
            }
            qolMod.Settings.Set(StoreSlotColumns, true);
            for (int i = 0; i < 3; i++) Pump();
        }
        catch (Exception ex) { Check($"{look}: the General Store could be driven", (ex.InnerException ?? ex).GetType().Name + ": " + (ex.InnerException ?? ex).Message, ""); }
        finally { try { town?.Close(); Pump(); } catch { } }
    }

    /// <summary>The General Store in the base game: its form's size, no grip (FRMCTYS.FRM, BorderStyle 3).</summary>
    static void StoreHeld(string game, string mode, Party party)
    {
        CityWindow? town = null;
        try
        {
            town = new CityWindow(party, game) { Width = 1400, Height = 1000 };
            town.Show(); Pump();
            typeof(CityWindow).GetMethod("ShowStore", Any)!.Invoke(town, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
            for (int i = 0; i < 3; i++) Pump();
            var services = (System.Collections.IList)typeof(CityWindow).GetField("_services", Any)!.GetValue(town)!;
            object svc = services.Cast<object>().Single(s => Equals(s.GetType().GetField("Key")!.GetValue(s), GameWindow.GeneralStore));
            var child = (MdiChild)svc.GetType().GetField("Child")!.GetValue(svc)!;
            bool grip = ((Border)typeof(MdiChild).GetField("_grip", Any)!.GetValue(child)!).IsVisible;
            Check($"town, {mode}: the General Store has no grip and no floor of its own: a Fixed Double form", (grip, child.MinWidth).ToString(), (false, 0d).ToString());
        }
        catch (Exception ex) { Check($"town, {mode}: the General Store could be driven", (ex.InnerException ?? ex).GetType().Name + ": " + (ex.InnerException ?? ex).Message, ""); }
        finally { try { town?.Close(); Pump(); } catch { } }
    }

    /// <summary>How far two controls may share an edge: the form's own buttons overlap by its one-pixel frames (Cast and Info, 15 twips; Equip to Info).</summary>
    const double Seam = 1.5;

    /// <summary>The shapes each freed window is put through: the default, and four others around it.</summary>
    static readonly (string Name, double W, double H, bool Shot)[] Shapes =
    {
        ("default", 1, 1, true), ("tall", 1, 1.6, true), ("wide", 1.6, 1, true),
        ("short-wide", 1.6, 0.6, false), ("tall-narrow", 0.55, 1.6, false),
    };

    static void Town(string game, string look, Func<Party> party, string? shots, bool withMods)
    {
        CityWindow? town = null;
        string pass = withMods ? $"{look}, with the Quality of Life columns" : look;
        try
        {
            town = new CityWindow(party(), game) { Width = 1400, Height = 1000 };
            town.Show(); Pump();
            T Get<T>(string name) => (T)typeof(CityWindow).GetField(name, Any)!.GetValue(town)!;
            var host = town.FindControl<MdiHost>("Host")!;
            var sheet = Get<MdiChild>("_sheetChild");
            var partyWin = Get<MdiChild>("_partyChild");
            var tabs = town.FindControl<TabControl>("SheetTabs")!;
            var pack = town.FindControl<ListBox>("PackList")!;
            var box = town.FindControl<ElasticCanvas>("PartyBox")!;
            var header = town.FindControl<Grid>("PartyHeader")!;
            var rows = town.FindControl<StackPanel>("PartyRows")!;
            Check($"{pass}: Free window sizes on: both windows freed (MdiFrame.FollowMods)", (sheet.AspectHeight == null, partyWin.AspectHeight == null).ToString(), (true, true).ToString());
            if (withMods)
                Check($"{pass}: the mod's columns are up", string.Join(",", header.Children.OfType<TextBlock>().Where(t => Equals(t.Tag, "mod-party-column")).Select(t => t.Text)), "HP/SP,Next");

            var shown = host.Windows.ToDictionary(w => w, w => w.IsVisible);
            foreach (var (which, child) in new[] { (GameWindow.ObjectsAndSpells, sheet), (GameWindow.Group, partyWin) })
            {
                if (withMods && which != GameWindow.Group) continue;
                // the window alone on the frame, so nothing else is weighed or drawn over it
                foreach (var w in host.Windows) w.IsVisible = w == child;
                child.Minimised = false; child.Maximised = false;
                host.BringToFront(child);
                var (dw, dh) = WindowLayout.Default(which);
                string name = which == GameWindow.Group ? "Party Information" : "Objects & Spells";
                int defaultRows = 0;
                foreach (var shape in Shapes)
                {
                    double w = Math.Round(Math.Max(child.MinWidth, dw * shape.W)), h = Math.Round(Math.Max(child.MinHeight, dh * shape.H));
                    child.PlaceAt(new Rect(20, 20, w, h));
                    Pump(); Pump();
                    string at = $"{pass}: {name} {shape.Name} ({w:0}x{h:0})";
                    Check($"{at}: kept at that size", $"{child.Bounds.Width:0.#}x{child.Bounds.Height:0.#}", $"{w:0.#}x{h:0.#}");
                    if (which == GameWindow.ObjectsAndSpells)
                    {
                        foreach (int tab in new[] { 1, 2, 0 })   // Spells, Companions, and Items last, for the picture
                        {
                            tabs.SelectedIndex = tab;
                            Pump(); Pump();
                            Weigh($"{at}, {((TabItem)tabs.Items[tab]!).Header}", town, child,
                                  (a, b) => a is Button && b == pack || b is Button && a == pack);
                            if (shots != null && shape.Shot && tab == 1) Shoot(town, child, Path.Combine(shots, $"{look}-objects-spells-{shape.Name}.png"));
                        }
                        int seen = PackRowsShown(pack);
                        if (shape.Name == "default") defaultRows = seen;
                        if (shape.Name == "tall")
                            Check($"{at}: more pack rows than at the default ({defaultRows})", seen > defaultRows, true);
                        if (shape.Name == "wide")
                        {
                            // the tab control, the page and the list fill the width: no band beside them
                            var page = (Control)pack.Parent!;
                            double body = child.Bounds.Width - 2;
                            Check($"{at}: the tab control fills the window across", tabs.Bounds.Width >= body - 5, true);
                            Check($"{at}: the pack list and its bar reach across the page as at the default size",
                                  page.Bounds.Width - (Canvas.GetLeft(town.FindControl<ScrollBar>("PackScroll")!) + town.FindControl<ScrollBar>("PackScroll")!.Bounds.Width) < 70, true);
                        }
                    }
                    else
                    {
                        Weigh(at, town, child, null);
                        double k = box.Bounds.Height / box.DrawnHeight;
                        var r = rows.Children.OfType<Control>().ToList();
                        double pitch = r.Count > 1 ? r[1].TranslatePoint(default, box)!.Value.Y - r[0].TranslatePoint(default, box)!.Value.Y : PartyRowHeight;
                        Check($"{at}: the rows a row's height times the Elastic's stretch apart ({k:0.##})", Math.Abs(pitch - PartyRowHeight * Math.Max(1, k)) < 1.05, true);
                        if (shape.Name == "tall")
                            Check($"{at}: the rows spread down the extra height", pitch > PartyRowHeight + 1, true);
                        // Option's heading (or the last mod column's) ends where it does at the form's own
                        // proportion, against the drawing's right: the room went to the names
                        var last = header.Children.OfType<TextBlock>().OrderBy(t => t.TranslatePoint(default, box)!.Value.X).Last();
                        double lastRight = last.TranslatePoint(new Point(last.Bounds.Width, 0), box)!.Value.X;
                        double spare = box.Bounds.Width - ((ShrinkToFit)box.Parent!).LaidOutWidth;
                        Check($"{at}: no blank band across: the last heading ends {box.Bounds.Width - lastRight:0.#} from the drawing's right",
                              box.Bounds.Width - lastRight < (withMods ? PartyRightRoom + 8 : 8), true);
                        if (shape.Name == "wide")
                            Check($"{at}: the names have the room across ({spare:0} pixels more)", spare > 20 && header.ColumnDefinitions[0].Width.Value > PartyColumns[0] * PartyGrowthX + 20, true);
                    }
                    if (shots != null && shape.Shot) Shoot(town, child, Path.Combine(shots, $"{look}-{(which == GameWindow.Group ? (withMods ? "party-qol" : "party") : "objects")}-{shape.Name}.png"));
                }
                // back to its default, and the rows close up again
                child.PlaceAt(new Rect(20, 20, dw, dh)); Pump(); Pump();
                if (which == GameWindow.Group)
                {
                    Check($"{pass}: Party Information back at its default: no room across, the names' column as drawn",
                          header.ColumnDefinitions[0].Width.Value, PartyColumns[0] * PartyGrowthX);
                    // with no mod column the drawing is the form's own proportion, and its rows lie as the form has them
                    if (!withMods) Check($"{pass}: Party Information back at its default: the rows close up", rows.Spacing, 0d);
                }
            }
            foreach (var (w, v) in shown) w.IsVisible = v;
        }
        catch (Exception ex) { Check($"{pass}: the town could be driven", (ex.InnerException ?? ex).GetType().Name + ": " + (ex.InnerException ?? ex).Message + (ex.InnerException ?? ex).StackTrace, ""); }
        finally { try { town?.Close(); Pump(); } catch { } }
    }

    /// <summary>The pack rows wholly in view in the list.</summary>
    static int PackRowsShown(ListBox pack)
    {
        var viewer = pack.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
        if (viewer == null) return 0;
        return pack.GetVisualDescendants().OfType<ListBoxItem>().Count(i =>
            i.IsEffectivelyVisible && i.TranslatePoint(default, viewer) is Point p && p.Y >= -0.5 && p.Y + i.Bounds.Height <= viewer.Viewport.Height + 0.5);
    }

    /// <summary>
    /// The window's text cut short or past the window (LayoutCheck), and any two of its controls
    /// overlapping: each text by its ink, each button, list, bar, box and picture by its bounds, as drawn
    /// in the window. <paramref name="allowed"/> names a pair meant to overlap (Equip to Info over the
    /// pack list, as bm14.png has them at the form's own size).
    /// </summary>
    static void Weigh(string at, Window town, MdiChild child, Func<Control, Control, bool>? allowed)
    {
        var findings = LayoutCheck.ClippedText(child.Body!).Concat(LayoutCheck.Overflow(town))
            .Where(f => LayoutCheck.KnownFor("the town", f) == null).Distinct().ToList();
        Check($"{at}: no text cut short or past the window{(findings.Count == 0 ? "" : ": " + string.Join("; ", findings.Take(4)))}", findings.Count, 0);
        var atoms = Atoms(child.Body!, town);
        var clashes = new List<string>();
        for (int i = 0; i < atoms.Count; i++)
            for (int j = i + 1; j < atoms.Count; j++)
            {
                var a = atoms[i]; var b = atoms[j];
                var x = a.Drawn.Intersect(b.Drawn);
                if (x.Width <= Seam || x.Height <= Seam) continue;
                if (allowed?.Invoke(a.Control, b.Control) == true) continue;
                clashes.Add($"{Describe(a.Control)} over {Describe(b.Control)} by {x.Width:0.#}x{x.Height:0.#}");
            }
        Check($"{at}: no two controls overlap{(clashes.Count == 0 ? "" : ": " + string.Join("; ", clashes.Take(4)))}", clashes.Count, 0);
    }

    static string Describe(Control c) => c switch
    {
        TextBlock t => $"\"{t.Text}\"",
        ContentControl { Content: string s } => $"{c.GetType().Name} \"{s}\"",
        _ => c.Name is { Length: > 0 } n ? $"{c.GetType().Name} {n}" : c.GetType().Name,
    };

    /// <summary>The controls that show something, each as drawn in the window (cut to what clips it).</summary>
    static List<(Control Control, Rect Drawn)> Atoms(Visual root, Visual window)
    {
        var found = new List<(Control, Rect)>();
        void Walk(Visual v)
        {
            foreach (var c in v.GetVisualChildren().OfType<Control>())
            {
                if (!c.IsVisible || c.Bounds.Width <= 0 || c.Bounds.Height <= 0) continue;
                if (c is Button or ScrollBar or ListBox or ComboBox or TextBox or Image or TabItem)
                {
                    if (Drawn(c, new Rect(c.Bounds.Size), window) is Rect r) found.Add((c, r));
                    continue;
                }
                if (c is TextBlock t)
                {
                    if (string.IsNullOrWhiteSpace(t.Text) || Ink(t) is not Rect ink) continue;
                    if (Drawn(c, ink, window) is Rect r) found.Add((c, r));
                    continue;
                }
                Walk(c);
            }
        }
        Walk(root);
        return found;
    }

    /// <summary>Where a text block's text is, in its own coordinates: its line's width set where its alignment puts it.</summary>
    static Rect? Ink(TextBlock t)
    {
        var lines = t.TextLayout.TextLines;
        if (lines.Count == 0) return null;
        double w = lines.Max(l => l.Width), h = Math.Min(t.Bounds.Height, t.TextLayout.Height);
        double room = t.Bounds.Width - t.Padding.Left - t.Padding.Right;
        double x = t.Padding.Left + t.TextAlignment switch
        {
            TextAlignment.Right => Math.Max(0, room - w),
            TextAlignment.Center => Math.Max(0, (room - w) / 2),
            _ => 0,
        };
        return new Rect(x, t.Padding.Top, Math.Min(w, room), Math.Max(0, h - t.Padding.Top));
    }

    /// <summary>A rectangle of <paramref name="c"/>'s in the window's coordinates, cut to every ancestor that clips.</summary>
    static Rect? Drawn(Control c, Rect r, Visual window)
    {
        if (c.TransformToVisual(window) is not Matrix m) return null;
        var rect = r.TransformToAABB(m);
        if (c.ClipToBounds) rect = rect.Intersect(new Rect(c.Bounds.Size).TransformToAABB(m));
        for (var p = c.GetVisualParent(); p != null && p != window; p = p.GetVisualParent())
        {
            if (!p.ClipToBounds || p.TransformToVisual(window) is not Matrix pm) continue;
            rect = rect.Intersect(new Rect(p.Bounds.Size).TransformToAABB(pm));
            if (rect.Width <= 0 || rect.Height <= 0) return null;
        }
        return rect;
    }

    /// <summary>The child window as last drawn, cut out of the town's frame and saved.</summary>
    static void Shoot(Window town, MdiChild child, string path)
    {
        Pump();
        var frame = town.CaptureRenderedFrame();
        if (frame == null || child.TranslatePoint(default, town) is not Point at) return;
        var rect = new PixelRect((int)at.X, (int)at.Y, (int)Math.Ceiling(child.Bounds.Width), (int)Math.Ceiling(child.Bounds.Height))
            .Intersect(new PixelRect(frame.PixelSize));
        int stride = rect.Width * 4, size = stride * rect.Height;
        var buf = System.Runtime.InteropServices.Marshal.AllocHGlobal(size);
        try
        {
            frame.CopyPixels(rect, buf, size, stride);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var cut = new Bitmap(frame.Format ?? Avalonia.Platform.PixelFormat.Bgra8888, frame.AlphaFormat ?? Avalonia.Platform.AlphaFormat.Premul,
                                       buf, rect.Size, new Vector(96, 96), stride);
            cut.Save(path, PngBitmapEncoderOptions.Default);
        }
        finally { System.Runtime.InteropServices.Marshal.FreeHGlobal(buf); }
    }
}
