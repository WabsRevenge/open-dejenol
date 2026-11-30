using System.Globalization;
using System.Text.Json;
using Mordor.Core.Storage.Log;

namespace Mordor.Core.Storage.Tool;

/// <summary>
/// A character as the game editor's editor changes it (docs/GAME_EDITOR.md, "The editor"): its stats, gold,
/// guilds and levels, pack, bank, location, ailments and companions, read from the replayed state by
/// the game's own loader (<see cref="Character.FromSaveText"/>), changed here, and saved by
/// <see cref="ToolWorld.SaveCharacter"/>. Only the parts that changed are written, each as the game's
/// own serializer writes it, so nothing else in the character moves.
/// </summary>
public sealed class CharacterDraft
{
    /// <summary>The parts of a character the editor changes, each with the stored members it writes, in the order a record's detail names them.</summary>
    public static readonly IReadOnlyList<(string Part, string[] Members)> Parts = new (string, string[])[]
    {
        ("race", new[] { "Race" }),
        ("alignment", new[] { "Alignment" }),
        ("stats", new[] { "Stats" }),
        ("gold", new[] { "GoldOnHand", "GoldOnHandExact", "GoldInBank", "GoldInBankExact" }),
        ("guilds", new[] { "Guilds" }),
        ("pack", new[] { "Pack" }),
        ("bank", new[] { "Bank" }),
        ("location", new[] { "DungeonLevel", "X", "Y", "Facing", "Area" }),
        ("ailments", new[] { "Poisoned", "PoisonLevel", "Diseased", "DiseaseLevel", "ParalysisLevel" }),
        ("companions", new[] { "Companions" }),
        ("state", new[] { "IsDead", "Stoned", "CauseOfDeath", "CurHits" }),
    };

    public string Id { get; }
    public string Name => Baseline.Name;
    public string Race { get; set; }
    public Alignment Alignment { get; set; }
    /// <summary>The character as the game loaded it, before any change: what the parts are compared with.</summary>
    internal Character Baseline { get; }
    /// <summary>The state the draft was read from (the log's last record), for the change check.</summary>
    internal JObject State { get; }

    /// <summary>STR, INT, WIS, CON, CHA, DEX now.</summary>
    public int[] Stats { get; set; }
    /// <summary>Gold on hand and in the bank, as Currency (four places).</summary>
    public decimal GoldOnHand { get; set; }
    public decimal GoldInBank { get; set; }
    /// <summary>The guilds joined, the active one first (the game's <c>Guilds[0]</c>).</summary>
    public List<GuildMembership> Guilds { get; set; }
    /// <summary>The forty pack slots; slot 0 is the hands and never changes.</summary>
    public InventorySlot?[] Pack { get; }
    /// <summary>The bank's slots (at most forty); a withdrawn one is an empty slot (item 0), as the Bank leaves it.</summary>
    public List<InventorySlot?> Bank { get; set; }
    /// <summary>0 in town, else the dungeon level; X and Y count from 0, as the maze's squares; Facing 1 North to 4 West.</summary>
    public int DungeonLevel { get; set; }
    public int X { get; set; }
    public int Y { get; set; }
    public int Facing { get; set; }
    public bool Poisoned { get; set; }
    public int PoisonLevel { get; set; }
    public bool Diseased { get; set; }
    public int DiseaseLevel { get; set; }
    /// <summary>Paralysis, held as the monster's guild level; the editor can only free it (0), as the city gate does.</summary>
    public int ParalysisLevel { get; set; }
    /// <summary>Dead or stone: shown, not edited (the Morgue raises).</summary>
    public bool IsDead => Baseline.IsDead;
    public bool Stoned => Baseline.Stoned;
    /// <summary>Alive, dead or turned to stone, as the editor sets it (<see cref="LifeOf"/>).</summary>
    public Life Life { get; set; }
    /// <summary>The four companion slots; null for an empty one.</summary>
    public Companion?[] Companions { get; }

