using Mordor.Core.Storage.Binary;
using Mordor.Core.Storage.Log;

namespace Mordor.Core.Storage.Tool;

// The editor's character edits (docs/design/SAVES-0.2.md 10.2; docs/GAME_EDITOR.md, "The editor"): the
// fields, the raw JSON, delete, a 0.1 character upgraded, and the original's saves imported.
public sealed partial class ToolWorld
{
    /// <summary>
    /// The game's tables the editor checks items, monsters, guilds and places against (the game folder
    /// chosen in the tool). Null until one is chosen: then nothing is edited but a rename.
    /// </summary>
    public ToolGameData? GameData { get; set; }

    private EditResult? NeedsGameData() => GameData == null
        ? EditResult.Refused("Game folder needed", "The editor checks items, monsters, guilds and places against the game's own data: choose the game folder first (Game folder...).")
        : null;

    /// <summary>
    /// The refusals before any edit of a character's fields: the world read-only, no such character,
    /// a corrupted file or a 0.1 one (Upgrade it first). A name clash is edited: the editor's name box
    /// is where it is put right.
    /// </summary>
    private EditResult? FieldRefusal(string id, out ToolCharacter? c)
    {
        if (Refusal(id, out c) is EditResult no) return no;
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
    /// loaded by the game's loader, then one record appended - cause
    /// <see cref="Cause"/>, detail the parts edited ("gold, stats"). Nothing changed is refused, and
    /// nothing is written.
    /// </summary>
    public EditResult SaveCharacter(CharacterDraft draft)
    {
        if (Prepare(draft, out var c, out var edited, out var after, out var parts) is EditResult no) return no;
        var carriers = Raised(draft, edited!) ? Carriers(draft.Id) : new List<ToolCharacter>();
        var next = c!.State!;
        foreach (var (part, members) in CharacterDraft.Parts.Where(p => parts.Contains(p.Part)))
            foreach (string m in members)
                next = after![m] is JNode v ? With(next, m, v) : Without(next, m);
        var r = WriteChecked(c, next, string.Join(", ", parts));
        // a body raised here is not carried any more: each carrier puts it down, one record in its own log
        foreach (var carrier in carriers)
        {
            if (!r.Ok) break;
            if (Find(carrier.Id) is not ToolCharacter fresh) continue;
            var put = Edit(fresh, $"put down {draft.Name} (raised in game editor)", s => Without(s, "CarryingCharacterId"));
            Reload();
            if (!put.Ok) return EditResult.Refused(put.Title, $"{draft.Name} was saved, but {carrier.Name} could not put the body down: {put.Text}");
        }
        return r;
    }

    // the draft brings a dead or stoned character back to life
    private static bool Raised(CharacterDraft draft, Character edited) =>
        CharacterDraft.LifeOf(draft.Baseline) != Life.Alive && CharacterDraft.LifeOf(edited) == Life.Alive;

    /// <summary>The characters carrying the body of <paramref name="id"/> (their <c>CarryingCharacterId</c>).</summary>
    private List<ToolCharacter> Carriers(string id) =>
        Characters.Where(o => o.Id != id && o.Status is ToolCharacterStatus.Ok or ToolCharacterStatus.NameClash
                              && o.State?["CarryingCharacterId"] is JString { Value: var v } && v == id).ToList();

    /// <summary>
    /// What <see cref="SaveCharacter"/> would write, said one change a line ("Strength: 12 → 24"), for the
    /// editor's confirmation; nothing is written. Null with the refusal Save would give.
    /// </summary>
    public List<string>? CharacterChanges(CharacterDraft draft, out EditResult? refusal)
    {
        refusal = Prepare(draft, out _, out var edited, out _, out _);
        if (refusal != null) return null;
        var lines = CharacterDraft.Describe(draft.Baseline, edited!, GameData!);
        if (Raised(draft, edited!)) lines.AddRange(Carriers(draft.Id).Select(o => $"{o.Name} puts the body down"));
        return lines;
    }

    // the draft applied and held to the editor's refusals: the character, the edited one, its serialized form and the parts changed
    private EditResult? Prepare(CharacterDraft draft, out ToolCharacter? c, out Character? edited, out JObject? after, out List<string> parts)
    {
        edited = null;
        after = null;
        parts = new List<string>();
        if (FieldRefusal(draft.Id, out c) is EditResult no) return no;
        if (!ReferenceEquals(c!.State, draft.State) && !c.State!.DeepEquals(draft.State))
            return EditResult.Refused("Sorry!", "The character changed since this edit began. Open it again, then make the change.");
        try { edited = draft.Applied(GameData!); }
        catch (OverflowException) { return EditResult.Refused("Sorry!", "That much gold is past what Currency holds (about 922 trillion)."); }
        catch (Exception e) { return EditResult.Refused("Sorry!", "The game would not load the edited character: " + e.Message); }
        after = CharacterDraft.Serialized(edited);
        parts = CharacterDraft.ChangedParts(CharacterDraft.Serialized(draft.Baseline), after);
        if (parts.Count == 0) return EditResult.Refused("Nothing to save", "Nothing was changed.");
        var problems = CharacterDraft.Problems(draft.Baseline, edited, parts, GameData!);
        return problems.Count > 0 ? EditResult.Refused("Sorry!", string.Join("\n", problems)) : null;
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
        if (PrepareRaw(id, json, out var c, out var next, out var changed) is EditResult no) return no;
        return WriteChecked(c!, next!, "raw JSON: " + string.Join(", ", changed));
    }

    /// <summary>
    /// What <see cref="SaveRaw"/> would write, one changed field a line ("Kills: 0 → 5"), for the editor's
    /// confirmation; nothing is written. Null with the refusal Save would give.
    /// </summary>
    public List<string>? RawChanges(string id, string json, out EditResult? refusal)
    {
        refusal = PrepareRaw(id, json, out var c, out var next, out var changed);
        if (refusal != null) return null;
        string Shown(JNode? n)
        {
            if (n == null) return "(none)";
            string t = n.ToText(false);
            return t.Length <= 60 ? t : t[..57] + "...";
        }
        return changed.Select(k => $"{k}: {Shown(c!.State![k])} → {Shown(next![k])}").ToList();
    }

    // the raw text read and held to the editor's refusals: the character, the new state, the fields changed
    private EditResult? PrepareRaw(string id, string json, out ToolCharacter? c, out JObject? next, out List<string> changed)
    {
        next = null;
        changed = new List<string>();
        if (FieldRefusal(id, out c) is EditResult no) return no;
        try { next = JNode.Parse(json) as JObject ?? throw new FormatException("it is not one JSON object { ... }"); }
        catch (Exception e) { return EditResult.Refused("Not valid JSON", "The text is not a character: " + e.Message); }
        next = (JObject)next.WithoutNullMembers();
        var state = c!.State!;
        if (!Equals(Text(state["Name"]), Text(next["Name"])))
            return EditResult.Refused("Sorry!", "The name is changed in the Name box (Stats and gold), which checks it against the name rules and every other name.");
        foreach (string key in new[] { "Id", "Format" })
            if (!SameNode(state[key], next[key])) return EditResult.Refused("Sorry!", $"\"{key}\" is the log's, and is not changed.");
        var n = next;
        changed = n.Members.Keys.Concat(state.Members.Keys).Distinct(StringComparer.Ordinal)
            .Where(k => !SameNode(state[k], n[k])).OrderBy(k => k, StringComparer.Ordinal).ToList();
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
        return problems.Count > 0 ? EditResult.Refused("Sorry!", string.Join("\n", problems)) : null;
    }

    private static string? Text(JNode? n) => n is JString s ? s.Value : n?.ToText(false);
    private static bool SameNode(JNode? a, JNode? b) => a == null ? b == null : b != null && a.DeepEquals(b);

    /// <summary>The new state loaded by the game's loader once more, then the record.</summary>
    private EditResult WriteChecked(ToolCharacter c, JObject next, string detail)
    {
        try { Character.FromSaveText(next.ToText(false), c.File); }
        catch (Exception e) { return EditResult.Refused("Sorry!", "The game would not load the edited character: " + e.Message); }
        var r = Edit(c, detail, _ => next);
        Reload();
        return r;
    }

    // ------------------------------------------------------------------ restore to a record

    /// <summary>
    /// A character put back as record <paramref name="seq"/> of its history holds it
    /// (<paramref name="then"/>, <see cref="HistoryRecord.State"/>): one record appended, cause
    /// <see cref="Cause"/>, detail "restored to record N", so the records after it stay in the log and
    /// a later one can be restored in turn. Only this character changes - not the world around it (the
    /// owner's warning, 2026-11-29). Its name, id and format stay as they are now: a rename is the Name
    /// box's, and the name it had may be another's since. No backup is taken.
    /// </summary>
    public EditResult RestoreRecord(string id, long seq, JObject then)
    {
        if (PrepareRestore(id, seq, then, out var c, out var next) is EditResult no) return no;
        return WriteChecked(c!, next!, $"restored to record {seq}");
    }

    /// <summary>
    /// What <see cref="RestoreRecord"/> would change, one field a line ("Stats[Str]: 24 → 13"), for the
    /// warning box; nothing is written. Null with the refusal it would give.
    /// </summary>
    public List<string>? RestoreChanges(string id, long seq, JObject then, out EditResult? refusal)
    {
        refusal = PrepareRestore(id, seq, then, out var c, out var next);
        return refusal != null ? null
            : CharacterHistory.Diff(c!.State!, next!).Select(f => $"{f.Field}: {f.Old ?? "(none)"} → {f.New ?? "(none)"}").ToList();
    }

    private EditResult? PrepareRestore(string id, long seq, JObject then, out ToolCharacter? c, out JObject? next)
    {
        next = null;
        if (Refusal(id, out c) is EditResult no) return no;
        var now = c!.State!;
        var state = then;
        foreach (string key in new[] { "Name", "Id", "Format" })
            state = now[key] is JNode v ? With(state, key, v) : Without(state, key);
        if (state.DeepEquals(now)) return EditResult.Refused("Nothing to save", $"{c.Name} is already as record {seq} holds the character.");
        try { Character.FromSaveText(state.ToText(false), c.File); }
        catch (Exception e) { return EditResult.Refused("Sorry!", "The game would not load the character as that record holds it: " + e.Message); }
        next = state;
        return null;
    }

    // ------------------------------------------------------------------ delete

    /// <summary>
    /// A character deleted (10.2), as the game's Delete Character does it (sub2D18, FRMMENU.BAS:174-199;
    /// TitleWindow.OnDelete), with no backup (the player takes one on the Backups page): every guild it holds by id
    /// loses its master and the seeded master takes the empty seats again (sub0565 True, which writes
    /// the guild log's line); its log removed; its roster slot blanked, not removed; its remembered
    /// party, which is the leader's, forgotten. A corrupt file or a 0.1 one is deleted the same way: its
    /// file removed, and what the world holds by its id (a corrupted log's) let go of as above; nothing
    /// is read from it.
    /// </summary>
    public EditResult Delete(string id)
    {
        var c = Find(id);
        if (ReadOnly) return EditResult.Refused("Read-only", "This world is open read-only: " + ReadOnlyReason);
        if (c == null) return EditResult.Refused("Sorry!", $"There is no character {id} in this world.");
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
        return new EditResult { Ok = true };
    }

    /// <summary>A world file read from the disk now (not the snapshot): null when there is none; throws when it does not read.</summary>
    private static T? ReadDisk<T>(string path, Func<byte[], T> decode) where T : class =>
        File.Exists(path) ? decode(SafeFile.ReadAllBytes(path)) : null;

    // ------------------------------------------------------------------ a 0.1 character upgraded

    /// <summary>
    /// A 0.1 character's file in <c>characters/</c> made a 0.2 log in place (the owner's call,
    /// 2026-11-29): read as 0.1 reads a character and loaded by the game's loader (its race and guilds
    /// in the game data), its name - <paramref name="name"/> when given, else its own - held to the
    /// rename box's check (<see cref="CheckName"/>). Then a
    /// new log under a new id, whose first line has cause "converted from 0.1" and the 0.1 file's name as
    /// detail; a body it carries is carried by the id of the character of that name here, or put down.
    /// Once the new log reads back through the game's loader as the character: the first blank roster
    /// slot, or one at the end, as a new character's (fn04ED); a guildmaster kept as a name only that is
    /// its name is its by id again; a new name goes to the old one's exact matches in the Hall of Records
    /// and the Library's finders; and only then is the 0.1 file removed. A party it was in is not made again.
    /// </summary>
    public EditResult Upgrade(string id, string? name = null)
    {
        if (ReadOnly) return EditResult.Refused("Read-only", "This world is open read-only: " + ReadOnlyReason);
        var c = Find(id);
        if (c == null) return EditResult.Refused("Sorry!", $"There is no character {id} in this world.");
        if (c.Status != ToolCharacterStatus.V01) return EditResult.Refused("Sorry!", $"{c.Name} is not a 0.1 character.");
        if (NeedsGameData() is EditResult nd) return nd;
        string path = Path.Combine(Source, c.File.Replace('/', Path.DirectorySeparatorChar));
        byte[] bytes;
        try { bytes = SafeFile.ReadAllBytes(path); }
        catch (Exception e) { return EditResult.Refused("Sorry!", "The character's file could not be read: " + e.Message); }
        if (!_snapshot.Files.TryGetValue(c.File, out var listed) || !listed.AsSpan().SequenceEqual(bytes))
            return EditResult.Refused("Sorry!", "The character's file changed since the world was opened. Open it again, then upgrade it.");
        Character ch;
        try { ch = Character.FromSaveText(V01Reader.Text(bytes), path); }
        catch (Exception e) { return EditResult.Refused("Sorry!", "The game would not load the character: " + e.Message); }
        string old = ch.Name;
        var check = CheckName(id, name ?? old);
        if (!check.Ok) { var (t, x) = check.Box; return EditResult.Refused(t, x); }

        string newId = CharacterIdSource.Default.Next(x => File.Exists(LogFile(x)) || Characters.Any(o => o.Id == x));
        ch.Name = check.Clean;
        ch.Id = newId;
        ch.Format = Character.RecordFormat;
        string carried = ch.CarryingCharacter.TrimEnd();
        ch.CarryingCharacter = "";
        if (carried != "" && Characters.Where(o => o.HoldsName && o.Status == ToolCharacterStatus.Ok && o.Name == carried).ToList() is [var body])
        {
            ch.CarryingCharacter = body.Name;
            ch.CarryingCharacterId = body.Id;
        }

        var f = Folder;
        Guildmasters? masters;
        List<string?> roster;
        try
        {
            masters = ReadDisk(f.GuildmastersFile, GuildmastersCodec.Decode);
            roster = ReadDisk(f.RosterFile, RosterCodec.Decode) ?? new List<string?>();
        }
        catch (Exception e) { return EditResult.Refused("Sorry!", "A world file it would change does not read, so nothing was upgraded: " + e.Message); }

        string log = LogFile(newId);
        CharacterLog.Create(log, newId, CharacterFiles.ToLogNode(ch), SaveCause.ConvertedFrom01, Path.GetFileName(path), new CharacterLogOptions { By = _options.By, Clock = _options.Clock });
        // read back through the game's loader before the 0.1 file goes
        string? wrong;
        try { wrong = Converter.CharacterText(CharacterFiles.ReadChecked(log)) == Converter.CharacterText(ch) ? null : "it did not read back as the character"; }
        catch (Exception e) { wrong = e.Message; }
        if (wrong != null)
        {
            try { File.Delete(log); } catch { }
            Reload();
            return EditResult.Refused("Sorry!", "The new log did not read back, so it was removed and the 0.1 file kept: " + wrong);
        }
        int hole = roster.IndexOf(null);
        if (hole >= 0) roster[hole] = newId; else roster.Add(newId);
        WorldFiles.Write(f.RosterFile, RosterCodec.Encode(roster));
        if (masters != null)
        {
            bool linked = false;
            foreach (var (g, h) in masters.Held)
                if (h != null && h.Id == null && h.Name == old && !Guildmasters.IsSeeded(g, h)) { h.Id = newId; linked = true; }
            if (linked) WorldFiles.Write(f.GuildmastersFile, GuildmastersCodec.Encode(masters));
        }
        var rewritten = check.Clean != old ? RewriteReferences(newId, old, check.Clean) : null;
        File.Delete(path);
        Reload();
        return new EditResult { Ok = true, Seq = 0, NewId = newId, Rewritten = rewritten };
    }

    // ------------------------------------------------------------------ the original's saves imported

    /// <summary>The folder inside the saves folder the original's saves are converted in before they are moved into it.</summary>
    public const string ImportStagingName = ".importing";

    /// <summary>
    /// Why the original's saves cannot be imported into this folder now, or null: they come in whole,
    /// and only into a saves folder with no world yet - no character, nothing in <c>world/</c> or
    /// <c>mods/</c> (its marker, settings, logs and backups may be there) - never into a zip or a
    /// world another program has open.
    /// </summary>
    public string? ImportRefusal()
    {
        if (!IsFolder) return "It is a zip.";
        if (Kind is not (WorldKind.Empty or WorldKind.V02)) return "The original's saves are imported into an empty saves folder only.";
        if (Kind == WorldKind.V02 && ReadOnly) return ReadOnlyReason;
        if (Characters.Count > 0 || _snapshot.Under(SaveFolder.WorldName).Any() || _snapshot.Under(SaveFolder.ModsName).Any())
            return "This saves folder has a world already: the original's saves are imported into an empty one only.";
        if (_lock == null && WorldLock.Read(Source) is WorldLock.Holder h && WorldLock.HeldByOther(h, DateTime.UtcNow)) return LockedText(h);
        return null;
    }

    /// <summary>
    /// The original game's saves (its DATA folder, <paramref name="dataDir"/>, or the Mordor folder that
    /// holds it) brought into this folder whole, when <see cref="ImportRefusal"/> allows: converted by
    /// the original-to-0.2 converter (<see cref="WorldConverters"/>; each first line "imported from the
    /// original") into <see cref="ImportStagingName"/> here and read back there, then moved in -
    /// <c>world/</c>, <c>mods/</c>, <c>characters/</c>, the report into <c>logs/</c>, and
    /// <c>saves-format.json</c> last. A character the world cannot hold under its name needs one in
    /// <paramref name="renames"/> (by its record, <c>MDATA4.MDR record 5</c>): until each has one,
    /// nothing is written and the outcome says which. The DATA folder is only read.
    /// </summary>
    public ConvertOutcome ImportOriginal(string dataDir, IReadOnlyDictionary<string, string> renames, string by)
    {
        ConvertOutcome No(string why) => new() { Status = ConvertStatus.SourceUnreadable, Error = why };
        if (ImportRefusal() is string refused) return No(refused);
        if (Mordor.Core.Import.OriginalSaves.FindDataDir(dataDir) == null) return No($"There are no original saves (MDATA4.MDR) in {dataDir}.");
        string staging = Path.Combine(Source, ImportStagingName);
        if (Directory.Exists(staging) || File.Exists(staging)) return No($"{staging} is there already, from an import cut short: move it away first.");
        if (WorldConverters.Find(SaveForms.Original, SaveForms.V02) is not IWorldConverter converter) return No("There is no conversion from the original to 0.2.");
        WorldLock? held = null;
        if (_lock == null)
        {
            held = WorldLock.Take(Source, out var other, out string? error);
            if (held == null) return No(other != null ? LockedText(other) : $"Its world.lock could not be written ({error}).");
        }
        try
        {
            var outcome = converter.Convert(new ConvertRequest
            {
                From = SaveForms.Original, To = SaveForms.V02, Source = dataDir, Destination = staging,
                GameDir = GameData?.Folder ?? _options.GameDir, Renames = renames, By = by,
            });
            if (outcome.Status != ConvertStatus.Done) return outcome;
            foreach (string part in new[] { SaveFolder.WorldName, SaveFolder.ModsName, SaveFolder.CharactersName, SaveFolder.LogsName })
                if (Directory.Exists(Path.Combine(staging, part))) MoveInto(Path.Combine(staging, part), Path.Combine(Source, part));
            File.Move(Path.Combine(staging, SaveFolder.FormatName), Path.Combine(Source, SaveFolder.FormatName), overwrite: true);
            try { Directory.Delete(staging); } catch { }   // only when empty: anything left in it stays
            Reload();
            return outcome;
        }
        finally { held?.Dispose(); }
    }

    /// <summary>Every file under <paramref name="from"/> moved to the same place under <paramref name="to"/> (a name there already given "-2" and on), and the emptied folders removed.</summary>
    private static void MoveInto(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (string d in Directory.GetDirectories(from)) MoveInto(d, Path.Combine(to, Path.GetFileName(d)));
        foreach (string file in Directory.GetFiles(from))
        {
            string dest = Path.Combine(to, Path.GetFileName(file));
            for (int n = 2; File.Exists(dest); n++) dest = Path.Combine(to, $"{Path.GetFileNameWithoutExtension(file)}-{n}{Path.GetExtension(file)}");
            File.Move(file, dest);
        }
        Directory.Delete(from);
    }

    private string LogFile(string id) => Path.Combine(Folder.CharactersDir, id + CharacterLog.Extension);
}
