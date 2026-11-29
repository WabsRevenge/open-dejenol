using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Mordor.Core.Storage;
using Mordor.Core.Storage.Tool;

namespace OpenDejenol.SaveTool;

/// <summary>
/// Rename (docs/design/SAVES-0.2.md 10.2): the new name checked as it is typed - the name rules (6.1),
/// with the game's own refusal boxes' words, and every name in the world ignoring case (6.2), the
/// held-back characters' too. Rename is off while the name typed is the character's own, and the box
/// says nothing then. The new name also goes to the old one's exact matches in the Hall of Records and
/// the Library's finders, and to the guildmasters the character holds, always (the owner's call,
/// 2026-11-29: no option, no notes). The rename is one record appended to the character's log, cause
/// "edited in Save Tool", after an event backup.
///
/// With <c>upgrade</c>, the same box upgrades a 0.1 character (<see cref="ToolWorld.Upgrade"/>): the name
/// box is shown, with the same check, only when its own name needs a new one, and the warning that its
/// file was shared with a mod's or the world's file when it was (<see cref="Converter.SharedWarning"/>).
/// Closes with the <see cref="EditResult"/>, or null when cancelled.
/// </summary>
public sealed class RenameDialog : Window
{
    private readonly ToolWorld _world;
    private readonly ToolCharacter _character;
    private readonly bool _upgrade;
    private readonly bool _askName;

    internal TextBox NameBox { get; }
    private TextBlock NameLabel { get; }
    internal TextBlock Verdict { get; }
    /// <summary>The shared-file warning of an upgrade; empty and hidden when there is none.</summary>
    internal TextBlock Warning { get; }

    internal Button RenameButton { get; }
    internal Button CancelButton { get; }

    public RenameDialog(ToolWorld world, ToolCharacter character, bool upgrade = false)
    {
        _world = world;
        _character = character;
        _upgrade = upgrade;
        _askName = !upgrade || !world.CheckName(character.Id, character.Name).Ok;
        Title = (upgrade ? "Upgrade " : "Rename ") + character.Name;
        Width = 520;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ToolApp.Dress(this);

        NameBox = new TextBox { Text = character.Name, Background = ToolPalette.Field, Foreground = ToolPalette.Text, MaxLength = 200, IsVisible = _askName };
        NameLabel = ToolUi.Text("New name:");
        NameLabel.IsVisible = _askName;
        Verdict = ToolUi.Text("", ToolPalette.Muted, wrap: true);
        Verdict.MinHeight = _askName ? 36 : 0;
        string? warning = upgrade ? Converter.SharedWarning(character.File) : null;
        Warning = ToolUi.Text(warning == null ? "" : char.ToUpperInvariant(warning[0]) + warning[1..] + ".", ToolPalette.Maroon, wrap: true);
        Warning.IsVisible = warning != null;

        RenameButton = new Button { Content = upgrade ? "Upgrade" : "Rename", IsDefault = true, MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };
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
                Warning,
                NameLabel,
                NameBox,
                Verdict,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { RenameButton, CancelButton } },
            },
        };
        Opened += (_, _) => { if (_askName) { NameBox.Focus(); NameBox.SelectAll(); } else RenameButton.Focus(); };
        Update();
    }

    /// <summary>The verdict on the name typed, and the button on only for a name that may be taken (always, for an upgrade that asks none).</summary>
    internal void Update()
    {
        if (!_askName)
        {
            Verdict.Text = "";
            RenameButton.IsEnabled = !_world.ReadOnly;
            return;
        }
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

    /// <summary>The rename (or upgrade) made; the box stays up with the refusal when it is refused.</summary>
    internal EditResult Commit()
    {
        var r = _upgrade
            ? _world.Upgrade(_character.Id, _askName ? NameBox.Text ?? "" : null)
            : _world.Rename(_character.Id, NameBox.Text ?? "", rewriteReferences: true);
        if (r.Ok) Close(r);
        else
        {
            Verdict.Text = r.Text;
            Verdict.Foreground = ToolPalette.Maroon;
        }
        return r;
    }
}
