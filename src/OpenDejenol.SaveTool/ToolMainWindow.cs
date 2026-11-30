using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Mordor.Core.Storage.Tool;

namespace OpenDejenol.SaveTool;

/// <summary>
/// A page of the main window beside Characters, for the editor's later parts (docs/design/SAVES-0.2.md
/// 10.2): Game data (step 12, GameDataPages); Parties, World, Mods and Backups (step 13, EditorPages). A page is made for
/// the world open, or not shown (null) for one it has nothing for.
/// </summary>
public static class ToolPages
{
    public static List<Func<ToolWorld, TabItem?>> Extra { get; } = new();
}

/// <summary>
/// The game editor's window (docs/GAME_EDITOR.md): the world open and what it is, a banner when it is
/// read-only and why, and its characters - id, name, version, status, records, last saved - with
/// Upgrade, Delete and History, and a double-click to edit; Convert and Import for the whole world; and what
/// the check finds in it, above the list, whenever it is read.
/// </summary>
public sealed class ToolMainWindow : Window
{
    private static readonly GridLength[] Columns =
    {
        new(120), new(1, GridUnitType.Star), new(60), new(100), new(70), new(160),
    };

    internal string By => "Game Editor " + ToolInfo.Version;

    public ToolWorld? World { get; private set; }

    internal TextBlock FirstHeading { get; }
    internal TextBlock WorldText { get; }
    internal TextBlock KindText { get; }
    internal Border Banner { get; }
    internal TextBlock BannerText { get; }
    internal ListBox CharacterList { get; }
    internal TextBlock DetailText { get; }
    internal TextBlock StatusText { get; }
    internal TabControl Pages { get; }
    internal Button UpgradeButton { get; }
    internal Button HistoryButton { get; }
    internal Button ShowFileButton { get; }
    /// <summary>What the check found when the world was read (<see cref="ToolWorld.Check"/>), above the list; hidden when it found nothing.</summary>
    internal Border Problems { get; }
    internal TextBlock ProblemsHeading { get; }
    internal StackPanel ProblemsList { get; }
    /// <summary>The check's report on the world as it was last read; null with no world.</summary>
    internal CheckReport? Report { get; private set; }
    internal Button ConvertButton { get; }
    internal Button ImportButton { get; }
    internal Button GameDataButton { get; }
    internal TextBlock GameDataText { get; }
    /// <summary>Whether a double-click on the character chosen opens the editor.</summary>
    internal bool CanEdit { get; private set; }
    internal Button DeleteButton { get; }

    /// <summary>The game's tables the editor reads (the game folder chosen in the tool), or null when none could be read.</summary>
    internal ToolGameData? GameData { get; private set; }
    private string? _gameDataError;

    /// <summary>Where the game folder is looked for when none is chosen: the one chosen before, else the one the game would find. A test puts its own.</summary>
    internal static Func<string?> DefaultGameDir { get; set; } = () =>
    {
        try { return ToolGameData.Remembered() ?? Mordor.Core.GameFolder.Resolve().Found?.Dir; }
        catch { return null; }
    };

    /// <summary>A row of the list: a file of characters/, or a 0.1 character as the conversion would meet it.</summary>
    internal sealed record Row(string Id, string Name, string Version, string Status, string Records, string Saved, IBrush Ink, ToolCharacter? Character, string Details);

    public ToolMainWindow()
    {
        Title = "OpenDejenol Game Editor";
        Width = 940;
        Height = 600;
        MinWidth = 640;
        MinHeight = 400;
        ToolApp.Dress(this);
        EditorPages.Register();

        WorldText = ToolUi.Text("", ToolPalette.Navy, bold: true, size: 14);
        KindText = ToolUi.Text("", ToolPalette.Muted);
        var open = ToolUi.Button("Open folder...", async () => await PickFolder());

        ConvertButton = ToolUi.Button("Convert...", async () => await RunConvert());
        ImportButton = ToolUi.Button("Import...", async () => await RunImport());
        GameDataButton = ToolUi.Button("Game folder...", async () => await PickGameData());
        GameDataText = ToolUi.Text("", ToolPalette.Muted);
        var head = new DockPanel { LastChildFill = true };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Children = { open, ConvertButton, ImportButton, GameDataButton } };
        DockPanel.SetDock(buttons, Dock.Right);
        head.Children.Add(buttons);
        head.Children.Add(new StackPanel { Spacing = 2, Children = { WorldText, KindText, GameDataText } });
        var header = new Border { Background = ToolPalette.Banner, Padding = new Thickness(12, 8), Child = head };

