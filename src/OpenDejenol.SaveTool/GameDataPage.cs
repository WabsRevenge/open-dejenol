using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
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
/// The Game data page (docs/GAME_EDITOR.md, "Game data"): the game folder, and the editor of its files
/// (<see cref="GameDataEditor"/>) right on the page - its six tabs, Save and Discard edits at its foot -
/// which edits them in place (the owner's calls, 2026-11-29 and -30: no copies of the game data, no
/// window of its own). What cannot be written is shown with a "Read-only" banner and why: a world a
/// game has open, or one open read-only; a game folder that cannot be written. Leaving the page with
/// edits not saved asks first (<see cref="ToolMainWindow"/>'s one check, through <see cref="Unsaved"/>).
/// </summary>
public sealed class GameDataPage : Border
{
    private readonly ToolWorld _world;
    private readonly DockPanel _body;

    /// <summary>The game folder the tool was given or found (ToolOptions), or null.</summary>
    internal string? GameDir { get; }
    /// <summary>The game folder has every file the editor edits, so they can be shown.</summary>
    internal bool GameDirUsable { get; }

    /// <summary>Why the game folder's files cannot be written, "Read-only: ..."; null when they can. Found by trying, each time the page is filled.</summary>
    internal string? ReadOnlyWhy { get; private set; }

    internal const string HeldText = "Read-only: OpenDejenol (or another game editor) has this world open; close it first.";

    internal TextBlock BannerText { get; }
    internal Border Banner { get; }
    internal TextBlock GameDirText { get; }

    /// <summary>The editor on the page; null without a usable game folder.</summary>
    internal GameDataEditor? Shown { get; private set; }

    /// <summary>The world the page is for.</summary>
    internal ToolWorld World => _world;

    /// <summary>Edits not saved (or a refused value still in a box) that leaving the page would lose.</summary>
    internal bool Unsaved => Shown?.Unsaved == true;

    /// <summary>The page for a 0.2 world, in a folder or a zip; null for anything else (0.1 saves, no world).</summary>
    public static GameDataPage? For(ToolWorld w) => w.Kind == WorldKind.V02 ? new GameDataPage(w) : null;

    private GameDataPage(ToolWorld world)
    {
        _world = world;
        try { GameDir = world.Options.GameDir ?? world.Options.FindGameDir?.Invoke(); }
        catch { GameDir = null; }
        GameDirUsable = GameDir != null && GameDataTable.Files.All(f => File.Exists(GameFiles.DataFile(GameDir, f)));
        Padding = new Thickness(4, 8, 4, 4);

        GameDirText = ToolUi.Text("", ToolPalette.Muted, wrap: true);
        GameDirText.Text = GameDirUsable
            ? $"The game folder: {GameDir}."
            : GameDir != null
                ? $"The game folder {GameDir} has not every file of the game data ({string.Join(", ", GameDataTable.Files)}), so they cannot be shown."
                : "No game folder was found, so its files cannot be shown.";

        // what cannot be written, and why: as the main window's read-only banner
        BannerText = ToolUi.Text("", ToolPalette.Warning, bold: true, wrap: true);
        Banner = new Border { Padding = new Thickness(12, 6), Background = ToolPalette.Well, BorderBrush = ToolPalette.Warning, BorderThickness = new Thickness(0, 0, 0, 1), Child = BannerText, IsVisible = false };

        var top = new StackPanel { Spacing = 8, Children = { Banner, GameDirText } };
        _body = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        _body.Children.Add(top);
        Child = _body;
        Fill();
        // the folder may be made writable, or a game closed, meanwhile: read again each time the page is shown
        AttachedToVisualTree += (_, _) => Fill();
    }

    /// <summary>
    /// Whether the game folder's files can be written now, the banner to say so, and the editor on the
    /// page made afresh when that changed (or there is none yet) - never over edits not saved.
    /// </summary>
    internal void Fill()
    {
        ReadOnlyWhy = !GameDirUsable ? null
            : _world.HeldByOther ? HeldText
            : _world.ReadOnly ? "Read-only: " + _world.ReadOnlyReason
            : GameDataTable.WriteRefusal(GameDir!) is string cannot ? $"Read-only: the game folder cannot be written ({cannot})"
            : null;
        BannerText.Text = ReadOnlyWhy ?? "";
        Banner.IsVisible = BannerText.Text.Length > 0;
        if (!GameDirUsable || Unsaved) return;
        if (Shown != null && Shown.Writable == (ReadOnlyWhy == null) && Shown.ReadOnlyWhy == ReadOnlyWhy) return;
        var kind = Shown?.Kind ?? GameDataKind.Items;
        bool dungeon = Shown?.ShowingDungeon == true;
        if (Shown != null) _body.Children.Remove(Shown);
        Shown = Editor(kind, dungeon);
        if (Shown != null)
        {
            Shown.Margin = new Thickness(0, 8, 0, 0);
            _body.Children.Add(Shown);
        }
    }

    /// <summary>
    /// A new editor on a table of the game folder's files, apart from the page's (for the checks: a second
    /// reader of the same files): to edit in place, or read-only with the banner's reason. Null without a
    /// usable game folder.
    /// </summary>
    internal GameDataEditor? Editor(GameDataKind kind) => Editor(kind, dungeon: false);

    private GameDataEditor? Editor(GameDataKind kind, bool dungeon)
    {
        if (!GameDirUsable) return null;
        return ReadOnlyWhy is string no ? GameDataEditor.View(GameDir!, kind, no, dungeon) : GameDataEditor.Edit(GameDir!, kind, dungeon);
    }
}
