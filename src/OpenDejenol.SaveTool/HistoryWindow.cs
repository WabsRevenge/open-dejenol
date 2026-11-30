using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Mordor.Core.Storage.Tool;

namespace OpenDejenol.SaveTool;

/// <summary>
/// A character's history (docs/design/SAVES-0.2.md 10.2): every record of its log - seq, time, cause,
/// detail, version - and, for the one chosen, each field it changed with the old value and the new;
/// the character as-of that record; and "Show file", the log file shown in the system's file manager (to attach to a bug report, say). A corrupted log is
/// shown up to the record before the failing one, with why.
/// </summary>
public sealed class HistoryWindow : Window
{
    private static readonly GridLength[] Columns = { new(60), new(170), new(150), new(1, GridUnitType.Star) };

    private readonly ToolWorld _world;
    private readonly ToolCharacter _character;
    private readonly string _by;

    internal CharacterHistory History { get; }
    internal ListBox Records { get; }
    internal TextBlock Changes { get; }
    internal TextBlock Banner { get; }
    internal Button AsAtButton { get; }
    internal Button ShowFileButton { get; }
    internal Button RestoreButton { get; }
    /// <summary>Called after a record is restored, for the list behind the window to be read again.</summary>
    internal Action? Restored { get; set; }

    /// <summary>The warning before a character is restored to a record, in the owner's words (2026-11-29).</summary>
    internal const string RestoreWarning =
        "This will permanently revert this character to its state at this point in time. Unlike whole-world backup/restore, this is just affecting this singular character, "
        + "which can cause inconsistencies in the world (items and guild crests permanently disappearing from existence, guildmasters being in an inconsistent state, etc.) "
        + "It is recommended to use the full backup/restore functionality if possible";

    public HistoryWindow(ToolWorld world, ToolCharacter character, CharacterHistory history, string by)
    {
        _world = world;
        _character = character;
        _by = by;
        History = history;
        Title = $"History of {character.Name} ({character.Id})";
        Width = 920;
        Height = 600;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ToolApp.Dress(this);

        Banner = ToolUi.Text("", ToolPalette.Maroon, bold: true, wrap: true);
        if (!history.Ok) Banner.Text = $"The log is corrupted at {history.Corruption}. These are the records before it; the game neither loads nor writes this character.";
        else if (history.Torn != null) Banner.Text = $"The log's last line was cut short ({history.Torn.Reason}): it is not a record, and the game sets it aside at the next load.";
        Banner.IsVisible = !string.IsNullOrEmpty(Banner.Text);

        Records = new ListBox
        {
            Background = ToolPalette.List,
            Foreground = ToolPalette.Text,
            ItemsSource = history.Records.Reverse().ToList(),
            ItemTemplate = new FuncDataTemplate<HistoryRecord>((r, _) => r == null ? new TextBlock() : ToolUi.Row(Columns,
                ToolUi.Text(r.Seq.ToString(System.Globalization.CultureInfo.InvariantCulture), ToolPalette.Muted),
                ToolUi.Text(r.TimeText, ToolPalette.Muted),
                ToolUi.Text(CauseShown(r.Entry.Cause), r.Entry.Cause == ToolWorld.Cause ? ToolPalette.Navy : ToolPalette.Text, bold: r.Entry.Cause == ToolWorld.Cause),
                ToolUi.Text(r.Entry.Detail ?? "", ToolPalette.Text))),
        };
        Records.SelectionChanged += (_, _) => ShowChosen();
        var heading = ToolUi.Row(Columns,
            ToolUi.Text("Seq", ToolPalette.Caption, bold: true), ToolUi.Text("Time (UTC)", ToolPalette.Caption, bold: true),
            ToolUi.Text("Cause", ToolPalette.Caption, bold: true), ToolUi.Text("Detail", ToolPalette.Caption, bold: true));
        heading.Margin = new Thickness(12, 4, 12, 4);

        Changes = new TextBlock { FontFamily = ToolUi.Mono, FontSize = 12, Foreground = ToolPalette.Text, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        AsAtButton = ToolUi.Button("Show the character as-of this record", () => ShowAsAt());
        ShowFileButton = ToolUi.Button($"Show file ({Path.GetFileName(_character.File)})", async () => await ShowFile());
        RestoreButton = ToolUi.Button("Restore to this record...", async () => await Restore());

        var top = new DockPanel();
        DockPanel.SetDock(heading, Dock.Top);
        top.Children.Add(heading);
        top.Children.Add(new Border { BorderBrush = ToolPalette.Shadow, BorderThickness = new Thickness(1), Child = Records });
        var bottom = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(0, 8, 0, 0), Children = { AsAtButton, RestoreButton, ShowFileButton } };
        DockPanel.SetDock(buttons, Dock.Bottom);
        bottom.Children.Add(buttons);
        bottom.Children.Add(new Border
        {
            Background = ToolPalette.Well,
            BorderBrush = ToolPalette.Shadow,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(8),
            Child = new ScrollViewer { Content = Changes },
        });

        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,3*,2*"), Margin = new Thickness(12) };
        Grid.SetRow(Banner, 0);
        Grid.SetRow(top, 1);
        Grid.SetRow(bottom, 2);
        Banner.Margin = new Thickness(0, 0, 0, 8);
        grid.Children.Add(Banner);
        grid.Children.Add(top);
        grid.Children.Add(bottom);
        Content = grid;
        Records.SelectedIndex = 0;
        ShowChosen();
    }

