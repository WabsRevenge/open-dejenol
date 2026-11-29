using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Mordor.Core;
using Mordor.Core.Storage.Tool;

namespace OpenDejenol.SaveTool;

/// <summary>
/// Edit a character (docs/design/SAVES-0.2.md 10.2; docs/SAVE_TOOL.md, "The editor"): stats and gold,
/// guilds and levels, the pack and the bank with items picked by name from the game data, location,
/// ailments, companions, and the raw JSON of the replayed state. Save holds every changed part to the
/// game's rules and appends one record (cause "edited in Save Tool", detail the parts edited) after an
/// event backup; a refusal stays in the window with what to put right. Closes with the
/// <see cref="EditResult"/>, or null.
/// </summary>
public sealed class CharacterEditWindow : Window
{
    private readonly ToolWorld _world;
    private readonly ToolGameData _data;
    internal CharacterDraft Draft { get; }

    internal TabControl Tabs { get; }
    internal TextBox[] StatBoxes { get; } = new TextBox[6];
    internal TextBox GoldBox { get; }
    internal TextBox BankGoldBox { get; }
    internal ListBox GuildList { get; private set; } = null!;
    internal ListBox PackList { get; private set; } = null!;
    internal ListBox BankList { get; private set; } = null!;
    internal ListBox CompanionList { get; private set; } = null!;
    internal ComboBox LevelBox { get; private set; } = null!;
    internal TextBox XBox { get; private set; } = null!;
    internal TextBox YBox { get; private set; } = null!;
    internal ComboBox FacingBox { get; private set; } = null!;
    internal CheckBox PoisonedBox { get; private set; } = null!;
    internal TextBox PoisonLevelBox { get; private set; } = null!;
    internal CheckBox DiseasedBox { get; private set; } = null!;
    internal TextBox DiseaseLevelBox { get; private set; } = null!;
    internal CheckBox ParalysedBox { get; private set; } = null!;
    internal TextBox RawBox { get; private set; } = null!;
    internal Picker<Item> PackItem { get; private set; } = null!;
    internal Picker<Item> BankItem { get; private set; } = null!;
    internal Picker<Monster> CompanionMonster { get; private set; } = null!;
    internal TextBlock Verdict { get; }
    internal Button SaveButton { get; }

    private static readonly string[] Facings = { "1 North", "2 East", "3 South", "4 West" };

    public CharacterEditWindow(ToolWorld world, CharacterDraft draft, ToolGameData data)
    {
        _world = world;
        _data = data;
        Draft = draft;
        Title = $"Edit {draft.Name} ({draft.Id})";
        Width = 860;
        Height = 620;
        MinWidth = 700;
        MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ToolApp.Dress(this);

        GoldBox = EditorUi.Box(CharacterDraft.Money(draft.GoldOnHand), 200);
        BankGoldBox = EditorUi.Box(CharacterDraft.Money(draft.GoldInBank), 200);
        Tabs = new TabControl();
        Tabs.Items.Add(Page("Stats and gold", StatsPage()));
        Tabs.Items.Add(Page("Guilds", GuildsPage()));
        Tabs.Items.Add(Page("Pack", SlotsPage(pack: true)));
        Tabs.Items.Add(Page("Bank", SlotsPage(pack: false)));
        Tabs.Items.Add(Page("Location", LocationPage()));
        Tabs.Items.Add(Page("Ailments", AilmentsPage()));
        Tabs.Items.Add(Page("Companions", CompanionsPage()));
        Tabs.Items.Add(Page("Raw JSON", RawPage()));

        Verdict = ToolUi.Text("Changes are kept here until Save. Save writes them as one record in the character's log, after a backup of the world.", ToolPalette.Muted, wrap: true);
        SaveButton = new Button { Content = "Save", IsDefault = true, MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };
        var close = new Button { Content = "Close", IsCancel = true, MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };
        SaveButton.Click += (_, _) => Commit();
        close.Click += (_, _) => Close(null);
        SaveButton.IsEnabled = !world.ReadOnly;
        var foot = new DockPanel { Margin = new Thickness(12, 8, 12, 12) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { SaveButton, close } };
        DockPanel.SetDock(buttons, Dock.Right);
        foot.Children.Add(buttons);
        Verdict.Margin = new Thickness(0, 0, 12, 0);
        foot.Children.Add(Verdict);

        var head = ToolUi.Text($"{draft.Name}  ({draft.Id})   {draft.Race}, {draft.Alignment}"
                               + (draft.IsDead ? draft.Stoned ? "   - turned to stone" : "   - dead" : ""), ToolPalette.Navy, bold: true);
        head.Margin = new Thickness(12, 10, 12, 4);
        var root = new DockPanel();
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(foot, Dock.Bottom);
        root.Children.Add(head);
        root.Children.Add(foot);
        Tabs.Margin = new Thickness(8, 0, 8, 0);
        root.Children.Add(Tabs);
        Content = root;
    }

