using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Mordor.Core;
using Mordor.Core.Storage.Tool;

namespace OpenDejenol.SaveTool;

/// <summary>
/// Edit a character (docs/design/SAVES-0.2.md 10.2; docs/GAME_EDITOR.md, "The editor"): name, race,
/// alignment, stats and gold, guilds and levels, the pack and the bank with items picked by name from
/// the game data, location, ailments, companions, and the raw JSON of the replayed state. Save first
/// lists every change in a confirmation box; then it appends one record for the fields (cause "edited in
/// game editor", detail the parts edited), and the rename as its own; no backup is taken. A refusal
/// stays in the window. Closes with the last <see cref="EditResult"/>, or null.
/// </summary>
public sealed class CharacterEditWindow : Window
{
    private readonly ToolWorld _world;
    private readonly ToolGameData _data;
    internal CharacterDraft Draft { get; }

    internal TabControl Tabs { get; }
    internal TextBox NameBox { get; private set; } = null!;
    internal TextBlock NameVerdict { get; private set; } = null!;
    internal ComboBox RaceBox { get; private set; } = null!;
    internal ComboBox AlignmentBox { get; private set; } = null!;
    internal TextBox[] StatBoxes { get; } = new TextBox[6];
    internal TextBlock[] StatRanges { get; } = new TextBlock[6];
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
    internal TextBox ParalysisLevelBox { get; private set; } = null!;
    internal ComboBox LifeBox { get; private set; } = null!;
    internal TextBox RawBox { get; private set; } = null!;
    internal Picker<Item> PackItem { get; private set; } = null!;
    internal Picker<Item> BankItem { get; private set; } = null!;
    internal Picker<Monster> CompanionMonster { get; private set; } = null!;
    internal TextBlock Verdict { get; }
    internal Button SaveButton { get; }

    // the gold the character had: a fraction the game left (Currency) stays when the box is not changed
    private readonly (decimal OnHand, decimal InBank) _goldAtOpen;

    private static readonly string[] Facings ={ "1 North", "2 East", "3 South", "4 West" };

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

        _goldAtOpen = (draft.GoldOnHand, draft.GoldInBank);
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

