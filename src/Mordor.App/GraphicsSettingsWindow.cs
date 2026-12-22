using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace Mordor.App;

internal sealed class GraphicsSettingsWindow : Window
{
    private readonly ComboBox _packs;
    private readonly TextBlock _status;
    private bool _refreshingPacks;
    private readonly Button _import;

    public GraphicsSettingsWindow()
    {
        Title = "Graphics Settings";
        SizeToContent = SizeToContent.WidthAndHeight;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Palette.Window;
        FontFamily = new FontFamily("Cascadia Mono, Consolas, monospace");
        _status = new TextBlock { Foreground = Palette.Muted, TextWrapping = TextWrapping.Wrap, MaxWidth = 420 };

        _packs = new ComboBox { MinWidth = 240 };
        _packs.SelectionChanged += (_, _) =>
        {
            if (_refreshingPacks || _packs.SelectedItem is not string label) return;
            try
            {
                MonsterGraphics.Select("monsters_" + label);
                _status.Text = "Loaded graphics pack: " + label;
            }
            catch (Exception ex)
            {
                CrashLog.Note("graphics settings: selecting monster pack failed - " + ex.Message);
                _status.Text = "Could not load that graphics pack: " + ex.Message;
                RefreshPacks();
            }
        };
        var largeMonsters = new CheckBox
        {
            Content = "Use large monsters",
            IsChecked = MonsterGraphics.UseLargeMonsters,
            Foreground = Palette.Text,
            FontSize = 12,
        };
        ToolTip.SetTip(largeMonsters, "Uses portrait slots up to 96x96 in the dungeon. Takes effect the next time the dungeon view opens.");
        largeMonsters.IsCheckedChanged += (_, _) =>
        {
            if (largeMonsters.IsChecked is not bool enabled || enabled == MonsterGraphics.UseLargeMonsters) return;
            try
            {
                MonsterGraphics.SetUseLargeMonsters(enabled);
                _status.Text = enabled
                    ? "Large monsters enabled. Reopen the dungeon view to apply the layout."
                    : "Large monsters disabled. Reopen the dungeon view to restore the standard layout.";
            }
            catch (Exception ex)
            {
                CrashLog.Note("graphics settings: saving large monster setting failed - " + ex.Message);
                _status.Text = "Could not save the large monster setting: " + ex.Message;
                largeMonsters.IsChecked = MonsterGraphics.UseLargeMonsters;
            }
        };

        _import = new Button { Content = "_Import Graphics...", HorizontalAlignment = HorizontalAlignment.Left };
        _import.Click += async (_, _) => await Import();

        var close = new Button { Content = "_Close", IsDefault = true, IsCancel = true, Width = 100, HorizontalAlignment = HorizontalAlignment.Right };
        close.Click += (_, _) => Close();

        Content = new Border
        {
            Padding = new Avalonia.Thickness(18),
            Child = new StackPanel
            {
                Spacing = 12,
                Children =
                {
                    new TextBlock { Text = "Graphics pack", Foreground = Palette.Text },
                    _packs,
                    new TextBlock
                    {
                        Text = "Choose an installed monsters_[name] folder, or import a ZIP of monster and maze PNG or JPG images "
                            + "(01 through 90 and encounter icons are optional; maze_overlays and maze_corridor can replace the maze sheets). "
                            + "Missing images use the built-in art. ZIP imports get a folder name. "
                            + "MG11.DLL imports are also supported.",
                        Foreground = Palette.Muted, TextWrapping = TextWrapping.Wrap, MaxWidth = 420,
                    },
                    largeMonsters,
                    _import,
                    _status,
                    close,
                },
            },
        };
        RefreshPacks();
    }

    private void RefreshPacks()
    {
        try
        {
            string selected = MonsterGraphics.SelectedName["monsters_".Length..];
            string[] names = MonsterGraphics.PackNames()
                .Select(name => name["monsters_".Length..])
                .ToArray();
            _refreshingPacks = true;
            try
            {
                _packs.ItemsSource = names;
                _packs.SelectedItem = names.FirstOrDefault(name => string.Equals(name, selected, StringComparison.OrdinalIgnoreCase));
            }
            finally { _refreshingPacks = false; }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashLog.Note("graphics settings: listing packs failed - " + ex.Message);
            _status.Text = "Could not list graphics packs: " + ex.Message;
        }
    }

    private async Task<string?> AskPackName()
    {
        string? answer = null;
        var name = new TextBox { Width = 260, MaxLength = 40 };
        var ok = new Button { Content = "_Import", IsDefault = true };
        var cancel = new Button { Content = "_Cancel", IsCancel = true };
        var dialog = new Window
        {
            Title = "Name Graphics Pack",
            SizeToContent = SizeToContent.WidthAndHeight,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
            Background = Palette.Window,
            FontFamily = FontFamily,
            Content = new Border
            {
                Padding = new Avalonia.Thickness(16),
                Child = new StackPanel
                {
                    Spacing = 10,
                    Children =
                    {
                        new TextBlock
                        {
                            Text = "Enter a folder name suffix. The pack will be stored as monsters_[name]. "
                                + "Use letters, numbers, underscores, or hyphens; 'default' is reserved.",
                            Foreground = Palette.Text,
                            TextWrapping = TextWrapping.Wrap,
                            MaxWidth = 340,
                        },
                        name,
                        new StackPanel
                        {
                            Orientation = Orientation.Horizontal,
                            Spacing = 8,
                            HorizontalAlignment = HorizontalAlignment.Right,
                            Children = { ok, cancel },
                        },
                    },
                },
            },
        };
        ok.Click += (_, _) => { answer = name.Text?.Trim(); dialog.Close(); };
        cancel.Click += (_, _) => dialog.Close();
        dialog.Opened += (_, _) => name.Focus();
        await OriginalBox.ShowOver(dialog, this);
        return string.IsNullOrWhiteSpace(answer) ? null : answer;
    }

    private async Task Import()
    {
        _import.IsEnabled = false;
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Import a monster graphics pack",
                AllowMultiple = false,
                FileTypeFilter = new[]
                {
                    new FilePickerFileType("Graphics pack ZIP or MG11.DLL") { Patterns = new[] { "*.zip", "*.dll" } },
                },
            });
            if (files.Count == 0) return;
            string? path = files[0].TryGetLocalPath();
            if (path == null)
            {
                _status.Text = "The selected file is not available as a local file.";
                return;
            }

            string directory;
            string? packName = null;
            if (string.Equals(Path.GetExtension(path), ".zip", StringComparison.OrdinalIgnoreCase))
            {
                packName = await AskPackName();
                if (packName == null) return;
                _status.Text = "Importing graphics pack...";
                directory = await Task.Run(() => MonsterGraphics.ImportZip(path, packName));
                MonsterGraphics.SelectImported(packName, directory);
            }
            else
            {
                _status.Text = "Importing graphics from MG11.DLL...";
                directory = await Task.Run(() => MonsterGraphics.Import(path));
                MonsterGraphics.SelectImported(directory);
            }
            RefreshPacks();
            _status.Text = "Imported and loaded graphics from " + Path.GetFileName(path) + " to " + directory + ".";
        }
        catch (Exception ex)
        {
            CrashLog.Note("graphics settings: importing a graphics pack failed - " + ex.Message);
            _status.Text = "Could not import graphics: " + ex.Message;
        }
        finally
        {
            _import.IsEnabled = true;
        }
    }
}
