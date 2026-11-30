using System.IO.Compression;
using System.Text.Json;
using Mordor.Core;
using Mordor.Core.Storage;
using Mordor.Core.Storage.Binary;
using Mordor.Core.Storage.Log;
using Mordor.Core.Storage.Tool;
using static SaveToolCheck.Checks;

namespace SaveToolCheck;

/// <summary>
/// The editor's library (docs/SAVE_TOOL.md, "The editor") on a 0.2 world made by the game's writers
/// (<see cref="EditorWorld"/>), with the FixtureGame's tables: each edit saved, then read back through
/// the game's own loaders (the character by <see cref="Character.FromSaveText"/> on its replayed log,
/// the world's files by SharedMap, DungeonState, StoreStock, Confinement, Librarian, HallRecords,
/// Guildmasters and GuildLog's loads): the value changed and nothing else, one record with cause
/// "edited in Save Tool" and the parts edited as its detail, the event backup taken first and holding the
/// world as it was; the game's rules refusing what it would not have, with nothing written; held-back
/// characters, a read-only world and a lock honoured; delete (a corrupt file too), a 0.1 character upgraded, the original's saves imported, mods and backups.
/// </summary>
internal static class EditorChecks
{
    private static readonly DateTime Now = new(2026, 11, 28, 13, 0, 0, DateTimeKind.Utc);

    /// <summary>The options; the backups (step 8's) go a second on from the clock's when a name is taken, so their names never meet.</summary>
    public static ToolOptions Options(bool readOnly = false) => new()
    {
        By = "Save Tool test",
        Clock = () => Now,
        ReadOnly = readOnly,
    };

    private static ToolWorld Open(EditorWorld ew, ToolGameData data, bool readOnly = false)
    {
        var w = ToolWorld.Open(ew.Dir, Options(readOnly));
        w.GameData = data;
        return w;
    }

    private static int Backups(string dir) => Directory.Exists(new SaveFolder(dir).BackupsDir) ? Directory.GetFiles(new SaveFolder(dir).BackupsDir, "*.zip").Length : 0;

    /// <summary>The backups' file names now.</summary>
    private static HashSet<string> BackupNames(string dir) => Directory.Exists(new SaveFolder(dir).BackupsDir)
        ? Directory.GetFiles(new SaveFolder(dir).BackupsDir, "*.zip").Select(p => Path.GetFileName(p)!).ToHashSet(StringComparer.Ordinal) : new HashSet<string>(StringComparer.Ordinal);

    /// <summary>The character as the game loads it from its log now: the replayed state, through the game's loader.</summary>
    private static (Character Ch, JObject State, LogReadResult Log) Reread(EditorWorld ew, string name)
    {
        var read = LogReader.Read(File.ReadAllBytes(ew.LogPath(name)), ew.Id(name));
        return (Character.FromSaveText(read.State!.ToText(false), ew.LogPath(name)), read.State!, read);
    }

    /// <summary>The stored members that differ between two states.</summary>
    private static string Diff(JObject a, JObject b) =>
        string.Join(" ", a.Members.Keys.Concat(b.Members.Keys).Distinct().Where(k => a[k] is JNode x ? b[k] is not JNode y || !x.DeepEquals(y) : b[k] != null).Order(StringComparer.Ordinal));

    private static (string Cause, string Detail) LastRecord(EditorWorld ew, string name)
    {
        using var doc = JsonDocument.Parse(File.ReadAllLines(ew.LogPath(name))[^1]);
        var r = doc.RootElement;
        return (r.GetProperty("cause").GetString()!, r.TryGetProperty("detail", out var d) ? d.GetString()! : "");
    }

    /// <summary>Every world file's bytes, by path, to show what an edit left alone.</summary>
    private static Dictionary<string, string> WorldBytes(string dir)
    {
        var f = new SaveFolder(dir);
        return Directory.GetFiles(f.WorldDir, "*", SearchOption.AllDirectories).Where(p => !p.EndsWith(SaveFolder.PreviousSuffix, StringComparison.Ordinal))
            .ToDictionary(p => Path.GetRelativePath(dir, p).Replace('\\', '/'), p => Convert.ToHexString(File.ReadAllBytes(p)));
    }

    private static string Changed(Dictionary<string, string> before, Dictionary<string, string> after) =>
        string.Join(" ", before.Keys.Concat(after.Keys).Distinct().Where(k => !before.TryGetValue(k, out var b) || !after.TryGetValue(k, out var a) || a != b).Order(StringComparer.Ordinal));

    /// <summary>A character edit: saved, its backup checked to be the world before it, and the record's cause and detail checked.</summary>
    private static bool Saved(string what, EditorWorld ew, string name, Func<ToolWorld, EditResult> edit, string detail, ToolGameData data)
    {
        byte[] logBefore = File.ReadAllBytes(ew.LogPath(name));
        int lines = File.ReadAllLines(ew.LogPath(name)).Length;
        var zipsBefore = BackupNames(ew.Dir);
        EditResult r;
        using (var w = Open(ew, data)) r = edit(w);
        if (!True($"{what}: saved", r.Ok, r.Text)) return false;
        Check($"...one record appended", File.ReadAllLines(ew.LogPath(name)).Length, lines + 1);
        Check($"...cause \"edited in Save Tool\", detail \"{detail}\"", LastRecord(ew, name), ("edited in Save Tool", detail));
        True("...after one event backup, a new zip (step 8 keeps the last 10 of each kind)", r.Backup != null && File.Exists(r.Backup) && !zipsBefore.Contains(Path.GetFileName(r.Backup)), r.Backup ?? "none");
        if (r.Backup != null)
            using (var zip = ZipFile.OpenRead(r.Backup))
            using (var s = zip.GetEntry($"characters/{ew.Id(name)}.jsonl")!.Open())
            {
                var m = new MemoryStream();
                s.CopyTo(m);
                Check("...which holds the log as it was before the edit", Convert.ToHexString(m.ToArray()), Convert.ToHexString(logBefore));
            }
        return true;
    }

    private static void Refused(string what, EditorWorld ew, Func<ToolWorld, EditResult> edit, string contains, ToolGameData? data)
    {
        var logs = Directory.GetFiles(Path.Combine(ew.Dir, SaveFolder.CharactersName)).ToDictionary(p => p, p => new FileInfo(p).Length);
        var world = WorldBytes(ew.Dir);
        int backups = Backups(ew.Dir);
        EditResult r;
        using (var w = ToolWorld.Open(ew.Dir, Options()))
        {
            w.GameData = data;
            r = edit(w);
        }
        True($"{what}: refused", !r.Ok && r.Text.Contains(contains, StringComparison.Ordinal), r.Ok ? "it was saved" : r.Text);
        bool same = Directory.GetFiles(Path.Combine(ew.Dir, SaveFolder.CharactersName)).ToDictionary(p => p, p => new FileInfo(p).Length).SequenceEqual(logs)
                    && Changed(world, WorldBytes(ew.Dir)) == "" && Backups(ew.Dir) == backups;
        True("...nothing written, no backup taken", same);
    }

