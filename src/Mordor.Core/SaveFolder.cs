using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Mordor.Core;

/// <summary>
/// Every path in a saves folder, and the only code that knows them: which file holds a character,
/// the world's files, the logs, settings.ini, the recovery and backup folders, the lock, and the
/// files the port keeps beside the folder (CHARSTAT.TXT: <see cref="PortFiles"/>). Everything that
/// reads or writes the saves folder asks this for the path instead of putting one together, so the
/// layout is in one place (the 0.2.0 saves redesign, docs/design/SAVES-0.2.md 3; steps 2 and 6).
///
/// This is the 0.2 layout, directly in the saves folder S:
/// <code>
/// S/saves-format.json          the marker, Format 2 (SaveFormat)
/// S/characters/&lt;id&gt;.jsonl    one character each, its log (Storage.CharacterFiles; docs/CHARACTER_LOG.md)
/// S/world/roster.bin parties.bin world.bin library.bin records.bin store.bin confinement.bin
///         guildmasters.bin guildlog.bin guildlog-before-clean.bin
/// S/world/automap/NN.bin       one automap level each
/// S/world/dungeon/NN.bin       one level of rooms and its tally each
/// S/mods/&lt;mod id&gt;/            each mod's DataDirectory
/// S/config/settings.ini        this machine's settings
/// S/config/mods/&lt;mod id&gt;/     each mod's LocalDirectory, this machine's
/// S/logs/                      saves-journal.log, mods.log, crash.log
/// S/backups/                   the import's copies, Options' Backup's starting place
/// S/recovery/damaged/          world files that would not read, character logs' torn last lines
/// S/exports/GUILDLOG.TXT       the guild log clean's print
/// S/gamedata/&lt;name&gt;/          an editable copy of the game data and its set.json (GameDataCopy)
/// S/world.lock                 present while a game has the world open (WorldLock)
/// S/0.1-files/                 after a conversion, the files 0.1 wrote (mods' LegacyDataDirectory)
/// </code>
/// The 0.1 layout - everything at the top of the folder - is <see cref="V01"/>'s, kept for reading a
/// 0.1 folder (Storage.V01Reader) and for telling one at the title, which this game never writes.
/// Nothing is made or read here except where a member says so (<see cref="FindCharacter"/>, the
/// listings, <see cref="Detect"/>); a path is only named.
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
    /// <c>DataDirectory</c> is in the folder above it (ModHost). A settings.ini in <c>config/</c> is the
    /// 0.2 one, and S is the folder above; any other (a test's, a store given a loose file) stands in
    /// its own folder.
    /// </summary>
    public static SaveFolder OfSettingsFile(string settingsFile)
    {
        string dir = Path.GetDirectoryName(Path.GetFullPath(settingsFile)) ?? ".";
        if (string.Equals(Path.GetFileName(Path.TrimEndingDirectorySeparator(dir)), ConfigName, StringComparison.OrdinalIgnoreCase)
            && Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(dir)) is { Length: > 0 } above)
            return new(above);
        return new(dir);
    }

    /// <summary>The folder, as given.</summary>
    public string Dir { get; }

    public override string ToString() => Dir;

    // ------------------------------------------------------------------ the names (the 0.2 layout)

    public const string FormatName = "saves-format.json";
    public const string CharactersName = "characters";
    public const string WorldName = "world";
    public const string ModsName = "mods";
    public const string ConfigName = "config";
    public const string LogsName = "logs";
    public const string BackupsName = "backups";
    public const string RecoveryName = "recovery";
    public const string ExportsName = "exports";
    public const string LockName = "world.lock";
    /// <summary>Editable copies of the game data (GameDataCopy; the standalone tool's, docs/design/SAVES-0.2.md 10.2), one folder each: part of the world.</summary>
    public const string GameDataName = "gamedata";
    /// <summary>What a copy of the game data was made from: the source files' hashes (GameDataCopy).</summary>
    public const string GameDataSetName = "set.json";
    /// <summary>The files 0.1 wrote, kept unchanged after a conversion (<see cref="LegacyFilesDir"/>).</summary>
    public const string LegacyFilesName = "0.1-files";

    /// <summary>
    /// A character's file ends so - its log, <c>characters/&lt;id&gt;.jsonl</c> (docs/design/SAVES-0.2.md 4;
    /// docs/CHARACTER_LOG.md) - and the folder's characters are listed by <see cref="CharacterPattern"/>.
    /// </summary>
    public const string CharacterExtension = Storage.Log.CharacterLog.Extension;
    public const string CharacterPattern = "*" + CharacterExtension;

    /// <summary>A world file's extension: every one is a binary container (docs/SAVE_FORMAT.md).</summary>
    public const string WorldExtension = ".bin";
    public const string WorldPattern = "*.bin";

    /// <summary>The previous version of a world file, kept beside it by the write that replaced it (SafeFile.WriteKeepingPrevious).</summary>
    public const string PreviousSuffix = ".prev";

    public const string RosterName = "roster.bin";
    public const string PartiesName = "parties.bin";
    /// <summary>The world's single values: the deepest level reached (MDATA8 record 2).</summary>
    public const string WorldStateName = "world.bin";
    public const string AutomapName = "automap";
    public const string DungeonName = "dungeon";
    public const string LibraryName = "library.bin";
    public const string RecordsName = "records.bin";
    public const string StoreName = "store.bin";
    public const string ConfinementName = "confinement.bin";
    public const string GuildmastersName = "guildmasters.bin";
    /// <summary>The guild log (MDATA9; GuildLog).</summary>
    public const string GuildLogName = "guildlog.bin";
    /// <summary>The guild log's spare copy, taken before a clean (the original's MDATA9B.MDR).</summary>
    public const string GuildLogBackupName = "guildlog-before-clean.bin";
    /// <summary>The guild log clean's print, in <c>exports/</c>.</summary>
    public const string GuildLogTextName = "GUILDLOG.TXT";
    public const string SettingsName = "settings.ini";
    public const string JournalName = "saves-journal.log";
    public const string ModsLogName = "mods.log";
    public const string DamagedName = "damaged";
    /// <summary>The import's copies of the world before it writes (SaveImport.Backup), in <c>backups/</c>.</summary>
    public const string BeforeImportPrefix = "before-import-";
    /// <summary>In <c>logs/</c> once the folder is a 0.2 world; before that, the per-user folder (<see cref="PortFiles"/>).</summary>
    public const string CrashLogName = "crash.log";
    /// <summary>The character statistics print (CharStatFile), beside the saves folder first, not in it (<see cref="PortFiles"/>).</summary>
    public const string CharStatName = "CHARSTAT.TXT";

    // ------------------------------------------------------------------ the folders

    public string CharactersDir => Path.Combine(Dir, CharactersName);
    public string WorldDir => Path.Combine(Dir, WorldName);
    public string ModsDir => Path.Combine(Dir, ModsName);
    public string ConfigDir => Path.Combine(Dir, ConfigName);
    public string LogsDir => Path.Combine(Dir, LogsName);
    public string BackupsDir => Path.Combine(Dir, BackupsName);
    public string RecoveryDir => Path.Combine(Dir, RecoveryName);
    public string ExportsDir => Path.Combine(Dir, ExportsName);

    // ------------------------------------------------------------------ characters

    /// <summary>The file name of the character whose id is <paramref name="id"/>: its log, <c>&lt;id&gt;.jsonl</c>.</summary>
    public static string CharacterFileName(string id) => id + CharacterExtension;

    /// <summary>Where the character whose id is <paramref name="id"/> is saved, whether or not it is there.</summary>
    public string CharacterFile(string id) => Path.Combine(CharactersDir, CharacterFileName(id));

    /// <summary>A file in <c>characters/</c> by its bare name, as the folder lists it.</summary>
    public string CharacterNamed(string fileName) => Path.Combine(CharactersDir, fileName);

    /// <summary>
    /// The log of the character called <paramref name="name"/> (the same name, <see cref="NameRules.Same"/>:
    /// any case, any normal form); null when there is none. Reads the logs' names
    /// (Storage.CharacterFiles.Names), held-back and corrupted ones among them.
    /// </summary>
    public string? FindCharacter(string name) =>
        Storage.CharacterFiles.Names(Dir).Where(e => NameRules.Same(e.Name, name)).Select(e => e.File).FirstOrDefault();

    /// <summary>
    /// A name no new character may take: a character in <c>characters/</c> has the same name
    /// (<see cref="NameRules.Same"/>), including one that is not loaded because it waits for the Save
    /// Tool or its log is corrupted (docs/design/SAVES-0.2.md 6.2).
    /// </summary>
    public bool NameTaken(string name) => Storage.CharacterFiles.NameTaken(Dir, name);

    /// <summary>
    /// Every character log in <c>characters/</c> (<see cref="CharacterPattern"/>), as the folder lists
    /// them: nothing else lives there. None when there is no such folder yet. Throws as
    /// <see cref="Directory.GetFiles(string, string)"/> does on a folder that is there and will not list.
    /// </summary>
    public string[] CharacterCandidates() =>
        Directory.Exists(CharactersDir)
            ? Directory.GetFiles(CharactersDir, CharacterPattern).Where(f => f.EndsWith(CharacterExtension, StringComparison.OrdinalIgnoreCase)).ToArray()
            : Array.Empty<string>();

    /// <summary>
    /// Where the torn last line of the log of <paramref name="id"/> is kept (Storage.CharacterFiles):
    /// <c>recovery/damaged/&lt;id&gt;-&lt;stamp&gt;.tail</c>, stamped with <paramref name="now"/>, and
    /// "-2" and on for a second in the same second.
    /// </summary>
    public string DamagedTailOf(string id, DateTime now, int n = 1) =>
        Path.Combine(DamagedDir, $"{id}-{Stamp(now)}{(n < 2 ? "" : "-" + n.ToString(CultureInfo.InvariantCulture))}{TailExtension}");

    /// <summary>A torn log line's extension in <c>recovery/damaged/</c>.</summary>
    public const string TailExtension = ".tail";

    /// <summary>The folder of the damaged files: world files that would not read, and the torn tails of character logs.</summary>
    public string DamagedDir => Path.Combine(RecoveryDir, DamagedName);

    /// <summary>
    /// Where a world file that would not read is set aside (Storage.WorldFiles), stamped with
    /// <paramref name="now"/>: <c>recovery/damaged/world-library-20261128-120355.bin</c> for
    /// world/library.bin, <c>world-automap-03-...</c> for a level. Its <c>.prev</c> goes beside it, with
    /// <see cref="PreviousSuffix"/> added.
    /// </summary>
    public string DamagedWorldCopyOf(string worldFile, DateTime now)
    {
        string rel = Path.GetRelativePath(Dir, worldFile).Replace('\\', '/');
        string stem = rel.EndsWith(WorldExtension, StringComparison.OrdinalIgnoreCase) ? rel[..^WorldExtension.Length] : rel;
        return Path.Combine(DamagedDir, stem.Replace('/', '-') + "-" + Stamp(now) + WorldExtension);
    }

    private static string Stamp(DateTime now) => now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);

    // ------------------------------------------------------------------ the world's files

    public string RosterFile => Path.Combine(WorldDir, RosterName);
    /// <summary>The remembered parties by leader id (MDATA12; Party).</summary>
    public string PartiesFile => Path.Combine(WorldDir, PartiesName);
    /// <summary>The deepest level reached (DungeonState.DeepestReached).</summary>
    public string WorldStateFile => Path.Combine(WorldDir, WorldStateName);
    public string LibraryFile => Path.Combine(WorldDir, LibraryName);
    public string RecordsFile => Path.Combine(WorldDir, RecordsName);
    public string StoreFile => Path.Combine(WorldDir, StoreName);
    public string ConfinementFile => Path.Combine(WorldDir, ConfinementName);
    public string GuildmastersFile => Path.Combine(WorldDir, GuildmastersName);
    public string GuildLogFile => Path.Combine(WorldDir, GuildLogName);
    public string GuildLogBackupFile => Path.Combine(WorldDir, GuildLogBackupName);
    public string GuildLogTextFile => Path.Combine(ExportsDir, GuildLogTextName);
    public string FormatFile => Path.Combine(Dir, FormatName);

    public string AutomapDir => Path.Combine(WorldDir, AutomapName);
    public string DungeonDir => Path.Combine(WorldDir, DungeonName);

    /// <summary>A level's own file name: 01.bin for level 1, and so on - in <c>automap/</c> and <c>dungeon/</c> alike.</summary>
    public static string LevelFileName(int level) => level.ToString("D2", CultureInfo.InvariantCulture) + WorldExtension;

    /// <summary>One level of the automap.</summary>
    public string AutomapLevelFile(int level) => Path.Combine(AutomapDir, LevelFileName(level));

    /// <summary>One level's rooms and tally.</summary>
    public string DungeonLevelFile(int level) => Path.Combine(DungeonDir, LevelFileName(level));

    /// <summary>The automap's level files on disk, by level; none when there is no folder.</summary>
    public SortedDictionary<int, string> AutomapLevelFiles() => LevelFiles(AutomapDir);

    /// <summary>The dungeon's level files on disk, by level; none when there is no folder.</summary>
    public SortedDictionary<int, string> DungeonLevelFiles() => LevelFiles(DungeonDir);

    private static SortedDictionary<int, string> LevelFiles(string dir)
    {
        var found = new SortedDictionary<int, string>();
        try
        {
            if (!Directory.Exists(dir)) return found;
            foreach (string f in Directory.GetFiles(dir, WorldPattern))
                if (LevelOfFile(Path.GetFileName(f)) is int level && !found.ContainsKey(level)) found[level] = f;
        }
        catch { }
        return found;
    }

    private static readonly Regex LevelName = new(@"^(\d{2,})\.bin$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>The level a file name is the file of (NN.bin), or null when it is no level's.</summary>
    public static int? LevelOfFile(string name)
    {
        var m = LevelName.Match(name);
        return m.Success && int.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int level)
            ? level : null;
    }

    /// <summary>
    /// The world's folders (docs/design/SAVES-0.2.md 3): with <see cref="FormatName"/>, what is backed up,
    /// synced, converted and edited. Everything else in the saves folder is this machine's or kept apart.
    /// </summary>
    public static readonly IReadOnlyList<string> WorldFolders = new[] { CharactersName, WorldName, ModsName, GameDataName };

    /// <summary>
    /// Whether a path relative to the saves folder ('/' between the parts) is in the world: the marker, or
    /// a file under one of <see cref="WorldFolders"/> (the iCloud Saves mod syncs these). Only the names are
    /// looked at; case is ignored, as Windows and macOS ignore it.
    /// </summary>
    public static bool InWorld(string relative)
    {
        if (string.IsNullOrEmpty(relative)) return false;
        if (string.Equals(relative, FormatName, StringComparison.OrdinalIgnoreCase)) return true;
        int slash = relative.IndexOf('/');
        return slash > 0 && slash < relative.Length - 1
            && WorldFolders.Contains(relative[..slash], StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Every file of the world as it is on disk, by its path relative to the folder with '/' between the
    /// parts: the marker when it is there, and every file at any depth under <see cref="WorldFolders"/> -
    /// a <c>.tmp</c>, a <c>.prev</c> and a hidden file included (the caller sorts out what it wants;
    /// <see cref="WorldFilesToCopy"/> is the copy's choice). None when the folder is not there; throws as a
    /// listing does.
    /// </summary>
    public List<string> WorldTree()
    {
        var found = new List<string>();
        if (!Directory.Exists(Dir)) return found;
        if (File.Exists(FormatFile)) found.Add(FormatName);
        foreach (string top in WorldFolders)
        {
            string d = Path.Combine(Dir, top);
            if (!Directory.Exists(d)) continue;
            foreach (string f in Directory.GetFiles(d, "*", SearchOption.AllDirectories))
                found.Add(Path.GetRelativePath(Dir, f).Replace('\\', '/'));
        }
        found.Sort(StringComparer.Ordinal);
        return found;
    }

    /// <summary>
    /// The world as it is copied whole (Options' Backup and Restore, the import's copy first), each file
    /// with its path relative to the folder, '/' between the parts: the marker, every character, every
    /// world file and every mod's. Not a world file's <c>.prev</c> or the guild log's spare copy, not a
    /// save that never finished (<c>.tmp</c>), and nothing of this machine's (<c>config/</c>,
    /// <c>logs/</c>, <c>recovery/</c>, <c>backups/</c>, the lock). Throws as a listing does.
    /// </summary>
    public List<string> WorldFilesToCopy()
    {
        var found = new List<string>();
        if (!Directory.Exists(Dir)) return found;
        if (File.Exists(FormatFile)) found.Add(FormatName);
        foreach (string top in new[] { CharactersName, WorldName, ModsName })
        {
            string d = Path.Combine(Dir, top);
            if (!Directory.Exists(d)) continue;
            foreach (string f in Directory.GetFiles(d, "*", SearchOption.AllDirectories))
            {
                string name = Path.GetFileName(f);
                if (name.EndsWith(SafeFile.TempSuffix, StringComparison.OrdinalIgnoreCase)
                    || name.EndsWith(PreviousSuffix, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(name, GuildLogBackupName, StringComparison.OrdinalIgnoreCase)) continue;
                found.Add(Path.GetRelativePath(Dir, f).Replace('\\', '/'));
            }
        }
        found.Sort(StringComparer.Ordinal);
        return found;
    }

    /// <summary>A file of the world by its path relative to the folder ('/' between the parts), as <see cref="WorldFilesToCopy"/> gives it.</summary>
    public string Relative(string relative) => Path.Combine(Dir, relative.Replace('/', Path.DirectorySeparatorChar));

    // ------------------------------------------------------------------ this machine's files

    /// <summary>The port's settings (PortSettings, the mods' settings).</summary>
    public string SettingsFile => Path.Combine(ConfigDir, SettingsName);

    /// <summary>The save journal (SaveJournal).</summary>
    public string JournalFile => Path.Combine(LogsDir, JournalName);

    /// <summary>The mod loader's log, begun afresh each start (ModStartup).</summary>
    public string ModsLogFile => Path.Combine(LogsDir, ModsLogName);

    /// <summary>The crash log, once the folder is a 0.2 world (<see cref="PortFiles.CrashLogPlaces(string?, string)"/>).</summary>
    public string CrashLogFile => Path.Combine(LogsDir, CrashLogName);

    /// <summary>
    /// A mod's own folder (<c>IModContext.DataDirectory</c>): <c>mods/&lt;mod id&gt;/</c>, part of the world
    /// and named by nothing a character can be called (docs/design/SAVES-0.2.md 9.1). Only named here.
    /// </summary>
    public string ModDataDirectory(string modId) => Path.Combine(ModsDir, modId);

    /// <summary>
    /// A mod's machine-only folder (<c>IModContext.LocalDirectory</c>): <c>config/mods/&lt;mod id&gt;/</c>,
    /// this machine's like settings.ini beside it, never backed up or synced (docs/design/SAVES-0.2.md
    /// 9.1). Only named here.
    /// </summary>
    public string ModLocalDirectory(string modId) => Path.Combine(ConfigDir, ModsName, modId);

    /// <summary>
    /// Where the conversion of a 0.1 saves folder keeps the files 0.1 wrote, unchanged
    /// (docs/design/SAVES-0.2.md 7.3): <c>0.1-files/</c>. The game never writes there; mods copy their own
    /// 0.1 files out of it (<c>IModContext.LegacyDataDirectory</c>).
    /// </summary>
    public string LegacyFilesDir => Path.Combine(Dir, LegacyFilesName);

    /// <summary>
    /// <see cref="LegacyFilesDir"/> when the folder is there - the world was converted from 0.1 and the
    /// player has not deleted it since - else null. Only looks.
    /// </summary>
    public string? LegacyFilesDirectory()
    {
        try { return Directory.Exists(LegacyFilesDir) ? LegacyFilesDir : null; }
        catch { return null; }
    }

    /// <summary>The folder Options' Backup and Restore start in, and the import's copies go under.</summary>
    public string BackupDir => BackupsDir;

    /// <summary>Where the copies of the game data are, <c>gamedata/</c> (GameDataCopy). Only named here.</summary>
    public string GameDataDir => Path.Combine(Dir, GameDataName);

    /// <summary>One copy of the game data, <c>gamedata/&lt;name&gt;/</c>; the name is GameDataCopy's to check.</summary>
    public string GameDataCopyDir(string name) => Path.Combine(GameDataDir, name);

    /// <summary>A copy's record of what it was made from, <c>gamedata/&lt;name&gt;/set.json</c>.</summary>
    public string GameDataSetFile(string name) => Path.Combine(GameDataCopyDir(name), GameDataSetName);

    /// <summary>The import's copy of the world taken at <paramref name="now"/> (SaveImport.Backup), before any second one's "-2".</summary>
    public string BeforeImportDir(DateTime now) => Path.Combine(BackupsDir, BeforeImportPrefix + Stamp(now));

    /// <summary>Present while a game has the world open (<see cref="WorldLock"/>).</summary>
    public string LockFile => Path.Combine(Dir, LockName);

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

    /// <summary>A file of the port's beside the saves folder (CHARSTAT.TXT), or null when there is no folder above it to tell.</summary>
    public string? Beside(string fileName) =>
        BesideDir is { Length: > 0 } b ? Path.Combine(b, fileName) : null;

    // ------------------------------------------------------------------ what the folder is

    /// <summary>What a saves folder holds, as the title tells it before anything is read for play (docs/design/SAVES-0.2.md 7.1).</summary>
    public enum Kind
    {
        /// <summary>No world and nothing 0.1 wrote: a fresh 0.2 world (or not there yet).</summary>
        Fresh,
        /// <summary>A 0.2 world: <c>saves-format.json</c> says Format 2.</summary>
        World,
        /// <summary>A newer game's: the marker's Format is above this game's (<see cref="SaveFormat.Current"/>).</summary>
        TooNew,
        /// <summary>Files 0.1 wrote, at the top of the folder, and no Format 2 marker: never written by this game.</summary>
        V01,
    }

    /// <summary>
    /// Which <see cref="Kind"/> the folder is. Reads the marker and lists the top of the folder (and
    /// parses a stray <c>*.json</c> to tell a character), never writes. A marker that will not read
    /// counts as none.
    /// </summary>
    public Kind Detect()
    {
        var (format, _) = SaveFormat.Read(Dir);
        if (format > SaveFormat.Current) return Kind.TooNew;
        if (format >= SaveFormat.Current) return Kind.World;
        return V01.OwnEntries(Dir).Count > 0 ? Kind.V01 : Kind.Fresh;
    }

    // ------------------------------------------------------------------ the 0.1 layout

    /// <summary>
    /// The 0.1 layout, kept to read a 0.1 folder (Storage.V01Reader) and to tell one at the title
    /// (<see cref="Detect"/>): every file at the top of the folder, a character in
    /// <c>&lt;name&gt;.json</c>, a remembered party in <c>party-&lt;leader&gt;.json</c>, the last good copies in
    /// <c>last-good</c>, damaged files in <c>damaged</c>, the import's backups under <c>BACKUP</c>. The
    /// game writes none of it.
    /// </summary>
    public static class V01
    {
        /// <summary>The layout number 0.1 writes in its marker (SaveFormat, 0.1.7 and 0.1.8).</summary>
        public const int Format = 1;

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
        /// <summary>The guild log, the port's own layout under the original's name.</summary>
        public const string GuildLogName = "MDATA9.MDR";
        public const string GuildLogBackupName = "MDATA9B.MDR";
        public const string GuildLogTextName = "GUILDLOG.TXT";
        public const string FormatName = SaveFolder.FormatName;
        public const string SettingsName = SaveFolder.SettingsName;
        public const string JournalName = SaveFolder.JournalName;
        public const string ModsLogName = SaveFolder.ModsLogName;
        public const string LastGoodName = "last-good";
        public const string DamagedName = SaveFolder.DamagedName;
        public const string BackupName = "BACKUP";
        public const string CharacterExtension = ".json";

        /// <summary>The file name 0.1 saves a character called <paramref name="name"/> under.</summary>
        public static string CharacterFileName(string name) => Character.SafeFileName(name) + CharacterExtension;

        /// <summary>The file name of the party 0.1 remembers for <paramref name="leader"/>.</summary>
        public static string PartyFileName(string leader) => PartyPrefix + Character.SafeFileName(leader) + CharacterExtension;

        /// <summary>A party file by its name, <c>party-&lt;leader&gt;.json</c>, case ignored.</summary>
        public static bool IsPartyFileName(string name) =>
            name.StartsWith(PartyPrefix, StringComparison.OrdinalIgnoreCase)
            && name.EndsWith(CharacterExtension, StringComparison.OrdinalIgnoreCase);

        /// <summary>The file name of a level's rooms and tally in 0.1: dungeon-01.json for level 1.</summary>
        public static string DungeonLevelName(int level) =>
            "dungeon-" + level.ToString("D2", CultureInfo.InvariantCulture) + CharacterExtension;

        /// <summary>The single dungeon.json kept by a 0.1 split: dungeon.json.old, then .old2 and on.</summary>
        public static string DungeonKeptName(int n) =>
            DungeonName + ".old" + (n < 2 ? "" : n.ToString(CultureInfo.InvariantCulture));

        private static readonly Regex LevelName = new(@"^dungeon-(-?\d+)\.json$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>The level a 0.1 file name is the file of (dungeon-NN.json), or null when it is no level's.</summary>
        public static int? LevelOfFile(string name)
        {
            var m = LevelName.Match(name);
            return m.Success && int.TryParse(m.Groups[1].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int level)
                ? level : null;
        }

        /// <summary>Whether a file is one of 0.1's level files (dungeon-NN.json), not a character.</summary>
        public static bool IsDungeonLevelFile(string path) => LevelOfFile(Path.GetFileName(path)) != null;

        /// <summary>The world's own .json files at the top of a 0.1 folder, which are never characters.</summary>
        private static readonly HashSet<string> WorldFiles = new(StringComparer.OrdinalIgnoreCase)
        {
            RosterName, AutomapName, DungeonName, StoreName, LibraryName, RecordsName, FormatName,
            ConfinementName, GuildmastersName,
        };

        /// <summary>Whether a bare file name is one of a 0.1 world's own .json files (roster, automap, ...), not a character.</summary>
        public static bool IsWorldFileName(string name) => WorldFiles.Contains(name);

        /// <summary>The bundled mods' own files in a 0.1 folder (their mod.json <c>dataFiles</c>).</summary>
        public static readonly IReadOnlyList<string> ModFileNames = new[] { "cartographer.json", "dpsmeter.json", "kaizen.json", "icloudsaves.json" };

        /// <summary>The files 0.1 writes at the top that are its settings, logs and the guild log's spare copy and print.</summary>
        private static readonly HashSet<string> PortOwnFiles = new(StringComparer.OrdinalIgnoreCase)
        {
            SettingsName, JournalName, ModsLogName, GuildLogName, GuildLogBackupName, GuildLogTextName,
        };

        /// <summary>
        /// The entries at the top of <paramref name="dir"/> that 0.1 itself wrote (docs/design/SAVES-0.2.md
        /// 7.3, "0.1's own"): its world files, dungeon files, party files, any other <c>*.json</c> that reads
        /// as a character, its settings and logs, the bundled mods' files, their <c>.tmp</c> and
        /// <c>.bad-</c> leftovers, the marker when it says less than Format 2, and the folders
        /// <c>last-good</c>, <c>damaged</c> and <c>BACKUP</c>. Bare names, sorted. Only reads; none when the
        /// folder is not there or will not list.
        /// </summary>
        public static List<string> OwnEntries(string dir)
        {
            var own = new List<string>();
            try
            {
                if (!Directory.Exists(dir)) return own;
                foreach (string d in Directory.GetDirectories(dir))
                {
                    string name = Path.GetFileName(d);
                    if (name.Equals(LastGoodName, StringComparison.OrdinalIgnoreCase) || name.Equals(DamagedName, StringComparison.OrdinalIgnoreCase)
                        || name.Equals(BackupName, StringComparison.OrdinalIgnoreCase))
                        own.Add(name);
                }
                foreach (string f in Directory.GetFiles(dir))
                {
                    string name = Path.GetFileName(f);
                    string bare = name;
                    if (bare.EndsWith(SafeFile.TempSuffix, StringComparison.OrdinalIgnoreCase)) bare = bare[..^SafeFile.TempSuffix.Length];
                    int bad = bare.IndexOf(".bad-", StringComparison.OrdinalIgnoreCase);
                    if (bad > 0) bare = bare[..bad];
                    if (bare.Equals(FormatName, StringComparison.OrdinalIgnoreCase))
                    {
                        if (SaveFormat.Read(dir).Format < SaveFormat.Current) own.Add(name);
                        continue;
                    }
                    bool mine = IsWorldFileName(bare) || IsDungeonLevelFile(bare) || IsPartyFileName(bare) || PortOwnFiles.Contains(bare)
                             || ModFileNames.Contains(bare, StringComparer.OrdinalIgnoreCase)
                             || (bare.StartsWith(DungeonName + ".old", StringComparison.OrdinalIgnoreCase)
                                 && bare[(DungeonName.Length + 4)..].All(char.IsAsciiDigit))
                             || (bare == name && name.EndsWith(CharacterExtension, StringComparison.OrdinalIgnoreCase) && ReadsAsCharacter(f));
                    if (mine) own.Add(name);
                }
            }
            catch { }
            own.Sort(StringComparer.Ordinal);
            return own;
        }

        /// <summary>A .json that parses with a name, as 0.1 tells a character file (Character.ReadRaw): only read.</summary>
        private static bool ReadsAsCharacter(string path)
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
                return doc.RootElement.ValueKind == JsonValueKind.Object
                    && doc.RootElement.TryGetProperty("Name", out var n) && n.ValueKind == JsonValueKind.String
                    && !string.IsNullOrWhiteSpace(n.GetString());
            }
            catch { return false; }
        }
    }
}
