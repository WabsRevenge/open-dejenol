using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Mordor.Core;
using Mordor.Core.Storage;

public static partial class SelfCheckProbe
{
    /// <summary>
    /// The 0.1 reader (the 0.2.0 saves redesign, step 3): <see cref="V01Reader"/> reads the two
    /// permanent fixtures, tests/fixtures/saves-0.1.8.zip and saves-0.1.7.zip - made once by those
    /// versions' own code against the invented FixtureGame, with the hard cases a real folder can hold
    /// (tests/fixtures/README.md) - into a <see cref="SaveWorld"/>: the characters, the notes and the
    /// world each holds, as they were made. And it changes nothing: every entry of a fixture hashes
    /// the same after a read, a copy unpacked into a read-only folder reads without a write being
    /// tried, two reads give the same world, and the 0.1.7 single dungeon.json reads to the same
    /// levels as the files the game splits it into. The game's tables are the fixture's for the
    /// section, and the game folder's again after it. Only scratch folders are written.
    /// </summary>
    private static void V01ReaderChecks(string dir)
    {
        Console.WriteLine("\nthe 0.1 saves reader (V01Reader): the fixtures read, and nothing changed");
        string z18 = PortTree.At("tests", "fixtures", "saves-0.1.8.zip"), z17 = PortTree.At("tests", "fixtures", "saves-0.1.7.zip");
        Check("V01Reader: the two fixtures are in the tree", File.Exists(z18) && File.Exists(z17), true);
        if (!File.Exists(z18) || !File.Exists(z17)) return;
        string scratch = Path.Combine(Path.GetTempPath(), "OpenDejenol-v01reader-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            // the fixtures' characters are of the fixture's races and guilds
            FixtureGame.Write(Path.Combine(scratch, "game"));
            Mdata1.LoadFrom(Path.Combine(scratch, "game")); RaceData.LoadFrom(Path.Combine(scratch, "game")); GuildData.LoadFrom(Path.Combine(scratch, "game"));

            var before18 = ZipState(z18);
            var before17 = ZipState(z17);
            var w = V01Reader.Read(z18);
            V01Fixture018Checks(w);
            Check("V01Reader: the 0.1.8 zip is untouched by the read, entry for entry", ZipState(z18) == before18, true);
            var again = V01Reader.Read(z18);
            Check("V01Reader: reading it twice gives the same world", WorldText(again) == WorldText(w), true);

            var w17 = V01Reader.Read(z17);
            V01Fixture017Checks(w17);
            Check("V01Reader: the 0.1.7 zip is untouched by the read, entry for entry", ZipState(z17) == before17, true);

            // a folder unpacked from the zip, every file and folder made read-only: a read tries no write
            string ro = Path.Combine(scratch, "read-only");
            var skipped = Unpack(z18, ro);
            Check("V01Reader: unpacking the 0.1.8 zip leaves out only the case twin a folder here may not hold",
                  skipped.Count <= 1 && skipped.All(s => s == "bob.json"), true);
            SetReadOnly(ro, true);
            string treeBefore = TreeState(ro);
            SaveWorld? fromFolder = null;
            string threw = "";
            try { fromFolder = V01Reader.Read(ro); }
            catch (Exception e) { threw = $"{e.GetType().Name}: {e.Message}"; }
            Check("V01Reader: a read-only folder reads without an exception", threw, "");
            Check("V01Reader: ...and is unchanged, file for file", TreeState(ro) == treeBefore, true);
            SetReadOnly(ro, false);
            if (fromFolder != null)
            {
                Check("V01Reader: ...read from a folder, not a zip", fromFolder.FromZip, false);
                Check("V01Reader: ...with every character the zip has but the twin left out",
                      string.Join(" | ", fromFolder.Characters.Select(c => c.ToString())),
                      string.Join(" | ", w.Characters.Where(c => !skipped.Contains(c.FileName)).Select(c => c.ToString())));
                Check("V01Reader: ...and the same world beside them", TextHash(WorldPartText(fromFolder)), TextHash(WorldPartText(w)));
            }

            // the 0.1.7 single dungeon.json against the files 0.1 split it into (after 0.1.8, on main):
            // made here as 0.1's split wrote them - the levels (DungeonState.ToV01Files), the new small
            // dungeon.json, and the old file kept as dungeon.json.old - since this game never writes 0.1
            string split = Path.Combine(scratch, "split");
            Unpack(z17, split);
            string top = Path.Combine(split, "dungeon.json");
            string oldText = File.ReadAllText(top);
            var loaded = DungeonState.FromFiles((top, () => oldText), Array.Empty<(string, Func<string>)>(), null);
            File.Move(top, Path.Combine(split, "dungeon.json.old"));
            foreach (var (name, bytes) in loaded.ToV01Files()) File.WriteAllBytes(Path.Combine(split, name), bytes);
            Check("V01Reader: 0.1's split of the 0.1.7 dungeon.json, level files beside it",
                  string.Join(" ", Directory.GetFiles(split, "dungeon*").Select(Path.GetFileName).Order(StringComparer.Ordinal)),
                  "dungeon-01.json dungeon-02.json dungeon.json dungeon.json.old");
            var w17split = V01Reader.Read(split);
            Check("V01Reader: the split folder reads as the level files, not the single file", w17split.Dungeon?.FromSingleFile, false);
            Check("V01Reader: ...said as unsplit no more, the kept dungeon.json.old not taken for anything",
                  $"{w17split.NotesOf(SaveNoteKind.UnsplitDungeon).Count()} {w17split.OtherFiles.Contains("dungeon.json.old")} {w17split.Notes.Any(n => n.Subject == "dungeon.json.old")}",
                  "0 True False");
            Check("V01Reader: the 0.1.7 single file reads to the same levels as the split one", TextHash(DungeonText(w17split.Dungeon)), TextHash(DungeonText(w17.Dungeon)));
            Check("V01Reader: ...and as 0.1 read the single file in memory", TextHash(DungeonText(loaded)), TextHash(DungeonText(w17.Dungeon)));
        }
        finally
        {
            Mdata1.LoadFrom(dir); RaceData.LoadFrom(dir); GuildData.LoadFrom(dir);
            try { if (Directory.Exists(scratch)) { SetReadOnly(scratch, false); Directory.Delete(scratch, true); } } catch { }
        }
    }