    public static void Run(string scratch)
    {
        Section("the editor's library: characters and the world edited, read back by the game's loaders (Mordor.Core Storage/Tool)");
        string game = Game(scratch);
        var data = ToolGameData.Load(game);
        Check("the game data read from the game folder: items, monsters, spells, levels", (data.Items.Count > 10, data.Monsters.Count > 10, data.Spells.Count > 0, data.Floors.Count), (true, true, true, 3));
        var ew = EditorWorld.Make(Path.Combine(scratch, "editor-world"), game);
        var floor = data.Level(1)!;
        string mira = ew.Id("Mira");

        // ---- the draft
        using (var w = Open(ew, data))
        {
            var d = w.Draft(mira, out string? why);
            True("Mira's draft, read by the game's loader", d != null, why);
            if (d == null) return;
            Check("...her stats, gold, level and place as saved", (string.Join(",", d.Stats), d.GoldOnHand, d.Guilds[0].Level, d.DungeonLevel, d.X, d.Y), ("12,13,11,14,10,15", 1500m, 3, 1, 2, 2));
            Check("...her worn dagger, poison, paralysis and companion", (d.Pack[1]?.Equipped, d.Poisoned, d.ParalysisLevel, d.Companions[0]?.MonsterId), ((bool?)true, true, 3, (short?)1));
            w.GameData = null;
            True("no game data: no draft, and the box says to choose the game folder", w.Draft(mira, out why) == null && why!.Contains("game folder"), why);
        }

        // ---- gold, stats, both
        var (before, beforeState, _) = Reread(ew, "Mira");
        if (Saved("gold on hand 2,500.5", ew, "Mira", w => { var d = w.Draft(mira, out _)!; d.GoldOnHand = 2500.5m; return w.SaveCharacter(d); }, "gold", data))
        {
            var (after, afterState, log) = Reread(ew, "Mira");
            Check("...read back through the game's loader: 2,500.5 on hand, the bank as it was", (after.GoldOnHand.ToDecimal(), after.GoldInBank.ToDecimal()), (2500.5m, before.GoldInBank.ToDecimal()));
            Check("...and nothing else in the character changed", Diff(beforeState, afterState), "GoldOnHand GoldOnHandExact");
            Check("...the log replays, every hash checked", log.Ok, true);
            beforeState = afterState;
        }
        if (Saved("Intelligence 15 and Dexterity 20", ew, "Mira", w => { var d = w.Draft(mira, out _)!; d.Stats[1] = 15; d.Stats[5] = 20; return w.SaveCharacter(d); }, "stats", data))
        {
            var (after, afterState, _) = Reread(ew, "Mira");
            Check("...read back: the stats", string.Join(",", after.Stats), "12,15,11,14,10,20");
            Check("...and nothing else changed", Diff(beforeState, afterState), "Stats");
            beforeState = afterState;
        }
        if (Saved("stats and gold together", ew, "Mira", w => { var d = w.Draft(mira, out _)!; d.Stats[0] = 13; d.GoldInBank = 99; return w.SaveCharacter(d); }, "stats, gold", data))
        {
            var (after, afterState, _) = Reread(ew, "Mira");
            Check("...read back: Strength 13, 99 in the bank", (after.Stats[0], after.GoldInBank.ToDecimal()), (13, 99m));
            Check("...and nothing else changed", Diff(beforeState, afterState), "GoldInBank Stats");
        }
        // the game world's rules are the player's to break (docs/SAVE_TOOL.md): a race's range is no refusal
        if (Saved("Strength 24 and Wisdom 4 for a Plainfolk (5 to 23): outside the race's range, saved all the same", ew, "Mira", w => { var d = w.Draft(mira, out _)!; d.Stats[0] = 24; d.Stats[2] = 4; return w.SaveCharacter(d); }, "stats", data))
            Check("...read back: Strength 24, Wisdom 4", (Reread(ew, "Mira").Ch.Stats[0], Reread(ew, "Mira").Ch.Stats[2]), (24, 4));
        Saved("...and put back (13, 11)", ew, "Mira", w => { var d = w.Draft(mira, out _)!; d.Stats[0] = 13; d.Stats[2] = 11; return w.SaveCharacter(d); }, "stats", data);
        Refused("gold past Currency", ew, w => { var d = w.Draft(mira, out _)!; d.GoldOnHand = 1e18m; return w.SaveCharacter(d); }, "Currency", data);
        Refused("nothing changed", ew, w => w.SaveCharacter(w.Draft(mira, out _)!), "Nothing was changed", data);

        // ---- guilds
        (_, beforeState, _) = Reread(ew, "Mira");
        if (Saved("Nomad level 5 and the Brawlers joined", ew, "Mira", w =>
            {
                var d = w.Draft(mira, out _)!;
                d.Guilds[0].Level = 5;
                d.Guilds.Add(new GuildMembership { Guild = "Brawler", Level = 1 });
                return w.SaveCharacter(d);
            }, "guilds", data))
        {
            var (after, afterState, _) = Reread(ew, "Mira");
            Check("...read back: Nomad 5 (active), Brawler 1", string.Join(" ", after.Guilds.Select(g => $"{g.Guild}{g.Level}")), "Nomad5 Brawler1");
            Check("...and nothing else changed", Diff(beforeState, afterState), "Guilds");
        }
        Refused("guild level 0", ew, w => { var d = w.Draft(mira, out _)!; d.Guilds[0].Level = 0; return w.SaveCharacter(d); }, "Nomad level 0 is outside the guild's levels", data);
        Refused("a guild that is not in MDATA1", ew, w => { var d = w.Draft(mira, out _)!; d.Guilds.Add(new GuildMembership { Guild = "Astronaut", Level = 1 }); return w.SaveCharacter(d); }, "Astronaut", data);
        if (Saved("a Tallkin joining the Chanters, whose race mask does not take one: saved all the same", ew, "Tobin", w => { var d = w.Draft(ew.Id("Tobin"), out _)!; d.Guilds.Add(new GuildMembership { Guild = "Chanter", Level = 1 }); return w.SaveCharacter(d); }, "guilds", data))
            Check("...read back: a Chanter", Reread(ew, "Tobin").Ch.Guilds.Any(g => g.Guild == "Chanter"), true);
        // race and alignment: any MDATA1 race, any alignment, whatever the guilds say
        string otherRace = RaceData.All.First(r => r.Name != Reread(ew, "Tobin").Ch.Race).Name;
        var tobinWas = Reread(ew, "Tobin");
        var otherAlignment = tobinWas.Ch.Alignment == Alignment.Evil ? Alignment.Good : Alignment.Evil;
        if (Saved($"Tobin made a {otherRace}, {otherAlignment}", ew, "Tobin", w => { var d = w.Draft(ew.Id("Tobin"), out _)!; d.Race = otherRace; d.Alignment = otherAlignment; return w.SaveCharacter(d); }, "race, alignment", data))
        {
            var (after, afterState, _) = Reread(ew, "Tobin");
            Check("...read back: the race and the alignment", (after.Race, after.Alignment), (otherRace, otherAlignment));
            Check("...and nothing else changed", Diff(tobinWas.State, afterState), "Alignment Race");
        }
        Refused("a race not in MDATA1", ew, w => { var d = w.Draft(ew.Id("Tobin"), out _)!; d.Race = "Elf"; return w.SaveCharacter(d); }, "no race \"Elf\" in MDATA1", data);
        Refused("no guild at all", ew, w => { var d = w.Draft(mira, out _)!; d.Guilds.Clear(); return w.SaveCharacter(d); }, "at least one guild", data);

        // ---- pack and bank
        var sword = data.Items.First(i => i.Name == "Test Sword");
        (_, beforeState, _) = Reread(ew, "Mira");
        if (Saved("a Good Test Sword put in pack slot 5", ew, "Mira", w => { var d = w.Draft(mira, out _)!; d.Pack[5] = CharacterDraft.NewSlot(sword, ItemAlignment.Good); return w.SaveCharacter(d); }, "pack", data))
        {
            var (after, afterState, _) = Reread(ew, "Mira");
            var s = after.Pack[5];
            Check("...read back: the sword, Good, unworn, fully known", (s?.ItemId, s?.Alignment, s?.Equipped, s?.Known), ((short?)sword.Id, (ItemAlignment?)ItemAlignment.Good, (bool?)false, (IdLevel?)IdLevel.All));
            Check("...the worn dagger and the tonic where they were", (after.Pack[1]?.ItemId, after.Pack[1]?.Equipped, after.Pack[2]?.ItemId), ((short?)1, (bool?)true, (short?)11));
            Check("...and nothing else changed", Diff(beforeState, afterState), "Pack");
        }
        if (Saved("an unaligned Test Sword, which MDATA3 does not allow: saved all the same", ew, "Mira", w => { var d = w.Draft(mira, out _)!; d.Pack[6] = CharacterDraft.NewSlot(sword, ItemAlignment.Unaligned); return w.SaveCharacter(d); }, "pack", data))
            Check("...read back: the sword, Unaligned", (Reread(ew, "Mira").Ch.Pack[6]?.ItemId, Reread(ew, "Mira").Ch.Pack[6]?.Alignment), ((short?)sword.Id, (ItemAlignment?)ItemAlignment.Unaligned));
        Refused("an item that is not in MDATA3", ew, w => { var d = w.Draft(mira, out _)!; d.Pack[6] = new InventorySlot { ItemId = 999 }; return w.SaveCharacter(d); }, "no item 999 in MDATA3", data);
        Refused("the hands changed", ew, w => { var d = w.Draft(mira, out _)!; d.Pack[0] = CharacterDraft.NewSlot(sword, ItemAlignment.Good); return w.SaveCharacter(d); }, "hands", data);
        if (Saved("an item put in worn: saved all the same", ew, "Mira", w => { var d = w.Draft(mira, out _)!; var s = CharacterDraft.NewSlot(sword, ItemAlignment.Good); s.Equipped = true; d.Pack[7] = s; return w.SaveCharacter(d); }, "pack", data))
            Check("...read back: worn", Reread(ew, "Mira").Ch.Pack[7]?.Equipped, (bool?)true);
        if (Saved("the worn dagger taken out: saved all the same", ew, "Mira", w => { var d = w.Draft(mira, out _)!; d.Pack[1] = null; return w.SaveCharacter(d); }, "pack", data))
            Check("...read back: slot 1 empty", (int)(Reread(ew, "Mira").Ch.Pack[1]?.ItemId ?? 0), 0);
        (_, beforeState, _) = Reread(ew, "Mira");
        if (Saved("the bank's cap withdrawn and a sword deposited", ew, "Mira", w =>
            {
                var d = w.Draft(mira, out _)!;
                d.Bank[0] = new InventorySlot();
                int hole = d.BankHole();
                d.Bank[hole] = CharacterDraft.NewSlot(sword, ItemAlignment.Evil);
                return w.SaveCharacter(d);
            }, "bank", data))
        {
            var (after, afterState, _) = Reread(ew, "Mira");
            Check("...read back: the sword in the first hole, where the cap was", (after.Bank.Count, after.Bank[0].ItemId, after.Bank[0].Alignment), (1, sword.Id, ItemAlignment.Evil));
            Check("...and nothing else changed", Diff(beforeState, afterState), "Bank");
        }
        Refused("a bank of 41", ew, w => { var d = w.Draft(mira, out _)!; while (d.Bank.Count < 41) d.Bank.Add(CharacterDraft.NewSlot(sword, ItemAlignment.Good)); return w.SaveCharacter(d); }, "holds 40 items at most", data);

        // ---- location
        var open = Enumerable.Range(0, floor.Width * floor.Height).Select(i => (X: i % floor.Width, Y: i / floor.Width))
            .First(p => !floor.Has(p.X, p.Y, Floor.ROCK) && p.X != 2 && p.Y != 2 && floor.AreaIdAt(p.X, p.Y) != floor.AreaIdAt(2, 2));
        var rock = Enumerable.Range(0, floor.Width * floor.Height).Select(i => (X: i % floor.Width, Y: i / floor.Width)).First(p => floor.Has(p.X, p.Y, Floor.ROCK));
        (_, beforeState, _) = Reread(ew, "Mira");
        if (Saved($"moved to ({open.X}, {open.Y}) on level 1, facing East", ew, "Mira", w => { var d = w.Draft(mira, out _)!; (d.X, d.Y, d.Facing) = (open.X, open.Y, 2); return w.SaveCharacter(d); }, "location", data))
        {
            var (after, afterState, _) = Reread(ew, "Mira");
            Check("...read back: the square, the facing, and the area the square is in (MDATA11)", (after.DungeonLevel, after.X, after.Y, after.Facing, after.Area), (1, open.X, open.Y, 2, (int?)floor.AreaIdAt(open.X, open.Y)));
            Check("...and nothing else changed", Diff(beforeState, afterState), "Area Facing X Y");
        }
        Refused("level 9 (MDATA11 has 3)", ew, w => { var d = w.Draft(mira, out _)!; d.DungeonLevel = 9; return w.SaveCharacter(d); }, "MDATA11 has levels 1 to 3", data);
        Refused("a square outside the level", ew, w => { var d = w.Draft(mira, out _)!; d.X = floor.Width; return w.SaveCharacter(d); }, "is outside level 1", data);
        if (Saved("a square of solid rock: saved all the same", ew, "Mira", w => { var d = w.Draft(mira, out _)!; (d.X, d.Y) = rock; return w.SaveCharacter(d); }, "location", data))
            Check("...read back: on the rock", (Reread(ew, "Mira").Ch.X, Reread(ew, "Mira").Ch.Y), rock);
        Saved("...and moved back", ew, "Mira", w => { var d = w.Draft(mira, out _)!; (d.X, d.Y) = open; return w.SaveCharacter(d); }, "location", data);
        if (Saved("Tobin's facing turned in town", ew, "Tobin", w => { var d = w.Draft(ew.Id("Tobin"), out _)!; d.Facing = 3; return w.SaveCharacter(d); }, "location", data))
            Check("...read back: in town, the area -1, as the game keeps it there", (Reread(ew, "Tobin").Ch.DungeonLevel, Reread(ew, "Tobin").Ch.Area, Reread(ew, "Tobin").Ch.Facing), (0, (int?)-1, 3));

        // ---- ailments
        (_, beforeState, _) = Reread(ew, "Mira");
        if (Saved("poison cured and the paralysis lifted", ew, "Mira", w => { var d = w.Draft(mira, out _)!; d.Poisoned = false; d.PoisonLevel = 0; d.ParalysisLevel = 0; return w.SaveCharacter(d); }, "ailments", data))
        {
            var (after, afterState, _) = Reread(ew, "Mira");
            Check("...read back: not poisoned, level 0, not paralysed", (after.Poisoned, after.PoisonLevel, after.ParalysisLevel), (false, 0, 0));
            Check("...and nothing else changed (ADShift kept, as the city gate keeps it)", Diff(beforeState, afterState), "ParalysisLevel PoisonLevel Poisoned");
        }
        if (Saved("a poison level without poison, and paralysis put on: saved all the same", ew, "Mira", w => { var d = w.Draft(mira, out _)!; d.PoisonLevel = 3; d.ParalysisLevel = 4; return w.SaveCharacter(d); }, "ailments", data))
            Check("...read back: not poisoned at level 3, paralysis 4", (Reread(ew, "Mira").Ch.Poisoned, Reread(ew, "Mira").Ch.PoisonLevel, Reread(ew, "Mira").Ch.ParalysisLevel), (false, 3, 4));

        // ---- alive, dead, stone
        string tobin = ew.Id("Tobin");
        if (Saved("Tobin killed", ew, "Tobin", w => { var d = w.Draft(tobin, out _)!; d.Life = Life.Dead; return w.SaveCharacter(d); }, "state", data))
        {
            var t = Reread(ew, "Tobin").Ch;
            Check("...read back: dead, no hits, an ordinary death, not stone", (t.IsDead, t.CurHits, t.CauseOfDeath, t.Stoned), (true, 0, Rules.DeathOrdinary, false));
        }
        if (Saved("Tobin turned to stone", ew, "Tobin", w => { var d = w.Draft(tobin, out _)!; d.Life = Life.Stone; return w.SaveCharacter(d); }, "state", data))
        {
            var t = Reread(ew, "Tobin").Ch;
            Check("...read back: stone, dead, the cause Stoned", (t.Stoned, t.IsDead, t.CauseOfDeath), (true, true, Rules.DeathStoned));
        }
        // Mira carrying his body (the raw JSON), then Tobin raised: she puts it down, a record in her own log
        Saved("Mira made to carry Tobin's body (the raw JSON)", ew, "Mira", w => { string raw = w.RawText(mira)!; return w.SaveRaw(mira, "{\"CarryingCharacterId\": \"" + tobin + "\"," + raw.TrimStart()[1..]); }, "raw JSON: CarryingCharacterId", data);
        using (var w = Open(ew, data))
        {
            var d = w.Draft(tobin, out _)!;
            d.Life = Life.Alive;
            Check("the raise's confirmation: the state, the hits, and Mira putting the body down",
                  string.Join("|", w.CharacterChanges(d, out _) ?? new List<string>()),
                  $"State: Stone → Alive|Hits: 0 → {Reread(ew, "Tobin").Ch.MaxHits}|Mira puts the body down");
        }
        int miraLines = File.ReadAllLines(ew.LogPath("Mira")).Length;
        if (Saved("Tobin raised", ew, "Tobin", w => { var d = w.Draft(tobin, out _)!; d.Life = Life.Alive; return w.SaveCharacter(d); }, "state", data))
        {
            var t = Reread(ew, "Tobin").Ch;
            Check("...read back: alive, not stone, every hit back, the cause cleared", (t.IsDead, t.Stoned, t.CurHits == t.MaxHits, t.CauseOfDeath), (false, false, true, Rules.DeathOrdinary));
            var (m, mState, _) = Reread(ew, "Mira");
            Check("...Mira put the body down: one record in her log, no CarryingCharacterId",
                  (File.ReadAllLines(ew.LogPath("Mira")).Length, LastRecord(ew, "Mira").Detail, mState["CarryingCharacterId"] == null),
                  (miraLines + 1, "put down Tobin (raised in Save Tool)", true));
        }

        // ---- companions
        var bat = data.Monsters.First(m => m.Name == "Fixture Bat");
        (_, beforeState, _) = Reread(ew, "Mira");
        if (Saved("a Fixture Bat added, the goblin's hits set to 6", ew, "Mira", w =>
            {
                var d = w.Draft(mira, out _)!;
                d.Companions[0]!.Hits = 6;
                d.Companions[1] = CharacterDraft.NewCompanion(bat, bat.Ref, ItemAlignment.Evil);
                return w.SaveCharacter(d);
            }, "companions", data))
        {
            var (after, afterState, _) = Reread(ew, "Mira");
            var b = after.Companions[1];
            Check("...read back: the bat as the Confinement sells one", (b?.Ref, b?.MonsterId, b?.Hits, b?.MaxHits, b?.BindingLevel, b?.Alignment),
                  ((int?)bat.Ref, (short?)bat.Id, (int?)bat.Hits, (int?)bat.Hits, (int?)Confinement.BoughtBinding(bat), (ItemAlignment?)ItemAlignment.Evil));
            Check("...the goblin at 6 hits", after.Companions[0]?.Hits, 6);
            Check("...and nothing else changed", Diff(beforeState, afterState), "Companions");
        }
        if (Saved("a companion past its most hits, with a binding the game never gives: saved all the same", ew, "Mira", w => { var d = w.Draft(mira, out _)!; d.Companions[0]!.Hits = 99; d.Companions[0]!.BindingLevel = 50; return w.SaveCharacter(d); }, "companions", data))
            Check("...read back: 99 hits, binding 50", (Reread(ew, "Mira").Ch.Companions[0]?.Hits, Reread(ew, "Mira").Ch.Companions[0]?.BindingLevel), ((int?)99, (int?)50));
        Refused("a companion whose creature is not in MDATA5", ew, w => { var d = w.Draft(mira, out _)!; d.Companions[2] = CharacterDraft.NewCompanion(bat, 9999, ItemAlignment.Evil); return w.SaveCharacter(d); }, "no monster 9999 in MDATA5", data);
        if (Saved("the goblin let go", ew, "Mira", w => { var d = w.Draft(mira, out _)!; d.Companions[0] = null; return w.SaveCharacter(d); }, "companions", data))
            Check("...read back: slot 1 empty, the bat still in slot 2", (Reread(ew, "Mira").Ch.Companions[0] == null, Reread(ew, "Mira").Ch.Companions[1]?.MonsterId), (true, (short?)bat.Id));

        // ---- the raw JSON
        using (var w = Open(ew, data))
            Check("the raw JSON's confirmation: each changed field, old and new, nothing written", string.Join("|", w.RawChanges(mira, w.RawText(mira)!.Replace("\"Kills\": 0", "\"Kills\": 5"), out _) ?? new List<string>()), "Kills: 0 → 5");
        (_, beforeState, _) = Reread(ew, "Mira");
        if (Saved("the raw JSON: Kills 5", ew, "Mira", w =>
            {
                string text = w.RawText(mira)!;
                return w.SaveRaw(mira, text.Replace("\"Kills\": 0", "\"Kills\": 5"));
            }, "raw JSON: Kills", data))
        {
            var (after, afterState, _) = Reread(ew, "Mira");
            Check("...read back: 5 kills", after.Kills, 5);
            Check("...and nothing else changed", Diff(beforeState, afterState), "Kills");
        }
        Refused("the raw JSON: not JSON", ew, w => w.SaveRaw(mira, "{\"Kills\": "), "not a character", data);
        Refused("the raw JSON: an array", ew, w => w.SaveRaw(mira, "[1,2]"), "not one JSON object", data);
        Refused("the raw JSON: the name changed", ew, w => w.SaveRaw(mira, w.RawText(mira)!.Replace("\"Mira\"", "\"Myra\"")), "Name box", data);
        Refused("the raw JSON: a race not in MDATA1 (the game's loader)", ew, w => w.SaveRaw(mira, w.RawText(mira)!.Replace("\"Plainfolk\"", "\"Elf\"")), "game would not load", data);
        Refused("the raw JSON: a field of the wrong kind", ew, w => w.SaveRaw(mira, w.RawText(mira)!.Replace("\"Kills\": 5", "\"Kills\": \"many\"")), "game would not load", data);
        if (Saved("the raw JSON: Strength 40, past the race's range: saved all the same", ew, "Mira", w => w.SaveRaw(mira, w.RawText(mira)!.Replace("\"Stats\": [13,", "\"Stats\": [40,")), "raw JSON: Stats", data))
            Check("...read back: Strength 40", Reread(ew, "Mira").Ch.Stats[0], 40);
        Refused("the raw JSON: the editor's refusals too (a guild not in MDATA1)", ew, w => w.SaveRaw(mira, w.RawText(mira)!.Replace("\"Nomad\"", "\"Astronaut\"")), "Astronaut", data);
        Refused("the raw JSON unchanged", ew, w => w.SaveRaw(mira, w.RawText(mira)!), "Nothing was changed", data);

        // ---- held back, read-only, the lock, no game data, a log changed meanwhile
        Refused("a 0.1 character's file edited", ew, w => w.SaveRaw("kaizen.json", "{\"Name\":\"Old Bran\"}"), "Upgrade it first", data);
        Refused("a 0.1 character upgraded under a name another has, ignoring case (TOBIN, Tobin)", ew, w => w.Upgrade("TOBIN.json"), "That name is taken", data);
        Refused("...or under a name the rules refuse", ew, w => w.Upgrade("TOBIN.json", "To|bin"), NameRules.Box(NameProblem.Bar).Text, data);
        Refused("no game data chosen", ew, w => { var d = new Func<CharacterDraft>(() => { w.GameData = data; var x = w.Draft(mira, out _)!; w.GameData = null; return x; })(); d.GoldOnHand = 7; return w.SaveCharacter(d); }, "choose the game folder", data);
        using (var w = Open(ew, data, readOnly: true))
        {
            var d = w.Draft(mira, out _)!;
            d.GoldOnHand = 7;
            Check("a world opened read-only: refused", w.SaveCharacter(d).Title, "Read-only");
        }
        var was = WorldLock.IsRunning;
        try
        {
            File.WriteAllText(new SaveFolder(ew.Dir).LockFile, JsonSerializer.Serialize(new WorldLock.Holder(434343, Environment.MachineName, DateTime.UtcNow, DateTime.UtcNow)));
            WorldLock.IsRunning = (pid, _) => pid == 434343;
            Refused("a world a game has open (world.lock): every edit", ew, w => { var d = w.Draft(mira, out _)!; d.GoldOnHand = 7; return w.SaveCharacter(d); }, "read-only", data);
            Refused("...a world file's edit too", ew, w => w.ClearRoom(1, 5), "read-only", data);
            Check("...the game's lock left as it was", WorldLock.Read(ew.Dir)?.Pid, 434343);
        }
        finally
        {
            WorldLock.IsRunning = was;
            File.Delete(new SaveFolder(ew.Dir).LockFile);
        }
        using (var w = Open(ew, data))
        {
            var d = w.Draft(mira, out _)!;
            var log = CharacterLog.Open(ew.LogPath("Mira")).Log!;
            log.Append((JObject)JNode.Parse(log.State.ToText(false).Replace("\"Kills\":5", "\"Kills\":6")), "fight won");
            d.GoldOnHand = 8;
            var r = w.SaveCharacter(d);
            True("a log the game wrote to since the world was opened: refused", !r.Ok && r.Text.Contains("changed since"), r.Text);
        }

        WorldEdits(ew, data);
        DeleteAndUpgrade(scratch, ew, data, game);
    }

