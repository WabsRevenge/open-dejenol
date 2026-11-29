using Mordor.Core.Storage.Binary;
using Mordor.Core.Storage.Log;

namespace Mordor.Core.Storage.Tool;

/// <summary>A character another world holds, as the tool offers to bring it in (<see cref="ToolWorld.ImportCandidates"/>).</summary>
public sealed record ImportCandidate(string Key, string Name, string From, string? Problem)
{
    public bool Ok => Problem == null;
}

// The editor's character edits (docs/design/SAVES-0.2.md 10.2; docs/SAVE_TOOL.md, "The editor"): the
// fields, the raw JSON, delete, and a character brought in from another world.
public sealed partial class ToolWorld
{
    /// <summary>
    /// The game's tables the editor checks items, monsters, guilds and places against (the game folder
    /// chosen in the tool). Null until one is chosen: then nothing is edited but a rename.
    /// </summary>
    public ToolGameData? GameData { get; set; }

    /// <summary>
    /// The cause of a character brought in from another world: its log starts afresh with it (10.2).
    /// The owner's approved causes (4.5) have none for it - "imported from the original" is the original
    /// game's import only - so it is the tool's own, with <see cref="ImportDetail"/> saying where from.
    /// </summary>
    public const string ImportCause = SaveCause.EditedInSaveTool;

    /// <summary>The detail of a brought-in character's first line: "brought in from another world: " and where from.</summary>
    public static string ImportDetail(string from) => "brought in from another world: " + from;

    private EditResult? NeedsGameData() => GameData == null
        ? EditResult.Refused("Game folder needed", "The editor checks items, monsters, guilds and places against the game's own data: choose the game folder first (Game folder...).")
        : null;

    /// <summary>
    /// The refusals before any edit of a character's fields: the world read-only, no such character,
    /// or one the game holds back (a corrupted log, a name to change, a review) - those are put right
    /// by Rename, Clear Review or the log's remedies first.
    /// </summary>
    private EditResult? FieldRefusal(string id, out ToolCharacter? c)
    {
        if (Refusal(id, out c) is EditResult no) return no;
        if (c!.Status != ToolCharacterStatus.Ok)
            return EditResult.Refused("Sorry!", $"{c.Name} is held back ({c.StatusText}): put that right first ({(c.Status == ToolCharacterStatus.Review ? "Clear Review" : "Rename")}), then edit.");
        return NeedsGameData();
    }

    /// <summary>
    /// The character as the editor shows it: its replayed state loaded by the game's own loader. Null,
    /// with why, when the game would not load it (or no game data is chosen).
    /// </summary>
    public CharacterDraft? Draft(string id, out string? why)
    {
        why = null;
        var c = Find(id);
        if (c?.State == null) { why = "There is no character " + id + " to edit."; return null; }
        if (GameData == null) { why = NeedsGameData()!.Text; return null; }
        try { return new CharacterDraft(c.Id, c.State, Character.FromSaveText(c.State.ToText(false), c.File)); }
        catch (Exception e) { why = $"The game would not load {c.Name}: {e.Message}"; return null; }
    }

    /// <summary>
    /// The editor's changes saved (10.2): each part that changed held to the game's rules
    /// (<see cref="CharacterDraft.Problems"/>), written as the game's serializer writes it, the result
    /// loaded by the game's loader, then an event backup and one record appended - cause
    /// <see cref="Cause"/>, detail the parts edited ("gold, stats"). Nothing changed is refused, and
    /// nothing is written.
    /// </summary>
    public EditResult SaveCharacter(CharacterDraft draft)
    {
        if (FieldRefusal(draft.Id, out var c) is EditResult no) return no;
        if (!ReferenceEquals(c!.State, draft.State) && !c.State!.DeepEquals(draft.State))
            return EditResult.Refused("Sorry!", "The character changed since this edit began. Open it again, then make the change.");
        Character edited;
        try { edited = draft.Applied(GameData!); }
        catch (OverflowException) { return EditResult.Refused("Sorry!", "That much gold is past what Currency holds (about 922 trillion)."); }
        catch (Exception e) { return EditResult.Refused("Sorry!", "The game would not load the edited character: " + e.Message); }
        var before = CharacterDraft.Serialized(draft.Baseline);
        var after = CharacterDraft.Serialized(edited);
        var parts = CharacterDraft.ChangedParts(before, after);
        if (parts.Count == 0) return EditResult.Refused("Nothing to save", "Nothing was changed.");
        var problems = CharacterDraft.Problems(draft.Baseline, edited, parts, GameData!);
        if (problems.Count > 0) return EditResult.Refused("Sorry!", string.Join("\n", problems));
        var next = c.State!;
        foreach (var (part, members) in CharacterDraft.Parts.Where(p => parts.Contains(p.Part)))
            foreach (string m in members)
                next = after[m] is JNode v ? With(next, m, v) : Without(next, m);
        return WriteChecked(c, next, string.Join(", ", parts));
    }

