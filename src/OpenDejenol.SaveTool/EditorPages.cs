using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Mordor.Core.Storage.Tool;

namespace OpenDejenol.SaveTool;

/// <summary>
/// The editor's pages beside Characters (docs/design/SAVES-0.2.md 10.2; docs/SAVE_TOOL.md, "The
/// editor"): Parties, World, Mods and Backups, each made for a 0.2 world through
/// <see cref="ToolPages.Extra"/>. Every change goes through the world (<see cref="ToolWorld"/>):
/// the file written by its codec (no backup taken); a refusal is said on the page's verdict line.
/// </summary>
public static class EditorPages
{
    private static bool _registered;

    /// <summary>The pages put in <see cref="ToolPages.Extra"/>, once.</summary>
    public static void Register()
    {
        if (_registered) return;
        _registered = true;
        ToolPages.Extra.Add(w => w.Kind == WorldKind.V02 ? new TabItem { Header = "Parties", Content = Padded(new PartiesPage(w)) } : null);
        ToolPages.Extra.Add(w => w.Kind == WorldKind.V02 ? new TabItem { Header = "World", Content = Padded(new WorldPage(w)) } : null);
        ToolPages.Extra.Add(w => w.Kind == WorldKind.V02 ? new TabItem { Header = "Mods", Content = Padded(new ModsPage(w)) } : null);
        ToolPages.Extra.Add(w => w.Kind == WorldKind.V02 && w.IsFolder ? new TabItem { Header = "Backups", Content = Padded(new BackupsPage(w)) } : null);
    }

    internal static Border Padded(Control c) => new() { Padding = new Thickness(4, 8, 4, 4), Child = c };

    /// <summary>The verdict line at a page's foot.</summary>
    internal static TextBlock Verdict(string text) => ToolUi.Text(text, ToolPalette.Muted, wrap: true);
}

/// <summary>Parties (10.2): each leader's remembered party and its members; set a party's members, or forget it.</summary>
public sealed class PartiesPage : DockPanel
{
    private readonly ToolWorld _world;
    internal ListBox List { get; }
    internal ComboBox Leader { get; }
    internal ComboBox[] Members { get; } = new ComboBox[3];
    internal TextBlock Verdict { get; }

    private sealed record Choice(string? Id, string Name);

    public PartiesPage(ToolWorld world)
    {
        _world = world;
        var (panel, list) = EditorUi.Table<PartyView>(new GridLength[] { new(200), new(1, GridUnitType.Star) }, new[] { "Leader", "Members" },
            p => new Control[] { ToolUi.Text(p.LeaderName), ToolUi.Text(p.Members.Count == 0 ? "(nobody else)" : string.Join(", ", p.Members.Select(m => m.Name)), wrap: true) });
        List = list;
        var people = world.Characters.Where(c => c.HoldsName && c.State != null).Select(c => new Choice(c.Id, $"{c.Name}  ({c.Id})")).ToList();
        var withNone = new[] { new Choice(null, "(nobody)") }.Concat(people).ToList();
        Leader = EditorUi.Combo(people, c => c.Name, 240);
        for (int i = 0; i < 3; i++) Members[i] = EditorUi.Combo(withNone, c => c.Name, 240);
        Verdict = EditorPages.Verdict("A party remembered by its leader is brought back when the leader is loaded (the autoload). Pick a row to change it, or a leader to give one.");
        list.SelectionChanged += (_, _) =>
        {
            if (list.SelectedItem is not PartyView p) return;
            Leader.SelectedItem = people.FirstOrDefault(c => c.Id == p.Leader);
            for (int i = 0; i < 3; i++) Members[i].SelectedItem = i < p.Members.Count ? withNone.FirstOrDefault(c => c.Id == p.Members[i].Id) : withNone[0];
        };
        var save = ToolUi.Button("Save party", () => Save());
        var forget = ToolUi.Button("Forget party", () => Forget());
        save.IsEnabled = forget.IsEnabled = !world.ReadOnly;
        var side = new StackPanel
        {
            Spacing = 8,
            Children =
            {
                EditorUi.Labelled("Leader", Leader, 80),
                EditorUi.Labelled("Member", Members[0], 80), EditorUi.Labelled("Member", Members[1], 80), EditorUi.Labelled("Member", Members[2], 80),
                EditorUi.Row(save, forget),
            },
        };
        var top = new DockPanel();
        side.Margin = new Thickness(10, 0, 0, 0);
        DockPanel.SetDock(side, Dock.Right);
        top.Children.Add(side);
        top.Children.Add(panel);
        Verdict.Margin = new Thickness(0, 8, 0, 0);
        SetDock(Verdict, Dock.Bottom);
        Children.Add(Verdict);
        Children.Add(top);
        Refill();
    }