    private static void WorldEdits(EditorWorld ew, ToolGameData data)
    {
        var f = new SaveFolder(ew.Dir);
        void Edited(string what, Func<ToolWorld, EditResult> edit, string file)
        {
            var before = WorldBytes(ew.Dir);
            var zipsBefore = BackupNames(ew.Dir);
            EditResult r;
            using (var w = Open(ew, data)) r = edit(w);
            if (!True(what + ": saved", r.Ok, r.Text)) return;
            True("...after one event backup, a new zip (step 8 keeps the last 10 of each kind)", r.Backup != null && File.Exists(r.Backup) && !zipsBefore.Contains(Path.GetFileName(r.Backup)), r.Backup ?? "none");
            Check("...only its own file written", Changed(before, WorldBytes(ew.Dir)), file);
            True("...the file before kept as .prev, as the game writes", File.Exists(Path.Combine(ew.Dir, file) + SaveFolder.PreviousSuffix));
        }

        // parties
        Edited("Tobin's party: Pell", w => w.SetParty(ew.Id("Tobin"), new[] { ew.Id("Pell") }), "world/parties.bin");
        var parties = WorldFiles.Read(f.PartiesFile, PartiesCodec.Decode, () => new(), "parties", out _);
        Check("...read back: Mira's party as it was, and Tobin's with Pell", string.Join(" ", parties.Select(p => p.Key + ":" + string.Join(",", p.Value))), $"{ew.Id("Mira")}:{ew.Id("Tobin")} {ew.Id("Tobin")}:{ew.Id("Pell")}".Split(' ').Order(StringComparer.Ordinal).Aggregate((a, b) => a + " " + b));
        Refused("a party of four besides its leader", ew, w => w.SetParty(ew.Id("Mira"), new[] { ew.Id("Tobin"), ew.Id("Pell"), ew.Id("Tobin"), ew.Id("Pell") }), "at most 3", data);
        Refused("a member who is no character", ew, w => w.SetParty(ew.Id("Mira"), new[] { "zzzzzzzzzzzz" }), "no character zzzzzzzzzzzz", data);
        Refused("the leader as a member", ew, w => w.SetParty(ew.Id("Mira"), new[] { ew.Id("Mira") }), "not also a member", data);
        Edited("Tobin's party forgotten", w => w.ForgetParty(ew.Id("Tobin")), "world/parties.bin");
        Check("...read back: only Mira's left", WorldFiles.Read(f.PartiesFile, PartiesCodec.Decode, () => new(), "parties", out _).Keys.Single(), ew.Id("Mira"));

        // the automap
        var floor = data.Level(1)!;
        int width = floor.Width;
        Edited("the automap's square (2, 2) on level 1 cleared", w => w.ClearAutomapSquare(1, 2, 2), "world/automap/01.bin");
        var map = SharedMap.Load(ew.Dir);
        Check("...read back by the game: (2, 2) forgotten, (3, 2) and (2, 3) still explored, (3, 2)'s wall and stairs kept",
              (map.Explored[1].Contains(2 * width + 2), map.Explored[1].Contains(2 * width + 3), map.Explored[1].Contains(3 * width + 2), map.Recorded(1, 2, 2, width, Floor.WALL_NORTH), map.Recorded(1, 3, 2, width, Floor.WALL_EAST), map.Knows(1, 3, 2, width, Floor.STAIRS_UP)),
              (false, true, true, false, true, true));
        Refused("a square outside the level", ew, w => w.ClearAutomapSquare(1, width, 0), "outside level 1", data);
        Refused("a square with nothing recorded", ew, w => w.ClearAutomapSquare(1, 9, 9), "holds nothing", data);
        Edited("the automap of level 1 cleared", w => w.ClearAutomapLevel(1), "world/automap/01.bin");
        map = SharedMap.Load(ew.Dir);
        Check("...read back by the game: nothing of level 1, its file still there", (map.HasRecordFor(1), map.Explored.ContainsKey(1), map.Noticed.Count, File.Exists(f.AutomapLevelFile(1))), (false, false, 0, true));
        Refused("clearing an empty level again", ew, w => w.ClearAutomapLevel(1), "empty already", data);

        // rooms
        Edited("room 3 of level 1 cleared", w => w.ClearRoom(1, 3), "world/dungeon/01.bin");
        var dungeon = DungeonState.Load(ew.Dir);
        Check("...read back by the game: room 3 as never visited, room 5's gold kept, the tally kept", (dungeon.Rooms.ContainsKey("1:3"), dungeon.LoadRoom(1, 5).Gold, dungeon.Tally[1]), (false, 50m, 4));
        Refused("a room with no record", ew, w => w.ClearRoom(1, 9), "no record of room 9", data);

        // the store
        var sword = data.Items.First(i => i.Name == "Test Sword");
        Edited("five Neutral Test Swords on the shelf", w => w.SetStoreCount(sword.Id, ItemAlignment.Neutral, 5), "world/store.bin");
        var store = StoreStock.Load(ew.Dir);
        Check("...read back by the game: five Neutral, the two Good and the dagger as they were", (store.Count(sword.Id, ItemAlignment.Neutral), store.Count(sword.Id, ItemAlignment.Good), store.Count(1, ItemAlignment.Unaligned)), (5, 2, 1));
        // the game world's rules are the player's to break (docs/SAVE_TOOL.md): the nine a sale stops at, MDATA3's alignments
        Edited("ten Good Test Swords, past the nine a sale stops adding at: saved all the same", w => w.SetStoreCount(sword.Id, ItemAlignment.Good, 10), "world/store.bin");
        Check("...read back by the game: ten", StoreStock.Load(ew.Dir).Count(sword.Id, ItemAlignment.Good), 10);
        Edited("an Unaligned Test Sword, which MDATA3 does not give it: saved all the same", w => w.SetStoreCount(sword.Id, ItemAlignment.Unaligned, 1), "world/store.bin");
        Check("...read back by the game: one Unaligned", StoreStock.Load(ew.Dir).Count(sword.Id, ItemAlignment.Unaligned), 1);
        Refused("a count below 0", ew, w => w.SetStoreCount(sword.Id, ItemAlignment.Good, -1), "0 or more", data);
        Refused("an alignment that is none", ew, w => w.SetStoreCount(sword.Id, (ItemAlignment)7, 1), "not an alignment", data);
        Refused("an item that is not in MDATA3", ew, w => w.SetStoreCount(999, ItemAlignment.Unaligned, 1), "no item 999", data);
        Refused("the store with no game data", ew, w => w.SetStoreCount(sword.Id, ItemAlignment.Good, 1), "choose the game folder", null);

        // the pens
        var goblin = data.Monsters.First(m => m.Name == "Fixture Goblin");
        var bat = data.Monsters.First(m => m.Name == "Fixture Bat");
        Edited("four Evil Fixture Bats penned", w => w.SetPenCount(bat.Ref, ItemAlignment.Evil, 4), "world/confinement.bin");
        var pens = Confinement.Load(ew.Dir, data.Monsters);
        Check("...read back by the game: four bats, the two goblins as they were", (pens.Count(bat, ItemAlignment.Evil), pens.Count(goblin, ItemAlignment.Neutral)), (4, 2));
        // an Unaligned pen stays refused: the game moves it to the creature's own alignment when it loads (Confinement.RepairUnaligned)
        Refused("an unaligned pen", ew, w => w.SetPenCount(bat.Ref, ItemAlignment.Unaligned, 1), "moves an Unaligned pen", data);
        Edited("ten Evil Fixture Bats, past the nine a sale stops adding at: saved all the same", w => w.SetPenCount(bat.Ref, ItemAlignment.Evil, 10), "world/confinement.bin");
        Check("...read back by the game: ten", Confinement.Load(ew.Dir, data.Monsters).Count(bat, ItemAlignment.Evil), 10);
        Edited("a Good pen of goblins (penned Neutral before): saved", w => w.SetPenCount(goblin.Ref, ItemAlignment.Good, 1), "world/confinement.bin");
        Check("...read back by the game: one Good goblin", Confinement.Load(ew.Dir, data.Monsters).Count(goblin, ItemAlignment.Good), 1);
        Refused("a pen count below 0", ew, w => w.SetPenCount(bat.Ref, ItemAlignment.Evil, -1), "0 or more", data);
        Refused("a creature that is not in MDATA5", ew, w => w.SetPenCount(9999, ItemAlignment.Evil, 1), "no monster 9999", data);

        // the Library, the Hall, the guildmasters, the guild log
        Edited("the Library's record of the Test Sword forgotten", w => w.RemoveLibraryEntry("i:3"), "world/library.bin");
        var lib = Librarian.Store.Load(ew.Dir);
        Check("...read back by the game: the creature's record kept", (lib.Entries.ContainsKey("i:3"), lib.Entries.ContainsKey("mr:6")), (false, true));
        Refused("a Library record that is not there", ew, w => w.RemoveLibraryEntry("i:3"), "no record i:3", data);
        Edited("the Hall's Strength record put back", w => w.ResetHallRecord(HallRecords.Kind.Strength), "world/records.bin");
        var hall = HallRecords.Load(ew.Dir);
        Check("...read back by the game: Crashland's 14, as a new game has it", (hall.For(HallRecords.Kind.Strength).Holder, hall.For(HallRecords.Kind.Strength).Value.ToDecimal()), ("Crashland", 14m));
        int logLines = GuildLog.All(ew.Dir).Count;
        var before = WorldBytes(ew.Dir);
        using (var w = Open(ew, data))
        {
            var r = w.ResetGuildmaster(1);
            True("the Warriors' master put back to the seeded one", r.Ok, r.Text);
        }
        var gm = Guildmasters.Load(ew.Dir);
        Check("...read back by the game: Garth SliceMonger, level 56, no id", (gm.For(1).Name, gm.For(1).Level, gm.For(1).Id), (Guildmasters.Seeded[1].Name, Guildmasters.Seeded[1].Level, (string?)null));
        Check("...the Nomads still Mira's", gm.For(0).Id, ew.Id("Mira"));
        Check("...and the appointment noted in the guild log, as the game seeds a master", GuildLog.All(ew.Dir).Count, logLines + 1);
        Check("...the guildmasters and the guild log written, nothing else", Changed(before, WorldBytes(ew.Dir)), "world/guildlog.bin world/guildmasters.bin");
        Refused("a seeded master put back again", ew, w => w.ResetGuildmaster(2), "seeded master already", data);
        Edited("the guild log's first line removed", w => w.RemoveGuildLogEntry(0), "world/guildlog.bin");
        var log = GuildLog.All(ew.Dir);
        Check("...read back by the game: one fewer, the first now Old Bran's", (log.Count, log[0].Text), (logLines, "Old Bran was appointed GuildMaster."));

        // a world file changed on disk since the world was opened
        using (var w = Open(ew, data))
        {
            File.WriteAllBytes(f.StoreFile, StoreCodec.Encode(new StoreStock()));
            var r = w.SetStoreCount(sword.Id, ItemAlignment.Good, 3);
            True("a world file changed since the world was opened: refused", !r.Ok && r.Text.Contains("changed since"), r.Text);
        }
        // a damaged world file is not edited (nor set aside: the tool never moves it)
        byte[] lib0 = File.ReadAllBytes(f.LibraryFile);
        byte[] bad = (byte[])lib0.Clone();
        bad[^1] ^= 0x5A;
        File.WriteAllBytes(f.LibraryFile, bad);
        Refused("a world file that does not read", ew, w => w.RemoveLibraryEntry("mr:6"), "does not read", data);
        True("...and it is left where it is", File.Exists(f.LibraryFile));
        File.WriteAllBytes(f.LibraryFile, lib0);

        // mods and backups, read only
        using (var w = Open(ew, data))
        {
            var mods = w.ModFiles();
            Check("Mods: the Kaizen folder's file", string.Join(" ", mods.Select(m => $"{m.Mod}:{m.Path}")), "Kaizen:mods/Kaizen/kaizen.json");
            Check("...its text, as the mod wrote it", w.ModFileText("mods/Kaizen/kaizen.json"), "{\"Version\":2,\"Buffs\":{}}");
            var backups = w.BackupFiles();
            True("Backups: every backup taken, the newest first", backups.Count == Backups(ew.Dir) && backups.All(b => b.Kind == "edit") && backups[0].Taken >= backups[^1].Taken, $"{backups.Count}");
            var p = ToolWorld.PreviewBackup(backups[^1].Path);
            True("...a backup previewed: its characters, read from the zip", p.Error == null && p.Characters.Any(c => c.Name == "Mira" && c.StatusText == "OK"), p.Error);
        }

        // Restore (step 8's WorldBackups.Restore): the oldest backup put back whole, the world as it was kept first
        var worldNow = WorldBytes(ew.Dir);
        string oldest;
        byte[] libraryBefore;
        using (var w = Open(ew, data))
        {
            oldest = w.BackupFiles()[^1].Path;
            using (var z = ZipFile.OpenRead(oldest))
            using (var s = z.GetEntry("world/library.bin")!.Open())
            {
                var ms = new MemoryStream();
                s.CopyTo(ms);
                libraryBefore = ms.ToArray();
            }
            var restored = w.RestoreBackup(oldest);
            True("Backups: Restore puts the oldest backup back, after a before-restore backup", restored.Ok && Path.GetFileName(restored.Backup ?? "").StartsWith("before-restore-", StringComparison.Ordinal), restored.Text);
            Check("...the world's library as that backup held it", File.ReadAllBytes(f.LibraryFile).AsSpan().SequenceEqual(libraryBefore), true);
            using (var z = ZipFile.OpenRead(restored.Backup!))
                Check("...and the before-restore backup holds the world as it was", z.Entries.Count(e => e.FullName.StartsWith("world/", StringComparison.Ordinal)), worldNow.Count);
            var back = w.RestoreBackup(restored.Backup!);
            True("...which, restored in turn, brings the world back as it was before", back.Ok && WorldBytes(ew.Dir).OrderBy(kv => kv.Key).SequenceEqual(worldNow.OrderBy(kv => kv.Key)), back.Text);
        }
        using (var w = ToolWorld.Open(ew.Dir, Options(readOnly: true)))
            Check("...refused on a world open read-only", w.RestoreBackup(oldest).Title, "Read-only");
    }