        BannerText = ToolUi.Text("", ToolPalette.Warning, bold: true, wrap: true);
        Banner = new Border { Padding = new Thickness(12, 6), Background = ToolPalette.Well, BorderBrush = ToolPalette.Warning, BorderThickness = new Thickness(0, 0, 0, 1), Child = BannerText, IsVisible = false };
        // the check, run whenever the world is read: shown only when it finds something, as the read-only banner is
        ProblemsHeading = ToolUi.Text("", ToolPalette.Warning, bold: true, wrap: true);
        ProblemsList = new StackPanel { Spacing = 2 };
        Problems = new Border
        {
            Padding = new Thickness(12, 6),
            Background = ToolPalette.Well,
            BorderBrush = ToolPalette.Warning,
            BorderThickness = new Thickness(0, 0, 0, 1),
            IsVisible = false,
            Child = new StackPanel { Spacing = 4, Children = { ProblemsHeading, new ScrollViewer { MaxHeight = 120, Content = ProblemsList } } },
        };

        CharacterList = new ListBox
        {
            Background = ToolPalette.List,
            Foreground = ToolPalette.Text,
            ItemTemplate = new FuncDataTemplate<Row>((r, _) => r == null ? new TextBlock() : ToolUi.Row(Columns,
                Mono(ToolUi.Text(r.Id, ToolPalette.Muted)), ToolUi.Text(r.Name),
                ToolUi.Text(r.Version, r.Version == ToolCharacter.V01Version ? ToolPalette.Maroon : ToolPalette.Muted, bold: r.Version == ToolCharacter.V01Version),
                ToolUi.Text(r.Status, r.Ink, bold: r.Ink != ToolPalette.Text),
                ToolUi.Text(r.Records, ToolPalette.Muted), ToolUi.Text(r.Saved, ToolPalette.Muted))),
        };
        CharacterList.SelectionChanged += (_, _) => ShowSelected();
        CharacterList.DoubleTapped += async (_, _) => { if (CanEdit) await EditSelected(); };
        FirstHeading = ToolUi.Text("Id", ToolPalette.Caption, bold: true);
        var heading = ToolUi.Row(Columns,
            FirstHeading, ToolUi.Text("Name", ToolPalette.Caption, bold: true), ToolUi.Text("Version", ToolPalette.Caption, bold: true),
            ToolUi.Text("Status", ToolPalette.Caption, bold: true), ToolUi.Text("Records", ToolPalette.Caption, bold: true),
            ToolUi.Text("Last saved (UTC)", ToolPalette.Caption, bold: true));
        // over the rows: the list's border and its items' padding
        heading.Margin = new Thickness(13, 0, 13, 4);

