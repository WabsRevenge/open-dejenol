using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Mordor.Core.Storage;

/// <summary>
/// Writes a <see cref="SaveWorld"/> as a 0.1 saves folder - exactly the layout 0.1.7 and 0.1.8 write
/// (docs/design/SAVES-0.2.md 10.3, the "0.2 to 0.1" cell; tests/fixtures/README.md): every file at the
/// top of the folder, a character in <c>&lt;name&gt;.json</c> (<see cref="SaveFolder.V01.CharacterFileName"/>),
/// <c>roster.json</c> (the record order, by name), a <c>party-&lt;leader&gt;.json</c> per remembered party,
/// <c>automap.json</c>, the single <c>dungeon.json</c> with every room in it, <c>library.json</c>,
/// <c>records.json</c>, <c>store.json</c>, <c>confinement.json</c>, <c>guildmasters.json</c>,
/// <c>MDATA9.MDR</c> (the guild log in the port's own layout) and <c>saves-format.json</c> with
/// Format 1.
///
/// Ids become names: the roster, the parties, a carried body and the guildmasters are written by the
/// characters' current names. The world files are byte for byte what 0.1.8 wrote for the same world;
/// a character is 0.1.8's file without the read-only members 0.1.8 also wrote and never read back
/// (<see cref="ComputedMembers"/>) and without the 0.2 members (<c>Id</c>, <c>Format</c>,
/// <c>Review</c>, <c>CarryingCharacterId</c>).
///
/// A name 0.1 cannot store (6.3) - its file name empty, the same file name as another's ignoring case,
/// or the name of one of 0.1's own files - needs a new name for the converted copy
/// (<see cref="ConversionOptions"/>); nothing is written until every one has one. The renames rewrite
/// the copy's exact references too: Hall of Records holders and Library finders.
///
/// Lossy (said in the result's notes): the mods' data (0.1 mods start empty), <c>Review</c> flags, the
/// ids, settings, logs, last-good copies and backups, characters that did not read. The source is
/// only read; the output goes into an empty folder; and it is read back with <see cref="V01Reader"/>
/// and compared with what was meant before the result says done.
/// </summary>
public static class V01Writer
{
    /// <summary>The version the marker names: the layout written is 0.1.8's.</summary>
    public const string WrittenBy = "0.1.8";

    /// <summary>
    /// The members 0.1.8's character files also held, worked out from the rest and never read back
    /// (a get-only property System.Text.Json wrote): not written.
    /// </summary>
    public static readonly IReadOnlyList<string> ComputedMembers = new[]
    {
        "AilmentText", "IsCarrying", "CarryText", "IsLost", "HasPassword", "MaxCompanions", "HasSanctuary", "AgeYears",
        "GuildTitle", "Title", "TotalLevel", "TopGuildLevel", "PrimaryGuild", "Guild", "LastLevelGains", "RaceDef", "IsPinned",
        "ActiveGuildDef", "Inventory", "Worn", "Purse", "Paralysed", "HasSize", "Identified", "IsDead",
    };

    /// <summary>The members a 0.2 character has and 0.1 does not.</summary>
    private static readonly string[] NewMembers = { "Id", "Format", "Review", "CarryingCharacterId" };

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    /// <summary>The 0.1 files a character's file may not be, by what they are.</summary>
    private static string? ReservedFile(string file)
    {
        if (SaveFolder.V01.IsWorldFileName(file)) return "one of the world's files";
        if (SaveFolder.V01.IsDungeonLevelFile(file)) return "a dungeon level's file";
        if (SaveFolder.V01.IsPartyFileName(file)) return "a remembered party's file";
        if (SaveFolder.V01.ModFileNames.Contains(file, StringComparer.OrdinalIgnoreCase)) return "a bundled mod's file";
        return null;
    }

