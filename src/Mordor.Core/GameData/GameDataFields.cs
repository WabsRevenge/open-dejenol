namespace Mordor.Core.GameData;

/// <summary>The five tables a copy of the game data can be edited in.</summary>
public enum GameDataKind { Items, Monsters, Spells, Races, Guilds }

/// <summary>How a field is stored: VB3's Integer, Long and Single, little endian; or the record's name.</summary>
public enum GameDataFieldType { Name, Int16, Int32, Single }

/// <summary>
/// One field of a record: its name, where it is, how it is stored, what it may hold, and whether it
/// may be edited at all.
///
/// <para>The name is the one the port's loader gives the value (Models.cs, RaceData.cs, GuildData.cs:
/// the names of libDejenol, which follow Wabbit's Editor, the community's MDATA editor), with an
/// element's index in brackets: <c>StatsRequired[2]</c> is <c>Item.StatsRequired[2]</c>. So an editor
/// and a check can find the value a field becomes in the game.</para>
///
/// <para>The offset is counted from the end of the record's name. Every record of these files
/// begins with its name as VB3 Puts a variable-length String inside a type - a two-byte length and
/// the characters - and the fields follow it, so where a field is in the file depends on the name
/// before it (<see cref="GameDataTable"/> works it out).</para>
/// </summary>
public sealed class GameDataField
{
    public GameDataField(string name, string label, GameDataFieldType type, int offset, double min, double max,
                         bool wholeNumber = false, string? readOnlyBecause = null)
    {
        Name = name; Label = label; Type = type; Offset = offset; Min = min; Max = max;
        WholeNumber = wholeNumber; ReadOnlyBecause = readOnlyBecause;
    }

    /// <summary>The loader's name for the value, with an element's index in brackets.</summary>
    public string Name { get; }

    /// <summary>A caption for an editor.</summary>
    public string Label { get; }

    public GameDataFieldType Type { get; }

    /// <summary>Bytes after the end of the record's name; -1 for the name itself.</summary>
    public int Offset { get; }

    /// <summary>The smallest and largest value the field may be given: its stored type's range.</summary>
    public double Min { get; }
    public double Max { get; }

    /// <summary>A Single the game reads as a whole number (the guild's highest spell level, <c>(int)</c> on load).</summary>
    public bool WholeNumber { get; }

    /// <summary>Why the field cannot be edited, or null when it can.</summary>
    public string? ReadOnlyBecause { get; }

    public bool Editable => ReadOnlyBecause == null;

    /// <summary>The stored size in bytes (a name's is its own).</summary>
    public int Size => Type switch { GameDataFieldType.Int16 => 2, GameDataFieldType.Int32 => 4, GameDataFieldType.Single => 4, _ => 0 };

    public override string ToString() => $"{Name} ({Type} at name+{Offset})";
}

/// <summary>
/// Where a table is in its file and what its records hold: the file, its record length, where the
/// count and the first record are, and the fields in record order. Only the fields the port's
/// loaders read and keep are here; every other byte of a record - the ones the loaders step over or
/// read and drop, and the tail after the last field - is left exactly as it is.
/// </summary>
public sealed class GameDataLayout
{
    internal GameDataLayout(GameDataKind kind, string file, int recordLength, string loader, IReadOnlyList<GameDataField> fields, int fieldsEnd)
    {
        Kind = kind; File = file; RecordLength = recordLength; Loader = loader; Fields = fields; FieldsEnd = fieldsEnd;
    }

    public GameDataKind Kind { get; }

    /// <summary>The data file, as the game folder names it.</summary>
    public string File { get; }

    /// <summary>The record length the file is opened with (MdrLoader, MdrWriter).</summary>
    public int RecordLength { get; }

    /// <summary>The game's loader that reads the table, for messages and the docs.</summary>
    public string Loader { get; }

    /// <summary>The name first, then the fields in record order.</summary>
    public IReadOnlyList<GameDataField> Fields { get; }

    /// <summary>How far after the name the loader reads: the end of its last field.</summary>
    public int FieldsEnd { get; }

    /// <summary>The longest name a record has room for with every field the loader reads after it.</summary>
    public int MaxNameLength => RecordLength - 2 - FieldsEnd;

    public GameDataField Name => Fields[0];

    public GameDataField? Field(string name) => Fields.FirstOrDefault(f => f.Name == name);
}

