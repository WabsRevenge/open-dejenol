using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Mordor.Core.Storage.Tool;

namespace OpenDejenol.SaveTool;

/// <summary>
/// Convert (docs/design/SAVES-0.2.md 10.3): the world open written out in another form, into an empty
/// folder; the source is only read. For 0.1 saves to 0.2, each character the 0.2 world cannot hold
/// under its name asks for a new name for the converted copy here, checked as it is typed. The
/// conversion itself is the converter's for the direction (<see cref="WorldConverters"/>,
/// <see cref="BuiltInConverters"/>): 0.1 to 0.2; 0.2 to 0.1 and to the original (said not yet tried in
/// the original game itself); the original's DATA to 0.2 and to 0.1. The game folder chosen in the
/// main window gives the tables the original's records and 0.1's races are read against.
///
/// With <c>importFrom</c> (the main window's Import...), the same box brings the original's DATA folder
/// there whole into the folder open, when it has no world yet (<see cref="ToolWorld.ImportOriginal"/>):
/// no target or destination to choose, the names asked for the same way.
/// </summary>
public sealed class ConvertDialog : Window
{
    private readonly ToolWorld _world;
    private readonly string _by;
    private readonly string? _importFrom;
    private readonly Dictionary<string, TextBox> _names = new(StringComparer.Ordinal);
    private readonly StackPanel _renames = new() { Spacing = 6 };

    internal ComboBox Target { get; }
    internal TextBox Destination { get; }
    internal TextBlock Verdict { get; }
    internal Button ConvertButton { get; }
    /// <summary>An import made: the original's saves are in the folder now.</summary>
    internal bool Imported { get; private set; }

