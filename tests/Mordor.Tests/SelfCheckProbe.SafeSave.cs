using Mordor.Core;

public static partial class SelfCheckProbe
{
    /// <summary>
    /// A short hash of every field written to a save: each saved type's public properties (what
    /// System.Text.Json writes, less [JsonIgnore]), their types, and every Mordor.Core type and enum
    /// reached through them; plus the guild log's binary entry.
    /// </summary>
    private static string SaveLayoutFingerprint()
    {
        var core = typeof(Character).Assembly;
        Type Nested(Type outer, string name) => outer.GetNestedType(name, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)!;
        var saved = new[]
        {
            typeof(Character), typeof(Confinement), typeof(DungeonState), typeof(Guildmasters), typeof(HallRecords),
            typeof(Librarian.Store), typeof(SharedMap), typeof(StoreStock), Nested(typeof(Party), "Roster"), typeof(GuildLog.Entry),
        };
        var seen = new HashSet<Type>();
        var lines = new List<string>();
        void Walk(Type t)
        {
            if (t.IsArray) { Walk(t.GetElementType()!); return; }
            if (t.IsGenericType) { foreach (var a in t.GetGenericArguments()) Walk(a); }
            if (t.Assembly != core || !seen.Add(t)) return;
            if (t.IsEnum)
            {
                lines.Add($"{t.FullName} = " + string.Join(",", Enum.GetValues(t).Cast<object>().Select(v => $"{v}:{Convert.ToInt64(v)}")));
                return;
            }
            foreach (var p in t.GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
            {
                if (p.GetMethod == null || p.GetIndexParameters().Length > 0) continue;
                var ignore = p.GetCustomAttributes(typeof(System.Text.Json.Serialization.JsonIgnoreAttribute), true)
                    .Cast<System.Text.Json.Serialization.JsonIgnoreAttribute>().FirstOrDefault();
                if (ignore is { Condition: System.Text.Json.Serialization.JsonIgnoreCondition.Always }) continue;
                lines.Add($"{t.FullName}.{p.Name}: {p.PropertyType}");
                Walk(p.PropertyType);
            }
        }
        foreach (var t in saved) Walk(t);
        lines.Sort(StringComparer.Ordinal);
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(string.Join("\n", lines)));
        return $"{lines.Count} fields, " + Convert.ToHexString(hash)[..16];
    }

