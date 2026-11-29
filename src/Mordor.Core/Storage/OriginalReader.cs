using Mordor.Core.Import;

namespace Mordor.Core.Storage;

public sealed partial class SaveWorld
{
    /// <summary>
    /// What <see cref="OriginalReader"/> found to say about an original DATA folder - every
    /// <see cref="ImportNote"/> the import's reading gives (a field the port works out, a value it has
    /// no place for, a record past the count) - in the order found; empty for any other source.
    /// </summary>
    public List<ImportNote> OriginalNotes { get; } = new();
}

/// <summary>
/// The game's tables the original's save files are read and written against: MDATA3's items and MDATA5's
/// monsters in table order (the saves index both), each file's stamp in its record 2 (MDATA6 and
/// MDATA15 carry it, and a store or pens file whose stamp differs is re-mapped by the original,
/// MODULE1.BAS:781-787), and each level's area count from MDATA11's headers (the respawn tally
/// sub04A3 starts every level of MDATA10 with, MAINMOD.BAS:802-847).
/// </summary>
public sealed record OriginalTables(IReadOnlyList<Item> Items, IReadOnlyList<Monster> Monsters, short ItemStamp, short MonsterStamp,
                                    IReadOnlyList<int> LevelAreas)
{
    /// <summary>The tables of a game folder (or a copy of its game data): MDATA3, MDATA5 and MDATA11, read only.</summary>
    public static OriginalTables FromGameFolder(string dir)
    {
        string F(string n) => GameFiles.DataFile(dir, n);
        short Stamp(string file, int len) => VbFile.Open(F(file), len)?.Integer(2) ?? 0;
        var levels = MdrLoader.LoadDungeon(F("MDATA11.MDR")).Select(f => f.HeaderAreaCount).ToList();
        return new OriginalTables(MdrLoader.LoadItems(F("MDATA3.MDR")), MdrLoader.LoadMonsters(F("MDATA5.MDR")),
                                  Stamp("MDATA3.MDR", 125), Stamp("MDATA5.MDR", 160), levels);
    }
}

/// <summary>
/// Reads the original game's DATA folder into a <see cref="SaveWorld"/> (docs/design/SAVES-0.2.md 10.3,
/// the "Original" row): <see cref="OriginalSaves"/> does the reading, field by field, exactly as the
/// import does, and this puts what it read where the model keeps it. Nothing is written; every file
/// is opened for reading only.
///
/// - Each MDATA4 record that holds a character is a <see cref="SavedCharacter"/> named
///   <c>MDATA4.MDR record N</c>; one the port cannot read (its race or current guild not in MDATA1) is
///   unreadable, with the import's reason.
/// - The roster (<see cref="SaveWorld.RosterRecords"/>) is MDATA4's record order: slot <c>s</c> is
///   record <c>s + 3</c>, a blanked (deleted) record a blank slot, so the original's record numbers
///   survive original -> model -> original (3.2). A record past the count, which the original does not
///   list, is not read (the import's note says so) and is a blank slot like a deleted one.
/// - The remembered parties (MDATA12) by name, the world's files as the import reads them, the
///   deepest level reached (MDATA8 record 2) into the dungeon.
/// - Names are decoded as Windows-1252 (<see cref="Cp1252"/>), as the game's ANSI text is.
///
/// Ids are not given here; <see cref="SaveWorld.AssignIds"/> gives them, as for a 0.1 folder. The
/// original compares names case-sensitively in some places and ignoring case in others (MDATA4's load
/// ignores it, fn04CD), so <c>Bob</c> and <c>bob</c> are two characters here, both read.
/// </summary>
public static class OriginalReader
{
    /// <summary>The <see cref="SavedCharacter.FileName"/> of the character in MDATA4 record <paramref name="record"/>.</summary>
    public static string RecordName(int record) => $"MDATA4.MDR record {record}";

    /// <summary>The DATA folder against a game's tables (<see cref="OriginalTables.FromGameFolder"/>); MDATA1 loaded.</summary>
    public static SaveWorld Read(string dataDir, OriginalTables tables) => Read(dataDir, tables.Items, tables.Monsters);

    /// <summary>
    /// The DATA folder <paramref name="dataDir"/> (or the game folder with DATA inside it), against the
    /// game's tables: MDATA1 loaded (<see cref="RaceData"/>, <see cref="GuildData"/>), and
    /// <paramref name="items"/> and <paramref name="monsters"/> MDATA3 and MDATA5 in table order.
    /// Throws when there is no MDATA4.MDR there.
    /// </summary>
    public static SaveWorld Read(string dataDir, IReadOnlyList<Item> items, IReadOnlyList<Monster> monsters)
    {
        string dir = OriginalSaves.FindDataDir(dataDir)
                     ?? throw new FileNotFoundException($"There is no MDATA4.MDR in {dataDir} or its DATA folder.", Path.Combine(dataDir, "MDATA4.MDR"));
        var src = OriginalSaves.Read(dir, items, monsters);
        var w = new SaveWorld { Source = dir, FromZip = false, Format = 0, WrittenBy = "Mordor " + VbLayout.Version };
        w.OriginalNotes.AddRange(src.Notes);

        // ---- the characters, and MDATA4's record order as the roster
        int last = src.Characters.Count == 0 ? 2 : src.Characters.Max(c => c.Record);
        var records = new List<string>();
        for (int rec = 3; rec <= last; rec++)
        {
            var ic = src.Characters.FirstOrDefault(c => c.Record == rec);
            records.Add(ic?.Name ?? "");
            if (ic == null) continue;
            w.Characters.Add(ic.Character != null
                ? new SavedCharacter { FileName = RecordName(rec), Status = CharacterStatus.Ok, Character = ic.Character }
                : new SavedCharacter { FileName = RecordName(rec), Status = CharacterStatus.Unreadable, Reason = ic.Refusal });
            if (ic.Character == null)
                w.Notes.Add(new SaveNote(SaveNoteKind.Damaged, RecordName(rec), $"\"{ic.Name}\" cannot be read: {ic.Refusal}"));
        }
        if (src.Files.Any(f => f.Name == "MDATA4.MDR" && f.Status.StartsWith("read", StringComparison.Ordinal))) w.RosterRecords = records;

        foreach (var p in src.Parties)
            w.Parties.Add(new RememberedParty("MDATA12.MDR", p.Leader, p.Members));

        // ---- the world
        w.Automap = src.Automap;
        if (src.Dungeon != null || src.DeepestReached != null)
        {
            var d = src.Dungeon ?? new DungeonState();
            if (src.DeepestReached is int deepest) d.DeepestReached = deepest;
            w.Dungeon = d;
        }
        w.Library = src.Library;
        w.Records = src.Hall;
        w.Store = src.Store;
        w.Confinement = src.Pens;
        w.Guildmasters = src.Guildmasters;
        w.GuildLog = src.GuildLog;

        foreach (var f in src.Files.Where(f => f.Status.StartsWith("refused", StringComparison.Ordinal)))
            w.Notes.Add(new SaveNote(SaveNoteKind.Damaged, f.Name, f.Status));
        return w;
    }
}