    // the pages' names at the body's size, so all eight sit on one line
    private static TabItem Page(string header, Control content) =>
        new() { Header = header, FontSize = 15, Content = new Border { Padding = new Thickness(6, 10, 6, 4), Child = content } };

    // ------------------------------------------------------------------ stats and gold

    private Control StatsPage()
    {
        var race = RaceData.All.FirstOrDefault(r => r.Name == Draft.Race);
        var s = new StackPanel { Spacing = 6 };
        s.Children.Add(ToolUi.Text("Stats", ToolPalette.Navy, bold: true));
        for (int i = 0; i < 6; i++)
        {
            StatBoxes[i] = EditorUi.Box(Draft.Stats[i].ToString(CultureInfo.InvariantCulture), 70);
            s.Children.Add(EditorUi.Labelled(RaceData.StatNamesLong[i], StatBoxes[i],
                hint: race == null ? null : $"a {race.Name}: {race.Min[i]} to {race.Max[i] + 5}"));
        }
        s.Children.Add(ToolUi.Text("Gold", ToolPalette.Navy, bold: true));
        s.Children.Add(EditorUi.Labelled("On hand", GoldBox, hint: "Currency: up to four decimal places"));
        s.Children.Add(EditorUi.Labelled("In the bank", BankGoldBox));
        s.Children.Add(ToolUi.Text("A stat is held to the race's least and to its most and five, where an item that raises it stops. Hits, spell points and Att/Def follow in the game, not here.", ToolPalette.Muted, wrap: true));
        return new ScrollViewer { Content = s };
    }

    // ------------------------------------------------------------------ guilds

    internal sealed record GuildRow(int Index, GuildMembership M)
    {
        public string Active => Index == 0 ? "active" : "";
    }