        UpgradeButton = ToolUi.Button("Upgrade...", async () => await UpgradeSelected());
        HistoryButton = ToolUi.Button("History...", () => HistorySelected());
        ShowFileButton = ToolUi.Button("Show file", () => ShowSelectedFile());
        DeleteButton = ToolUi.Button("Delete...", async () => await DeleteSelected());
        DetailText = ToolUi.Text("", ToolPalette.Text, wrap: true);
        var side = new StackPanel
        {
            Width = 260,
            Margin = new Thickness(10, 0, 0, 0),
            Spacing = 8,
            Children =
            {
                new StackPanel { Orientation = Orientation.Horizontal, Children = { UpgradeButton, DeleteButton } },
                new StackPanel { Orientation = Orientation.Horizontal, Children = { HistoryButton, ShowFileButton } },
                new Border { BorderBrush = ToolPalette.Shadow, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 8, 0, 0), Child = DetailText },
            },
        };
        var left = new DockPanel();
        DockPanel.SetDock(heading, Dock.Top);
        left.Children.Add(heading);
        left.Children.Add(new Border { BorderBrush = ToolPalette.Shadow, BorderThickness = new Thickness(1), Child = CharacterList });
        var listPanel = new DockPanel();
        DockPanel.SetDock(side, Dock.Right);
        side.Margin = new Thickness(10, 22, 0, 0);
        listPanel.Children.Add(side);
        listPanel.Children.Add(left);

        Pages = new TabControl { Margin = new Thickness(8, 4, 8, 0) };
        // leaving the Game data page with edits not saved asks first (the one check, MayLeaveGameData)
        Pages.SelectionChanged += async (_, e) =>
        {
            if (_switching || e.RemovedItems.OfType<TabItem>().FirstOrDefault() is not TabItem from || from.Content is not GameDataPage { Unsaved: true } || !Pages.Items.Contains(from)) return;
            object? to = Pages.SelectedItem;
            Switch(from);
            if (await MayLeaveGameData()) Switch(to);
        };
        Closing += (_, e) =>
        {
            if (_mayClose || GameDataPageShown?.Unsaved != true) return;
            e.Cancel = true;
            _ = CloseAfterAsking();
        };
        Pages.Items.Add(new TabItem { Header = "Characters", Content = new Border { Padding = new Thickness(4, 8, 4, 4), Child = listPanel } });

        StatusText = ToolUi.Text("", ToolPalette.Muted);
        var status = new Border { Padding = new Thickness(12, 4), BorderBrush = ToolPalette.Shadow, BorderThickness = new Thickness(0, 1, 0, 0), Child = StatusText };

        var root = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(Banner, Dock.Top);
        DockPanel.SetDock(Problems, Dock.Top);
        DockPanel.SetDock(status, Dock.Bottom);
        root.Children.Add(header);
        root.Children.Add(Banner);
        root.Children.Add(Problems);
        root.Children.Add(status);
        root.Children.Add(Pages);
        Content = root;
        Closed += (_, _) => World?.Dispose();
        ShowSelected();
    }

    // ------------------------------------------------------------------ the world

    /// <summary>Nothing open yet: says how to open one.</summary>
    public void ShowNoWorld()
    {
        ToolPalette.Apply("Dark");
        WorldText.Text = "No world open";
        KindText.Text = "Open a saves folder to see its characters.";
        Fill();
    }

    /// <summary>A folder opened (the one open before is let go of, its lock with it). Says why when it cannot be: a zip is not opened here.</summary>
    public void OpenWorld(string path, ToolOptions? options = null)
    {
        World?.Dispose();
        World = null;
        if (ToolUi.ZipRefused(path) is string zip)
        {
            WorldText.Text = path;
            KindText.Text = zip;
            Fill();
            return;
        }
        try
        {
            World = ToolWorld.Open(path, options ?? new ToolOptions { By = By, FindGameDir = GameDirForV01 });
        }
        catch (Exception e)
        {
            WorldText.Text = path;
            KindText.Text = $"It could not be opened: {e.Message}";
            Fill();
            return;
        }
        ToolPalette.Apply(World.Theme);
        UseGameData((options?.GameDir) ?? GameData?.Folder ?? DefaultGameDir());
        Fill();
    }

    /// <summary>
    /// The game's tables read for the editor from <paramref name="gameDir"/>, and given to the world open. Says why on the header when they
    /// cannot be read; the editor then refuses what needs them.
    /// </summary>
    internal void UseGameData(string? gameDir)
    {
        _gameDataError = null;
        if (gameDir == null) { GameData = null; _gameDataError = "no game folder chosen"; }
        else if (GameData == null || GameData.Folder != gameDir)
        {
            try { GameData = ToolGameData.Load(gameDir); }
            catch (Exception e) { GameData = null; _gameDataError = e.Message; }
        }
        if (World != null) World.GameData = GameData;
    }

    private async Task PickGameData()
    {
        var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "The Mordor folder", AllowMultiple = false });
        if (picked.Count == 0 || picked[0].TryGetLocalPath() is not string path || !await MayLeaveGameData()) return;
        GameData = null;
        UseGameData(path);
        if (GameData != null) ToolGameData.Remember(path);
        Fill();
    }

    private static string? GameDirForV01()
    {
        try { return Mordor.Core.GameFolder.Resolve().Found?.Dir; }
        catch { return null; }
    }

    /// <summary>The window filled from the world as it is now.</summary>
    internal void Fill()
    {
        var w = World;
        Banner.IsVisible = w?.ReadOnly == true;
        BannerText.Text = w?.ReadOnly == true ? "Read-only. " + w.ReadOnlyReason : "";
        if (w != null)
        {
            WorldText.Text = w.Source;
            KindText.Text = w.Kind switch
            {
                WorldKind.V02 => $"A 0.2 world, last written by {(w.WrittenBy == "" ? "an unknown version" : "OpenDejenol " + w.WrittenBy)}",
                WorldKind.V01 => "0.1 saves: read only here. Convert them to 0.2 to play them in this version.",
                WorldKind.TooNew => $"Saves of a newer OpenDejenol ({w.WrittenBy})",
                WorldKind.Original => "The original Mordor's saves (its DATA folder): read only here. Convert them to 0.2 (or 0.1) with the game folder chosen.",
                _ => "No world in this folder",
            };
        }
        var rows = new List<Row>();
        FirstHeading.Text = w?.Kind == WorldKind.V01 ? "0.1 file" : "Id";
        StatusText.Text = "";
        if (w?.Kind == WorldKind.V01)
        {
            if (w.V01 != null)
            {
                var plan = V01Preflight.Build(w.V01, null);
                foreach (var c in plan.Characters)
                    rows.Add(new Row(c.FileName, c.Name, ToolCharacter.V01Version, ToolCharacter.Words(c.Status), "", "", InkOf(c.Status), null,
                        c.Status == ToolCharacterStatus.Ok ? "" : string.Join("\n", c.Reasons)));
                int renames = plan.NeedingRename.Count();
                StatusText.Text = $"{plan.Characters.Count} character files in these 0.1 saves"
                                  + (renames > 0 ? $"; {renames} need a new name for the converted copy" : "");
            }
            else StatusText.Text = "The 0.1 characters could not be read: " + w.V01Error;
        }
        else if (w != null)
            foreach (var c in w.Characters)
                rows.Add(new Row(c.Id, c.Name, c.Version, c.StatusText, c.Log != null ? c.Records.ToString(CultureInfo.InvariantCulture) : "",
                    c.LastSaved?.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) ?? "", InkOf(c.Status), c,
                    c.Status == ToolCharacterStatus.Ok ? "" : string.Join("\n", c.Reasons)));
        string? keep = (CharacterList.SelectedItem as Row)?.Id;
        CharacterList.ItemsSource = rows;
        CharacterList.SelectedItem = rows.FirstOrDefault(r => r.Id == keep) ?? rows.FirstOrDefault();
        if (w != null && w.Kind != WorldKind.V01)
        {
            int bad = w.Characters.Count(c => c.Status != ToolCharacterStatus.Ok);
            StatusText.Text = $"{w.Characters.Count} character{(w.Characters.Count == 1 ? "" : "s")}"
                              + (bad > 0 ? $", {bad} to put right before the game will start" : ", all OK");
        }
        GameDataText.Text = GameData != null
            ? $"Game folder: {GameData.Folder}"
            : $"Game folder: none ({_gameDataError ?? "no game folder chosen"}). Choose the Mordor folder to edit characters and the world.";
        GameDataText.Foreground = GameData != null ? ToolPalette.Muted : ToolPalette.Warning;
        ShowProblems(w);
        ConvertButton.IsEnabled = w != null && w.Kind is WorldKind.V01 or WorldKind.V02;
        ImportButton.IsEnabled = w != null && w.ImportRefusal() == null && GameData != null;

        // the later pages, made afresh for this world; the one shown stays shown, and a Game data page
        // holding edits not saved is kept as it is (the same world read again after an edit elsewhere)
        string? shown = (Pages.SelectedItem as TabItem)?.Header as string;
        var keepPage = Pages.Items.OfType<TabItem>().FirstOrDefault(t => t.Content is GameDataPage { Unsaved: true } g && g.World == w);
        _switching = true;
        try
        {
            while (Pages.Items.Count > 1) Pages.Items.RemoveAt(1);
            if (w != null)
                foreach (var make in ToolPages.Extra)
                    if (make(w) is TabItem page) Pages.Items.Add(keepPage != null && page.Content is GameDataPage ? keepPage : page);
            Pages.SelectedItem = Pages.Items.OfType<TabItem>().FirstOrDefault(t => t.Header as string == shown) ?? Pages.Items[0];
        }
        finally { _switching = false; }
        ShowSelected();
    }

    private static readonly GridLength[] ProblemColumns = { new(90), new(1, GridUnitType.Star) };

    /// <summary>
    /// The check (<see cref="ToolWorld.Check"/>, as <c>odj-save check</c>) on the world as it was read, its
    /// findings above the list: the problems first, then the notes, one a line. Nothing is shown when it
    /// finds nothing, or when there is no world. It works on the snapshot the list was read from, in memory: no
    /// file is read again, but the logs are replayed a second time and the world files decoded.
    /// </summary>
    private void ShowProblems(ToolWorld? w)
    {
        Report = w == null || w.Kind == WorldKind.Empty ? null : w.Check();
        ProblemsList.Children.Clear();
        var r = Report;
        if (r == null || r.Unreadable == null && r.Findings.Count == 0)
        {
            Problems.IsVisible = false;
            ProblemsHeading.Text = "";
            return;
        }
        int notes = r.Findings.Count - r.Problems;
        ProblemsHeading.Text = r.Unreadable != null ? "The check could not read it: " + r.Unreadable
            : r.HasProblems ? $"{r.Problems} problem{(r.Problems == 1 ? "" : "s")} found in this world" + (notes > 0 ? $", and {notes} note{(notes == 1 ? "" : "s")}" : "")
            : $"{notes} note{(notes == 1 ? "" : "s")} on this world";
        foreach (var f in r.Findings.OrderBy(f => f.Level == FindingLevel.Problem ? 0 : 1))
            ProblemsList.Children.Add(ToolUi.Row(ProblemColumns,
                ToolUi.Text(f.Area, ToolPalette.Muted),
                ToolUi.Text($"{f.Subject}: {f.Text}", f.Level == FindingLevel.Problem ? ToolPalette.Text : ToolPalette.Muted, wrap: true)));
        Problems.IsVisible = true;
    }

    private static TextBlock Mono(TextBlock t)
    {
        t.FontFamily = ToolUi.Mono;
        return t;
    }

    private static IBrush InkOf(ToolCharacterStatus s) => s == ToolCharacterStatus.Ok ? ToolPalette.Text : ToolPalette.Maroon;

    internal ToolCharacter? Selected => (CharacterList.SelectedItem as Row)?.Character;

    private void ShowSelected()
    {
        var row = CharacterList.SelectedItem as Row;
        var c = row?.Character;
        bool canWrite = World is { ReadOnly: false };
        DetailText.Text = row == null || row.Details == "" ? "" : $"{row.Name}{(row.Name.Length > 0 ? "\n" : "")}{row.Details}";
        UpgradeButton.IsEnabled = canWrite && c?.Status == ToolCharacterStatus.V01;
        HistoryButton.IsEnabled = c?.Log != null;
        ShowFileButton.IsEnabled = c != null && World is { IsFolder: true };
        CanEdit = canWrite && c is { Status: ToolCharacterStatus.Ok or ToolCharacterStatus.NameClash } && GameData != null;
        DeleteButton.IsEnabled = canWrite && c != null && GameData != null;
    }

    // ------------------------------------------------------------------ actions

    // ------------------------------------------------------------------ game data edits not saved

    private bool _switching, _mayClose;

    /// <summary>The Game data page among the pages, if there is one.</summary>
    internal GameDataPage? GameDataPageShown => Pages.Items.OfType<TabItem>().Select(t => t.Content).OfType<GameDataPage>().FirstOrDefault();

    /// <summary>The box before game data edits not saved would be lost.</summary>
    internal const string UnsavedGameDataText = "The game data edits have not been saved. Save them, or discard them?";

    /// <summary>
    /// The one check before game data edits not saved would be lost - leaving the Game data page, opening
    /// another folder or game folder, closing the tool: Save (and go on if it saved), Discard (the files
    /// read again, and go on), or Cancel. True to go on; at once when there is nothing to lose.
    /// </summary>
    internal async Task<bool> MayLeaveGameData()
    {
        if (GameDataPageShown is not { Unsaved: true, Shown: GameDataEditor ed }) return true;
        switch (await ToolUi.Choose(this, "Game data not saved", UnsavedGameDataText, "Save", "Discard", "Cancel"))
        {
            case 0:
                if (ed.Save() is string why) { await ToolUi.Tell(this, "Not saved", why); return false; }
                return true;
            case 1:
                ed.Discard();
                return true;
            default:
                return false;
        }
    }

    private void Switch(object? to)
    {
        _switching = true;
        try { Pages.SelectedItem = to; }
        finally { _switching = false; }
    }

    private async Task CloseAfterAsking()
    {
        if (!await MayLeaveGameData()) return;
        _mayClose = true;
        Close();
    }

    private async Task PickFolder()
    {
        var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Open a saves folder", AllowMultiple = false });
        if (picked.Count > 0 && picked[0].TryGetLocalPath() is string path && await MayLeaveGameData()) OpenWorld(path);
    }



    /// <summary>The upgrade box for the 0.1 character chosen; the list read again, the new log chosen, after an upgrade.</summary>
    internal async Task UpgradeSelected()
    {
        if (World is not ToolWorld w || Selected is not ToolCharacter c) return;
        var result = await new UpgradeDialog(w, c).ShowDialog<EditResult?>(this);
        if (result is { Ok: true })
        {
            Fill();
            CharacterList.SelectedItem = CharacterList.ItemsSource?.Cast<Row>().FirstOrDefault(x => x.Id == result.NewId);
            StatusText.Text = $"Upgraded as {result.NewId}";
        }
    }

    /// <summary>The chosen character's file shown in the system's file manager (<see cref="FileReveal"/>), as History's Show file does; why not on the status line.</summary>
    internal string? SelectedFile => World is { IsFolder: true } w && Selected is ToolCharacter c ? Path.GetFullPath(Path.Combine(w.Source, c.File)) : null;

    private void ShowSelectedFile()
    {
        if (SelectedFile is string path && FileReveal.Show(path) is string why) StatusText.Text = why;
    }

    internal HistoryWindow? HistorySelected()
    {
        if (World is not ToolWorld w || Selected is not ToolCharacter c || w.History(c.Id) is not CharacterHistory h) return null;
        var win = new HistoryWindow(w, c, h, By);
        win.Restored = () => { Fill(); StatusText.Text = $"{c.Name} restored to an earlier record."; };
        win.Show(this);
        return win;
    }

    /// <summary>The editor on the character chosen; the list read again after a save.</summary>
    internal async Task EditSelected()
    {
        if (OpenEditor() is CharacterEditWindow e) await ShowEditor(e);
    }

    internal CharacterEditWindow? OpenEditor()
    {
        if (World is not ToolWorld w || Selected is not ToolCharacter c || GameData is not ToolGameData data) return null;
        var draft = w.Draft(c.Id, out string? why);
        if (draft == null) { StatusText.Text = why ?? ""; return null; }
        return new CharacterEditWindow(w, draft, data);
    }

    private async Task ShowEditor(CharacterEditWindow e)
    {
        var r = await e.ShowDialog<EditResult?>(this);
        if (r is { Ok: true })
        {
            Fill();
            StatusText.Text = $"Saved: record {r.Seq} written" + (r.Rewritten is { Total: > 0 } rw ? $", and {rw}" : "");
        }
    }

    internal async Task DeleteSelected()
    {
        if (World is not ToolWorld w || Selected is not ToolCharacter c) return;
        string who = c.Name.Length > 0 ? c.Name : c.Id;
        string what = c.Status is ToolCharacterStatus.Ok or ToolCharacterStatus.NameClash
            ? $"Delete {who} ({c.Id})?\n\nThe guilds {who} is master of get their seeded masters back, the roster keeps a blank, and a party {who} leads is forgotten, as the game's Delete does."
            : $"Delete {who} ({Path.GetFileName(c.File)})?";
        if (!await ToolUi.Ask(this, "Delete Character", what, "Delete", "Cancel")) return;
        var r = w.Delete(c.Id);
        Fill();
        if (!r.Ok) await ToolUi.Tell(this, r.Title, r.Text);
        else StatusText.Text = $"{who} deleted.";
    }

    /// <summary>
    /// Import: the original game's DATA folder chosen, then brought whole into the folder open, when it
    /// has no world yet (<see cref="ToolWorld.ImportRefusal"/>), in the convert box (names the world
    /// cannot hold asked for there); the folder opened again after.
    /// </summary>
    internal async Task RunImport()
    {
        if (World is not ToolWorld w) return;
        var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "The original Mordor's DATA folder (only read)", AllowMultiple = false });
        if (picked.Count == 0 || picked[0].TryGetLocalPath() is not string data) return;
        if (Mordor.Core.Import.OriginalSaves.FindDataDir(data) == null) { await ToolUi.Tell(this, "Import", $"There are no original saves (MDATA4.MDR) in {data}."); return; }
        var dialog = new ConvertDialog(w, By, importFrom: data);
        await dialog.ShowDialog(this);
        if (dialog.Imported) OpenWorld(w.Source, w.Options);
    }


    internal async Task RunConvert()
    {
        if (World is not ToolWorld w) return;
        await new ConvertDialog(w, By).ShowDialog(this);
    }
}

/// <summary>The tool's version: the game's (OpenDejenol.SaveTool.Shared.props).</summary>
public static class ToolInfo
{
    public static string Version =>
        typeof(ToolInfo).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion.Split('+')[0] ?? "";
}
