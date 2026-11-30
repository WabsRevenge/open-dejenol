using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Mordor.Core;
using Mordor.Core.GameData;
using Mordor.Core.Storage.Tool;

namespace OpenDejenol.SaveTool;

/// <summary>
/// The editor of the game folder's game data (docs/SAVE_TOOL.md, "Game data"): its five tables - items,
/// monsters, spells, races, guilds - each a searchable list of its records and, for the record chosen,
/// a grid of its fields built from the field model (<see cref="GameDataFields"/>): the field's label,
/// its value, the range it may hold, and the fields that are not edited shown greyed with why.
///
/// <para>A value is checked as it is typed (<see cref="GameDataTable.SetText"/>): one that is taken
/// goes into the file's bytes in memory, one that is refused stays in its box in the refusal's colour
/// with the reason beside it, and Save is off while any box holds one. Save writes each changed file
/// whole through <see cref="GameDataTable.Save"/>, with no backup taken, and is refused for a
/// file that has changed since the editor read it. The races and the guilds are two tables of one
/// file (MDATA1), edited over the same bytes and saved together.</para>
///
/// <para>The game folder's files are edited and saved in place, with no backup taken (the player
/// takes one on the Backups page). What cannot be written - the game folder of a world another program
/// has open or open read-only, a game folder that cannot be written - is read once and
/// shown with "Read-only" and why (<see cref="GameDataTable.FromBytes"/>, which cannot be saved).</para>
/// </summary>
public sealed class GameDataEditor : Window
{
    public static readonly GameDataKind[] Kinds = { GameDataKind.Items, GameDataKind.Monsters, GameDataKind.Spells, GameDataKind.Races, GameDataKind.Guilds };

    public static string KindName(GameDataKind k) => k.ToString();

    private static readonly GridLength[] ListColumns = { new(46), new(1, GridUnitType.Star) };

    /// <summary>A line of the record list: the record's place in its table, the number it is known by (its Id, or its place), its name.</summary>
    internal sealed record RecordRow(int Row, string Key, string Name);

    /// <summary>A field's line in the grid.</summary>
    internal sealed class FieldLine
    {
        public required GameDataField Field { get; init; }
        public required TextBlock Label { get; init; }
        public required TextBox Box { get; init; }
        public required TextBlock Hint { get; init; }
    }

    private readonly string _dir;
    private readonly Dictionary<GameDataKind, GameDataTable> _tables = new();
    private readonly Dictionary<string, byte[]> _readOnlyBytes = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Text typed that was refused, by table, record and field: kept in its box until put right.</summary>
    private readonly Dictionary<(GameDataKind Kind, int Row, string Field), (string Text, string Why)> _pending = new();
    private readonly List<FieldLine> _lines = new();
    private bool _filling, _quietList, _mayClose;

    /// <summary>The files can be saved.</summary>
    internal bool Writable { get; }
    /// <summary>Why nothing can be edited here, when nothing can.</summary>
    internal string? ReadOnlyWhy { get; }
    internal string Source { get; }

    internal GameDataKind Kind { get; private set; }
    internal int Row { get; private set; } = -1;

    internal TabStrip TableTabs { get; }
    internal TextBox SearchBox { get; }
    internal ListBox Records { get; }
    internal TextBlock ListHeading { get; }
    internal TextBlock Heading { get; }
    internal TextBlock Banner { get; }
    internal Grid Fields { get; }
    internal TextBlock StatusText { get; }
    internal Button SaveButton { get; }
    internal IReadOnlyList<FieldLine> Lines => _lines;

    /// <summary>A table of the game folder's files, to edit in place; with <paramref name="dungeon"/>, the Dungeon tab shown first.</summary>
    internal static GameDataEditor Edit(string gameDir, GameDataKind kind, bool dungeon = false) => new(gameDir, readOnlyWhy: null, kind, dungeon);

    /// <summary>A table of the game folder's files, shown read-only, <paramref name="why"/> on its banner.</summary>
    internal static GameDataEditor View(string gameDir, GameDataKind kind, string why, bool dungeon = false) => new(gameDir, readOnlyWhy: why, kind, dungeon);

    /// <summary>The tab after the five tables: the dungeon (MDATA11, <see cref="DungeonPane"/>).</summary>
    public const string DungeonTabName = "Dungeon";

