using System.Globalization;
using System.Text;
using Mordor.Core.Storage.Binary;

namespace Mordor.Core.Storage.Tool;

/// <summary>A remembered party (MDATA12) as the Parties page shows it: the leader and up to three members, by id and name.</summary>
public sealed record PartyView(string Leader, string LeaderName, IReadOnlyList<(string Id, string Name)> Members);

/// <summary>One level of the automap as its file holds it.</summary>
public sealed record AutomapView(int Level, int Width, int Height, IReadOnlySet<int> Explored, IReadOnlyDictionary<int, long> Seen, IReadOnlyDictionary<int, IReadOnlyList<int>> Noticed)
{
    public bool Holds(int index) => Explored.Contains(index) || Seen.ContainsKey(index) || Noticed.ContainsKey(index);
}

/// <summary>A file of a mod's folder (<c>mods/&lt;id&gt;/</c>).</summary>
public sealed record ModFile(string Mod, string Path, int Size);

/// <summary>A backup zip in <c>backups/</c>.</summary>
public sealed record BackupFile(string Path, string Name, string Kind, DateTime? Taken, long Size);

/// <summary>What a backup holds, as the Backups page previews it.</summary>
public sealed record BackupPreview(int Files, IReadOnlyList<ToolCharacter> Characters, string? Error);

// The editor's world pages (docs/design/SAVES-0.2.md 10.2; docs/GAME_EDITOR.md, "The editor"): parties,
// the automap, the dungeon's rooms, the store, the Library, the Hall of Records, the guildmasters, the
// pens and the guild log, each read with its codec and written back through it (WorldFiles: temp, flush,
// the old file kept as .prev), with no backup taken; the mods' folders and the backups, read only.
public sealed partial class ToolWorld
{
    // ------------------------------------------------------------------ reading

    /// <summary>A world file of the snapshot decoded: the empty one when there is none, null (with why) when it does not read.</summary>
    public T? ReadWorldFile<T>(string rel, Func<byte[], T> decode, Func<T> empty, out string? error) where T : class
    {
        error = null;
        if (!_snapshot.Files.TryGetValue(rel, out var bytes)) return empty();
        try { return decode(bytes); }
        catch (Exception e) { error = $"{rel} does not read ({e.Message}); the game sets it aside at its next start"; return null; }
    }

    /// <summary>
    /// One world file changed: refused when the world is read-only, the file changed on disk since the
    /// world was opened, it does not read, <paramref name="change"/> refuses (its text) or changes
    /// nothing; else the file written as the game writes it (WorldFiles.Write).
    /// </summary>
    private EditResult EditWorldFile<T>(string rel, Func<byte[], T> decode, Func<T> empty, Func<T, string?> change, Func<T, byte[]> encode)
    {
        if (ReadOnly) return EditResult.Refused("Read-only", "This world is open read-only: " + ReadOnlyReason);
        string path = Path.Combine(Source, rel.Replace('/', Path.DirectorySeparatorChar));
        byte[]? now = File.Exists(path) ? SafeFile.ReadAllBytes(path) : null;
        _snapshot.Files.TryGetValue(rel, out var then);
        if (!(now == null ? then == null : then != null && now.AsSpan().SequenceEqual(then)))
            return EditResult.Refused("Sorry!", $"{rel} changed since the world was opened. Open it again, then make the change.");
        T obj;
        try { obj = now == null ? empty() : decode(now); }
        catch (Exception e) { return EditResult.Refused("Sorry!", $"{rel} does not read ({e.Message}), so it is not changed here; the game sets it aside at its next start."); }
        if (change(obj) is string no) return EditResult.Refused("Sorry!", no);
        byte[] bytes = encode(obj);
        if (now != null && bytes.AsSpan().SequenceEqual(now)) return EditResult.Refused("Nothing to save", "Nothing was changed.");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (!WorldFiles.Write(path, bytes)) return EditResult.Refused("Sorry!", $"{rel} is held back from writing this run.");
        Reload();
        return new EditResult { Ok = true };
    }

