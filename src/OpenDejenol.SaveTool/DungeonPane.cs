using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Mordor.Core;
using Mordor.Core.GameData;
using Mordor.Core.Storage.Tool;

namespace OpenDejenol.SaveTool;

/// <summary>
/// The game data editor's Dungeon tab (docs/GAME_EDITOR.md, "Game data"): MDATA11 through
/// <see cref="DungeonTable"/>. A level is drawn on the automap's grid as the file lays it out; a square
/// chosen shows its features as boxes to tick (Floor's bits, in <see cref="AutomapGrid.Words"/>' words)
/// and its room, whose spawn kinds and lair follow; the level's teleporters and chutes are listed, a
/// row chosen into boxes and Set, Remove empties its slot, Add fills an empty slot at the chosen square.
/// Every change goes into the file's bytes in memory; the editor's Save writes them.
/// </summary>
public sealed class DungeonPane : DockPanel
{
    private readonly bool _writable;
    private readonly Action _changed;
    private readonly IReadOnlyList<Monster> _monsters;
    private bool _showing;

    internal DungeonTable Table { get; }
    internal ComboBox LevelBox { get; }
    internal AutomapGrid Map { get; }
    internal TextBlock SquareHeading { get; }
    internal IReadOnlyDictionary<int, CheckBox> Features { get; }
    internal TextBox RoomBox { get; }
    internal TextBlock RoomHint { get; }
    internal IReadOnlyDictionary<MonsterKind, CheckBox> Spawns { get; }
    internal ComboBox LairBox { get; }
    internal ListBox Teleporters { get; }
    internal ListBox Chutes { get; }
    internal TextBox[] TeleporterBoxes { get; }
    internal TextBox[] ChuteBoxes { get; }
    internal Button AddTeleporter { get; }
    internal Button AddChute { get; }
    internal TextBlock Verdict { get; }

    /// <summary>A room typed that cannot be held, kept in its box until put right (Save is off meanwhile).</summary>
    internal bool HasRefused => RoomHint.Foreground == ToolPalette.Maroon;

    internal sealed record TeleporterRow(int Slot, DungeonTable.Teleporter T)
    {
        public override string ToString() => $"({T.X - 1}, {T.Y - 1}) to ({T.X2 - 1}, {T.Y2 - 1}){(T.Z2 > 0 ? $" on level {T.Z2}" : "")}";
    }

    internal sealed record ChuteRow(int Slot, DungeonTable.Chute C)
    {
        public override string ToString() => $"({C.X - 1}, {C.Y - 1}), {C.Depth} level{(C.Depth == 1 ? "" : "s")} down";
    }

    /// <summary>A monster in the lair box: its Id, or (null) no lair.</summary>
    internal sealed record LairChoice(short Id, string Name)
    {
        public override string ToString() => Id == 0 ? "(no lair)" : $"{Name}  ({Id})";
    }

    public DungeonPane(DungeonTable table, IReadOnlyList<Monster> monsters, bool writable, Action changed)
    {
        Table = table;
        _monsters = monsters;
        _writable = writable;
        _changed = changed;

        LevelBox = EditorUi.Combo(Enumerable.Range(1, table.Levels.Count), l => $"Level {l}", 140);
        Map = new AutomapGrid { ShadeSeen = false };
        SquareHeading = ToolUi.Text("", ToolPalette.Navy, bold: true);
        Verdict = ToolUi.Text("", ToolPalette.Muted, wrap: true);

        // the square's features, two to a row
        var features = new Dictionary<int, CheckBox>();
        var featureGrid = new UniformGrid { Columns = 2 };
        foreach (var (bit, word) in AutomapGrid.FlagNames)
        {
            int b = bit;
            var box = new CheckBox { Content = word, Foreground = ToolPalette.Text, IsEnabled = writable, FontSize = 12 };
            box.IsCheckedChanged += (_, _) => { if (!_showing && Chosen is (int x, int y)) { Table.SetFlag(Level, x, y, b, box.IsChecked == true); Redraw(); _changed(); } };
            features[b] = box;
            featureGrid.Children.Add(box);
        }
        Features = features;

        // the room: its number, its spawn kinds, its lair
        RoomBox = EditorUi.Box("", 70);
        RoomBox.IsReadOnly = !writable;
        RoomHint = ToolUi.Text("", ToolPalette.Muted);
        RoomBox.TextChanged += (_, _) => { if (!_showing) SetRoom(RoomBox.Text ?? ""); };
        var spawns = new Dictionary<MonsterKind, CheckBox>();
        var spawnGrid = new UniformGrid { Columns = 2 };
        foreach (var k in Enum.GetValues<MonsterKind>())
        {
            var kind = k;
            var box = new CheckBox { Content = kind.ToString(), Foreground = ToolPalette.Text, IsEnabled = writable, FontSize = 12 };
            box.IsCheckedChanged += (_, _) =>
            {
                if (_showing || Room is not int a) return;
                int mask = Table.Area(Level, a).SpawnMask;
                Table.SetSpawnMask(Level, a, box.IsChecked == true ? mask | (1 << (int)kind) : mask & ~(1 << (int)kind));
                _changed();
            };
            spawns[kind] = box;
            spawnGrid.Children.Add(box);
        }
        Spawns = spawns;
        var lairs = new List<LairChoice> { new(0, "") };
        lairs.AddRange(monsters.Where(m => m.Name.Trim().Length > 0).OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase).Select(m => new LairChoice(m.Id, m.Name.Trim())));
        LairBox = EditorUi.Combo(lairs, l => l.ToString(), 250);
        LairBox.IsEnabled = writable;
        LairBox.SelectionChanged += (_, _) => { if (!_showing && Room is int a && LairBox.SelectedItem is LairChoice c) { Table.SetLair(Level, a, c.Id); _changed(); } };

