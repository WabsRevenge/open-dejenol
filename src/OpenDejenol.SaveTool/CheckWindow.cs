using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Mordor.Core.Storage.Tool;

namespace OpenDejenol.SaveTool;

/// <summary>What the check found (docs/design/SAVES-0.2.md 10.3, <c>odj-save check</c>): names, ids, checksums, logs, references.</summary>
public sealed class CheckWindow : Window
{
    private static readonly GridLength[] Columns = { new(80), new(90), new(260), new(1, GridUnitType.Star) };

    internal ListBox Findings { get; }
    internal TextBlock Summary { get; }

    public CheckWindow(ToolWorld world, CheckReport report)
    {
        Title = "Check: " + world.Source;
        Width = 900;
        Height = 480;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ToolApp.Dress(this);
        Summary = ToolUi.Text(report.Unreadable != null ? "It could not be read: " + report.Unreadable
            : report.HasProblems ? $"{report.Problems} problem{(report.Problems == 1 ? "" : "s")} found in {report.Characters} character files and the world's files."
            : $"No problems found in {report.Characters} character files and the world's files.",
            report.HasProblems || report.Unreadable != null ? ToolPalette.Maroon : ToolPalette.Green, bold: true, wrap: true);
        Findings = new ListBox
        {
            Background = ToolPalette.List,
            Foreground = ToolPalette.Text,
            ItemsSource = report.Findings,
            ItemTemplate = new FuncDataTemplate<CheckFinding>((f, _) => f == null ? new TextBlock() : ToolUi.Row(Columns,
                ToolUi.Text(f.Level == FindingLevel.Problem ? "problem" : "note", f.Level == FindingLevel.Problem ? ToolPalette.Maroon : ToolPalette.Muted, bold: f.Level == FindingLevel.Problem),
                ToolUi.Text(f.Area, ToolPalette.Muted),
                ToolUi.Text(f.Subject),
                ToolUi.Text(f.Text, wrap: true))),
        };
        var root = new DockPanel { Margin = new Thickness(12) };
        DockPanel.SetDock(Summary, Dock.Top);
        Summary.Margin = new Thickness(0, 0, 0, 8);
        root.Children.Add(Summary);
        root.Children.Add(new Border { BorderBrush = ToolPalette.Shadow, BorderThickness = new Thickness(1), Child = Findings });
        Content = root;
    }
}