    private GameDataEditor(string dir, string? readOnlyWhy, GameDataKind kind, bool dungeon = false)
    {
        const string source = "game folder files";
        bool writable = readOnlyWhy == null;
        _dir = dir;
        Writable = writable;
        ReadOnlyWhy = readOnlyWhy;
        Source = source;
        Title = $"Game data: {source}";
        Width = 1000;
        Height = 680;
        MinWidth = 760;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ToolApp.Dress(this);

        var title = ToolUi.Text((writable ? "Editing " : "Viewing ") + source, ToolPalette.Navy, bold: true, size: 14);
        TableTabs = new TabStrip { ItemsSource = Kinds.Select(KindName).Append(DungeonTabName).ToList(), Margin = new Thickness(0, 4, 0, 0) };
        var head = new StackPanel { Spacing = 2, Children = { title, TableTabs } };
        var header = new Border { Background = ToolPalette.Banner, Padding = new Thickness(12, 8, 12, 0), Child = head };

        Banner = ToolUi.Text(readOnlyWhy ?? "", ToolPalette.Warning, bold: true, wrap: true);
        var banner = new Border
        {
            Padding = new Thickness(12, 6),
            Background = ToolPalette.Well,
            BorderBrush = ToolPalette.Warning,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = Banner,
            IsVisible = readOnlyWhy != null,
        };

        // the record list, searchable
        SearchBox = new TextBox { Background = ToolPalette.Field, Foreground = ToolPalette.Text, Watermark = "Search by name or number", Margin = new Thickness(0, 0, 0, 6) };
        SearchBox.TextChanged += (_, _) => FillList();
        Records = new ListBox
        {
            Background = ToolPalette.List,
            Foreground = ToolPalette.Text,
            ItemTemplate = new FuncDataTemplate<RecordRow>((r, _) => r == null ? new TextBlock() : ToolUi.Row(ListColumns,
                ToolUi.Text(r.Key, ToolPalette.Muted), ToolUi.Text(r.Name))),
        };
        Records.SelectionChanged += (_, _) =>
        {
            if (!_quietList && Records.SelectedItem is RecordRow r) ShowRecord(r.Row);
        };
        ListHeading = ToolUi.Text("Id", ToolPalette.Caption, bold: true);
        var listHead = ToolUi.Row(ListColumns, ListHeading, ToolUi.Text("Name", ToolPalette.Caption, bold: true));
        listHead.Margin = new Thickness(13, 0, 13, 4);
        var list = new DockPanel { Width = 260 };
        DockPanel.SetDock(SearchBox, Dock.Top);
        DockPanel.SetDock(listHead, Dock.Top);
        list.Children.Add(SearchBox);
        list.Children.Add(listHead);
        list.Children.Add(new Border { BorderBrush = ToolPalette.Shadow, BorderThickness = new Thickness(1), Child = Records });

        // the record's fields
        Heading = ToolUi.Text("", ToolPalette.Navy, bold: true, size: 14);
        Heading.Margin = new Thickness(0, 0, 0, 6);
        // the names, a divider to drag them wider or narrower, the boxes, the hints
        Fields = new Grid { ColumnDefinitions = new ColumnDefinitions("230,6,150,*"), Margin = new Thickness(8, 6, 12, 6) };
        var fieldsPanel = new DockPanel();
        DockPanel.SetDock(Heading, Dock.Top);
        fieldsPanel.Children.Add(Heading);
        fieldsPanel.Children.Add(new Border
        {
            Background = ToolPalette.Well,
            BorderBrush = ToolPalette.Shadow,
            BorderThickness = new Thickness(1),
            Child = new ScrollViewer { Content = Fields, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled },
        });

        var body = new DockPanel();
        _tableBody = body;
        _bodyHost = new Panel { Margin = new Thickness(12, 10, 12, 0), Children = { body } };
        DockPanel.SetDock(list, Dock.Left);
        list.Margin = new Thickness(0, 0, 12, 0);
        body.Children.Add(list);
        body.Children.Add(fieldsPanel);

        // the foot: what is not saved yet, or refused; Save and Close
        StatusText = ToolUi.Text("", ToolPalette.Muted, wrap: true);
        SaveButton = ToolUi.Button("Save", async () => await SaveAndSay());
        SaveButton.IsVisible = writable;
        var close = ToolUi.Button("Close", () => Close());
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Children = { SaveButton, close } };
        var foot = new DockPanel { Margin = new Thickness(12, 8, 12, 10) };
        DockPanel.SetDock(buttons, Dock.Right);
        foot.Children.Add(buttons);
        foot.Children.Add(StatusText);