    /// <summary>The character's state as the raw view shows it: its stored fields, indented.</summary>
    public string? RawText(string id) => Find(id)?.State is JObject s ? CharacterHistory.Indented(s) : null;

    /// <summary>
    /// The raw view saved (10.2), validated first: one JSON object; the name changed only by Rename; the
    /// game's loader takes it (every field of the right kind, race and guilds in MDATA1); and each part
    /// the editor knows that changed held to the same rules as the editor's. Then one record, detail
    /// "raw JSON: " and the fields changed.
    /// </summary>
    public EditResult SaveRaw(string id, string json)
    {
        if (FieldRefusal(id, out var c) is EditResult no) return no;
        JObject next;
        try { next = JNode.Parse(json) as JObject ?? throw new FormatException("it is not one JSON object { ... }"); }
        catch (Exception e) { return EditResult.Refused("Not valid JSON", "The text is not a character: " + e.Message); }
        next = (JObject)next.WithoutNullMembers();
        var state = c!.State!;
        if (!Equals(Text(state["Name"]), Text(next["Name"])))
            return EditResult.Refused("Sorry!", "The name is changed with Rename, which checks it against the name rules and every other name.");
        foreach (string key in new[] { "Id", "Format" })
            if (!SameNode(state[key], next[key])) return EditResult.Refused("Sorry!", $"\"{key}\" is the log's, and is not changed.");
        var changed = next.Members.Keys.Concat(state.Members.Keys).Distinct(StringComparer.Ordinal)
            .Where(k => !SameNode(state[k], next[k])).OrderBy(k => k, StringComparer.Ordinal).ToList();
        if (changed.Count == 0) return EditResult.Refused("Nothing to save", "Nothing was changed.");
        Character before, after;
        try
        {
            before = Character.FromSaveText(state.ToText(false), c.File);
            after = Character.FromSaveText(next.ToText(false), c.File);
        }
        catch (Exception e) { return EditResult.Refused("Sorry!", "The game would not load it: " + e.Message); }
        var parts = CharacterDraft.ChangedParts(CharacterDraft.Serialized(before), CharacterDraft.Serialized(after));
        var problems = CharacterDraft.Problems(before, after, parts, GameData!);
        if (problems.Count > 0) return EditResult.Refused("Sorry!", string.Join("\n", problems));
        return WriteChecked(c, next, "raw JSON: " + string.Join(", ", changed));
    }

    private static string? Text(JNode? n) => n is JString s ? s.Value : n?.ToText(false);
    private static bool SameNode(JNode? a, JNode? b) => a == null ? b == null : b != null && a.DeepEquals(b);

    /// <summary>The new state loaded by the game's loader once more, then the backup and the record.</summary>
    private EditResult WriteChecked(ToolCharacter c, JObject next, string detail)
    {
        try { Character.FromSaveText(next.ToText(false), c.File); }
        catch (Exception e) { return EditResult.Refused("Sorry!", "The game would not load the edited character: " + e.Message); }
        var r = Edit(c, detail, _ => next);
        Reload();
        return r;
    }

    // ------------------------------------------------------------------ delete