    private void Refill()
    {
        var parties = _world.Parties(out string? error);
        List.ItemsSource = parties;
        if (error != null) EditorUi.Say(Verdict, error, ToolPalette.Maroon);
        if (parties.Count > 0) List.SelectedIndex = 0;
    }

    internal EditResult? Save()
    {
        if (Leader.SelectedItem is not Choice { Id: string leader }) { EditorUi.Say(Verdict, "Pick the leader first.", ToolPalette.Maroon); return null; }
        var members = Members.Select(m => (m.SelectedItem as Choice)?.Id).OfType<string>().ToList();
        var r = _world.SetParty(leader, members);
        EditorUi.Say(Verdict, r, "The party is saved.");
        if (r.Ok) Refill();
        return r;
    }

    internal EditResult? Forget()
    {
        if (Leader.SelectedItem is not Choice { Id: string leader }) return null;
        var r = _world.ForgetParty(leader);
        EditorUi.Say(Verdict, r, "The party is forgotten.");
        if (r.Ok) Refill();
        return r;
    }
}

/// <summary>Mods (10.2): each <c>mods/&lt;id&gt;/</c> folder's files, and the chosen one's text, read only.</summary>
public sealed class ModsPage : DockPanel
{
    internal ListBox List { get; }
    internal TextBox Raw { get; }

    public ModsPage(ToolWorld world)
    {
        var (panel, list) = EditorUi.Table<ModFile>(new GridLength[] { new(110), new(1, GridUnitType.Star), new(70) }, new[] { "Mod", "File", "Bytes" },
            f => new Control[] { ToolUi.Text(f.Mod, ToolPalette.Navy), ToolUi.Text(f.Path[(Mordor.Core.SaveFolder.ModsName.Length + 1)..]), ToolUi.Text(EditorUi.N(f.Size), ToolPalette.Muted) });
        List = list;
        var files = world.ModFiles();
        Raw = new TextBox
        {
            IsReadOnly = true, AcceptsReturn = true, FontFamily = ToolUi.Mono, FontSize = 12, TextWrapping = TextWrapping.NoWrap,
            Background = ToolPalette.List, Foreground = ToolPalette.Text,
            Text = files.Count == 0 ? "No mod has a folder in this world (mods/<id>/)." : "",
        };
        list.ItemsSource = files;
        list.SelectionChanged += (_, _) => { if (list.SelectedItem is ModFile f) Raw.Text = world.ModFileText(f.Path); };
        if (files.Count > 0) list.SelectedIndex = 0;
        var note = ToolUi.Text("A mod's own files, as the mod wrote them: shown, not changed here.", ToolPalette.Muted);
        note.Margin = new Thickness(0, 0, 0, 6);
        SetDock(note, Dock.Top);
        Children.Add(note);
        panel.Width = 380;
        SetDock(panel, Dock.Left);
        Children.Add(panel);
        Raw.Margin = new Thickness(10, 0, 0, 0);
        Children.Add(Raw);
    }
}

/// <summary>
/// Backups (10.2): the zips in <c>backups/</c>, newest first, and what the chosen one holds (its
/// characters, each log replayed from the zip), and Restore: step 8's WorldBackups.Restore through
/// ToolWorld.RestoreBackup, which takes a before-restore backup first and removes the files the
/// backup lacks; asked twice. Take backup: the game's own daily backup taken now (ToolWorld.TakeBackup).
/// </summary>
public sealed class BackupsPage : DockPanel
{
    internal ListBox List { get; }
    internal TextBlock Preview { get; }

