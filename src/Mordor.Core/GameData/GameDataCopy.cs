namespace Mordor.Core.GameData;

/// <summary>A copy of the game data in the saves folder: its name (its folder's) and its folder.</summary>
public sealed record GameDataCopyInfo(string Name, string Dir);

/// <summary>
/// Copies of the game data (docs/design/SAVES-0.2.md 10.2, "Game data"). A copy is a folder under
/// <c>S/gamedata/</c> (SaveFolder) that the player made, holding any of <see cref="Files"/> copied
/// from the game folder; neither the game nor the tool makes or deletes one. Each file a copy holds
/// is read in place of the game folder's, and a file it lacks is the game folder's. A
/// <c>set.json</c> left in one by an earlier version is ignored. Nothing here writes under the game
/// folder.
///
/// <para>Playing on a copy is a setting, <c>[Game data] Copy=&lt;name&gt;</c> in the saves folder's
/// <c>config/settings.ini</c> (empty, or absent, for the game folder's own files), chosen in Options
/// or the Save Tool. <see cref="GameFiles.DataFile"/>, the one place every MDATA path is built,
/// answers the chosen copy's file where the copy has it (<see cref="FileFor"/>), so every loader
/// reads the copy. Nothing warns about it in play: the player chose it. Whether the game is the full
/// version or the shareware is decided from the game folder alone (<see cref="GameFiles.Check"/>
/// reads <see cref="GameFiles.RealDataFile"/>), so a copy cannot turn the shareware into the full
/// game.</para>
///
/// <para>The copies are edited by <see cref="GameDataTable"/>, field by field in place.</para>
/// </summary>
public static class GameDataCopy
{
    /// <summary>The files a copy can hold: the ones the port reads, MORDOR.EXE aside.</summary>
    public static readonly string[] Files = { "MDATA1.MDR", "MDATA2.MDR", "MDATA3.MDR", "MDATA5.MDR", "MDATA11.MDR" };

    /// <summary>The setting's section and key in <c>config/settings.ini</c>.</summary>
    public const string Section = "Game data";
    public const string Key = "Copy";

    /// <summary>The longest name a copy may have.</summary>
    public const int MaxNameLength = 40;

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
    /// on every system the game runs on, and the settings line's value, which is read trimmed. A
    /// folder under <c>gamedata/</c> whose name is refused is not a copy.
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

    // ------------------------------------------------------------------ listing

    /// <summary>The copy called <paramref name="name"/>, or null when there is no such folder or the name is refused.</summary>
    public static GameDataCopyInfo? Find(string savesDir, string name)
    {
        if (NameRefusal(name) != null) return null;
        try
        {
            string dir = new SaveFolder(savesDir).GameDataCopyDir(name);
            return Directory.Exists(dir) ? new GameDataCopyInfo(name, dir) : null;
        }
        catch { return null; }
    }

    /// <summary>The copies in the saves folder, by name: every folder under <c>gamedata/</c> whose name is not refused.</summary>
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
            string path = Path.Combine(new SaveFolder(saves).GameDataCopyDir(name), Files.First(f => string.Equals(f, fileName, StringComparison.OrdinalIgnoreCase)));
            return File.Exists(path) ? path : null;
        }
        catch { return null; }
    }
}
