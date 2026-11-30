using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace OpenDejenol.SaveTool;

/// <summary>The tool's small pieces: text in a role's ink, its buttons, a box that says something, a page of text.</summary>
internal static class ToolUi
{
    public static readonly FontFamily Mono = new("Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono, Courier New");

    /// <summary>What the window says to a zip: it opens folders only (the owner's call, 2026-11-29; odj-save still reads zips).</summary>
    public const string ZipRefusedText = "That is a zip file. Extract it to a folder first, then open the folder.";

    /// <summary><see cref="ZipRefusedText"/> when <paramref name="path"/> is a file rather than a folder (a zip, or anything else); else null.</summary>
    public static string? ZipRefused(string path) => File.Exists(path) ? ZipRefusedText : null;

    public static TextBlock Text(string text, IBrush? ink = null, bool bold = false, double size = 13, bool wrap = false) => new()
    {
        Text = text,
        Foreground = ink ?? ToolPalette.Text,
        FontWeight = bold ? FontWeight.Bold : FontWeight.Normal,
        FontSize = size,
        TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
        TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis,
        VerticalAlignment = VerticalAlignment.Center,
    };

    public static Button Button(string text, Action click)
    {
        var b = new Button { Content = text, Margin = new Thickness(0, 0, 6, 0), MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };
        b.Click += (_, _) => click();
        return b;
    }

    /// <summary>A box with a title, its text and OK, over <paramref name="owner"/>.</summary>
    public static Task Tell(Window owner, string title, string text)
    {
        var w = new Window { Title = title, Width = 460, SizeToContent = SizeToContent.Height, CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        ToolApp.Dress(w);
        var ok = new Button { Content = "OK", IsDefault = true, IsCancel = true, MinWidth = 80, HorizontalAlignment = HorizontalAlignment.Right, HorizontalContentAlignment = HorizontalAlignment.Center };
        ok.Click += (_, _) => w.Close();
        w.Content = new StackPanel
        {
            Margin = new Thickness(16),
            Spacing = 14,
            Children = { Text(text, wrap: true), ok },
        };
        return w.ShowDialog(owner);
    }

    /// <summary>A box of several choices, the first the default and the last the cancel; the number of the one pressed (the last when closed).</summary>
    public static async Task<int> Choose(Window owner, string title, string text, params string[] choices)
    {
        var w = new Window { Title = title, Width = 460, SizeToContent = SizeToContent.Height, CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        ToolApp.Dress(w);
        int chosen = choices.Length - 1;
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        for (int i = 0; i < choices.Length; i++)
        {
            int n = i;
            var b = new Button { Content = choices[i], IsDefault = i == 0, IsCancel = i == choices.Length - 1, MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center };
            b.Click += (_, _) => { chosen = n; w.Close(); };
            row.Children.Add(b);
        }
        w.Content = new StackPanel { Margin = new Thickness(16), Spacing = 14, Children = { Text(text, wrap: true), row } };
        await w.ShowDialog(owner);
        return chosen;
    }

    /// <summary>A Yes / No box; true for Yes.</summary>
    public static Task<bool> Ask(Window owner, string title, string text, string yes = "Yes", string no = "No")
    {
        var w = new Window { Title = title, Width = 460, SizeToContent = SizeToContent.Height, CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        ToolApp.Dress(w);
        var y = new Button { Content = yes, IsDefault = true, MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center };
        var n = new Button { Content = no, IsCancel = true, MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center };
        y.Click += (_, _) => w.Close(true);
        n.Click += (_, _) => w.Close(false);
        w.Content = new StackPanel
        {
            Margin = new Thickness(16),
            Spacing = 14,
            Children =
            {
                // a long list (an edit's every change) scrolls rather than run off the screen
                new ScrollViewer { MaxHeight = 420, Content = Text(text, wrap: true) },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { y, n } },
            },
        };
        return w.ShowDialog<bool>(owner);
    }

    /// <summary>A page of text, read-only and selectable, in the fixed-width face: a character as-of a record.</summary>
    public static Window TextPage(string title, string text)
    {
        var w = new Window { Title = title, Width = 640, Height = 560, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        ToolApp.Dress(w);
        w.Content = new TextBox
        {
            Text = text,
            IsReadOnly = true,
            AcceptsReturn = true,
            FontFamily = Mono,
            FontSize = 12,
            Background = ToolPalette.List,
            Foreground = ToolPalette.Text,
            Margin = new Thickness(8),
            TextWrapping = TextWrapping.NoWrap,
        };
        return w;
    }

    /// <summary>A row of cells at fixed widths (a star width for one), for a list's lines and its heading.</summary>
    public static Grid Row(GridLength[] widths, params Control[] cells)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions() };
        foreach (var w in widths) g.ColumnDefinitions.Add(new ColumnDefinition(w));
        for (int i = 0; i < cells.Length; i++)
        {
            Grid.SetColumn(cells[i], i);
            cells[i].Margin = new Thickness(0, 0, 8, 0);
            g.Children.Add(cells[i]);
        }
        return g;
    }
}
