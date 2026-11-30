using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Mordor.Core;
using Mordor.Core.Storage.Tool;

namespace OpenDejenol.SaveTool;

/// <summary>
/// World (10.2): the automap per level (a grid; clear a level or a square), the dungeon's rooms per level
/// (list, clear a room), the store, the Library, the Hall of Records, the guildmasters, the pens and the
/// guild log. Names of items and monsters come from the game data chosen in the tool; without it they
/// are shown by number and the changes that need them are refused.
/// </summary>
public sealed class WorldPage : DockPanel
{
    private readonly ToolWorld _world;
    private ToolGameData? Data => _world.GameData;
    internal TabControl Tabs { get; }
    internal TextBlock Verdict { get; }

    internal ComboBox MapLevel { get; private set; } = null!;
    internal AutomapGrid Grid { get; private set; } = null!;
    internal TextBlock SquareText { get; private set; } = null!;
    internal ComboBox RoomLevel { get; private set; } = null!;
    internal AutomapGrid RoomGrid { get; private set; } = null!;
    internal TextBlock RoomText { get; private set; } = null!;
    internal ListBox StoreList { get; private set; } = null!;
    internal ListBox LibraryList { get; private set; } = null!;
    internal ListBox HallList { get; private set; } = null!;
    internal ListBox MasterList { get; private set; } = null!;
    internal ListBox PenList { get; private set; } = null!;
    internal ListBox LogList { get; private set; } = null!;

    public WorldPage(ToolWorld world)
    {
        _world = world;
        Verdict = EditorPages.Verdict("");
        Verdict.Margin = new Thickness(0, 8, 0, 0);
        Tabs = new TabControl { TabStripPlacement = Dock.Left };
        Tabs.Items.Add(Tab("Automap", AutomapTab()));
        Tabs.Items.Add(Tab("Rooms", RoomsTab()));
        Tabs.Items.Add(Tab("Store", StoreTab()));
        Tabs.Items.Add(Tab("Library", LibraryTab()));
        Tabs.Items.Add(Tab("Hall of Records", HallTab()));
        Tabs.Items.Add(Tab("Guildmasters", MastersTab()));
        Tabs.Items.Add(Tab("Pens", PensTab()));
        Tabs.Items.Add(Tab("Guild log", LogTab()));
        SetDock(Verdict, Dock.Bottom);
        Children.Add(Verdict);
        Children.Add(Tabs);
    }

    private static TabItem Tab(string header, Control content) =>
        new() { Header = header, FontSize = 13, Content = new Border { Padding = new Thickness(10, 0, 0, 0), Child = content } };

    private void Said(EditResult r, string done) => EditorUi.Say(Verdict, r, done);

    private string Item(short id) => Data?.ItemName(id) ?? $"item {id}";
    private string Monster(int index) => Data?.MonsterName(index) ?? $"monster {index}";
    private static string GuildName(int g) => g >= 0 && g < GuildData.All.Count ? GuildData.All[g].Name : $"guild {g}";

    private static DockPanel WithFoot(Control main, Control foot)
    {
        var d = new DockPanel();
        foot.Margin = new Thickness(0, 8, 0, 0);
        SetDock(foot, Dock.Bottom);
        d.Children.Add(foot);
        d.Children.Add(main);
        return d;
    }

    // ------------------------------------------------------------------ automap

