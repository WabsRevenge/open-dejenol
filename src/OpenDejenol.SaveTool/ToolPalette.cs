using Avalonia;
using Avalonia.Media;
using Avalonia.Styling;

namespace OpenDejenol.SaveTool;

/// <summary>
/// The game's theme roles the tool draws with (src/Mordor.App/Palette.cs), each with its Light and its
/// Dark colour. The tool does not reference the game, so these are a copy of the roles it uses, under
/// the same names; the tool's checks read Palette.cs and fail when a value here is not the game's
/// (tests/OpenDejenol.SaveTool.Check, "the palette"). A change of a role's colour is made in
/// Palette.cs and here together. (Sharing one table would mean moving the roles' names and colours
/// into Mordor.Core as plain text, with each program making its brushes from it.)
/// </summary>
public static class ToolPalette
{
    private static readonly Dictionary<string, (Color Light, Color Dark, SolidColorBrush Brush)> Roles = new(StringComparer.Ordinal);

    private static SolidColorBrush Add(string name, string light, string dark)
    {
        var brush = new SolidColorBrush(Color.Parse(dark));
        Roles[name] = (Color.Parse(light), Color.Parse(dark), brush);
        return brush;
    }

    // ---- grounds
    public static SolidColorBrush Window { get; } = Add(nameof(Window), "#C0C0C0", "#101018");
    public static SolidColorBrush Well { get; } = Add(nameof(Well), "#C0C0C0", "#0a0a10");
    public static SolidColorBrush List { get; } = Add(nameof(List), "#FFFFE0", "#0a0a10");
    public static SolidColorBrush Field { get; } = Add(nameof(Field), "#FFFFFF", "#33333a");
    public static SolidColorBrush Button { get; } = Add(nameof(Button), "#C0C0C0", "#3b3b40");
    public static SolidColorBrush Banner { get; } = Add(nameof(Banner), "#C0C0C0", "#1c2740");
    // ---- lines
    public static SolidColorBrush Shadow { get; } = Add(nameof(Shadow), "#808080", "#555566");
    // ---- inks
    public static SolidColorBrush Text { get; } = Add(nameof(Text), "#000000", "#d8d8e0");
    public static SolidColorBrush Muted { get; } = Add(nameof(Muted), "#505050", "#808080");
    public static SolidColorBrush Caption { get; } = Add(nameof(Caption), "#000000", "#888888");
    public static SolidColorBrush Navy { get; } = Add(nameof(Navy), "#000080", "#8aa8e8");
    public static SolidColorBrush Maroon { get; } = Add(nameof(Maroon), "#800000", "#cd5c5c");
    public static SolidColorBrush Green { get; } = Add(nameof(Green), "#008000", "#90ee90");
    public static SolidColorBrush Warning { get; } = Add(nameof(Warning), "#8B4500", "#e0a050");
    // ---- selection
    public static SolidColorBrush Selection { get; } = Add(nameof(Selection), "#000080", "#2F5597");
    public static SolidColorBrush SelectionText { get; } = Add(nameof(SelectionText), "#FFFFFF", "#FFFFFF");

    /// <summary>The roles, by name, with both colours: what the check compares with Palette.cs.</summary>
    public static IReadOnlyDictionary<string, (Color Light, Color Dark)> Values =>
        Roles.ToDictionary(kv => kv.Key, kv => (kv.Value.Light, kv.Value.Dark), StringComparer.Ordinal);

    /// <summary>Light now, or Dark.</summary>
    public static bool IsLight { get; private set; }

    /// <summary>
    /// The theme put on: Light, Dark, or System (the system's), as the game's [Appearance] Theme says;
    /// anything else is Dark, the game's own with nothing chosen. Every role's brush recoloured in
    /// place, and the Fluent theme's variant set to match, so its controls follow.
    /// </summary>
    public static void Apply(string theme)
    {
        var app = Application.Current;
        bool light;
        if (theme == "System")
        {
            if (app != null) app.RequestedThemeVariant = ThemeVariant.Default;
            light = app?.ActualThemeVariant != ThemeVariant.Dark;
        }
        else
        {
            light = theme == "Light";
            if (app != null) app.RequestedThemeVariant = light ? ThemeVariant.Light : ThemeVariant.Dark;
        }
        IsLight = light;
        foreach (var r in Roles.Values) r.Brush.Color = light ? r.Light : r.Dark;
    }
}