    internal CharacterDraft(string id, JObject state, Character loaded)
    {
        Id = id;
        State = state;
        Baseline = loaded;
        Race = loaded.Race;
        Alignment = loaded.Alignment;
        Stats = (int[])loaded.Stats.Clone();
        GoldOnHand = loaded.GoldOnHand.ToDecimal();
        GoldInBank = loaded.GoldInBank.ToDecimal();
        Guilds = loaded.Guilds.Select(Copy).ToList();
        Pack = loaded.Pack.Select(s => s == null ? null : Copy(s)).ToArray();
        Bank = loaded.Bank.Select(s => s == null ? null : Copy(s)).ToList();   // a null slot (a hand edit) kept as it is
        DungeonLevel = loaded.DungeonLevel;
        X = loaded.X;
        Y = loaded.Y;
        Facing = loaded.Facing;
        Poisoned = loaded.Poisoned;
        PoisonLevel = loaded.PoisonLevel;
        Diseased = loaded.Diseased;
        DiseaseLevel = loaded.DiseaseLevel;
        ParalysisLevel = loaded.ParalysisLevel;
        Life = LifeOf(loaded);
        Companions = Enumerable.Range(0, CompanionSlots.Slots).Select(i => loaded.Companions[i] is Companion c ? Copy(c) : null).ToArray();
    }

    // ------------------------------------------------------------------ the editor's helpers

    /// <summary>
    /// An item put in a pack slot as a chest's treasure is (sub0F01, MODULE4.BAS:3825): not worn,
    /// fully known, the definition's charges, and its cursed flag copied to the slot.
    /// </summary>
    public static InventorySlot NewSlot(Item it, ItemAlignment alignment) => new()
    {
        ItemId = it.Id,
        Charges = (short)Math.Clamp(it.Charges, 0, short.MaxValue),
        Known = IdLevel.All,
        Alignment = alignment,
        SlotCursed = it.Cursed != 0,
    };

    /// <summary>
    /// A companion as the Confinement sells one (cmdBuy_Click, FRMCITYC.BAS:127-138): the creature's
    /// place in MDATA5 and its Id, no name, its hits, known completely, bound at 5 plus its floor (at most 10).
    /// </summary>
    public static Companion NewCompanion(Monster m, int index, ItemAlignment alignment) => new()
    {
        Ref = index, MonsterId = m.Id, Name = "", Hits = m.Hits, MaxHits = m.Hits,
        Alignment = alignment, IdLevel = 0, BindingLevel = Confinement.BoughtBinding(m),
    };

    /// <summary>The first empty bank slot (a withdrawn one counts), or the end; -1 when all forty hold something.</summary>
    public int BankHole()
    {
        int hole = Bank.FindIndex(b => b == null || b.ItemId <= 0);
        return hole >= 0 ? hole : Bank.Count < Character.BankSlots ? Bank.Count : -1;
    }

    internal static InventorySlot Copy(InventorySlot s) => new()
    {
        ItemId = s.ItemId, Equipped = s.Equipped, Charges = s.Charges, Known = s.Known, SlotCursed = s.SlotCursed, Alignment = s.Alignment,
    };

    internal static GuildMembership Copy(GuildMembership m) => new()
    {
        Guild = m.Guild, Level = m.Level, Experience = m.Experience, QuestType = m.QuestType, QuestTarget = m.QuestTarget, QuestDone = m.QuestDone,
    };

    internal static Companion Copy(Companion c) => new()
    {
        Ref = c.Ref, MonsterId = c.MonsterId, Name = c.Name, Hits = c.Hits, MaxHits = c.MaxHits, Alignment = c.Alignment,
        IdLevel = c.IdLevel, BindingLevel = c.BindingLevel, Vacant = c.Vacant,
    };

    // ------------------------------------------------------------------ applying and checking