    private Control AutomapTab()
    {
        var levels = _world.AutomapLevels();
        MapLevel = EditorUi.Combo(levels, l => $"Level {l}", 140);
        Grid = new AutomapGrid();
        var square = ToolUi.Text("", ToolPalette.Muted, wrap: true);
        SquareText = square;
        var clearSquare = EditorUi.Small("Clear square", () =>
        {
            if (MapLevel.SelectedItem is not int l || Grid.Chosen is not (int x, int y)) return;
            Said(_world.ClearAutomapSquare(l, x, y), $"Square ({x}, {y}) of level {l} is forgotten by the automap.");
            ShowMap();
        });
        var clearLevel = EditorUi.Small("Clear level", () =>
        {
            if (MapLevel.SelectedItem is not int l) return;
            Said(_world.ClearAutomapLevel(l), $"The automap of level {l} is empty again.");
            ShowMap();
        });
        clearSquare.IsEnabled = clearLevel.IsEnabled = !_world.ReadOnly;
        void ShowMap()
        {
            if (MapLevel.SelectedItem is not int l) { Grid.View = null; square.Text = levels.Count == 0 ? "Nobody has mapped any level yet." : ""; return; }
            Grid.View = _world.Automap(l, out string? error);
            if (error != null) EditorUi.Say(Verdict, error, ToolPalette.Maroon);
            ShowSquare();
        }
        void ShowSquare()
        {
            if (Grid.View is not AutomapView v || Grid.Chosen is not (int x, int y)) { square.Text = Grid.View is AutomapView w ? $"{w.Width} by {w.Height}: {w.Explored.Count} squares explored. Click a square." : ""; return; }
            int i = y * v.Width + x;
            square.Text = $"({x}, {y}): " + (v.Holds(i)
                ? $"{(v.Explored.Contains(i) ? "explored" : "not explored")}"
                  + (v.Seen.TryGetValue(i, out long f) && AutomapGrid.Words(f) is { Length: > 0 } mapped ? $"\nmapped: {mapped}" : "")
                  + (v.Noticed.TryGetValue(i, out var n) && AutomapGrid.Words(n.Aggregate(0L, (a, b) => a | (1L << b))) is { Length: > 0 } worked ? $"\nworked out: {worked}" : "")
                : "nothing recorded");
        }
        MapLevel.SelectionChanged += (_, _) => { Grid.Chosen = null; ShowMap(); };
        Grid.ChosenChanged += ShowSquare;
        if (levels.Count > 0) MapLevel.SelectedIndex = 0; else ShowMap();
        var side = new StackPanel
        {
            Width = 230,
            Spacing = 8,
            Margin = new Thickness(10, 0, 0, 0),
            Children = { MapLevel, square, EditorUi.Row(clearSquare, clearLevel) },
        };
        var d = new DockPanel();
        SetDock(side, Dock.Right);
        d.Children.Add(side);
        // the map fills what the page leaves it, its squares as large as fit (it grows and shrinks with the window)
        d.Children.Add(Grid);
        return d;
    }

    // ------------------------------------------------------------------ rooms