/// <summary>
/// The five tables' fields, offset by offset, from the loaders' own read order: MdrLoader.LoadItems
/// (MDATA3, Len 125), LoadMonsters (MDATA5, Len 160), LoadSpells (MDATA2, Len 75), LoadRaces and
/// LoadGuilds (MDATA1, Len 260; Mdata1.Read finds the tables). Each Get there is one field here, in
/// the same order and size, so the offsets cannot drift from what the game reads; a selfcheck holds
/// the two together field by field.
///
/// <para>The range of a field is its stored type's: the game reads every one with a plain Get and
/// bounds none of them on the way in (MODULE1.BAS:678-886), so there is no narrower rule to hold an
/// edit to. A Single must be a finite number.</para>
///
/// <para>Read only, and why: a record's <c>Id</c> in items, monsters and spells, which the saves and
/// the other tables refer to (a pack or bank slot's ItemId, a companion's MonsterId, an item's
/// SpellId, the Library and the Hall's monster ids); and the names of races and guilds, which a
/// character keeps by name (<see cref="RaceData.ByName"/>, <see cref="GuildData.ByName"/>), so a
/// renamed one would no longer be found. Records are edited, never added or taken away: the saves
/// refer to table rows too (the Library, the pens and the rooms by a monster's place in the table).</para>
/// </summary>
public static class GameDataFields
{
    private const string IdUsed = "The saves and the other tables refer to a record by its Id, so it is not edited.";
    private const string NameKept = "A character keeps its race and guilds by name, so a renamed one would no longer be found.";

    private static readonly string[] Stats7 = { "STR", "INT", "WIS", "CON", "CHA", "DEX", "seventh (unused)" };

    private sealed class Builder
    {
        private readonly List<GameDataField> _fields = new();
        private int _at;

        public Builder(string? nameReadOnly) =>
            _fields.Add(new GameDataField("Name", "Name", GameDataFieldType.Name, -1, 0, 0, readOnlyBecause: nameReadOnly));

        public Builder I16(string name, string label, string? readOnly = null)
        {
            _fields.Add(new GameDataField(name, label, GameDataFieldType.Int16, _at, short.MinValue, short.MaxValue, readOnlyBecause: readOnly));
            _at += 2;
            return this;
        }

        public Builder I32(string name, string label)
        {
            _fields.Add(new GameDataField(name, label, GameDataFieldType.Int32, _at, int.MinValue, int.MaxValue));
            _at += 4;
            return this;
        }

        public Builder F32(string name, string label, bool whole = false)
        {
            // a whole number in a Single: up to 2^24, as far as a Single holds every whole number exactly
            double max = whole ? 16_777_216 : float.MaxValue;
            _fields.Add(new GameDataField(name, label, GameDataFieldType.Single, _at, -max, max, whole));
            _at += 4;
            return this;
        }

        /// <summary>An array of Integers: <paramref name="stored"/> in the record, the first <paramref name="kept"/> kept by the loader.</summary>
        public Builder I16s(string name, int stored, int kept, Func<int, string> label)
        {
            for (int i = 0; i < stored; i++)
            {
                if (i < kept) _fields.Add(new GameDataField($"{name}[{i}]", label(i), GameDataFieldType.Int16, _at, short.MinValue, short.MaxValue));
                _at += 2;
            }
            return this;
        }

        public Builder F32s(string name, int count, Func<int, string> label, bool whole = false)
        {
            for (int i = 0; i < count; i++) F32($"{name}[{i}]", label(i), whole);
            return this;
        }

        /// <summary>Bytes the loader steps over, or reads and drops: left as they are.</summary>
        public Builder Skip(int bytes) { _at += bytes; return this; }

        public GameDataLayout Done(GameDataKind kind, string file, int recordLength, string loader) =>
            new(kind, file, recordLength, loader, _fields, _at);
    }

    private static string Stat(int i) => i < Stats7.Length ? Stats7[i] : $"#{i}";

    /// <summary>MDATA3, as MdrLoader.LoadItems reads a record.</summary>
    public static readonly GameDataLayout Items = new Builder(null)
        .I16("Id", "Id", IdUsed).I16("Att", "Attack").I16("Def", "Defence").I32("Price", "Price")
        .I16("Floor", "Level found").I16("Rarity", "Rarity").I32("Abilities", "Abilities (bits)")
        .I16("Swings", "Swings").I16("SpecialType", "Special type").I16("SpellIndex", "Spell index").I16("SpellId", "Spell id")
        .I32("Charges", "Charges").I32("Guilds", "Guilds (bits)").I16("LevelScale", "Level scale").F32("DamageMod", "Damage modifier")
        .I32("AlignmentFlags", "Alignments (bits)").I16("NHands", "Hands").I16("Type", "Type").I32("ResistanceFlags", "Resistances (bits)")
        .I16s("StatsRequired", 7, 7, i => "Required " + Stat(i))
        .I16s("StatsMod", 7, 7, i => "Modifies " + Stat(i))
        .I16("Cursed", "Cursed").I16("SpellLvl", "Spell level").I16("ClassRestricted", "Guild restricted")
        .Done(GameDataKind.Items, "MDATA3.MDR", MdrWriter.ItemRecordLength, "MdrLoader.LoadItems");