    /// <summary>The 0.1.8 fixture as it was made (tests/fixtures/README.md).</summary>
    private static void V01Fixture018Checks(SaveWorld w)
    {
        Check("V01Reader 0.1.8: read from the zip, its marker", $"{w.FromZip} {w.Format} {w.WrittenBy}", "True 1 0.1.8");
        Check("V01Reader 0.1.8: every character file, in file-name order",
              string.Join(" | ", w.Characters.Select(c => c.ToString())),
              "Abcdefghijklmnopqrstuvwxyzabcde.json: Abcdefghijklmnopqrstuvwxyzabcde | Aldric.json: Aldric | Bob.json: Bob | Brenna.json: Brenna"
              + " | Broken.json: unreadable (" + w.CharacterIn("Broken.json")?.Reason + ") | Crashland.json: Crashland | Cyrus.json: Cyrus"
              + " | Dara.json: Dara | Elowen.json: Elowen | Fam\U0001F468‍\U0001F469‍\U0001F467.json: Fam\U0001F468‍\U0001F469‍\U0001F467"
              + " | Sara.json: Sa\"ra | Who.json: Who? | Ze​ro.json: Ze​ro | bob.json: bob | kaizen.json: kaizen");
        Check("V01Reader 0.1.8: the damaged one is unreadable as JSON cut short", w.CharacterIn("Broken.json")?.Reason?.StartsWith("JsonException") ?? false, true);
        Check("V01Reader 0.1.8: the names exactly as saved: a quote, a zero-width space, a ZWJ emoji, 31 characters",
              $"{w.CharacterIn("Sara.json")?.Name == "Sa\"ra"} {w.CharacterIn("Ze​ro.json")?.Name.Length} {w.Characters.Count(c => c.Name.Contains('‍'))} {w.CharacterIn("Abcdefghijklmnopqrstuvwxyzabcde.json")?.Name.Length}",
              "True 5 1 31");
        var aldric = w.CharacterIn("Aldric.json")?.Character;
        var dara = w.CharacterIn("Dara.json")?.Character;
        Check("V01Reader 0.1.8: Aldric on level 2 carrying Dara's body, Dara dead", aldric == null || dara == null ? "" :
              $"{aldric.DungeonLevel} {aldric.CarryingCharacter} {dara.IsDead} {dara.DungeonLevel}", "2 Dara True 2");
        Check("V01Reader 0.1.8: read as the game loads a character: race, guild, level, pack", aldric == null ? "" :
              $"{aldric.Race} {aldric.Guild.Guild} {aldric.Guild.Level} {aldric.Inventory.Count} {string.Join(",", aldric.ModsWhenLoaded ?? new())}",
              "Plainfolk Nomad 12 3 QoL@1.13.0,Kaizen@1.3.0,DpsMeter@1.1.0,Cartographer@1.1.0");
        Check("V01Reader 0.1.8: the read gives no ids (SaveWorld.AssignIds does)", w.Characters.All(c => c.Id == null && c.Character?.Id == null), true);
        Check("V01Reader 0.1.8: the notes",
              string.Join(" | ", w.Notes.Select(n => $"{n.Kind} {n.Subject}")),
              "UnknownFolder BACKUP-OLD | CaseTwins Bob.json bob.json | Damaged Broken.json | CharacterInModFile kaizen.json | UnsplitDungeon dungeon.json"
              + " | LeftoverTemp automap.json.tmp | UnknownFile notes.txt | UnknownFile thirdparty.json");
        Check("V01Reader 0.1.8: the roster, a deleted character's record blank",
              string.Join(",", w.RosterRecords ?? new()),
              "Aldric,Brenna,Cyrus,Dara,Elowen,,Who?,Sa\"ra,Ze​ro,Fam\U0001F468‍\U0001F469‍\U0001F467,Crashland,Abcdefghijklmnopqrstuvwxyzabcde,kaizen,Bob,Broken");
        Check("V01Reader 0.1.8: the remembered parties, one of a deleted leader",
              string.Join(" | ", w.Parties.Select(p => $"{p.FileName} {p.Leader}: {string.Join(",", p.Members)}")),
              "party-Aldric.json Aldric: Aldric,Brenna,Cyrus | party-Gone.json Gone: Gone,Elowen");
        Check("V01Reader 0.1.8: the automap: levels explored, flags seen, flags noticed",
              w.Automap == null ? "" : $"{string.Join(",", w.Automap.Explored.OrderBy(k => k.Key).Select(k => $"{k.Key}:{k.Value.Count}"))} {w.Automap.Seen.Count} {w.Automap.Noticed.Sum(n => n.Value.Count)}",
              "1:24,2:6 3 3");
        Check("V01Reader 0.1.8: the dungeon, unsplit, every level: rooms, tallies, deepest",
              w.Dungeon == null ? "" : $"{w.Dungeon.FromSingleFile} {string.Join(",", w.Dungeon.Rooms.Keys.Order(StringComparer.Ordinal))} "
                                     + $"{string.Join(",", w.Dungeon.Tally.OrderBy(t => t.Key).Select(t => $"{t.Key}:{t.Value}"))} {w.Dungeon.DeepestReached}",
              "True 1:3,1:5,2:4,3:2 1:19,2:17 3");
        Check("V01Reader 0.1.8: a standing group kept field for field", w.Dungeon?.LoadRoom(1, 3) is RoomRecord r
              ? $"{r.Foes[0].Ref} {r.Foes[0].GroupCount} {r.Foes[0].Stamp} {r.Foes[1].Ref} {r.Gold} {r.ChestTrap}" : "", "2 3 41234.5 4 340 3");
        Check("V01Reader 0.1.8: the Library's records, nothing unsettled", w.Library == null ? "" : $"{w.Library.Entries.Count} {w.Library.MonstersUnsettled}", "4 False");
        Check("V01Reader 0.1.8: the Hall of Records: Brenna's two, the rest the original's",
              w.Records == null ? "" : $"{w.Records.For(HallRecords.Kind.Strength).Holder} {w.Records.For(HallRecords.Kind.Strength).Value} {w.Records.For(HallRecords.Kind.MostExperience).Holder} {w.Records.Records.Count}",
              "Brenna 21 Brenna 12");
        Check("V01Reader 0.1.8: the store's shelves and the pens, as stored",
              $"{w.Store?.Shelf.Count > 0} {w.Confinement?.KeyedBy} {w.Confinement?.Pens.Count}", "True Ref 4");
        Check("V01Reader 0.1.8: the guildmasters: Brenna a character, the rest seeded",
              w.Guildmasters == null ? "" : string.Join(",", w.Guildmasters.Held.OrderBy(h => h.Key).Select(h => $"{h.Key}:{h.Value.Name}:{h.Value.Level}")),
              "0:Crashland:64,1:Brenna:60,2:Eli:62");
        Check("V01Reader 0.1.8: the guild log: a record set, the seeding, the new master, oldest first",
              w.GuildLog == null ? "" : $"{w.GuildLog.Count} {w.GuildLog[0].Text} {w.GuildLog[2].Text} {w.GuildLog.FindIndex(e => e.Text == "\"Brenna\" became the new GuildMaster.")}",
              "9 \"Brenna\" set the record for Strongest Character with a value of 21. \"Crashland\" was appointed GuildMaster. 5");
        Check("V01Reader 0.1.8: the mods' files, verbatim", $"{string.Join(",", w.ModFiles.Keys)} {w.ModFiles.All(m => m.Value.AsSpan().SequenceEqual(w.Entries[m.Key]))}",
              "cartographer.json,dpsmeter.json,kaizen.json True");
        Check("V01Reader 0.1.8: the other files and the folders", $"{string.Join(",", w.OtherFiles)} / {string.Join(",", w.Folders)}",
              "automap.json.tmp,mods.log,notes.txt,settings.ini,thirdparty.json / BACKUP,BACKUP-OLD,last-good");
        Check("V01Reader 0.1.8: last-good: every character that read, the deleted one and the damaged one's good copy among them",
              $"{w.LastGood.Count} {w.LastGood.All(c => c.Status == CharacterStatus.Ok)} {w.LastGood.Any(c => c.Name == "Gone")} {w.LastGood.Any(c => c.Name == "Broken")}",
              "15 True True True");
        Check("V01Reader 0.1.8: the import's backup kept as files", w.Entries.Keys.Count(k => k.StartsWith("BACKUP/before-import-", StringComparison.Ordinal)) >= 10, true);
    }

    /// <summary>The 0.1.7 fixture as it was made: the smaller world, the single dungeon.json, the mods' own files.</summary>
    private static void V01Fixture017Checks(SaveWorld w)
    {
        Check("V01Reader 0.1.7: read from the zip, its marker", $"{w.FromZip} {w.Format} {w.WrittenBy}", "True 1 0.1.7");
        Check("V01Reader 0.1.7: the characters", string.Join(" | ", w.Characters.Select(c => c.ToString())),
              "Aldric.json: Aldric | Brenna.json: Brenna | Cyrus.json: Cyrus | Dara.json: Dara | Elowen.json: Elowen");
        Check("V01Reader 0.1.7: the one note: the single dungeon.json", string.Join(" | ", w.Notes.Select(n => $"{n.Kind} {n.Subject}")), "UnsplitDungeon dungeon.json");
        Check("V01Reader 0.1.7: the dungeon, every level of the single file", w.Dungeon == null ? "" :
              $"{w.Dungeon.FromSingleFile} {string.Join(",", w.Dungeon.Rooms.Keys.Order(StringComparer.Ordinal))} {w.Dungeon.DeepestReached}", "True 1:3,1:5,2:4 2");
        Check("V01Reader 0.1.7: the mods' own files, kaizen.json the mod's", string.Join(",", w.ModFiles.Keys) + " " + w.CharacterIn("kaizen.json"),
              "cartographer.json,dpsmeter.json,kaizen.json ");
        Check("V01Reader 0.1.7: roster, parties, guildmasters, guild log",
              $"{string.Join(",", w.RosterRecords ?? new())} {w.Parties.Count} {w.Guildmasters?.Held.Count} {w.GuildLog?.Count}",
              "Aldric,Brenna,Cyrus,Dara,Elowen, 2 3 9");
    }

    /// <summary>A zip's own bytes and every entry's, hashed, with the file's time: what a read must leave as it was.</summary>
    private static string ZipState(string zip)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(zip)))).Append(' ').Append(File.GetLastWriteTimeUtc(zip).Ticks).Append('\n');
        using var a = ZipFile.OpenRead(zip);
        foreach (var e in a.Entries)
        {
            using var s = e.Open();
            sb.Append(e.FullName).Append(' ').Append(Convert.ToHexString(SHA256.HashData(s))).Append('\n');
        }
        return sb.ToString();
    }

    /// <summary>Every file and folder under a folder, with each file's length, time, attributes and hash.</summary>
    private static string TreeState(string root)
    {
        var sb = new System.Text.StringBuilder();
        foreach (string d in Directory.GetDirectories(root, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
            sb.Append(Path.GetRelativePath(root, d)).Append("/\n");
        foreach (string f in Directory.GetFiles(root, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            var i = new FileInfo(f);
            sb.Append(Path.GetRelativePath(root, f)).Append(' ').Append(i.Length).Append(' ').Append(i.LastWriteTimeUtc.Ticks).Append(' ')
              .Append(i.Attributes).Append(' ').Append(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f)))).Append('\n');
        }
        return sb.ToString();
    }

    /// <summary>A zip unpacked into a new folder; an entry whose path another already has but for case is left out (a folder here may not hold both), and named.</summary>
    private static List<string> Unpack(string zip, string into)
    {
        var skipped = new List<string>();
        var have = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var a = ZipFile.OpenRead(zip);
        foreach (var e in a.Entries.Where(e => !e.FullName.EndsWith('/')))
        {
            if (!have.Add(e.FullName)) { skipped.Add(e.FullName); continue; }
            string to = Path.Combine(into, e.FullName.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            e.ExtractToFile(to);
        }
        return skipped;
    }

    /// <summary>Every file and folder under <paramref name="root"/> made read-only, or writable again.</summary>
    private static void SetReadOnly(string root, bool on)
    {
        var dirs = Directory.GetDirectories(root, "*", SearchOption.AllDirectories).Append(root).ToList();
        foreach (string f in Directory.GetFiles(root, "*", SearchOption.AllDirectories).Concat(on ? Array.Empty<string>() : dirs))
            if (OperatingSystem.IsWindows())
                File.SetAttributes(f, on ? File.GetAttributes(f) | FileAttributes.ReadOnly : File.GetAttributes(f) & ~FileAttributes.ReadOnly);
            else if (File.Exists(f)) File.SetUnixFileMode(f, on ? UnixFileMode.UserRead | UnixFileMode.GroupRead | UnixFileMode.OtherRead
                                                               : UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
        // folders last when made read-only (no file can be listed or set inside one that is), first when made writable again
        foreach (string d in dirs.OrderByDescending(d => d.Length).Where(_ => on))
            if (OperatingSystem.IsWindows()) File.SetAttributes(d, File.GetAttributes(d) | FileAttributes.ReadOnly);
            else File.SetUnixFileMode(d, UnixFileMode.UserRead | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        if (!on && !OperatingSystem.IsWindows())
            foreach (string d in dirs) File.SetUnixFileMode(d, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
    }

    private static readonly JsonSerializerOptions WorldJson = new() { IncludeFields = true };

    /// <summary>A long text as its length and the start of its hash, so a check line stays short.</summary>
    private static string TextHash(string s) =>
        $"{s.Length} chars, {Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(s)))[..12]}";

    /// <summary>The dungeon's rooms, tallies and deepest level as text, rooms in key order.</summary>
    private static string DungeonText(DungeonState? d) => d == null ? "(none)" : JsonSerializer.Serialize(new
    {
        Rooms = d.Rooms.OrderBy(r => r.Key, StringComparer.Ordinal).Select(r => r.Key + "=" + JsonSerializer.Serialize(r.Value, WorldJson)).ToList(),
        Tally = d.Tally.OrderBy(t => t.Key).Select(t => $"{t.Key}:{t.Value}").ToList(),
        d.DeepestReached,
    });

    /// <summary>The shared world of a read, as text: everything but the characters, the notes and the entries.</summary>
    private static string WorldPartText(SaveWorld w) => JsonSerializer.Serialize(new
    {
        w.Format, w.WrittenBy, w.RosterRecords,
        Parties = w.Parties.Select(p => $"{p.FileName} {p.Leader}: {string.Join(",", p.Members)}").ToList(),
        Automap = JsonSerializer.Serialize(w.Automap, WorldJson), Dungeon = DungeonText(w.Dungeon),
        Library = JsonSerializer.Serialize(w.Library, WorldJson), Records = JsonSerializer.Serialize(w.Records, WorldJson),
        Store = JsonSerializer.Serialize(w.Store, WorldJson), Confinement = JsonSerializer.Serialize(w.Confinement, WorldJson),
        Guildmasters = JsonSerializer.Serialize(w.Guildmasters, WorldJson), GuildLog = JsonSerializer.Serialize(w.GuildLog, WorldJson),
        ModFiles = w.ModFiles.Select(m => m.Key + " " + Convert.ToHexString(SHA256.HashData(m.Value))).ToList(),
    });

    /// <summary>A whole read as text, so two reads can be compared.</summary>
    private static string WorldText(SaveWorld w) => JsonSerializer.Serialize(new
    {
        w.Source, w.FromZip, World = WorldPartText(w),
        Characters = w.Characters.Concat(w.LastGood).Select(c => $"{c.FileName} {c.Status} {c.Reason} {JsonSerializer.Serialize(c.Character)}").ToList(),
        w.OtherFiles, w.Folders, Notes = w.Notes.Select(n => n.ToString()).ToList(),
        Entries = w.Entries.Select(e => e.Key + " " + Convert.ToHexString(SHA256.HashData(e.Value))).ToList(),
    });
}
