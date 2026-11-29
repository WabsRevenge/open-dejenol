using System.Security.Cryptography;
using System.Text.Json;

namespace Mordor.Core.GameData;

/// <summary>One source file a copy of the game data was made from: its name, SHA-256 and size.</summary>
public sealed record GameDataSource(string File, string Sha256, long Size);

/// <summary>A copy of the game data in the saves folder: its name, folder, when it was made and from what.</summary>
public sealed record GameDataCopyInfo(string Name, string Dir, DateTimeOffset Made, IReadOnlyList<GameDataSource> Sources);

/// <summary>
/// Editable copies of the game data (docs/design/SAVES-0.2.md 10.2, "Game data"). A copy is MDATA1,
/// 2, 3, 5 and 11 taken from the game folder into <c>S/gamedata/&lt;name&gt;/</c> (SaveFolder), with a
/// <c>set.json</c> recording the source files' SHA-256 and sizes. The game folder's files are only
/// ever opened for reading: a copy is read whole and written elsewhere, and nothing here writes
/// under the game folder.
///
/// <para>Playing on a copy is a setting, <c>[Game data] Copy=&lt;name&gt;</c> in the saves folder's
/// <c>config/settings.ini</c> (empty, or absent, for the game folder's own files), chosen in Options.
/// <see cref="GameFiles.DataFile"/>, the one place every MDATA path is built, answers the chosen
/// copy's file where the copy has it (<see cref="FileFor"/>), so every loader reads the copy. Nothing
/// warns about it in play: the player chose it. A copy made from another game folder (its hashes
/// differ from this folder's files, <see cref="FromThisGame"/>) is offered and used like any other.
/// Whether the game is the full version or the shareware is decided from the game folder alone
/// (<see cref="GameFiles.Check"/> reads <see cref="GameFiles.RealDataFile"/>), so a copy cannot turn
/// the shareware into the full game.</para>
///
/// <para>The copies are edited by <see cref="GameDataTable"/>, field by field in place.</para>
/// </summary>
public static class GameDataCopy
{
    /// <summary>The files a copy holds: the ones the port reads, MORDOR.EXE aside.</summary>
    public static readonly string[] Files = { "MDATA1.MDR", "MDATA2.MDR", "MDATA3.MDR", "MDATA5.MDR", "MDATA11.MDR" };

    /// <summary>The setting's section and key in <c>config/settings.ini</c>.</summary>
    public const string Section = "Game data";
    public const string Key = "Copy";

    /// <summary>The longest name a copy may have.</summary>
    public const int MaxNameLength = 40;

    /// <summary><c>set.json</c>'s own layout number.</summary>
    public const int SetFormat = 1;

    private sealed class SetFile
    {
        public int Format { get; set; }
        public string Name { get; set; } = "";
        public DateTimeOffset Made { get; set; }
        public List<GameDataSource> Files { get; set; } = new();
    }

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>Whether <paramref name="fileName"/> is one of the files a copy holds (any case).</summary>
    public static bool Holds(string fileName) => Files.Any(f => string.Equals(f, fileName, StringComparison.OrdinalIgnoreCase));

    // ------------------------------------------------------------------ names

    private static readonly string[] Reserved =
        { "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
          "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9" };

    /// <summary>
    /// Why <paramref name="name"/> cannot name a copy, or null when it can: one to
    /// <see cref="MaxNameLength"/> letters, digits, spaces and <c>- _ . ( ) '</c>, not beginning or
    /// ending with a space or a dot, and not a name Windows keeps for a device. It is a folder's name
    /// on every system the game runs on, and the settings line's value, which is read trimmed.
    /// </summary>
    public static string? NameRefusal(string? name)
    {
        if (string.IsNullOrEmpty(name)) return "A copy needs a name.";
        if (name.Length > MaxNameLength) return $"A copy's name is at most {MaxNameLength} characters.";
        if (name[0] is ' ' or '.' || name[^1] is ' ' or '.') return "A copy's name cannot begin or end with a space or a dot.";
        foreach (char c in name)
            if (!(char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' or '.' or '(' or ')' or '\''))
                return $"A copy's name cannot hold \"{c}\": letters, digits, spaces and - _ . ( ) ' only.";
        string stem = name.Split('.')[0].TrimEnd();
        if (Reserved.Any(r => string.Equals(r, stem, StringComparison.OrdinalIgnoreCase)))
            return $"\"{name}\" is a name Windows keeps for a device.";
        return null;
    }

