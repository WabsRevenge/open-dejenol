namespace Mordor.Core;

/// <summary>
/// What is left of the Options window's Backup and Restore (<c>fn0662</c>, MAINMOD.BAS:954-1046), which
/// the port no longer has: backups and restore are the game editor's Backups page (the owner's call,
/// 2026-11-30; docs/FIDELITY.md). Two tests the import still uses: whether a file is a saved character,
/// and whether two paths are one directory.
/// </summary>
public static class Backups
{
    /// <summary>
    /// A saved character, the port's share of MDATA4: a log (<c>.jsonl</c>) in <c>characters/</c> that replays
    /// to a character with a name. This is a test of the file, not of the record: a character whose race or
    /// guild is in no MDATA1 table (which <see cref="Character.Load"/> refuses) is still a character file.
    /// </summary>
    public static bool IsCharacterFile(string path)
    {
        string name = Path.GetFileName(path);
        if (!name.EndsWith(SaveFolder.CharacterExtension, StringComparison.OrdinalIgnoreCase)) return false;
        if (!string.Equals(Path.GetFileName(Path.GetDirectoryName(path) ?? ""), SaveFolder.CharactersName, StringComparison.OrdinalIgnoreCase)) return false;
        // read only: these logs are not the game's open ones (Storage.CharacterFiles)
        try { return !string.IsNullOrWhiteSpace(Character.ReadRaw(path).Name); }
        catch { return false; }
    }

    /// <summary>The same directory with and without a trailing separator, case ignored as DOS does.</summary>
    public static bool SameDir(string a, string b) =>
        string.Equals(Path.GetFullPath(a).TrimEnd('\\', '/'), Path.GetFullPath(b).TrimEnd('\\', '/'),
                      StringComparison.OrdinalIgnoreCase);
}
