using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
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
/// which of them the game plays on, and the game folder's own files; make a copy from the game folder,
/// delete one, choose the one the game plays on, and open a table of one in the editor
/// (<see cref="GameDataEditor"/>). The game folder's files are only ever read: a copy is made by
/// reading them, and the editor shows them read-only. A world open read-only (a game has it, or it
/// was asked for so) lists its copies and shows them, and changes nothing.
/// </summary>
public sealed class GameDataPage : Border
{
    private static readonly GridLength[] Columns = { new(90), new(1, GridUnitType.Star), new(130), new(170) };

    /// <summary>A line of the list: a copy, or (Copy null) the game folder's own files.</summary>
    internal sealed record CopyRow(string Name, bool Played, string Made, string From, IBrush FromInk, GameDataCopyInfo? Copy, string Details);

    private readonly ToolWorld _world;

    /// <summary>The game folder the tool was given or found (ToolOptions), or null; the copies are made from it.</summary>
    internal string? GameDir { get; }
    /// <summary>The game folder has every file a copy holds.</summary>
    internal bool GameDirUsable { get; }
    internal string SavesDir => _world.Source;
    internal bool CanWrite => !_world.ReadOnly;

    internal ListBox CopyList { get; }
    internal TextBlock GameDirText { get; }
    internal TextBlock DetailText { get; }
    internal TextBlock StatusText { get; }
    internal TextBox NameBox { get; }
    internal TextBlock NameVerdict { get; }
    internal Button MakeButton { get; }
    internal Button ChooseButton { get; }
    internal Button DeleteButton { get; }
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
            ? $"The game folder: {GameDir}. Its files are only read: a copy is made from them, and they can be viewed here."
            : GameDir != null
                ? $"The game folder {GameDir} has not every file a copy is made of ({string.Join(", ", GameDataCopy.Files)}): no copy can be made from it."
                : "No game folder was found, so no copy can be made here. The copies already made can still be edited.";

        CopyList = new ListBox
        {
            Background = ToolPalette.List,
            Foreground = ToolPalette.Text,
            ItemTemplate = new FuncDataTemplate<CopyRow>((r, _) => r == null ? new TextBlock() : ToolUi.Row(Columns,
                ToolUi.Text(r.Played ? "played on" : "", ToolPalette.Green, bold: true),
                ToolUi.Text(r.Name, r.Copy == null ? ToolPalette.Navy : ToolPalette.Text, bold: r.Copy == null),
                ToolUi.Text(r.Made, ToolPalette.Muted),
                ToolUi.Text(r.From, r.FromInk))),
        };
        CopyList.SelectionChanged += (_, _) => ShowSelected();
        var heading = ToolUi.Row(Columns,
            ToolUi.Text("", ToolPalette.Caption, bold: true), ToolUi.Text("Copy", ToolPalette.Caption, bold: true),
            ToolUi.Text("Made (UTC)", ToolPalette.Caption, bold: true), ToolUi.Text("Made from", ToolPalette.Caption, bold: true));
        heading.Margin = new Thickness(13, 0, 13, 4);