    private Control GuildsPage()
    {
        var (panel, list) = EditorUi.Table<GuildRow>(new GridLength[] { new(1, GridUnitType.Star), new(80), new(160), new(80) },
            new[] { "Guild", "Level", "Experience", "" },
            r => new Control[] { ToolUi.Text(r.M.Guild), ToolUi.Text(r.M.Level.ToString(CultureInfo.InvariantCulture)), ToolUi.Text(EditorUi.N(r.M.Experience)), ToolUi.Text(r.Active, ToolPalette.Navy, bold: true) });
        GuildList = list;
        var level = EditorUi.Box("", 70);
        var exp = EditorUi.Box("", 140);
        var join = EditorUi.Combo(GuildData.All.Select(g => g.Name), x => x, 160);
        void Refill()
        {
            int keep = list.SelectedIndex;
            list.ItemsSource = Draft.Guilds.Select((m, i) => new GuildRow(i, m)).ToList();
            list.SelectedIndex = Math.Min(Math.Max(keep, 0), Draft.Guilds.Count - 1);
        }
        list.SelectionChanged += (_, _) =>
        {
            if (list.SelectedItem is GuildRow r) { level.Text = r.M.Level.ToString(CultureInfo.InvariantCulture); exp.Text = r.M.Experience.ToString(CultureInfo.InvariantCulture); }
        };
        var set = EditorUi.Small("Set", () =>
        {
            if (list.SelectedItem is not GuildRow r) return;
            if (EditorUi.Int(level) is not int l || EditorUi.Long(exp) is not long x) { EditorUi.Say(Verdict, "Level and experience are whole numbers.", ToolPalette.Maroon); return; }
            r.M.Level = l;
            r.M.Experience = x;
            Refill();
        });
        var active = EditorUi.Small("Make active", () =>
        {
            if (list.SelectedItem is not GuildRow { Index: > 0 } r) return;
            Draft.Guilds.RemoveAt(r.Index);
            Draft.Guilds.Insert(0, r.M);
            list.SelectedIndex = 0;
            Refill();
        });
        var remove = EditorUi.Small("Leave", () =>
        {
            if (list.SelectedItem is not GuildRow r) return;
            if (Draft.Guilds.Count == 1) { EditorUi.Say(Verdict, "A character belongs to at least one guild.", ToolPalette.Maroon); return; }
            Draft.Guilds.RemoveAt(r.Index);
            Refill();
        });
        var add = EditorUi.Small("Join", () =>
        {
            if (join.SelectedItem is not string g) return;
            if (Draft.Guilds.Any(m => m.Guild == g)) { EditorUi.Say(Verdict, $"{Draft.Name} is in the {g} guild already.", ToolPalette.Maroon); return; }
            Draft.Guilds.Add(new GuildMembership { Guild = g, Level = 1 });
            Refill();
            list.SelectedIndex = Draft.Guilds.Count - 1;
        });
        Refill();
        var side = new StackPanel
        {
            Spacing = 8,
            Children =
            {
                EditorUi.Labelled("Level", level, 90), EditorUi.Labelled("Experience", exp, 90),
                EditorUi.Row(set, active, remove),
                ToolUi.Text("Join another guild", ToolPalette.Navy, bold: true),
                EditorUi.Row(join, add),
                ToolUi.Text("The first guild is the one the character is in now. Levels run 1 to the guild's highest (MDATA1); a guild joined here must take the character's race and alignment.", ToolPalette.Muted, wrap: true),
            },
        };
        return SideBySide(panel, side, 300);
    }

    private static DockPanel SideBySide(Control main, Control side, double width)
    {
        var d = new DockPanel();
        var s = new ScrollViewer { Content = side, Width = width, Margin = new Thickness(10, 0, 0, 0) };
        DockPanel.SetDock(s, Dock.Right);
        d.Children.Add(s);
        d.Children.Add(main);
        return d;
    }

    // ------------------------------------------------------------------ pack and bank

    internal sealed record SlotRow(int Slot, InventorySlot? S, string Item, string Align, string Charges, string Note);

    private SlotRow RowOf(int i, InventorySlot? s, bool pack)
    {
        bool empty = s == null || s.ItemId == 0 && !(pack && i == 0);
        return new SlotRow(i, s, empty ? "" : _data.ItemName(s!.ItemId), empty ? "" : s!.Alignment.ToString(),
            empty ? "" : s!.Charges.ToString(CultureInfo.InvariantCulture),
            empty ? "" : string.Join(", ", new[] { s!.Equipped ? "worn" : null, s.SlotCursed ? "cursed" : null, s.Known != IdLevel.All ? "known " + s.Known : null, pack && i == 0 ? "hands" : null }.Where(x => x != null)));
    }

    private Control SlotsPage(bool pack)
    {
        var (panel, list) = EditorUi.Table<SlotRow>(new GridLength[] { new(44), new(1, GridUnitType.Star), new(90), new(70), new(150) },
            new[] { "Slot", "Item", "Alignment", "Charges", "" },
            r => new Control[]
            {
                ToolUi.Text((pack ? r.Slot : r.Slot + 1).ToString(CultureInfo.InvariantCulture), ToolPalette.Muted), ToolUi.Text(r.Item),
                ToolUi.Text(r.Align, ToolPalette.Muted), ToolUi.Text(r.Charges, ToolPalette.Muted), ToolUi.Text(r.Note, r.Note.Contains("worn") ? ToolPalette.Warning : ToolPalette.Muted),
            });
        var items = _data.Items.Where(i => i.Id != Character.HandsItemId).OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase).ToList();
        var picker = new Picker<Item>(items, i => $"{i.Name}  ({i.Id})", "search by name", 270, vertical: true);
        var align = EditorUi.Combo(ItemAlignments.All, a => a.ToString(), 120);
        var charges = EditorUi.Box("0", 70);
        picker.Changed += () =>
        {
            if (picker.Chosen is not Item it) return;
            var allowed = ItemAlignments.All.Where(a => ToolGameData.AllowsAlignment(it, a)).ToList();
            align.ItemsSource = allowed;
            align.SelectedIndex = 0;
            charges.Text = Math.Clamp(it.Charges, 0, short.MaxValue).ToString(CultureInfo.InvariantCulture);
        };
        if (pack) { PackList = list; PackItem = picker; } else { BankList = list; BankItem = picker; }