    private static void DeleteAndUpgrade(string scratch, EditorWorld ew, ToolGameData data, string game)
    {
        var f = new SaveFolder(ew.Dir);
        string mira = ew.Id("Mira");
        int logLines = GuildLog.All(ew.Dir).Count;
        EditResult r;
        using (var w = Open(ew, data)) r = w.Delete(mira);
        True("Mira deleted", r.Ok, r.Text);
        True("...after a backup before-delete holding her log", r.Backup != null && Path.GetFileName(r.Backup).StartsWith("before-delete-", StringComparison.Ordinal)
             && ZipFile.OpenRead(r.Backup).GetEntry($"characters/{mira}.jsonl") != null);
        Check("...her log gone", File.Exists(ew.LogPath("Mira")), false);
        Check("...her roster slot blank, not removed (the game's record order)", string.Join(",", RosterCodec.Decode(File.ReadAllBytes(f.RosterFile)).Select(s => s == null ? "-" : s == ew.Id("Tobin") ? "Tobin" : s == ew.Id("Pell") ? "Pell" : s)), "-,Tobin,Pell,-");
        Check("...her party forgotten", PartiesCodec.Decode(File.ReadAllBytes(f.PartiesFile)).ContainsKey(mira), false);
        var gm = Guildmasters.Load(ew.Dir);
        Check("...the Nomads' seat seeded again, as the game's Delete does: Crashland", (gm.For(0).Name, gm.For(0).Id), (Guildmasters.Seeded[0].Name, (string?)null));
        Check("...with the guild log's line", GuildLog.All(ew.Dir).Count, logLines + 1);

        // a corrupt file is deleted too: removed after a backup, nothing read from it
        File.WriteAllText(Path.Combine(f.CharactersDir, "notes.txt"), "not a character");
        using (var w = Open(ew, data))
        {
            Check("notes.txt in characters/: corrupt", w.Find("notes.txt")?.StatusText, "Corrupt");
            r = w.Delete("notes.txt");
        }
        True("...deleted: the file gone, after a before-delete backup", r.Ok && !File.Exists(Path.Combine(f.CharactersDir, "notes.txt")) && Path.GetFileName(r.Backup ?? "").StartsWith("before-delete-", StringComparison.Ordinal), r.Text);

        // Upgrade (the owner's call, 2026-11-29): a 0.1 character's file made a 0.2 log in place
        Refused("upgrading with no game data", ew, w => w.Upgrade("kaizen.json"), "choose the game folder", null);
        byte[] branFile = File.ReadAllBytes(Path.Combine(f.CharactersDir, "kaizen.json"));
        // the Warriors held by "Old Bran" as a name only again (the world edits above seeded the seat), as a conversion leaves a kept master
        var masters = GuildmastersCodec.Decode(File.ReadAllBytes(f.GuildmastersFile));
        masters.Held[1] = new Guildmasters.Holder { Name = "Old Bran", Level = 70 };
        File.WriteAllBytes(f.GuildmastersFile, GuildmastersCodec.Encode(masters));
        Check("Old Bran's file named as the Kaizen mod's: the upgrade box's warning",
              Converter.SharedWarning("characters/kaizen.json"), "its file was shared with the Kaizen mod's file; its progress may have been overwritten");
        Check("...none for a file of another name", Converter.SharedWarning("TOBIN.json"), null);
        string bran;
        using (var w = Open(ew, data))
        {
            Check("Old Bran's own name will do: the box asks none", w.CheckName("kaizen.json", "Old Bran").Ok, true);
            r = w.Upgrade("kaizen.json");
            True("Old Bran upgraded", r.Ok && r.NewId != null && CharacterId.IsValid(r.NewId), r.Text);
            bran = r.NewId ?? "";
            True("...after a before-edit backup holding his 0.1 file", Path.GetFileName(r.Backup ?? "").StartsWith("before-edit-", StringComparison.Ordinal)
                 && ZipFile.OpenRead(r.Backup!).GetEntry("characters/kaizen.json") != null, r.Backup);
            Check("...listed OK, a v0.2 log now, his 0.1 file gone", (w.Find(bran)?.StatusText, w.Find(bran)?.Version, w.Find("kaizen.json") == null, File.Exists(Path.Combine(f.CharactersDir, "kaizen.json"))),
                  ((string?)"OK", (string?)"v0.2", true, false));
        }
        var branLog = File.ReadAllLines(Path.Combine(f.CharactersDir, bran + CharacterLog.Extension));
        using (var doc = JsonDocument.Parse(branLog[0]))
            Check("...his log one line: seq 0, cause \"converted from 0.1\", detail his 0.1 file's name",
                  (branLog.Length, doc.RootElement.GetProperty("seq").GetInt64(), doc.RootElement.GetProperty("cause").GetString(), doc.RootElement.GetProperty("detail").GetString()),
                  (1, 0L, "converted from 0.1", "kaizen.json"));
        var branRead = CharacterFiles.ReadChecked(Path.Combine(f.CharactersDir, bran + CharacterLog.Extension));
        var branWas = Character.FromSaveText(System.Text.Encoding.UTF8.GetString(branFile), "kaizen.json");
        branWas.Id = bran;
        Check("...read by the game's loader: the 0.1 file's character, field for field", Converter.CharacterText(branRead), Converter.CharacterText(branWas));
        Check("...given the first blank roster slot (Mira's)", RosterCodec.Decode(File.ReadAllBytes(f.RosterFile))[0], bran);
        Check("...and the Warriors, held by \"Old Bran\" as a name only, are his by id again", Guildmasters.Load(ew.Dir).For(1).Id, bran);

        using (var w = Open(ew, data))
        {
            Check("TOBIN's own name is Tobin's ignoring case: the box asks a new one", w.CheckName("TOBIN.json", "TOBIN").TakenBy?.Name, "Tobin");
            r = w.Upgrade("TOBIN.json", "Tobias");
            True("TOBIN upgraded as Tobias", r.Ok, r.Text);
            Check("...listed OK by his new name, the next blank roster slot his", (w.Find(r.NewId ?? "")?.Name, w.Find(r.NewId ?? "")?.StatusText, RosterCodec.Decode(File.ReadAllBytes(f.RosterFile))[3]),
                  ((string?)"Tobias", (string?)"OK", r.NewId));
            Check("...and no 0.1 file left in characters/", Directory.GetFiles(f.CharactersDir, "*.json").Length, 0);
        }

        // Import: the original's saves brought whole into a saves folder with no world yet
        string data0 = Path.Combine(scratch, "editor-original-data");
        ZipFile.ExtractToDirectory(At("tests", "fixtures", "original-data.zip"), data0);
        using (var w = Open(ew, data))
            Check("Import into a folder that has a world: refused, in one line", w.ImportRefusal(), "This saves folder has a world already: the original's saves are imported into an empty one only.");
        // a folder the game started once: its marker and settings, no character, nothing in world/
        string fresh = Path.Combine(scratch, "editor-import-into");
        Directory.CreateDirectory(Path.Combine(fresh, SaveFolder.ConfigName));
        File.WriteAllText(Path.Combine(fresh, SaveFolder.FormatName), "{\"Format\":2,\"WrittenBy\":\"0.2.0\"}");
        File.WriteAllText(Path.Combine(fresh, SaveFolder.ConfigName, SaveFolder.SettingsName), "[Port]\nNotFirstTime=True\n");
        string settingsBefore = File.ReadAllText(Path.Combine(fresh, SaveFolder.ConfigName, SaveFolder.SettingsName));
        using (var w = ToolWorld.Open(fresh, Options()))
        {
            w.GameData = data;
            Check("a saves folder with only a marker and settings: Import allowed", w.ImportRefusal(), null);
            var needed = w.ImportOriginal(data0, new Dictionary<string, string>(), "Save Tool test");
            True("...the original's Bob and bob (and any other name the world cannot hold) need new names first: nothing written", needed.Status == ConvertStatus.RenamesNeeded && needed.Renames.Count >= 2
                 && !Directory.Exists(Path.Combine(fresh, SaveFolder.CharactersName)) && !Directory.Exists(Path.Combine(fresh, ToolWorld.ImportStagingName)), string.Join("; ", needed.Renames.Select(n => n.Key)));
            var renames = needed.Renames.Select((n, i) => (n.Key, Name: $"Imported{i}")).ToDictionary(x => x.Key, x => x.Name);
            var done = w.ImportOriginal(data0, renames, "Save Tool test");
            Check("...each given one: imported", (done.Status, done.Error), (ConvertStatus.Done, (string?)null));
            Check("...the world's characters listed, all OK, none of them a 0.1 file", (w.Characters.Count > 2, w.Characters.All(c => c.Status == ToolCharacterStatus.Ok)), (true, true));
        }
        True("...every first line \"imported from the original\", the marker saying so, the staging gone, the player's settings kept",
             Directory.GetFiles(Path.Combine(fresh, SaveFolder.CharactersName)).All(p => File.ReadLines(p).First().Contains("\"cause\":\"imported from the original\""))
             && File.ReadAllText(Path.Combine(fresh, SaveFolder.FormatName)).Contains("\"Kind\":\"original\"")
             && !Directory.Exists(Path.Combine(fresh, ToolWorld.ImportStagingName))
             && File.ReadAllText(Path.Combine(fresh, SaveFolder.ConfigName, SaveFolder.SettingsName)) == settingsBefore
             && Directory.GetFiles(Path.Combine(fresh, SaveFolder.LogsName), "conversion-*.txt").Length == 1);
        using (var w = ToolWorld.Open(fresh, Options()))
            Check("...and a second import is refused: the folder has a world now", w.ImportRefusal() != null, true);
    }
}
