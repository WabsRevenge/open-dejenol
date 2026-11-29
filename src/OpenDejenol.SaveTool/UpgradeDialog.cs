using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Mordor.Core.Storage;
using Mordor.Core.Storage.Tool;

namespace OpenDejenol.SaveTool;

/// <summary>
/// Upgrade a 0.1 character (<see cref="ToolWorld.Upgrade"/>): a name box, checked as it is typed against
/// the name rules (6.1, the game's own refusal boxes' words) and every name in the world ignoring case
/// (6.2), shown only when its own name needs a new one; and the warning that its file was shared with a
/// mod's or the world's file when it was (<see cref="Converter.SharedWarning"/>). Closes with the
/// <see cref="EditResult"/>, or null when cancelled. (A 0.2 character is renamed in the editor's name box.)
/// </summary>
public sealed class UpgradeDialog : Window
{
    private readonly ToolWorld _world;
    private readonly ToolCharacter _character;
    private readonly bool _askName;

    internal TextBox NameBox { get; }
    internal TextBlock Verdict { get; }
    /// <summary>The shared-file warning; empty and hidden when there is none.</summary>
    internal TextBlock Warning { get; }

    internal Button UpgradeButton { get; }
    internal Button CancelButton { get; }

    public UpgradeDialog(ToolWorld world, ToolCharacter character)
    {
        _world = world;
        _character = character;
        _askName = !world.CheckName(character.Id, character.Name).Ok;
        Title = "Upgrade " + character.Name;
        Width = 520;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ToolApp.Dress(this);

        NameBox = new TextBox { Text = character.Name, Background = ToolPalette.Field, Foreground = ToolPalette.Text, MaxLength = 200, IsVisible = _askName };
        var nameLabel = ToolUi.Text("New name:");
        nameLabel.IsVisible = _askName;
        Verdict = ToolUi.Text("", ToolPalette.Muted, wrap: true);
        Verdict.MinHeight = _askName ? 36 : 0;
        string? warning = Converter.SharedWarning(character.File);
        Warning = ToolUi.Text(warning == null ? "" : char.ToUpperInvariant(warning[0]) + warning[1..] + ".", ToolPalette.Maroon, wrap: true);
        Warning.IsVisible = warning != null;

        UpgradeButton = new Button { Content = "Upgrade", IsDefault = true, MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };
        CancelButton = new Button { Content = "Cancel", IsCancel = true, MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };
        UpgradeButton.Click += (_, _) => Commit();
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
                nameLabel,
                NameBox,
                Verdict,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { UpgradeButton, CancelButton } },
            },
        };
        Opened += (_, _) => { if (_askName) { NameBox.Focus(); NameBox.SelectAll(); } else UpgradeButton.Focus(); };
        Update();
    }

    /// <summary>The verdict on the name typed, and Upgrade on only for a name that may be taken (always, when none is asked).</summary>
    internal void Update()
    {
        if (!_askName)
        {
            Verdict.Text = "";
            UpgradeButton.IsEnabled = !_world.ReadOnly;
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
            Verdict.Text = check.Box.Text;
            Verdict.Foreground = ToolPalette.Maroon;
        }
        UpgradeButton.IsEnabled = check.Ok && !_world.ReadOnly;
    }

    /// <summary>The upgrade made; the box stays up with the refusal when it is refused.</summary>
    internal EditResult Commit()
    {
        var r = _world.Upgrade(_character.Id, _askName ? NameBox.Text ?? "" : null);
        if (r.Ok) Close(r);
        else
        {
            Verdict.Text = r.Text;
            Verdict.Foreground = ToolPalette.Maroon;
        }
        return r;
    }
}
