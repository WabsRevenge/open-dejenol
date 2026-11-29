using System.Reflection;
using System.Text.RegularExpressions;
using Mordor.Core;

public static partial class SelfCheckProbe
{
    /// <summary>
    /// SaveFolder (the 0.2.0 saves redesign, steps 2 and 6): one object owns every path in the saves
    /// folder. First the paths it gives, which are the 0.2 layout's (docs/design/SAVES-0.2.md 3): the
    /// world in characters/, world/ and mods/, this machine's files in config/, logs/ and recovery/, the
    /// lock and the marker at the top; and the 0.1 layout's names, kept apart in SaveFolder.V01 for
    /// reading a 0.1 folder. Then the port's own source, src/, read for any code outside SaveFolder.cs
    /// that builds a saves-folder path by hand: a character's file name from
    /// <see cref="Character.SafeFileName"/>, a file's name written out, a Path.Combine on the saves
    /// folder. So the layout is in one place, and nothing goes on building another beside it. Pure:
    /// only paths are named, nothing is read or written but the source.
    /// </summary>
    private static void SaveFolderChecks(string dir)
    {
        Console.WriteLine("\nthe saves folder's paths, all from one place (SaveFolder)");
        string s = Path.Combine(Path.GetTempPath(), "mordor-savefolder-paths", "saves");
        var f = new SaveFolder(s);
        string Rel(string p) => Path.GetRelativePath(s, p).Replace('\\', '/');
        string At(params string[] parts) => Path.Combine(new[] { s }.Concat(parts).ToArray());

        // ---- the 0.2 layout
        Check("SaveFolder: the folder is kept as given", f.Dir == s, true);
        Check("SaveFolder: a character is its log, characters/<id>.jsonl", $"{Rel(f.CharacterFile("k7m2q9x4h1za"))} {SaveFolder.CharacterFileName("k7m2q9x4h1za")}",
              "characters/k7m2q9x4h1za.jsonl k7m2q9x4h1za.jsonl");
        Check("SaveFolder.V01: a 0.1 character was <name>.json under the one rule", SaveFolder.V01.CharacterFileName("A<b>:c"), Character.SafeFileName("A<b>:c") + ".json");
        Check("SaveFolder: the world's files in world/",
              string.Join(" ", new[] { f.RosterFile, f.PartiesFile, f.WorldStateFile, f.LibraryFile, f.RecordsFile, f.StoreFile, f.ConfinementFile,
                                       f.GuildmastersFile, f.GuildLogFile, f.GuildLogBackupFile }.Select(Rel)),
              "world/roster.bin world/parties.bin world/world.bin world/library.bin world/records.bin world/store.bin world/confinement.bin "
              + "world/guildmasters.bin world/guildlog.bin world/guildlog-before-clean.bin");
        Check("SaveFolder: a level's own files, automap and dungeon", $"{Rel(f.AutomapLevelFile(3))} {Rel(f.DungeonLevelFile(12))} {SaveFolder.LevelOfFile("07.BIN")} "
              + $"{SaveFolder.LevelOfFile("7.bin")?.ToString() ?? "none"} {SaveFolder.LevelOfFile("x.bin")?.ToString() ?? "none"}",
              "world/automap/03.bin world/dungeon/12.bin 7 none none");
        Check("SaveFolder: the marker and the lock at the top", $"{Rel(f.FormatFile)} {Rel(f.LockFile)}", "saves-format.json world.lock");
        Check("SaveFolder: this machine's files in config/ and logs/", $"{Rel(f.SettingsFile)} {Rel(f.JournalFile)} {Rel(f.ModsLogFile)} {Rel(f.CrashLogFile)}",
              "config/settings.ini logs/saves-journal.log logs/mods.log logs/crash.log");
        Check("SaveFolder: damaged in recovery/ (no last-good: the logs retire it), the backups and the exports their own",
              $"{Rel(f.DamagedDir)} {Rel(f.BackupDir)} {Rel(f.GuildLogTextFile)}",
              "recovery/damaged backups exports/GUILDLOG.TXT");
        Check("SaveFolder: a character log's torn last line kept in recovery/damaged, stamped, and a second in the same second",
              $"{Rel(f.DamagedTailOf("k7m2q9x4h1za", new DateTime(2026, 11, 28, 9, 5, 7)))} {Path.GetFileName(f.DamagedTailOf("k7m2q9x4h1za", new DateTime(2026, 11, 28, 9, 5, 7), 2))}",
              "recovery/damaged/k7m2q9x4h1za-20261128-090507.tail k7m2q9x4h1za-20261128-090507-2.tail");
        Check("SaveFolder: a world file set aside in recovery/damaged, stamped",
              $"{Rel(f.DamagedWorldCopyOf(f.LibraryFile, new DateTime(2026, 11, 28, 12, 3, 55)))} {Rel(f.DamagedWorldCopyOf(f.AutomapLevelFile(3), new DateTime(2026, 11, 28, 12, 3, 55)))}",
              "recovery/damaged/world-library-20261128-120355.bin recovery/damaged/world-automap-03-20261128-120355.bin");
        Check("SaveFolder: the import's backup", Rel(f.BeforeImportDir(new DateTime(2026, 11, 28, 12, 3, 55))), "backups/before-import-20261128-120355");
        Check("SaveFolder: a mod's DataDirectory is mods/<id>, the folder above config/settings.ini",
              $"{Rel(f.ModDataDirectory("Kaizen"))} {SaveFolder.OfSettingsFile(f.SettingsFile).ModDataDirectory("Kaizen") == Path.Combine(Path.GetFullPath(s), "mods", "Kaizen")}",
              "mods/Kaizen True");
        Check("SaveFolder: ...a settings.ini anywhere else stands in its own folder",
              SaveFolder.OfSettingsFile(At("loose", "settings.ini")).Dir == Path.GetFullPath(At("loose")), true);
        Check("SaveFolder: CHARSTAT.TXT beside the folder, not in it",
              f.Beside(SaveFolder.CharStatName) == Path.Combine(Path.GetDirectoryName(Path.GetFullPath(s))!, "CHARSTAT.TXT"), true);
        Check("SaveFolder: a world file's path relative to the folder, and back", $"{Rel(f.Relative("world/automap/01.bin"))} {f.Relative("world/automap/01.bin") == f.AutomapLevelFile(1)}",
              "world/automap/01.bin True");
        Check("SaveFolder: the world is the marker and what is under characters/, world/, mods/ and gamedata/ (the iCloud mod syncs it, step 9)",
              string.Join(" ", new[] { "saves-format.json", "characters/k7m2q9x4h1za.jsonl", "World/automap/01.bin", "mods/Kaizen/kaizen.json", "gamedata/x/set.json",
                                       "config/settings.ini", "logs/mods.log", "0.1-files/Hob.json", "Hob.json", "world/", "world", "" }.Select(SaveFolder.InWorld)),
              "True True True True True False False False False False False False");
        {
            var tree = new SaveFolder(Path.Combine(Path.GetTempPath(), "mordor-savefolder-tree-" + Guid.NewGuid().ToString("N")[..8]));
            try
            {
                Directory.CreateDirectory(tree.AutomapDir);
                File.WriteAllText(tree.AutomapLevelFile(2), "x");
                Directory.CreateDirectory(tree.ConfigDir);
                File.WriteAllText(tree.SettingsFile, "x");
                File.WriteAllText(tree.FormatFile, "{}");
                Check("SaveFolder: the world's files on disk, by path; this machine's left out", string.Join(",", tree.WorldTree()), "saves-format.json,world/automap/02.bin");
            }
            finally { try { Directory.Delete(tree.Dir, true); } catch { } }
        }
        Check("SaveFolder: the names kept by the classes are its own",
              string.Join(" ", new[] { SaveJournal.FileName, SaveFormat.FileName, PortSettings.FileName, GuildLog.FileName, GuildLog.BackupName, GuildLog.TextName,
                                       SaveRecovery.DamagedDir, PortFiles.CrashLogName, CharStatFile.FileName }),
              "saves-journal.log saves-format.json settings.ini guildlog.bin guildlog-before-clean.bin GUILDLOG.TXT damaged crash.log CHARSTAT.TXT");
        Check("SaveFolder: the wrappers kept for the checks answer its paths",
              $"{Librarian.Store.PathFor(s) == f.LibraryFile} {SaveFormat.PathFor(s) == f.FormatFile} "
              + $"{GuildLog.PathFor(s) == f.GuildLogFile}",
              "True True True");

        // ---- the 0.1 layout, kept to read a 0.1 folder and to tell one
        Check("SaveFolder.V01: a remembered party is party-<leader>.json, told by its name", $"{SaveFolder.V01.PartyFileName("Bo|b")} "
              + $"{SaveFolder.V01.IsPartyFileName("PARTY-x.JSON")} {SaveFolder.V01.IsPartyFileName("party-x.txt")} {SaveFolder.V01.IsPartyFileName("Bob.json")}",
              "party-Bob.json True False False");
        Check("SaveFolder.V01: a level's file, and the kept single file", $"{SaveFolder.V01.DungeonLevelName(3)} {SaveFolder.V01.LevelOfFile("Dungeon-07.json")} "
              + $"{SaveFolder.V01.LevelOfFile("dungeon-x.json")?.ToString() ?? "none"} {SaveFolder.V01.DungeonKeptName(1)} {SaveFolder.V01.DungeonKeptName(2)}",
              "dungeon-03.json 7 none dungeon.json.old dungeon.json.old2");
        Check("SaveFolder.V01: the world's own .json files are no characters",
              string.Join(" ", new[] { "roster.json", "AUTOMAP.json", "saves-format.json", "guildmasters.json", "Hob.json", "dungeon-01.json" }.Select(SaveFolder.V01.IsWorldFileName)),
              "True True True True False False");

        // ---- nobody else builds a saves-folder path
        // what counts as building one: a character's file name made from SafeFileName, any of
        // SaveFolder's file names (or V01's) written out as a string, a name ending in .json put
        // together in an interpolated string, and a Path.Combine or a listing on the saves folder
        // itself. The bare folder names (world, mods, logs and the rest) are ordinary words other code
        // uses for other things ("dungeon" is a test mode, "mods" the folder beside the game); a path
        // made of one on the saves folder is the Path.Combine the fourth pattern catches.
        var names = typeof(SaveFolder).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Concat(typeof(SaveFolder.V01).GetFields(BindingFlags.Public | BindingFlags.Static))
            .Where(x => x.IsLiteral && x.FieldType == typeof(string)).Select(x => (string)x.GetRawConstantValue()!)
            .Where(n => n.Contains('.') || n.Contains('-'))
            .Concat(new[] { "dungeon-", "before-import-" }).Distinct().ToList();
        Check("SaveFolder: its names are known to this check",
              names.Count >= 30 && names.Contains("roster.bin") && names.Contains("roster.json") && names.Contains(".json") && names.Contains("party-") && names.Contains("world.lock"), true);
        var literal = new Regex("\"(" + string.Join("|", names.Select(Regex.Escape)) + ")\"");
        var byHand = new[]
        {
            new Regex(@"(?<![\w.])(Character\.)?SafeFileName\("),
            literal,
            new Regex(@"\}\.json"""),
            new Regex(@"Path\.Combine\(\s*(SavesDir|savesDir|saveDir|saves|_saves|SavesDirectory)\s*,"),
            new Regex(@"Directory\.(GetFiles|EnumerateFiles|GetFileSystemEntries|EnumerateFileSystemEntries|GetDirectories)\(\s*(SavesDir|savesDir|saveDir|saves|_saves|SavesDirectory)\b"),
        };
        // the way it used to be done is caught (so the check would see it come back)
        Check("SaveFolder: the check sees a character path built by hand",
              byHand.Any(r => r.IsMatch("ch.Save(System.IO.Path.Combine(SavesDir, Character.SafeFileName(name) + \".json\"));")), true);
        Check("SaveFolder: ...a world file named by hand", byHand.Any(r => r.IsMatch("private static string PathFor(string d) => Path.Combine(d, \"automap.json\");"))
              && byHand.Any(r => r.IsMatch("string p = Path.Combine(dir, \"world\", \"library.bin\");")), true);
        Check("SaveFolder: ...a folder of the layout made on the saves folder by hand", byHand.Any(r => r.IsMatch("Directory.CreateDirectory(Path.Combine(savesDir, \"logs\"));")), true);
        Check("SaveFolder: ...a damaged copy's name put together", byHand.Any(r => r.IsMatch("$\"{Path.GetFileNameWithoutExtension(file)}-{DateTime.Now:yyyyMMdd-HHmmss}.json\"")), true);
        Check("SaveFolder: ...and a saves folder listed by hand", byHand.Any(r => r.IsMatch("foreach (string f in Directory.GetFiles(savesDir, \"dungeon-*.json\"))")), true);

        // lines that may, each with why
        var allowed = new (string File, string Text, string Why)[]
        {
            ("Character.cs", "public static string SafeFileName(string s)", "the one rule for file names itself, which SaveFolder applies"),
            ("GameFiles.cs", "Path.Combine(UserFolders.Roaming, \"settings.ini\")", "the launch settings in the per-user folder, not the saves folder's settings.ini"),
            ("OriginalSaves.cs", "s.Guard(\"MDATA9.MDR\"", "the original's DATA folder, read by the original's own names (the import)"),
            ("CharacterLog.cs", "public const string Extension = \".jsonl\";", "the log's own extension (docs/CHARACTER_LOG.md), which SaveFolder takes for a character's file"),
        };
        string src = PortTree.At("src");
        var files = Directory.GetFiles(src, "*.cs", SearchOption.AllDirectories)
            .Where(p => !p.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar)
                     && !p.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar))
            .ToList();
        Check("SaveFolder: the port's source is there to read", files.Count > 150 && files.Any(p => p.EndsWith(Path.DirectorySeparatorChar + "SaveFolder.cs")), true);
        var used = new HashSet<int>();
        var found = new List<string>();
        foreach (string p in files.Where(p => Path.GetFileName(p) != "SaveFolder.cs"))
        {
            string name = Path.GetFileName(p);
            string[] lines = File.ReadAllLines(p);
            for (int i = 0; i < lines.Length; i++)
            {
                string code = lines[i].Trim();
                if (code.StartsWith("//")) continue;   // comments and the docs, /// included
                int comment = code.IndexOf(" // ", StringComparison.Ordinal);
                if (comment >= 0) code = code[..comment];
                if (!byHand.Any(r => r.IsMatch(code))) continue;
                int a = Array.FindIndex(allowed, x => x.File == name && code.Contains(x.Text));
                if (a >= 0) { used.Add(a); continue; }
                found.Add($"{Path.GetRelativePath(src, p)}:{i + 1}");
            }
        }
        Check("SaveFolder: no code outside SaveFolder.cs builds a saves-folder path by hand (or one of "
              + allowed.Length + " named lines)", string.Join(", ", found), "");
        Check("SaveFolder: every named line is still there (none left over)",
              string.Join(", ", allowed.Where((_, i) => !used.Contains(i)).Select(x => x.File + ": " + x.Text)), "");
    }
}