    /// <summary>
    /// A character deleted (10.2), as the game's Delete Character does it (sub2D18, FRMMENU.BAS:174-199;
    /// TitleWindow.OnDelete), after an event backup (<c>before-delete</c>): every guild it holds by id
    /// loses its master and the seeded master takes the empty seats again (sub0565 True, which writes
    /// the guild log's line); its log removed; its roster slot blanked, not removed; its remembered
    /// party, which is the leader's, forgotten. A corrupted log or an unreadable file is not deleted
    /// here: a backup restore or the log's remedies come first.
    /// </summary>
    public EditResult Delete(string id)
    {
        if (Refusal(id, out var c) is EditResult no) return no;
        if (NeedsGameData() is EditResult nd) return nd;
        var f = Folder;
        Guildmasters? masters = null;
        List<string?>? roster = null;
        SortedDictionary<string, List<string>>? parties = null;
        try
        {
            masters = ReadDisk(f.GuildmastersFile, GuildmastersCodec.Decode);
            roster = ReadDisk(f.RosterFile, RosterCodec.Decode);
            parties = ReadDisk(f.PartiesFile, PartiesCodec.Decode);
            if (File.Exists(f.GuildLogFile)) GuildLogCodec.Decode(SafeFile.ReadAllBytes(f.GuildLogFile));
        }
        catch (Exception e) { return EditResult.Refused("Sorry!", "A world file it would change does not read, so nothing was deleted: " + e.Message); }

        var backup = ToolBackups.Take(Source, "delete", _options.Clock().ToLocalTime());
        if (!backup.Ok) return EditResult.Refused("Sorry!", "The backup taken before every change could not be written, so nothing was deleted: " + backup.Error);

        // 178-185: the guildmasters first, by id (Guildmasters.Vacate), then every empty seat seeded
        if (masters != null)
        {
            bool vacated = false;
            foreach (var h in masters.Held.Values)
                if (h != null && h.Id == id) { h.Name = ""; h.Id = null; vacated = true; }
            // Seed writes the file (and the guild log's appointment) when it fills a seat; a guild past
            // the twelve seeded masters stays empty, and the vacated table is written as it is
            if (vacated && masters.Seed(Source) == 0)
                WorldFiles.Write(f.GuildmastersFile, GuildmastersCodec.Encode(masters));
        }
        // then the record; the record order keeps a blank (191-192), and the leader's party goes with it
        File.Delete(Path.Combine(Source, c!.File.Replace('/', Path.DirectorySeparatorChar)));
        if (roster != null && roster.Contains(id))
            WorldFiles.Write(f.RosterFile, RosterCodec.Encode(roster.Select(s => s == id ? null : s).ToList()));
        if (parties != null && parties.Remove(id))
            WorldFiles.Write(f.PartiesFile, PartiesCodec.Encode(parties));
        Reload();
        return new EditResult { Ok = true, Backup = backup.Path };
    }

    /// <summary>A world file read from the disk now (not the snapshot): null when there is none; throws when it does not read.</summary>
    private static T? ReadDisk<T>(string path, Func<byte[], T> decode) where T : class =>
        File.Exists(path) ? decode(SafeFile.ReadAllBytes(path)) : null;


    // ------------------------------------------------------------------ bring a character in

    /// <summary>
    /// The characters another world holds (10.2): a 0.2 world (folder or zip, by id), or 0.1 saves (a
    /// folder, its <c>0.1-files/</c>, stray 0.1 files, or a zip, by file name; their races and guilds are
    /// the game data's). Each with why it cannot come, when it cannot.
    /// </summary>
    public List<ImportCandidate> ImportCandidates(string source)
    {
        var list = new List<ImportCandidate>();
        using var other = Open(source, new ToolOptions { ReadOnly = true, GameDir = GameData?.Folder });
        if (other.Kind == WorldKind.V02)
            foreach (var oc in other.Characters)
                list.Add(new ImportCandidate(oc.Id, oc.Name, source,
                    oc.State == null || oc.Status is ToolCharacterStatus.CorruptLog or ToolCharacterStatus.Unreadable ? $"{oc.StatusText}: it cannot be read whole" : CarryProblem(oc.State)));
        else if (other.Kind == WorldKind.V01 && other.V01 != null)
            foreach (var sc in other.V01.Characters)
                list.Add(new ImportCandidate(sc.FileName, sc.Name, source,
                    sc.Character == null ? "it does not read: " + sc.Reason : CarryProblem(StateOf(sc.Character))));
        return list;
    }

    private static JObject StateOf(Character ch) => CharacterDraft.Serialized(ch);

