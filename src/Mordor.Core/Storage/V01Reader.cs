using System.IO.Compression;
using System.Text;

namespace Mordor.Core.Storage;

/// <summary>
/// Reads a 0.1 saves folder - or a zip of one - into a <see cref="SaveWorld"/>, and changes nothing
/// at all (docs/design SAVES-0.2, 7.3 step 2). The game's own loaders write while they read:
/// <see cref="Roster.Saved"/> renames files and copies them to last-good, <see cref="SaveRecovery"/>
/// puts damaged files back, <see cref="DungeonState.Load"/> splits an old dungeon.json,
/// <see cref="Guildmasters.LoadSeeded"/> seeds and logs, <see cref="SaveFormat.Stamp"/> writes the
/// marker, the save journal notes every load, and the Library moves a bad file aside. This uses only
/// their pure halves (<see cref="Character.FromSaveText"/>, <see cref="DungeonState.FromFiles"/>,
/// <see cref="Librarian.Store.Parse"/>, the <c>FromJson</c>s), on bytes it has read itself, opening
/// every file for reading only. The converter runs it on the player's folder before anything moves.
///
/// A zip is read directly, without unpacking: a folder from Linux can hold Bob.json beside bob.json,
/// which no Windows or macOS folder can, so the fixtures (tests/fixtures) are zips, and a zip of a
/// folder from anywhere reads the same.
///
/// The characters are read as <see cref="Character.Load"/> reads them, so the game's tables (MDATA1)
/// must be loaded first, as for play: a race or guild that is not in them makes the character
/// unreadable, with the reason.
///
/// Which top-level file is what follows 0.1 exactly: every <c>*.json</c> but a party file that
/// reads with a name is a character, whatever its name (<see cref="Roster.Saved"/>); one that will
/// not read is a damaged character unless its name is one of the world's, a level's or a bundled
/// mod's (<see cref="SaveRecovery.MayBeCharacter"/>); one that reads without a name is no character.
/// </summary>
public static class V01Reader
{
    /// <summary>The bundled mods' own files in a 0.1 saves folder (their mod.json <c>dataFiles</c>).</summary>
    public static readonly IReadOnlyList<string> ModFileNames = new[] { "cartographer.json", "dpsmeter.json", "kaizen.json", "icloudsaves.json" };

