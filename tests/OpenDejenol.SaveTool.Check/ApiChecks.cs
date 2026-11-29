using OpenDejenol.SaveTool;
using System.IO.Compression;
using System.Text.Json;
using Mordor.Core;
using Mordor.Core.Storage.Binary;
using Mordor.Core.Storage.Log;
using Mordor.Core.Storage.Tool;
using static SaveToolCheck.Checks;

namespace SaveToolCheck;

/// <summary>
/// The tool's library (Mordor.Core/Storage/Tool) on a 0.2 world made by the game's writers
/// (<see cref="TestWorld"/>): the list and its statuses; the rename's refusals in the game's own
/// boxes, its uniqueness across case and NFC, the record it appends and the history that shows it,
/// the references it rewrites when asked and only then, the backup before it; the statuses (OK, v0.1,
/// Name clash, Corrupt) and what each refuses; the
/// refusals of a corrupted log and of a log changed since it was read; world.lock honoured both ways;
/// the check's findings; the history's changes.
/// </summary>
internal static class ApiChecks
{
    private static readonly DateTime Now = new(2026, 11, 28, 12, 0, 0, DateTimeKind.Utc);

    public static ToolOptions Options(string? gameDir = null, bool readOnly = false) => new()
    {
        By = "Save Tool test",
        Clock = () => Now,
        GameDir = gameDir,
        ReadOnly = readOnly,
    };