    /// <summary>Why 0.1 cannot store a character under <paramref name="name"/> beside the others (<paramref name="names"/>, id to name), or null.</summary>
    private static string? FileProblem(string id, string name, IReadOnlyDictionary<string, string> names)
    {
        string file = SaveFolder.V01.CharacterFileName(name);
        if (file[..^SaveFolder.V01.CharacterExtension.Length].Trim() == "")
            return "its 0.1 file name would be empty: every character of the name is one a file name may not have";
        if (ReservedFile(file) is string what) return $"its 0.1 file, {file}, is {what}";
        var others = names.Where(n => n.Key != id && string.Equals(SaveFolder.V01.CharacterFileName(n.Value), file, StringComparison.OrdinalIgnoreCase))
                          .Select(n => $"\"{n.Value}\"").ToList();
        if (others.Count > 0) return $"its 0.1 file, {file}, is also {string.Join(", ", others)}'s, ignoring case: 0.1 keeps one file a name";
        return null;
    }

    /// <summary>What needs a new name, with the names as they stand (id to name).</summary>
    public static List<RenameNeeded> NamesNeeded(IReadOnlyDictionary<string, string> names) =>
        names.OrderBy(n => n.Key, StringComparer.Ordinal)
             .Select(n => FileProblem(n.Key, n.Value, names) is string why ? new RenameNeeded(n.Key, n.Value, why) : null)
             .OfType<RenameNeeded>().ToList();

    /// <summary>Why <paramref name="name"/> will not do as the new name of <paramref name="id"/>, or null: the name rules (section 6), no other character of that name, and 0.1's file rules.</summary>
    public static string? RefuseName(string id, string name, IReadOnlyDictionary<string, string> names)
    {
        var (clean, problem) = NameRules.Clean(name);
        if (problem != NameProblem.None) return NameRules.Box(problem).Text;
        if (clean != name) return $"it is not as a name is stored (\"{clean}\": trimmed, NFC)";
        if (names.Any(n => n.Key != id && NameRules.Same(n.Value, name))) return $"another character in the copy is called \"{names.First(n => n.Key != id && NameRules.Same(n.Value, name)).Value}\"";
        var after = new Dictionary<string, string>(names, StringComparer.Ordinal) { [id] = name };
        return FileProblem(id, name, after);
    }

    /// <summary>The characters a writer writes: those that read and have an id, in the world's order.</summary>
    internal static List<SavedCharacter> Writable(SaveWorld world)
    {
        if (world.RosterIds == null)
            throw new InvalidOperationException("The world has no ids yet: SaveWorld.AssignIds gives them, and the writers write from them.");
        return world.Characters.Where(c => c.Status == CharacterStatus.Ok && c.Character != null && c.Id != null).ToList();
    }

    /// <summary>
    /// <paramref name="world"/> (with ids, <see cref="SaveWorld.AssignIds"/>) written as a 0.1 folder into
    /// <paramref name="dest"/>, which must be empty or not there yet. Throws (before writing anything)
    /// when it is not empty. Status <see cref="ConversionStatus.RenamesNeeded"/> writes nothing.
    /// </summary>
    public static ConversionResult Write(SaveWorld world, string dest, ConversionOptions? options = null)
    {
        var chars = Writable(world);
        var current = chars.ToDictionary(c => c.Id!, c => c.Name, StringComparer.Ordinal);
        var (names, still, renamed) = Conversion.ResolveNames(current, NamesNeeded, RefuseName, options);
        if (still.Count > 0)
        {
            var refused = new ConversionResult { Status = ConversionStatus.RenamesNeeded, Destination = dest };
            refused.Renames.AddRange(still);
            return refused;
        }
        Conversion.TakeEmptyDestination(dest);
        var result = new ConversionResult { Status = ConversionStatus.Done, Destination = dest };
        result.Renamed.AddRange(renamed);
        var oldToNew = renamed.GroupBy(r => r.From, StringComparer.Ordinal).Where(g => g.Count() == 1)
                              .ToDictionary(g => g.Key, g => g.Single().To, StringComparer.Ordinal);
        var files = Files(world, chars, names, oldToNew, result.Notes);
        foreach (var (name, bytes) in files)
        {
            SafeFile.WriteAllBytes(Path.Combine(dest, name), bytes);
            result.Written.Add(name);
        }
        Verify(dest, files, result);
        return result;
    }

