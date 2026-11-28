using System.Globalization;
using System.Text.RegularExpressions;

namespace Mordor.Core;

/// <summary>
/// Every path in a saves folder, and the only code that knows them: which file holds a character,
/// the world's files, the logs, settings.ini, the recovery and backup folders, and the files the
/// port keeps beside the folder (crash.log, CHARSTAT.TXT: <see cref="PortFiles"/>). Everything that
/// reads or writes the saves folder asks this for the path instead of putting one together, so the
/// layout can change in one place (the 0.2.0 saves redesign, its step 2; the layout itself changes in a later step).
///
/// This is the 0.1 layout, exactly as it has been: everything at the top of the folder, a character
/// in <c>&lt;name&gt;.json</c> under the one rule for file names (<see cref="Character.SafeFileName"/>),
/// a remembered party in <c>party-&lt;leader&gt;.json</c>, the last good copies in <c>last-good</c>,
/// damaged files in <c>damaged</c>, and the import's backups under <c>BACKUP</c>. Nothing is made or
/// read here except where a member says so (<see cref="FindCharacter"/> and the listings); a path is
/// only named.
///
/// The folder itself is found as before (<see cref="Saves.DirFor"/>); this is given it. The string is
/// kept as given, not made full, so every path is the one the port has always built from it.
/// </summary>
public sealed class SaveFolder
{
    public SaveFolder(string dir) => Dir = dir;

    /// <summary>The saves folder in use for this game folder (<see cref="Saves.DirFor"/>).</summary>
    public static SaveFolder For(string gameDir) => new(Saves.DirFor(gameDir));

    /// <summary>
    /// The saves folder that holds this settings.ini: a mod's settings store is given the file, and its
    /// <c>DataDirectory</c> is the folder it is in (ModHost).
    /// </summary>
    public static SaveFolder OfSettingsFile(string settingsFile) =>
        new(Path.GetDirectoryName(Path.GetFullPath(settingsFile)) ?? ".");

    /// <summary>The folder, as given.</summary>
    public string Dir { get; }

    public override string ToString() => Dir;

    // ------------------------------------------------------------------ the names (the 0.1 layout)

    /// <summary>A character's file ends so, and the folder's characters are listed by <see cref="CharacterPattern"/>.</summary>
    public const string CharacterExtension = ".json";
    public const string CharacterPattern = "*.json";

    public const string RosterName = "roster.json";
    public const string PartyPrefix = "party-";
    public const string AutomapName = "automap.json";
    public const string DungeonName = "dungeon.json";
    public const string DungeonLevelPattern = "dungeon-*.json";
    public const string LibraryName = "library.json";
    public const string RecordsName = "records.json";
    public const string StoreName = "store.json";
    public const string ConfinementName = "confinement.json";
    public const string GuildmastersName = "guildmasters.json";
    /// <summary>The guild log, the port's own layout under the original's name (GuildLog).</summary>
    public const string GuildLogName = "MDATA9.MDR";
    /// <summary>The guild log's spare copy, taken before a clean.</summary>
    public const string GuildLogBackupName = "MDATA9B.MDR";
    /// <summary>The guild log clean's print.</summary>
    public const string GuildLogTextName = "GUILDLOG.TXT";
    public const string FormatName = "saves-format.json";
    public const string SettingsName = "settings.ini";
    public const string JournalName = "saves-journal.log";
    public const string ModsLogName = "mods.log";
    public const string LastGoodName = "last-good";
    public const string DamagedName = "damaged";
    public const string BackupName = "BACKUP";
    /// <summary>Beside the saves folder, not in it (<see cref="PortFiles"/>).</summary>
    public const string CrashLogName = "crash.log";
    /// <summary>The character statistics print (CharStatFile), beside the saves folder first, not in it (<see cref="PortFiles"/>).</summary>
    public const string CharStatName = "CHARSTAT.TXT";

    // ------------------------------------------------------------------ characters

    /// <summary>The file name a character called <paramref name="name"/> is saved under.</summary>
    public static string CharacterFileName(string name) => Character.SafeFileName(name) + CharacterExtension;

    /// <summary>Where the character called <paramref name="name"/> is saved, whether or not it is there.</summary>
    public string CharacterFile(string name) => Path.Combine(Dir, CharacterFileName(name));