        void Refill()
        {
            int keep = list.SelectedIndex;
            var rows = pack
                ? Draft.Pack.Select((s, i) => RowOf(i, s, true)).ToList()
                : Enumerable.Range(0, Character.BankSlots).Select(i => RowOf(i, i < Draft.Bank.Count ? Draft.Bank[i] : null, false)).ToList();
            list.ItemsSource = rows;
            list.SelectedIndex = keep >= 0 ? keep : pack ? 1 : 0;
        }
        var put = EditorUi.Small("Put here", () =>
        {
            if (list.SelectedItem is not SlotRow r) return;
            if (picker.Chosen is not Item it || align.SelectedItem is not ItemAlignment a) { EditorUi.Say(Verdict, "Pick an item and its alignment first.", ToolPalette.Maroon); return; }
            if (pack && r.Slot == 0) { EditorUi.Say(Verdict, "Slot 0 is the character's hands.", ToolPalette.Maroon); return; }
            if (r.S is { Equipped: true, ItemId: > 0 }) { EditorUi.Say(Verdict, "That slot's item is worn: take it off in the game first.", ToolPalette.Maroon); return; }
            var slot = CharacterDraft.NewSlot(it, a);
            if (EditorUi.Int(charges) is int c) slot.Charges = (short)Math.Clamp(c, short.MinValue, short.MaxValue);
            if (pack) Draft.Pack[r.Slot] = slot;
            else
            {
                while (Draft.Bank.Count <= r.Slot) Draft.Bank.Add(new InventorySlot());
                Draft.Bank[r.Slot] = slot;
            }
            Refill();
        });
        var empty = EditorUi.Small("Empty", () =>
        {
            if (list.SelectedItem is not SlotRow r || r.S == null) return;
            if (pack && r.Slot == 0) { EditorUi.Say(Verdict, "Slot 0 is the character's hands.", ToolPalette.Maroon); return; }
            if (r.S is { Equipped: true, ItemId: > 0 }) { EditorUi.Say(Verdict, "That slot's item is worn: take it off in the game first.", ToolPalette.Maroon); return; }
            if (pack) Draft.Pack[r.Slot] = null;
            else if (r.Slot < Draft.Bank.Count) Draft.Bank[r.Slot] = new InventorySlot();   // as a withdrawal leaves it (Party.cs, M5860.Ref = False)
            Refill();
        });
        Refill();
        var side = new StackPanel
        {
            Spacing = 8,
            Children =
            {
                ToolUi.Text("Item for the chosen slot", ToolPalette.Navy, bold: true),
                picker,
                EditorUi.Labelled("Alignment", align, 80),
                EditorUi.Labelled("Charges", charges, 80),
                EditorUi.Row(put, empty),
                ToolUi.Text(pack
                    ? "An item is put in unworn and fully known, with its charges and its curse as a chest leaves it. A worn item is taken off in the game, not here."
                    : "The Bank holds forty items. An emptied slot stays, as a withdrawal leaves it, and the next deposit fills it.", ToolPalette.Muted, wrap: true),
            },
        };
        return SideBySide(panel, side, 300);
    }

    // ------------------------------------------------------------------ location, ailments

    private Control LocationPage()
    {
        var levels = new List<string> { "Town" };
        for (int l = 1; l <= _data.Floors.Count; l++) levels.Add($"Level {l}  ({_data.Floors[l - 1].Width} by {_data.Floors[l - 1].Height})");
        LevelBox = EditorUi.Combo(levels, x => x, 220);
        LevelBox.SelectedIndex = Draft.DungeonLevel >= 0 && Draft.DungeonLevel < levels.Count ? Draft.DungeonLevel : -1;
        XBox = EditorUi.Box(Draft.X.ToString(CultureInfo.InvariantCulture), 70);
        YBox = EditorUi.Box(Draft.Y.ToString(CultureInfo.InvariantCulture), 70);
        FacingBox = EditorUi.Combo(Facings, x => x, 120);
        FacingBox.SelectedIndex = Draft.Facing is >= 1 and <= 4 ? Draft.Facing - 1 : -1;
        return new StackPanel
        {
            Spacing = 8,
            Children =
            {
                EditorUi.Labelled("Where", LevelBox),
                EditorUi.Labelled("X (across)", XBox, hint: "from 0"),
                EditorUi.Labelled("Y (down)", YBox, hint: "from 0"),
                EditorUi.Labelled("Facing", FacingBox),
                ToolUi.Text($"Now: {(Draft.DungeonLevel == 0 ? "in town" : $"level {Draft.DungeonLevel} at ({Draft.X}, {Draft.Y})")}. A square must be inside the level (MDATA11) and not solid rock; the character's area becomes the square's, as the game keeps it.", ToolPalette.Muted, wrap: true),
            },
        };
    }

    private Control AilmentsPage()
    {
        PoisonedBox = new CheckBox { Content = "Poisoned", IsChecked = Draft.Poisoned, Foreground = ToolPalette.Text, Width = 130 };
        PoisonLevelBox = EditorUi.Box(Draft.PoisonLevel.ToString(CultureInfo.InvariantCulture), 70);
        DiseasedBox = new CheckBox { Content = "Diseased", IsChecked = Draft.Diseased, Foreground = ToolPalette.Text, Width = 130 };
        DiseaseLevelBox = EditorUi.Box(Draft.DiseaseLevel.ToString(CultureInfo.InvariantCulture), 70);
        ParalysedBox = new CheckBox
        {
            Content = Draft.ParalysisLevel != 0 ? $"Paralysed (level {Draft.ParalysisLevel}): untick to free" : "Not paralysed",
            IsChecked = Draft.ParalysisLevel != 0,
            IsEnabled = Draft.ParalysisLevel != 0,
            Foreground = ToolPalette.Text,
        };
        PoisonedBox.IsCheckedChanged += (_, _) => { if (PoisonedBox.IsChecked != true) PoisonLevelBox.Text = "0"; };
        DiseasedBox.IsCheckedChanged += (_, _) => { if (DiseasedBox.IsChecked != true) DiseaseLevelBox.Text = "0"; };
        return new StackPanel
        {
            Spacing = 10,
            Children =
            {
                EditorUi.Row(PoisonedBox, ToolUi.Text("level"), PoisonLevelBox),
                EditorUi.Row(DiseasedBox, ToolUi.Text("level"), DiseaseLevelBox),
                ParalysedBox,
                ToolUi.Text(Draft.IsDead ? (Draft.Stoned ? "Turned to stone: " : "Dead: ") + "raised in the Morgue, not here." : "Alive.", Draft.IsDead ? ToolPalette.Maroon : ToolPalette.Muted),
                ToolUi.Text("Unticking poison or disease clears its level too, as Cure Poison and Cure Disease do. Paralysis is only lifted here, as the city gate lifts it.", ToolPalette.Muted, wrap: true),
            },
        };
    }

    // ------------------------------------------------------------------ companions

    internal sealed record CompanionRow(int Slot, Companion? C, string Creature, string Hits, string Binding, string Align);

    private Control CompanionsPage()
    {
        var (panel, list) = EditorUi.Table<CompanionRow>(new GridLength[] { new(44), new(1, GridUnitType.Star), new(90), new(80), new(90) },
            new[] { "Slot", "Creature", "Hits", "Binding", "Alignment" },
            r => new Control[] { ToolUi.Text((r.Slot + 1).ToString(CultureInfo.InvariantCulture), ToolPalette.Muted), ToolUi.Text(r.Creature), ToolUi.Text(r.Hits), ToolUi.Text(r.Binding, ToolPalette.Muted), ToolUi.Text(r.Align, ToolPalette.Muted) });
        CompanionList = list;
        var hits = EditorUi.Box("", 70);
        var binding = EditorUi.Box("", 70);
        var monsters = _data.Monsters.Where(m => m.Name.Trim().Length > 0).OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ToList();
        var picker = new Picker<Monster>(monsters, m => $"{m.Name}  (level {m.LevelFound})", "search by name", 270, vertical: true);
        CompanionMonster = picker;
        var align = EditorUi.Combo(new[] { ItemAlignment.Good, ItemAlignment.Neutral, ItemAlignment.Evil }, a => a.ToString(), 120);
        picker.Changed += () => { if (picker.Chosen is Monster m) align.SelectedItem = Confinement.AlignmentOf(m); };
        void Refill()
        {
            int keep = list.SelectedIndex;
            list.ItemsSource = Draft.Companions.Select((c, i) => c == null
                ? new CompanionRow(i, null, "(empty)", "", "", "")
                : new CompanionRow(i, c, (c.Name.Trim().Length > 0 ? c.Name.Trim() + ", " : "") + _data.MonsterName(c.Ref), $"{c.Hits} / {c.MaxHits}",
                    c.BindingLevel.ToString(CultureInfo.InvariantCulture), c.Alignment.ToString())).ToList();
            list.SelectedIndex = Math.Max(keep, 0);
        }
        list.SelectionChanged += (_, _) =>
        {
            if (list.SelectedItem is CompanionRow { C: Companion c }) { hits.Text = c.Hits.ToString(CultureInfo.InvariantCulture); binding.Text = c.BindingLevel.ToString(CultureInfo.InvariantCulture); }
            else hits.Text = binding.Text = "";
        };
        var set = EditorUi.Small("Set", () =>
        {
            if (list.SelectedItem is not CompanionRow { C: Companion c }) return;
            if (EditorUi.Int(hits) is not int h || EditorUi.Int(binding) is not int b) { EditorUi.Say(Verdict, "Hits and binding are whole numbers.", ToolPalette.Maroon); return; }
            c.Hits = h;
            c.BindingLevel = b;
            Refill();
        });
        var go = EditorUi.Small("Let go", () =>
        {
            if (list.SelectedItem is not CompanionRow { C: not null } r) return;
            Draft.Companions[r.Slot] = null;
            Refill();
        });
        var add = EditorUi.Small("Add", () =>
        {
            if (picker.Chosen is not Monster m || align.SelectedItem is not ItemAlignment a) { EditorUi.Say(Verdict, "Pick a creature and its alignment first.", ToolPalette.Maroon); return; }
            int free = Array.IndexOf(Draft.Companions, null);
            if (free < 0) { EditorUi.Say(Verdict, Confinement.NoRoom, ToolPalette.Maroon); return; }
            Draft.Companions[free] = CharacterDraft.NewCompanion(m, m.Ref, a);
            Refill();
            list.SelectedIndex = free;
        });
        Refill();
        var side = new StackPanel
        {
            Spacing = 8,
            Children =
            {
                EditorUi.Labelled("Hits", hits, 80), EditorUi.Labelled("Binding", binding, 80),
                EditorUi.Row(set, go),
                ToolUi.Text("Add a companion", ToolPalette.Navy, bold: true),
                picker,
                EditorUi.Labelled("Alignment", align, 80),
                add,
                ToolUi.Text($"A companion comes as the Confinement sells one: its creature's hits, bound at 5 and its floor (at most 10). Binding runs 0 to {Binding.Max}, or {Binding.ForLife} for life.", ToolPalette.Muted, wrap: true),
            },
        };
        return SideBySide(panel, side, 300);
    }

    // ------------------------------------------------------------------ raw

    private Control RawPage()
    {
        RawBox = new TextBox
        {
            Text = _world.RawText(Draft.Id) ?? "",
            AcceptsReturn = true,
            FontFamily = ToolUi.Mono,
            FontSize = 12,
            Background = ToolPalette.List,
            Foreground = ToolPalette.Text,
            TextWrapping = TextWrapping.NoWrap,
            IsReadOnly = _world.ReadOnly,
        };
        var save = ToolUi.Button("Save raw JSON", () => CommitRaw());
        save.IsEnabled = !_world.ReadOnly;
        var foot = EditorUi.Row(save, ToolUi.Text("Saved alone (not with the other pages): checked by the game's loader and the editor's rules first.", ToolPalette.Muted));
        foot.Margin = new Thickness(0, 6, 0, 0);
        var d = new DockPanel();
        DockPanel.SetDock(foot, Dock.Bottom);
        d.Children.Add(foot);
        d.Children.Add(RawBox);
        return d;
    }

    // ------------------------------------------------------------------ saving

    /// <summary>The boxes of the pages read into the draft; false (with why on the verdict line) when one does not read.</summary>
    internal bool ReadBoxes()
    {
        for (int i = 0; i < 6; i++)
        {
            if (EditorUi.Int(StatBoxes[i]) is not int v) { Tabs.SelectedIndex = 0; EditorUi.Say(Verdict, $"{RaceData.StatNamesLong[i]} is a whole number.", ToolPalette.Maroon); return false; }
            Draft.Stats[i] = v;
        }
        if (EditorUi.Money(GoldBox) is not decimal g || EditorUi.Money(BankGoldBox) is not decimal b) { Tabs.SelectedIndex = 0; EditorUi.Say(Verdict, "Gold is a number, with up to four decimal places.", ToolPalette.Maroon); return false; }
        if (decimal.Round(g, 4) != g || decimal.Round(b, 4) != b) { Tabs.SelectedIndex = 0; EditorUi.Say(Verdict, "Gold is Currency: four decimal places at most.", ToolPalette.Maroon); return false; }
        Draft.GoldOnHand = g;
        Draft.GoldInBank = b;
        if (LevelBox.SelectedIndex < 0 || EditorUi.Int(XBox) is not int x || EditorUi.Int(YBox) is not int y || FacingBox.SelectedIndex < 0)
        { Tabs.SelectedIndex = 4; EditorUi.Say(Verdict, "The location is a level, two whole numbers and a facing.", ToolPalette.Maroon); return false; }
        Draft.DungeonLevel = LevelBox.SelectedIndex;
        Draft.X = x;
        Draft.Y = y;
        Draft.Facing = FacingBox.SelectedIndex + 1;
        if (EditorUi.Int(PoisonLevelBox) is not int pl || EditorUi.Int(DiseaseLevelBox) is not int dl)
        { Tabs.SelectedIndex = 5; EditorUi.Say(Verdict, "A poison or disease level is a whole number.", ToolPalette.Maroon); return false; }
        Draft.Poisoned = PoisonedBox.IsChecked == true;
        Draft.PoisonLevel = pl;
        Draft.Diseased = DiseasedBox.IsChecked == true;
        Draft.DiseaseLevel = dl;
        if (ParalysedBox.IsChecked != true) Draft.ParalysisLevel = 0;
        return true;
    }

    /// <summary>Save: the pages' changes as one record; the window closes when it is written, and stays with the refusal when not.</summary>
    internal EditResult? Commit()
    {
        if (!ReadBoxes()) return null;
        var r = _world.SaveCharacter(Draft);
        if (r.Ok) Close(r);
        else EditorUi.Say(Verdict, r.Text, r.Title == "Nothing to save" ? ToolPalette.Muted : ToolPalette.Maroon);
        return r;
    }

    /// <summary>The raw JSON saved alone.</summary>
    internal EditResult CommitRaw()
    {
        var r = _world.SaveRaw(Draft.Id, RawBox.Text ?? "");
        if (r.Ok) Close(r);
        else EditorUi.Say(Verdict, r.Text, r.Title == "Nothing to save" ? ToolPalette.Muted : ToolPalette.Maroon);
        return r;
    }
}
