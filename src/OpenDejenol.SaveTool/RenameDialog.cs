using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Mordor.Core.Storage.Tool;

namespace OpenDejenol.SaveTool;

/// <summary>
/// Rename (docs/design/SAVES-0.2.md 10.2): the new name checked as it is typed - the name rules (6.1),
/// with the game's own refusal boxes' words, and every name in the world ignoring case (6.2), the
/// held-back characters' too - and an option to give the new name to the old one's exact matches in
/// the Hall of Records and the Library's finders, and to the guildmasters the character holds. The
/// rename is one record appended to the character's log, cause "edited in Save Tool", after an
/// event backup. Closes with the <see cref="EditResult"/>, or null when cancelled.
/// </summary>
public sealed class RenameDialog : Window
{
    private readonly ToolWorld _world;
    private readonly ToolCharacter _character;

    internal TextBox NameBox { get; }
    internal TextBlock Verdict { get; }
    internal CheckBox Rewrite { get; }
    internal Button RenameButton { get; }
    internal Button CancelButton { get; }

    public RenameDialog(ToolWorld world, ToolCharacter character)
    {
        _world = world;
        _character = character;
        Title = "Rename " + character.Name;
        Width = 520;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ToolApp.Dress(this);

        NameBox = new TextBox { Text = character.Name, Background = ToolPalette.Field, Foreground = ToolPalette.Text, MaxLength = 200 };
        Verdict = ToolUi.Text("", ToolPalette.Muted, wrap: true);
        Verdict.MinHeight = 36;
        var refs = world.References(character.Id, character.Name);
        Rewrite = new CheckBox
        {
            IsChecked = refs.Total > 0,
            IsEnabled = refs.Total > 0,
            Foreground = ToolPalette.Text,
            Content = new TextBlock
            {
                Text = refs.Total > 0
                    ? $"Also give the new name to the old one's exact matches in the world's history, and to the guildmasters "
                      + $"{character.Name} holds: {refs}."
                    : $"\"{character.Name}\" is nowhere in the Hall of Records or among the Library's finders, and holds no guild: nothing else to rename.",
                TextWrapping = Avalonia.Media.TextWrapping.Wrap,
                Foreground = ToolPalette.Text,
            },
        };
        RenameButton = new Button { Content = "Rename", IsDefault = true, MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };
        CancelButton = new Button { Content = "Cancel", IsCancel = true, MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };
        RenameButton.Click += (_, _) => Commit();
        CancelButton.Click += (_, _) => Close(null);
        NameBox.TextChanged += (_, _) => Update();

        Content = new StackPanel
        {
            Margin = new Thickness(16),
            Spacing = 10,
            Children =
            {
                ToolUi.Text($"{character.Name}  ({character.Id})", ToolPalette.Navy, bold: true),
                ToolUi.Text("New name:"),
                NameBox,
                Verdict,
                Rewrite,
                ToolUi.Text("The rename is written as a new record in the character's log, after a backup of the world.", ToolPalette.Muted, wrap: true),
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { RenameButton, CancelButton } },
            },
        };
        Opened += (_, _) => { NameBox.Focus(); NameBox.SelectAll(); };
        Update();
    }

    /// <summary>The verdict on the name typed, and Rename on only for a name that may be taken.</summary>
    internal void Update()
    {
        var check = _world.CheckName(_character.Id, NameBox.Text ?? "");
        if (check.Ok)
        {
            Verdict.Text = $"\"{check.Clean}\" is free." + (check.Clean != (NameBox.Text ?? "") ? " (It is stored as shown: the spaces at its ends dropped, its letters in their composed form.)" : "");
            Verdict.Foreground = ToolPalette.Green;
        }
        else
        {
            Verdict.Text = check.Box.Text;
            Verdict.Foreground = check.Unchanged ? ToolPalette.Muted : ToolPalette.Maroon;
        }
        RenameButton.IsEnabled = check.Ok && !_world.ReadOnly;
    }

    /// <summary>The rename made; the box stays up with the refusal when it is refused.</summary>
    internal EditResult Commit()
    {
        var r = _world.Rename(_character.Id, NameBox.Text ?? "", Rewrite.IsChecked == true);
        if (r.Ok) Close(r);
        else
        {
            Verdict.Text = r.Text;
            Verdict.Foreground = ToolPalette.Maroon;
        }
        return r;
    }
}
