using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Mordor.Core;
using Mordor.Core.GameData;
using Mordor.Core.Storage.Tool;

namespace OpenDejenol.SaveTool;

/// <summary>The Game data page put among the main window's pages (<see cref="ToolPages.Extra"/>).</summary>
public static class GameDataPages
{
    private static bool _registered;

    /// <summary>Adds the page once, however often it is called (the application's start calls it).</summary>
    public static void Register()
    {
        if (_registered) return;
        _registered = true;
        ToolPages.Extra.Add(w => GameDataPage.For(w) is GameDataPage p ? new TabItem { Header = "Game data", Content = p } : null);
    }
}

/// <summary>
/// The Game data page (docs/SAVE_TOOL.md, "Game data"; docs/design/SAVES-0.2.md 10.2): the game
/// folder's own files and the copies of the game data in the world's saves folder
/// (<c>S/gamedata/&lt;name&gt;/</c>, <see cref="GameDataCopy"/>), which the player makes by copying files;
/// which of them the game plays on; choose the one the game plays on, and open a table of one in the
/// editor (<see cref="GameDataEditor"/>), which edits it in place (the owner's calls, 2026-11-29). The
/// tool neither makes nor deletes a copy. What cannot be written is shown with a "Read-only" banner and
/// why: every copy of a zip; the copies and the game folder of a world another program has open, or
/// opened read-only; a game folder that cannot be written.
/// </summary>
public sealed class GameDataPage : Border
{
    private static readonly GridLength[] Columns = { new(90), new(1, GridUnitType.Star) };

    /// <summary>A line of the list: a copy, or (Copy null) the game folder's own files.</summary>
    internal sealed record CopyRow(string Name, bool Played, GameDataCopyInfo? Copy, string Details);

    private readonly ToolWorld _world;

    /// <summary>The game folder the tool was given or found (ToolOptions), or null.</summary>
    internal string? GameDir { get; }
    /// <summary>The game folder has every file a copy can hold, so its own files can be shown.</summary>
    internal bool GameDirUsable { get; }
    internal string SavesDir => _world.Source;
    internal bool CanWrite => !_world.ReadOnly;
    /// <summary>The world is a zip: its copies are read from it, and only shown.</summary>
    internal bool IsZip => !_world.IsFolder;

    /// <summary>Why the world's copies cannot be written, "Read-only: ..."; null when they can.</summary>
    internal string? CopiesReadOnlyWhy => IsZip ? ZipText
        : _world.HeldByOther ? HeldText
        : _world.ReadOnly ? "Read-only: " + _world.ReadOnlyReason
        : null;

    /// <summary>Why the game folder's own files cannot be written, "Read-only: ..."; null when they can. Found by trying, each time the page is filled.</summary>
    internal string? GameFolderReadOnlyWhy { get; private set; }

    internal const string ZipText = "Read-only: this world is a zip file. Extract it to a folder to edit its game data.";
    internal const string HeldText = "Read-only: OpenDejenol (or another Save Tool) has this world open; close it first.";

    internal TextBlock BannerText { get; }
    internal Border Banner { get; }

    internal ListBox CopyList { get; }
    internal TextBlock GameDirText { get; }
    internal TextBlock WhereText { get; }
    internal TextBlock DetailText { get; }
    internal TextBlock StatusText { get; }
    internal Button ChooseButton { get; }
    internal TextBlock OpenCaption { get; }
    internal IReadOnlyDictionary<GameDataKind, Button> OpenButtons { get; }

    /// <summary>The page for a 0.2 world, in a folder or a zip; null for anything else (0.1 saves, no world).</summary>
    public static GameDataPage? For(ToolWorld w) => w.Kind == WorldKind.V02 ? new GameDataPage(w) : null;