    /// <summary>The 0.1 folder's files, by name, in the order they are written (the marker last). Nothing is written.</summary>
    private static List<(string Name, byte[] Bytes)> Files(SaveWorld world, List<SavedCharacter> chars, Dictionary<string, string> names,
                                                         Dictionary<string, string> oldToNew, List<string> notes)
    {
        var files = new List<(string, byte[])>();
        void Text(string name, string text) => files.Add((name, Encoding.UTF8.GetBytes(text)));
        string? NameOf(string? id) => id != null && names.TryGetValue(id, out var n) ? n : null;

        // ---- the characters
        foreach (var c in chars)
        {
            var node = JsonSerializer.SerializeToNode(c.Character!, Indented)!.AsObject();
            foreach (string m in NewMembers) node.Remove(m);
            node["Name"] = names[c.Id!];
            string carried = NameOf(c.Character!.CarryingCharacterId) ?? "";
            if (c.Character.CarryingCharacter != "" && carried == "")
                notes.Add($"\"{names[c.Id!]}\" was carrying \"{c.Character.CarryingCharacter}\", who is no character of this world: put down");
            node = V01Shape(node, carried, c.Character.Bank);
            if (c.Character.Review != null) notes.Add($"\"{names[c.Id!]}\": the Review flag (\"{c.Character.Review}\") is not carried; 0.1 has none");
            Text(SaveFolder.V01.CharacterFileName(names[c.Id!]), node.ToJsonString(Indented));
        }
        foreach (var c in world.Characters.Where(c => !chars.Contains(c)))
            notes.Add($"{c.FileName} is not written: {(c.Status == CharacterStatus.Unreadable ? "it did not read (" + c.Reason + ")" : "it has no id")}");
        notes.Add("the characters' ids are not carried: 0.1 refers to characters by name");

        // ---- the roster and the parties, by the characters' names now
        Text(SaveFolder.V01.RosterName, JsonSerializer.Serialize(world.RosterIds!.Select(id => NameOf(id) ?? "").ToList(), Indented));
        foreach (var (leader, members) in world.PartiesById ?? new())
        {
            if (NameOf(leader) is not string ln) continue;
            var party = new V01Party { Leader = ln, Members = new List<string> { ln }.Concat(members.Select(NameOf).OfType<string>()).ToList() };
            Text(SaveFolder.V01.PartyFileName(ln), JsonSerializer.Serialize(party, Indented));
        }

        // ---- the world
        if (world.Automap != null) Text(SaveFolder.V01.AutomapName, world.Automap.ToV01Json());
        if (world.Dungeon != null) Text(SaveFolder.V01.DungeonName, DungeonJson(world.Dungeon));
        if (world.Library != null)
        {
            var lib = world.Library;
            if (oldToNew.Count > 0)
            {
                lib = Librarian.Store.Parse(lib.ToV01Json())!;
                foreach (var e in lib.Entries.Values)
                    if (e != null && oldToNew.TryGetValue(e.Name, out var to)) e.Name = to;
            }
            Text(SaveFolder.V01.LibraryName, lib.ToV01Json());
        }
        if (world.Records != null)
        {
            var hall = world.Records;
            if (oldToNew.Count > 0)
            {
                hall = HallRecords.FromJson(hall.ToV01Json());
                foreach (var r in hall.Records.Values)
                    if (r != null && oldToNew.TryGetValue(r.Holder, out var to)) r.Holder = to;
            }
            Text(SaveFolder.V01.RecordsName, hall.ToV01Json());
        }
        if (world.Store != null) Text(SaveFolder.V01.StoreName, world.Store.ToV01Json());
        if (world.Confinement != null) Text(SaveFolder.V01.ConfinementName, world.Confinement.ToV01Json());
        if (world.Guildmasters != null)
        {
            var gm = Guildmasters.FromJson(world.Guildmasters.ToV01Json());
            foreach (var (g, h) in gm.Held)
            {
                if (h == null) continue;
                var was = world.Guildmasters.Held[g];
                if (was.Id != null && NameOf(was.Id) is string holder) h.Name = holder;
                h.Id = null;
            }
            Text(SaveFolder.V01.GuildmastersName, gm.ToV01Json());
        }
        if (world.GuildLog != null) files.Add((SaveFolder.V01.GuildLogName, GuildLogBytes(world.GuildLog)));

        // ---- what 0.1 does not get
        if (world.ModFiles.Count > 0)
            notes.Add($"the mods' data is not carried (0.1 mods start empty): {string.Join(", ", world.ModFiles.Keys)}");
        if (world.OtherFiles.Count > 0 || world.Folders.Count > 0 || world.LastGood.Count > 0)
            notes.Add("not carried (settings, logs, last-good copies, backups and other files are the source's): "
                      + string.Join(", ", world.OtherFiles.Concat(world.Folders.Select(f => f + "/"))));

        Text(SaveFolder.V01.FormatName, JsonSerializer.Serialize(new V01Marker { Format = SaveFolder.V01.Format, WrittenBy = WrittenBy }, Indented));
        return files;
    }