        // teleporters and chutes: a row chosen into the boxes, Set, Remove, Add at the chosen square
        Teleporters = new ListBox { Background = ToolPalette.List, Foreground = ToolPalette.Text, MaxHeight = 110 };
        TeleporterBoxes = Enumerable.Range(0, 5).Select(_ => EditorUi.Box("", 46)).ToArray();
        Chutes = new ListBox { Background = ToolPalette.List, Foreground = ToolPalette.Text, MaxHeight = 90 };
        ChuteBoxes = Enumerable.Range(0, 3).Select(_ => EditorUi.Box("", 46)).ToArray();
        foreach (var b in TeleporterBoxes.Concat(ChuteBoxes)) b.IsReadOnly = !writable;
        Teleporters.SelectionChanged += (_, _) =>
        {
            if (Teleporters.SelectedItem is not TeleporterRow r) return;
            var v = new[] { r.T.X - 1, r.T.Y - 1, r.T.X2 - 1, r.T.Y2 - 1, (int)r.T.Z2 };
            for (int i = 0; i < 5; i++) TeleporterBoxes[i].Text = v[i].ToString(CultureInfo.InvariantCulture);
        };
        Chutes.SelectionChanged += (_, _) =>
        {
            if (Chutes.SelectedItem is not ChuteRow r) return;
            var v = new[] { r.C.X - 1, r.C.Y - 1, (int)r.C.Depth };
            for (int i = 0; i < 3; i++) ChuteBoxes[i].Text = v[i].ToString(CultureInfo.InvariantCulture);
        };
        var setTp = EditorUi.Small("Set", () => SetTeleporter());
        var removeTp = EditorUi.Small("Remove", () => RemoveTeleporter());
        AddTeleporter = EditorUi.Small("Add here", () => AddTeleporterHere());
        var setCh = EditorUi.Small("Set", () => SetChute());
        var removeCh = EditorUi.Small("Remove", () => RemoveChute());
        AddChute = EditorUi.Small("Add here", () => AddChuteHere());
        foreach (var b in new[] { setTp, removeTp, setCh, removeCh }) b.IsEnabled = writable;

        var side = new StackPanel
        {
            Spacing = 6,
            Children =
            {
                LevelBox,
                SquareHeading,
                featureGrid,
                Heading("Room"),
                EditorUi.Row(RoomBox, RoomHint),
                spawnGrid,
                EditorUi.Row(ToolUi.Text("Lair"), LairBox),
                Heading("Teleporters"),
                EditorUi.Framed(Teleporters),
                EditorUi.Row(Words("from"), TeleporterBoxes[0], TeleporterBoxes[1]),
                EditorUi.Row(Words("to"), TeleporterBoxes[2], TeleporterBoxes[3], ToolUi.Text("level"), TeleporterBoxes[4]),
                EditorUi.Row(setTp, removeTp, AddTeleporter),
                Heading("Chutes"),
                EditorUi.Framed(Chutes),
                EditorUi.Row(Words("at"), ChuteBoxes[0], ChuteBoxes[1], ToolUi.Text("down"), ChuteBoxes[2]),
                EditorUi.Row(setCh, removeCh, AddChute),
                Verdict,
            },
        };
        var scroll = new ScrollViewer { Content = side, Width = 400, Margin = new Thickness(10, 0, 0, 0), HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        SetDock(scroll, Dock.Right);
        Children.Add(scroll);
        Children.Add(Map);

        LevelBox.SelectionChanged += (_, _) => { Map.Chosen = null; ShowLevel(); };
        Map.ChosenChanged += ShowSquare;
        if (table.Levels.Count > 0) LevelBox.SelectedIndex = 0;
    }

    // a row's first word at one width, so the boxes after it line up
    private static TextBlock Words(string text)
    {
        var t = ToolUi.Text(text);
        t.Width = 36;
        t.VerticalAlignment = VerticalAlignment.Center;
        return t;
    }

