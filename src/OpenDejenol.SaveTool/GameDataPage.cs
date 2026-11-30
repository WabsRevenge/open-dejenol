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
/// The Game data page (docs/SAVE_TOOL.md, "Game data"): the game folder's files, and an editor on each
/// of their tables (<see cref="GameDataEditor"/>), which edits them in place (the owner's calls,
/// 2026-11-29; there are no copies of the game data any more). What cannot be written is shown with a
/// "Read-only" banner and why: a world a game has open, or one open read-only; a game folder that
/// cannot be written.
/// </summary>
public sealed class GameDataPage : Border
{
    private readonly ToolWorld _world;

    /// <summary>The game folder the tool was given or found (ToolOptions), or null.</summary>
    internal string? GameDir { get; }
    /// <summary>The game folder has every file the editor edits, so they can be shown.</summary>
    internal bool GameDirUsable { get; }

    /// <summary>Why the game folder's files cannot be written, "Read-only: ..."; null when they can. Found by trying, each time the page is filled.</summary>
    internal string? ReadOnlyWhy { get; private set; }

    internal const string HeldText = "Read-only: OpenDejenol (or another Save Tool) has this world open; close it first.";

    internal TextBlock BannerText { get; }
    internal Border Banner { get; }
    internal TextBlock GameDirText { get; }
    internal TextBlock OpenCaption { get; }
    internal IReadOnlyDictionary<GameDataKind, Button> OpenButtons { get; }
    internal Button DungeonButton { get; }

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

        OpenCaption = ToolUi.Text("", ToolPalette.Caption, bold: true);
        var opens = new Dictionary<GameDataKind, Button>();
        var openPanel = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var kind in GameDataEditor.Kinds)
        {
            var k = kind;
            var b = ToolUi.Button(GameDataEditor.KindName(k), () => Open(k));
            b.MinWidth = 80;
            b.Margin = new Thickness(0, 0, 6, 6);
            b.IsEnabled = GameDirUsable;
            opens[k] = b;
            openPanel.Children.Add(b);
        }
        OpenButtons = opens;
        DungeonButton = ToolUi.Button(GameDataEditor.DungeonTabName, () => Open(null));
        DungeonButton.MinWidth = 80;
        DungeonButton.Margin = new Thickness(0, 0, 6, 6);
        DungeonButton.IsEnabled = GameDirUsable;
        openPanel.Children.Add(DungeonButton);

        Child = new StackPanel { Spacing = 8, Children = { Banner, GameDirText, OpenCaption, openPanel } };
        Fill();
        // the folder may be made writable, or a game closed, meanwhile: read again each time the page is shown
        AttachedToVisualTree += (_, _) => Fill();
    }

    /// <summary>Whether the game folder's files can be written now, and the banner and caption to say so.</summary>
    internal void Fill()
    {
        ReadOnlyWhy = !GameDirUsable ? null
            : _world.HeldByOther ? HeldText
            : _world.ReadOnly ? "Read-only: " + _world.ReadOnlyReason
            : GameDataTable.WriteRefusal(GameDir!) is string cannot ? $"Read-only: the game folder cannot be written ({cannot})"
            : null;
        OpenCaption.Text = GameDirUsable && ReadOnlyWhy == null ? "Edit the tables:" : "View the tables:";
        BannerText.Text = ReadOnlyWhy ?? "";
        Banner.IsVisible = BannerText.Text.Length > 0;
    }

    /// <summary>An editor on a table of the game folder's files: to edit in place, or read-only with the banner's reason. Not shown yet; null without a usable game folder.</summary>
    internal GameDataEditor? Editor(GameDataKind kind) => Editor(kind, dungeon: false);

    /// <summary>An editor opened on its Dungeon tab (MDATA11).</summary>
    internal GameDataEditor? DungeonEditor() => Editor(GameDataKind.Items, dungeon: true);

    private GameDataEditor? Editor(GameDataKind kind, bool dungeon)
    {
        if (!GameDirUsable) return null;
        Fill();
        return ReadOnlyWhy is string no ? GameDataEditor.View(GameDir!, kind, no, dungeon) : GameDataEditor.Edit(GameDir!, kind, dungeon);
    }

    private void Open(GameDataKind? kind)
    {
        if ((kind is GameDataKind k ? Editor(k) : DungeonEditor()) is not GameDataEditor editor) return;
        if (TopLevel.GetTopLevel(this) is Window owner) editor.Show(owner);
        else editor.Show();
    }
}