    /// <summary>The character loaded afresh by the game's loader with the draft put on it.</summary>
    internal Character Applied(ToolGameData data)
    {
        var c = Character.FromSaveText(State.ToText(false), Id);
        c.Race = Race;
        c.Alignment = Alignment;
        c.Stats = (int[])Stats.Clone();
        c.GoldOnHand = VbCurrency.FromDecimal(GoldOnHand);
        c.GoldInBank = VbCurrency.FromDecimal(GoldInBank);
        c.Guilds = Guilds.Select(Copy).ToList();
        c.Pack = Pack.Select(s => s == null ? null : Copy(s)).ToArray();
        c.Bank = Bank.Select(s => s == null ? null! : Copy(s)).ToList();
        if (DungeonLevel != Baseline.DungeonLevel || X != Baseline.X || Y != Baseline.Y || Facing != Baseline.Facing)
        {
            c.DungeonLevel = DungeonLevel;
            c.X = X;
            c.Y = Y;
            c.Facing = Facing;
            // M59BB: -1 in town (FRMCTYM.BAS:112), else the area of the square stood on (MAZEMOD.BAS:822-824)
            c.Area = DungeonLevel == 0 ? -1 : data.Level(DungeonLevel) is Floor f && X >= 0 && Y >= 0 && X < f.Width && Y < f.Height ? f.AreaIdAt(X, Y) : null;
        }
        c.Poisoned = Poisoned;
        c.PoisonLevel = PoisonLevel;
        c.Diseased = Diseased;
        c.DiseaseLevel = DiseaseLevel;
        c.ParalysisLevel = ParalysisLevel;
        if (Life != LifeOf(Baseline))
        {
            // as the game leaves a character: raised as the Morgue raises (MODULE6.BAS:359, Raising.cs: not dead,
            // not stone, cause cleared, every hit back) without its Constitution roll or ageing; killed as
            // mdrcharSetDead (no hits, the cause), the body where the character stands; stoned with the cause Stoned
            c.IsDead = Life != Life.Alive;
            c.Stoned = Life == Life.Stone;
            c.CauseOfDeath = Life == Life.Stone ? Rules.DeathStoned : Rules.DeathOrdinary;
            c.CurHits = Life == Life.Alive ? c.MaxHits : 0;
        }
        for (int i = 0; i < CompanionSlots.Slots; i++)
        {
            var was = c.Companions[i];
            var now = Companions[i];
            if (now == null) { if (was != null) c.Companions.Release(i); }
            else c.Companions[i] = Copy(now);
        }
        return c;
    }

    /// <summary>What the game's serializer writes of a character, as a tree.</summary>
    internal static JObject Serialized(Character c) => (JObject)JNode.Parse(JsonSerializer.Serialize(c)).WithoutNullMembers();

    /// <summary>The parts whose stored members differ between two serialized characters.</summary>
    internal static List<string> ChangedParts(JObject before, JObject after) =>
        Parts.Where(p => p.Members.Any(m => !Same(before[m], after[m]))).Select(p => p.Part).ToList();

    private static bool Same(JNode? a, JNode? b) => a == null ? b == null : b != null && a.DeepEquals(b);

    /// <summary>
    /// What the editor refuses in the parts that changed (docs/GAME_EDITOR.md, "The editor's rules"): only
    /// what the game could not load or the save cannot hold - a race, guild, item or creature the game
    /// data does not have, a square off the level, a slot the character does not have. The game world's
    /// own rules (a race's stats, a guild's door, an item's alignments, a worn item, solid rock) are the
    /// player's to break here. Empty when there is nothing to refuse. Only what changed is looked at.
    /// </summary>
    internal static List<string> Problems(Character before, Character after, IReadOnlyCollection<string> parts, ToolGameData data)
    {
        var why = new List<string>();
        if (parts.Contains("race") && RaceData.All.All(r => r.Name != after.Race))
            why.Add($"There is no race \"{after.Race}\" in MDATA1.");
        if (parts.Contains("alignment") && !Enum.IsDefined(after.Alignment)) why.Add($"{after.Alignment} is not an alignment.");
        if (parts.Contains("stats") && after.Stats.Length != 6) why.Add("A character has six stats.");
        if (parts.Contains("guilds")) GuildProblems(before, after, why);
        if (parts.Contains("pack")) SlotProblems(before.Pack, after.Pack, data, why, pack: true);
        if (parts.Contains("bank"))
        {
            if (after.Bank.Count > Character.BankSlots) why.Add($"The Bank holds {Character.BankSlots} items at most.");
            SlotProblems(before.Bank.ToArray(), after.Bank.ToArray(), data, why, pack: false);
        }
        if (parts.Contains("location")) LocationProblems(after, data, why);
        if (parts.Contains("companions")) CompanionProblems(before, after, data, why);
        return why;
    }