    /// <summary>
    /// A record's cause as shown: the tool's own (<see cref="ToolWorld.Cause"/>) by the tool's name now,
    /// "edited in Game Editor"; the log keeps the stored phrase "edited in Save Tool" (SaveCause), which
    /// every record already written carries.
    /// </summary>
    internal static string CauseShown(string cause) => cause == ToolWorld.Cause ? "edited in Game Editor" : cause;

    internal HistoryRecord? Chosen => Records.SelectedItem as HistoryRecord;

    private void ShowChosen()
    {
        var r = Chosen;
        AsAtButton.IsEnabled = r != null;
        // the newest record is the character as it is: nothing to restore to
        RestoreButton.IsEnabled = r != null && !_world.ReadOnly && History.Ok && r.Seq != History.Records[^1].Seq
                                  && _character.Status is ToolCharacterStatus.Ok or ToolCharacterStatus.NameClash;
        if (r == null) { Changes.Text = History.Records.Count == 0 ? "No record could be read." : ""; return; }
        var e = r.Entry;
        var lines = new List<string>
        {
            $"seq {e.Seq}, {r.TimeText} UTC, {CauseShown(e.Cause)}{(e.Detail != null ? " (" + e.Detail + ")" : "")}"
            + (e.By != null ? $", written by {e.By}" : "") + (e.History != null ? $", the records before it in {e.History}" : ""),
            $"hash {e.Hash}, line {e.Line}",
            "",
        };
        lines.AddRange(r.Changes.Select(c => c.ToString()));
        Changes.Text = string.Join("\n", lines);
    }

    /// <summary>"Show the character as-of record N": the whole character after the chosen record.</summary>
    internal Window? ShowAsAt()
    {
        if (Chosen is not HistoryRecord r || History.StateText(r.Seq) is not string text) return null;
        var page = ToolUi.TextPage($"{_character.Name} as-of record {r.Seq}", text);
        page.Show(this);
        return page;
    }

    /// <summary>The character's log file, as "Show file" shows it: its path in full (the world keeps it relative to the folder).</summary>
    internal string LogFile => Path.GetFullPath(Path.Combine(_world.Source, _character.File));

    /// <summary>The warning and the changes it would make, then the restore when the player says so.</summary>
    private async Task Restore()
    {
        if (Chosen is not HistoryRecord r) return;
        var changes = _world.RestoreChanges(_character.Id, r.Seq, r.State, out var refusal);
        if (changes == null) { await ToolUi.Tell(this, refusal?.Title ?? "Sorry!", refusal?.Text ?? ""); return; }
        if (!await ToolUi.Ask(this, "Restore to this record", RestoreText(r.Seq, changes), "Restore", "Cancel")) return;
        var done = RestoreChosen();
        if (done is { Ok: false }) await ToolUi.Tell(this, done.Title, done.Text);
    }

    /// <summary>The box's words: the warning, then what changes, one field a line.</summary>
    internal string RestoreText(long seq, IEnumerable<string> changes) =>
        RestoreWarning + $"\n\nThese changes will be applied to {_character.Name} ({_character.Id}), as record {seq} holds it:\n" + string.Join("\n", changes.Select(c => "- " + c));

    /// <summary>The chosen record restored without the box (as the checks drive it); the window closes and the list behind is read again when it is.</summary>
    internal EditResult? RestoreChosen()
    {
        if (Chosen is not HistoryRecord r) return null;
        var done = _world.RestoreRecord(_character.Id, r.Seq, r.State);
        if (done.Ok) { Restored?.Invoke(); Close(); }
        return done;
    }

    private async Task ShowFile()
    {
        if (FileReveal.Show(LogFile) is string error) await ToolUi.Tell(this, "Show file", error);
    }
}