    /// <summary>
    /// Saves written so a crash part way through keeps the old file (SafeFile), and the character logs
    /// in the real loading path (Roster.Saved, Character.Load and Save; Storage.CharacterFiles): a torn
    /// last line dropped and kept, a corrupted log and a held-back name never loaded or written and
    /// said, a file in use left out for the moment, names taken across case and normal form. Only
    /// scratch folders.
    /// </summary>
    private static void SafeSaveChecks(string dir)
    {
        Console.WriteLine("\nsafe saving and the character logs in play (SafeFile, CharacterFiles, SaveRecovery)");
        string scratch = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "mordor-safesave-" + Guid.NewGuid().ToString("N")[..8])).FullName;
        var log = new List<string>();
        var oldSafeLog = SafeFile.Log;
        var oldRecoveryLog = SaveRecovery.Log;
        SafeFile.Log = log.Add;
        SaveRecovery.Log = log.Add;
        SaveRecovery.TakeNotices();
        try
        {
            // ---- SafeFile ----
            string f = Path.Combine(scratch, "plain", "a.json");
            SafeFile.WriteAllText(f, "first");
            SafeFile.WriteAllText(f, "second");
            Check("SafeFile: the file holds the last text, its folder made", File.ReadAllText(f), "second");
            Check("SafeFile: no .tmp left behind", File.Exists(f + SafeFile.TempSuffix), false);
            Check("SafeFile: UTF-8 with no byte-order mark, as File.WriteAllText", File.ReadAllBytes(f)[0], (byte)'s');
            // something else holding the file for a moment: the swap waits and goes through
            using (var held = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                var release = Task.Run(async () => { await Task.Delay(60); held.Dispose(); });
                SafeFile.WriteAllText(f, "third");
                release.Wait();
            }
            Check("SafeFile: a file held for a moment is still written (retries)", File.ReadAllText(f), "third");
            // held for good: the save gives up, says so, and the old file and the .tmp are as they were
            using (new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                bool threw = false;
                try { SafeFile.WriteAllText(f, "fourth"); } catch { threw = true; }
                Check("SafeFile: a file held for good - the save throws", threw, true);
            }
            Check("SafeFile: ...the old file is untouched", File.ReadAllText(f), "third");
            Check("SafeFile: ...and crash.log is told", log.Any(l => l.Contains(f) && l.Contains("could not be saved")), true);
            {
                string w = Path.Combine(scratch, "world-tmp");
                SafeFile.WriteAllText(new SaveFolder(w).CharacterFile("0000000000ab") + SafeFile.TempSuffix, "unfinished");
                SafeFile.WriteAllText(new SaveFolder(w).CharacterFile("0000000000ab"), "{}");
                Check("backups leave an unfinished save's .tmp behind", string.Join(" ", new SaveFolder(w).WorldFilesToCopy()), "characters/0000000000ab.jsonl");
            }
            File.Delete(f + SafeFile.TempSuffix);

            // ---- a character is its log, characters/<id>.jsonl (Storage.CharacterFiles; docs/CHARACTER_LOG.md) ----
            Mordor.Core.Storage.CharacterFiles.ForgetAll();
            string saves = Directory.CreateDirectory(Path.Combine(scratch, "saves")).FullName;
            string C(string folder, string file) => new SaveFolder(folder).CharacterNamed(file);
            string LogOf(string folder, Character c) => new SaveFolder(folder).CharacterFile(c.Id!);
            Character Make(string name) => new() { Name = name, Guilds = { new GuildMembership { Guild = "Nomad", Level = 1 } } };
            Character Made(string folder, string name) { var c = Make(name); c.Id = Mordor.Core.Storage.WorldIds.New(folder); c.Save(folder, SaveCause.Created); return c; }
            var hob = Made(saves, "Hob");
            var ann = Made(saves, "Ann");
            SafeFile.WriteAllText(new SaveFolder(saves).StoreFile, "not a world file");   // a damaged world file
            Roster.Added(saves, "Hob", Array.Empty<string>());
            Check("both characters listed", string.Join(",", Roster.Saved(saves).Select(p => p.Ch.Name).OrderBy(n => n)), "Ann,Hob");
            Check("each is its log, named by its id, and no last good copy is kept any more",
                  $"{Path.GetFileName(LogOf(saves, hob)) == hob.Id + ".jsonl"} {File.Exists(LogOf(saves, hob))} {Directory.Exists(Path.Combine(new SaveFolder(saves).RecoveryDir, "last-good"))}",
                  "True True False");
            Check("a damaged world file is not taken for a character: nothing said", SaveRecovery.TakeNotices().Count, 0);

            // ---- a save cut short by a crash: its torn last line dropped, kept and said; the next save cuts it ----
            hob.GoldOnHand = 777;
            hob.Save(saves, SaveCause.Store);
            string hobLog = LogOf(saves, hob);
            long whole = new FileInfo(hobLog).Length;
            File.AppendAllText(hobLog, "{\"seq\":2,\"time\":\"1999-11-28T12:0");   // the next record, half written
            Mordor.Core.Storage.CharacterFiles.ForgetAll();   // the game started again
            log.Clear();
            var listedHob = Roster.Saved(saves).FirstOrDefault(p => p.Ch.Name == "Hob").Ch;
            Check("a torn Hob is still listed, as at the record before the torn one", listedHob?.GoldOnHandWhole, 777L);
            Check("...the torn bytes are kept in recovery/damaged/<id>-<stamp>.tail",
                  Directory.Exists(new SaveFolder(saves).DamagedDir) ? Directory.GetFiles(new SaveFolder(saves).DamagedDir, hob.Id + "-*.tail").Length : 0, 1);
            Check("...crash.log says so", log.Any(l => l.Contains(hob.Id!) && l.Contains("cut short")), true);
            Check("...no box: nothing is lost but the record being written", SaveRecovery.TakeNotices().Count, 0);
            Check("...the file is left as it is until the next save", new FileInfo(hobLog).Length > whole, true);
            listedHob!.GoldOnHand = 778;
            listedHob.Save(saves, SaveCause.Store);
            var hobLines = File.ReadAllText(hobLog).Split('\n');
            Check("...the next save cuts the torn line off and goes on at the next seq",
                  $"{hobLines.Length} {hobLines[^1] == ""} {hobLines[2].StartsWith("{\"seq\":2,")} {File.ReadAllText(hobLog).Contains("1999-")}",
                  "4 True True False");
            Check("...and it replays: Hob reads back with the new gold", ((Func<long>)(() =>
            {
                Mordor.Core.Storage.CharacterFiles.ForgetAll();
                return Character.Load(hobLog).GoldOnHandWhole;
            }))(), 778L);

            // ---- a corrupted log: not loaded, never written, the player told once ----
            ann = Character.Load(LogOf(saves, ann));   // as the game has her now: read again since the start
            ann.GoldOnHand = 5;
            ann.Save(saves, SaveCause.Store);
            string annLog = LogOf(saves, ann);
            var annLines = File.ReadAllText(annLog).Split('\n');
            string changed = annLines[1].Replace("\"GoldOnHand\":5", "\"GoldOnHand\":6");
            Check("(a value changed by hand in Ann's second record)", changed != annLines[1], true);
            annLines[1] = changed;
            File.WriteAllText(annLog, string.Join("\n", annLines));
            string annCorrupted = File.ReadAllText(annLog);
            Mordor.Core.Storage.CharacterFiles.ForgetAll();
            log.Clear();
            Roster.Saved(saves);
            Roster.Saved(saves);
            Check("a corrupted Ann: not listed", Roster.Saved(saves).Any(p => p.Ch.Name == "Ann"), false);
            Check("...not loaded", ((Func<string>)(() =>
            {
                try { Character.Load(annLog); return "loaded"; }
                catch (Mordor.Core.Storage.CharacterHeldBackException) { return "held back"; }
            }))(), "held back");
            var annAgain = Make("Ann");
            annAgain.Id = ann.Id;
            bool annRefused = false;
            try { annAgain.Save(saves, SaveCause.Store); } catch (Mordor.Core.Storage.CharacterHeldBackException) { annRefused = true; }
            Check("...and never written: a save of her is refused, the file as it was",
                  $"{annRefused} {File.ReadAllText(annLog) == annCorrupted}", "True True");
            Check("...crash.log told once, not at every list", log.Count(l => l.Contains(ann.Id!) && l.Contains("is corrupted")), 1);
            var notices = SaveRecovery.TakeNotices();
            Check("...and the player is told once, with where to look",
                  notices.Count == 1 && notices[0].Contains("\"Ann\"") && notices[0].Contains(ann.Id + ".jsonl") && notices[0].Contains("crash.log"), true);
            Check("...her name stays taken", Saves.NameTaken(saves, "ANN"), true);

            // ---- a file in use is not a damaged one (a sync client or a scanner holding it) ----
            string busy = Directory.CreateDirectory(Path.Combine(scratch, "busy")).FullName;
            Made(busy, "Cas");
            var deeMade = Made(busy, "Dee");
            Check("a busy folder's characters listed", string.Join(",", Roster.Saved(busy).Select(p => p.Ch.Name).OrderBy(n => n)), "Cas,Dee");
            string dee = LogOf(busy, deeMade);
            string deeText = File.ReadAllText(dee);
            Mordor.Core.Storage.CharacterFiles.ForgetAll();   // nothing open: the log must be read
            log.Clear();
            SaveRecovery.TakeNotices();
            List<string> listed;
            using (new FileStream(dee, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                listed = Roster.Saved(busy).Select(p => p.Ch.Name).ToList();
                Roster.Saved(busy);
            }
            Check("a character file held by something else: the others still listed", string.Join(",", listed), "Cas");
            Check("...no box for the player", SaveRecovery.TakeNotices().Count, 0);
            Check("...not taken for damaged: nothing in damaged/, nothing said corrupted",
                  Directory.Exists(new SaveFolder(busy).DamagedDir) || log.Any(l => l.Contains("corrupted")), false);
            Check("...one line in crash.log, not one at every list",
                  log.Count(l => l.Contains(deeMade.Id!) && l.Contains("in use by something else") && l.Contains("not taken for damaged")), 1);
            Check("...and the file is as it was, listed again once it is free",
                  File.ReadAllText(dee) == deeText && Roster.Saved(busy).Any(p => p.Ch.Name == "Dee"), true);
            Check("a file held for a moment is read (the read's retries)", ((Func<string>)(() =>
            {
                Mordor.Core.Storage.CharacterFiles.ForgetAll();
                var held = new FileStream(dee, FileMode.Open, FileAccess.Read, FileShare.None);
                var release = Task.Run(async () => { await Task.Delay(25); held.Dispose(); });
                string name = Character.Load(dee).Name;
                release.Wait();
                return name;
            }))(), "Dee");
            Check("SafeFile.IsBusy: a sharing violation is; a missing file, bad JSON and bad data are not",
                  $"{SafeFile.IsBusy(new IOException("held", unchecked((int)0x80070020)))} {SafeFile.IsBusy(new FileNotFoundException())} "
                  + $"{SafeFile.IsBusy(new System.Text.Json.JsonException())} {SafeFile.IsBusy(new InvalidDataException())}",
                  "True False False False");
            // a mod's own file, in its own folder (mods/<id>): never a character, whole, garbled or held
            string modFile = Path.Combine(new SaveFolder(busy).ModDataDirectory("testmod"), "tally.json");
            Directory.CreateDirectory(Path.GetDirectoryName(modFile)!);
            File.WriteAllText(modFile, "{ \"Characters\": { \"Cas\": ");
            log.Clear();
            Roster.Saved(busy);
            using (new FileStream(modFile, FileMode.Open, FileAccess.Read, FileShare.None)) Roster.Saved(busy);
            Check("a mod's file garbled or held: not a character, nothing said or shown",
                  $"{SaveRecovery.MayBeCharacter(modFile)} {SaveRecovery.TakeNotices().Count} {log.Count(l => l.Contains("tally.json"))}", "False 0 0");
            Check("...a log in characters/ may be one, and a .json there is none",
                  $"{SaveRecovery.MayBeCharacter(C(busy, "000000000abc.jsonl"))} {SaveRecovery.MayBeCharacter(C(busy, "Cas.json"))}", "True False");
            // and damage is still damage: a log whose first line is cut short is corrupted, and reported
            string eve = new SaveFolder(busy).CharacterFile(CharacterId.FromBits(0xE7E));
            File.WriteAllText(eve, "{\"Format\":2,\"Id\":\"");
            log.Clear();
            Roster.Saved(busy);
            notices = SaveRecovery.TakeNotices();
            Check("a log cut short in its first line is corrupted: reported, and the player told",
                  notices.Count == 1 && notices[0].Contains(Path.GetFileName(eve)) && log.Any(l => l.Contains(Path.GetFileName(eve)) && l.Contains("is corrupted")), true);

            // ---- names: the same name ignoring case or normal form, and names the rules refuse (SAVES-0.2.md 6, 7.4, 7.6) ----
            if (OperatingSystem.IsWindows())
                Check("the file-name rule (0.1's) is exactly Windows' own forbidden set",
                      Character.NotInFileNames.SetEquals(Path.GetInvalidFileNameChars()), true);
            Check("\"Who?\" is Who.json in a 0.1 folder on every system", SaveFolder.V01.CharacterFileName("Who?"), "Who.json");
            Check("\"A:B*C\" is ABC.json in a 0.1 folder on every system", SaveFolder.V01.CharacterFileName("A:B*C"), "ABC.json");
            string names = Directory.CreateDirectory(Path.Combine(scratch, "names")).FullName;
            Made(names, "Éowyn");                                  // stored NFC
            var bob = Made(names, "Bob");
            Made(names, "bob");                                         // a hand copy: the game never makes it beside Bob
            Made(names, "Ze​d");                                   // a zero-width space pasted in by hand
            log.Clear();
            SaveRecovery.TakeNotices();
            var namesListed = Roster.Saved(names).Select(p => p.Ch.Name).OrderBy(n => n, StringComparer.Ordinal).ToList();
            Check("Bob and bob are both held back, and Ze​d: only Éowyn listed", string.Join(",", namesListed), "Éowyn");
            notices = SaveRecovery.TakeNotices();
            Check("...said in crash.log, no box at the menu (the start refuses them, owner 2026-11-29)",
                  $"{notices.Count} {log.Count(l => l.Contains("until it is renamed in the Save Tool"))}", "0 3");
            var refused = Mordor.Core.Storage.CharacterFiles.StartProblems(names);
            Check("...the start's box names the three as name clashes, and says to open the Save Tool",
                  Mordor.Core.Storage.CharacterFiles.StartProblemsText(refused),
                  "These characters need to be fixed before OpenDejenol can start: Bob (Name clash), bob (Name clash), Ze<U+200B>d (Name clash).\n\n"
                  + "Open the OpenDejenol Save Tool to fix them, then start OpenDejenol again. OpenDejenol will close now.");
            Roster.Saved(names);
            Check("...and crash.log not told again at the next list", log.Count(l => l.Contains("until it is renamed in the Save Tool")), 3);
            string bobLog = LogOf(names, bob);
            string bobText = File.ReadAllText(bobLog);
            bool bobRefused = false;
            bob.GoldOnHand = 1;
            try { bob.Save(names, SaveCause.Store); } catch (Mordor.Core.Storage.CharacterHeldBackException) { bobRefused = true; }
            Check("...a held-back character is not written", $"{bobRefused} {File.ReadAllText(bobLog) == bobText}", "True True");
            Check("...nor loaded", ((Func<bool>)(() => { try { Character.Load(bobLog); return true; } catch (Mordor.Core.Storage.CharacterHeldBackException) { return false; } }))(), false);
            Check("names are taken whatever the case of their letters, held-back ones too",
                  $"{Saves.NameTaken(names, "BOB")} {Saves.NameTaken(names, "zE​D")}", "True True");
            Check("...whatever their normal form (É as E and a combining accent), and with spaces round them",
                  $"{Saves.NameTaken(names, "ÉOWYN")} {Saves.NameTaken(names, "  éowyn ")}", "True True");
            Check("...and a free one is free", Saves.NameTaken(names, "Zed"), false);

            // ---- the save layout's version (SaveFormat) ----
            string fmt = Directory.CreateDirectory(Path.Combine(scratch, "format")).FullName;
            Check("a folder with no marker is not too new", SaveFormat.TooNew(fmt, out _), false);
            SaveFormat.Stamp(fmt, "0.0.test");
            Check("Stamp marks it with this layout and version", SaveFormat.Read(fmt), (SaveFormat.Current, "0.0.test"));
            File.WriteAllText(SaveFormat.PathFor(fmt), $"{{ \"Format\": {SaveFormat.Current + 1}, \"WrittenBy\": \"9.9.9\" }}");
            Check("a folder from a newer layout is too new, and says who wrote it",
                  SaveFormat.TooNew(fmt, out string by) && by == "9.9.9", true);
            SaveFormat.Stamp(fmt, "0.0.test");
            Check("...and Stamp leaves the newer marker alone", SaveFormat.Read(fmt), (SaveFormat.Current + 1, "9.9.9"));
            Check("the marker is not taken for a damaged character", SaveRecovery.MayBeCharacter(SaveFormat.PathFor(fmt)), false);

            // ---- the layout's fingerprint: SaveFormat.Current goes up whenever a saved type changes ----
            // Every field of every type written to a save, nested types too. An older game reading a
            // newer save would drop the fields it does not know of the next time it saved, so a change
            // here must come with SaveFormat.Current raised and the fingerprint for the new number added.
            // Layout 1 changed its fingerprint once without a new number, on purpose (the 0.2 saves,
            // step 5): 0.1.7 and 0.1.8 wrote "221 fields, 2A75F30B4581C0C0", of which the character's
            // computed properties (Title, RaceDef, ActiveGuildDef and the rest, and a window place's
            // HasSize) were written and never read, by any version; they are [JsonIgnore] now, and
            // the character ids check proves no save loses anything by it. The fields added with
            // them - Character.Format, Id, CarryingCharacterId and a guildmaster's Id - are
            // null in this layout and a null is not written, so a 0.1.8 game neither sees nor drops
            // one. A field that is written must still come with a new number.
            var layouts = new Dictionary<int, string>
            {
                [1] = "169 fields, 0894355A04DFABE7",   // 0.1.7 and 0.1.8 store the same; see above
                // 0.2 (step 6a): the same fields, the tree of docs/design/SAVES-0.2.md 3 - the world files binary, their
                // layouts held by the codecs' kind versions and golden bytes - and a character's Id now written
                // Step 6b changed it, before any 0.2 release wrote layout 2: a character is its log, whose
                // state never holds the carried body's name (CarryingCharacter is read from a 0.1 file
                // only, as CarryingCharacterRead; CarryingCharacterId is who it is) and holds the Bank
                // at its forty slots (BankSlotsJson). The owner's call of 2026-11-29 took the Review mark out
                // (a character the converter cannot convert cleanly stays its 0.1 file), again before any release
                [2] = "168 fields, 3734CB8140C0226B",
            };
            string layout = SaveLayoutFingerprint();
            Check($"the save layout is the one SaveFormat.Current ({SaveFormat.Current}) stands for - if a saved type changed, "
                  + "raise SaveFormat.Current and add this fingerprint for it",
                  layout, layouts.GetValueOrDefault(SaveFormat.Current, "none for this number"));

            // ---- settings.ini, the guild log and Backup/Restore go through SafeFile too ----
            string ini = Path.Combine(scratch, "ini", "settings.ini");
            var lines = Ini.Read(ini);
            lines.Set("Loading Information", "NotFirstTime", "True");
            lines.Set("Fonts", "Pro", "Courier New");
            Check("settings.ini: written", lines.Write(ini), true);
            File.WriteAllLines(ini + ".plain", File.ReadAllLines(ini));
            Check("settings.ini: byte for byte what File.WriteAllLines wrote", File.ReadAllBytes(ini).SequenceEqual(File.ReadAllBytes(ini + ".plain")), true);
            Check("settings.ini: reads back", Ini.Read(ini).Text("Fonts", "Pro"), "Courier New");
            string logDir = Directory.CreateDirectory(Path.Combine(scratch, "guildlog")).FullName;
            GuildLog.Rewrite(logDir, new List<GuildLog.Entry> { new(2, 7, "Hob joined") });
            Check("the guild log: written whole and read back", string.Join("|", GuildLog.All(logDir).Select(e => $"{e.Guild},{e.Day},{e.Text}")), "2,7,Hob joined");
            Check("the guild log: no .tmp left", File.Exists(GuildLog.PathFor(logDir) + SafeFile.TempSuffix), false);
            string backup = Directory.CreateDirectory(Path.Combine(scratch, "backup")).FullName;
            Backups.Backup(saves, backup);
            Check("Backup: the characters copied whole", Character.ReadRaw(new SaveFolder(backup).CharacterFile(hob.Id!)).Name, "Hob");
            Check("Backup: nothing half-copied left behind", Directory.GetFiles(backup, "*" + SafeFile.TempSuffix).Length, 0);

            // ---- nothing in Mordor.Core writes a file in place any more ----
            // Every write, copy or create must go through SafeFile, but for these, each named with why:
            var allowed = new (string File, string Text, string Why)[]
            {
                ("WorldFiles.cs", "File.Copy(prev, aside + SaveFolder.PreviousSuffix, overwrite: false)", "a damaged world file's .prev copied beside it in recovery/damaged, never over anything"),
                ("GuildLog.cs", "File.AppendAllText(print, sb.ToString())", "exports/GUILDLOG.TXT, a printout appended to"),
                ("PortFiles.cs", "File.AppendAllText(p, text)", "crash.log and CHARSTAT.TXT, appended to"),
                ("GuildLog.cs", "new BinaryWriter(buffer,", "builds the 0.1 log's bytes in memory (ToV01Bytes), written nowhere"),
                ("SaveJournal.cs", "new FileStream(path, FileMode.Append,", "saves-journal.log, appended to a line at a time"),
                ("SaveJournal.cs", "File.WriteAllBytes(temp, all[from..])", "saves-journal.log's newest half, to a .tmp moved over it; not a save, and never journalled itself"),
                ("CharacterLog.cs", "new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None)", "a character log written whole: SafeFile's temp, flush and rename, with the read back before the rename (SAVES-0.2.md 4.9)"),
                ("CharacterLog.cs", "return new FileStream(path, mode, access, FileShare.Read)", "a character log's append: one write at the end it checked, flushed (SAVES-0.2.md 4.7)"),
                ("WorldBackups.cs", "new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None)", "a backup zip written whole: temp, flush, read back and checked against its manifest, then renamed (SAVES-0.2.md 8)"),
                ("GameDataTable.cs", "File.WriteAllBytes(probe, Array.Empty<byte>())", "an empty probe beside the game folder's data files, deleted at once: whether the Save Tool may save them in place (not a save, never journalled)"),
            };
            string core = Path.Combine(PortTree.Root, "src", "Mordor.Core");
            var writes = new System.Text.RegularExpressions.Regex(@"(?<![\w.])File\.(WriteAll\w*|AppendAll\w*|Copy|Create|Open\w*)\(|new (BinaryWriter|StreamWriter|FileStream)\(");
            var unsafeWrites = Directory.GetFiles(core, "*.cs", SearchOption.AllDirectories)
                .Where(p => !p.Contains("Extraction") && !p.EndsWith("InstallerUnpack.cs") && !p.EndsWith("SafeFile.cs"))
                .SelectMany(p => File.ReadAllLines(p).Select((line, i) => (File: Path.GetFileName(p), Line: i + 1, Text: line.Trim())))
                .Where(l => !l.Text.StartsWith("//") && writes.IsMatch(l.Text))
                // reading is not writing: a read-only open, File.OpenRead
                .Where(l => !System.Text.RegularExpressions.Regex.IsMatch(l.Text, @"FileAccess\.Read\b") && !l.Text.Contains("File.OpenRead(") && !l.Text.Contains("File.OpenText("))
                .Where(l => !allowed.Any(a => a.File == l.File && l.Text.Contains(a.Text)))
                .Select(l => $"{l.File}:{l.Line}").ToList();
            Check("no file in Mordor.Core is written, copied or created in place but through SafeFile (or one of "
                  + allowed.Length + " named appends and copies)", string.Join(", ", unsafeWrites), "");
        }
        finally
        {
            SafeFile.Log = oldSafeLog;
            SaveRecovery.Log = oldRecoveryLog;
            try { Directory.Delete(scratch, true); } catch { }
        }
    }
}