    public ConvertDialog(ToolWorld world, string by, string? importFrom = null)
    {
        _world = world;
        _by = by;
        _importFrom = importFrom;
        Title = importFrom != null ? "Import " + importFrom : "Convert " + world.Source;
        Width = 620;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ToolApp.Dress(this);

        string from = From;
        var targets = importFrom != null ? new List<string> { SaveForms.V02 } : SaveForms.All.Where(t => t != from && WorldConverters.Find(from, t) != null).ToList();
        Target = new ComboBox { ItemsSource = targets, SelectedIndex = 0, MinWidth = 120, IsEnabled = importFrom == null };
        Destination = new TextBox { PlaceholderText = "an empty folder, or one that is not there yet", Background = ToolPalette.Field, Foreground = ToolPalette.Text };
        if (importFrom != null) { Destination.Text = world.Source; Destination.IsReadOnly = true; }
        var browse = ToolUi.Button("Browse...", async () => await PickDestination());
        browse.IsVisible = importFrom == null;
        Verdict = ToolUi.Text("", ToolPalette.Muted, wrap: true);
        ConvertButton = new Button { Content = importFrom != null ? "Import" : "Convert", IsDefault = true, MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };
        var close = new Button { Content = "Close", IsCancel = true, MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };
        ConvertButton.Click += (_, _) => Run();
        close.Click += (_, _) => Close();
        Destination.TextChanged += (_, _) => Update();
        Target.SelectionChanged += (_, _) => Update();

        var renames = _renames;
        if (importFrom == null && world.Kind == WorldKind.V01 && world.V01 != null)
        {
            var plan = V01Preflight.Build(world.V01, null);
            var needing = plan.NeedingRename.ToList();
            if (needing.Count > 0)
            {
                renames.Children.Add(ToolUi.Text("These characters need a new name in the converted copy (their 0.1 files keep theirs):", ToolPalette.Warning, wrap: true));
                foreach (var c in needing)
                {
                    var box = new TextBox { Text = c.Name, Background = ToolPalette.Field, Foreground = ToolPalette.Text };
                    box.TextChanged += (_, _) => Update();
                    _names[c.FileName] = box;
                    renames.Children.Add(ToolUi.Row(new[] { new GridLength(260), new GridLength(1, GridUnitType.Star) },
                        ToolUi.Text($"{c.FileName} ({c.Name})", ToolPalette.Text), box));
                }
            }
        }

        Content = new StackPanel
        {
            Margin = new Thickness(16),
            Spacing = 10,
            Children =
            {
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { ToolUi.Text($"From {from} to"), Target } },
                ToolUi.Text("Into:"),
                new DockPanel { Children = { browse, Destination } },
                renames,
                Verdict,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { ConvertButton, close } },
            },
        };
        DockPanel.SetDock(browse, Dock.Right);
        Update();
    }

    private string From => _importFrom != null ? SaveForms.Original : _world.Kind switch { WorldKind.V01 => SaveForms.V01, WorldKind.Original => SaveForms.Original, _ => SaveForms.V02 };

    /// <summary>The game folder the tables are read from: the one chosen in the main window, else the one the tool was given.</summary>
    private string? GameDir => _world.GameData?.Folder ?? _world.Options.GameDir;
    private string To => Target.SelectedItem as string ?? SaveForms.V02;

    private Dictionary<string, string> Renames() =>
        _names.ToDictionary(kv => kv.Key, kv => kv.Value.Text ?? "", StringComparer.Ordinal);

    /// <summary>What stands in the way, said; Convert on only when nothing does.</summary>
    internal string? Update()
    {
        string? why = null;
        string dest = Destination.Text?.Trim() ?? "";
        if (_importFrom != null)
        {
            why = _world.ImportRefusal();
            Verdict.Text = why ?? "Ready to import the original's saves into this folder. The DATA folder is only read.";
            Verdict.Foreground = why == null ? ToolPalette.Green : ToolPalette.Maroon;
            ConvertButton.IsEnabled = why == null;
            return why;
        }
        if (_world.Kind == WorldKind.V01 && _world.V01 == null) why = "The 0.1 characters could not be read: " + _world.V01Error;
        else if (dest.Length == 0) why = "Choose an empty folder to write the converted saves into.";
        else if (File.Exists(dest) || (Directory.Exists(dest) && Directory.EnumerateFileSystemEntries(dest).Any())) why = "That folder is not empty: a conversion never writes over anything.";
        else if (_world.Kind == WorldKind.V01 && To == SaveForms.V02)
        {
            var plan = V01Preflight.Build(_world.V01!, Renames());
            var still = plan.NeedingRename.ToList();
            if (still.Count > 0) why = string.Join("\n", still.Select(c => $"{c.FileName}: {string.Join("; ", c.Reasons)}"));
        }
        Verdict.Text = why ?? $"Ready to convert to {To}. The source is only read."
                       + (To == SaveForms.Original ? "\n" + BuiltInConverters.OriginalUnverified : "");
        Verdict.Foreground = why == null ? ToolPalette.Green : ToolPalette.Maroon;
        ConvertButton.IsEnabled = why == null;
        return why;
    }

    /// <summary>A box for each character the target needs a new name for, beside the ones already asked.</summary>
    private void AskNames(IReadOnlyList<NeededRename> needed)
    {
        if (_names.Count == 0)
            _renames.Children.Add(ToolUi.Text("These characters need a new name in the converted copy:", ToolPalette.Warning, wrap: true));
        foreach (var n in needed.Where(n => !_names.ContainsKey(n.Key)))
        {
            var box = new TextBox { Text = n.Name, Background = ToolPalette.Field, Foreground = ToolPalette.Text };
            _names[n.Key] = box;
            _renames.Children.Add(ToolUi.Row(new[] { new GridLength(260), new GridLength(1, GridUnitType.Star) },
                ToolUi.Text($"{n.Key} ({n.Name})", ToolPalette.Text), box));
        }
    }

    private async Task PickDestination()
    {
        var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Convert into", AllowMultiple = false });
        if (picked.Count > 0 && picked[0].TryGetLocalPath() is string path) Destination.Text = path;
    }

    /// <summary>The conversion, through the converter this build has for the direction; what came of it, said.</summary>
    internal ConvertOutcome Run()
    {
        if (Update() != null) return new ConvertOutcome { Status = ConvertStatus.SourceUnreadable, Error = Verdict.Text };
        var converter = WorldConverters.Find(From, To);
        ConvertOutcome outcome = _importFrom != null ? _world.ImportOriginal(_importFrom, Renames(), _by)
            : converter == null
            ? new ConvertOutcome { Status = ConvertStatus.SourceUnreadable, Error = $"There is no conversion from {From} to {To}. Nothing was written." }
            : converter.Convert(new ConvertRequest
            {
                From = From, To = To, Source = _world.Source, Destination = Destination.Text!.Trim(), GameDir = GameDir, Renames = Renames(), By = _by,
            });
        Imported |= _importFrom != null && outcome.Status == ConvertStatus.Done;
        Verdict.Text = outcome.Status == ConvertStatus.Done
            ? (_importFrom != null ? "Imported, and read back equal to the original's saves. " : "Converted, and read back equal to the source. ") + string.Join(" ", outcome.Report)
            : outcome.Error ?? outcome.Status.ToString();
        if (Imported) ConvertButton.IsEnabled = false;
        // the target cannot hold some names (0.2 to 0.1 or the original, the original's to 0.2): a box for
        // each new name, and Convert again
        if (outcome.Status == ConvertStatus.RenamesNeeded && outcome.Renames.Count > 0)
        {
            AskNames(outcome.Renames);
            Verdict.Text = "These characters need a new name in the converted copy (the source keeps theirs): "
                           + string.Join("; ", outcome.Renames.Select(n => $"{n.Key} \"{n.Name}\": {n.Why}"));
        }
        Verdict.Foreground = outcome.Status == ConvertStatus.Done ? ToolPalette.Green : ToolPalette.Maroon;
        return outcome;
    }
}
