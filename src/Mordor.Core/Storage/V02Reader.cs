using System.IO.Compression;
using System.Text;
using Mordor.Core.Storage.Binary;
using Mordor.Core.Storage.Log;

namespace Mordor.Core.Storage;

/// <summary>
/// Reads a 0.2 world - a saves folder of the 0.2 layout (docs/design/SAVES-0.2.md 3), or a zip of one -
/// into a <see cref="SaveWorld"/>, and changes nothing at all: the converter reads back what it wrote
/// with it before anything of the player's moves (7.3 step 5), and the tool opens a world with it.
///
/// Every character is its log replayed (<see cref="LogReader"/>), so every record's hash is checked,
/// and then read as the game reads a character (<see cref="Character.FromSaveText"/>): a log that does
/// not replay, or a character the game's tables do not know, is <see cref="CharacterStatus.Unreadable"/>
/// with the reason. A torn last line is left out, as the game leaves it out, and noted. Every world file
/// is decoded from bytes this has read itself, with its codec: one that will not read is null here and
/// noted, never set aside (that is the game's, <see cref="WorldFiles"/>). The mods' folders are kept
/// verbatim. Nothing under <c>config/</c>, <c>logs/</c>, <c>recovery/</c>, <c>backups/</c> or
/// <c>0.1-files/</c> is part of the world; only <c>config/settings.ini</c> is read, into
/// <see cref="SaveWorld.Entries"/>, for the converter's comparison.
///
/// As for the 0.1 reader, the game's tables (MDATA1) must be loaded first.
/// </summary>
public static class V02Reader
{
    /// <summary>The settings file's path inside the world, as <see cref="SaveWorld.Entries"/> keys it.</summary>
    public const string SettingsEntry = SaveFolder.ConfigName + "/" + SaveFolder.SettingsName;

    /// <summary>A 0.2 saves folder, or a zip of one. Throws when there is neither.</summary>
    public static SaveWorld Read(string source)
    {
        if (File.Exists(source))
        {
            using var zip = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return ReadZip(zip, source);
        }
        if (Directory.Exists(source)) return ReadFolder(source);
        throw new FileNotFoundException($"There is no saves folder or zip at {source}.", source);
    }

    /// <summary>A zip of a 0.2 world, from <paramref name="zip"/> (left open), named <paramref name="source"/>.</summary>
    public static SaveWorld ReadZip(Stream zip, string source)
    {
        var files = new List<(string, byte[])>();
        var notes = new List<SaveNote>();
        using (var archive = new ZipArchive(zip, ZipArchiveMode.Read, leaveOpen: true))
            foreach (var e in archive.Entries)
            {
                string path = e.FullName.Replace('\\', '/');
                if (path.EndsWith('/')) continue;
                if (path.StartsWith('/') || path.Split('/').Any(p => p == ".."))
                {
                    notes.Add(new SaveNote(SaveNoteKind.NotRead, path, "is not a path inside the zip, and was left out"));
                    continue;
                }
                if (!InWorld(path)) continue;
                using var s = e.Open();
                var buffer = new MemoryStream();
                s.CopyTo(buffer);
                files.Add((path, buffer.ToArray()));
            }
        return Build(source, fromZip: true, files, notes);
    }