    /// <summary>
    /// The saved file of the character called <paramref name="name"/>, whatever the case of its letters
    /// on disk; null when there is none. Windows finds Bob.json for "bob" by itself; Linux and a
    /// browser's storage do not, and would let "bob" be made beside "Bob" - two files that could
    /// never both live in one Windows folder.
    /// </summary>
    public string? FindCharacter(string name)
    {
        string want = CharacterFileName(name);
        try
        {
            if (!Directory.Exists(Dir)) return null;
            return Directory.EnumerateFiles(Dir, CharacterPattern)
                .FirstOrDefault(f => string.Equals(Path.GetFileName(f), want, StringComparison.OrdinalIgnoreCase));
        }
        catch { return null; }
    }

    /// <summary>A name no new character may take: a saved file has it, in any case.</summary>
    public bool NameTaken(string name) => FindCharacter(name) != null;

    /// <summary>
    /// Every file that may be a character (the top level's <c>*.json</c>, world files and party files
    /// among them), as the folder lists them. Throws as <see cref="Directory.GetFiles(string, string)"/> does.
    /// </summary>
    public string[] CharacterCandidates() => Directory.GetFiles(Dir, CharacterPattern);

    /// <summary>A file at the top of the folder by its bare name - one of the names this gives out.</summary>
    public string Named(string fileName) => Path.Combine(Dir, fileName);

    /// <summary>Every file at the top of the folder. Throws as <see cref="Directory.GetFiles(string)"/> does.</summary>
    public string[] TopFiles() => Directory.GetFiles(Dir);

    /// <summary>A character file's last good copy (<see cref="SaveRecovery.Keep"/>), in the folder the file is in.</summary>
    public static string LastGoodCopyOf(string characterFile) =>
        Path.Combine(Path.GetDirectoryName(characterFile) ?? "", LastGoodName, Path.GetFileName(characterFile));

    /// <summary>Where a damaged character file is kept (<see cref="SaveRecovery.Damaged"/>), stamped with <paramref name="now"/>.</summary>
    public static string DamagedCopyOf(string characterFile, DateTime now) =>
        Path.Combine(Path.GetDirectoryName(characterFile) ?? "", DamagedName,
            $"{Path.GetFileNameWithoutExtension(Path.GetFileName(characterFile))}-{now:yyyyMMdd-HHmmss}.json");

    /// <summary>The folder of the last good copies.</summary>
    public string LastGoodDir => Path.Combine(Dir, LastGoodName);

    /// <summary>The folder of the damaged files.</summary>
    public string DamagedDir => Path.Combine(Dir, DamagedName);

    // ------------------------------------------------------------------ remembered parties (MDATA12)

    /// <summary>The file name of the party remembered for <paramref name="leader"/>.</summary>
    public static string PartyFileName(string leader) => PartyPrefix + Character.SafeFileName(leader) + CharacterExtension;

    /// <summary>Where the party remembered for <paramref name="leader"/> is kept.</summary>
    public string PartyFile(string leader) => Path.Combine(Dir, PartyFileName(leader));

    /// <summary>A party file by its name, <c>party-&lt;leader&gt;.json</c>, case ignored.</summary>
    public static bool IsPartyFileName(string name) =>
        name.StartsWith(PartyPrefix, StringComparison.OrdinalIgnoreCase)
        && name.EndsWith(CharacterExtension, StringComparison.OrdinalIgnoreCase);

    // ------------------------------------------------------------------ the world's files

    public string RosterFile => Path.Combine(Dir, RosterName);
    public string AutomapFile => Path.Combine(Dir, AutomapName);
    public string LibraryFile => Path.Combine(Dir, LibraryName);
    public string RecordsFile => Path.Combine(Dir, RecordsName);
    public string StoreFile => Path.Combine(Dir, StoreName);
    public string ConfinementFile => Path.Combine(Dir, ConfinementName);
    public string GuildmastersFile => Path.Combine(Dir, GuildmastersName);
    public string GuildLogFile => Path.Combine(Dir, GuildLogName);
    public string GuildLogBackupFile => Path.Combine(Dir, GuildLogBackupName);
    public string GuildLogTextFile => Path.Combine(Dir, GuildLogTextName);
    public string FormatFile => Path.Combine(Dir, FormatName);

    /// <summary>The dungeon's top file: the layout and the deepest level reached (DungeonState).</summary>
    public string DungeonFile => Path.Combine(Dir, DungeonName);