        // making a copy: its name, checked as it is typed
        NameBox = new TextBox { Background = ToolPalette.Field, Foreground = ToolPalette.Text, MaxLength = 100, Width = 260, Watermark = "a name for the copy" };
        NameBox.TextChanged += (_, _) => UpdateNameVerdict();
        NameBox.KeyDown += (_, e) => { if (e.Key == Key.Enter && MakeButton!.IsEnabled) { e.Handled = true; MakeFromBox(); } };
        MakeButton = ToolUi.Button("Make copy", () => MakeFromBox());
        NameVerdict = ToolUi.Text("", ToolPalette.Muted, wrap: true);
        var make = new Border
        {
            BorderBrush = ToolPalette.Shadow,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Margin = new Thickness(0, 8, 0, 0),
            Padding = new Thickness(0, 8, 0, 0),
            Child = new StackPanel
            {
                Spacing = 6,
                Children =
                {
                    ToolUi.Text("Make an editable copy of the game folder's data (MDATA1, 2, 3, 5 and 11), named:", ToolPalette.Text, wrap: true),
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { NameBox, MakeButton } },
                    NameVerdict,
                },
            },
        };

        ChooseButton = ToolUi.Button("Play on this", () => ChooseSelected());
        DeleteButton = ToolUi.Button("Delete...", async () => await DeleteSelected());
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
                new StackPanel { Orientation = Orientation.Horizontal, Children = { ChooseButton, DeleteButton } },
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
        DockPanel.SetDock(make, Dock.Bottom);
        left.Children.Add(GameDirText);
        left.Children.Add(heading);
        left.Children.Add(StatusText);
        left.Children.Add(make);
        left.Children.Add(new Border { BorderBrush = ToolPalette.Shadow, BorderThickness = new Thickness(1), Child = CopyList });
        var page = new DockPanel();
        DockPanel.SetDock(side, Dock.Right);
        page.Children.Add(side);
        page.Children.Add(left);
        Child = page;
        Fill();
        UpdateNameVerdict();
    }

    // ------------------------------------------------------------------ the list

    internal IReadOnlyList<CopyRow> Rows => CopyList.ItemsSource?.Cast<CopyRow>().ToList() ?? new List<CopyRow>();

    internal CopyRow? Selected => CopyList.SelectedItem as CopyRow;

    /// <summary>The list read again from the saves folder; the line chosen kept where it still is.</summary>
    internal void Fill()
    {
        string chosen = GameDataCopy.Chosen(SavesDir);
        var rows = new List<CopyRow>
        {
            new("The game folder's own files", chosen == "", "", GameDirUsable ? "the game folder" : "(no game folder)", ToolPalette.Muted, null,
                GameDirUsable
                    ? $"The game folder's own files, in {GameDir}.\nThe tool only reads them: open a table to view it, or make a copy to edit."
                    : "The game folder's own files: no game folder was found, so they cannot be shown."),
        };
        foreach (var c in GameDataCopy.List(SavesDir))
        {
            bool played = string.Equals(chosen, c.Name, StringComparison.OrdinalIgnoreCase);
            string from; IBrush ink;
            if (!GameDirUsable) { from = "(no game folder to compare)"; ink = ToolPalette.Muted; }
            else if (GameDataCopy.FromThisGame(c, GameDir!)) { from = "this game folder"; ink = ToolPalette.Text; }
            else { from = "another game folder"; ink = ToolPalette.Warning; }
            string made = c.Made.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
            rows.Add(new CopyRow(c.Name, played, made, from, ink, c,
                $"The copy \"{c.Name}\", in gamedata/{Path.GetFileName(c.Dir)}/.\nMade {made} UTC from "
                + (from == "another game folder" ? "another game folder's files (their hashes are not this folder's): the game plays on it all the same."
                   : from == "this game folder" ? "this game folder's files as they are now." : "a game folder's files.")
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
        DeleteButton.IsEnabled = CanWrite && r?.Copy != null;
        bool canOpen = r != null && (r.Copy != null || GameDirUsable);
        foreach (var b in OpenButtons.Values) b.IsEnabled = canOpen;
        OpenCaption.Text = r?.Copy != null && CanWrite ? "Edit the copy's tables:" : "View the tables:";
    }

    private void UpdateNameVerdict()
    {
        string name = NameBox.Text ?? "";
        string? why = MakeRefusal(name);
        MakeButton.IsEnabled = why == null;
        NameVerdict.Text = name == "" && why != null && CanWrite && GameDirUsable ? "" : why ?? $"\"{name}\" is free.";
        NameVerdict.Foreground = why == null ? ToolPalette.Green : ToolPalette.Maroon;
    }

    /// <summary>Why a copy called <paramref name="name"/> cannot be made now, or null when it can.</summary>
    internal string? MakeRefusal(string name)
    {
        if (!CanWrite) return "This world is open read-only, so no copy can be made: " + _world.ReadOnlyReason;
        if (!GameDirUsable) return "There is no game folder to make a copy from.";
        if (GameDataCopy.NameRefusal(name) is string why) return why;
        if (GameDataCopy.Exists(SavesDir, name)) return $"There is already a copy called \"{name}\".";
        return null;
    }

    // ------------------------------------------------------------------ the actions

    /// <summary>Make a copy of the game folder's files called <paramref name="name"/>. Null when made, else why not.</summary>
    internal string? MakeCopy(string name)
    {
        if (MakeRefusal(name) is string why) return why;
        try
        {
            GameDataCopy.Make(GameDir!, SavesDir, name);
        }
        catch (Exception e)
        {
            return $"The copy could not be made: {e.Message}";
        }
        Fill();
        CopyList.SelectedItem = Rows.FirstOrDefault(r => r.Name == name) ?? CopyList.SelectedItem;
        Say($"Made the copy \"{name}\" of the game folder's files.");
        return null;
    }

    private void MakeFromBox()
    {
        string name = NameBox.Text ?? "";
        if (MakeCopy(name) is string why) { Say(why, ToolPalette.Maroon); return; }
        NameBox.Text = "";
    }

    /// <summary>
    /// Delete the copy called <paramref name="name"/>, after a backup of the world: its files and
    /// set.json, and the folder when nothing else is in it. When the game played on it, it plays on
    /// the game folder's own files again. Null when deleted, else why not.
    /// </summary>
    internal string? DeleteCopy(string name)
    {
        if (!CanWrite) return "This world is open read-only: " + _world.ReadOnlyReason;
        if (GameDataCopy.Find(SavesDir, name) == null) return $"There is no copy called \"{name}\".";
        var backup = Backups.TakeEventBackup(SavesDir, "gamedata-delete");
        if (!backup.Ok) return "The backup taken before every change could not be written, so nothing was deleted: " + backup.Error;
        bool played = string.Equals(GameDataCopy.Chosen(SavesDir), name, StringComparison.OrdinalIgnoreCase);
        bool gone = GameDataCopy.Delete(SavesDir, name);
        Fill();
        if (!gone) return $"The copy \"{name}\" could not be deleted (a file of it may be open in another program).";
        Say($"Deleted the copy \"{name}\"" + (played ? "; the game plays on the game folder's own files again." : ".")
            + $" A backup from before it: {Path.GetFileName(backup.Path)}");
        return null;
    }

    private async Task DeleteSelected()
    {
        if (Selected?.Copy is not GameDataCopyInfo c || TopLevel.GetTopLevel(this) is not Window owner) return;
        bool played = Selected.Played;
        if (!await ToolUi.Ask(owner, "Delete a copy",
                $"Delete the copy \"{c.Name}\"? Its five data files and set.json are deleted, after a backup of the world."
                + (played ? "\n\nThe game plays on it now: it will play on the game folder's own files again." : ""), "Delete", "Cancel")) return;
        if (DeleteCopy(c.Name) is string why) { Say(why, ToolPalette.Maroon); await ToolUi.Tell(owner, "Delete a copy", why); }
    }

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
            ? GameDataEditor.ForCopy(copy, kind, () => Backups.TakeEventBackup(SavesDir, "gamedata-edit"))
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

    private IWorldBackups Backups => _world.Options.Backups ?? WorldBackups.Current;

    private void Say(string text, IBrush? ink = null)
    {
        StatusText.Text = text;
        StatusText.Foreground = ink ?? ToolPalette.Muted;
    }
}
