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
/// The Game data page (docs/SAVE_TOOL.md, "Game data"; docs/design/SAVES-0.2.md 10.2): the copies of
/// the game data in the world's saves folder (<c>S/gamedata/&lt;name&gt;/</c>, <see cref="GameDataCopy"/>),
/// which the player makes by copying files; which of them the game plays on, and the game folder's
/// own files; choose the one the game plays on, and open a table of one in the editor
/// (<see cref="GameDataEditor"/>). The tool neither makes nor deletes a copy (the owner's call,
/// 2026-11-29). The game folder's files are only ever read: the editor shows them read-only. A world
/// open read-only lists its copies and shows them, and changes nothing.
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

    internal ListBox CopyList { get; }
    internal TextBlock GameDirText { get; }
    internal TextBlock WhereText { get; }
    internal TextBlock DetailText { get; }
    internal TextBlock StatusText { get; }
    internal Button ChooseButton { get; }
    internal TextBlock OpenCaption { get; }
    internal IReadOnlyDictionary<GameDataKind, Button> OpenButtons { get; }

    /// <summary>The page for a 0.2 world in a folder; null for anything else (a zip, 0.1 saves, no world).</summary>
    public static GameDataPage? For(ToolWorld w) => w.Kind == WorldKind.V02 && w.IsFolder ? new GameDataPage(w) : null;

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
            ? $"The game folder: {GameDir}. Its files are only read."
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
    private static List<string> Held(GameDataCopyInfo c) => GameDataCopy.Files.Where(f => File.Exists(Path.Combine(c.Dir, f))).ToList();

    /// <summary>The list read again from the saves folder; the line chosen kept where it still is.</summary>
    internal void Fill()
    {
        string chosen = GameDataCopy.Chosen(SavesDir);
        var rows = new List<CopyRow>
        {
            new("The game folder's own files", chosen == "", null,
                GameDirUsable
                    ? $"The game folder's own files, in {GameDir}.\nThe tool only reads them."
                    : "The game folder's own files: no game folder was found, so they cannot be shown."),
        };
        foreach (var c in GameDataCopy.List(SavesDir))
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
        OpenCaption.Text = r?.Copy != null && CanWrite ? "Edit the copy's tables:" : "View the tables:";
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
    /// files for null (read-only). A world open read-only shows its copies read-only too. Not shown yet.
    /// </summary>
    internal GameDataEditor? Editor(string? copyName, GameDataKind kind)
    {
        if (copyName == null)
            return GameDirUsable ? GameDataEditor.ForGameFolder(GameDir!, kind) : null;
        if (GameDataCopy.Find(SavesDir, copyName) is not GameDataCopyInfo copy) return null;
        return CanWrite
            ? GameDataEditor.ForCopy(copy, kind, () => ToolBackups.Take(SavesDir, "gamedata-edit", _world.Options.Clock().ToLocalTime()))
            : GameDataEditor.ViewCopy(copy, kind, "This world is open read-only, so its copies are only shown: " + _world.ReadOnlyReason);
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