    /// <summary>
    /// Where the old single dungeon.json is kept when it is split (DungeonState): dungeon.json.old, and
    /// for the <paramref name="n"/>th one when that is taken, dungeon.json.old2 and on.
    /// </summary>
    public string DungeonKept(int n) =>
        DungeonFile + ".old" + (n < 2 ? "" : n.ToString(CultureInfo.InvariantCulture));

    /// <summary>The file name of a level's rooms and tally: dungeon-01.json for level 1, and so on.</summary>
    public static string DungeonLevelName(int level) =>
        "dungeon-" + level.ToString("D2", CultureInfo.InvariantCulture) + ".json";

    /// <summary>A level's own file.</summary>
    public string DungeonLevelFile(int level) => Path.Combine(Dir, DungeonLevelName(level));

    /// <summary>The files that may be levels' (<see cref="DungeonLevelPattern"/>). Throws as <see cref="Directory.GetFiles(string, string)"/> does.</summary>
    public string[] DungeonLevelCandidates() => Directory.GetFiles(Dir, DungeonLevelPattern);

    private static readonly Regex LevelName = new(@"^dungeon-(-?\d+)\.json$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>The level a file name is the file of (dungeon-NN.json), or null when it is no level's.</summary>
    public static int? LevelOfFile(string name)
    {
        var m = LevelName.Match(name);
        return m.Success && int.TryParse(m.Groups[1].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int level)
            ? level : null;
    }

    /// <summary>Whether a file is one of the levels' own files (dungeon-NN.json), not a character.</summary>
    public static bool IsDungeonLevelFile(string path) => LevelOfFile(Path.GetFileName(path)) != null;

    /// <summary>The world's own .json files at the top of the folder, which are never characters.</summary>
    private static readonly HashSet<string> WorldFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        RosterName, AutomapName, DungeonName, StoreName, LibraryName, RecordsName, FormatName,
        ConfinementName, GuildmastersName,
    };

    /// <summary>Whether a bare file name is one of the world's own .json files (roster, automap, ...), not a character.</summary>
    public static bool IsWorldFileName(string name) => WorldFiles.Contains(name);

    /// <summary>
    /// Whether a file at the top of the folder carries the world, as a sync of it sees it: every
    /// <c>*.json</c> (characters, the world's files, the mods' data) and the guild log; no hidden file.
    /// </summary>
    public static bool CarriesWorld(string name) =>
        !string.IsNullOrEmpty(name)
        && !name.StartsWith('.')
        && (name.EndsWith(CharacterExtension, StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, GuildLogName, StringComparison.OrdinalIgnoreCase));

    // ------------------------------------------------------------------ this machine's files

    /// <summary>The port's settings (PortSettings, the mods' settings).</summary>
    public string SettingsFile => Path.Combine(Dir, SettingsName);

    /// <summary>The save journal (SaveJournal).</summary>
    public string JournalFile => Path.Combine(Dir, JournalName);

    /// <summary>The mod loader's log, begun afresh each start (ModStartup).</summary>
    public string ModsLogFile => Path.Combine(Dir, ModsLogName);

    /// <summary>A mod's own folder (<c>IModContext.DataDirectory</c>): the saves folder itself, for every mod.</summary>
    public string ModDataDirectory(string modId) => Dir;

    /// <summary>The folder Options' Backup and Restore start in, and the import's backups go under.</summary>
    public string BackupDir => Path.Combine(Dir, BackupName);

    /// <summary>The import's copy of the folder taken at <paramref name="now"/> (SaveImport.Backup), before any second one's "-2".</summary>
    public string BeforeImportDir(DateTime now) =>
        Path.Combine(Dir, BackupName, "before-import-" + now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture));

    // ------------------------------------------------------------------ beside the folder

    /// <summary>The folder that holds this saves folder, or null when it cannot be told.</summary>
    public string? BesideDir
    {
        get
        {
            try { return Path.GetDirectoryName(Path.GetFullPath(Dir)); }
            catch { return null; }
        }
    }

    /// <summary>A file of the port's beside the saves folder (crash.log, CHARSTAT.TXT), or null when there is no folder above it to tell.</summary>
    public string? Beside(string fileName) =>
        BesideDir is { Length: > 0 } b ? Path.Combine(b, fileName) : null;
}
