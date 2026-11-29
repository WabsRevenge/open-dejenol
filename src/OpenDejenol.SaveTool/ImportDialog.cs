using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Mordor.Core.Storage.Tool;

namespace OpenDejenol.SaveTool;

/// <summary>
/// Bring a character in from another world (docs/design/SAVES-0.2.md 10.2): another 0.2 world, a
/// converted folder or 0.1 saves (a folder or a zip), its characters listed with why one cannot come,
/// the name checked against this world's as it is typed, and the character written as a new log
/// (cause "edited in Save Tool", detail "brought in from another world: " and where from) after an event backup. Its id is kept unless this world has
/// it. Closes with the <see cref="EditResult"/>, or null.
/// </summary>
public sealed class ImportDialog : Window
{
    private readonly ToolWorld _world;
    internal TextBox SourceBox { get; }
    internal ListBox List { get; }
    internal TextBox NameBox { get; }
    internal TextBlock Verdict { get; }
    internal Button ImportButton { get; }

    public ImportDialog(ToolWorld world)
    {
        _world = world;
        Title = "Bring a character in";
        Width = 640;
        Height = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ToolApp.Dress(this);

        SourceBox = EditorUi.Box("", 380);
        var folder = ToolUi.Button("Folder...", async () => await Pick(folder: true));
        var zip = ToolUi.Button("Zip...", async () => await Pick(folder: false));
        var (panel, list) = EditorUi.Table<ImportCandidate>(new GridLength[] { new(140), new(1, GridUnitType.Star), new(1, GridUnitType.Star) }, new[] { "Id or file", "Name", "" },
            c => new Control[] { ToolUi.Text(c.Key, ToolPalette.Muted), ToolUi.Text(c.Name), ToolUi.Text(c.Problem ?? "can come", c.Ok ? ToolPalette.Green : ToolPalette.Maroon, wrap: true) });
        List = list;
        NameBox = EditorUi.Box("", 260);
        Verdict = ToolUi.Text("Choose the other world: a 0.2 saves folder, a converted folder, 0.1 saves, or a zip of one. It is only read.", ToolPalette.Muted, wrap: true);
        ImportButton = new Button { Content = "Bring in", IsDefault = true, MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center, IsEnabled = false };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };
        ImportButton.Click += (_, _) => Commit();
        cancel.Click += (_, _) => Close(null);
        SourceBox.LostFocus += (_, _) => Load();
        list.SelectionChanged += (_, _) => { if (list.SelectedItem is ImportCandidate c) NameBox.Text = c.Name; Update(); };
        NameBox.TextChanged += (_, _) => Update();

        var top = new StackPanel
        {
            Spacing = 8,
            Children =
            {
                EditorUi.Row(SourceBox, folder, zip),
            },
        };
        var foot = new StackPanel
        {
            Spacing = 8,
            Margin = new Thickness(0, 8, 0, 0),
            Children =
            {
                EditorUi.Labelled("Name here", NameBox, 90),
                Verdict,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { ImportButton, cancel } },
            },
        };
        var root = new DockPanel { Margin = new Thickness(16) };
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(foot, Dock.Bottom);
        top.Margin = new Thickness(0, 0, 0, 8);
        root.Children.Add(top);
        root.Children.Add(foot);
        root.Children.Add(panel);
        Content = root;
    }

    private async Task Pick(bool folder)
    {
        if (folder)
        {
            var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "The other world", AllowMultiple = false });
            if (picked.Count > 0 && picked[0].TryGetLocalPath() is string p) { SourceBox.Text = p; Load(); }
        }
        else
        {
            var picked = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "A zip of the other world",
                AllowMultiple = false,
                FileTypeFilter = new[] { new FilePickerFileType("Zip") { Patterns = new[] { "*.zip" } } },
            });
            if (picked.Count > 0 && picked[0].TryGetLocalPath() is string p) { SourceBox.Text = p; Load(); }
        }
    }

    /// <summary>The other world's characters listed.</summary>
    internal void Load()
    {
        string src = (SourceBox.Text ?? "").Trim();
        if (src.Length == 0) return;
        try
        {
            if (string.Equals(Path.GetFullPath(src).TrimEnd('\\', '/'), Path.GetFullPath(_world.Source).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
            {
                List.ItemsSource = null;
                EditorUi.Say(Verdict, "That is this world: choose another.", ToolPalette.Maroon);
                return;
            }
            var found = _world.ImportCandidates(src);
            List.ItemsSource = found;
            EditorUi.Say(Verdict, found.Count == 0 ? "There are no characters there." : $"{found.Count} character{(found.Count == 1 ? "" : "s")} there: choose one.", found.Count == 0 ? ToolPalette.Maroon : ToolPalette.Muted);
            if (found.Count > 0) List.SelectedIndex = 0;
        }
        catch (Exception e)
        {
            List.ItemsSource = null;
            EditorUi.Say(Verdict, "It could not be read: " + e.Message, ToolPalette.Maroon);
        }
    }

    internal void Update()
    {
        if (List.SelectedItem is not ImportCandidate c) { ImportButton.IsEnabled = false; return; }
        if (!c.Ok) { EditorUi.Say(Verdict, $"{c.Name} cannot come: {c.Problem}.", ToolPalette.Maroon); ImportButton.IsEnabled = false; return; }
        var check = _world.CheckName("", NameBox.Text ?? "");
        if (check.Ok) EditorUi.Say(Verdict, $"\"{check.Clean}\" is free in this world.", ToolPalette.Green);
        else EditorUi.Say(Verdict, check.Box.Text, ToolPalette.Maroon);
        ImportButton.IsEnabled = check.Ok && !_world.ReadOnly;
    }

    internal EditResult? Commit()
    {
        if (List.SelectedItem is not ImportCandidate c) return null;
        var r = _world.Import(c.From, c.Key, NameBox.Text);
        if (r.Ok) Close(r);
        else EditorUi.Say(Verdict, r.Text, ToolPalette.Maroon);
        return r;
    }
}
