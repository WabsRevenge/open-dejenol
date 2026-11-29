namespace Mordor.Core.Storage;

/// <summary>
/// A whole saves folder held in memory: the one model every reader of the saves redesign fills
/// (0.1 now, <see cref="V01Reader"/>; the original's and 0.2's later) and every writer writes from
/// (docs/design SAVES-0.2, 10.3). Nothing here touches a file.
///
/// What it holds is what the folder holds, as the game would read it, and nothing settled for it:
/// the characters with the file each came from, the roster's records, the remembered parties by name
/// (as 0.1 keeps them), the shared world, the mods' files verbatim, the rest listed, and
/// <see cref="Notes"/> on whatever was odd. A world file that is not there is null here - the game
/// would start it afresh, and which fresh one is for the writer to decide - and so is one that would
/// not read, with a note saying so.
/// </summary>
public sealed partial class SaveWorld
{
    /// <summary>What was read: the folder, or the zip file, as it was given.</summary>
    public string Source { get; init; } = "";

    /// <summary>Read from a zip rather than a folder.</summary>
    public bool FromZip { get; init; }

    /// <summary>
    /// Every file in the source, verbatim, by its path inside it (forward slashes, the zip's or the
    /// folder's own spelling), in ordinal order. Everything below is read from these.
    /// </summary>
    public SortedDictionary<string, byte[]> Entries { get; } = new(StringComparer.Ordinal);

    /// <summary>saves-format.json: the layout number and the version that wrote it; (0, "") when there is none.</summary>
    public int Format { get; set; }
    public string WrittenBy { get; set; } = "";

    /// <summary>Every top-level file that holds a character or was taken for one, in file-name order (ordinal).</summary>
    public List<SavedCharacter> Characters { get; } = new();

    /// <summary>The characters in <c>last-good</c> (<see cref="SaveRecovery.Keep"/>'s copies), as <see cref="Characters"/> are read.</summary>
    public List<SavedCharacter> LastGood { get; } = new();

    /// <summary>roster.json's records as stored (MDATA4 order), "" for a blanked record; null when there is no roster.</summary>
    public List<string>? RosterRecords { get; set; }

    /// <summary>The remembered parties (MDATA12), one per party-&lt;leader&gt;.json, by name as 0.1 keeps them, in file-name order.</summary>
    public List<RememberedParty> Parties { get; } = new();

    // ---- the shared world: null when the file is not there or would not read (see Notes)

    /// <summary>automap.json (MDATA8).</summary>
    public SharedMap? Automap { get; set; }

    /// <summary>
    /// dungeon.json and the level files (MDATA10), with the deepest level reached: every level, as
    /// <see cref="DungeonState.Load"/> reads them, an old single dungeon.json read in memory and not
    /// split (<see cref="DungeonState.FromSingleFile"/>). Null when there is no dungeon file at all.
    /// </summary>
    public DungeonState? Dungeon { get; set; }

    /// <summary>library.json (MDATA13), creature records keyed by Id left unsettled (<see cref="Librarian.Store.MonstersUnsettled"/>).</summary>
    public Librarian.Store? Library { get; set; }

    /// <summary>records.json, the Hall of Records (MDATA14).</summary>
    public HallRecords? Records { get; set; }

    /// <summary>store.json, the shelves (MDATA6).</summary>
    public StoreStock? Store { get; set; }

    /// <summary>confinement.json, the pens (MDATA15), as stored: a file keyed by Id is not moved across (<see cref="Confinement.KeyedBy"/>).</summary>
    public Confinement? Confinement { get; set; }

    /// <summary>guildmasters.json (MDATA7), as stored: nobody seeded.</summary>
    public Guildmasters? Guildmasters { get; set; }

    /// <summary>MDATA9.MDR, the guild log, oldest first.</summary>
    public List<GuildLog.Entry>? GuildLog { get; set; }

    // ---- the rest

    /// <summary>The bundled mods' own files at the top level (<see cref="V01Reader.ModFileNames"/>), verbatim, by name.</summary>
    public SortedDictionary<string, byte[]> ModFiles { get; } = new(StringComparer.Ordinal);

    /// <summary>Every other file at the top level - settings.ini, the logs, the guild log's spare copy, leftovers, the player's own - by name; the bytes are in <see cref="Entries"/>.</summary>
    public List<string> OtherFiles { get; } = new();

    /// <summary>The folders at the top level (last-good, damaged, BACKUP, the player's own), by name; their files are in <see cref="Entries"/>.</summary>
    public List<string> Folders { get; } = new();

    /// <summary>What was odd, in the order it was found.</summary>
    public List<SaveNote> Notes { get; } = new();

    /// <summary>The character read from this top-level file, or null.</summary>
    public SavedCharacter? CharacterIn(string fileName) =>
        Characters.FirstOrDefault(c => string.Equals(c.FileName, fileName, StringComparison.Ordinal));