    private GameDataPage(ToolWorld world)
    {
        _world = world;
        try { GameDir = world.Options.GameDir ?? world.Options.FindGameDir?.Invoke(); }
        catch { GameDir = null; }
        GameDirUsable = GameDir != null && GameDataCopy.Files.All(f => File.Exists(GameFiles.RealDataFile(GameDir, f)));
        Padding = new Thickness(4, 8, 4, 4);

        GameDirText = ToolUi.Text("", ToolPalette.Muted, wrap: true);
        GameDirText.Margin = new Thickness(0, 0, 0, 8);
        GameDirText.Text = GameDirUsable
            ? $"The game folder: {GameDir}."
            : GameDir != null
                ? $"The game folder {GameDir} has not every file of the game data ({string.Join(", ", GameDataCopy.Files)}): its own files cannot be shown."
                : "No game folder was found, so its own files cannot be shown.";

        CopyList = new ListBox
        {
            Background = ToolPalette.List,
            Foreground = ToolPalette.Text,
            ItemTemplate = new FuncDataTemplate<CopyRow>((r, _) => r == null ? new TextBlock() : ToolUi.Row(Columns,
                ToolUi.Text(r.Played ? "played on" : "", ToolPalette.Green, bold: true),
                ToolUi.Text(r.Name, r.Copy == null ? ToolPalette.Navy : ToolPalette.Text, bold: r.Copy == null))),
        };
        CopyList.SelectionChanged += (_, _) => ShowSelected();
        var heading = ToolUi.Row(Columns,
            ToolUi.Text("", ToolPalette.Caption, bold: true), ToolUi.Text("Copy", ToolPalette.Caption, bold: true));
        heading.Margin = new Thickness(13, 0, 13, 4);

        // where the copies go: the one line the page says of making one
        WhereText = ToolUi.Text(
            $"A copy is a folder you make in {new SaveFolder(SavesDir).GameDataDir}{Path.DirectorySeparatorChar}, holding the MDATA files to change, copied from the game folder.",
            ToolPalette.Muted, wrap: true);
        WhereText.Margin = new Thickness(0, 6, 0, 0);
        WhereText.IsVisible = !IsZip;

        // what cannot be written, and why: as the main window's read-only banner
        BannerText = ToolUi.Text("", ToolPalette.Warning, bold: true, wrap: true);
        Banner = new Border { Padding = new Thickness(12, 6), Margin = new Thickness(0, 0, 0, 8), Background = ToolPalette.Well, BorderBrush = ToolPalette.Warning, BorderThickness = new Thickness(0, 0, 0, 1), Child = BannerText, IsVisible = false };

        ChooseButton = ToolUi.Button("Play on this", () => ChooseSelected());
        OpenCaption = ToolUi.Text("", ToolPalette.Caption, bold: true);
        var opens = new Dictionary<GameDataKind, Button>();
        var openPanel = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var kind in GameDataEditor.Kinds)
        {
            var k = kind;
            var b = ToolUi.Button(GameDataEditor.KindName(k), () => OpenSelected(k));
            b.MinWidth = 80;
            b.Margin = new Thickness(0, 0, 6, 6);
            opens[k] = b;
            openPanel.Children.Add(b);
        }
        OpenButtons = opens;
        DetailText = ToolUi.Text("", ToolPalette.Text, wrap: true);
        var side = new StackPanel
        {
            Width = 280,
            Margin = new Thickness(10, 22, 0, 0),
            Spacing = 8,
            Children =
            {
                new StackPanel { Orientation = Orientation.Horizontal, Children = { ChooseButton } },
                OpenCaption,
                openPanel,
                new Border { BorderBrush = ToolPalette.Shadow, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 8, 0, 0), Child = DetailText },
            },
        };

        StatusText = ToolUi.Text("", ToolPalette.Muted, wrap: true);
        StatusText.Margin = new Thickness(0, 6, 0, 0);

        var left = new DockPanel();
        DockPanel.SetDock(Banner, Dock.Top);
        left.Children.Add(Banner);
        DockPanel.SetDock(GameDirText, Dock.Top);
        DockPanel.SetDock(heading, Dock.Top);
        DockPanel.SetDock(StatusText, Dock.Bottom);
        DockPanel.SetDock(WhereText, Dock.Bottom);
        left.Children.Add(GameDirText);
        left.Children.Add(heading);
        left.Children.Add(StatusText);
        left.Children.Add(WhereText);
        left.Children.Add(new Border { BorderBrush = ToolPalette.Shadow, BorderThickness = new Thickness(1), Child = CopyList });
        var page = new DockPanel();
        DockPanel.SetDock(side, Dock.Right);
        page.Children.Add(side);
        page.Children.Add(left);
        Child = page;
        Fill();
        // the player makes the copies outside the tool: the list is read again each time the page is shown
        AttachedToVisualTree += (_, _) => Fill();
    }

    // ------------------------------------------------------------------ the list

    internal IReadOnlyList<CopyRow> Rows => CopyList.ItemsSource?.Cast<CopyRow>().ToList() ?? new List<CopyRow>();

    internal CopyRow? Selected => CopyList.SelectedItem as CopyRow;

    /// <summary>Which of the files a copy can hold this copy has.</summary>
    private List<string> Held(GameDataCopyInfo c) =>
        GameDataCopy.Files.Where(f => IsZip ? ZipFile(c.Name, f) != null : File.Exists(Path.Combine(c.Dir, f))).ToList();

    /// <summary>A file of a zip's copy, by its name in any case; null when the copy has none.</summary>
    private byte[]? ZipFile(string copy, string file)
    {
        string want = $"{SaveFolder.GameDataName}/{copy}/{file}";
        return _world.Snapshot.GameData.FirstOrDefault(kv => string.Equals(kv.Key, want, StringComparison.OrdinalIgnoreCase)).Value;
    }

    /// <summary>The copies: the folders under <c>gamedata/</c>, or, for a zip, the copies in it.</summary>
    private IReadOnlyList<GameDataCopyInfo> Copies() => !IsZip ? GameDataCopy.List(SavesDir)
        : _world.Snapshot.GameData.Keys.Select(k => k.Split('/')[1]).Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(n => GameDataCopy.NameRefusal(n) == null).OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .Select(n => new GameDataCopyInfo(n, "")).ToList();

    /// <summary>The copy the game plays on, as the world's settings name it ("" for the game folder's own files).</summary>
    private string ChosenCopy()
    {
        if (!IsZip) return GameDataCopy.Chosen(SavesDir);
        if (!_world.Snapshot.Files.TryGetValue(SaveFolder.ConfigName + "/" + SaveFolder.SettingsName, out var ini)) return "";
        try { return Ini.Parse(System.Text.Encoding.UTF8.GetString(ini).Split('\n').Select(l => l.TrimEnd('\r'))).Text(GameDataCopy.Section, GameDataCopy.Key); }
        catch { return ""; }
    }

    /// <summary>Why the row cannot be written, "Read-only: ..."; null when it can.</summary>
    internal string? ReadOnlyWhy(CopyRow? r) => r == null ? null : r.Copy == null ? GameFolderReadOnlyWhy : CopiesReadOnlyWhy;

    /// <summary>The list read again from the saves folder; the line chosen kept where it still is.</summary>
    internal void Fill()
    {
        // the world's reason first (a zip has no saves folder to keep the replaced files in), then the folder's own
        GameFolderReadOnlyWhy = !GameDirUsable ? null
            : CopiesReadOnlyWhy
              ?? (GameDataTable.WriteRefusal(GameDir!) is string cannot ? $"Read-only: the game folder cannot be written ({cannot})" : null);
        string chosen = ChosenCopy();
        var rows = new List<CopyRow>
        {
            new("The game folder's own files", chosen == "", null,
                GameDirUsable
                    ? $"The game folder's own files, in {GameDir}."
                    : "The game folder's own files: no game folder was found, so they cannot be shown."),
        };
        foreach (var c in Copies())
        {
            bool played = string.Equals(chosen, c.Name, StringComparison.OrdinalIgnoreCase);
            var held = Held(c);
            rows.Add(new CopyRow(c.Name, played, c,
                $"The copy \"{c.Name}\", in gamedata/{c.Name}/.\nIt holds "
                + (held.Count == 0 ? "none of the game data files." : string.Join(", ", held) + ".")
                + (played ? "\nThe game plays on this copy." : "")));
        }
        string? keep = Selected?.Name;
        CopyList.ItemsSource = rows;
        CopyList.SelectedItem = rows.FirstOrDefault(r => r.Name == keep) ?? rows.FirstOrDefault(r => r.Played) ?? rows[0];
        ShowSelected();
    }

    private void ShowSelected()
    {
        var r = Selected;
        DetailText.Text = r?.Details ?? "";
        ChooseButton.IsEnabled = CanWrite && r != null && !r.Played;
        var held = r?.Copy != null ? Held(r.Copy) : null;
        foreach (var (kind, b) in OpenButtons)
            b.IsEnabled = r != null && (held != null ? held.Contains(GameDataFields.For(kind).File) : GameDirUsable);
        string? why = ReadOnlyWhy(r);
        bool usable = r != null && (r.Copy != null || GameDirUsable);
        OpenCaption.Text = usable && why == null ? "Edit the tables:" : "View the tables:";
        BannerText.Text = usable ? why ?? "" : "";
        Banner.IsVisible = BannerText.Text.Length > 0;
    }

    // ------------------------------------------------------------------ the actions

    /// <summary>Play on the copy called <paramref name="name"/> from now on, or on the game folder's own files for "". Null when done.</summary>
    internal string? Choose(string name)
    {
        if (!CanWrite) return "This world is open read-only: " + _world.ReadOnlyReason;
        if (!GameDataCopy.Choose(SavesDir, name))
            return name == "" ? "The setting could not be written." : $"There is no copy called \"{name}\", or the setting could not be written.";
        Fill();
        Say(name == "" ? "The game plays on the game folder's own files." : $"The game plays on the copy \"{name}\" from now on.");
        return null;
    }

    private void ChooseSelected()
    {
        if (Selected is not CopyRow r) return;
        if (Choose(r.Copy?.Name ?? "") is string why) Say(why, ToolPalette.Maroon);
    }

    /// <summary>
    /// An editor on a table of the copy called <paramref name="copyName"/>, or of the game folder's own
    /// files for null: to edit in place, or read-only with the banner's reason when it cannot be
    /// written. Not shown yet.
    /// </summary>
    internal GameDataEditor? Editor(string? copyName, GameDataKind kind)
    {
        if (copyName == null)
        {
            if (!GameDirUsable) return null;
            return GameFolderReadOnlyWhy is string no
                ? GameDataEditor.ViewGameFolder(GameDir!, kind, no)
                : GameDataEditor.ForGameFolder(GameDir!, kind, files =>
                {
                    try { return new BackupTaken(GameFolderBackup.Keep(SavesDir, files, _world.Options.Clock().ToLocalTime()), null); }
                    catch (Exception e) { return new BackupTaken(null, e.Message); }
                });
        }
        if (IsZip)
        {
            var copyNamed = Copies().FirstOrDefault(c => string.Equals(c.Name, copyName, StringComparison.OrdinalIgnoreCase));
            return copyNamed == null ? null
                : GameDataEditor.ViewZipCopy(copyNamed.Name, f => ZipFile(copyNamed.Name, f) ?? throw new FileNotFoundException($"The copy has no {f}."), kind, ZipText);
        }
        if (GameDataCopy.Find(SavesDir, copyName) is not GameDataCopyInfo copy) return null;
        return CopiesReadOnlyWhy is string why
            ? GameDataEditor.ViewCopy(copy, kind, why)
            : GameDataEditor.ForCopy(copy, kind, () => ToolBackups.Take(SavesDir, "gamedata-edit", _world.Options.Clock().ToLocalTime()));
    }

    private void OpenSelected(GameDataKind kind)
    {
        if (Selected is not CopyRow r) return;
        var editor = Editor(r.Copy?.Name, kind);
        if (editor == null) { Say("That copy is not there any more.", ToolPalette.Maroon); Fill(); return; }
        if (TopLevel.GetTopLevel(this) is Window owner) editor.Show(owner);
        else editor.Show();
    }

    private void Say(string text, IBrush? ink = null)
    {
        StatusText.Text = text;
        StatusText.Foreground = ink ?? ToolPalette.Muted;
    }
}
