using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Mordor.Core;
using Mordor.Core.Storage;

public static partial class SelfCheckProbe
{
    /// <summary>
    /// The converter from 0.1 to 0.2 (the saves redesign, step 7; docs/design/SAVES-0.2.md 7, 10.3), on
    /// the two permanent fixtures:
    /// <list type="bullet">
    /// <item>into an empty folder, from the zips themselves (the 0.1.8 one holds Bob.json beside
    /// bob.json): what each character became - the renames and reviews needed, exactly, with their
    /// reasons; the one not converted - the world by id, the files written, the model read back equal
    /// to the model read in, the zips untouched, and a second conversion refused;</item>
    /// <item>in place, on the 0.1.8 fixture unpacked without bob.json: the 0.1 files moved into
    /// 0.1-files byte for byte, the player's left where they were, the backup zip holding every 0.1
    /// file, the 0.2 world at the top, the report;</item>
    /// <item>a crash injected after every step and every move: the next start discards the staging and
    /// offers again, or finishes the plan, and the folder ends exactly as an uninterrupted conversion
    /// leaves it, nothing lost or moved twice;</item>
    /// <item>a player's folder in the way stops it with nothing changed; the held-back characters are
    /// listed for the menu's box, and the game's own loading and saving leaves their logs alone; stray
    /// 0.1 files are told once; a folder of only 0.1 settings is tidied; the marker keeps where the world
    /// came from.</item>
    /// </list>
    /// The fixture's tables for the section, the game folder's again after it. Only scratch folders.
    /// </summary>
    private static void ConverterChecks(string dir)
    {
        Console.WriteLine("\nthe converter from 0.1 to 0.2: the fixtures converted, read back, in place, crash after crash");
        string z18 = PortTree.At("tests", "fixtures", "saves-0.1.8.zip"), z17 = PortTree.At("tests", "fixtures", "saves-0.1.7.zip");
        if (!File.Exists(z18) || !File.Exists(z17)) { Check("Converter: the two fixtures are in the tree", false, true); return; }
        string scratch = Path.Combine(Path.GetTempPath(), "OpenDejenol-converter-" + Guid.NewGuid().ToString("N")[..8]);
        var oldRecoveryLog = SaveRecovery.Log;
        try
        {
            FixtureGame.Write(Path.Combine(scratch, "game"));
            Mdata1.LoadFrom(Path.Combine(scratch, "game")); RaceData.LoadFrom(Path.Combine(scratch, "game")); GuildData.LoadFrom(Path.Combine(scratch, "game"));
            SaveRecovery.Log = _ => { };
            SaveRecovery.TakeNotices();
            ConverterIntoEmptyChecks(scratch, z18, z17);
            ConverterInPlaceChecks(scratch, z18);
            ConverterCrashChecks(scratch, z18);
            ConverterStartChecks(scratch, z18);
        }
        catch (Exception e) { Check("Converter: the checks ran through", $"{e.GetType().Name}: {e.Message}", "no exception"); }
        finally
        {
            SaveRecovery.Log = oldRecoveryLog;
            SaveRecovery.TakeNotices();
            Mdata1.LoadFrom(dir); RaceData.LoadFrom(dir); GuildData.LoadFrom(dir);
            try { if (Directory.Exists(scratch)) Directory.Delete(scratch, true); } catch { }
        }
    }

    private static readonly DateTime ConvertClock = new(2026, 11, 28, 12, 3, 55, DateTimeKind.Local);

    private static ConverterOptions ConvertOptions(int seed = 7, Action<string>? fault = null) =>
        new() { By = "0.2.0-check", Clock = () => ConvertClock, Ids = CharacterIdSource.Seeded(seed), Fault = fault };

