namespace Mordor.Core;

/// <summary>
/// The Options window's Backup and Restore, <c>fn0662</c> (MAINMOD.BAS:954-1046), without its
/// boxes - the window asks the questions and this does the copying.
///
/// The original copies ten fixed files between <c>BasePath\DATA\</c> and the chosen directory:
/// MDATA4, 6, 7, 8, 9, 10, 12, 13, 14 and 15 (MAINMOD.BAS:996-1005) - the game's own tables,
/// MDATA1, 2, 3, 5 and 11, which ship with it and the port reads from the game directory, are left
/// out, and so is MDATA9B, the guild log's spare copy. The port keeps the files the game changes in
/// its saves folder (<see cref="Saves.DirFor"/>): the world, as <see cref="SaveFolder.WorldFilesToCopy"/>
/// lists it - the marker, <c>characters/</c>, <c>world/</c> and <c>mods/</c>, each file at its path -
/// and not this machine's files (<c>config/</c>, which stands in for MORDOR.INI and is not in the
/// original's list either, the logs, the lock), nor the guild log's spare copy or a file's <c>.prev</c>.
/// A backup is that tree, in the chosen directory (docs/design/SAVES-0.2.md 8: Options' Backup and
/// Restore keep the original's behaviour on the world).
///
/// "Backup files found" is <c>fn034F(dir + MDATA4.MDR)</c>, the characters file
/// (FRMDIREC.BAS:63 and MAINMOD.BAS:990, 1008). The port's characters are separate files, so a
/// directory counts as holding a backup when its <c>characters/</c> holds at least one character the
/// menu would list. A 0.1 saves folder, or a 0.1 backup (its characters at the top), holds none, and
/// is not offered for a restore: 0.2 cannot play 0.1 files.
///
/// The characters, being one file in the original, are copied whole: the roster at the far end
/// becomes exactly the roster copied. So a backup removes a character file from the backup
/// directory that the saves directory no longer has, and a restore removes a character file from
/// the saves directory that the backup does not have. The parties are one file here as MDATA12 is
/// (<c>world/parties.bin</c>), copied whole like every other. Nothing else is removed, and only after
/// every copy has gone through, so a failed copy never costs a file.
///
/// Every other file is copied if it is there and passed over if it is not (<c>Resume Next</c>
/// while l01F6 is set, MAINMOD.BAS:1040-1041): a shared table the backup predates is left as it is.
/// </summary>
public static class Backups
{
    /// <summary>The world's files in <paramref name="dir"/>, each relative to it with '/' between the parts; none when it will not list.</summary>
    public static List<string> GameFilesIn(string dir)
    {
        try { return new SaveFolder(dir).WorldFilesToCopy(); }
        catch { return new List<string>(); }
    }

    /// <summary>
    /// A saved character, the port's share of MDATA4: a log (<c>.jsonl</c>) in <c>characters/</c> that replays
    /// to a character with a name. This is a test of the file, not of the record: a character whose race or
    /// guild is in no MDATA1 table (which <see cref="Character.Load"/> refuses) is still a character
    /// file, so it is copied and matched like any other - the original copies MDATA4 whole
    /// (MAINMOD.BAS:996).
    /// </summary>
    public static bool IsCharacterFile(string path) => IsCharacterFile(path, readable: false);

    private static bool IsCharacterFile(string path, bool readable)
    {
        string name = Path.GetFileName(path);
        if (!name.EndsWith(SaveFolder.CharacterExtension, StringComparison.OrdinalIgnoreCase)) return false;
        if (!string.Equals(Path.GetFileName(Path.GetDirectoryName(path) ?? ""), SaveFolder.CharactersName, StringComparison.OrdinalIgnoreCase)) return false;
        // read only: a backup's logs are not the game's open ones (Storage.CharacterFiles)
        try { return !string.IsNullOrWhiteSpace((readable ? Storage.CharacterFiles.ReadChecked(path) : Character.ReadRaw(path)).Name); }
        catch { return false; }
    }

    /// <summary>The character files of <paramref name="dir"/>, full paths.</summary>
    public static List<string> CharacterFilesIn(string dir)
    {
        var f = new SaveFolder(dir);
        try { return f.CharacterCandidates().Where(IsCharacterFile).OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList(); }
        catch { return new List<string>(); }
    }

    /// <summary>sub34AE's test (FRMDIREC.BAS:61-69): is there a backup in this directory?</summary>
    public static bool Found(string dir)
    {
        // a backup counts when it holds a character the menu's list would show (Roster.Saved),
        // so this one asks for a readable record
        try { return Directory.Exists(dir) && new SaveFolder(dir).CharacterCandidates().Any(f => IsCharacterFile(f, readable: true)); }
        catch { return false; }
    }

    /// <summary>fn0679 summed over the set (MAINMOD.BAS:975-984): the bytes a backup needs.</summary>
    public static long Size(string savesDir)
    {
        var f = new SaveFolder(savesDir);
        return GameFilesIn(savesDir).Sum(r => { try { return new FileInfo(f.Relative(r)).Length; } catch { return 0L; } });
    }

    /// <summary>Free bytes on the drive holding <paramref name="dir"/>, or -1 when it cannot be read.</summary>
    public static long FreeSpace(string dir)
    {
        try { return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(dir))!).AvailableFreeSpace; }
        catch { return -1; }
    }

    /// <summary>The same directory with and without a trailing separator, case ignored as DOS does.</summary>
    public static bool SameDir(string a, string b) =>
        string.Equals(Path.GetFullPath(a).TrimEnd('\\', '/'), Path.GetFullPath(b).TrimEnd('\\', '/'),
                      StringComparison.OrdinalIgnoreCase);

    /// <summary>The backup: every game file of the saves directory into <paramref name="toDir"/>.</summary>
    public static void Backup(string savesDir, string toDir) => Copy(savesDir, toDir);

    /// <summary>The restore: the backup's game files over the saves directory's.</summary>
    public static void Restore(string fromDir, string savesDir)
    {
        Copy(fromDir, savesDir);
        // the characters' logs are the backup's now: none this run had open is written again
        Storage.CharacterFiles.ForgetAll();
    }

    /// <summary>
    /// Copy every game file across, each to its path, then - only if every copy went through - make the
    /// far end's characters the near end's exactly, by removing those it has that the near end does
    /// not. Nothing but a character file is ever removed.
    /// </summary>
    private static void Copy(string fromDir, string toDir)
    {
        var from = new SaveFolder(fromDir);
        var to = new SaveFolder(toDir);
        var sources = GameFilesIn(fromDir);
        var characters = new HashSet<string>(CharacterFilesIn(fromDir).Select(f => Path.GetFileName(f)), StringComparer.OrdinalIgnoreCase);
        bool allCopied = true;
        foreach (string f in sources)
        {
            // each file whole or not at all (SafeFile): a crash half way through a restore leaves
            // every save either as it was or as the backup has it, never cut short
            try { SafeFile.Copy(from.Relative(f), to.Relative(f)); }
            catch { allCopied = false; /* Resume Next */ }
        }
        if (!allCopied) return;
        // a source with no character at all - an unreadable folder, or an empty one - never clears
        // the far end's characters: there is nothing to make them match
        if (characters.Count == 0) return;
        foreach (string f in CharacterFilesIn(toDir))
        {
            if (characters.Contains(Path.GetFileName(f))) continue;
            try { File.Delete(f); } catch { }
        }
    }
}