    /// <summary>
    /// Rooms: the level as MDATA11 lays it out, on the automap's grid - every wall and door, the rooms
    /// the game holds something for (monsters standing, gold, a chest) shaded; a click chooses the room
    /// of that square, its squares lit, and says what it holds. Clear room forgets the room's record.
    /// </summary>
    private Control RoomsTab()
    {
        var floors = Data?.Floors ?? Array.Empty<Floor>();
        var levels = Enumerable.Range(1, floors.Count).ToList();
        RoomLevel = EditorUi.Combo(levels, l => $"Level {l}", 140);
        RoomGrid = new AutomapGrid { ShadeSeen = false };
        RoomText = ToolUi.Text("", ToolPalette.Muted, wrap: true);
        List<(int Area, RoomRecord Room)> rooms = new();
        int? chosenArea = null;

        string Holds(RoomRecord r) => string.Join("\n", new[]
        {
            r.AnyStanding ? "standing: " + string.Join(", ", r.Foes.Where(f => f.GroupCount > 0).Select(f => $"{f.GroupCount} {Monster(f.Ref)}")) : null,
            r.Gold == 0 ? null : "gold: " + CharacterDraft.Money(r.Gold),
            r.TreasureClass == 0 && r.ChestTrap == 0 && r.ChestLock == 0 ? null : $"a chest: class {r.TreasureClass}, trap {r.ChestTrap}, lock {r.ChestLock}",
        }.Where(s => s != null));

        void ShowRoom()
        {
            if (RoomLevel.SelectedItem is not int l || Data?.Level(l) is not Floor f || chosenArea is not int a)
            {
                RoomGrid.Highlight = null;
                RoomText.Text = Data == null ? "Choose the game folder (Game folder...) to see the levels." : RoomGrid.View == null ? "" : $"{rooms.Count} room{(rooms.Count == 1 ? "" : "s")} hold something now. Click a square.";
                return;
            }
            var squares = Enumerable.Range(0, f.Width * f.Height).Where(i => f.Fields[i].AreaId == a).ToHashSet();
            RoomGrid.Highlight = squares;
            var held = rooms.FirstOrDefault(r => r.Area == a).Room;
            string what = held == null ? "" : Holds(held);
            RoomText.Text = $"Room {a}, {squares.Count} square{(squares.Count == 1 ? "" : "s")}\n" + (what.Length > 0 ? what : "nothing here now");
        }
        void Show()
        {
            chosenArea = null;
            if (RoomLevel.SelectedItem is not int l || Data?.Level(l) is not Floor f) { RoomGrid.View = null; RoomGrid.Marked = null; ShowRoom(); return; }
            rooms = _world.Rooms(l, out _, out string? error);
            if (error != null) EditorUi.Say(Verdict, error, ToolPalette.Maroon);
            var seen = new Dictionary<int, long>();
            for (int i = 0; i < f.Width * f.Height; i++) seen[i] = f.Fields[i].Flags;
            RoomGrid.View = new AutomapView(l, f.Width, f.Height, new HashSet<int>(), seen, new Dictionary<int, IReadOnlyList<int>>());
            var held = rooms.Select(r => r.Area).ToHashSet();
            RoomGrid.Marked = Enumerable.Range(0, f.Width * f.Height).Where(i => held.Contains(f.Fields[i].AreaId)).ToHashSet();
            RoomGrid.Chosen = null;
            ShowRoom();
        }
        RoomGrid.ChosenChanged += () =>
        {
            chosenArea = RoomGrid.Chosen is (int x, int y) && RoomLevel.SelectedItem is int l && Data?.Level(l) is Floor f ? f.AreaIdAt(x, y) : null;
            ShowRoom();
        };
        RoomLevel.SelectionChanged += (_, _) => Show();
        var clear = EditorUi.Small("Clear room", () =>
        {
            if (RoomLevel.SelectedItem is not int l || chosenArea is not int a) return;
            Said(_world.ClearRoom(l, a), $"Room {a} of level {l} is as a room never visited: the game fills it afresh when it is next entered.");
            var keep = RoomGrid.Chosen;
            Show();
            RoomGrid.Chosen = keep;
        });
        clear.IsEnabled = !_world.ReadOnly;
        if (levels.Count > 0) RoomLevel.SelectedIndex = 0; else Show();
        var side = new StackPanel
        {
            Width = 230,
            Spacing = 8,
            Margin = new Thickness(10, 0, 0, 0),
            Children = { RoomLevel, RoomText, clear },
        };
        var d = new DockPanel();
        SetDock(side, Dock.Right);
        d.Children.Add(side);
        d.Children.Add(RoomGrid);
        return d;
    }

    // ------------------------------------------------------------------ store, pens

    internal sealed record ShelfRow(short Id, string Name, int[] Counts);