        Verdict = ToolUi.Text("", ToolPalette.Muted, wrap: true);
        SaveButton = new Button { Content = "Save", IsDefault = true, MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };
        var close = new Button { Content = "Cancel", IsCancel = true, MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };
        SaveButton.Click += async (_, _) => await Save();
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
        var s = new StackPanel { Spacing = 6 };
        // the name, checked as it is typed as Rename checks it (the name rules, every other name); nothing said while it is the character's own
        NameBox = EditorUi.Box(Draft.Name, 200);
        NameBox.MaxLength = 200;
        NameVerdict = ToolUi.Text("", ToolPalette.Muted);
        var nameRow = EditorUi.Labelled("Name", NameBox);
        nameRow.Children.Add(NameVerdict);
        NameBox.TextChanged += (_, _) =>
        {
            var check = _world.CheckName(Draft.Id, NameBox.Text ?? "");
            NameVerdict.Text = check.Unchanged ? "" : check.Ok ? $"\"{check.Clean}\" is free." : check.Box.Text;
            NameVerdict.Foreground = check.Ok ? ToolPalette.Green : ToolPalette.Maroon;
            Verdict.Text = "";   // a refusal of the last Save is old news once the name is typed again
        };
        s.Children.Add(nameRow);
        // the race's names from MDATA1, and the character's own if MDATA1 does not have it
        var races = RaceData.All.Select(r => r.Name).ToList();
        if (!races.Contains(Draft.Race)) races.Insert(0, Draft.Race);
        RaceBox = EditorUi.Combo(races, x => x, 200);
        RaceBox.SelectedItem = Draft.Race;
        AlignmentBox = EditorUi.Combo(Enum.GetValues<Alignment>(), a => a.ToString(), 200);
        AlignmentBox.SelectedItem = Draft.Alignment;
        s.Children.Add(EditorUi.Labelled("Race", RaceBox));
        s.Children.Add(EditorUi.Labelled("Alignment", AlignmentBox));
        s.Children.Add(ToolUi.Text("Stats", ToolPalette.Navy, bold: true));
        // each stat's usual range for the race chosen: its least to its most and five (ItemUse.ApplyStatMods)
        for (int i = 0; i < 6; i++)
        {
            StatBoxes[i] = EditorUi.Box(Draft.Stats[i].ToString(CultureInfo.InvariantCulture), 70);
            StatRanges[i] = ToolUi.Text("", ToolPalette.Muted);
            var row = EditorUi.Labelled(RaceData.StatNamesLong[i], StatBoxes[i]);
            row.Children.Add(StatRanges[i]);
            s.Children.Add(row);
        }
        void Ranges()
        {
            var race = RaceData.All.FirstOrDefault(r => r.Name == RaceBox.SelectedItem as string);
            for (int i = 0; i < 6; i++) StatRanges[i].Text = race == null ? "" : $"{race.Min[i]} to {race.Max[i] + 5}";
        }
        RaceBox.SelectionChanged += (_, _) => Ranges();
        Ranges();
        s.Children.Add(ToolUi.Text("Gold", ToolPalette.Navy, bold: true));
        s.Children.Add(EditorUi.Labelled("On hand", GoldBox));
        s.Children.Add(EditorUi.Labelled("In the bank", BankGoldBox));
        return new ScrollViewer { Content = s };
    }

    // ------------------------------------------------------------------ guilds

    /// <summary>
    /// One guild of the page: every guild of MDATA1 in its order, then any the character is in that
    /// MDATA1 does not have. <see cref="M"/> is null when the character has not joined it.
    /// </summary>
    internal sealed record GuildRow(string Guild, GuildMembership? M, bool IsActive)
    {
        public const string ActiveStatus = "active", MemberStatus = "member", NotJoinedStatus = "not joined";
        public string Status => IsActive ? ActiveStatus : M != null ? MemberStatus : NotJoinedStatus;
    }

    internal Button GuildSet { get; private set; } = null!;
    internal Button GuildMakeActive { get; private set; } = null!;
    internal Button GuildLeave { get; private set; } = null!;
    internal Button GuildJoin { get; private set; } = null!;

    internal List<GuildRow> GuildRows() =>
        GuildData.All.Select(g => g.Name)
            .Concat(Draft.Guilds.Select(m => m.Guild).Where(n => GuildData.All.All(g => g.Name != n)))
            .Select(n => new GuildRow(n, Draft.Guilds.FirstOrDefault(m => m.Guild == n), Draft.Guilds.Count > 0 && Draft.Guilds[0].Guild == n))
            .ToList();

    private Control GuildsPage()
    {
        var (panel, list) = EditorUi.Table<GuildRow>(new GridLength[] { new(1, GridUnitType.Star), new(110), new(80), new(160) },
            new[] { "Guild", "Status", "Level", "Experience" },
            r => new Control[]
            {
                ToolUi.Text(r.Guild),
                ToolUi.Text(r.Status, r.IsActive ? ToolPalette.Navy : r.M != null ? ToolPalette.Text : ToolPalette.Muted, bold: r.IsActive),
                ToolUi.Text(r.M == null ? "" : r.M.Level.ToString(CultureInfo.InvariantCulture)),
                ToolUi.Text(r.M == null ? "" : EditorUi.N(r.M.Experience)),
            });
        GuildList = list;
        var level = EditorUi.Box("", 70);
        var exp = EditorUi.Box("", 140);
        void Show()
        {
            var r = list.SelectedItem as GuildRow;
            level.Text = r?.M?.Level.ToString(CultureInfo.InvariantCulture) ?? "";
            exp.Text = r?.M?.Experience.ToString(CultureInfo.InvariantCulture) ?? "";
            level.IsEnabled = exp.IsEnabled = GuildSet.IsEnabled = r?.M != null;
            GuildMakeActive.IsEnabled = GuildLeave.IsEnabled = r is { M: not null, IsActive: false };
            GuildJoin.IsEnabled = r is { M: null };
        }
        void Refill()
        {
            int keep = Math.Max(list.SelectedIndex, 0);
            var rows = GuildRows();
            list.ItemsSource = rows;
            list.SelectedIndex = Math.Min(keep, rows.Count - 1);
            Show();
        }
        list.SelectionChanged += (_, _) => Show();
        GuildSet = EditorUi.Small("Set", () =>
        {
            if (list.SelectedItem is not GuildRow { M: GuildMembership m }) return;
            if (EditorUi.Int(level) is not int l || EditorUi.Long(exp) is not long x) { EditorUi.Say(Verdict, "Level and experience are whole numbers.", ToolPalette.Maroon); return; }
            m.Level = l;
            m.Experience = x;
            Refill();
        });
        GuildMakeActive = EditorUi.Small("Make active", () =>
        {
            if (list.SelectedItem is not GuildRow { M: GuildMembership m, IsActive: false }) return;
            Draft.Guilds.Remove(m);
            Draft.Guilds.Insert(0, m);
            Refill();
        });
        GuildLeave = EditorUi.Small("Leave", () =>
        {
            if (list.SelectedItem is not GuildRow { M: GuildMembership m, IsActive: false }) return;
            Draft.Guilds.Remove(m);
            Refill();
        });
        GuildJoin = EditorUi.Small("Join", () =>
        {
            if (list.SelectedItem is not GuildRow { M: null } r) return;
            Draft.Guilds.Add(new GuildMembership { Guild = r.Guild, Level = 1 });
            Refill();
        });
        Refill();
        var side = new StackPanel
        {
            Spacing = 8,
            Children =
            {
                EditorUi.Labelled("Level", level, 90), EditorUi.Labelled("Experience", exp, 90),
                EditorUi.Row(GuildSet, GuildMakeActive),
                EditorUi.Row(GuildJoin, GuildLeave),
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

    internal sealed record SlotRow(int Slot, InventorySlot? S, string Item, string Align, string Known, string Charges, string Note);

    /// <summary>The Pack's or the Bank's page: its list, and the boxes that show and change the chosen slot.</summary>
    internal sealed class SlotPage
    {
        public ListBox List { get; set; } = null!;
        public Picker<Item> Item { get; set; } = null!;
        public ComboBox Align { get; set; } = null!;
        public ComboBox Known { get; set; } = null!;
        public TextBox Charges { get; set; } = null!;
        public Button Set { get; set; } = null!;
        public Button Empty { get; set; } = null!;
    }

    internal SlotPage PackPage { get; } = new();
    internal SlotPage BankPage { get; } = new();

    /// <summary>The identification levels, fullest first.</summary>
    internal static readonly IdLevel[] KnownLevels = { IdLevel.All, IdLevel.Mostly, IdLevel.Partial, IdLevel.Barely };

    /// <summary>A level as the game says it (fn132C: "Completely Identified", "Mostly identified", ...), its first word.</summary>
    internal static string KnownName(IdLevel k) => Loot.IdLevelName(k).Split(' ')[0];

    private SlotRow RowOf(int i, InventorySlot? s, bool pack)
    {
        bool empty = s == null || s.ItemId == 0 && !(pack && i == 0);
        return new SlotRow(i, s, empty ? "" : _data.ItemName(s!.ItemId), empty ? "" : s!.Alignment.ToString(),
            empty || pack && i == 0 ? "" : KnownName(s!.Known),
            empty ? "" : s!.Charges.ToString(CultureInfo.InvariantCulture),
            empty ? "" : string.Join(", ", new[] { s!.Equipped ? "worn" : null, s.SlotCursed ? "cursed" : null, pack && i == 0 ? "hands" : null }.Where(x => x != null)));
    }

    private Control SlotsPage(bool pack)
    {
        var p = pack ? PackPage : BankPage;
        var (panel, list) = EditorUi.Table<SlotRow>(new GridLength[] { new(44), new(1, GridUnitType.Star), new(80), new(90), new(64), new(90) },
            new[] { "Slot", "Item", "Alignment", "Identified", "Charges", "" },
            r => new Control[]
            {
                ToolUi.Text((pack ? r.Slot : r.Slot + 1).ToString(CultureInfo.InvariantCulture), ToolPalette.Muted), ToolUi.Text(r.Item),
                ToolUi.Text(r.Align, ToolPalette.Muted), ToolUi.Text(r.Known, ToolPalette.Muted), ToolUi.Text(r.Charges, ToolPalette.Muted),
                ToolUi.Text(r.Note, r.Note.Contains("worn") ? ToolPalette.Warning : ToolPalette.Muted),
            });
        var items = _data.Items.Where(i => i.Id != Character.HandsItemId).OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase).ToList();
        var picker = new Picker<Item>(items, i => $"{i.Name}  ({i.Id})", "search by name", 270, vertical: true);
        var align = EditorUi.Combo(ItemAlignments.All, a => a.ToString(), 120);
        var known = EditorUi.Combo(KnownLevels, KnownName, 120);
        var charges = EditorUi.Box("", 70);
        p.List = list; p.Item = picker; p.Align = align; p.Known = known; p.Charges = charges;
        if (pack) { PackList = list; PackItem = picker; } else { BankList = list; BankItem = picker; }

        bool showing = false;
        // another item chosen for the slot: the first alignment MDATA3 gives it, its charges, completely identified, as a chest gives it
        picker.Changed += () =>
        {
            if (showing || picker.Chosen is not Item it) return;
            align.SelectedItem = ItemAlignments.All.FirstOrDefault(a => ToolGameData.AllowsAlignment(it, a));
            known.SelectedItem = IdLevel.All;
            charges.Text = Math.Clamp(it.Charges, 0, short.MaxValue).ToString(CultureInfo.InvariantCulture);
        };
        // a slot chosen: its item, alignment, identification and charges in the boxes; the hands stay as they are
        void Show()
        {
            var r = list.SelectedItem as SlotRow;
            bool held = r?.S is { ItemId: > 0 };
            bool fixedSlot = r == null || pack && r.Slot == 0;
            showing = true;
            if (held && _data.Item(r!.S!.ItemId) is Item it)
            {
                picker.Chosen = it;
                align.SelectedItem = r.S.Alignment;
                known.SelectedItem = r.S.Known;
                charges.Text = r.S.Charges.ToString(CultureInfo.InvariantCulture);
            }
            else
            {
                picker.Chosen = null;
                align.SelectedItem = null;
                known.SelectedItem = null;
                charges.Text = "";
            }
            showing = false;
            picker.IsEnabled = align.IsEnabled = known.IsEnabled = charges.IsEnabled = p.Set.IsEnabled = !fixedSlot;
            p.Empty.IsEnabled = !fixedSlot && held;
        }
        void Refill()
        {
            int keep = list.SelectedIndex;
            var rows = pack
                ? Draft.Pack.Select((s, i) => RowOf(i, s, true)).ToList()
                : Enumerable.Range(0, Character.BankSlots).Select(i => RowOf(i, i < Draft.Bank.Count ? Draft.Bank[i] : null, false)).ToList();
            list.ItemsSource = rows;
            list.SelectedIndex = keep >= 0 ? keep : pack ? 1 : 0;
            Show();
        }
        list.SelectionChanged += (_, _) => Show();
        p.Set = EditorUi.Small("Set", () =>
        {
            if (list.SelectedItem is not SlotRow r) return;
            if (picker.Chosen is not Item it || align.SelectedItem is not ItemAlignment a || known.SelectedItem is not IdLevel k)
            { EditorUi.Say(Verdict, "Pick an item, its alignment and how well it is identified first.", ToolPalette.Maroon); return; }
            if (EditorUi.Int(charges) is not int c) { EditorUi.Say(Verdict, "Charges is a whole number.", ToolPalette.Maroon); return; }
            // the same item keeps its slot's curse and stays worn if it was; another is put in as a chest leaves it (sub0F01)
            var slot = r.S is { ItemId: var id } old && id == it.Id
                ? new InventorySlot { ItemId = old.ItemId, SlotCursed = old.SlotCursed, Equipped = old.Equipped }
                : CharacterDraft.NewSlot(it, a);
            slot.Alignment = a;
            slot.Known = k;
            slot.Charges = (short)Math.Clamp(c, short.MinValue, short.MaxValue);
            if (pack) Draft.Pack[r.Slot] = slot;
            else
            {
                while (Draft.Bank.Count <= r.Slot) Draft.Bank.Add(new InventorySlot());
                Draft.Bank[r.Slot] = slot;
            }
            Refill();
        });
        p.Empty = EditorUi.Small("Empty", () =>
        {
            if (list.SelectedItem is not SlotRow { S: { ItemId: > 0 } } r || pack && r.Slot == 0) return;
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
                EditorUi.Labelled("Identified", known, 80),
                EditorUi.Labelled("Charges", charges, 80),
                EditorUi.Row(p.Set, p.Empty),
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
            },
        };
    }

    private Control AilmentsPage()
    {
        PoisonedBox = new CheckBox { Content = "Poisoned", IsChecked = Draft.Poisoned, Foreground = ToolPalette.Text, Width = 130 };
        PoisonLevelBox = EditorUi.Box(Draft.PoisonLevel.ToString(CultureInfo.InvariantCulture), 70);
        DiseasedBox = new CheckBox { Content = "Diseased", IsChecked = Draft.Diseased, Foreground = ToolPalette.Text, Width = 130 };
        DiseaseLevelBox = EditorUi.Box(Draft.DiseaseLevel.ToString(CultureInfo.InvariantCulture), 70);
        ParalysisLevelBox = EditorUi.Box(Draft.ParalysisLevel.ToString(CultureInfo.InvariantCulture), 70);
        LifeBox = EditorUi.Combo(Enum.GetValues<Life>(), l => l.ToString(), 120);
        LifeBox.SelectedItem = Draft.Life;
        var stateLabel = ToolUi.Text("State");
        stateLabel.Width = 130;
        var paralysis = ToolUi.Text("Paralysis");
        paralysis.Width = 130;
        return new StackPanel
        {
            Spacing = 10,
            Children =
            {
                EditorUi.Row(PoisonedBox, ToolUi.Text("level"), PoisonLevelBox),
                EditorUi.Row(DiseasedBox, ToolUi.Text("level"), DiseaseLevelBox),
                EditorUi.Row(paralysis, ToolUi.Text("level"), ParalysisLevelBox, ToolUi.Text("0 is none", ToolPalette.Muted)),
                EditorUi.Row(stateLabel, LifeBox),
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
        var save = ToolUi.Button("Save raw JSON", async () => await SaveRawConfirmed());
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
        if (RaceBox.SelectedItem is string race) Draft.Race = race;
        if (AlignmentBox.SelectedItem is Alignment alignment) Draft.Alignment = alignment;
        for (int i = 0; i < 6; i++)
        {
            if (EditorUi.Int(StatBoxes[i]) is not int v) { Tabs.SelectedIndex = 0; EditorUi.Say(Verdict, $"{RaceData.StatNamesLong[i]} is a whole number.", ToolPalette.Maroon); return false; }
            Draft.Stats[i] = v;
        }
        if (EditorUi.Money(GoldBox) is not decimal g || EditorUi.Money(BankGoldBox) is not decimal b
            || g != _goldAtOpen.OnHand && g != decimal.Truncate(g) || b != _goldAtOpen.InBank && b != decimal.Truncate(b))
        { Tabs.SelectedIndex = 0; EditorUi.Say(Verdict, "Gold is a whole number.", ToolPalette.Maroon); return false; }
        Draft.GoldOnHand = g;
        Draft.GoldInBank = b;
        if (LevelBox.SelectedIndex < 0 || EditorUi.Int(XBox) is not int x || EditorUi.Int(YBox) is not int y || FacingBox.SelectedIndex < 0)
        { Tabs.SelectedIndex = 4; EditorUi.Say(Verdict, "The location is a level, two whole numbers and a facing.", ToolPalette.Maroon); return false; }
        Draft.DungeonLevel = LevelBox.SelectedIndex;
        Draft.X = x;
        Draft.Y = y;
        Draft.Facing = FacingBox.SelectedIndex + 1;
        if (EditorUi.Int(PoisonLevelBox) is not int pl || EditorUi.Int(DiseaseLevelBox) is not int dl || EditorUi.Int(ParalysisLevelBox) is not int pa)
        { Tabs.SelectedIndex = 5; EditorUi.Say(Verdict, "A poison, disease or paralysis level is a whole number.", ToolPalette.Maroon); return false; }
        Draft.Poisoned = PoisonedBox.IsChecked == true;
        Draft.PoisonLevel = pl;
        Draft.Diseased = DiseasedBox.IsChecked == true;
        Draft.DiseaseLevel = dl;
        Draft.ParalysisLevel = pa;
        if (LifeBox.SelectedItem is Life life) Draft.Life = life;
        return true;
    }

    /// <summary>The confirmation box's words: who the changes go to, then one change a line.</summary>
    internal string ConfirmText(IEnumerable<string> changes) =>
        $"These changes will be applied to {Draft.Name} ({Draft.Id}):\n" + string.Join("\n", changes.Select(c => "- " + c));

    /// <summary>Save: every change listed for a yes first, then written; the window closes when they are.</summary>
    internal async Task Save()
    {
        if (Pending() is not List<string> changes) return;
        if (await ToolUi.Ask(this, "Save changes", ConfirmText(changes), "Save", "Cancel")) Apply();
    }

    /// <summary>
    /// The changes Save would make, one a line, the rename first; null, with why on the foot line, when
    /// a box does not read, the name is refused, an edit is refused, or nothing changed.
    /// </summary>
    internal List<string>? Pending()
    {
        if (!ReadBoxes()) return null;
        var name = _world.CheckName(Draft.Id, NameBox.Text ?? "");
        if (!name.Unchanged && !name.Ok) { Tabs.SelectedIndex = 0; EditorUi.Say(Verdict, name.Box.Text, ToolPalette.Maroon); return null; }
        var changes = _world.CharacterChanges(Draft, out var refusal);
        if (changes == null && !(refusal?.Title == "Nothing to save" && !name.Unchanged))
        {
            EditorUi.Say(Verdict, refusal?.Text ?? "", refusal?.Title == "Nothing to save" ? ToolPalette.Muted : ToolPalette.Maroon);
            return null;
        }
        changes ??= new List<string>();
        if (!name.Unchanged) changes.Insert(0, $"Name: {Draft.Name} → {name.Clean}");
        return changes;
    }

    /// <summary>
    /// The changes written: the fields as one record, then the rename as its own (which also renames the
    /// character's exact matches in the Hall of Records and the Library, and its guildmasterships). The
    /// window closes with the last result when all are written, and stays with the refusal when not.
    /// </summary>
    internal EditResult? Apply()
    {
        bool renaming = !_world.CheckName(Draft.Id, NameBox.Text ?? "").Unchanged;
        EditResult? r = null;
        if (_world.CharacterChanges(Draft, out _) != null) r = _world.SaveCharacter(Draft);
        if (r is not { Ok: false } && renaming) r = _world.Rename(Draft.Id, NameBox.Text ?? "", rewriteReferences: true);
        if (r is { Ok: true }) Close(r);
        else if (r != null) EditorUi.Say(Verdict, r.Text, ToolPalette.Maroon);
        return r;
    }

    /// <summary>Save without the confirmation box (<see cref="Pending"/>, then <see cref="Apply"/>), as the checks drive it.</summary>
    internal EditResult? Commit() => Pending() == null ? null : Apply();

    /// <summary>The raw JSON's Save: its changed fields listed for a yes first, then saved alone.</summary>
    internal async Task SaveRawConfirmed()
    {
        var changes = _world.RawChanges(Draft.Id, RawBox.Text ?? "", out var refusal);
        if (changes == null) { EditorUi.Say(Verdict, refusal?.Text ?? "", refusal?.Title == "Nothing to save" ? ToolPalette.Muted : ToolPalette.Maroon); return; }
        if (await ToolUi.Ask(this, "Save changes", ConfirmText(changes), "Save", "Cancel")) CommitRaw();
    }

    /// <summary>The raw JSON saved alone, without the confirmation box.</summary>
    internal EditResult CommitRaw()
    {
        var r = _world.SaveRaw(Draft.Id, RawBox.Text ?? "");
        if (r.Ok) Close(r);
        else EditorUi.Say(Verdict, r.Text, r.Title == "Nothing to save" ? ToolPalette.Muted : ToolPalette.Maroon);
        return r;
    }
}