    private static TextBlock Heading(string text)
    {
        var t = ToolUi.Text(text, ToolPalette.Navy, bold: true);
        t.Margin = new Thickness(0, 6, 0, 0);
        return t;
    }

    internal int Level => LevelBox.SelectedItem is int l ? l : 1;
    internal (int X, int Y)? Chosen => Map.Chosen;
    private int? Room => Chosen is (int x, int y) ? Table.AreaId(Level, x, y) : null;

    // ------------------------------------------------------------------ showing

    private void ShowLevel()
    {
        Redraw();
        FillLists();
        ShowSquare();
    }

    /// <summary>The map drawn again from the bytes as they stand.</summary>
    private void Redraw()
    {
        if (LevelBox.SelectedItem is not int l) { Map.View = null; return; }
        var info = Table.Levels[l - 1];
        var seen = new Dictionary<int, long>();
        for (int y = 0; y < info.Height; y++)
            for (int x = 0; x < info.Width; x++) seen[y * info.Width + x] = Table.Flags(l, x, y);
        var keep = Map.Chosen;
        Map.View = new AutomapView(l, info.Width, info.Height, new HashSet<int>(), seen, new Dictionary<int, IReadOnlyList<int>>());
        if (keep is (int kx, int ky))
        {
            int a = Table.AreaId(l, kx, ky);
            Map.Highlight = Enumerable.Range(0, info.Width * info.Height).Where(i => Table.AreaId(l, i % info.Width, i / info.Width) == a).ToHashSet();
        }
        else Map.Highlight = null;
    }

    private void ShowSquare()
    {
        _showing = true;
        try
        {
            bool chosen = Chosen is (int, int);
            foreach (var b in Features.Values) b.IsEnabled = _writable && chosen;
            foreach (var b in Spawns.Values) b.IsEnabled = _writable && chosen;
            RoomBox.IsEnabled = chosen;
            LairBox.IsEnabled = _writable && chosen;
            AddTeleporter.IsEnabled = _writable && chosen && Table.FreeTeleporterSlot(Level) >= 0;
            AddChute.IsEnabled = _writable && chosen && Table.FreeChuteSlot(Level) >= 0;
            if (Chosen is not (int x, int y))
            {
                SquareHeading.Text = Map.View == null ? "" : "Click a square.";
                foreach (var b in Features.Values) b.IsChecked = false;
                RoomBox.Text = "";
                RoomHint.Text = "";
                Redraw();
                return;
            }
            SquareHeading.Text = $"Square ({x}, {y})";
            long f = Table.Flags(Level, x, y);
            foreach (var (bit, b) in Features) b.IsChecked = (f & (1L << bit)) != 0;
            ShowRoom(Table.AreaId(Level, x, y));
            Redraw();
        }
        finally { _showing = false; }
    }

    private void ShowRoom(int area)
    {
        RoomBox.Text = area.ToString(CultureInfo.InvariantCulture);
        RoomHint.Text = $"integer [0, {DungeonTable.AreaRecords - 1}]";
        RoomHint.Foreground = ToolPalette.Muted;
        var (mask, lair) = Table.Area(Level, area);
        foreach (var (k, b) in Spawns) b.IsChecked = (mask & (1 << (int)k)) != 0;
        LairBox.SelectedItem = LairBox.ItemsSource!.Cast<LairChoice>().FirstOrDefault(c => c.Id == lair)
                               ?? (lair == 0 ? null : AddLair(lair));
    }

    // a lair the monsters' table does not name: listed by its number, as the file holds it
    private LairChoice AddLair(short id)
    {
        var c = new LairChoice(id, $"monster {id}");
        LairBox.ItemsSource = LairBox.ItemsSource!.Cast<LairChoice>().Append(c).ToList();
        return c;
    }

    private void FillLists()
    {
        if (LevelBox.SelectedItem is not int l) { Teleporters.ItemsSource = Chutes.ItemsSource = null; return; }
        var info = Table.Levels[l - 1];
        foreach (var b in TeleporterBoxes.Concat(ChuteBoxes)) b.Text = "";
        Teleporters.ItemsSource = Enumerable.Range(0, info.TeleporterSlots).Select(s => new TeleporterRow(s, Table.TeleporterAt(l, s))).Where(r => !r.T.Empty).ToList();
        Chutes.ItemsSource = Enumerable.Range(0, info.ChuteSlots).Select(s => new ChuteRow(s, Table.ChuteAt(l, s))).Where(r => !r.C.Empty).ToList();
    }

    // ------------------------------------------------------------------ editing