    private Control StoreTab()
    {
        var (panel, list) = EditorUi.Table<ShelfRow>(new GridLength[] { new(1, GridUnitType.Star), new(40), new(40), new(40), new(40) }, new[] { "Item", "U", "G", "N", "E" },
            r => new Control[] { ToolUi.Text(r.Name) }.Concat(r.Counts.Select(c => (Control)ToolUi.Text(c == 0 ? "" : c.ToString(CultureInfo.InvariantCulture)))).ToArray());
        StoreList = list;
        var items = (Data?.Items ?? Array.Empty<Item>()).Where(i => i.Id != Character.HandsItemId).OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase).ToList();
        var picker = new Picker<Item>(items, i => $"{i.Name}  ({i.Id})", "search by name", 200);
        var align = EditorUi.Combo(ItemAlignments.All, a => a.ToString(), 110);
        var count = EditorUi.Box("1", 50);
        // every alignment offered; an item chosen starts on the first MDATA3 gives it
        picker.Changed += () => { if (picker.Chosen is Item it) align.SelectedItem = ItemAlignments.All.FirstOrDefault(a => ToolGameData.AllowsAlignment(it, a)); };
        void Show()
        {
            var store = _world.Store(out string? error);
            if (error != null) EditorUi.Say(Verdict, error, ToolPalette.Maroon);
            var ids = (store?.Shelf.Keys ?? Enumerable.Empty<string>()).Select(k => short.TryParse(k.Split(':')[0], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out short id) ? id : (short)-1)
                .Where(id => id >= 0).Distinct().OrderBy(id => Item(id), StringComparer.OrdinalIgnoreCase).ToList();
            list.ItemsSource = ids.Select(id => new ShelfRow(id, Item(id), store!.Counts(id))).ToList();
        }
        list.SelectionChanged += (_, _) => { if (list.SelectedItem is ShelfRow r && Data?.Item(r.Id) is Item it) picker.Chosen = it; };
        var set = EditorUi.Small("Set", () =>
        {
            if (picker.Chosen is not Item it || align.SelectedItem is not ItemAlignment a || EditorUi.Int(count) is not int n) { EditorUi.Say(Verdict, "Pick an item and its alignment, and give a count.", ToolPalette.Maroon); return; }
            Said(_world.SetStoreCount(it.Id, a, n), $"The store has {n} {a} {it.Name} on its shelf.");
            Show();
        });
        set.IsEnabled = !_world.ReadOnly && Data != null;
        Show();
        return WithFoot(panel, new StackPanel
        {
            Spacing = 6,
            Children =
            {
                EditorUi.Row(picker, align, ToolUi.Text("count"), count, set),
            },
        });
    }

    /// <summary>A creature's line of the pens: how many are penned Good, Neutral and Evil.</summary>
    internal sealed record PenRow(int Ref, string Name, int[] Counts);

    private static readonly ItemAlignment[] PenAlignments = { ItemAlignment.Good, ItemAlignment.Neutral, ItemAlignment.Evil };

    private Control PensTab()
    {
        var (panel, list) = EditorUi.Table<PenRow>(new GridLength[] { new(1, GridUnitType.Star), new(40), new(40), new(40) }, new[] { "Creature", "G", "N", "E" },
            r => new Control[] { ToolUi.Text(r.Name) }.Concat(r.Counts.Select(c => (Control)ToolUi.Text(c == 0 ? "" : c.ToString(CultureInfo.InvariantCulture)))).ToArray());
        PenList = list;
        var monsters = (Data?.Monsters ?? Array.Empty<Monster>()).Where(m => m.Name.Trim().Length > 0).OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ToList();
        var picker = new Picker<Monster>(monsters, m => $"{m.Name}  (level {m.LevelFound})", "search by name", 200);
        var align = EditorUi.Combo(new[] { ItemAlignment.Good, ItemAlignment.Neutral, ItemAlignment.Evil }, a => a.ToString(), 110);
        var count = EditorUi.Box("1", 50);
        picker.Changed += () => { if (picker.Chosen is Monster m) align.SelectedItem = Confinement.AlignmentOf(m); };
        void Show()
        {
            var pens = _world.Pens(out string? error);
            if (error != null) EditorUi.Say(Verdict, error, ToolPalette.Maroon);
            list.ItemsSource = (pens?.Entries ?? Enumerable.Empty<(int Ref, ItemAlignment Align, int Count)>())
                .GroupBy(e => e.Ref)
                .Select(g => new PenRow(g.Key, Monster(g.Key), PenAlignments.Select(a => g.Where(e => e.Align == a).Sum(e => e.Count)).ToArray()))
                .OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }
        list.SelectionChanged += (_, _) => { if (list.SelectedItem is PenRow r && Data?.MonsterAt(r.Ref) is Monster m) { picker.Chosen = m; if (align.SelectedItem is ItemAlignment a) count.Text = r.Counts[Array.IndexOf(PenAlignments, a)].ToString(CultureInfo.InvariantCulture); } };
        var set = EditorUi.Small("Set", () =>
        {
            if (picker.Chosen is not Monster m || align.SelectedItem is not ItemAlignment a || EditorUi.Int(count) is not int n) { EditorUi.Say(Verdict, "Pick a creature and its alignment, and give a count.", ToolPalette.Maroon); return; }
            Said(_world.SetPenCount(m.Ref, a, n), $"The Confinement has {n} {a} {m.Name} penned.");
            Show();
        });
        set.IsEnabled = !_world.ReadOnly && Data != null;
        Show();
        return WithFoot(panel, new StackPanel
        {
            Spacing = 6,
            Children =
            {
                EditorUi.Row(picker, align, ToolUi.Text("count"), count, set),
            },
        });
    }

    // ------------------------------------------------------------------ Library, Hall, guildmasters, guild log

    internal sealed record LibraryRow(string Key, string What, string Name, LibraryRecord R);

    private Control LibraryTab()
    {
        var (panel, list) = EditorUi.Table<LibraryRow>(new GridLength[] { new(70), new(1, GridUnitType.Star), new(150), new(70), new(1, GridUnitType.Star) }, new[] { "Key", "Item or creature", "Found by", "Seen", "Where" },
            r => new Control[] { ToolUi.Text(r.Key, ToolPalette.Muted), ToolUi.Text(r.What), ToolUi.Text(r.R.Name), ToolUi.Text(EditorUi.N(r.R.NSeen), ToolPalette.Muted), ToolUi.Text(r.R.Location, ToolPalette.Muted) });
        LibraryList = list;
        void Show()
        {
            var lib = _world.Library(out string? error);
            if (error != null) EditorUi.Say(Verdict, error, ToolPalette.Maroon);
            list.ItemsSource = (lib?.Entries ?? new Dictionary<string, LibraryRecord>()).Select(kv => new LibraryRow(kv.Key, What(kv.Key), kv.Value.Name, kv.Value))
                .OrderBy(r => r.Key.StartsWith(Librarian.Store.ItemPrefix, StringComparison.Ordinal) ? 0 : 1).ThenBy(r => r.What, StringComparer.OrdinalIgnoreCase).ToList();
        }
        var remove = EditorUi.Small("Forget", () =>
        {
            if (list.SelectedItem is not LibraryRow r) return;
            Said(_world.RemoveLibraryEntry(r.Key), $"The Library no longer knows {r.What}.");
            Show();
        });
        remove.IsEnabled = !_world.ReadOnly;
        Show();
        return WithFoot(panel, EditorUi.Row(remove, ToolUi.Text("Forgetting a record makes the item or creature unknown to the Library again.", ToolPalette.Muted)));
    }

    private string What(string key)
    {
        if (key.StartsWith(Librarian.Store.ItemPrefix, StringComparison.Ordinal) && short.TryParse(key.AsSpan(Librarian.Store.ItemPrefix.Length), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out short id)) return Item(id);
        if (key.StartsWith(Librarian.Store.MonsterPrefix, StringComparison.Ordinal) && int.TryParse(key.AsSpan(Librarian.Store.MonsterPrefix.Length), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int m)) return Monster(m);
        return key;
    }

    internal sealed record HallRow(HallRecords.Kind Kind, string Value, string Holder, string Day);

    private Control HallTab()
    {
        var (panel, list) = EditorUi.Table<HallRow>(new GridLength[] { new(230), new(140), new(1, GridUnitType.Star), new(100) }, new[] { "Record", "Value", "Holder", "Day" },
            r => new Control[] { ToolUi.Text(r.Kind.ToString() is var _ ? HallRecords.Heading(r.Kind) : ""), ToolUi.Text(r.Value), ToolUi.Text(r.Holder), ToolUi.Text(r.Day, ToolPalette.Muted) });
        HallList = list;
        void Show()
        {
            var hall = _world.Hall(out string? error);
            if (error != null) EditorUi.Say(Verdict, error, ToolPalette.Maroon);
            list.ItemsSource = Enum.GetValues<HallRecords.Kind>().Select(k =>
            {
                var r = hall?.For(k) ?? new HallRecords.Record();
                return new HallRow(k, CharacterDraft.Money(r.Value.ToDecimal()), r.Holder, r.Day == 0 ? "" : GuildLog.FromDaySerial(r.Day).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            }).ToList();
        }
        var reset = EditorUi.Small("Put back", () =>
        {
            if (list.SelectedItem is not HallRow r) return;
            Said(_world.ResetHallRecord(r.Kind), $"{HallRecords.Heading(r.Kind)} is the new game's record again.");
            Show();
        });
        reset.IsEnabled = !_world.ReadOnly;
        Show();
        return WithFoot(panel, EditorUi.Row(reset, ToolUi.Text("Puts the chosen record back to the one a new game starts with.", ToolPalette.Muted)));
    }

    internal sealed record MasterRow(int Guild, string Name, string Holder, string Level, string Who);

    private Control MastersTab()
    {
        var (panel, list) = EditorUi.Table<MasterRow>(new GridLength[] { new(130), new(1, GridUnitType.Star), new(70), new(1, GridUnitType.Star) }, new[] { "Guild", "Master", "Level", "Held by" },
            r => new Control[] { ToolUi.Text(r.Name), ToolUi.Text(r.Holder), ToolUi.Text(r.Level), ToolUi.Text(r.Who, ToolPalette.Muted) });
        MasterList = list;
        void Show()
        {
            var gm = _world.Masters(out string? error);
            if (error != null) EditorUi.Say(Verdict, error, ToolPalette.Maroon);
            int guilds = Math.Max(GuildData.All.Count, (gm?.Held.Keys.DefaultIfEmpty(-1).Max() ?? -1) + 1);
            list.ItemsSource = Enumerable.Range(0, guilds).Select(g =>
            {
                var h = gm?.For(g) ?? new Guildmasters.Holder();
                string who = h.Id != null ? (_world.Find(h.Id) is ToolCharacter c ? $"{c.Name} ({h.Id})" : $"{h.Id}, no character here")
                           : h.Name == "" ? "" : Guildmasters.IsSeeded(g, h) ? "the seeded master" : "a name only";
                return new MasterRow(g, GuildName(g), h.Name == "" ? "(nobody)" : h.Name, h.Name == "" ? "" : h.Level.ToString(CultureInfo.InvariantCulture), who);
            }).ToList();
        }
        var reset = EditorUi.Small("Put back", () =>
        {
            if (list.SelectedItem is not MasterRow r) return;
            Said(_world.ResetGuildmaster(r.Guild), $"The {r.Name} guild has its seeded master again.");
            Show();
        });
        reset.IsEnabled = !_world.ReadOnly && Data != null;
        Show();
        return WithFoot(panel, EditorUi.Row(reset, ToolUi.Text("Puts the guild's seeded master back, as when its master's character is deleted.", ToolPalette.Muted)));
    }

    internal sealed record LogRow(int Index, string Guild, string Day, string Text);

    private Control LogTab()
    {
        var (panel, list) = EditorUi.Table<LogRow>(new GridLength[] { new(110), new(100), new(1, GridUnitType.Star) }, new[] { "Guild", "Day", "Line" },
            r => new Control[] { ToolUi.Text(r.Guild, ToolPalette.Navy), ToolUi.Text(r.Day, ToolPalette.Muted), ToolUi.Text(r.Text, wrap: true) });
        LogList = list;
        void Show()
        {
            var log = _world.GuildLogEntries(out string? error);
            if (error != null) EditorUi.Say(Verdict, error, ToolPalette.Maroon);
            list.ItemsSource = (log ?? new List<GuildLog.Entry>()).Select((e, i) => new LogRow(i, GuildName(e.Guild), GuildLog.FromDaySerial(e.Day).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), e.Text)).ToList();
        }
        var remove = EditorUi.Small("Remove line", () =>
        {
            if (list.SelectedItem is not LogRow r) return;
            Said(_world.RemoveGuildLogEntry(r.Index), "The line is gone from the guild log.");
            Show();
        });
        remove.IsEnabled = !_world.ReadOnly;
        Show();
        return WithFoot(panel, EditorUi.Row(remove));
    }
}