    private sealed class V01Party { public string Leader { get; set; } = ""; public List<string> Members { get; set; } = new(); }
    private sealed class V01Marker { public int Format { get; set; } public string WrittenBy { get; set; } = ""; }

    /// <summary>0.1.8's single dungeon.json: every room, then the deepest level, then the tallies, as 0.1.8 serialised its DungeonState.</summary>
    private sealed class V01Dungeon
    {
        public Dictionary<string, RoomRecord> Rooms { get; set; } = new();
        public int DeepestReached { get; set; }
        public Dictionary<int, int> Tally { get; set; } = new();
    }

    /// <summary>The single dungeon.json text 0.1.8 writes for these rooms, tallies and deepest level; rooms by level and area.</summary>
    public static string DungeonJson(DungeonState d)
    {
        static (int, int, string) Order(string key)
        {
            int colon = key.IndexOf(':');
            return colon > 0 && int.TryParse(key[..colon], NumberStyles.Integer, CultureInfo.InvariantCulture, out int l)
                   && int.TryParse(key[(colon + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out int a)
                ? (l, a, key) : (int.MaxValue, int.MaxValue, key);
        }
        var rooms = new Dictionary<string, RoomRecord>();
        foreach (var key in d.Rooms.Keys.OrderBy(Order)) rooms[key] = d.Rooms[key];
        var tally = new Dictionary<int, int>();
        foreach (var (l, t) in d.Tally.OrderBy(t => t.Key)) tally[l] = t;
        return JsonSerializer.Serialize(new V01Dungeon { Rooms = rooms, DeepestReached = d.DeepestReached, Tally = tally }, Indented);
    }

    /// <summary>MDATA9.MDR as 0.1 writes it (<see cref="GuildLog.ToV01Bytes"/>): an Int32 count, then each entry an Int32 guild, an Int64 day, an Int32 length and the UTF-8 text.</summary>
    public static byte[] GuildLogBytes(IReadOnlyList<GuildLog.Entry> entries) => GuildLog.ToV01Bytes(entries);

    /// <summary>The folder read back with <see cref="V01Reader"/> and compared with what was written, file for file and object for object.</summary>
    private static void Verify(string dest, List<(string Name, byte[] Bytes)> files, ConversionResult result)
    {
        void Bad(string what) => result.Mismatches.Add(what);
        SaveWorld back;
        try { back = V01Reader.Read(dest); }
        catch (Exception e) { Bad($"the folder does not read: {e.GetType().Name}: {e.Message}"); Fail(); return; }

        var meant = files.ToDictionary(f => f.Name, f => f.Bytes, StringComparer.Ordinal);
        foreach (var (name, bytes) in meant)
            if (!back.Entries.TryGetValue(name, out var got) || !got.AsSpan().SequenceEqual(bytes)) Bad($"{name} is not as written");
        foreach (var extra in back.Entries.Keys.Where(k => !meant.ContainsKey(k))) Bad($"{extra} is there and was not written");
        // the single dungeon.json is 0.1.8's own layout, which the reader says it reads unsplit
        foreach (var n in back.Notes.Where(n => n.Kind != SaveNoteKind.UnsplitDungeon)) Bad($"the 0.1 reader says: {n}");
        if (back.Format != SaveFolder.V01.Format) Bad($"saves-format.json reads as Format {back.Format}");

        string Strip(Character c)
        {
            var node = JsonSerializer.SerializeToNode(c, Indented)!.AsObject();
            foreach (string m in NewMembers) node.Remove(m);
            return V01Shape(node, c.CarryingCharacter, c.Bank).ToJsonString(Indented);
        }
        foreach (var (name, bytes) in meant.Where(m => back.CharacterIn(m.Key) != null || IsCharacterFile(m.Key)))
        {
            var c = back.CharacterIn(name);
            if (c?.Character == null) { Bad($"{name} does not read as a character{(c?.Reason is string r ? ": " + r : "")}"); continue; }
            if (Strip(c.Character) != Encoding.UTF8.GetString(bytes)) Bad($"{name} reads back as another character than was written");
        }
        if (meant.TryGetValue(SaveFolder.V01.RosterName, out var roster)
            && JsonSerializer.Serialize(back.RosterRecords, Indented) != Encoding.UTF8.GetString(roster)) Bad("roster.json reads back otherwise");
        foreach (var p in back.Parties)
            if (JsonSerializer.Serialize(new V01Party { Leader = p.Leader, Members = p.Members.ToList() }, Indented) != Encoding.UTF8.GetString(meant[p.FileName]))
                Bad($"{p.FileName} reads back otherwise");
        void Same(string name, string? text)
        {
            if (!meant.TryGetValue(name, out var b)) { if (text != null) Bad($"{name} reads although none was written"); return; }
            if (text != Encoding.UTF8.GetString(b)) Bad($"{name} reads back as another {name}");
        }
        Same(SaveFolder.V01.AutomapName, back.Automap?.ToV01Json());
        Same(SaveFolder.V01.DungeonName, back.Dungeon == null ? null : DungeonJson(back.Dungeon));
        Same(SaveFolder.V01.LibraryName, back.Library?.ToV01Json());
        Same(SaveFolder.V01.RecordsName, back.Records?.ToV01Json());
        Same(SaveFolder.V01.StoreName, back.Store?.ToV01Json());
        Same(SaveFolder.V01.ConfinementName, back.Confinement?.ToV01Json());
        Same(SaveFolder.V01.GuildmastersName, back.Guildmasters?.ToV01Json());
        if (meant.TryGetValue(SaveFolder.V01.GuildLogName, out var log)
            && (back.GuildLog == null || !GuildLogBytes(back.GuildLog).AsSpan().SequenceEqual(log))) Bad("MDATA9.MDR reads back otherwise");
        Fail();

        void Fail()
        {
            if (result.Mismatches.Count > 0) result.Status = ConversionStatus.NotVerified;
        }
    }

    /// <summary>
    /// A character's members as 0.1.8 wrote them where the 0.2 game writes them otherwise (step 6b):
    /// <c>CarryingCharacter</c> (the carried one's name, or "") put back in its place right after
    /// <c>CarryingCompanion</c>, the game now keeping the id in its log; and the <c>Bank</c> as 0.1's
    /// list, its holes items of nought and nothing after the last item, not the forty slots of a log.
    /// </summary>
    private static JsonObject V01Shape(JsonObject node, string carried, List<InventorySlot> bank)
    {
        var members = node.Select(kv => (kv.Key, Value: kv.Value?.DeepClone())).Where(m => m.Key != "CarryingCharacter").ToList();
        int at = members.FindIndex(m => m.Key == "CarryingCompanion");
        members.Insert(at < 0 ? members.Count : at + 1, ("CarryingCharacter", JsonValue.Create(carried)));
        var o = new JsonObject();
        foreach (var (k, v) in members) o[k] = v;
        if (o.ContainsKey("Bank")) o["Bank"] = JsonSerializer.SerializeToNode(bank, Indented);
        return o;
    }

    private static bool IsCharacterFile(string name) =>
        name.EndsWith(SaveFolder.V01.CharacterExtension, StringComparison.Ordinal) && ReservedFile(name) == null
        && !SaveFolder.V01.IsPartyFileName(name) && name != SaveFolder.V01.FormatName;
}