    /// <summary>A 0.2 saves folder on disk, every file of the world in it opened for reading only.</summary>
    public static SaveWorld ReadFolder(string dir)
    {
        var files = new List<(string, byte[])>();
        var notes = new List<SaveNote>();
        void Take(string full)
        {
            string path = Path.GetRelativePath(dir, full).Replace(Path.DirectorySeparatorChar, '/');
            if (!InWorld(path)) return;
            try
            {
                using var s = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                var buffer = new MemoryStream();
                s.CopyTo(buffer);
                files.Add((path, buffer.ToArray()));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                notes.Add(new SaveNote(SaveNoteKind.NotRead, path, $"could not be read ({e.GetType().Name}: {e.Message}), and was left out"));
            }
        }
        var f = new SaveFolder(dir);
        if (File.Exists(f.FormatFile)) Take(f.FormatFile);
        if (File.Exists(f.SettingsFile)) Take(f.SettingsFile);
        // a link or junction inside the folder is not followed: its files are another folder's
        var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false };
        foreach (string part in new[] { f.CharactersDir, f.WorldDir, f.ModsDir })
            if (Directory.Exists(part))
                foreach (string file in Directory.EnumerateFiles(part, "*", options)) Take(file);
        return Build(dir, fromZip: false, files, notes);
    }

    /// <summary>
    /// Whether a path inside a saves folder is the world's (3: the marker, characters/, world/, mods/)
    /// or the settings file - and not a save's temporary file or a world file's previous version.
    /// </summary>
    private static bool InWorld(string path)
    {
        if (path.EndsWith(SafeFile.TempSuffix, StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(SaveFolder.PreviousSuffix, StringComparison.OrdinalIgnoreCase)) return false;
        if (path == SaveFolder.FormatName || path == SettingsEntry) return true;
        int slash = path.IndexOf('/');
        if (slash < 0) return false;
        string top = path[..slash];
        return top is SaveFolder.CharactersName or SaveFolder.WorldName or SaveFolder.ModsName;
    }

    private static string Why(Exception e) => $"{e.GetType().Name}: {e.Message}";

    private static SaveWorld Build(string source, bool fromZip, List<(string Path, byte[] Bytes)> files, List<SaveNote> notes)
    {
        var w = new SaveWorld { Source = source, FromZip = fromZip };
        w.Notes.AddRange(notes);
        void Note(SaveNoteKind kind, string subject, string text) => w.Notes.Add(new SaveNote(kind, subject, text));
        foreach (var (path, bytes) in files)
            if (!w.Entries.TryAdd(path, bytes)) Note(SaveNoteKind.NotRead, path, "is in the zip twice; the first is read");

        // ---- the marker
        if (w.Entries.TryGetValue(SaveFolder.FormatName, out var marker))
        {
            try { (w.Format, w.WrittenBy) = SaveFormat.Parse(Encoding.UTF8.GetString(marker)); }
            catch (Exception e) { Note(SaveNoteKind.Damaged, SaveFolder.FormatName, "would not read: " + Why(e)); }
            if (w.Format > SaveFormat.Current)
                Note(SaveNoteKind.NewerFormat, SaveFolder.FormatName, $"says layout {w.Format}, written by {w.WrittenBy}, newer than this version's {SaveFormat.Current}");
        }

        // ---- the characters: each log replayed, then read as the game reads a character
        string charactersPrefix = SaveFolder.CharactersName + "/";
        foreach (var (path, bytes) in w.Entries.Where(e => e.Key.StartsWith(charactersPrefix, StringComparison.Ordinal)))
        {
            string name = path[charactersPrefix.Length..];
            if (name.Contains('/') || !name.EndsWith(CharacterLog.Extension, StringComparison.Ordinal))
            {
                Note(SaveNoteKind.UnknownFile, path, !name.Contains('/') && name.EndsWith(SaveFolder.V01.CharacterExtension, StringComparison.OrdinalIgnoreCase)
                    ? "is a 0.1 character's file, not part of the world until the game editor upgrades it"
                    : "is not a character log; nothing else belongs in characters/");
                continue;
            }
            string id = CharacterLog.IdOfPath(name);
            if (!CharacterId.IsValid(id))
            {
                w.Characters.Add(new SavedCharacter { FileName = path, Status = CharacterStatus.Unreadable, Reason = "its file name is no character id" });
                Note(SaveNoteKind.Damaged, path, "its file name is no character id");
                continue;
            }
            LogReadResult read;
            try { read = LogReader.Read(bytes, id); }
            catch (Exception e)
            {
                w.Characters.Add(new SavedCharacter { FileName = path, Status = CharacterStatus.Unreadable, Reason = Why(e) });
                Note(SaveNoteKind.Damaged, path, "would not read as a character log: " + Why(e));
                continue;
            }
            if (!read.Ok)
            {
                w.Characters.Add(new SavedCharacter { FileName = path, Status = CharacterStatus.Unreadable, Reason = "corrupted log: " + read.Corruption });
                Note(SaveNoteKind.Damaged, path, "is a corrupted log: " + read.Corruption);
                continue;
            }
            if (read.Torn != null) Note(SaveNoteKind.Damaged, path, read.Torn.Note(id));
            try
            {
                var c = Character.FromSaveText(read.State!.ToText(keepNullMembers: false), path);
                c.Id = id;
                c.Format = Character.RecordFormat;
                w.Characters.Add(new SavedCharacter { FileName = path, Status = CharacterStatus.Ok, Character = c, Id = id });
            }
            catch (Exception e)
            {
                w.Characters.Add(new SavedCharacter { FileName = path, Status = CharacterStatus.Unreadable, Reason = Why(e) });
                Note(SaveNoteKind.Damaged, path, "replays, but would not read as a character: " + Why(e));
            }
        }

        // ---- the world's files, each with its codec
        string World(string name) => SaveFolder.WorldName + "/" + name;
        T? Decode<T>(string path, Func<byte[], T> decode) where T : class
        {
            if (!w.Entries.TryGetValue(path, out var b)) return null;
            try { return decode(b); }
            catch (Exception e) { Note(SaveNoteKind.Damaged, path, "would not read: " + Why(e)); return null; }
        }
        w.RosterIds = Decode(World(SaveFolder.RosterName), RosterCodec.Decode);
        w.PartiesById = Decode(World(SaveFolder.PartiesName), PartiesCodec.Decode);
        w.Library = Decode(World(SaveFolder.LibraryName), LibraryCodec.Decode);
        w.Records = Decode(World(SaveFolder.RecordsName), RecordsCodec.Decode);
        w.Store = Decode(World(SaveFolder.StoreName), StoreCodec.Decode);
        w.Confinement = Decode(World(SaveFolder.ConfinementName), ConfinementCodec.Decode);
        w.Guildmasters = Decode(World(SaveFolder.GuildmastersName), GuildmastersCodec.Decode);
        w.GuildLog = Decode(World(SaveFolder.GuildLogName), GuildLogCodec.Decode);

        // the levels: world/automap/NN.bin and world/dungeon/NN.bin
        SortedDictionary<int, string> Levels(string folder)
        {
            var found = new SortedDictionary<int, string>();
            string prefix = World(folder) + "/";
            foreach (string p in w.Entries.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)))
            {
                string name = p[prefix.Length..];
                if (!name.Contains('/') && SaveFolder.LevelOfFile(name) is int level && found.TryAdd(level, p)) continue;
                Note(SaveNoteKind.UnknownFile, p, "is not a level's file");
            }
            return found;
        }
        var mapLevels = Levels(SaveFolder.AutomapName);
        if (mapLevels.Count > 0)
        {
            var map = new SharedMap();
            foreach (var (level, p) in mapLevels)
            {
                try { AutomapLevelCodec.Decode(w.Entries[p], map, level); }
                catch (Exception e) { Note(SaveNoteKind.Damaged, p, "would not read: " + Why(e)); }
            }
            w.Automap = map;
        }
        var roomLevels = Levels(SaveFolder.DungeonName);
        bool hasTop = w.Entries.ContainsKey(World(SaveFolder.WorldStateName));
        if (roomLevels.Count > 0 || hasTop)
        {
            var dungeon = new DungeonState();
            if (hasTop)
            {
                try { WorldCodec.Decode(w.Entries[World(SaveFolder.WorldStateName)], dungeon); }
                catch (Exception e) { Note(SaveNoteKind.Damaged, World(SaveFolder.WorldStateName), "would not read: " + Why(e)); }
            }
            foreach (var (level, p) in roomLevels)
            {
                try { DungeonLevelCodec.Decode(w.Entries[p], dungeon, level); }
                catch (Exception e) { Note(SaveNoteKind.Damaged, p, "would not read: " + Why(e)); }
            }
            w.Dungeon = dungeon;
        }

        // ---- the mods' folders, verbatim
        string modsPrefix = SaveFolder.ModsName + "/";
        foreach (var (path, bytes) in w.Entries.Where(e => e.Key.StartsWith(modsPrefix, StringComparison.Ordinal)))
            w.ModFiles[path] = bytes;
        return w;
    }
}
