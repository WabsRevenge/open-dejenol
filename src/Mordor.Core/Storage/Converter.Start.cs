using Mordor.Core.Storage.Log;

namespace Mordor.Core.Storage;

/// <summary>A character the game leaves alone until it is seen to in the Save Tool (docs/design/SAVES-0.2.md 7.4, 7.6).</summary>
public sealed record HeldBackCharacter(string Id, string? Name, HeldBackKind Kind, string Why);

/// <summary>Why a character is held back.</summary>
public enum HeldBackKind
{
    /// <summary>Its name breaks the name rules, or is another character's ignoring case.</summary>
    NeedsRename,
    /// <summary>Marked for review (<see cref="Character.Review"/>), by the converter.</summary>
    Review,
    /// <summary>Its log does not replay (4.6), or its file name is no id.</summary>
    Corrupted,
}

public static partial class Converter
{
    // ------------------------------------------------------------------ held-back characters (7.4)

    /// <summary>
    /// Every character in <c>characters/</c> the game must not load or write (7.4, 7.6): a name the rules
    /// refuse or would store otherwise, two names the same ignoring case (both), a <c>Review</c> mark, a
    /// log that does not replay. In file-name order. Only reads; nothing is reported.
    /// </summary>
    public static List<HeldBackCharacter> HeldBack(string dir)
    {
        var held = new List<HeldBackCharacter>();
        var named = new List<(string Id, string Name)>();
        string[] files;
        try
        {
            string chars = new SaveFolder(dir).CharactersDir;
            files = Directory.Exists(chars) ? Directory.GetFiles(chars, "*" + CharacterLog.Extension) : Array.Empty<string>();
        }
        catch { return held; }
        foreach (string f in files.Order(StringComparer.Ordinal))
        {
            string id = CharacterLog.IdOfPath(f);
            if (!CharacterId.IsValid(id)) { held.Add(new HeldBackCharacter(id, null, HeldBackKind.Corrupted, "its file name is no character id")); continue; }
            LogReadResult read;
            try { read = LogReader.Read(SafeFile.ReadAllBytes(f), id); }
            catch { continue; }   // held by something else for the moment: the game's own load says so
            string? name = (read.State?["Name"] as JString)?.Value;
            if (!read.Ok) { held.Add(new HeldBackCharacter(id, name, HeldBackKind.Corrupted, "its log is corrupted: " + read.Corruption)); continue; }
            if (name == null) { held.Add(new HeldBackCharacter(id, null, HeldBackKind.NeedsRename, "has no name")); continue; }
            named.Add((id, name));
            var (clean, problem) = NameRules.Clean(name);
            if (problem != NameProblem.None) held.Add(new HeldBackCharacter(id, name, HeldBackKind.NeedsRename, RenameReason(problem)));
            else if (clean != name) held.Add(new HeldBackCharacter(id, name, HeldBackKind.NeedsRename, "is not stored as the name rules store it"));
            else if (read.State!["Review"] is JString review) held.Add(new HeldBackCharacter(id, name, HeldBackKind.Review, review.Value));
        }
        foreach (var same in named.GroupBy(n => NameRules.Key(n.Name), StringComparer.Ordinal).Where(g => g.Count() > 1))
            foreach (var (id, name) in same)
            {
                int at = held.FindIndex(h => h.Id == id);
                var twin = new HeldBackCharacter(id, name, HeldBackKind.NeedsRename, "has the same name as another character, ignoring case");
                if (at < 0) held.Add(twin);
                else if (held[at].Kind != HeldBackKind.NeedsRename) held[at] = twin;
            }
        return held.OrderBy(h => h.Id, StringComparer.Ordinal).ToList();
    }

    /// <summary>A name as a box shows it: anything that does not show (a zero-width space, a control) as its code.</summary>
    private static string Shown(string? name) => name == null ? "(no name)" : ConversionReport.Quote(name.TrimEnd())[1..^1];