    private static string W(string name) => SaveFolder.WorldName + "/" + name;
    private string NameOf(string id) => Find(id)?.Name is { Length: > 0 } n ? n : "(no character: " + id + ")";

    // ------------------------------------------------------------------ parties

    /// <summary>The remembered parties, by leader.</summary>
    public List<PartyView> Parties(out string? error)
    {
        var p = ReadWorldFile(W(SaveFolder.PartiesName), PartiesCodec.Decode, () => new SortedDictionary<string, List<string>>(StringComparer.Ordinal), out error);
        if (p == null) return new();
        return p.Select(kv => new PartyView(kv.Key, NameOf(kv.Key), kv.Value.Select(m => (m, NameOf(m))).ToList()))
                .OrderBy(v => NameRules.Key(v.LeaderName), StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// A leader's remembered party set (Party.SaveParty's record): every one a character of this world,
    /// at most <see cref="PartiesCodec.MaxMembers"/> members, none twice and not the leader.
    /// </summary>
    public EditResult SetParty(string leader, IReadOnlyList<string> members) =>
        EditWorldFile(W(SaveFolder.PartiesName), PartiesCodec.Decode, () => new SortedDictionary<string, List<string>>(StringComparer.Ordinal), parties =>
        {
            if (Find(leader) is not { HoldsName: true }) return $"There is no character {leader} to lead a party.";
            if (members.Count > PartiesCodec.MaxMembers) return $"A party is its leader and at most {PartiesCodec.MaxMembers} others.";
            foreach (string m in members)
            {
                if (m == leader) return "The leader is not also a member.";
                if (Find(m) is not { HoldsName: true }) return $"There is no character {m} to be a member.";
            }
            if (members.Distinct(StringComparer.Ordinal).Count() != members.Count) return "A member is in the party once.";
            parties[leader] = members.ToList();
            return null;
        }, PartiesCodec.Encode);

    /// <summary>A leader's remembered party forgotten, as unticking "remember" does (Party.SaveParty with remember off).</summary>
    public EditResult ForgetParty(string leader) =>
        EditWorldFile(W(SaveFolder.PartiesName), PartiesCodec.Decode, () => new SortedDictionary<string, List<string>>(StringComparer.Ordinal),
            parties => parties.Remove(leader) ? null : "That leader has no remembered party.", PartiesCodec.Encode);

    // ------------------------------------------------------------------ the automap

    /// <summary>The levels the automap has a file for.</summary>
    public List<int> AutomapLevels() => LevelsUnder(SaveFolder.AutomapName);

    /// <summary>The levels the dungeon's rooms have a file for.</summary>
    public List<int> DungeonLevels() => LevelsUnder(SaveFolder.DungeonName);

    private List<int> LevelsUnder(string sub)
    {
        string prefix = W(sub) + "/";
        var levels = new List<int>();
        foreach (var (rel, _) in _snapshot.Files)
            if (rel.StartsWith(prefix, StringComparison.Ordinal) && rel.EndsWith(SaveFolder.WorldExtension, StringComparison.Ordinal)
                && int.TryParse(rel[prefix.Length..^SaveFolder.WorldExtension.Length], NumberStyles.None, CultureInfo.InvariantCulture, out int l))
                levels.Add(l);
        return levels;
    }

    private static string AutomapFile(int level) => W(SaveFolder.AutomapName) + "/" + SaveFolder.LevelFileName(level);
    private static string DungeonFile(int level) => W(SaveFolder.DungeonName) + "/" + SaveFolder.LevelFileName(level);

    private sealed class LevelMap
    {
        public SharedMap Map = new();
        public int Width, Height;
    }

    private static Func<byte[], LevelMap> DecodeMap(int level) => b =>
    {
        var m = new LevelMap();
        (m.Width, m.Height) = AutomapLevelCodec.Decode(b, m.Map, level);
        return m;
    };

    /// <summary>One level of the automap, or null (with why) when its file does not read or is not there.</summary>
    public AutomapView? Automap(int level, out string? error)
    {
        var m = ReadWorldFile(AutomapFile(level), DecodeMap(level), () => null!, out error);
        if (m == null) { error ??= $"There is no automap of level {level}."; return null; }
        var explored = new HashSet<int>(m.Map.Explored.TryGetValue(level, out var e) && e != null ? e : new List<int>());
        var seen = new Dictionary<int, long>();
        foreach (var (k, v) in m.Map.Seen) if (Keys.Pair(k, out int l, out int i) && l == level) seen[i] = v;
        var noticed = new Dictionary<int, IReadOnlyList<int>>();
        foreach (var (k, v) in m.Map.Noticed) if (Keys.Pair(k, out int l, out int i) && l == level) noticed[i] = v;
        return new AutomapView(level, m.Width, m.Height, explored, seen, noticed);
    }

    /// <summary>A level of the automap emptied, as a map with nothing of the level writes it: its size kept, nothing explored or seen.</summary>
    public EditResult ClearAutomapLevel(int level) =>
        EditWorldFile(AutomapFile(level), DecodeMap(level), () => null!, m =>
        {
            if (m == null) return $"There is no automap of level {level}.";
            bool any = m.Map.Explored.Remove(level);
            foreach (string k in m.Map.Seen.Keys.Where(k => Keys.Pair(k, out int l, out _) && l == level).ToList()) any |= m.Map.Seen.Remove(k);
            foreach (string k in m.Map.Noticed.Keys.Where(k => Keys.Pair(k, out int l, out _) && l == level).ToList()) any |= m.Map.Noticed.Remove(k);
            return any ? null : $"The automap of level {level} is empty already.";
        }, m => AutomapLevelCodec.Encode(m.Map, level, m.Width, m.Height));

    /// <summary>One square of a level's automap forgotten: explored, what was seen there, what was worked out.</summary>
    public EditResult ClearAutomapSquare(int level, int x, int y) =>
        EditWorldFile(AutomapFile(level), DecodeMap(level), () => null!, m =>
        {
            if (m == null) return $"There is no automap of level {level}.";
            if (x < 0 || y < 0 || x >= m.Width || y >= m.Height) return $"({x}, {y}) is outside level {level}'s {m.Width} by {m.Height}.";
            int i = y * m.Width + x;
            string key = Keys.Pair(level, i);
            bool any = m.Map.Seen.Remove(key) | m.Map.Noticed.Remove(key);
            if (m.Map.Explored.TryGetValue(level, out var cells) && cells != null) any |= cells.RemoveAll(c => c == i) > 0;
            return any ? null : $"The automap holds nothing for ({x}, {y}) on level {level}.";
        }, m => AutomapLevelCodec.Encode(m.Map, level, m.Width, m.Height));

    // ------------------------------------------------------------------ the dungeon's rooms

    /// <summary>The rooms of a level the game has written, by area id, and the level's tally (null when it has none).</summary>
    public List<(int Area, RoomRecord Room)> Rooms(int level, out int? tally, out string? error)
    {
        tally = null;
        var d = ReadWorldFile(DungeonFile(level), b => { var s = new DungeonState(); DungeonLevelCodec.Decode(b, s, level); return s; }, () => new DungeonState(), out error);
        if (d == null) return new();
        if (d.Tally.TryGetValue(level, out int t)) tally = t;
        return d.Rooms.Where(kv => Keys.Pair(kv.Key, out int l, out _) && l == level)
                .Select(kv => { Keys.Pair(kv.Key, out _, out int a); return (a, kv.Value); })
                .OrderBy(r => r.a).ToList();
    }

    /// <summary>
    /// A room's record removed, so the level's file holds it as a room never visited (a missing room reads
    /// as zero, DungeonState.LoadRoom): its standing monsters, chest and stamp go, and the game fills it
    /// afresh when it is next entered. The level's tally is left as it is.
    /// </summary>
    public EditResult ClearRoom(int level, int area) =>
        EditWorldFile(DungeonFile(level), b => { var s = new DungeonState(); DungeonLevelCodec.Decode(b, s, level); return s; }, () => new DungeonState(),
            d => d.Rooms.Remove(Keys.Pair(level, area)) ? null : $"Level {level} has no record of room {area}.",
            d => DungeonLevelCodec.Encode(d, level));

    // ------------------------------------------------------------------ the store, the pens

    /// <summary>The General Store's shelves.</summary>
    public StoreStock? Store(out string? error) => ReadWorldFile(W(SaveFolder.StoreName), StoreCodec.Decode, () => new StoreStock(), out error);

    /// <summary>
    /// How many of an item, at an alignment, are on the store's shelf: an item of MDATA3, any alignment,
    /// any count from 0 (0 empties the shelf). The game world's own rules - the alignments MDATA3 gives the
    /// item, the nine a sale stops adding at (FRMCTYS.BAS:263) - are the player's to break here; the game's
    /// prices read a fuller shelf as nine (StoreStock.PriceOf).
    /// </summary>
    public EditResult SetStoreCount(short itemId, ItemAlignment align, int count) =>
        NeedsGameData() ?? EditWorldFile(W(SaveFolder.StoreName), StoreCodec.Decode, () => new StoreStock(), store =>
        {
            if (GameData!.Item(itemId) is null) return $"There is no item {itemId} in MDATA3.";
            if (!Enum.IsDefined(align)) return $"{align} is not an alignment.";
            if (count < 0) return "A count is 0 or more (0 empties the shelf).";
            string key = $"{itemId}:{(int)align}";
            if (count == 0) store.Shelf.Remove(key); else store.Shelf[key] = count;
            return null;
        }, StoreCodec.Encode);

    /// <summary>The Confinement's pens.</summary>
    public Confinement? Pens(out string? error) => ReadWorldFile(W(SaveFolder.ConfinementName), ConfinementCodec.Decode, () => new Confinement { KeyedBy = Confinement.ByRef }, out error);

    /// <summary>
    /// How many of a creature, at an alignment, are penned: a monster of MDATA5, Good, Neutral or Evil
    /// whatever its own, any count from 0 (0 empties the pen). The nine a sale stops adding at is the
    /// player's to break; the game's prices read a fuller pen as nine. Unaligned is refused: the game moves
    /// such a pen to the creature's own alignment when it loads the pens (Confinement.RepairUnaligned), so
    /// the edit would not stay.
    /// </summary>
    public EditResult SetPenCount(int monster, ItemAlignment align, int count) =>
        NeedsGameData() ?? EditWorldFile(W(SaveFolder.ConfinementName), ConfinementCodec.Decode, () => new Confinement { KeyedBy = Confinement.ByRef }, pens =>
        {
            if (GameData!.MonsterAt(monster) is not Monster m) return $"There is no monster {monster} in MDATA5.";
            if (pens.KeyedBy != Confinement.ByRef) return "The pens are still keyed by the creatures' Ids (an older file): let the game move them first.";
            if (align == ItemAlignment.Unaligned || !Enum.IsDefined(align)) return "A pen is Good, Neutral or Evil: the game moves an Unaligned pen to the creature's own alignment when it loads.";
            if (count < 0) return "A count is 0 or more (0 empties the pen).";
            string key = $"{monster}:{(int)align}";
            if (count == 0) pens.Pens.Remove(key); else pens.Pens[key] = count;
            return null;
        }, ConfinementCodec.Encode);

    // ------------------------------------------------------------------ the Library, the Hall, the guildmasters, the guild log

    /// <summary>The Library's records, by key ("i:3" an item, "mr:12" a creature).</summary>
    public Librarian.Store? Library(out string? error) => ReadWorldFile(W(SaveFolder.LibraryName), LibraryCodec.Decode, () => new Librarian.Store(), out error);

    /// <summary>A Library record forgotten: the item or creature unknown to the Library again.</summary>
    public EditResult RemoveLibraryEntry(string key) =>
        EditWorldFile(W(SaveFolder.LibraryName), LibraryCodec.Decode, () => new Librarian.Store(),
            lib => lib.Entries.Remove(key) ? null : $"The Library has no record {key}.", LibraryCodec.Encode);

    /// <summary>The Hall of Records (a new game's, HallRecords.Fresh, when there is no file yet).</summary>
    public HallRecords? Hall(out string? error) => ReadWorldFile(W(SaveFolder.RecordsName), RecordsCodec.Decode, HallRecords.Fresh, out error);

    /// <summary>A record of the Hall put back to the one a new game starts with (HallRecords.Fresh, the original's seeded board).</summary>
    public EditResult ResetHallRecord(HallRecords.Kind kind) =>
        EditWorldFile(W(SaveFolder.RecordsName), RecordsCodec.Decode, HallRecords.Fresh, hall =>
        {
            if (!HallRecords.Fresh().Records.TryGetValue((int)kind, out var fresh)) return $"A new game has no {kind} record to put back.";
            hall.Records[(int)kind] = fresh;
            return null;
        }, RecordsCodec.Encode);

    /// <summary>Who holds each guild.</summary>
    public Guildmasters? Masters(out string? error) => ReadWorldFile(W(SaveFolder.GuildmastersName), GuildmastersCodec.Decode, () => new Guildmasters(), out error);

    /// <summary>
    /// A guild's master put back to its seeded one, as a deleted master's seat is (Guildmasters.Vacate,
    /// then sub0565 True, which notes the appointment in the guild log). A guild with no seeded master
    /// is left empty.
    /// </summary>
    public EditResult ResetGuildmaster(int guild)
    {
        if (NeedsGameData() is EditResult nd) return nd;
        bool seeded = false;
        var r = EditWorldFile(W(SaveFolder.GuildmastersName), GuildmastersCodec.Decode, () => new Guildmasters(), gm =>
        {
            if (guild < 0 || guild >= GuildData.All.Count) return $"There is no guild {guild} in MDATA1.";
            var h = gm.For(guild);
            if (Guildmasters.IsSeeded(guild, h)) return $"The {GuildData.All[guild].Name} guild has its seeded master already.";
            if (h.Name == "" && h.Id == null && guild >= Guildmasters.Seeded.Length) return "That guild has no master.";
            gm.Held.Remove(guild);
            if (guild < Guildmasters.Seeded.Length) seeded = true;
            return null;
        }, GuildmastersCodec.Encode);
        if (r.Ok && seeded)
        {
            // the seat filled as the game fills it, with the guild log's line
            var gm = Guildmasters.Load(Source);
            gm.Seed(Source);
            Reload();
        }
        return r;
    }

    /// <summary>The guild log's lines, oldest first.</summary>
    public List<GuildLog.Entry>? GuildLogEntries(out string? error) => ReadWorldFile(W(SaveFolder.GuildLogName), GuildLogCodec.Decode, () => new List<GuildLog.Entry>(), out error);

    /// <summary>One line of the guild log removed (by its place, oldest first).</summary>
    public EditResult RemoveGuildLogEntry(int index) =>
        EditWorldFile(W(SaveFolder.GuildLogName), GuildLogCodec.Decode, () => new List<GuildLog.Entry>(), log =>
        {
            if (index < 0 || index >= log.Count) return "There is no such line in the guild log.";
            log.RemoveAt(index);
            return null;
        }, GuildLogCodec.Encode);

    // ------------------------------------------------------------------ mods, backups (read only)

    /// <summary>Every file of the mods' folders, by mod.</summary>
    public List<ModFile> ModFiles() =>
        _snapshot.Under(SaveFolder.ModsName).Select(kv =>
        {
            string rest = kv.Key[(SaveFolder.ModsName.Length + 1)..];
            int slash = rest.IndexOf('/');
            return new ModFile(slash < 0 ? "(no mod)" : rest[..slash], kv.Key, kv.Value.Length);
        }).ToList();

    /// <summary>A mod's file as text (UTF-8), or a line of what it is when it is not text.</summary>
    public string ModFileText(string rel)
    {
        if (!_snapshot.Files.TryGetValue(rel, out var bytes)) return "(gone)";
        if (bytes.Any(b => b == 0)) return $"({bytes.Length} bytes, not text)";
        return new UTF8Encoding(false, false).GetString(bytes);
    }

    /// <summary>The backups in <c>backups/</c> (step 8's: daily and event zips), the newest first (not the snapshot's: backups are not the world). An event backup's kind without its "before-".</summary>
    public List<BackupFile> BackupFiles()
    {
        if (!IsFolder) return new();
        return WorldBackups.List(Source).Select(b => new BackupFile(b.Path, b.Name,
            b.IsDaily ? WorldBackups.DailyKind : b.Kind[WorldBackups.EventPrefix.Length..], b.Taken, b.Bytes)).ToList();
    }

    /// <summary>
    /// A backup taken now, by the player's word (the Backups page's Backup button; the tool takes none of
    /// its own): the game's own daily backup, <see cref="WorldBackups.TakeDaily"/> - the world packed,
    /// checked against its manifest, put in place as <c>backups/daily-&lt;stamp&gt;.zip</c> (or the newest
    /// daily's time refreshed when the world is the same), each character log then compacted against it
    /// and the dailies past the game's number removed - then the world read again. Refused on a world
    /// open read-only.
    /// </summary>
    public EditResult TakeBackup()
    {
        if (ReadOnly) return EditResult.Refused("Read-only", "This world is open read-only: " + ReadOnlyReason);
        if (!IsFolder) return EditResult.Refused("Sorry!", "Only a world in a folder has backups.");
        WorldBackups.DailyResult r;
        try { r = WorldBackups.TakeDaily(Source, _options.Clock().ToLocalTime()); }
        catch (Exception e) { return EditResult.Refused("Sorry!", "No backup was taken: " + e.Message); }
        Reload();
        return new EditResult { Ok = true, Backup = r.Backup?.Path };
    }

    /// <summary>
    /// The world put back as a backup holds it (docs/design/SAVES-0.2.md 8, "Restore"): step 8's
    /// <see cref="WorldBackups.Restore"/> - the zip checked whole (a damaged one, or one of the 0.1 files
    /// kept before a conversion, changes nothing), no backup of the world first (the owner's call, 2026-11-29: Backup is the
    /// player's), every file of the zip written, and only then the world files it lacks removed - then the world
    /// read again. Refused on a world open read-only.
    /// </summary>
    public EditResult RestoreBackup(string zip)
    {
        if (ReadOnly) return EditResult.Refused("Read-only", "This world is open read-only: " + ReadOnlyReason);
        WorldBackups.RestoreResult r;
        try { r = WorldBackups.Restore(Source, zip, _options.Clock().ToLocalTime(), keepFirst: false); }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return EditResult.Refused("Sorry!", "The backup was not restored: " + e.Message);
        }
        Reload();
        return new EditResult { Ok = true };
    }

    /// <summary>What a backup holds: its files and its characters (each log replayed), read from the zip only.</summary>
    public static BackupPreview PreviewBackup(string zip)
    {
        try
        {
            var s = WorldSnapshot.Load(zip);
            return new BackupPreview(s.Files.Count, ToolCharacter.ListAll(s), null);
        }
        catch (Exception e) { return new BackupPreview(0, Array.Empty<ToolCharacter>(), $"{e.GetType().Name}: {e.Message}"); }
    }
}