    /// <summary>The chosen square's room set from the text typed: null when taken, else why not (kept in its box, Save off).</summary>
    internal string? SetRoom(string text)
    {
        if (Chosen is not (int x, int y)) return "Choose a square first.";
        string? why = int.TryParse(text.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int a)
            ? Table.SetAreaId(Level, x, y, a)
            : "The room is a whole number.";
        RoomHint.Text = why ?? $"integer [0, {DungeonTable.AreaRecords - 1}]";
        RoomHint.Foreground = why == null ? ToolPalette.Muted : ToolPalette.Maroon;
        if (why == null)
        {
            _showing = true;
            try
            {
                var (mask, lair) = Table.Area(Level, a);
                foreach (var (k, b) in Spawns) b.IsChecked = (mask & (1 << (int)k)) != 0;
                LairBox.SelectedItem = LairBox.ItemsSource!.Cast<LairChoice>().FirstOrDefault(c => c.Id == lair) ?? (lair == 0 ? null : AddLair(lair));
            }
            finally { _showing = false; }
            Redraw();
        }
        _changed();
        return why;
    }

    private short? Short(TextBox box, int add, string what)
    {
        if (!int.TryParse((box.Text ?? "").Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int v) || v + add < short.MinValue || v + add > short.MaxValue)
        {
            Say($"{what} is an integer [{short.MinValue - add}, {short.MaxValue - add}].", ToolPalette.Maroon);
            return null;
        }
        return (short)(v + add);
    }

    /// <summary>The chosen teleporter set from its boxes (squares from 0, as the map counts them; the file keeps them from 1).</summary>
    internal bool SetTeleporter()
    {
        if (Teleporters.SelectedItem is not TeleporterRow r) { Say("Choose a teleporter first.", ToolPalette.Maroon); return false; }
        if (Short(TeleporterBoxes[0], 1, "Its square") is not short x || Short(TeleporterBoxes[1], 1, "Its square") is not short y
            || Short(TeleporterBoxes[2], 1, "Where it sends") is not short x2 || Short(TeleporterBoxes[3], 1, "Where it sends") is not short y2
            || Short(TeleporterBoxes[4], 0, "The level") is not short z2) return false;
        Table.SetTeleporter(Level, r.Slot, new DungeonTable.Teleporter(x, y, x2, y2, z2));
        AfterList(Teleporters, r.Slot);
        return true;
    }

    internal void RemoveTeleporter()
    {
        if (Teleporters.SelectedItem is not TeleporterRow r) return;
        Table.SetTeleporter(Level, r.Slot, default);
        AfterList(Teleporters, -1);
    }

    /// <summary>A teleporter put in an empty slot at the chosen square, sending to the same square of this level until its boxes are Set.</summary>
    internal bool AddTeleporterHere()
    {
        if (Chosen is not (int x, int y)) return false;
        int slot = Table.FreeTeleporterSlot(Level);
        if (slot < 0) { Say($"Level {Level} has no empty teleporter record to fill.", ToolPalette.Maroon); return false; }
        Table.SetTeleporter(Level, slot, new DungeonTable.Teleporter((short)(x + 1), (short)(y + 1), (short)(x + 1), (short)(y + 1), 0));
        AfterList(Teleporters, slot);
        return true;
    }

    internal bool SetChute()
    {
        if (Chutes.SelectedItem is not ChuteRow r) { Say("Choose a chute first.", ToolPalette.Maroon); return false; }
        if (Short(ChuteBoxes[0], 1, "Its square") is not short x || Short(ChuteBoxes[1], 1, "Its square") is not short y
            || Short(ChuteBoxes[2], 0, "Its depth") is not short depth) return false;
        Table.SetChute(Level, r.Slot, new DungeonTable.Chute(x, y, depth));
        AfterList(Chutes, r.Slot);
        return true;
    }

    internal void RemoveChute()
    {
        if (Chutes.SelectedItem is not ChuteRow r) return;
        Table.SetChute(Level, r.Slot, default);
        AfterList(Chutes, -1);
    }

    internal bool AddChuteHere()
    {
        if (Chosen is not (int x, int y)) return false;
        int slot = Table.FreeChuteSlot(Level);
        if (slot < 0) { Say($"Level {Level} has no empty chute record to fill.", ToolPalette.Maroon); return false; }
        Table.SetChute(Level, slot, new DungeonTable.Chute((short)(x + 1), (short)(y + 1), 1));
        AfterList(Chutes, slot);
        return true;
    }

    private void AfterList(ListBox list, int slot)
    {
        FillLists();
        if (slot >= 0)
            list.SelectedItem = list.ItemsSource!.Cast<object>().FirstOrDefault(o => o is TeleporterRow t ? t.Slot == slot : o is ChuteRow c && c.Slot == slot);
        Say("");
        ShowSquare();
        _changed();
    }

    private void Say(string text, Avalonia.Media.IBrush? ink = null) => EditorUi.Say(Verdict, text, ink ?? ToolPalette.Muted);
}