    /// <summary>
    /// The main menu's one box about the held-back characters (7.4), or null when there are none:
    /// "2 characters need a new name before they can be played: Bob, bob. Open the OpenDejenol Save
    /// Tool to rename them.", and the like for those to be looked at and those whose log is corrupted.
    /// </summary>
    public static string? HeldBackText(IReadOnlyList<HeldBackCharacter> held)
    {
        if (held.Count == 0) return null;
        var parts = new List<string>();
        string Names(HeldBackKind k) => string.Join(", ", held.Where(h => h.Kind == k).Select(h => Shown(h.Name)));
        int rename = held.Count(h => h.Kind == HeldBackKind.NeedsRename), review = held.Count(h => h.Kind == HeldBackKind.Review),
            corrupt = held.Count(h => h.Kind == HeldBackKind.Corrupted);
        if (rename > 0)
            parts.Add(rename == 1
                ? $"1 character needs a new name before it can be played: {Names(HeldBackKind.NeedsRename)}. Open the OpenDejenol Save Tool to rename it."
                : $"{rename} characters need a new name before they can be played: {Names(HeldBackKind.NeedsRename)}. Open the OpenDejenol Save Tool to rename them.");
        if (review > 0)
            parts.Add(review == 1
                ? $"1 character needs to be looked at before it can be played: {Names(HeldBackKind.Review)}. Open the OpenDejenol Save Tool to review it."
                : $"{review} characters need to be looked at before they can be played: {Names(HeldBackKind.Review)}. Open the OpenDejenol Save Tool to review them.");
        if (corrupt > 0)
            parts.Add(corrupt == 1
                ? $"1 character's save could not be read back, so it is not loaded or written: {Names(HeldBackKind.Corrupted)}. Open the OpenDejenol Save Tool to see to it."
                : $"{corrupt} characters' saves could not be read back, so they are not loaded or written: {Names(HeldBackKind.Corrupted)}. Open the OpenDejenol Save Tool to see to them.");
        return string.Join("\n\n", parts);
    }

    private static readonly object TellGate = new();
    private static readonly HashSet<string> Told = new(StringComparer.Ordinal);

    /// <summary>
    /// The held-back characters of <paramref name="dir"/> told to the player in one box at the main menu
    /// (<see cref="SaveRecovery.Tell"/>, shown with the menu's save notices), once a run for each set of
    /// them, and each said in crash.log. Answers them. Never throws.
    /// </summary>
    public static List<HeldBackCharacter> TellHeldBack(string dir)
    {
        try
        {
            var held = HeldBack(dir);
            if (HeldBackText(held) is not string text) return held;
            string key = "held|" + string.Join("|", held.Select(h => $"{h.Id}:{h.Kind}"));
            lock (TellGate) if (!Told.Add(key)) return held;
            foreach (var h in held)
                SaveRecovery.Log?.Invoke($"character {Shown(h.Name)} ({h.Id}) {h.Why}: not loaded or written until it is seen to in the Save Tool");
            SaveRecovery.Tell(text);
            return held;
        }
        catch { return new(); }
    }

    // ------------------------------------------------------------------ stray 0.1 files (7.5)

    /// <summary>Where the stray 0.1 files last told are remembered, in <c>config/settings.ini</c>.</summary>
    public const string StraySection = "Saves", StrayKey = "StrayV01Files";

    /// <summary>
    /// 0.1 progress files at the top of a 0.2 world (7.5: a game from before 0.1.7, or files copied in
    /// by hand), told once - and again only when the set of them changes, remembered in
    /// <c>config/settings.ini</c> - that they were left as they are. Answers the text told, or null.
    /// They are never read, moved or written. Never throws.
    /// </summary>
    public static string? TellStrayFiles(string dir)
    {
        try
        {
            var stray = ProgressFiles(dir);
            string settings = new SaveFolder(dir).SettingsFile;
            var ini = Ini.Read(settings);
            string now = string.Join("|", stray);
            if (ini.Text(StraySection, StrayKey) == now) return null;
            ini.Set(StraySection, StrayKey, now);
            ini.Write(settings);
            if (stray.Count == 0) return null;
            string text = StrayText(stray);
            SaveRecovery.Log?.Invoke($"0.1 files at the top of the saves folder, left as they are: {string.Join(", ", stray)}");
            SaveRecovery.Tell(text);
            return text;
        }
        catch { return null; }
    }

    /// <summary>The box about stray 0.1 files (7.5).</summary>
    public static string StrayText(IReadOnlyList<string> stray) =>
        $"Files from OpenDejenol 0.1 are in your saves folder beside your 0.2 saves: {string.Join(", ", stray)}."
        + "\n\nThey have been left as they are: this version does not read them, and nothing of yours has changed. "
        + "The OpenDejenol Save Tool can convert them, and bring their characters into these saves.";
}
