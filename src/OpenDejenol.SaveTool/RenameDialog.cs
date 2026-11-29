using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Mordor.Core.Storage.Tool;

namespace OpenDejenol.SaveTool;

/// <summary>
/// Rename (docs/design/SAVES-0.2.md 10.2): the new name checked as it is typed - the name rules (6.1),
/// with the game's own refusal boxes' words, and every name in the world ignoring case (6.2), the
/// held-back characters' too. Rename is off while the name typed is the character's own, and the box
/// says nothing then. The new name also goes to the old one's exact matches in the Hall of Records and
/// the Library's finders, and to the guildmasters the character holds, always (the owner's call,
/// 2026-11-29: no option, no notes). The rename is one record appended to the character's log, cause
/// "edited in Save Tool", after an event backup. Closes with the <see cref="EditResult"/>, or null when cancelled.
/// </summary>
public sealed class RenameDialog : Window
{
    private readonly ToolWorld _world;
    private readonly ToolCharacter _character;

    internal TextBox NameBox { get; }
    internal TextBlock Verdict { get; }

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
            // the character's own name: nothing said, Rename off
            Verdict.Text = check.Unchanged ? "" : check.Box.Text;
            Verdict.Foreground = ToolPalette.Maroon;
        }
        RenameButton.IsEnabled = check.Ok && !_world.ReadOnly;
    }

    /// <summary>The rename made; the box stays up with the refusal when it is refused.</summary>
    internal EditResult Commit()
    {
        var r = _world.Rename(_character.Id, NameBox.Text ?? "", rewriteReferences: true);
        if (r.Ok) Close(r);
        else
        {
            Verdict.Text = r.Text;
            Verdict.Foreground = ToolPalette.Maroon;
        }
        return r;
    }
}