    // ------------------------------------------------------------------ making, listing, deleting

    /// <summary>
    /// Make a copy called <paramref name="name"/> of the game folder's data files (<see cref="Files"/>,
    /// found as <see cref="GameFiles.RealDataFile"/> finds them) in <paramref name="savesDir"/>. Each
    /// source is read once, whole, with read access only; its hash is taken from the bytes read and
    /// the bytes are what is written, so set.json describes exactly what the copy holds. Throws
    /// <see cref="InvalidOperationException"/> with the reason for a name that is refused or taken, or
    /// a source file that is not there; a copy that fails part way is taken away again.
    /// </summary>
    public static GameDataCopyInfo Make(string gameDir, string savesDir, string name)
    {
        if (NameRefusal(name) is string why) throw new InvalidOperationException(why);
        var folder = new SaveFolder(savesDir);
        if (Exists(savesDir, name)) throw new InvalidOperationException($"There is already a copy called \"{name}\".");
        var sources = new List<(string File, byte[] Bytes)>();
        foreach (string f in Files)
        {
            string from = GameFiles.RealDataFile(gameDir, f);
            if (!File.Exists(from)) throw new InvalidOperationException($"The game folder has no {f} to copy.");
            sources.Add((f, ReadOnly(from)));
        }

        string dir = folder.GameDataCopyDir(name);
        try
        {
            Directory.CreateDirectory(dir);
            foreach (var (f, bytes) in sources) SafeFile.WriteAllBytes(Path.Combine(dir, f), bytes);
            var set = new SetFile
            {
                Format = SetFormat,
                Name = name,
                Made = DateTimeOffset.UtcNow,
                Files = sources.Select(s => new GameDataSource(s.File, Hash(s.Bytes), s.Bytes.LongLength)).ToList(),
            };
            // set.json last: a folder without it is a copy that was never finished, and is not listed
            SafeFile.WriteAllText(folder.GameDataSetFile(name), JsonSerializer.Serialize(set, Json));
            return new GameDataCopyInfo(name, dir, set.Made, set.Files);
        }
        catch
        {
            RemoveCopyFiles(dir);
            throw;
        }
    }

    /// <summary>The bytes of a file opened for reading only, and shared with anything else that has it open.</summary>
    private static byte[] ReadOnly(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var bytes = new byte[fs.Length];
        fs.ReadExactly(bytes);
        return bytes;
    }

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    /// <summary>A folder of that name (any case) is under <c>gamedata/</c>, finished or not.</summary>
    public static bool Exists(string savesDir, string name)
    {
        var folder = new SaveFolder(savesDir);
        try
        {
            return Directory.Exists(folder.GameDataDir)
                && Directory.GetDirectories(folder.GameDataDir).Any(d => string.Equals(Path.GetFileName(d), name, StringComparison.OrdinalIgnoreCase));
        }
        catch { return false; }
    }

    /// <summary>The copy called <paramref name="name"/>, or null when there is none or its set.json does not read.</summary>
    public static GameDataCopyInfo? Find(string savesDir, string name)
    {
        if (NameRefusal(name) != null) return null;
        var folder = new SaveFolder(savesDir);
        try
        {
            string setFile = folder.GameDataSetFile(name);
            if (!File.Exists(setFile)) return null;
            var set = JsonSerializer.Deserialize<SetFile>(File.ReadAllText(setFile));
            if (set == null) return null;
            // the folder's own name is the copy's name; set.json's is only a record of it
            string dir = folder.GameDataCopyDir(name);
            return new GameDataCopyInfo(Path.GetFileName(dir), dir, set.Made, set.Files ?? new());
        }
        catch { return null; }
    }