    /// <summary>The files 0.1 writes at the top level that hold no part of the world read here: settings, logs, the guild log's spare copy and print.</summary>
    private static readonly HashSet<string> PortFileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        SaveFolder.V01.SettingsName, SaveFolder.V01.JournalName, SaveFolder.V01.ModsLogName,
        SaveFolder.V01.GuildLogBackupName, SaveFolder.V01.GuildLogTextName,
    };

    /// <summary>The folders 0.1 makes in the saves folder.</summary>
    private static readonly HashSet<string> PortFolderNames = new(StringComparer.OrdinalIgnoreCase)
    {
        SaveFolder.V01.LastGoodName, SaveFolder.V01.DamagedName, SaveFolder.V01.BackupName,
    };

    /// <summary>A folder, or a zip file, of a 0.1 saves folder. Throws when there is neither.</summary>
    public static SaveWorld Read(string source)
    {
        if (File.Exists(source))
        {
            using var zip = OpenToRead(source);
            return ReadZip(zip, source);
        }
        if (Directory.Exists(source)) return ReadFolder(source);
        throw new FileNotFoundException($"There is no saves folder or zip at {source}.", source);
    }

    /// <summary>A zip of a 0.1 saves folder, from <paramref name="zip"/> (left open), named <paramref name="source"/>.</summary>
    public static SaveWorld ReadZip(Stream zip, string source)
    {
        var notes = new List<SaveNote>();
        var files = new List<(string Path, byte[] Bytes)>();
        var folders = new List<string>();
        using (var archive = new ZipArchive(zip, ZipArchiveMode.Read, leaveOpen: true))
            foreach (var e in archive.Entries)
            {
                string path = e.FullName.Replace('\\', '/');
                if (path.StartsWith('/') || path.Split('/').Any(p => p == ".."))
                {
                    notes.Add(new SaveNote(SaveNoteKind.NotRead, path, "is not a path inside the zip, and was left out"));
                    continue;
                }
                if (path.EndsWith('/')) { folders.Add(path.TrimEnd('/')); continue; }
                using var s = e.Open();
                var buffer = new MemoryStream();
                s.CopyTo(buffer);
                files.Add((path, buffer.ToArray()));
            }
        // a zip of the folder itself ("saves/Bob.json", ...): its one folder is the saves folder
        var tops = files.Select(f => f.Path).Concat(folders).Select(p => p.Split('/')[0]).Distinct(StringComparer.Ordinal).ToList();
        if (tops.Count == 1 && files.Count > 0 && files.All(f => f.Path.Contains('/')))
        {
            string root = tops[0] + "/";
            notes.Add(new SaveNote(SaveNoteKind.ZipFolder, tops[0], "the zip holds the saves folder inside this folder, which is read as the saves folder"));
            files = files.Select(f => (f.Path[root.Length..], f.Bytes)).ToList();
            folders = folders.Where(f => f.Length > root.Length).Select(f => f[root.Length..]).ToList();
        }
        return Build(source, fromZip: true, files, folders, notes);
    }

    /// <summary>A 0.1 saves folder on disk, every file in it opened for reading only.</summary>
    public static SaveWorld ReadFolder(string dir)
    {
        var notes = new List<SaveNote>();
        var files = new List<(string Path, byte[] Bytes)>();
        // a link or junction inside the folder is not followed: its files are another folder's
        var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false };
        foreach (string f in Directory.EnumerateFiles(dir, "*", options))
        {
            string path = Path.GetRelativePath(dir, f).Replace(Path.DirectorySeparatorChar, '/');
            try
            {
                using var s = OpenToRead(f);
                var buffer = new MemoryStream();
                s.CopyTo(buffer);
                files.Add((path, buffer.ToArray()));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                notes.Add(new SaveNote(SaveNoteKind.NotRead, path, $"could not be read ({e.GetType().Name}: {e.Message}), and was left out"));
            }
        }
        var folders = Directory.EnumerateDirectories(dir).Select(Path.GetFileName).OfType<string>().ToList();
        return Build(dir, fromZip: false, files, folders, notes);
    }

    /// <summary>A file opened to be read and nothing else, letting anything else go on using it.</summary>
    private static FileStream OpenToRead(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    /// <summary>Bytes as File.ReadAllText reads a file: UTF-8 unless a byte order mark says otherwise.</summary>
    internal static string Text(byte[] bytes)
    {
        using var r = new StreamReader(new MemoryStream(bytes), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return r.ReadToEnd();
    }

    private static string Why(Exception e) => $"{e.GetType().Name}: {e.Message}";

    private static bool IsModFile(string name) => ModFileNames.Contains(name, StringComparer.OrdinalIgnoreCase);

    private static bool IsJson(string name) => name.EndsWith(SaveFolder.V01.CharacterExtension, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// A file 0.1 takes for a character, read as one: the character, or null when it is none (it reads
    /// without a name, or it will not read and its name is the world's or a mod's, so it is that file).
    /// </summary>
    private static SavedCharacter? AsCharacter(string path, byte[] bytes, bool mayBeCharacter)
    {
        string text = Text(bytes);
        Character raw;
        try { raw = Character.ParseRaw(text); }
        catch (Exception e)
        {
            return mayBeCharacter ? new SavedCharacter { FileName = path, Status = CharacterStatus.Unreadable, Reason = Why(e) } : null;
        }
        if (string.IsNullOrWhiteSpace(raw.Name)) return null;
        try { return new SavedCharacter { FileName = path, Status = CharacterStatus.Ok, Character = Character.FromSaveText(text, path) }; }
        catch (Exception e) { return new SavedCharacter { FileName = path, Status = CharacterStatus.Unreadable, Reason = Why(e) }; }
    }

    private static SaveWorld Build(string source, bool fromZip, List<(string Path, byte[] Bytes)> files, List<string> emptyFolders, List<SaveNote> notes)
    {
        var w = new SaveWorld { Source = source, FromZip = fromZip };
        w.Notes.AddRange(notes);
        void Note(SaveNoteKind kind, string subject, string text) => w.Notes.Add(new SaveNote(kind, subject, text));

        foreach (var (path, bytes) in files)
            if (!w.Entries.TryAdd(path, bytes)) Note(SaveNoteKind.NotRead, path, "is in the zip twice; the first is read");

        // ---- what is at the top level
        var top = w.Entries.Keys.Where(p => !p.Contains('/')).ToList();   // ordinal, as Entries is
        foreach (string folder in w.Entries.Keys.Where(p => p.Contains('/')).Select(p => p[..p.IndexOf('/')])
                     .Concat(emptyFolders.Select(f => f.Split('/')[0])).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            w.Folders.Add(folder);
            if (!PortFolderNames.Contains(folder)) Note(SaveNoteKind.UnknownFolder, folder, "is a folder 0.1 does not make");
        }
        foreach (var twins in top.GroupBy(n => n, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            Note(SaveNoteKind.CaseTwins, string.Join(" ", twins), "differ only in the case of their letters, which one folder on Windows or macOS cannot hold");

        // ---- the marker
        if (w.Entries.TryGetValue(SaveFolder.V01.FormatName, out var marker))
        {
            try { (w.Format, w.WrittenBy) = SaveFormat.Parse(Text(marker)); }
            catch (Exception e) { Note(SaveNoteKind.Damaged, SaveFolder.V01.FormatName, "would not read: " + Why(e)); }
            if (w.Format > SaveFolder.V01.Format)
                Note(SaveNoteKind.NewerFormat, SaveFolder.V01.FormatName, $"says layout {w.Format}, written by {w.WrittenBy}, newer than 0.1's {SaveFolder.V01.Format}");
        }

        // ---- every top-level .json but a party file may be a character (Roster.Saved)
        var taken = new HashSet<string>(StringComparer.Ordinal);   // world or level files that hold a character instead
        foreach (string name in top.Where(n => IsJson(n) && !SaveFolder.V01.IsPartyFileName(n)))
        {
            bool world = SaveFolder.V01.IsWorldFileName(name) || SaveFolder.V01.IsDungeonLevelFile(name);
            bool mod = IsModFile(name);
            if (AsCharacter(name, w.Entries[name], mayBeCharacter: !world && !mod) is not SavedCharacter c) continue;
            w.Characters.Add(c);
            if (c.Status == CharacterStatus.Unreadable)
            {
                Note(SaveNoteKind.Damaged, name, "is taken for a character and would not read as one: " + c.Reason);
                continue;
            }
            if (world)
            {
                taken.Add(name);
                Note(SaveNoteKind.CharacterInWorldFile, name, $"holds the character \"{c.Name}\", not the world's file of that name");
            }
            else if (mod) Note(SaveNoteKind.CharacterInModFile, name, $"holds the character \"{c.Name}\"; the mod keeps its own data in that file too");
            if (!world && name != SaveFolder.V01.CharacterFileName(c.Name))
                Note(SaveNoteKind.FileNameNotTheRule, name, $"holds \"{c.Name}\", whom 0.1 saves as {SaveFolder.V01.CharacterFileName(c.Name)}");
        }
        foreach (string path in w.Entries.Keys.Where(p => p.StartsWith(SaveFolder.V01.LastGoodName + "/", StringComparison.OrdinalIgnoreCase)
                                                        && p.Count(ch => ch == '/') == 1 && IsJson(p)))
            if (AsCharacter(path, w.Entries[path], mayBeCharacter: true) is SavedCharacter good)
            {
                w.LastGood.Add(good);
                if (good.Status == CharacterStatus.Unreadable) Note(SaveNoteKind.Damaged, path, "would not read as a character: " + good.Reason);
            }

        // ---- the world's files
        string? WorldText(string name) =>
            w.Entries.TryGetValue(name, out var b) && !taken.Contains(name) ? Text(b) : null;
        T? World<T>(string name, Func<string, T?> parse) where T : class
        {
            if (WorldText(name) is not string text) return null;
            try { return parse(text); }
            catch (Exception e) { Note(SaveNoteKind.Damaged, name, "would not read: " + Why(e)); return null; }
        }
        w.RosterRecords = World(SaveFolder.V01.RosterName, Roster.Parse);
        w.Automap = World(SaveFolder.V01.AutomapName, SharedMap.FromJson);
        w.Records = World(SaveFolder.V01.RecordsName, HallRecords.FromJson);
        w.Store = World(SaveFolder.V01.StoreName, StoreStock.FromJson);
        w.Confinement = World(SaveFolder.V01.ConfinementName, t => Confinement.FromJson(t) ?? new Confinement());
        w.Guildmasters = World(SaveFolder.V01.GuildmastersName, Guildmasters.FromJson);
        if (WorldText(SaveFolder.V01.LibraryName) is string library)
        {
            w.Library = Librarian.Store.Parse(library);
            if (w.Library == null) Note(SaveNoteKind.Damaged, SaveFolder.V01.LibraryName, "is not a Library file");
            else w.Library.SettleOnLoad(null);
        }
        if (w.Entries.TryGetValue(SaveFolder.V01.GuildLogName, out var log))
        {
            w.GuildLog = GuildLog.Parse(new MemoryStream(log, writable: false), out bool whole);
            if (!whole) Note(SaveNoteKind.Damaged, SaveFolder.V01.GuildLogName, $"does not read to its end: {w.GuildLog.Count} entries read, the rest lost");
        }

        // the dungeon, as DungeonState.Load reads it, an old single file read in memory and not split
        var levels = top.Where(n => SaveFolder.V01.IsDungeonLevelFile(n) && !taken.Contains(n)).ToList();
        string? dungeonText = WorldText(SaveFolder.V01.DungeonName);
        if (dungeonText != null || levels.Count > 0)
        {
            w.Dungeon = DungeonState.FromFiles(
                dungeonText is string t ? (SaveFolder.V01.DungeonName, () => t) : null,
                levels.Select(n => (n, (Func<string>)(() => Text(w.Entries[n])))).ToList(),
                said => Note(SaveNoteKind.Damaged, said.Split(' ')[0], said));
            if (w.Dungeon.FromSingleFile)
                Note(SaveNoteKind.UnsplitDungeon, SaveFolder.V01.DungeonName, "is the single file of 0.1.8 and before, read as it stands: the game would split it into a file per level");
        }

        // ---- the remembered parties
        foreach (string name in top.Where(SaveFolder.V01.IsPartyFileName))
        {
            try
            {
                var party = Party.ReadRemembered(Text(w.Entries[name]));
                if (party != null)
                    w.Parties.Add(new RememberedParty(name, party.Value.Leader ?? "", (party.Value.Members ?? new()).ToList()));
            }
            catch (Exception e) { Note(SaveNoteKind.Damaged, name, "would not read as a party: " + Why(e)); }
        }

        // ---- the rest: the mods' files, the port's own, and what 0.1 did not write
        foreach (string name in top)
        {
            if (IsModFile(name)) { w.ModFiles[name] = w.Entries[name]; continue; }
            bool character = w.CharacterIn(name) != null;
            bool known = SaveFolder.V01.IsWorldFileName(name) || SaveFolder.V01.IsDungeonLevelFile(name) || SaveFolder.V01.IsPartyFileName(name)
                      || string.Equals(name, SaveFolder.V01.GuildLogName, StringComparison.OrdinalIgnoreCase);
            if (character || known) continue;
            w.OtherFiles.Add(name);
            if (PortFileNames.Contains(name) || IsKeptDungeon(name)) continue;
            if (name.EndsWith(SafeFile.TempSuffix, StringComparison.OrdinalIgnoreCase))
                Note(SaveNoteKind.LeftoverTemp, name, "is a save's temporary file, left by a write that never finished");
            else if (name.Contains(".bad-", StringComparison.OrdinalIgnoreCase))
                Note(SaveNoteKind.SetAside, name, "is a file the Library or a mod moved aside because it would not read");
            else
                Note(SaveNoteKind.UnknownFile, name, "is not a file 0.1 writes");
        }
        return w;
    }

    /// <summary>dungeon.json.old, .old2 and on: the single dungeon.json kept by a split (<see cref="SaveFolder.V01.DungeonKeptName"/>).</summary>
    private static bool IsKeptDungeon(string name)
    {
        string old = SaveFolder.V01.DungeonKeptName(1);
        return name.StartsWith(old, StringComparison.OrdinalIgnoreCase) && name[old.Length..].All(char.IsAsciiDigit);
    }
}