/// <summary>
/// One level of the automap drawn square by square, north up as the game's map has it: an explored
/// square filled, a square only seen shaded, a recorded wall or door drawn on its east or north side
/// (the automap's own flag words, Floor's bits), the chosen square outlined. A click chooses a square.
/// The squares are as large as the control's room allows, so the map grows and shrinks with the window.
/// </summary>
public sealed class AutomapGrid : Control
{
    /// <summary>The smallest a square is drawn, when the room is tight.</summary>
    public const double MinCell = 6;

    /// <summary>A square's side now: the largest that fits the control's size, never below <see cref="MinCell"/>.</summary>
    public double Cell => _view == null || Bounds.Width <= 2 || Bounds.Height <= 2 ? MinCell
        : Math.Max(MinCell, Math.Floor(Math.Min((Bounds.Width - 2) / _view.Width, (Bounds.Height - 2) / _view.Height)));

    /// <summary>
    /// A square's flags (Floor's bits, as the automap records or works them out) in words: "wall east,
    /// door north, stairs up". Empty when none is set.
    /// </summary>
    public static string Words(long flags) => string.Join(", ", FlagWords.Where(w => (flags & (1L << w.Bit)) != 0).Select(w => w.Word));

    /// <summary>Every flag the automap and the dungeon editor name, in Floor's bit order.</summary>
    public static IReadOnlyList<(int Bit, string Word)> FlagNames => FlagWords;

