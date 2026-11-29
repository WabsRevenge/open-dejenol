using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Mordor.Core.Storage.Tool;

namespace OpenDejenol.SaveTool;

/// <summary>The editor's small pieces: a list with a heading, a number box, a labelled row, a picker searched by name, the verdict line.</summary>
internal static class EditorUi
{
    /// <summary>A list of rows drawn by <paramref name="cells"/> at fixed widths, under a heading in the caption ink.</summary>
    public static (DockPanel Panel, ListBox List) Table<T>(GridLength[] widths, string[] headings, Func<T, Control[]> cells) where T : class
    {
        var list = new ListBox
        {
            Background = ToolPalette.List,
            Foreground = ToolPalette.Text,
            ItemTemplate = new FuncDataTemplate<T>((r, _) => r == null ? new TextBlock() : ToolUi.Row(widths, cells(r))),
        };
        var heading = ToolUi.Row(widths, headings.Select(h => (Control)ToolUi.Text(h, ToolPalette.Caption, bold: true)).ToArray());
        heading.Margin = new Thickness(13, 0, 13, 4);
        var panel = new DockPanel();
        DockPanel.SetDock(heading, Dock.Top);
        panel.Children.Add(heading);
        panel.Children.Add(new Border { BorderBrush = ToolPalette.Shadow, BorderThickness = new Thickness(1), Child = list });
        return (panel, list);
    }

    public static TextBox Box(string text = "", double width = 90) => new()
    {
        Text = text,
        Width = width,
        Background = ToolPalette.Field,
        Foreground = ToolPalette.Text,
        HorizontalAlignment = HorizontalAlignment.Left,
    };

    /// <summary>A label at a fixed width and its control, on one line.</summary>
    public static StackPanel Labelled(string label, Control control, double labelWidth = 130, string? hint = null)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var l = ToolUi.Text(label);
        l.Width = labelWidth;
        row.Children.Add(l);
        row.Children.Add(control);
        if (hint != null) row.Children.Add(ToolUi.Text(hint, ToolPalette.Muted));
        return row;
    }

    public static ComboBox Combo<T>(IEnumerable<T> items, Func<T, string> text, double width = 200)
    {
        var c = new ComboBox
        {
            Width = width,
            ItemsSource = items.ToList(),
            ItemTemplate = new FuncDataTemplate<T>((x, _) => new TextBlock { Text = x == null ? "" : text(x) }),
            Background = ToolPalette.Field,
            Foreground = ToolPalette.Text,
            PlaceholderText = "choose",
        };
        return c;
    }

    /// <summary>A whole number typed, or null (the box then says what it takes).</summary>
    public static int? Int(TextBox box)
    {
        string t = (box.Text ?? "").Trim().Replace(",", "");
        return int.TryParse(t, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int v) ? v : null;
    }

    public static long? Long(TextBox box)
    {
        string t = (box.Text ?? "").Trim().Replace(",", "");
        return long.TryParse(t, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long v) ? v : null;
    }

    public static decimal? Money(TextBox box)
    {
        string t = (box.Text ?? "").Trim().Replace(",", "");
        return decimal.TryParse(t, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal v) ? v : null;
    }

    public static string N(long v) => v.ToString("#,0", CultureInfo.InvariantCulture);

    /// <summary>The verdict line: a refusal in maroon, a done thing in green, a note muted.</summary>
    public static void Say(TextBlock t, string text, IBrush ink)
    {
        t.Text = text;
        t.Foreground = ink;
    }

    /// <summary>A result said on the verdict line: done (with the backup's name) or the refusal's text.</summary>
    public static void Say(TextBlock t, EditResult r, string done)
    {
        if (r.Ok) Say(t, done + (r.Backup != null ? $" A backup from before it: {Path.GetFileName(r.Backup)}." : ""), ToolPalette.Green);
        else Say(t, r.Text, r.Title == "Nothing to save" ? ToolPalette.Muted : ToolPalette.Maroon);
    }

    public static Button Small(string text, Action click)
    {
        var b = ToolUi.Button(text, click);
        b.MinWidth = 70;
        return b;
    }

    public static StackPanel Row(params Control[] controls)
    {
        var s = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        foreach (var c in controls) s.Children.Add(c);
        return s;
    }

    public static Border Framed(Control c) => new() { BorderBrush = ToolPalette.Shadow, BorderThickness = new Thickness(1), Child = c };
}

/// <summary>
/// Something of the game data picked by name: a search box and the matches (at most 200), as the
/// editor picks an item, a monster or a guild. <see cref="Chosen"/> is the one picked, or null.
/// </summary>
internal sealed class Picker<T> : StackPanel where T : class
{
    private readonly IReadOnlyList<T> _all;
    private readonly Func<T, string> _text;
    internal TextBox Search { get; }
    internal ComboBox Matches { get; }
    public event Action? Changed;

    public Picker(IReadOnlyList<T> all, Func<T, string> text, string watermark, double width = 260, bool vertical = false)
    {
        _all = all;
        _text = text;
        Orientation = vertical ? Orientation.Vertical : Orientation.Horizontal;
        Spacing = 6;
        Search = new TextBox { Width = vertical ? width : 140, PlaceholderText = watermark, Background = ToolPalette.Field, Foreground = ToolPalette.Text, HorizontalAlignment = HorizontalAlignment.Left };
        Matches = EditorUi.Combo(all.Take(200), text, width);
        Matches.PlaceholderText = all.Count == 0 ? "(no game data)" : "choose";
        Search.TextChanged += (_, _) => Filter();
        Matches.SelectionChanged += (_, _) => Changed?.Invoke();
        Children.Add(Search);
        Children.Add(Matches);
    }

    private void Filter()
    {
        string q = (Search.Text ?? "").Trim();
        var found = _all.Where(x => q.Length == 0 || _text(x).Contains(q, StringComparison.OrdinalIgnoreCase)).Take(200).ToList();
        Matches.ItemsSource = found;
        Matches.SelectedIndex = found.Count > 0 ? 0 : -1;
    }

    public T? Chosen
    {
        get => Matches.SelectedItem as T;
        set
        {
            if (value != null && Matches.ItemsSource is IEnumerable<T> items && !items.Contains(value))
                Matches.ItemsSource = new[] { value }.Concat(items).ToList();
            Matches.SelectedItem = value;
        }
    }
}