    /// <summary>MDATA5, as MdrLoader.LoadMonsters reads a record.</summary>
    public static readonly GameDataLayout Monsters = new Builder(null)
        .I16("Att", "Attack").I16("Def", "Defence").I16("Id", "Id", IdUsed).I16("Hits", "Hits")
        .I16("NumGroups", "Groups").I16("PicId", "Picture").I16("LockedChance", "Locked chance").I16("LevelFound", "Level found")
        .I16s("Resistances", 12, 12, i => $"Resistance {i}")
        .I32("SpecialPropertyFlags", "Special properties (bits)").I32("SpecialAttackFlags", "Special attacks (bits)").I32("SpellFlags", "Spells (bits)")
        .I16("Chance", "Chance")
        .I16s("BoxChance", 4, 4, i => $"Box chance {i}")
        .I16("AlignmentValue", "Alignment").I16("InGroup", "In group")
        .I32("GoldFactor", "Gold factor").I32("TrapFlags", "Traps (bits)").I16("GuildLevel", "Guild level")
        .I16s("Stats", 7, 7, i => Stat(i))
        .I16("Type", "Class").F32("DamageMod", "Damage modifier")
        .I16("CompanionType", "Companion class").I16("CompanionSpawnMode", "Companion spawn mode").I16("CompanionId", "Companion id")
        .I16s("Items", 11, 11, i => $"Item {i}")
        .I16("Subtype", "Subclass").I16("CompanionSubtype", "Companion subclass").I16("Size", "Size")
        .I16("ItemDropLevel", "Item drop level").I16("ItemChance", "Item chance")
        .Done(GameDataKind.Monsters, "MDATA5.MDR", MdrWriter.MonsterRecordLength, "MdrLoader.LoadMonsters");

    /// <summary>MDATA2, as MdrLoader.LoadSpells reads a record.</summary>
    public static readonly GameDataLayout Spells = new Builder(null)
        .I16("Id", "Id", IdUsed).I16("Category", "Category").I16("Level", "Level").I16("U4", "Cost factor (U4)")
        .I16("KillEffect", "Kill effect").I16("AffectMonster", "Affects monsters").I16("AffectGroup", "Affects groups")
        .I16("Damage1", "Damage 1").I16("Damage2", "Damage 2").I16("SpecialEffect", "Special effect").I16("Effect", "Effect")
        .I16s("Required", 7, 7, i => "Required " + Stat(i))
        .I16("ResistIndex", "Resisted by")
        .Done(GameDataKind.Spells, "MDATA2.MDR", MdrWriter.SpellRecordLength, "MdrLoader.LoadSpells");

    /// <summary>MDATA1's races, as MdrLoader.LoadRaces reads a record: the seventh stat and the twelfth resistance are read and dropped.</summary>
    public static readonly GameDataLayout Races = new Builder(NameKept)
        .I16s("Min", 7, 6, i => "Lowest " + Stat(i))
        .I16s("Max", 7, 6, i => "Highest " + Stat(i))
        .I16s("Resistances", 12, Effects.ResistanceKinds, i => $"Resistance {i}")
        .I32("AlignMask", "Alignments (bits)").I16("Size", "Size").I16("BonusPoints", "Bonus points").I16("MaxAge", "Greatest age")
        .F32("ExpFactor", "Experience factor")
        .Done(GameDataKind.Races, "MDATA1.MDR", Mdata1.RecordLength, "MdrLoader.LoadRaces");

    /// <summary>
    /// MDATA1's guilds, as MdrLoader.LoadGuilds reads a record: a word after the experience factor,
    /// and a word and a Single before the quest percentage, are read and dropped, as is the seventh
    /// required stat.
    /// </summary>
    public static readonly GameDataLayout Guilds = new Builder(NameKept)
        .I16("AvgHits", "Hits a level (AH)").I16("HitsCapLevel", "Level of late hits (ML)").I16("LateHits", "Late hits (MH)")
        .F32("ExpFactor", "Experience factor (EP)").Skip(2)
        .I16s("ReqStats", 7, 6, i => "Required " + Stat(i))
        .I32("AlignMask", "Alignments (bits)")
        .F32s("Abilities", 7, i => i < Rules.AbilityNames.Length ? Rules.AbilityNames[i] : "seventh ability (unused)")
        .Skip(2).Skip(4).I16("QuestPercent", "Quest percentage")
        .F32s("SpellRate", 19, i => $"Spell category {i}: guild levels a spell level")
        .F32s("SpellMax", 19, i => $"Spell category {i}: highest spell level", whole: true)
        .I32("RaceMask", "Races (bits)").I16("GoldFactor", "Gold factor").F32("ItemUseFactor", "Item use factor")
        .F32("AttPerLevel", "Attack a level").F32("DefPerLevel", "Defence a level")
        .I16("AdMaxLevel", "Last level of A/D").F32("AdEvery", "A/D every so many levels")
        .Done(GameDataKind.Guilds, "MDATA1.MDR", Mdata1.RecordLength, "MdrLoader.LoadGuilds");

    public static GameDataLayout For(GameDataKind kind) => kind switch
    {
        GameDataKind.Items => Items,
        GameDataKind.Monsters => Monsters,
        GameDataKind.Spells => Spells,
        GameDataKind.Races => Races,
        _ => Guilds,
    };

    public static IReadOnlyList<GameDataLayout> All { get; } = new[] { Items, Monsters, Spells, Races, Guilds };
}