    private static readonly (int Bit, string Word)[] FlagWords =
    {
        (Floor.WALL_EAST, "wall east"), (Floor.WALL_NORTH, "wall north"), (Floor.DOOR_EAST, "door east"), (Floor.DOOR_NORTH, "door north"),
        (Floor.SECRET_DOOR_EAST, "secret door east"), (Floor.SECRET_DOOR_NORTH, "secret door north"),
        (Floor.FACE_NORTH, "face north"), (Floor.FACE_EAST, "face east"), (Floor.FACE_SOUTH, "face south"), (Floor.FACE_WEST, "face west"),
        (Floor.EXTINGUISHER, "extinguisher"), (Floor.PIT, "pit"), (Floor.STAIRS_UP, "stairs up"), (Floor.STAIRS_DOWN, "stairs down"),
        (Floor.TELEPORTER, "teleporter"), (Floor.WATER, "water"), (Floor.QUICKSAND, "quicksand"), (Floor.ROTATOR, "rotator"),
        (Floor.ANTIMAGIC, "anti-magic"), (Floor.ROCK, "rock"), (Floor.FOG, "fog"), (Floor.CHUTE, "chute"), (Floor.STUD, "stud"), (Floor.RESCUE, "rescue"),
    };
    private AutomapView? _view;
    private (int X, int Y)? _chosen;