    private static void GuildProblems(Character before, Character after, List<string> why)
    {
        if (after.Guilds.Count == 0) { why.Add("A character belongs to at least one guild."); return; }
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var m in after.Guilds)
        {
            var def = GuildData.All.FirstOrDefault(g => g.Name == m.Guild);
            if (def == null) { why.Add($"There is no guild \"{m.Guild}\" in MDATA1."); continue; }
            if (!seen.Add(m.Guild)) why.Add($"{m.Guild} is listed twice: a character is in a guild once.");
            var was = before.Guilds.FirstOrDefault(g => g.Guild == m.Guild);
            if ((was == null || was.Level != m.Level) && (m.Level < 1 || m.Level > def.MaxLevel))
                why.Add($"{m.Guild} level {m.Level} is outside the guild's levels, 1 to {def.MaxLevel} (MDATA1).");
        }
    }

    private static void SlotProblems(InventorySlot?[] before, InventorySlot?[] after, ToolGameData data, List<string> why, bool pack)
    {
        int n = Math.Max(before.Length, after.Length);
        for (int i = 0; i < n; i++)
        {
            var b = i < before.Length ? before[i] : null;
            var a = i < after.Length ? after[i] : null;
            if (SameSlot(b, a)) continue;
            string slot = pack ? $"Pack slot {i}" : $"Bank slot {i + 1}";
            if (pack && i == 0) { why.Add("Pack slot 0 is the character's hands and never changes."); continue; }
            if (a == null || a.ItemId == 0) continue;   // emptied
            var it = data.Item(a.ItemId);
            if (it == null || a.ItemId < 0) { why.Add($"{slot}: there is no item {a.ItemId} in MDATA3."); continue; }
            if (!Enum.IsDefined(a.Alignment)) why.Add($"{slot}: {a.Alignment} is not an alignment.");
            if (!Enum.IsDefined(a.Known)) why.Add($"{slot}: {a.Known} is not how well an item can be known.");
        }
    }

    internal static string AlignmentsOf(Item it) =>
        string.Join(", ", ItemAlignments.All.Where(a => ToolGameData.AllowsAlignment(it, a)));

    internal static bool SameSlot(InventorySlot? a, InventorySlot? b)
    {
        // an empty slot is one with no item (null, or item 0 not worn: the Bank's withdrawn slot)
        bool emptyA = a == null || a.ItemId == 0 && !a.Equipped, emptyB = b == null || b.ItemId == 0 && !b.Equipped;
        if (emptyA || emptyB) return emptyA && emptyB;
        return a!.ItemId == b!.ItemId && a.Equipped == b.Equipped && a.Charges == b.Charges && a.Known == b.Known
               && a.SlotCursed == b.SlotCursed && a.Alignment == b.Alignment;
    }

    private static void LocationProblems(Character c, ToolGameData data, List<string> why)
    {
        if (c.DungeonLevel == 0) return;   // the town: the square is not read there
        var f = data.Level(c.DungeonLevel);
        if (c.DungeonLevel < 0 || f == null) { why.Add($"Level {c.DungeonLevel} is not in the dungeon: MDATA11 has levels 1 to {data.Floors.Count} (0 is the town)."); return; }
        if (c.X < 0 || c.Y < 0 || c.X >= f.Width || c.Y >= f.Height)
        {
            why.Add($"({c.X}, {c.Y}) is outside level {c.DungeonLevel}, which is {f.Width} by {f.Height} squares (0 to {f.Width - 1} across, 0 to {f.Height - 1} down).");
            return;
        }
        if (c.Facing < 1 || c.Facing > 4) why.Add("Facing is 1 North, 2 East, 3 South or 4 West.");
    }

    private static void CompanionProblems(Character before, Character after, ToolGameData data, List<string> why)
    {
        for (int i = 0; i < CompanionSlots.Slots; i++)
        {
            var b = before.Companions[i];
            var a = after.Companions[i];
            if (a == null) continue;   // let go
            string slot = $"Companion slot {i + 1}";
            var m = data.MonsterAt(a.Ref);
            if (b == null || b.Ref != a.Ref)
            {
                if (m == null) { why.Add($"{slot}: there is no monster {a.Ref} in MDATA5."); continue; }
                if (a.MonsterId != m.Id) why.Add($"{slot}: a companion's Id is its creature's, {m.Id} for the {m.Name}.");
            }
            if (!Enum.IsDefined(a.Alignment)) why.Add($"{slot}: {a.Alignment} is not an alignment.");
        }
    }

    /// <summary>
    /// The changes between a character and its edit, one line each ("Strength: 12 → 24", "Brawler joined,
    /// level 1", "Pack slot 5: (empty) → Test Sword, Good, ..."), for the editor's confirmation.
    /// </summary>
    internal static List<string> Describe(Character b, Character a, ToolGameData data)
    {
        var lines = new List<string>();
        void Line(string what, object? was, object? now)
        {
            string w = Convert.ToString(was, CultureInfo.InvariantCulture) ?? "", n = Convert.ToString(now, CultureInfo.InvariantCulture) ?? "";
            if (w != n) lines.Add($"{what}: {w} → {n}");
        }
        Line("Race", b.Race, a.Race);
        Line("Alignment", b.Alignment, a.Alignment);
        for (int i = 0; i < 6; i++) Line(RaceData.StatNamesLong[i], b.Stats.ElementAtOrDefault(i), a.Stats.ElementAtOrDefault(i));
        Line("Gold on hand", Money(b.GoldOnHand.ToDecimal()), Money(a.GoldOnHand.ToDecimal()));
        Line("Gold in the bank", Money(b.GoldInBank.ToDecimal()), Money(a.GoldInBank.ToDecimal()));

        Line("Active guild", b.Guilds.FirstOrDefault()?.Guild, a.Guilds.FirstOrDefault()?.Guild);
        foreach (var m in a.Guilds)
        {
            var w = b.Guilds.FirstOrDefault(g => g.Guild == m.Guild);
            if (w == null) { lines.Add($"{m.Guild} joined, level {m.Level}"); continue; }
            Line($"{m.Guild} level", w.Level, m.Level);
            Line($"{m.Guild} experience", Whole(w.Experience), Whole(m.Experience));
        }
        foreach (var w in b.Guilds.Where(w => a.Guilds.All(g => g.Guild != w.Guild))) lines.Add($"{w.Guild} left");

        string SlotText(InventorySlot? s) => s == null || s.ItemId == 0 && !s.Equipped ? "(empty)"
            : string.Join(", ", new[] { data.ItemName(s.ItemId), s.Alignment.ToString(), Loot.IdLevelName(s.Known).ToLowerInvariant(), $"{s.Charges} charges", s.Equipped ? "worn" : null, s.SlotCursed ? "cursed" : null }.Where(x => x != null));
        void Slots(string what, IReadOnlyList<InventorySlot?> was, IReadOnlyList<InventorySlot?> now, int first)
        {
            for (int i = 0; i < Math.Max(was.Count, now.Count); i++)
            {
                var x = i < was.Count ? was[i] : null;
                var y = i < now.Count ? now[i] : null;
                if (!SameSlot(x, y)) lines.Add($"{what} {i + first}: {SlotText(x)} → {SlotText(y)}");
            }
        }
        Slots("Pack slot", b.Pack, a.Pack, 0);
        Slots("Bank slot", b.Bank, a.Bank, 1);

        string[] facings = { "North", "East", "South", "West" };
        string Where(Character c) => c.DungeonLevel == 0 ? "town"
            : $"level {c.DungeonLevel} ({c.X}, {c.Y}), facing {(c.Facing is >= 1 and <= 4 ? facings[c.Facing - 1] : c.Facing.ToString(CultureInfo.InvariantCulture))}";
        Line("Location", Where(b), Where(a));

        Line("Poisoned", b.Poisoned ? "yes" : "no", a.Poisoned ? "yes" : "no");
        Line("Poison level", b.PoisonLevel, a.PoisonLevel);
        Line("Diseased", b.Diseased ? "yes" : "no", a.Diseased ? "yes" : "no");
        Line("Disease level", b.DiseaseLevel, a.DiseaseLevel);
        Line("Paralysis level", b.ParalysisLevel, a.ParalysisLevel);
        Line("State", LifeOf(b), LifeOf(a));
        Line("Hits", b.CurHits, a.CurHits);

        string CompanionText(Companion? c) => c == null ? "(empty)"
            : $"{data.MonsterName(c.Ref)}, {c.Alignment}, {c.Hits}/{c.MaxHits} hits, binding {c.BindingLevel}";
        for (int i = 0; i < CompanionSlots.Slots; i++) Line($"Companion slot {i + 1}", CompanionText(b.Companions[i]), CompanionText(a.Companions[i]));
        return lines;
    }

    private static string Whole(long n) => n.ToString("#,0", CultureInfo.InvariantCulture);

    /// <summary>Alive, dead or stone, as the game keeps it (<c>IsDead</c>, <c>Stoned</c>).</summary>
    public static Life LifeOf(Character c) => !c.IsDead ? Life.Alive : c.Stoned ? Life.Stone : Life.Dead;

    /// <summary>A short line of what a part holds, for the editor's summary.</summary>
    public static string Money(decimal m) => m.ToString("#,0.####", CultureInfo.InvariantCulture);
}

/// <summary>A character's state as the editor sets it.</summary>
public enum Life { Alive, Dead, Stone }
