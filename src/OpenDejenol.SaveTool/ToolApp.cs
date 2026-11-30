using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace OpenDejenol.SaveTool;

/// <summary>
/// The game editor's application: the Fluent theme with the game's one accent (src/Mordor.App/App.axaml),
/// the game's icon on every window, and the main window on the world it was started on.
/// </summary>
public sealed class ToolApp : Application
{
    /// <summary>The game's accent, in both variants (App.axaml).</summary>
    public static readonly Color Accent = Color.Parse("#2f5597");

    /// <summary>The world to open at start, and a process to wait for first (Program).</summary>
    public static string? StartWorld { get; set; }

    public override void Initialize()
    {
        var fluent = new FluentTheme();
        fluent.Palettes[ThemeVariant.Dark] = new ColorPaletteResources { Accent = Accent };
        fluent.Palettes[ThemeVariant.Light] = new ColorPaletteResources { Accent = Accent };
        Styles.Add(fluent);
        RequestedThemeVariant = ThemeVariant.Dark;
        // the pages beside Characters (ToolPages.Extra)
        GameDataPages.Register();
    }

    /// <summary>Every window of the tool: the game's icon, its ground, its text in the theme's ink.</summary>
    public static void Dress(Window w)
    {
        try { w.Icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(new Uri("avares://OpenDejenol.GameEditor/Assets/opendejenol.ico"))); }
        catch { }
        w.Background = ToolPalette.Window;
        w.Foreground = ToolPalette.Text;
        // Inter's contextual alternates draw an x between digits as a times sign (7x2 as 7×2): ids
        // are twelve letters and digits, each to be read as it is
        w.FontFeatures = FontFeatureCollection.Parse("-calt");
    }

    /// <summary>The box the tool opens with: the editor may break the game's rules, and it takes no backup itself.</summary>
    internal const string StartWarning =
        "This editor allows you to make changes to the world, including changes that would be contradictory or not normally allowed by the game. "
        + "It is highly recommended to make a backup of the world before making any changes.";

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var main = new ToolMainWindow();
            desktop.MainWindow = main;
            if (StartWorld != null) main.OpenWorld(StartWorld);
            else main.ShowNoWorld();
            // once a start, over the window as it first shows (the owner's words, 2026-11-29): no backup is taken for the player
            main.Opened += async (_, _) => await ToolUi.Tell(main, "OpenDejenol Game Editor", StartWarning);
        }
        base.OnFrameworkInitializationCompleted();
    }
}
