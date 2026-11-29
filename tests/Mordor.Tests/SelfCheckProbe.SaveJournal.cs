using Mordor.Core;
using Mordor.Core.Storage;
using Mordor.Core.Storage.Log;

public static partial class SelfCheckProbe
{
    /// <summary>
    /// The save journal (SaveJournal, docs/GAME_FILES.md): logs/saves-journal.log in the saves folder, a
    /// line for each load and unload (with the character log's id, seq and hash), each world file
    /// written, and each log held back or cut short, so that a report of lost progress comes with
    /// evidence. A character's save writes no line: its log has the record. Only a scratch folder; the
    /// journal is let go after, so no other check writes one.
    /// </summary>
    private static void SaveJournalChecks(string dir)
    {
        Console.WriteLine("\nthe save journal (SaveJournal)");
        string scratch = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "mordor-journal-" + Guid.NewGuid().ToString("N")[..8])).FullName;
        string saves = Directory.CreateDirectory(Path.Combine(scratch, "saves")).FullName;
        string journal = new SaveFolder(saves).JournalFile;
        long capWas = SaveJournal.Cap;
        var oldSafeLog = SafeFile.Log;
        var oldRecoveryLog = SaveRecovery.Log;
        var clockWas = CharacterFiles.Clock;
        SafeFile.Log = _ => { };
        SaveRecovery.Log = _ => { };
        Character Make(string name) => new()
        {
            Name = name, Stats = new[] { 10, 11, 12, 13, 14, 15 }, GoldOnHandWhole = 100,
            Guilds = { new GuildMembership { Guild = "Nomad", Level = 1 } },
        };
        List<string> Lines() => File.ReadAllLines(journal).ToList();
        string Last(string evt) => Lines().LastOrDefault(l => l.Contains("] " + evt + " ")) ?? "";
        string HashOf(Character c) => CharacterFiles.LogStateOf(c)!.Value.Hash;
        // something else writing the log: the log library itself, with no journal and no game
        void Elsewhere(string log, Action<Character> change)
        {
            var c = Character.ReadRaw(log);
            change(c);
            var open = CharacterLog.Open(log);
            if (open.Log!.Append(CharacterFiles.ToLogNode(c), SaveCause.EditedInSaveTool) != AppendOutcome.Written)
                throw new InvalidOperationException("the change elsewhere was not written");
        }
        try
        {
            CharacterFiles.ForgetAll();
            SaveJournal.Open(saves, "MORDOR_SAVES", "test");
            Check("journal: opening writes the OPEN line, with the kind of saves folder",
                  Last("OPEN").Contains("saves folder: MORDOR_SAVES") && Last("OPEN").Contains("no earlier run in the journal"), true);

            // ---- a creation, a load, a change, an unload, a load ----
            var made = Make("Tess");
            using (SaveJournal.Because("Create a Character")) made.Save(saves, SaveCause.Created);
            string id = made.Id!;
            string tess = new SaveFolder(saves).CharacterFile(id);
            string file = $"file \"characters/{id}.jsonl\" id {id}";
            Check("journal: a character's save writes no line - its log has the seq, time, cause and hash",
                  Lines().Any(l => l.Contains("characters/")), false);
            var ch = Character.Load(tess);
            SaveJournal.Loaded(ch, "Load Character", tess);
            Check("journal: a load names the log, its id, seq and hash, how, and that it is as last known",
                  Last("LOAD").Contains($"LOAD \"Tess\" {file} seq 0 hash {HashOf(ch)}; how: Load Character; as the journal last knew it "), true);
            Check("journal: ...and what was loaded", Last("LOAD").Contains("Nomad 1, xp 0, gold 100 + 0 in bank, Str 10 Int 11 Wis 12 Con 13 Cha 14 Dex 15, town"), true);
            ch.Stats[0]++;   // a Tome read
            ch.Save(saves, SaveCause.ItemUsed, "Tome of Strength");
            Check("journal: the save of a change writes no line either", Lines().Any(l => l.Contains("characters/") && !l.Contains("] LOAD ")), false);
            SaveJournal.Unloaded(ch, "Unload Character", saved: true);
            Check("journal: the unload, with the log's seq and hash after the save, and that it was saved",
                  Last("UNLOAD").EndsWith($"] UNLOAD \"Tess\" {file} seq 1 hash {HashOf(ch)}; how: Unload Character; saved as it happened"), true);
            SaveJournal.Unloaded(ch, "Exit at the main menu, still loaded", saved: null);
            Check("journal: an unload that writes nothing says when this run last saved it",
                  Last("UNLOAD").Contains("; last saved by this run 20"), true);
            SaveJournal.Loaded(Character.Load(tess), "Load Character", tess);
            Check("journal: loaded again: seq 1, as the journal last knew it, the stat as saved",
                  Last("LOAD").Contains($"{file} seq 1 ") && Last("LOAD").Contains("as the journal last knew it") && Last("LOAD").Contains("Str 11 Int"), true);

            // ---- the log rewritten by something else to the same seq: CHANGED ----
            byte[] atOne = File.ReadAllBytes(tess);
            var on = Character.Load(tess);
            on.Stats[1]++;
            on.Save(saves, SaveCause.ItemUsed, "Tome of Intelligence");
            string twoHash = HashOf(on);
            File.WriteAllBytes(tess, atOne);
            Elsewhere(tess, c => c.GoldOnHandWhole = 5);          // seq 2 again, another character
            CharacterFiles.ForgetAll();
            SaveJournal.Loaded(Character.Load(tess), "Load Character", tess);
            Check("journal: the log rewritten by something else to the same seq: CHANGED, and what it knew",
                  Last("LOAD").Contains($"{file} seq 2 ") && Last("LOAD").Contains("CHANGED since") && Last("LOAD").Contains($"(seq 2, hash {twoHash})"), true);

            // ---- an earlier log put back (a copy, a sync client): OLDER ----
            File.WriteAllBytes(tess, atOne);
            CharacterFiles.ForgetAll();
            SaveJournal.Loaded(Character.Load(tess), "Load Character", tess);
            Check("journal: an earlier log put back: OLDER than the journal last knew it, with the seq it knew",
                  Last("LOAD").Contains($"{file} seq 1 ") && Last("LOAD").Contains("OLDER than the journal last knew it") && Last("LOAD").Contains("(seq 2)"), true);

            // ---- a log written on by something else: NEWER ----
            Elsewhere(tess, c => c.GoldOnHandWhole = 6);
            CharacterFiles.ForgetAll();
            SaveJournal.Loaded(Character.Load(tess), "Load Character", tess);
            Check("journal: a log written on by something else: NEWER than the journal last knew it",
                  Last("LOAD").Contains($"{file} seq 2 ") && Last("LOAD").Contains("NEWER than the journal last knew it"), true);

            // ---- a log changed under a loaded character: its save refused, and said ----
            var loaded = Character.Load(tess);
            Elsewhere(tess, c => c.GoldOnHandWhole = 7);
            loaded.GoldOnHandWhole = 8;
            bool refused = false;
            try { loaded.Save(saves, SaveCause.Store); } catch (CharacterHeldBackException) { refused = true; }
            Check("journal: a save of a character whose log something else changed is refused, and said",
                  refused && Last("WRITE-REFUSED").Contains($"\"characters/{id}.jsonl\"") && Last("WRITE-REFUSED").Contains("something else changed it"), true);

            // ---- a torn last line: said as it is set aside, and in the LOAD line ----
            File.AppendAllText(tess, "{\"seq\":5,\"ti");
            CharacterFiles.ForgetAll();
            SaveJournal.Loaded(Character.Load(tess), "Load Character", tess);
            Check("journal: a torn last line is said, and where its bytes went",
                  Last("TORN").Contains($"TORN \"characters/{id}.jsonl\" its last line, 12 bytes, cut short") && Last("TORN").Contains("set aside to \"recovery/damaged/" + id + "-"), true);
            Check("journal: ...and the LOAD line says it", Last("LOAD").Contains("a torn last line of 12 bytes set aside"), true);

            // ---- a corrupted log: held back, and said ----
            var bad = Make("Bad");
            bad.Save(saves, SaveCause.Created);
            string badLog = new SaveFolder(saves).CharacterFile(bad.Id!);
            File.WriteAllText(badLog, File.ReadAllText(badLog).Replace("\"Bad\"", "\"Bud\""));
            CharacterFiles.ForgetAll();
            Roster.Saved(saves);
            SaveRecovery.TakeNotices();
            Check("journal: a corrupted log is HELD-BACK, never loaded or written",
                  Last("HELD-BACK").Contains($"\"characters/{bad.Id}.jsonl\" corrupted:") && Last("HELD-BACK").EndsWith("not loaded and not written"), true);

            // ---- world files, and a write that fails ----
            Roster.Added(saves, "Tess", Array.Empty<string>());
            Check("journal: a world file's write (world/roster.bin) is a WRITE line",
                  Last("WRITE").Contains("WRITE \"world/roster.bin\""), true);
            var held = Make("Held");
            held.Save(saves, SaveCause.Created);
            string heldLog = new SaveFolder(saves).CharacterFile(held.Id!);
            held.GoldOnHandWhole = 1;
            using (new FileStream(heldLog, FileMode.Open, FileAccess.Read, FileShare.None))
                try { held.Save(saves, SaveCause.Store); } catch { }
            Check("journal: a save that could not be written is said, with its error",
                  Last("WRITE-FAILED").Contains($"\"characters/{held.Id}.jsonl\"") && Last("WRITE-FAILED").Contains("Exception"), true);
            Check("journal: ...its error names the file, not the folder's path", Last("WRITE-FAILED").Contains(saves), false);

            // ---- the run with no closing line, and one with ----
            SaveJournal.Detach();
            SaveJournal.Open(saves, "MORDOR_SAVES", "test");
            Check("journal: a run that ended with no closing line is said at the next opening",
                  Last("OPEN").Contains("has NO CLOSING LINE: it crashed, was killed, or is still running"), true);
            SaveJournal.Closed("Exit at the main menu");
            SaveJournal.Closed("the program shut down");
            Check("journal: the closing line, said once", Lines().Count(l => l.Contains("] CLOSE ")), 1);
            Check("journal: ...and it is the last line", Lines()[^1].Contains("] CLOSE Exit at the main menu"), true);
            SaveJournal.Detach();
            SaveJournal.Open(saves, "MORDOR_SAVES", "test");
            Check("journal: a run that closed is said to have closed", Last("OPEN").Contains("the previous run [" + Environment.ProcessId + "] closed"), true);
            CharacterFiles.ForgetAll();
            SaveJournal.Loaded(Character.Load(tess), "Preload Character");
            Check("journal: the LOAD lines are read back from the journal at opening: as it last knew it",
                  Last("LOAD").Contains($"{file} seq 3 ") && Last("LOAD").Contains("as the journal last knew it"), true);

            // ---- the cap ----
            SaveJournal.Cap = 20_000;
            var pad = Make("Pad");
            pad.Save(saves, SaveCause.Created);
            for (int i = 0; i < 120; i++) { pad.GoldOnHandWhole = i; SaveJournal.Loaded(pad, "Load Character"); }
            var capped = Lines();
            long size = new FileInfo(journal).Length;
            Check("journal: over the cap, the newest half is kept", size <= 20_000 && size >= 9_000, true);
            Check("journal: ...from a whole line", capped[0].StartsWith("20") && capped[0].Contains(" [" + Environment.ProcessId + "] "), true);
            Check("journal: ...the newest line kept", capped[^1].Contains("gold 119 + 0"), true);
            SaveJournal.Cap = capWas;

            // ---- no home path in any line ----
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            Check("journal: no line holds the home folder or the saves folder's path",
                  Lines().Any(l => l.Contains(home, StringComparison.OrdinalIgnoreCase) || l.Contains(saves, StringComparison.OrdinalIgnoreCase)), false);

            // ---- the journal's own file failing: the saves as ever ----
            var fixedTime = new DateTime(2026, 11, 28, 12, 0, 0, DateTimeKind.Utc);
            CharacterFiles.Clock = () => fixedTime;
            string plain = Directory.CreateDirectory(Path.Combine(scratch, "plain")).FullName;
            SaveJournal.Detach();
            var same = Make("Same");
            same.Save(plain, SaveCause.Created);
            byte[] without = File.ReadAllBytes(new SaveFolder(plain).CharacterFile(same.Id!));
            string sameLog = new SaveFolder(saves).CharacterFile(same.Id!);
            File.Delete(journal);
            Directory.CreateDirectory(journal);   // a folder where the journal would be
            SaveJournal.Open(saves, "MORDOR_SAVES", "test");
            bool threw = false;
            try
            {
                same.Save(saves, SaveCause.Created);
                SaveJournal.Loaded(same, "Load Character");
                SaveJournal.Unloaded(same, "Unload Character", null);
                SaveJournal.Closed("test");
            }
            catch { threw = true; }
            Check("journal: a folder in the journal's place - nothing throws", threw, false);
            Check("journal: ...and the log is written, byte for byte as with no journal",
                  File.ReadAllBytes(sameLog).SequenceEqual(without), true);
            SaveJournal.Detach();
            Directory.Delete(journal);
            File.WriteAllText(journal, "");
            File.SetAttributes(journal, FileAttributes.ReadOnly);
            SaveJournal.Open(saves, "MORDOR_SAVES", "test");
            threw = false;
            same.GoldOnHandWhole = 3;
            try { same.Save(saves, SaveCause.Store); SaveJournal.Loaded(same, "Load Character"); }
            catch { threw = true; }
            Check("journal: a read-only journal - nothing throws, the save is written",
                  !threw && File.ReadAllText(sameLog).Split('\n').Length == 3, true);
            File.SetAttributes(journal, FileAttributes.Normal);
            SaveJournal.Detach();

            // ---- not open: nothing written at all ----
            string quiet = Directory.CreateDirectory(Path.Combine(scratch, "quiet")).FullName;
            Make("Quiet").Save(quiet, SaveCause.Created);
            Check("journal: with no Open (the tools, the other checks), no journal is written",
                  File.Exists(new SaveFolder(quiet).JournalFile), false);
        }
        finally
        {
            SaveJournal.Detach();
            SaveJournal.Cap = capWas;
            SafeFile.Log = oldSafeLog;
            SaveRecovery.Log = oldRecoveryLog;
            CharacterFiles.Clock = clockWas;
            CharacterFiles.ForgetAll();
            SaveRecovery.TakeNotices();
            try { if (File.Exists(journal)) File.SetAttributes(journal, FileAttributes.Normal); } catch { }
            try { Directory.Delete(scratch, true); } catch { }
        }
    }
}