    public BackupsPage(ToolWorld world)
    {
        var (panel, list) = EditorUi.Table<BackupFile>(new GridLength[] { new(1, GridUnitType.Star), new(60), new(140), new(60) }, new[] { "Backup", "Kind", "Taken", "Bytes" },
            b => new Control[] { ToolUi.Text(b.Name), ToolUi.Text(b.Kind, ToolPalette.Muted), ToolUi.Text(b.Taken?.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) ?? "", ToolPalette.Muted), ToolUi.Text(EditorUi.N(b.Size), ToolPalette.Muted) });
        List = list;
        var files = world.BackupFiles();
        list.ItemsSource = files;
        Preview = ToolUi.Text(files.Count == 0 ? "No backups yet." : "", ToolPalette.Text, wrap: true);
        Preview.VerticalAlignment = VerticalAlignment.Top;
        list.SelectionChanged += (_, _) =>
        {
            if (list.SelectedItem is not BackupFile b) return;
            var p = ToolWorld.PreviewBackup(b.Path);
            Preview.Text = p.Error != null ? "It does not read: " + p.Error
                : $"{b.Name}: {p.Files} files of the world, {p.Characters.Count} character{(p.Characters.Count == 1 ? "" : "s")}:\n"
                  + string.Join("\n", p.Characters.Select(c => $"  {c.Name} ({c.Id}), {c.StatusText}, {c.Records} record{(c.Records == 1 ? "" : "s")}"));
        };
        if (files.Count > 0) list.SelectedIndex = 0;
        // Restore (step 8's WorldBackups.Restore): asked twice, the world as it is kept first in a before-restore backup
        RestoreButton = ToolUi.Button("Restore...", () => Restore(world));
        RestoreButton.IsEnabled = !world.ReadOnly && files.Count > 0;
        // Take backup: the game's own daily backup, taken now (the tool takes none of its own)
        TakeButton = ToolUi.Button("Take backup", () => Take(world));
        TakeButton.IsEnabled = !world.ReadOnly;
        var note = ToolUi.Text("Restore puts the world back as the chosen backup holds it, after a before-restore backup of the world as it is now. "
                               + "A backup is a zip: to look inside one without restoring it, extract it to a folder and open that.", ToolPalette.Muted, wrap: true);
        note.Margin = new Thickness(0, 8, 0, 0);
        var bottom = new StackPanel { Spacing = 6, Children = { new StackPanel { Orientation = Orientation.Horizontal, Children = { TakeButton, RestoreButton } }, note } };
        SetDock(bottom, Dock.Bottom);
        Children.Add(bottom);
        var side = new ScrollViewer { Content = Preview, Width = 300, Margin = new Thickness(10, 22, 0, 0) };
        SetDock(side, Dock.Right);
        Children.Add(side);
        Children.Add(panel);
    }

    internal Button RestoreButton { get; }
    internal Button TakeButton { get; }

    /// <summary>A backup taken now (<see cref="ToolWorld.TakeBackup"/>), the list read again with it chosen, and what came of it said.</summary>
    internal EditResult Take(ToolWorld world)
    {
        var r = world.TakeBackup();
        var files = world.BackupFiles();
        List.ItemsSource = files;
        RestoreButton.IsEnabled = !world.ReadOnly && files.Count > 0;
        if (r.Ok) List.SelectedItem = files.FirstOrDefault(f => f.Path == r.Backup);
        Preview.Text = r.Ok ? $"Backup taken: {Path.GetFileName(r.Backup ?? "")}." : r.Text;
        return r;
    }
    private string? _asked;

    /// <summary>The chosen backup restored on the second press (the first asks), and what came of it said.</summary>
    internal EditResult? Restore(ToolWorld world)
    {
        if (List.SelectedItem is not BackupFile b) return null;
        if (_asked != b.Path)
        {
            _asked = b.Path;
            Preview.Text = $"Restore {b.Name}? Every file of the world is put back as it holds them, and world files it lacks are removed. "
                           + "The world as it is now is kept first in a before-restore backup. Press Restore again to go ahead.";
            return null;
        }
        _asked = null;
        var r = world.RestoreBackup(b.Path);
        Preview.Text = r.Ok
            ? $"Restored {b.Name}. The world as it was is in {Path.GetFileName(r.Backup ?? "(nothing to keep)")}. Open the world again to see it."
            : r.Text;
        return r;
    }
}