    /// <summary>The copies in the saves folder, by name; a folder without a set.json that reads is not one.</summary>
    public static IReadOnlyList<GameDataCopyInfo> List(string savesDir)
    {
        var folder = new SaveFolder(savesDir);
        var list = new List<GameDataCopyInfo>();
        try
        {
            if (!Directory.Exists(folder.GameDataDir)) return list;
            foreach (string d in Directory.GetDirectories(folder.GameDataDir))
                if (Find(savesDir, Path.GetFileName(d)) is { } info) list.Add(info);
        }
        catch { }
        return list.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// Delete the copy called <paramref name="name"/>: its data files and set.json (and a save of
    /// one left half done), then its folder if that leaves it empty. Nothing else is touched - not a
    /// file of the player's own put beside them, and never anything outside the copy's folder. When
    /// the copy was the one chosen, the setting goes back to the game folder's own files. True when
    /// the copy is gone.
    /// </summary>
    public static bool Delete(string savesDir, string name)
    {
        if (NameRefusal(name) != null) return false;
        var folder = new SaveFolder(savesDir);
        string dir = folder.GameDataCopyDir(name);
        if (!Directory.Exists(dir)) return false;
        bool chosen = string.Equals(Chosen(savesDir), name, StringComparison.OrdinalIgnoreCase);
        RemoveCopyFiles(dir);
        if (chosen) Choose(savesDir, "");
        return !File.Exists(folder.GameDataSetFile(name));
    }

    /// <summary>The copy's own files out of <paramref name="dir"/>, then the folder if it is empty; no recursion.</summary>
    private static void RemoveCopyFiles(string dir)
    {
        // set.json first: from then on the folder is no longer offered as a copy
        foreach (string f in new[] { SaveFolder.GameDataSetName }.Concat(Files))
            foreach (string p in new[] { Path.Combine(dir, f), Path.Combine(dir, f) + SafeFile.TempSuffix })
                try { if (File.Exists(p)) File.Delete(p); } catch { }
        try { if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir, recursive: false); }
        catch { }
    }

    /// <summary>
    /// Whether the copy was made from this game folder's files as they are now: every source's
    /// hash and size the same. Only for the tool to say so; a copy from another folder is used all
    /// the same.
    /// </summary>
    public static bool FromThisGame(GameDataCopyInfo copy, string gameDir)
    {
        foreach (string f in Files)
        {
            var src = copy.Sources.FirstOrDefault(s => string.Equals(s.File, f, StringComparison.OrdinalIgnoreCase));
            string real = GameFiles.RealDataFile(gameDir, f);
            if (src == null || !File.Exists(real)) return false;
            try
            {
                var bytes = ReadOnly(real);
                if (bytes.LongLength != src.Size || !string.Equals(Hash(bytes), src.Sha256, StringComparison.OrdinalIgnoreCase)) return false;
            }
            catch { return false; }
        }
        return true;
    }

    // ------------------------------------------------------------------ the setting

    /// <summary>The copy the game plays on, as the setting names it; "" for the game folder's own files.</summary>
    public static string Chosen(string savesDir)
    {
        try { return Ini.Read(new SaveFolder(savesDir).SettingsFile).Text(Section, Key); }
        catch { return ""; }
    }

    /// <summary>
    /// Play on the copy called <paramref name="name"/> from now on, or on the game folder's own files
    /// for "". False when there is no such copy or the setting could not be written; never throws.
    /// </summary>
    public static bool Choose(string savesDir, string name)
    {
        name = (name ?? "").Trim();
        if (name != "" && Find(savesDir, name) == null) return false;
        try
        {
            string file = new SaveFolder(savesDir).SettingsFile;
            if (Path.GetDirectoryName(file) is { Length: > 0 } parent) Directory.CreateDirectory(parent);
            var ini = Ini.Read(file);
            ini.Set(Section, Key, name);
            return ini.Write(file);
        }
        catch { return false; }
    }

    /// <summary>
    /// The chosen copy's file for <paramref name="fileName"/>, or null: for a file a copy does not
    /// hold, with no copy chosen, or when the chosen copy (or that file of it) is not there - the
    /// game folder's own file is read then, without a word, as with no copy chosen.
    /// </summary>
    public static string? FileFor(string gameDir, string fileName)
    {
        if (!Holds(fileName)) return null;
        try
        {
            string saves = Saves.DirFor(gameDir);
            string name = Chosen(saves);
            if (name == "" || NameRefusal(name) != null) return null;
            var folder = new SaveFolder(saves);
            if (!File.Exists(folder.GameDataSetFile(name))) return null;
            string path = Path.Combine(folder.GameDataCopyDir(name), Files.First(f => string.Equals(f, fileName, StringComparison.OrdinalIgnoreCase)));
            return File.Exists(path) ? path : null;
        }
        catch { return null; }
    }
}
