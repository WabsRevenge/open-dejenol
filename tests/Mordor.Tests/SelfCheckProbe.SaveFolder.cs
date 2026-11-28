using System.Reflection;
using System.Text.RegularExpressions;
using Mordor.Core;

public static partial class SelfCheckProbe
{
    /// <summary>
    /// SaveFolder (the 0.2.0 saves redesign, step 2): one object owns every path in the saves
    /// folder. First the paths it gives, which are the 0.1 layout's exactly - the files the port has
    /// always written, under the names it has always used. Then the port's own source, src/, read for
    /// any code outside SaveFolder.cs that builds a saves-folder path by hand: a character's file name
    /// from <see cref="Character.SafeFileName"/>, a world file's name written out, a Path.Combine on the
    /// saves folder. So the layout can change in one place (step 6), and nothing goes on building the
    /// old one beside it. Pure: only paths are named, nothing is read or written but the source.
    /// </summary>
    private static void SaveFolderChecks(string dir)
    {
        Console.WriteLine("\nthe saves folder's paths, all from one place (SaveFolder)");
        string s = Path.Combine(Path.GetTempPath(), "mordor-savefolder-paths", "saves");
        var f = new SaveFolder(s);
        string At(string name) => Path.Combine(s, name);

        // ---- the 0.1 layout, as it has always been
        Check("SaveFolder: the folder is kept as given", f.Dir == s, true);
        Check("SaveFolder: a character is <name>.json under the one rule", Path.GetRelativePath(s, f.CharacterFile("Who?")), "Who.json");
        Check("SaveFolder: ...the name as SafeFileName has it", SaveFolder.CharacterFileName("A<b>:c"), Character.SafeFileName("A<b>:c") + ".json");
        Check("SaveFolder: a remembered party is party-<leader>.json", Path.GetRelativePath(s, f.PartyFile("Bo|b")), "party-Bob.json");
        Check("SaveFolder: ...told by its name, case ignored", $"{SaveFolder.IsPartyFileName("PARTY-x.JSON")} {SaveFolder.IsPartyFileName("party-x.txt")} {SaveFolder.IsPartyFileName("Bob.json")}", "True False False");
        Check("SaveFolder: the world's files at the top of the folder",
              string.Join(" ", new[] { f.RosterFile, f.AutomapFile, f.DungeonFile, f.LibraryFile, f.RecordsFile, f.StoreFile, f.ConfinementFile,
                                       f.GuildmastersFile, f.GuildLogFile, f.GuildLogBackupFile, f.GuildLogTextFile, f.FormatFile }.Select(p => Path.GetRelativePath(s, p))),
              "roster.json automap.json dungeon.json library.json records.json store.json confinement.json guildmasters.json MDATA9.MDR MDATA9B.MDR GUILDLOG.TXT saves-format.json");
        Check("SaveFolder: a level's own file", $"{Path.GetFileName(f.DungeonLevelFile(3))} {Path.GetFileName(f.DungeonLevelFile(12))} {SaveFolder.LevelOfFile("Dungeon-07.json")} {SaveFolder.LevelOfFile("dungeon-x.json")?.ToString() ?? "none"}",
              "dungeon-03.json dungeon-12.json 7 none");
        Check("SaveFolder: the old single dungeon.json kept as .old, then .old2", $"{Path.GetFileName(f.DungeonKept(1))} {Path.GetFileName(f.DungeonKept(2))} {Path.GetFileName(f.DungeonKept(3))}",
              "dungeon.json.old dungeon.json.old2 dungeon.json.old3");
        Check("SaveFolder: this machine's files at the top too", $"{Path.GetFileName(f.SettingsFile)} {Path.GetFileName(f.JournalFile)} {Path.GetFileName(f.ModsLogFile)}",
              "settings.ini saves-journal.log mods.log");
        Check("SaveFolder: last-good, damaged and BACKUP inside it", $"{Path.GetRelativePath(s, f.LastGoodDir)} {Path.GetRelativePath(s, f.DamagedDir)} {Path.GetRelativePath(s, f.BackupDir)}",
              "last-good damaged BACKUP");
        Check("SaveFolder: a last good copy and a damaged one beside the character's file",
              $"{Path.GetRelativePath(s, SaveFolder.LastGoodCopyOf(At("Hob.json")))} {Path.GetRelativePath(s, SaveFolder.DamagedCopyOf(At("Hob.json"), new DateTime(2026, 11, 28, 9, 5, 7)))}",
              Path.Combine("last-good", "Hob.json") + " " + Path.Combine("damaged", "Hob-20261128-090507.json"));
        Check("SaveFolder: the import's backup", Path.GetRelativePath(s, f.BeforeImportDir(new DateTime(2026, 11, 28, 12, 3, 55))), Path.Combine("BACKUP", "before-import-20261128-120355"));
        Check("SaveFolder: a mod's DataDirectory is the folder settings.ini is in", $"{SaveFolder.OfSettingsFile(f.SettingsFile).ModDataDirectory("Kaizen") == Path.GetFullPath(s)} {f.ModDataDirectory("Kaizen") == s}", "True True");
        Check("SaveFolder: crash.log and CHARSTAT.TXT beside the folder, not in it",
              $"{f.Beside(SaveFolder.CrashLogName) == Path.Combine(Path.GetDirectoryName(Path.GetFullPath(s))!, "crash.log")} {f.Beside(SaveFolder.CharStatName) == Path.Combine(Path.GetDirectoryName(Path.GetFullPath(s))!, "CHARSTAT.TXT")}",
              "True True");
        Check("SaveFolder: the world's own .json files are no characters",
              string.Join(" ", new[] { "roster.json", "AUTOMAP.json", "saves-format.json", "guildmasters.json", "Hob.json", "dungeon-01.json" }.Select(SaveFolder.IsWorldFileName)),
              "True True True True False False");
        Check("SaveFolder: a sync carries every .json and the guild log, nothing hidden",
              string.Join(" ", new[] { "Hob.json", "mdata9.mdr", "settings.ini", ".DS_Store", ".x.json", "MDATA9B.MDR", "" }.Select(SaveFolder.CarriesWorld)),
              "True True False False False False False");
        Check("SaveFolder: the old names kept by the classes are its own",
              string.Join(" ", new[] { SaveJournal.FileName, SaveFormat.FileName, PortSettings.FileName, GuildLog.FileName, GuildLog.BackupName, GuildLog.TextName,
                                       SaveRecovery.GoodDir, SaveRecovery.DamagedDir, PortFiles.CrashLogName, CharStatFile.FileName }),
              "saves-journal.log saves-format.json settings.ini MDATA9.MDR MDATA9B.MDR GUILDLOG.TXT last-good damaged crash.log CHARSTAT.TXT");
        Check("SaveFolder: the wrappers kept for the checks answer its paths",
              $"{DungeonState.LevelPath(s, 4) == f.DungeonLevelFile(4)} {Librarian.Store.PathFor(s) == f.LibraryFile} {SaveFormat.PathFor(s) == f.FormatFile} "
              + $"{GuildLog.PathFor(s) == f.GuildLogFile} {SaveRecovery.GoodPathFor(At("Hob.json")) == SaveFolder.LastGoodCopyOf(At("Hob.json"))}",
              "True True True True True");

        // ---- nobody else builds a saves-folder path
        // what counts as building one: a character's file name made from SafeFileName, any of
        // SaveFolder's names written out as a string, a name ending in .json put together in an
        // interpolated string, and a Path.Combine or a listing on the saves folder itself
        var names = typeof(SaveFolder).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(x => x.IsLiteral && x.FieldType == typeof(string)).Select(x => (string)x.GetRawConstantValue()!)
            .Concat(new[] { "dungeon-", "before-import-" }).Distinct().ToList();
        Check("SaveFolder: its names are known to this check", names.Count >= 25 && names.Contains("roster.json") && names.Contains(".json") && names.Contains("party-"), true);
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
        Check("SaveFolder: ...a world file named by hand", byHand.Any(r => r.IsMatch("private static string PathFor(string d) => Path.Combine(d, \"automap.json\");")), true);
        Check("SaveFolder: ...a damaged copy's name put together", byHand.Any(r => r.IsMatch("$\"{Path.GetFileNameWithoutExtension(file)}-{DateTime.Now:yyyyMMdd-HHmmss}.json\"")), true);
        Check("SaveFolder: ...and a saves folder listed by hand", byHand.Any(r => r.IsMatch("foreach (string f in Directory.GetFiles(savesDir, \"dungeon-*.json\"))")), true);

        // lines that may, each with why
        var allowed = new (string File, string Text, string Why)[]
        {
            ("Character.cs", "public static string SafeFileName(string s)", "the one rule for file names itself, which SaveFolder applies"),
            ("GameFiles.cs", "Path.Combine(UserFolders.Roaming, \"settings.ini\")", "the launch settings in the per-user folder, not the saves folder's settings.ini"),
            ("OriginalSaves.cs", "s.Guard(\"MDATA9.MDR\"", "the original's DATA folder, read by the original's own names (the import)"),
            ("CloudSync.cs", "public string StatePath => Path.Combine(SavesDir, StateFileName)", "the iCloud mod's own record in its DataDirectory, as every mod names its own files"),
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