    public AutomapView? View
    {
        get => _view;
        set { _view = value; InvalidateMeasure(); InvalidateVisual(); }
    }

    public (int X, int Y)? Chosen
    {
        get => _chosen;
        set { _chosen = value; InvalidateVisual(); ChosenChanged?.Invoke(); }
    }
    public event Action? ChosenChanged;

    /// <summary>Whether a square only seen (in <see cref="AutomapView.Seen"/>, not explored) is shaded: the automap's way; off for the Rooms map, whose every square is 'seen'.</summary>
    public bool ShadeSeen { get; set; } = true;

    /// <summary>Squares shaded as marked (the Rooms map: rooms the game holds something for).</summary>
    public IReadOnlySet<int>? Marked { get => _marked; set { _marked = value; InvalidateVisual(); } }
    private IReadOnlySet<int>? _marked;

    /// <summary>Squares lit as chosen (the Rooms map: the chosen room's squares).</summary>
    public IReadOnlySet<int>? Highlight { get => _highlight; set { _highlight = value; InvalidateVisual(); } }
    private IReadOnlySet<int>? _highlight;

    // all the room it is given, or the smallest whole map where the room is unbounded
    protected override Size MeasureOverride(Size availableSize) =>
        _view == null ? new Size(0, 0)
        : new Size(double.IsInfinity(availableSize.Width) ? _view.Width * MinCell + 2 : availableSize.Width,
                   double.IsInfinity(availableSize.Height) ? _view.Height * MinCell + 2 : availableSize.Height);

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (_view == null) return;
        var p = e.GetPosition(this);
        int x = (int)((p.X - 1) / Cell), y = _view.Height - 1 - (int)((p.Y - 1) / Cell);
        if (x < 0 || y < 0 || x >= _view.Width || y >= _view.Height) return;
        Chosen = (x, y);
    }

    /// <summary>The top of row y on screen: north (y + 1) is up, as the game's map draws it.</summary>
    private double Top(AutomapView v, int y) => 1 + (v.Height - 1 - y) * Cell;

    public override void Render(DrawingContext dc)
    {
        if (_view is not AutomapView v) return;
        var ground = ToolPalette.List;
        // the game's roles only, thinned over the list's ground: explored in the Selection colour, seen in the Shadow
        var explored = new SolidColorBrush(ToolPalette.Selection.Color, ToolPalette.IsLight ? 0.4 : 0.9);
        var seenOnly = new SolidColorBrush(ToolPalette.Shadow.Color, 0.3);
        var lit = new SolidColorBrush(ToolPalette.Warning.Color, ToolPalette.IsLight ? 0.45 : 0.6);
        var rock = new SolidColorBrush(ToolPalette.Text.Color, ToolPalette.IsLight ? 0.55 : 0.35);
        var grid = new Pen(ToolPalette.Shadow, 0.5);
        var wall = new Pen(ToolPalette.Text, 2);
        var door = new Pen(ToolPalette.Warning, 2);
        dc.FillRectangle(ground, new Rect(0, 0, v.Width * Cell + 2, v.Height * Cell + 2));
        for (int y = 0; y < v.Height; y++)
            for (int x = 0; x < v.Width; x++)
            {
                int i = y * v.Width + x;
                var r = new Rect(1 + x * Cell, Top(v, y), Cell, Cell);
                if (_highlight?.Contains(i) == true) dc.FillRectangle(lit, r);
                else if (v.Seen.TryGetValue(i, out long sf) && (sf & (1L << Floor.ROCK)) != 0) dc.FillRectangle(rock, r);
                else if (_marked?.Contains(i) == true || v.Explored.Contains(i)) dc.FillRectangle(explored, r);
                else if (ShadeSeen && v.Seen.ContainsKey(i)) dc.FillRectangle(seenOnly, r);
                dc.DrawRectangle(null, grid, r);
            }
        // walls and doors over the squares: the east side at x + 1, the north side at y (the maze's own bits)
        for (int y = 0; y < v.Height; y++)
            for (int x = 0; x < v.Width; x++)
            {
                if (!v.Seen.TryGetValue(y * v.Width + x, out long f)) continue;
                double l = 1 + x * Cell, t = Top(v, y), rgt = l + Cell, bot = t + Cell;
                bool Bit(int b) => (f & (1L << b)) != 0;
                if (Bit(Floor.WALL_EAST)) dc.DrawLine(wall, new Point(rgt, t), new Point(rgt, bot));
                if (Bit(Floor.DOOR_EAST)) dc.DrawLine(door, new Point(rgt, t + 3), new Point(rgt, bot - 3));
                if (Bit(Floor.WALL_NORTH)) dc.DrawLine(wall, new Point(l, t), new Point(rgt, t));
                if (Bit(Floor.DOOR_NORTH)) dc.DrawLine(door, new Point(l + 3, t), new Point(rgt - 3, t));
            }
        if (Chosen is (int cx, int cy) && cx < v.Width && cy < v.Height)
            dc.DrawRectangle(null, new Pen(ToolPalette.Maroon, 2), new Rect(1 + cx * Cell, Top(v, cy), Cell, Cell));
    }
}