    /// <summary>A body carried belongs to its own world: it is put down there first.</summary>
    private static string? CarryProblem(JObject state) =>
        state["CarryingCharacterId"] is JString { Value.Length: > 0 } || state["CarryingCharacter"] is JString { Value.Length: > 0 }
            ? "it carries another character's body, which stays in its own world: put it down there first"
            : null;

    /// <summary>
    /// A character brought in from another world (10.2): read whole from the source (only ever read),
    /// its name checked against this world's (<paramref name="name"/> in place of its own when given),
    /// its id kept unless this world has it (then a new one), loaded by the game's loader against this
    /// game data, and written after an event backup (<c>before-import</c>) as a new log whose first
    /// line has cause <see cref="ImportCause"/> and detail <see cref="ImportDetail"/>; then given the first blank roster slot, or one at the
    /// end, as a new character is (fn04ED, MAINMOD.BAS:384-402).
    /// </summary>
    public EditResult Import(string source, string key, string? name = null)
    {
        if (ReadOnly) return EditResult.Refused("Read-only", "This world is open read-only: " + ReadOnlyReason);
        if (NeedsGameData() is EditResult nd) return nd;
        JObject state;
        string? keepId = null;
        string from;
        try
        {
            using var other = Open(source, new ToolOptions { ReadOnly = true, GameDir = GameData!.Folder });
            if (other.Kind == WorldKind.V02)
            {
                var oc = other.Find(key);
                if (oc?.State == null || oc.Status is ToolCharacterStatus.CorruptLog or ToolCharacterStatus.Unreadable)
                    return EditResult.Refused("Sorry!", $"There is no character {key} in {source} that reads whole.");
                state = oc.State;
                keepId = oc.Id;
                from = $"{oc.Id} of {Path.GetFileName(source)}";
            }
            else if (other.Kind == WorldKind.V01 && other.V01?.CharacterIn(key) is SavedCharacter { Character: Character ch })
            {
                state = StateOf(ch);
                from = $"{key} of {Path.GetFileName(source)}";
            }
            else return EditResult.Refused("Sorry!", $"There is no character {key} in {source}" + (other.V01Error != null ? ": " + other.V01Error : "."));
        }
        catch (Exception e) { return EditResult.Refused("Sorry!", $"{source} could not be read: {e.Message}"); }
        if (CarryProblem(state) is string carry) return EditResult.Refused("Sorry!", char.ToUpperInvariant(carry[0]) + carry[1..] + ".");

        string raw = name ?? (state["Name"] is JString n ? n.Value : "");
        var check = CheckName("", raw);
        if (!check.Ok) { var (t, x) = check.Box; return EditResult.Refused(t, x); }
        string id = keepId != null && Find(keepId) == null && !File.Exists(LogFile(keepId)) ? keepId
                  : CharacterIdSource.Default.Next(x => Find(x) != null || File.Exists(LogFile(x)));
        state = With(state, "Name", new JString(check.Clean));
        if (state["Id"] != null) state = With(state, "Id", new JString(id));
        try { Character.FromSaveText(state.ToText(false), id); }
        catch (Exception e) { return EditResult.Refused("Sorry!", "This world's game data does not take the character: " + e.Message); }

        var f = Folder;
        List<string?> roster;
        try { roster = ReadDisk(f.RosterFile, RosterCodec.Decode) ?? new List<string?>(); }
        catch (Exception e) { return EditResult.Refused("Sorry!", "The roster does not read, so nothing was brought in: " + e.Message); }
        var backup = ToolBackups.Take(Source, "import", _options.Clock().ToLocalTime());
        if (!backup.Ok) return EditResult.Refused("Sorry!", "The backup taken before every change could not be written, so nothing was brought in: " + backup.Error);
        Directory.CreateDirectory(f.CharactersDir);
        var log = CharacterLog.Create(LogFile(id), id, state, ImportCause, ImportDetail(from), new CharacterLogOptions { By = _options.By, Clock = _options.Clock });
        int hole = roster.IndexOf(null);
        if (hole >= 0) roster[hole] = id; else roster.Add(id);
        WorldFiles.Write(f.RosterFile, RosterCodec.Encode(roster));
        Reload();
        return new EditResult { Ok = true, Backup = backup.Path, Seq = log.Seq, NewId = id };
    }

    private string LogFile(string id) => Path.Combine(Folder.CharactersDir, id + CharacterLog.Extension);
}