    /// <summary>The notes of one kind.</summary>
    public IEnumerable<SaveNote> NotesOf(SaveNoteKind kind) => Notes.Where(n => n.Kind == kind);
}

/// <summary>Whether a file taken for a character read as one.</summary>
public enum CharacterStatus
{
    /// <summary>It read, as <see cref="Character.Load"/> reads it.</summary>
    Ok,
    /// <summary>It did not: not JSON, cut short, or a race or guild not in MDATA1 (<see cref="SavedCharacter.Reason"/>).</summary>
    Unreadable,
}

/// <summary>One character file of a saves folder.</summary>
public sealed class SavedCharacter
{
    /// <summary>The file's path inside the source, as it is spelled there ("Who.json", "last-good/Bob.json").</summary>
    public string FileName { get; init; } = "";

    public CharacterStatus Status { get; init; }

    /// <summary>Why it did not read; null when it did.</summary>
    public string? Reason { get; init; }

    /// <summary>The character as read; null when it did not read.</summary>
    public Character? Character { get; init; }

    /// <summary>The character id in the 0.2 world, given by <see cref="SaveWorld.AssignIds"/> (and put on <see cref="Character"/> too); null until then, and for a file that did not read.</summary>
    public string? Id { get; set; }

    /// <summary>
    /// The file name in <c>characters/</c> a conversion keeps this character's 0.1 file under, its bytes
    /// unchanged, when it could not convert it cleanly (<see cref="Converter.Prepare"/>); null when it is
    /// converted. Such a character has no id in the converted world.
    /// </summary>
    public string? KeptAs { get; set; }

    /// <summary>The name the character holds, or "" when it did not read.</summary>
    public string Name => Character?.Name ?? "";

    public override string ToString() => Status == CharacterStatus.Ok ? $"{FileName}: {Name}" : $"{FileName}: unreadable ({Reason})";
}

/// <summary>A remembered party (MDATA12) as 0.1 keeps it: the leader's name and the members' names, the leader among them.</summary>
public sealed record RememberedParty(string FileName, string Leader, IReadOnlyList<string> Members);

/// <summary>What kind of oddity a <see cref="SaveNote"/> is.</summary>
public enum SaveNoteKind
{
    /// <summary>Two or more files whose names differ only in case (Bob.json and bob.json): one folder on Windows or macOS cannot hold them.</summary>
    CaseTwins,
    /// <summary>A world file (roster.json, store.json, ...) or a level's file holds a character.</summary>
    CharacterInWorldFile,
    /// <summary>A mod's file (kaizen.json, ...) holds a character: the mod and the character have shared it.</summary>
    CharacterInModFile,
    /// <summary>A character's file is not the name 0.1 saves it under (<see cref="SaveFolder.V01.CharacterFileName"/>), which 0.1 would rename where it can.</summary>
    FileNameNotTheRule,
    /// <summary>The old single dungeon.json (0.1.8 and before), read in memory and not split.</summary>
    UnsplitDungeon,
    /// <summary>A file that would not read: a character, a world file, the guild log's tail, a party file.</summary>
    Damaged,
    /// <summary>SafeFile's temp (<c>*.tmp</c>) left by a write that never finished.</summary>
    LeftoverTemp,
    /// <summary>A file the Library or a mod moved aside (<c>*.bad-*</c>).</summary>
    SetAside,
    /// <summary>A file at the top level that 0.1 did not write (the player's, or another mod's).</summary>
    UnknownFile,
    /// <summary>A folder at the top level that 0.1 did not make.</summary>
    UnknownFolder,
    /// <summary>The zip held the folder inside one folder of its own, which was read as the saves folder.</summary>
    ZipFolder,
    /// <summary>The marker says a newer layout than 0.1's.</summary>
    NewerFormat,
    /// <summary>A file of a folder that could not be read at all (held, or not allowed); left out.</summary>
    NotRead,
    /// <summary>
    /// <see cref="SaveWorld.AssignIds"/>: a name that refers to a character - a roster record, a party's
    /// leader or member, a carried body, a guildmaster - is no character's, or more than one's, or the
    /// character is already in that place; the reference is dropped (a guildmaster is kept as a name only).
    /// </summary>
    UnresolvedName,
    /// <summary><see cref="SaveWorld.AssignIds"/>: a character the roster has no record of, given a slot at the end.</summary>
    NotInRoster,
    /// <summary><see cref="SaveWorld.AssignIds"/>: a character file already holding an id that is not one, or another file's, given a new one.</summary>
    IdReplaced,
    /// <summary><see cref="Converter.Prepare"/>: a character not converted cleanly (a name to change, a file shared with a world or mod file), kept as its 0.1 file in <c>characters/</c> (<see cref="SavedCharacter.KeptAs"/>).</summary>
    KeptAsV01,
}

/// <summary>Something odd in a saves folder: what kind, which file it is about, and what is so.</summary>
public sealed record SaveNote(SaveNoteKind Kind, string Subject, string Text)
{
    public override string ToString() => $"{Kind} {Subject}: {Text}";
}