    /// <summary>Every file under a folder by its path ('/' between the parts), with its SHA-256.</summary>
    private static SortedDictionary<string, string> FileHashes(string root)
    {
        var d = new SortedDictionary<string, string>(StringComparer.Ordinal);
        if (!Directory.Exists(root)) return d;
        foreach (string f in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
            d[Path.GetRelativePath(root, f).Replace('\\', '/')] = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f)));
        return d;
    }

    private static string TopNames(string root) =>
        string.Join(",", Directory.GetFileSystemEntries(root).Select(Path.GetFileName).Order(StringComparer.Ordinal));

    private static void CopyFolder(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (string d in Directory.GetDirectories(from, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, d)));
        foreach (string f in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
            File.Copy(f, Path.Combine(to, Path.GetRelativePath(from, f)));
    }

    // ------------------------------------------------------------------ into an empty folder

    private static void ConverterIntoEmptyChecks(string scratch, string z18, string z17)
    {
        var zipBefore = ZipState(z18);
        string dest = Path.Combine(scratch, "into-empty");
        var r = new ConversionReport();
        var outcome = Converter.Convert(z18, dest, ConvertOptions(), r);
        Check("Converter 0.1.8 zip -> an empty folder: converted", $"{outcome} {r.Problem}", "Converted ");
        Check("Converter: the zip untouched, entry for entry", ZipState(z18) == zipBefore, true);
        Check("Converter: what became of each character, in file-name order",
              string.Join(" | ", r.Characters.Select(c => $"{c.FileName} {c.Status}")),
              "Abcdefghijklmnopqrstuvwxyzabcde.json NeedsRename | Aldric.json Ok | Bob.json NeedsRename | Brenna.json Ok | Crashland.json Ok | Cyrus.json Ok"
              + " | Dara.json Ok | Elowen.json Ok | Fam\U0001F468‍\U0001F469‍\U0001F467.json Ok | Sara.json NeedsRename | Who.json Ok | Ze​ro.json NeedsRename"
              + " | bob.json NeedsRename | kaizen.json Review");
        string Reasons(string file) => string.Join("; ", r.Characters.First(c => c.FileName == file).Reasons);
        Check("Converter: Sa\"ra needs a rename: a character names may not have", Reasons("Sara.json"), "has a character names may not have");
        Check("Converter: Ze<zero-width space>ro needs a rename: a character names may not have", Reasons("Ze​ro.json"), "has a character names may not have");
        Check("Converter: the 31-character name needs a rename: too long", Reasons("Abcdefghijklmnopqrstuvwxyzabcde.json"), "is longer than 30 characters");
        Check("Converter: Bob and bob both need a rename, named together",
              $"{Reasons("Bob.json")} / {Reasons("bob.json")}",
              "has the same name as another character, ignoring case (\"Bob\", \"bob\") / has the same name as another character, ignoring case (\"Bob\", \"bob\")");
        Check("Converter: the character in kaizen.json is marked for review",
              Reasons("kaizen.json"), "this character's file was shared with the Kaizen mod's file; its progress may have been overwritten");
        Check("Converter: Broken.json is not converted, as JSON cut short",
              string.Join(" | ", r.NotConverted.Select(n => $"{n.File} {n.Reason.Split(':')[0]}")), "Broken.json JsonException");
        Check("Converter: the report's counts", r.ToString(), "Converted: 14 characters (5 rename, 1 review), 1 not converted");

        // the folder written
        var f = new SaveFolder(dest);
        Check("Converter: the folder holds the 0.2 world, the settings and the report",
              TopNames(dest), "characters,config,logs,mods,saves-format.json,world");
        Check("Converter: one log a character, named by id, nothing else in characters/",
              $"{Directory.GetFiles(f.CharactersDir).Length} {Directory.GetFiles(f.CharactersDir).All(p => p.EndsWith(".jsonl") && CharacterId.IsValid(Path.GetFileNameWithoutExtension(p)))}", "14 True");
        Check("Converter: the world files",
              string.Join(",", r.WorldFiles),
              "world/automap/01.bin,world/automap/02.bin,world/confinement.bin,world/dungeon/01.bin,world/dungeon/02.bin,world/dungeon/03.bin,"
              + "world/guildlog.bin,world/guildmasters.bin,world/library.bin,world/parties.bin,world/records.bin,world/roster.bin,world/store.bin,world/world.bin");
        Check("Converter: mods/ empty (the mods bring their own 0.1 files over), settings.ini copied byte for byte",
              $"{Directory.GetFileSystemEntries(f.ModsDir).Length} {File.ReadAllBytes(f.SettingsFile).AsSpan().SequenceEqual(ZipEntry(z18, "settings.ini"))}", "0 True");
        var marker = JsonNode.Parse(File.ReadAllText(f.FormatFile))!;
        Check("Converter: the marker: Format 2, written by the converter, converted from 0.1.8, when",
              $"{marker["Format"]} {marker["WrittenBy"]} {marker["ConvertedFrom"]?["Kind"]} {marker["ConvertedFrom"]?["WrittenBy"]} {marker["ConvertedFrom"]?["At"]?.ToString().Length}",
              "2 0.2.0-check 0.1 0.1.8 20");
        Check("Converter: the report written to logs/", $"{r.File} {File.Exists(Path.Combine(dest, r.File ?? "x"))}", "logs/conversion-20261128-120355.txt True");
        string reportText = File.ReadAllText(Path.Combine(dest, r.File ?? "x"));
        Check("Converter: the report names the renames, the review and the one not converted, a hidden character shown by its code",
              $"{reportText.Contains("\"Sa\"ra\"")} {reportText.Contains("\"Ze<U+200B>ro\"")} {reportText.Contains("\"kaizen\"")} {reportText.Contains("Broken.json: JsonException")}",
              "True True True True");
        var first = File.ReadAllLines(Directory.GetFiles(f.CharactersDir).Order(StringComparer.Ordinal).First())[0];
        Check("Converter: a log's one line: seq 0, cause converted from 0.1, by, the 0.1 file as detail",
              $"{first.Contains("\"seq\":0")} {first.Contains("\"cause\":\"converted from 0.1\"")} {first.Contains("\"by\":\"0.2.0-check\"")} {first.Contains("\"detail\":\"")} {first.Contains("\"time\":\"2026-11-28T")}",
              "True True True True True");

        // the model read in against the model read back
        var back = V02Reader.Read(dest);
        var fresh = V01Reader.Read(z18);
        Check("Converter: read back, every log replays and reads as a character", $"{back.Characters.Count} {back.Characters.All(c => c.Status == CharacterStatus.Ok)} {back.Notes.Count}", "14 True 0");
        var byName = back.Characters.ToDictionary(c => c.Character!.Name, StringComparer.Ordinal);
        int same = 0;
        var differ = new List<string>();
        foreach (var c in fresh.Characters.Where(c => c.Status == CharacterStatus.Ok))
        {
            if (!byName.TryGetValue(c.Name, out var b)) { differ.Add(c.FileName + " missing"); continue; }
            c.Character!.Review = b.Character!.Review;
            c.Character.CarryingCharacterId = b.Character.CarryingCharacterId;
            if (Converter.CharacterText(c.Character) == Converter.CharacterText(b.Character)) same++; else differ.Add(c.FileName);
        }
        Check("Converter: every character read back is the one read in, field for field (its id, review and carried body's id aside)",
              $"{same} {string.Join(",", differ)}", "14 ");
        string Name(string? id) => id == null ? "-" : back.Characters.FirstOrDefault(c => c.Id == id)?.Character?.Name ?? "?" + id;
        Check("Converter: the roster by id: the deleted character's and the unreadable one's slots blank, bob given one at the end",
              string.Join(",", (back.RosterIds ?? new()).Select(Name)),
              "Aldric,Brenna,Cyrus,Dara,Elowen,-,Who?,Sa\"ra,Ze​ro,Fam\U0001F468‍\U0001F469‍\U0001F467,Crashland,Abcdefghijklmnopqrstuvwxyzabcde,kaizen,Bob,-,bob");
        Check("Converter: the parties by id: Aldric's, the deleted Gone's dropped",
              string.Join(" | ", (back.PartiesById ?? new()).Select(p => Name(p.Key) + ": " + string.Join(",", p.Value.Select(Name)))), "Aldric: Brenna,Cyrus");
        Check("Converter: Aldric carries Dara's body, by id", Name(byName["Aldric"].Character!.CarryingCharacterId), "Dara");
        Check("Converter: the guildmasters: Brenna by id, the seeded masters nobody's (a character named Crashland is not the Nomads' master)",
              string.Join(",", (back.Guildmasters?.Held ?? new()).OrderBy(h => h.Key).Select(h => $"{h.Key}:{h.Value.Name}:{Name(h.Value.Id)}")),
              "0:Crashland:-,1:Brenna:Brenna,2:Eli:-");
        Check("Converter: the dungeon (from the single 0.1.8 file), the automap, the Library, the Hall, the store, the pens, the guild log",
              $"{Converter.DungeonDump(back.Dungeon) == Converter.DungeonDump(fresh.Dungeon)} {Converter.MapDump(back.Automap) == Converter.MapDump(fresh.Automap)} "
              + $"{back.Library?.Entries.Count} {back.Records?.Records.Count} {back.Store?.Shelf.Count == fresh.Store?.Shelf.Count} {back.Confinement?.Pens.Count} {back.GuildLog?.Count}",
              "True True 4 12 True 4 9");
        // the same read, prepared with the same ids, verifies against the folder; a byte changed does not
        var again = V01Reader.Read(z18);
        Converter.Prepare(again, ConvertOptions(), new ConversionReport());
        Check("Converter: the read prepared again with the same ids is what the folder holds (Converter.Verify)", Converter.Verify(again, dest) ?? "same", "same");
        string tampered = Path.Combine(scratch, "tampered");
        CopyFolder(dest, tampered);
        byte[] store = File.ReadAllBytes(new SaveFolder(tampered).StoreFile);
        store[^1] ^= 1;
        File.WriteAllBytes(new SaveFolder(tampered).StoreFile, store);
        string firstLog = Directory.GetFiles(new SaveFolder(tampered).CharactersDir).Order(StringComparer.Ordinal).First();
        File.AppendAllText(firstLog, "{\"seq\":5}\n");   // a whole line with no hash, out of sequence: corrupted
        string? said = Converter.Verify(again, tampered);
        Check("Converter: ...a store.bin with a byte changed and a log edited by hand are told", $"{said?.Contains("world/store.bin")} {said?.Contains("characters/")}", "True True");

        // never over anything
        var destBefore = FileHashes(dest);
        var r2 = new ConversionReport();
        Check("Converter: a second conversion into the same folder is refused, the folder as it was",
              $"{Converter.Convert(z18, dest, ConvertOptions(), r2)} {FileHashes(dest).SequenceEqual(destBefore)}", "DestinationNotEmpty True");
        string notThere = Path.Combine(scratch, "no-such-saves");
        Check("Converter: a source that is not there is unreadable, nothing made",
              $"{Converter.Convert(notThere, Path.Combine(scratch, "from-nothing"), ConvertOptions(), new ConversionReport())} {Directory.Exists(Path.Combine(scratch, "from-nothing"))}",
              "SourceUnreadable False");
        Check("Converter: a 0.2 world is not converted again",
              Converter.Convert(dest, Path.Combine(scratch, "from-0.2"), ConvertOptions(), new ConversionReport()), "SourceUnreadable");

        // the held-back characters of the converted world, for the main menu's box (7.4)
        var held = Converter.HeldBack(dest);
        Check("Converter: held back: the five needing a new name and the one to be looked at",
              string.Join(",", held.Select(h => $"{h.Name}:{h.Kind}").Order(StringComparer.Ordinal)),
              "Abcdefghijklmnopqrstuvwxyzabcde:NeedsRename,Bob:NeedsRename,Sa\"ra:NeedsRename,Ze​ro:NeedsRename,bob:NeedsRename,kaizen:Review");
        string box = Converter.HeldBackText(held) ?? "";
        Check("Converter: the box: five need a new name, one to be looked at, the Save Tool named",
              $"{box.StartsWith("5 characters need a new name before they can be played: ")} {box.Contains("Ze<U+200B>ro")} {box.Contains("Open the OpenDejenol Save Tool to rename them.")}"
              + $" {box.Contains("1 character needs to be looked at before it can be played: kaizen. Open the OpenDejenol Save Tool to review it.")}",
              "True True True True");

        // the older 0.1.7 world
        string dest17 = Path.Combine(scratch, "into-empty-0.1.7");
        var zip17Before = ZipState(z17);
        var r17 = new ConversionReport();
        Check("Converter 0.1.7 zip -> an empty folder: converted, all five ready to play, the zip untouched",
              $"{Converter.Convert(z17, dest17, ConvertOptions(), r17)} {r17} {r17.Playable.Count()} {ZipState(z17) == zip17Before}",
              "Converted Converted: 5 characters (0 rename, 0 review), 0 not converted 5 True");
        Check("Converter 0.1.7: kaizen.json is the mod's own file, not a character; nothing held back",
              $"{r17.Characters.Any(c => c.FileName == "kaizen.json")} {Converter.HeldBack(dest17).Count}", "False 0");
        Check("Converter 0.1.7: Aldric carries Dara's body by id; the single dungeon.json's two levels",
              $"{Name17(dest17, "Aldric")} {string.Join(",", r17.WorldFiles.Where(w => w.StartsWith("world/dungeon/")))}",
              "Dara world/dungeon/01.bin,world/dungeon/02.bin");
    }

    private static string Name17(string dest, string carrier)
    {
        var w = V02Reader.Read(dest);
        string? id = w.Characters.First(c => c.Character!.Name == carrier).Character!.CarryingCharacterId;
        return w.Characters.FirstOrDefault(c => c.Id == id)?.Character?.Name ?? "-";
    }

    private static byte[] ZipEntry(string zip, string name)
    {
        using var a = ZipFile.OpenRead(zip);
        using var s = a.GetEntry(name)!.Open();
        var m = new MemoryStream();
        s.CopyTo(m);
        return m.ToArray();
    }

    // ------------------------------------------------------------------ in place

    /// <summary>The 0.1.8 fixture unpacked without bob.json (a Windows folder cannot hold it beside Bob.json).</summary>
    private static string UnpackedFixture(string scratch, string z18)
    {
        string pristine = Path.Combine(scratch, "pristine-0.1.8");
        if (!Directory.Exists(pristine)) Unpack(z18, pristine);
        return pristine;
    }

    /// <summary>The 0.1.8 fixture's top-level entries that are the player's, and so stay.</summary>
    private const string PlayersEntries = "BACKUP-OLD,notes.txt,thirdparty.json";

    private static void ConverterInPlaceChecks(string scratch, string z18)
    {
        string pristine = UnpackedFixture(scratch, z18);
        Check("Converter in place: the unpacked 0.1.8 fixture, without bob.json",
              string.Join(",", Directory.GetFiles(pristine, "?ob.json").Select(Path.GetFileName)), "Bob.json");
        string s = Path.Combine(scratch, "in-place");
        CopyFolder(pristine, s);
        var before = FileHashes(s);
        Check("Converter in place: the start finds 0.1 progress (7.1 case 4)", Converter.Survey(s), SavesState.V01);
        var sorted = Converter.Sort(s);
        Check("Converter in place: sorted: the player's entries", string.Join(",", sorted.Players), PlayersEntries);
        Check("Converter in place: sorted: 0.1's own, the temp file and the damaged character among them",
              $"{sorted.Own.Count} {sorted.Own.Contains("automap.json.tmp")} {sorted.Own.Contains("Broken.json")} {sorted.Own.Contains("BACKUP")} {sorted.Own.Contains("last-good")} {sorted.Own.Contains("kaizen.json")}",
              "33 True True True True True");

        var r = new ConversionReport();
        var outcome = Converter.ConvertInPlace(s, ConvertOptions(), r);
        Check("Converter in place: converted", $"{outcome} {r.Problem}", "Converted ");
        Check("Converter in place: the folder is a 0.2 world now, the staging gone",
              $"{Converter.Survey(s)} {new SaveFolder(s).Detect()} {Directory.Exists(Path.Combine(s, Converter.StagingName))}", "World World False");
        Check("Converter in place: the top level: the 0.2 world, 0.1-files, the backups, and the player's own",
              TopNames(s), "0.1-files,BACKUP-OLD,backups,characters,config,logs,mods,notes.txt,saves-format.json,thirdparty.json,world");
        ConverterEndChecks("Converter in place", s, before, sorted.Own, r.Characters.Count);
        Check("Converter in place: what became of the characters (Bob alone is no twin here)",
              r.ToString(), "Converted: 13 characters (3 rename, 1 review), 1 not converted");
        Check("Converter in place: the report lists the player's entries left in place", string.Join(",", r.LeftInPlace), PlayersEntries);
        string report = File.ReadAllText(Path.Combine(s, r.File ?? "x"));
        Check("Converter in place: ...and its file says what moved and what was left",
              $"{report.Contains("Moved into 0.1-files, unchanged:")} {report.Contains("  BACKUP-OLD")} {report.Contains("backups/before-conversion-20261128-120355.zip")}", "True True True");

        // the backup holds every 0.1 file, byte for byte
        var zipped = new SortedDictionary<string, string>(StringComparer.Ordinal);
        using (var a = ZipFile.OpenRead(Path.Combine(s, r.Backup ?? "x")))
            foreach (var e in a.Entries.Where(e => !e.FullName.EndsWith('/') && e.FullName != WorldBackups.ManifestName))
            {
                using var st = e.Open();
                zipped[e.FullName] = Convert.ToHexString(SHA256.HashData(st));
            }
        var ownFiles = before.Where(kv => sorted.Own.Any(o => kv.Key == o || kv.Key.StartsWith(o + "/", StringComparison.Ordinal))).ToList();
        Check("Converter in place: the backup zip holds every 0.1 file and nothing else, byte for byte",
              $"{r.Backup} {zipped.Count == ownFiles.Count && ownFiles.All(kv => zipped.TryGetValue(kv.Key, out var h) && h == kv.Value)}",
              "backups/before-conversion-20261128-120355.zip True");
        byte[] convZip = File.ReadAllBytes(Path.Combine(s, r.Backup ?? "x"));
        Check("Converter in place: the backup is step 8's (WorldBackups.TakeEntries): checked against its manifest, listed as before-conversion, never restored as a world",
              $"{WorldBackups.Verify(convZip, out var convManifest, entries: true) ?? "sound"} {convManifest?.Kind} {WorldBackups.List(s).Count(b => b.Kind == "before-conversion")} "
              + $"{WorldBackups.Verify(convZip, out _) ?? "sound"}",
              "sound before-conversion 1 it is a backup of files outside the world (the 0.1 files before a conversion), not of a world");

        // nothing more to do on the next start; nothing stray
        Check("Converter in place: the next start finds a world, no stray 0.1 files, nothing offered", $"{Converter.Survey(s)} {Converter.ProgressFiles(s).Count}", "World 0");
        var marker = JsonNode.Parse(File.ReadAllText(new SaveFolder(s).FormatFile))!;
        SaveFormat.Stamp(s, "0.2.1-check");
        var stamped = JsonNode.Parse(File.ReadAllText(new SaveFolder(s).FormatFile))!;
        Check("Converter: a later version's stamp keeps where the world came from",
              $"{stamped["WrittenBy"]} {stamped["ConvertedFrom"]?.ToJsonString() == marker["ConvertedFrom"]?.ToJsonString()}", "0.2.1-check True");

        // the held-back characters: never loaded, never written by the game's own loading and saving
        var held = Converter.HeldBack(s);
        var logsBefore = FileHashes(new SaveFolder(s).CharactersDir);
        var loaded = Character.LoadAllFrom(s);
        foreach (var c in loaded) c.Save(s, SaveCause.Command);
        Check("Converter in place: the held-back characters (3 to rename, 1 to look at): not among the game's characters, their logs untouched",
              $"{held.Count} {loaded.Count(c => held.Any(h => NameRules.Same(h.Name, c.Name)))} {held.All(h => logsBefore[h.Id + ".jsonl"] == FileHashes(new SaveFolder(s).CharactersDir)[h.Id + ".jsonl"])}",
              "4 0 True");
    }

    /// <summary>
    /// A finished conversion in place of the unpacked fixture: every 0.1 file in 0.1-files with its
    /// bytes, every one of the player's where it was, the world reading back whole, nothing of the
    /// converter's left.
    /// </summary>
    private static void ConverterEndChecks(string what, string s, SortedDictionary<string, string> before, List<string> own, int characters)
    {
        var after = FileHashes(s);
        int moved = 0, kept = 0;
        var wrong = new List<string>();
        foreach (var (path, hash) in before)
        {
            bool isOwn = own.Any(o => path == o || path.StartsWith(o + "/", StringComparison.Ordinal));
            string want = isOwn ? Converter.LegacyFilesName + "/" + path : path;
            if (after.TryGetValue(want, out var h) && h == hash) { if (isOwn) moved++; else kept++; }
            else wrong.Add(path);
            if (isOwn && path != SaveFolder.FormatName && after.ContainsKey(path)) wrong.Add(path + " still at the top");
        }
        Check($"{what}: every 0.1 file in 0.1-files byte for byte, every one of the player's where it was",
              $"{moved} {kept} {string.Join(",", wrong)}", $"{before.Count - 3} 3 ");
        Check($"{what}: 0.1-files holds nothing else",
              after.Keys.Count(k => k.StartsWith(Converter.LegacyFilesName + "/", StringComparison.Ordinal)), before.Count - 3);
        var back = V02Reader.Read(s);
        Check($"{what}: the world reads back: every character, nothing damaged",
              $"{back.Characters.Count(c => c.Status == CharacterStatus.Ok)} {back.Notes.Count} {back.Format}", $"{characters} 0 2");
        Check($"{what}: no staging, no plan, no temp file left",
              $"{Directory.Exists(Path.Combine(s, Converter.StagingName))} {after.Keys.Count(k => k.EndsWith(".tmp") && !k.StartsWith(Converter.LegacyFilesName + "/"))}", "False 0");
    }

    // ------------------------------------------------------------------ crash after every step

    private static void ConverterCrashChecks(string scratch, string z18)
    {
        string pristine = UnpackedFixture(scratch, z18);
        var before = FileHashes(pristine);
        var own = Converter.Sort(pristine).Own;
        // every step a conversion goes through, from one that is let run
        var steps = new List<string>();
        string dry = Path.Combine(scratch, "crash-dry");
        CopyFolder(pristine, dry);
        Converter.ConvertInPlace(dry, ConvertOptions(fault: steps.Add), new ConversionReport());
        Check("Converter crashes: the steps: backed up, read, staged, verified, planned, a move each (33 + 6), committed, cleaned",
              $"{string.Join(",", steps.Take(5))} {steps.Count(x => x.StartsWith("moved "))} {steps[^2]} {steps[^1]}",
              "backed up,read,staged,verified,planned 39 committed cleaned");

        int restarted = 0, finished = 0, n = 0;
        var bad = new List<string>();
        foreach (string step in steps)
        {
            string s = Path.Combine(scratch, "crash-" + n++);
            CopyFolder(pristine, s);
            bool crashed = false;
            try { Converter.ConvertInPlace(s, ConvertOptions(fault: x => { if (x == step) throw new Converter.FaultException(x); }), new ConversionReport()); }
            catch (Converter.FaultException) { crashed = true; }
            if (!crashed) { bad.Add(step + ": no crash"); continue; }

            // the next start (7.1)
            var state = Converter.Survey(s);
            bool beforePlan = step is "backed up" or "read" or "staged" or "verified";
            if (beforePlan)
            {
                var want = step is "staged" or "verified" ? SavesState.StagingCutShort : SavesState.V01;
                if (state != want) { bad.Add($"{step}: {state}, not {want}"); continue; }
                if (state == SavesState.StagingCutShort && !Converter.DiscardStaging(s)) { bad.Add(step + ": staging not discarded"); continue; }
                // the top level untouched: every file where it was (a backup zip beside them is all)
                var now = FileHashes(s);
                if (!before.All(kv => now.TryGetValue(kv.Key, out var h) && h == kv.Value) || now.Keys.Any(k => !before.ContainsKey(k) && !k.StartsWith("backups/")))
                { bad.Add(step + ": the 0.1 folder changed"); continue; }
                if (Converter.Survey(s) != SavesState.V01) { bad.Add(step + ": not offered again"); continue; }
                if (Converter.ConvertInPlace(s, ConvertOptions(), new ConversionReport()) != ConversionOutcome.Converted) { bad.Add(step + ": the second go did not convert"); continue; }
                restarted++;
            }
            else
            {
                var want = step == "cleaned" ? SavesState.World : SavesState.PlanCutShort;
                if (state != want) { bad.Add($"{step}: {state}, not {want}"); continue; }
                if (state == SavesState.PlanCutShort) Converter.Resume(s, ConvertOptions());
                finished++;
            }
            // and the folder as an uninterrupted conversion leaves it
            var after = FileHashes(s);
            bool allPlaced = before.All(kv =>
            {
                bool isOwn = own.Any(o => kv.Key == o || kv.Key.StartsWith(o + "/", StringComparison.Ordinal));
                return after.TryGetValue(isOwn ? Converter.LegacyFilesName + "/" + kv.Key : kv.Key, out var h) && h == kv.Value && (!isOwn || kv.Key == SaveFolder.FormatName || !after.ContainsKey(kv.Key));
            });
            var back = V02Reader.Read(s);
            if (!allPlaced) bad.Add(step + ": a file not where it belongs");
            else if (Converter.Survey(s) != SavesState.World || Directory.Exists(Path.Combine(s, Converter.StagingName))) bad.Add(step + ": not finished");
            else if (TopNames(s) != "0.1-files,BACKUP-OLD,backups,characters,config,logs,mods,notes.txt,saves-format.json,thirdparty.json,world") bad.Add(step + ": the top level is " + TopNames(s));
            else if (back.Characters.Count(c => c.Status == CharacterStatus.Ok) != 13 || back.Notes.Count != 0) bad.Add(step + ": the world does not read back");
            else if (Directory.GetFiles(Path.Combine(s, SaveFolder.LogsName)).Length != 1) bad.Add(step + ": the report is not there once");
            try { Directory.Delete(s, true); } catch { }
        }
        Check("Converter crashes: a crash before the plan: the staging discarded, the 0.1 folder untouched, offered again and converted",
              restarted, 4);
        Check("Converter crashes: a crash from the plan on: the next start finishes it", finished, steps.Count - 4);
        Check("Converter crashes: ...and every folder ends as an uninterrupted conversion leaves it", string.Join(" | ", bad), "");

        // a crash while finishing, then the start after that
        string twice = Path.Combine(scratch, "crash-twice");
        CopyFolder(pristine, twice);
        string firstMove = steps.First(x => x.StartsWith("moved "));
        string lastMove = steps.Last(x => x.StartsWith("moved "));
        try { Converter.ConvertInPlace(twice, ConvertOptions(fault: x => { if (x == firstMove) throw new Converter.FaultException(x); }), new ConversionReport()); } catch (Converter.FaultException) { }
        bool second = false;
        try { Converter.Resume(twice, ConvertOptions(fault: x => { if (x == lastMove) throw new Converter.FaultException(x); })); } catch (Converter.FaultException) { second = true; }
        var notes = Converter.Resume(twice, ConvertOptions());
        Check("Converter crashes: cut short twice, finished at the third start; no move made twice",
              $"{second} {Converter.Survey(twice)} {notes?.Count(x => x.Contains("could not be moved") || x.Contains("was not moved"))}", "True World 0");
        string reportFile = Directory.GetFiles(Path.Combine(twice, SaveFolder.LogsName)).Single();
        Check("Converter crashes: the report says it was finished at a later start", File.ReadAllText(reportFile).Contains("was cut short and finished at the next start"), true);
    }

    // ------------------------------------------------------------------ the start's other cases

    private static void ConverterStartChecks(string scratch, string z18)
    {
        string pristine = UnpackedFixture(scratch, z18);

        // a folder of the player's in the way: stopped before anything, nothing changed
        string clash = Path.Combine(scratch, "clash");
        CopyFolder(pristine, clash);
        Directory.CreateDirectory(Path.Combine(clash, "Config"));
        File.WriteAllText(Path.Combine(clash, "Config", "mine.txt"), "the player's");
        string treeBefore = TreeState(clash);
        var r = new ConversionReport();
        Check("Converter: a folder of the player's called Config stops it, named, before anything is done",
              $"{Converter.ConvertInPlace(clash, ConvertOptions(), r)} {r.Problem?.Contains("\"Config\"")} {TreeState(clash) == treeBefore}", "NameTaken True True");

        // another game's lock
        string locked = Path.Combine(scratch, "locked");
        CopyFolder(pristine, locked);
        var runningWas = WorldLock.IsRunning;
        try
        {
            WorldLock.IsRunning = (pid, _) => pid == 424242;
            File.WriteAllText(new SaveFolder(locked).LockFile, System.Text.Json.JsonSerializer.Serialize(
                new WorldLock.Holder(424242, Environment.MachineName, DateTime.UtcNow, DateTime.UtcNow)));
            string lockedBefore = TreeState(locked);
            Check("Converter: a world another game has open is not converted, nothing changed",
                  $"{Converter.ConvertInPlace(locked, ConvertOptions(), new ConversionReport())} {TreeState(locked) == lockedBefore}", "WorldOpen True");
        }
        finally { WorldLock.IsRunning = runningWas; }

        // a fresh folder, and one with only 0.1's settings and logs (7.1 case 5)
        string empty = Directory.CreateDirectory(Path.Combine(scratch, "empty")).FullName;
        Check("Converter: an empty folder is a fresh world", Converter.Survey(empty), SavesState.Fresh);
        string leftovers = Directory.CreateDirectory(Path.Combine(scratch, "leftovers")).FullName;
        File.WriteAllBytes(Path.Combine(leftovers, "settings.ini"), ZipEntry(z18, "settings.ini"));
        File.WriteAllBytes(Path.Combine(leftovers, "mods.log"), ZipEntry(z18, "mods.log"));
        File.WriteAllText(Path.Combine(leftovers, "mine.txt"), "the player's");
        Check("Converter: only 0.1's settings and logs: nothing to convert, tidied (7.1 case 5)", Converter.Survey(leftovers), SavesState.V01Leftovers);
        var moved = Converter.TidyLeftovers(leftovers);
        Check("Converter: ...moved into 0.1-files, the settings copied to config/, the player's file left",
              $"{string.Join(",", moved)} / {TopNames(leftovers)} / {File.ReadAllBytes(new SaveFolder(leftovers).SettingsFile).AsSpan().SequenceEqual(ZipEntry(z18, "settings.ini"))} / {Converter.Survey(leftovers)}",
              "mods.log,settings.ini / 0.1-files,config,mine.txt / True / Fresh");

        // a staging folder with no plan is the converter's and goes; one without its mark is not touched
        string staged = Path.Combine(scratch, "staged");
        CopyFolder(pristine, staged);
        Directory.CreateDirectory(Path.Combine(staged, Converter.StagingName, "world"));
        Check("Converter: a folder called .converting without the converter's mark is the player's, and not removed",
              $"{Converter.Survey(staged)} {Converter.DiscardStaging(staged)} {Directory.Exists(Path.Combine(staged, Converter.StagingName))}", "V01 False True");

        // stray 0.1 files beside a 0.2 world (7.5): told once, again only when they change, never touched
        string world = Path.Combine(scratch, "stray");
        Check("Converter: a world for the stray files", Converter.Convert(z18, world, ConvertOptions(), new ConversionReport()), ConversionOutcome.Converted);
        SaveRecovery.TakeNotices();
        File.WriteAllBytes(Path.Combine(world, "roster.json"), ZipEntry(z18, "roster.json"));
        File.WriteAllBytes(Path.Combine(world, "Aldric.json"), ZipEntry(z18, "Aldric.json"));
        File.WriteAllText(Path.Combine(world, "mods.log"), "a refused 0.1 start");
        var strayBefore = FileHashes(world).Where(kv => !kv.Key.StartsWith("config/")).ToList();
        string? told = Converter.TellStrayFiles(world);
        Check("Converter: stray 0.1 progress files are told, by name; mods.log is not progress",
              $"{told?.Contains("Aldric.json, roster.json")} {SaveRecovery.TakeNotices().Count}", "True 1");
        Check("Converter: ...once: the next start says nothing", $"{Converter.TellStrayFiles(world) == null} {SaveRecovery.TakeNotices().Count}", "True 0");
        File.WriteAllBytes(Path.Combine(world, "store.json"), ZipEntry(z18, "store.json"));
        Check("Converter: ...again when the set changes", Converter.TellStrayFiles(world)?.Contains("Aldric.json, roster.json, store.json"), true);
        File.Delete(Path.Combine(world, "store.json"));
        Check("Converter: ...and left as they are", FileHashes(world).Where(kv => !kv.Key.StartsWith("config/")).SequenceEqual(strayBefore), true);
        // the box is the game's scan's (CharacterFiles.Scan), one for every kind held back, once a run
        CharacterFiles.ForgetAll();
        SaveRecovery.TakeNotices();   // the stray files' box told just above
        int HeldIn(string d) => CharacterFiles.Scan(d).Count(e => e.Status != CharacterFileStatus.Ok);
        Check("Converter: the held-back box queued for the menu once a run, one box",
              $"{HeldIn(world)} {SaveRecovery.TakeNotices().Count} {HeldIn(world)} {SaveRecovery.TakeNotices().Count}", "6 1 6 0");
        CharacterFiles.ForgetAll();
    }
}
