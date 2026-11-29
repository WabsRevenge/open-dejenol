using System.Globalization;

namespace Mordor.Core.Storage.Tool;

/// <summary>
/// The game's tables as the Save Tool's editor reads them (docs/SAVE_TOOL.md, "The editor"): races and
/// guilds (MDATA1, into the game's own <see cref="RaceData"/> and <see cref="GuildData"/>, which the
/// game's character loader needs), spells (MDATA2), items (MDATA3), monsters (MDATA5) and the dungeon's
/// levels (MDATA11), each read with the game's own loader (<see cref="MdrLoader"/>). From the game
/// folder chosen in the tool, or, for a world played on an editable copy of the game data
/// (saves-format.json's <c>GameData</c>, docs/design/SAVES-0.2.md 3.3), from that copy where it has
/// the file. The files are only ever read.
/// </summary>
public sealed class ToolGameData
{
    /// <summary>The game folder the tables were read from.</summary>
    public string Folder { get; }
    /// <summary>The copy of the game data whose files were read in place of the folder's, or null.</summary>
    public string? CopyFolder { get; }
    public IReadOnlyList<Item> Items { get; }
    public IReadOnlyList<Monster> Monsters { get; }
    public IReadOnlyList<Spell> Spells { get; }
    /// <summary>The dungeon's levels, level 1 first (the game reads level n as <c>maze[n - 1]</c>).</summary>
    public IReadOnlyList<Floor> Floors { get; }

    private readonly Dictionary<short, Item> _itemsById;

    private ToolGameData(string folder, string? copy, List<Item> items, List<Monster> monsters, List<Spell> spells, List<Floor> floors)
    {
        Folder = folder;
        CopyFolder = copy;
        Items = items;
        Monsters = monsters;
        Spells = spells;
        Floors = floors;
        _itemsById = new Dictionary<short, Item>();
        foreach (var it in items) _itemsById.TryAdd(it.Id, it);   // the game's lookup: the first of an id
    }

    /// <summary>
    /// The tables read from <paramref name="gameDir"/> (or its DATA folder, as the game finds them), each
    /// file from <paramref name="copyDir"/> instead when the copy has it. Throws with the file's name when
    /// one is missing or will not read. MDATA1 goes into the game's own race and guild tables.
    /// </summary>
    public static ToolGameData Load(string gameDir, string? copyDir = null)
    {
        string From(string file)
        {
            if (copyDir != null && File.Exists(GameFiles.DataFile(copyDir, file))) return GameFiles.DataFile(copyDir, file);
            string p = GameFiles.DataFile(gameDir, file);
            if (!File.Exists(p)) throw new FileNotFoundException($"{file} is not in {gameDir}: is it the Mordor folder?", p);
            return p;
        }
        string m1 = From("MDATA1.MDR");
        string m1Dir = Path.GetDirectoryName(m1)!;
        var items = MdrLoader.LoadItems(From("MDATA3.MDR"));
        var monsters = MdrLoader.LoadMonsters(From("MDATA5.MDR"));
        var spells = MdrLoader.LoadSpells(From("MDATA2.MDR"));
        var floors = MdrLoader.LoadDungeon(From("MDATA11.MDR"));
        Mdata1.LoadFrom(m1Dir); RaceData.LoadFrom(m1Dir); GuildData.LoadFrom(m1Dir);
        bool fromCopy = copyDir != null && GameData.GameDataCopy.Files.Any(f => File.Exists(GameFiles.DataFile(copyDir, f)));
        return new ToolGameData(gameDir, fromCopy ? copyDir : null,
                                items, monsters, spells, floors);
    }

    /// <summary>
    /// The copy of the game data a world names (<c>gamedata/&lt;name&gt;/</c> in it), when the world is a
    /// folder that has it; else null, and the game folder's own files are read.
    /// </summary>
    public static string? CopyOf(string worldDir, string? copyName)
    {
        if (string.IsNullOrWhiteSpace(copyName) || !Directory.Exists(worldDir)) return null;
        if (copyName.IndexOfAny(new[] { '/', '\\' }) >= 0 || copyName is "." or "..") return null;
        string dir = Path.Combine(worldDir, "gamedata", copyName);
        return Directory.Exists(dir) ? dir : null;
    }

    // ------------------------------------------------------------------ look-ups

    /// <summary>The item of this id, as the game looks a pack slot's item up (the first of the id); null for none.</summary>
    public Item? Item(short id) => _itemsById.TryGetValue(id, out var it) ? it : null;

    /// <summary>An item's name, or "item 17 (not in MDATA3)".</summary>
    public string ItemName(short id) => Item(id)?.Name ?? $"item {id} (not in MDATA3)";

    /// <summary>The monster at this place in MDATA5 (a companion's or a pen's <c>Ref</c>), or null.</summary>
    public Monster? MonsterAt(int index) => index >= 0 && index < Monsters.Count ? Monsters[index] : null;

    /// <summary>A monster's name by its place in MDATA5, or "monster 17 (not in MDATA5)".</summary>
    public string MonsterName(int index) => MonsterAt(index)?.Name ?? $"monster {index} (not in MDATA5)";

    /// <summary>The level's map (1 is the first), or null past the dungeon.</summary>
    public Floor? Level(int level) => level >= 1 && level <= Floors.Count ? Floors[level - 1] : null;

    /// <summary>Whether a copy of this item may carry this alignment: MDATA3's AlignmentFlags, bit 0 unaligned, 1 good, 2 neutral, 3 evil.</summary>
    public static bool AllowsAlignment(Item it, ItemAlignment a) => (it.AlignmentFlags & (1 << (int)a)) != 0;

    // ------------------------------------------------------------------ the tool's setting

    /// <summary>
    /// Where the tool remembers the game folder chosen in it: <c>savetool.ini</c> beside the per-user
    /// saves folder (<c>[Save Tool] GameFolder=</c>). Never in a world: the folder is this machine's.
    /// A test puts its own path here.
    /// </summary>
    public static string SettingsFile { get; set; } =
        Path.Combine(Path.GetDirectoryName(Saves.PerUserDir) ?? Path.GetTempPath(), "savetool.ini");

    /// <summary>The game folder chosen in the tool before, when it is still there; else null.</summary>
    public static string? Remembered()
    {
        try
        {
            if (!File.Exists(SettingsFile)) return null;
            var ini = Ini.Parse(File.ReadAllLines(SettingsFile));
            string dir = ini.Text("Save Tool", "GameFolder");
            return dir.Length > 0 && Directory.Exists(dir) ? dir : null;
        }
        catch { return null; }
    }

    /// <summary>The game folder chosen, remembered for the next start (written through SafeFile).</summary>
    public static void Remember(string gameDir)
    {
        try
        {
            if (Path.GetDirectoryName(SettingsFile) is { Length: > 0 } d) Directory.CreateDirectory(d);
            SafeFile.WriteAllText(SettingsFile, string.Create(CultureInfo.InvariantCulture, $"[Save Tool]\nGameFolder={gameDir}\n"));
        }
        catch { }
    }
}