    public static void Run(string scratch)
    {
        Section("the Save Tool's library: a 0.2 world listed, renamed, checked and read back (Mordor.Core Storage/Tool)");
        var tw = TestWorld.Make(Path.Combine(scratch, "api-world"));
        string dir = tw.Dir;

        // ---- the list
        using (var w = ToolWorld.Open(dir, Options()))
        {
            Check("a 0.2 world opens as one", w.Kind, WorldKind.V02);
            Check("...read-write, nothing holding it", w.ReadOnly, false);
            Check("...its theme from config/settings.ini", w.Theme, "Light");
            Check("...every file of characters/ listed, the Finder's hidden .DS_Store not", (w.Characters.Count, w.Find(".DS_Store") == null), (11, true));
            string Status(string name) => w.Find(tw.Id(name))?.StatusText ?? "(missing)";
            Check("the statuses are the owner's four words (2026-11-29)", string.Join(",", w.Characters.Select(c => c.StatusText).Distinct().Order(StringComparer.Ordinal)), "Corrupt,Name clash,OK,v0.1");
            Check("Aldric: OK, a v0.2 log", (Status("Aldric"), w.Find(tw.Id("Aldric"))!.Version), ("OK", "v0.2"));
            Check("Aldric: five records", w.Find(tw.Id("Aldric"))!.Records, 5);
            Check("Bob: a name clash (BOB has the name ignoring case)", Status("Bob"), "Name clash");
            Check("BOB: a name clash too: both of a pair are listed", Status("BOB"), "Name clash");
            Check("a name with a zero-width space: a name clash (the rules refuse it)", Status("Zed​"), "Name clash");
            True("...for the game's own reason", w.Find(tw.Id("Zed​"))!.Reasons.Contains(NameRules.Box(NameProblem.Invisible).Text));
            Check("Cyrus: OK", Status("Cyrus"), "OK");
            Check("Dara: OK, with her torn tail said (the game sets it aside: no problem)", Status("Dara") + " " + w.Find(tw.Id("Dara"))!.Reasons.Any(r => r.Contains("cut short")), "OK True");
            Check("Gone: corrupt", Status("Gone"), "Corrupt");
            Check("...its name kept from the record before the bad one", w.Find(tw.Id("Gone"))!.Name, "Gone");
            Check("notes.txt: corrupt, no version", (w.Find("notes.txt")?.StatusText, w.Find("notes.txt")?.Version), ("Corrupt", ""));
            Check("Wren.json: a v0.1 character, its name read, no log", (w.Find("Wren.json")?.StatusText, w.Find("Wren.json")?.Version, w.Find("Wren.json")?.Name, w.Find("Wren.json")?.Log == null), ("v0.1", "v0.1", "Wren", true));
            Check("...whose name a 0.2 character's is not taken by (it is not in the world yet)", w.CheckName(tw.Id("Aldric"), "wren").Ok, true);
            Check("while it is open the tool holds world.lock", WorldLock.Read(dir)?.Pid, Environment.ProcessId);
        }
        Check("...and lets go of it when closed", File.Exists(new SaveFolder(dir).LockFile), false);

        // ---- the name check and the rename's refusals
        using (var w = ToolWorld.Open(dir, Options()))
        {
            string aldric = tw.Id("Aldric");
            foreach (var (raw, problem) in new (string, NameProblem)[]
            {
                ("   ", NameProblem.Empty), ("Al|dric", NameProblem.Bar), ("Al\"dric", NameProblem.Quote),
                ("Al​dric", NameProblem.Invisible), ("Al\u0007", NameProblem.Control), ("Al\ndric", NameProblem.LineBreak),
                (new string('x', 31), NameProblem.TooLong), ("‍‍", NameProblem.NoVisible),
            })
            {
                var r = w.Rename(aldric, raw, rewriteReferences: false);
                Check($"a rename to {JsonSerializer.Serialize(raw)} is refused with the game's box: {NameRules.Box(problem).Text}", (r.Ok, r.Title, r.Text), (false, NameRules.Box(problem).Title, NameRules.Box(problem).Text));
            }
            Check("a rename to Brenna's name in another case is refused: taken", w.CheckName(aldric, "BRENNA").TakenBy?.Name, "Brenna");
            Check("...and to Éowyn decomposed and in capitals (NFC, then case): taken", w.CheckName(aldric, "ÉOWYN").TakenBy?.Name, "Éowyn");
            Check("...and to a held-back character's name (Gone's corrupted log keeps its name reserved)", w.CheckName(aldric, "gone").TakenBy?.Id, tw.Id("Gone"));
            Check("...and to its own name exactly: unchanged", w.CheckName(aldric, "Aldric").Unchanged, true);
            Check("a change of its own name's case is allowed (no other has it)", w.CheckName(aldric, "ALDRIC").Ok, true);
            Check("Bob may not take BOB's name, ignoring case", w.CheckName(tw.Id("Bob"), "bob").TakenBy?.Id, tw.Id("BOB"));
            Check("a name with spaces at its ends is stored cleaned", w.CheckName(aldric, "  Aldwin  ").Clean, "Aldwin");
            Check("nothing was written by the refusals: Aldric still has five records", ToolWorld.Open(dir, Options(readOnly: true)).Find(aldric)!.Records, 5);
            Check("...and no backup was taken for them", Directory.Exists(new SaveFolder(dir).BackupsDir), false);
            var gone = w.Rename(tw.Id("Gone"), "Gonzo", false);
            True("a corrupted log is not renamed", !gone.Ok && gone.Text.Contains("corrupt"), gone.Text);
            var notes = w.Rename("notes.txt", "Notes", false);
            True("a file that is no log is not renamed", !notes.Ok, notes.Text);
            var wren = w.Rename("Wren.json", "Wrenna", false);
            True("a 0.1 character is not renamed: Upgrade it first", !wren.Ok && wren.Text.Contains("Upgrade it first"), wren.Text);
            var upgradeAldric = w.Upgrade(tw.Id("Aldric"));
            True("...and only a 0.1 character is upgraded", !upgradeAldric.Ok && upgradeAldric.Text.Contains("not a 0.1 character"), upgradeAldric.Text);
            var upgradeNoData = w.Upgrade("Wren.json");
            True("...an upgrade needs the game folder (the game's loader reads the races)", !upgradeNoData.Ok && upgradeNoData.Title == "Game folder needed", upgradeNoData.Text);
        }

        // ---- the rename itself
        long aldricBytes = new FileInfo(tw.LogPath("Aldric")).Length;
        using (var w = ToolWorld.Open(dir, Options()))
        {
            string aldric = tw.Id("Aldric");
            var refs = w.References(aldric, "Aldric");
            Check("Aldric's references: one Hall record, one Library finder, one guildmaster held by his id (not the name-only one, nor 'Aldrico')", refs, new ReferenceCount(1, 1, 1));
            var r = w.Rename(aldric, "Aldwin", rewriteReferences: true);
            True("Aldric renamed Aldwin", r.Ok, r.Text);
            Check("...as record seq 5", r.Seq, 5L);
            Check("...with the references rewritten", r.Rewritten, new ReferenceCount(1, 1, 1));
            True("...after an event backup in backups/", r.Backup != null && File.Exists(r.Backup) && Path.GetFileName(r.Backup).StartsWith("before-edit-", StringComparison.Ordinal), r.Backup ?? "none");
            if (r.Backup != null)
                using (var zip = ZipFile.OpenRead(r.Backup))
                {
                    var entry = zip.GetEntry($"characters/{aldric}.jsonl");
                    Check("...which holds Aldric's log as it was before", entry?.Length, aldricBytes);
                    True("...and the world's files", zip.GetEntry("world/records.bin") != null && zip.GetEntry("saves-format.json") != null);
                }
            if (r.Backup != null)
                Check("...a backup of the game's own (Storage.WorldBackups), checked whole against its manifest, of kind before-edit",
                      $"{Mordor.Core.Storage.WorldBackups.Verify(r.Backup) ?? "sound"} {Mordor.Core.Storage.WorldBackups.ReadManifest(r.Backup)?.Kind}", "sound before-edit");
            Check("the list shows the new name", w.Find(aldric)?.Name, "Aldwin");
            Check("...and six records", w.Find(aldric)?.Records, 6);
        }
        var lines = File.ReadAllLines(tw.LogPath("Aldric"));
        Check("the log grew by one line", lines.Length, 6);
        using (var doc = JsonDocument.Parse(lines[^1]))
        {
            var root = doc.RootElement;
            Check("...cause \"edited in Save Tool\"", root.GetProperty("cause").GetString(), "edited in Save Tool");
            Check("...detail \"renamed\"", root.GetProperty("detail").GetString(), "renamed");
            Check("...by the tool", root.GetProperty("by").GetString(), "Save Tool test");
            Check("...its change the name alone", root.GetProperty("set").GetRawText(), "{\"Name\":\"Aldwin\"}");
            Check("...at the tool's time", root.GetProperty("time").GetString(), "2026-11-28T12:00:00.000Z");
        }
        var replay = LogReader.Read(File.ReadAllBytes(tw.LogPath("Aldric")), tw.Id("Aldric"));
        Check("the log replays, every hash checked", replay.Ok, true);
        var f = new SaveFolder(dir);
        var hall = RecordsCodec.Decode(File.ReadAllBytes(f.RecordsFile));
        Check("the Hall's Strength record now names Aldwin", hall.Records[(int)HallRecords.Kind.Strength].Holder, "Aldwin");
        Check("...'Aldrico' left alone: not an exact match", hall.Records[(int)HallRecords.Kind.Dexterity].Holder, "Aldrico");
        Check("...Brenna's record left alone", hall.Records[(int)HallRecords.Kind.Wealthiest].Holder, "Brenna");
        True("...the records file before kept as records.bin.prev", File.Exists(f.RecordsFile + SaveFolder.PreviousSuffix));
        var lib = LibraryCodec.Decode(File.ReadAllBytes(f.LibraryFile));
        Check("the Library's finder now Aldwin", lib.Entries["i:3"].Name, "Aldwin");
        Check("...Brenna's find left alone", lib.Entries["i:9"].Name, "Brenna");
        var gm = GuildmastersCodec.Decode(File.ReadAllBytes(f.GuildmastersFile));
        Check("the guild Aldric holds by id shows Aldwin", gm.Held[0].Name, "Aldwin");
        Check("...the name-only master of that name left alone", (gm.Held[1].Name, gm.Held[1].Id), ("Aldric", (string?)null));

        // ---- a rename without the references
        string brennaRecords = Convert.ToHexString(File.ReadAllBytes(f.RecordsFile));
        using (var w = ToolWorld.Open(dir, Options()))
        {
            var r = w.Rename(tw.Id("Brenna"), "Brenwyn", rewriteReferences: false);
            True("Brenna renamed Brenwyn, references not asked for", r.Ok && r.Rewritten == null, r.Text);
        }
        Check("...the Hall untouched, byte for byte", Convert.ToHexString(File.ReadAllBytes(f.RecordsFile)), brennaRecords);
        Check("...the Library still says Brenna", LibraryCodec.Decode(File.ReadAllBytes(f.LibraryFile)).Entries["i:9"].Name, "Brenna");

        // ---- one of a pair renamed: both OK after
        using (var w = ToolWorld.Open(dir, Options()))
        {
            var r = w.Rename(tw.Id("BOB"), "Roberto", false);
            True("BOB renamed Roberto", r.Ok, r.Text);
            Check("...and Bob, the other of the pair, is OK now", w.Find(tw.Id("Bob"))?.StatusText, "OK");
            Check("...as is Roberto", w.Find(tw.Id("BOB"))?.StatusText, "OK");
            var z = w.Rename(tw.Id("Zed​"), "Zed", false);
            True("the zero-width space renamed away", z.Ok && w.Find(tw.Id("Zed​"))?.StatusText == "OK", z.Text);
        }

        // ---- the torn tail kept before the append cuts it
        using (var w = ToolWorld.Open(dir, Options()))
        {
            var r = w.Rename(tw.Id("Dara"), "Darya", false);
            True("Dara, whose log has a torn tail, renamed", r.Ok, r.Text);
            True("...the torn tail kept in recovery/damaged first", Directory.Exists(f.DamagedDir) && Directory.GetFiles(f.DamagedDir, tw.Id("Dara") + "-*.tail").Length == 1);
            var read = LogReader.Read(File.ReadAllBytes(tw.LogPath("Dara")), tw.Id("Dara"));
            Check("...and the log reads whole now, the tail cut", (read.Ok, read.Torn == null, read.Entries.Count), (true, true, 3));
        }

        // ---- a log changed since the world was read
        using (var w = ToolWorld.Open(dir, Options()))
        {
            string bob = tw.Id("Bob");
            File.AppendAllText(tw.LogPath("Bob"), "");
            var log = CharacterLog.Open(tw.LogPath("Bob")).Log!;
            log.Append((JObject)JNode.Parse(log.State.ToText(false).Replace("\"GoldOnHand\":10", "\"GoldOnHand\":11")), "autosave");
            var r = w.Rename(bob, "Bobby", false);
            True("a log changed since the world was read is not written", !r.Ok && r.Text.Contains("changed since"), r.Text);
        }

        // ---- world.lock: another program has the world
        var was = WorldLock.IsRunning;
        try
        {
            var other = new WorldLock.Holder(424242, Environment.MachineName, DateTime.UtcNow, DateTime.UtcNow);
            File.WriteAllText(f.LockFile, JsonSerializer.Serialize(other));
            WorldLock.IsRunning = (pid, _) => pid == 424242;
            using (var w = ToolWorld.Open(dir, Options()))
            {
                Check("a world whose lock names a live game of this machine opens read-only", w.ReadOnly, true);
                True("...saying who has it", w.ReadOnlyReason?.Contains("process 424242") == true, w.ReadOnlyReason);
                var r = w.Rename(tw.Id("Bob"), "Bobby", false);
                Check("...and a rename is refused", (r.Ok, r.Title), (false, "Read-only"));
                Check("...the lock left as it was", WorldLock.Read(dir)?.Pid, 424242);
            }
            Check("closing the read-only world leaves the other's lock alone", WorldLock.Read(dir)?.Pid, 424242);
            WorldLock.IsRunning = (_, _) => false;
            using (var w = ToolWorld.Open(dir, Options()))
            {
                Check("a lock whose process is gone is stale: the world opens read-write", w.ReadOnly, false);
                Check("...and the tool's own lock takes its place", WorldLock.Read(dir)?.Pid, Environment.ProcessId);
            }
            File.WriteAllText(f.LockFile, JsonSerializer.Serialize(new WorldLock.Holder(7, "ANOTHER-PC", DateTime.UtcNow, DateTime.UtcNow)));
            using (var w = ToolWorld.Open(dir, Options()))
                Check("a lock of another machine refreshed a moment ago: read-only", w.ReadOnly, true);
            File.WriteAllText(f.LockFile, JsonSerializer.Serialize(new WorldLock.Holder(7, "ANOTHER-PC", DateTime.UtcNow.AddMinutes(-30), DateTime.UtcNow.AddMinutes(-10))));
            using (var w = ToolWorld.Open(dir, Options()))
                Check("...and one not refreshed for ten minutes is stale: read-write", w.ReadOnly, false);
            using (var w = ToolWorld.Open(dir, Options(readOnly: true)))
                Check("asked for read-only: no lock taken", (w.ReadOnly, File.Exists(f.LockFile)), (true, false));
        }
        finally { WorldLock.IsRunning = was; }

        // ---- the check
        using (var w = ToolWorld.Open(dir, Options(readOnly: true)))
        {
            var report = w.Check();
            True("the check finds Gone's corrupted log", report.Findings.Any(x => x.Area == "logs" && x.Subject.Contains(tw.Id("Gone")) && x.Level == FindingLevel.Problem));
            True("...and notes.txt, which is no log", report.Findings.Any(x => x.Subject.Contains("notes.txt") && x.Level == FindingLevel.Problem));
            True("...and Wren.json, a 0.1 character's file, to upgrade", report.Findings.Any(x => x.Subject.Contains("Wren.json") && x.Level == FindingLevel.Problem && x.Text.Contains("Upgrade")));
            True("...and nothing of the Finder's .DS_Store", !report.Findings.Any(x => x.Subject.Contains(".DS_Store")));
            True("...and no problem with Aldwin", !report.Findings.Any(x => x.Level == FindingLevel.Problem && x.Subject.Contains("Aldwin")));
            True("...nor with the world files' checksums", !report.Findings.Any(x => x.Area == "checksums"));
        }
        // a damaged world file and a reference to nobody
        byte[] store = File.ReadAllBytes(f.LibraryFile);
        store[^1] ^= 0x55;
        File.WriteAllBytes(f.LibraryFile, store);
        File.WriteAllBytes(f.PartiesFile, PartiesCodec.Encode(new SortedDictionary<string, List<string>>(StringComparer.Ordinal)
        {
            [tw.Id("Aldric")] = new() { "zzzzzzzzzzzz" },
        }));
        using (var w = ToolWorld.Open(dir, Options(readOnly: true)))
        {
            var report = w.Check();
            True("the check finds the Library's bad checksum", report.Findings.Any(x => x.Area == "checksums" && x.Subject == "world/library.bin" && x.Text.Contains("BadChecksum")),
                 string.Join("; ", report.Findings.Where(x => x.Area == "checksums")));
            True("...and the party member who is no character", report.Findings.Any(x => x.Area == "references" && x.Text.Contains("zzzzzzzzzzzz")));
        }
        Check("the check wrote nothing: no lock, no world file moved aside", (File.Exists(f.LockFile), File.Exists(f.LibraryFile)), (false, true));

        // ---- the history
        var h = CharacterHistory.Read(File.ReadAllBytes(tw.LogPath("Aldric")), tw.Id("Aldric"));
        Check("Aldwin's history: six records", h.Records.Count, 6);
        Check("...the first the whole character", h.Records[0].Changes.Single().Field, "(the whole character)");
        Check("...a fight won: gold, old and new", h.Records[1].Changes.Single().ToString(), "GoldOnHand: 500 -> 742.5");
        Check("...the Tome: Int 11 -> 12, the stat by its name", h.Records[2].Changes.Single().ToString(), "Stats[Int]: 11 -> 12");
        Check("...the pack: only the slots that changed", string.Join(" | ", h.Records[3].Changes), "Pack[1]: {\"Charges\":2,\"ItemId\":3} -> {\"Charges\":1,\"ItemId\":3} | Pack[2]: null -> {\"ItemId\":9}");
        Check("...a field that was not there before", h.Records[4].Changes.Single().ToString(), "X: (none) -> 7");
        Check("...and the rename, with its cause", (h.Records[5].Entry.Cause, h.Records[5].Changes.Single().ToString()), ("edited in Save Tool", "Name: \"Aldric\" -> \"Aldwin\""));
        True("\"as-of record 2\": the name then Aldric, gold 742.5", h.StateText(2) is string s2 && s2.Contains("\"Name\": \"Aldric\"") && s2.Contains("\"GoldOnHand\": 742.5"), h.StateText(2));
        var hg = CharacterHistory.Read(File.ReadAllBytes(tw.LogPath("Gone")), tw.Id("Gone"));
        Check("a corrupted log's history: the records before the bad one, and why", (hg.Records.Count, hg.Corruption?.Reason, hg.Corruption?.Line), (1, (LogDamage?)LogDamage.HashMismatch, (int?)2));

        // ---- a zip of a 0.2 world opens read-only
        string zipWorld = Path.Combine(scratch, "world.zip");
        ZipFile.CreateFromDirectory(dir, zipWorld, CompressionLevel.Fastest, includeBaseDirectory: true);
        using (var w = ToolWorld.Open(zipWorld, Options()))
        {
            Check("a zip of a 0.2 world (in a folder of its own) opens as one", (w.Kind, w.ReadOnly), (WorldKind.V02, true));
            Check("...its characters listed", w.Find(tw.Id("Aldric"))?.Name, "Aldwin");
            Check("...a rename refused", w.Rename(tw.Id("Aldric"), "X", false).Title, "Read-only");
        }

        // ---- the plug points
        True("every direction of 10.3 has its converter from the start (BuiltInConverters)", BuiltInConverters.All.All(c => WorldConverters.Find(c.From, c.To) == c) && BuiltInConverters.All.Count == 5);
        var launch = SaveToolLaunch.ToolStart(scratch, dir, 1234, appImage: null, windows: true);
        Check("the game finds no tool where there is none", launch, null);
        File.WriteAllText(Path.Combine(scratch, "OpenDejenol.SaveTool.exe"), "");
        launch = SaveToolLaunch.ToolStart(scratch, dir, 1234, appImage: null, windows: true);
        Check("...and starts the one beside it on the world, waiting for the game", launch == null ? null : string.Join(" ", new[] { Path.GetFileName(launch.FileName) }.Concat(launch.ArgumentList)),
              $"OpenDejenol.SaveTool.exe --world {dir} --wait-for 1234");
        string appImage = Path.Combine(scratch, "OpenDejenol.Game.AppImage");
        File.WriteAllText(appImage, "");
        launch = SaveToolLaunch.ToolStart(scratch, dir, 1234, appImage, windows: false);
        Check("...or, from an AppImage, the AppImage with --save-tool, so the tool has its own mount", launch == null ? null : string.Join(" ", new[] { Path.GetFileName(launch.FileName) }.Concat(launch.ArgumentList)),
              $"OpenDejenol.Game.AppImage --save-tool --world {dir} --wait-for 1234");
        Check("the game's other starts are not the tool's", SaveToolLaunch.Dispatch(new[] { "--something" }, scratch), null);
    }

    private static bool Throws(Action a)
    {
        try { a(); return false; }
        catch { return true; }
    }
}