        var root = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(banner, Dock.Top);
        DockPanel.SetDock(foot, Dock.Bottom);
        root.Children.Add(header);
        root.Children.Add(banner);
        root.Children.Add(foot);
        root.Children.Add(_bodyHost);
        Content = root;

        TableTabs.SelectionChanged += (_, _) =>
        {
            if (TableTabs.SelectedIndex == Kinds.Length) ShowDungeon();
            else if (TableTabs.SelectedIndex >= 0 && (Kinds[TableTabs.SelectedIndex] != Kind || ShowingDungeon)) ShowTable(Kinds[TableTabs.SelectedIndex]);
        };
        Closing += (_, e) =>
        {
            if (_mayClose || !Writable || !HasEdits) return;
            e.Cancel = true;
            _ = AskToClose();
        };
        Kind = kind;
        if (dungeon) TableTabs.SelectedIndex = Kinds.Length;
        else
        {
            TableTabs.SelectedIndex = Array.IndexOf(Kinds, kind);
            ShowTable(kind);
        }
    }

    // ------------------------------------------------------------------ the dungeon

    private readonly DockPanel _tableBody;
    private readonly Panel _bodyHost;

    /// <summary>The Dungeon tab, made the first time it is shown; null until then, or when MDATA11 could not be read.</summary>
    internal DungeonPane? Dungeon { get; private set; }

    internal bool ShowingDungeon => Dungeon?.IsVisible == true && !_tableBody.IsVisible;

    /// <summary>The Dungeon tab shown in place of the tables' list and fields.</summary>
    internal void ShowDungeon()
    {
        if (TableTabs.SelectedIndex != Kinds.Length) TableTabs.SelectedIndex = Kinds.Length;
        if (Dungeon == null)
        {
            try
            {
                var table = Writable ? DungeonTable.Open(_dir) : DungeonTable.FromBytes(ReadOnly(GameFiles.DataFile(_dir, DungeonTable.File)));
                IReadOnlyList<Monster> monsters;
                try { monsters = MdrLoader.LoadMonsters(GameFiles.DataFile(_dir, "MDATA5.MDR")); }
                catch { monsters = Array.Empty<Monster>(); }
                Dungeon = new DungeonPane(table, monsters, Writable, UpdateState);
                _bodyHost.Children.Add(Dungeon);
            }
            catch (Exception e)
            {
                Say($"{DungeonTable.File} could not be read: {e.Message}", ToolPalette.Maroon);
                return;
            }
        }
        _tableBody.IsVisible = false;
        Dungeon.IsVisible = true;
        UpdateState();
    }

    // ------------------------------------------------------------------ the tables

    /// <summary>The table, read the first time it is asked for; the races and guilds over one MDATA1's bytes.</summary>
    internal GameDataTable Table(GameDataKind kind)
    {
        if (_tables.TryGetValue(kind, out var t)) return t;
        var layout = GameDataFields.For(kind);
        var sibling = _tables.Values.FirstOrDefault(x => x.Layout.File == layout.File);
        if (sibling != null) t = sibling.Other(kind);
        else if (Writable) t = GameDataTable.Open(_dir, kind);
        else
        {
            if (!_readOnlyBytes.TryGetValue(layout.File, out var bytes))
                _readOnlyBytes[layout.File] = bytes = ReadOnly(GameFiles.DataFile(_dir, layout.File));
            t = GameDataTable.FromBytes(bytes, kind);
        }
        _tables[kind] = t;
        return t;
    }

    /// <summary>A file's bytes, opened for reading only and shared with anything else that has it open.</summary>
    private static byte[] ReadOnly(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var bytes = new byte[fs.Length];
        fs.ReadExactly(bytes);
        return bytes;
    }

    private GameDataTable? Current { get; set; }

    /// <summary>Edits made and not saved, in any table.</summary>
    internal bool HasEdits => _tables.Values.Any(t => t.Changed) || Dungeon?.Table.Changed == true;

    /// <summary>The table shown: its fields' grid built from the model, its records listed, the first (or the one shown before) chosen.</summary>
    internal void ShowTable(GameDataKind kind)
    {
        Kind = kind;
        _tableBody.IsVisible = true;
        if (Dungeon != null) Dungeon.IsVisible = false;
        if (TableTabs.SelectedIndex != Array.IndexOf(Kinds, kind)) TableTabs.SelectedIndex = Array.IndexOf(Kinds, kind);
        try { Current = Table(kind); }
        catch (Exception e)
        {
            Current = null;
            BuildGrid(null);
            Records.ItemsSource = null;
            Row = -1;
            Heading.Text = $"{KindName(kind)}: the table could not be read";
            Say($"{GameDataFields.For(kind).File} could not be read: {e.Message}", ToolPalette.Maroon);
            return;
        }
        BuildGrid(Current.Layout);
        ListHeading.Text = Current.Layout.Field("Id") != null ? "Id" : "#";
        Row = -1;
        FillList();
        if (Row < 0 && Current.Count > 0) ShowRecord(0);
        UpdateState();
    }

    private void BuildGrid(GameDataLayout? layout)
    {
        Fields.Children.Clear();
        Fields.RowDefinitions.Clear();
        _lines.Clear();
        if (layout == null) return;
        foreach (var f in layout.Fields)
        {
            bool editable = Writable && f.Editable;
            var label = ToolUi.Text(f.Label, f.Editable ? ToolPalette.Text : ToolPalette.Muted);
            ToolTip.SetTip(label, $"{f.Label}\n{f.Name}: {TypeWords(f)}" + (f.Offset >= 0 ? $", at the name's end + {f.Offset}" : ""));
            var box = new TextBox
            {
                IsReadOnly = !editable,
                // a box that takes no typing is on the panel's own ground: greyed in Light, sunk in Dark
                Background = editable ? ToolPalette.Field : ToolPalette.Well,
                Foreground = f.Editable ? ToolPalette.Text : ToolPalette.Muted,
                FontFamily = f.Type == GameDataFieldType.Name ? FontFamily.Default : ToolUi.Mono,
                MinHeight = 28,
                Padding = new Thickness(6, 3),
                VerticalAlignment = VerticalAlignment.Center,
                // a name box takes no more than the record holds (the limit, not a message)
                MaxLength = f.Type == GameDataFieldType.Name ? layout.MaxNameLength : 400,
            };
            var hint = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
            var line = new FieldLine { Field = f, Label = label, Box = box, Hint = hint };
            box.TextChanged += (_, _) => Typed(line);
            int r = Fields.RowDefinitions.Count;
            Fields.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            label.Margin = new Thickness(0, 3, 8, 3);
            Grid.SetRow(label, r); Grid.SetColumn(label, 0);
            Grid.SetRow(box, r); Grid.SetColumn(box, 2);
            Grid.SetRow(hint, r); Grid.SetColumn(hint, 3);
            Fields.Children.Add(label);
            Fields.Children.Add(box);
            Fields.Children.Add(hint);
            _lines.Add(line);
        }
        // the names' column widened or narrowed by dragging (a long name is cut short, its whole on its tooltip)
        var splitter = new GridSplitter { Width = 6, Background = ToolPalette.Shadow, ResizeDirection = GridResizeDirection.Columns, HorizontalAlignment = HorizontalAlignment.Stretch };
        Grid.SetColumn(splitter, 1);
        Grid.SetRow(splitter, 0);
        Grid.SetRowSpan(splitter, Math.Max(1, Fields.RowDefinitions.Count));
        Fields.Children.Add(splitter);
    }

    private static string TypeWords(GameDataField f) => f.Type switch
    {
        GameDataFieldType.Name => "the record's name",
        GameDataFieldType.Int16 => "an Integer (2 bytes)",
        GameDataFieldType.Int32 => "a Long (4 bytes)",
        _ => f.WholeNumber ? "a Single (4 bytes) the game reads as a whole number" : "a Single (4 bytes)",
    };

    /// <summary>What a field may hold, in a few words: "integer [lo, hi]" or "float"; nothing for a name (its box holds no more than the record does).</summary>
    internal string RangeHint(GameDataField f)
    {
        string N(double v) => v.ToString("0", CultureInfo.InvariantCulture);
        return f.Type switch
        {
            GameDataFieldType.Name => "",
            GameDataFieldType.Single when !f.WholeNumber => "float",
            _ => $"integer [{N(f.Min)}, {N(f.Max)}]",
        };
    }

    // ------------------------------------------------------------------ the record list

    /// <summary>The records that match the search: a name holding the text (any case), or the number they are known by.</summary>
    internal IReadOnlyList<RecordRow> Listed => Records.ItemsSource?.Cast<RecordRow>().ToList() ?? new List<RecordRow>();

    private string KeyOf(GameDataTable t, int row) =>
        t.Layout.Field("Id") is GameDataField id ? t.Text(row, id) : row.ToString(CultureInfo.InvariantCulture);

    internal void FillList()
    {
        if (Current is not GameDataTable t) { Records.ItemsSource = null; return; }
        string q = (SearchBox.Text ?? "").Trim();
        var rows = new List<RecordRow>();
        for (int i = 0; i < t.Count; i++)
        {
            string name = t.Name(i), key = KeyOf(t, i);
            if (q == "" || name.Contains(q, StringComparison.OrdinalIgnoreCase) || key == q) rows.Add(new RecordRow(i, key, name));
        }
        _quietList = true;
        try
        {
            Records.ItemsSource = rows;
            Records.SelectedItem = rows.FirstOrDefault(r => r.Row == Row);
        }
        finally { _quietList = false; }
        // a search that hides the record shown leaves it shown; one shown with nothing yet picks the first match
        if (Row < 0 && rows.Count > 0) ShowRecord(rows[0].Row);
    }

    /// <summary>The record <paramref name="row"/> (its place in the table) shown in the grid.</summary>
    internal void ShowRecord(int row)
    {
        if (Current is not GameDataTable t || row < 0 || row >= t.Count) return;
        Row = row;
        _filling = true;
        try
        {
            foreach (var line in _lines)
            {
                if (_pending.TryGetValue((Kind, row, line.Field.Name), out var p)) { line.Box.Text = p.Text; ShowHint(line, p.Why); }
                else { line.Box.Text = t.Text(row, line.Field); ShowHint(line, null); }
            }
        }
        finally { _filling = false; }
        Heading.Text = $"{KindName(Kind)}: {KeyOf(t, row)}  {t.Name(row)}";
        if ((Records.SelectedItem as RecordRow)?.Row != row)
        {
            _quietList = true;
            try { Records.SelectedItem = Listed.FirstOrDefault(r => r.Row == row); }
            finally { _quietList = false; }
        }
    }

    private void ShowHint(FieldLine line, string? why)
    {
        var f = line.Field;
        if (why != null)
        {
            line.Hint.Text = why;
            line.Hint.Foreground = ToolPalette.Maroon;
            line.Box.BorderBrush = ToolPalette.Maroon;
            line.Box.BorderThickness = new Thickness(2);
        }
        else
        {
            line.Hint.Text = f.ReadOnlyBecause != null ? "" : RangeHint(f);
            line.Hint.Foreground = ToolPalette.Muted;
            line.Box.ClearValue(TextBox.BorderBrushProperty);
            line.Box.ClearValue(TextBox.BorderThicknessProperty);
        }
    }

    // ------------------------------------------------------------------ editing

    private void Typed(FieldLine line)
    {
        if (_filling || Current == null || Row < 0) return;
        SetField(line.Field.Name, line.Box.Text ?? "", fromBox: true);
    }

    /// <summary>
    /// A field of the record shown given <paramref name="text"/>, as if typed: taken into the file's
    /// bytes, or refused with why (and kept in its box until put right). Null when taken.
    /// </summary>
    internal string? SetField(string field, string text) => SetField(field, text, fromBox: false);

    private string? SetField(string field, string text, bool fromBox)
    {
        if (Current is not GameDataTable t || Row < 0) return "No record is shown.";
        var line = _lines.FirstOrDefault(l => l.Field.Name == field);
        if (line == null) return $"{KindName(Kind)} has no field {field}.";
        var f = line.Field;
        string? why = !Writable ? ReadOnlyWhy
            : f.Editable && text == t.Text(Row, f) ? null   // as it is already: nothing to change
            : t.SetText(Row, f, text);
        var key = (Kind, Row, f.Name);
        if (why == null) _pending.Remove(key);
        else if (Writable && f.Editable) _pending[key] = (text, why);
        if (!fromBox)
        {
            _filling = true;
            try { line.Box.Text = why == null || (Writable && f.Editable) ? text : t.Text(Row, f); }
            finally { _filling = false; }
        }
        ShowHint(line, Writable && f.Editable ? why : null);
        if (f.Type == GameDataFieldType.Name && why == null)
        {
            FillList();
            Heading.Text = $"{KindName(Kind)}: {KeyOf(t, Row)}  {t.Name(Row)}";
        }
        UpdateState();
        return why;
    }

    /// <summary>The fields holding a refused value, as "Items 3: Attack".</summary>
    internal IReadOnlyList<string> Refused =>
        _pending.Select(p => $"{KindName(p.Key.Kind)} {p.Key.Row}: {GameDataFields.For(p.Key.Kind).Field(p.Key.Field)?.Label ?? p.Key.Field}").ToList();

    private void UpdateState()
    {
        SaveButton.IsEnabled = Writable && HasEdits && _pending.Count == 0 && Dungeon?.HasRefused != true;
        if (!Writable) Say("Shown read-only.");
        else if (_pending.Count > 0)
            Say($"{_pending.Count} field{(_pending.Count == 1 ? " holds a value" : "s hold values")} that cannot be saved ({string.Join(", ", Refused.Take(3))}{(_pending.Count > 3 ? ", ..." : "")}): put {(_pending.Count == 1 ? "it" : "them")} right to save.", ToolPalette.Maroon);
        else if (HasEdits)
        {
            var files = _tables.Values.Where(x => x.Changed).Select(x => x.Layout.File).Distinct(StringComparer.OrdinalIgnoreCase)
                .Concat(Dungeon?.Table.Changed == true ? new[] { DungeonTable.File } : Array.Empty<string>());
            Say($"Edits not saved yet ({string.Join(", ", files)}).", ToolPalette.Warning);
        }
        else if (StatusText.Foreground != ToolPalette.Green) Say("");
    }

    private void Say(string text, IBrush? ink = null)
    {
        StatusText.Text = text;
        StatusText.Foreground = ink ?? ToolPalette.Muted;
    }

    // ------------------------------------------------------------------ saving

    /// <summary>
    /// Every changed file written (<see cref="GameDataTable.Save"/>), with no backup taken.
    /// Null when saved (or nothing to save); otherwise why not - a refused value still in a box, or a file that changed since it was read, which is left as it is.
    /// </summary>
    internal string? Save()
    {
        if (!Writable) return ReadOnlyWhy ?? "Nothing here can be saved.";
        if (_pending.Count > 0)
            return $"Nothing was saved: {string.Join(", ", Refused)} {(_pending.Count == 1 ? "holds a value" : "hold values")} that cannot be saved. Put {(_pending.Count == 1 ? "it" : "them")} right first.";
        if (Dungeon?.HasRefused == true) return "Nothing was saved: the room typed on the Dungeon tab cannot be saved. Put it right first.";
        var changed = _tables.Values.Where(t => t.Changed).GroupBy(t => t.Layout.File, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
        bool dungeon = Dungeon?.Table.Changed == true;
        if (changed.Count == 0 && !dungeon) return null;
        var errors = new List<string>();
        var saved = new List<string>();
        if (dungeon)
        {
            try
            {
                Dungeon!.Table.Save();
                saved.Add(DungeonTable.File);
            }
            catch (InvalidOperationException e) when (e.Message.Contains("changed since it was read", StringComparison.Ordinal))
            {
                errors.Add($"{DungeonTable.File} was not saved: it has changed since this editor read it (another editor or program saved it). "
                           + "Your edits to it are still here but are not written. Close this editor, open it again, and make them again.");
            }
            catch (Exception e)
            {
                errors.Add($"{DungeonTable.File} was not saved: {e.Message}");
            }
        }
        foreach (var t in changed)
        {
            string file = t.Layout.File;
            try
            {
                t.Save();
                saved.Add(file);
            }
            catch (InvalidOperationException e) when (e.Message.Contains("changed since it was read", StringComparison.Ordinal))
            {
                errors.Add($"{file} was not saved: it has changed since this editor read it (another editor or program saved it). "
                           + "Your edits to it are still here but are not written. Close this editor, open it again, and make them again.");
            }
            catch (Exception e)
            {
                errors.Add($"{file} was not saved: {e.Message}");
            }
        }
        UpdateState();
        if (errors.Count > 0)
        {
            string text = string.Join("\n\n", errors) + (saved.Count > 0 ? $"\n\nSaved: {string.Join(", ", saved)}." : "");
            Say(errors[0], ToolPalette.Maroon);
            return text;
        }
        Say($"Saved {string.Join(", ", saved)}.", ToolPalette.Green);
        return null;
    }

    private async Task SaveAndSay()
    {
        if (Save() is string why) await ToolUi.Tell(this, "Not saved", why);
    }

    /// <summary>The edits not saved let go of: the window closes without asking.</summary>
    internal void Discard() => _mayClose = true;

    private async Task AskToClose()
    {
        if (await ToolUi.Ask(this, "Edits not saved", "The edits made here have not been saved. Close and lose them?", "Close", "Keep editing"))
        {
            _mayClose = true;
            Close();
        }
    }
}
