using System.Globalization;
using System.Text.Json;
using Mordor.Core.Storage.Log;

namespace Mordor.Core.Storage.Tool;

/// <summary>
/// A character as the Save Tool's editor changes it (docs/SAVE_TOOL.md, "The editor"): its stats, gold,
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
        ("stats", new[] { "Stats" }),
        ("gold", new[] { "GoldOnHand", "GoldOnHandExact", "GoldInBank", "GoldInBankExact" }),
        ("guilds", new[] { "Guilds" }),
        ("pack", new[] { "Pack" }),
        ("bank", new[] { "Bank" }),
        ("location", new[] { "DungeonLevel", "X", "Y", "Facing", "Area" }),
        ("ailments", new[] { "Poisoned", "PoisonLevel", "Diseased", "DiseaseLevel", "ParalysisLevel" }),
        ("companions", new[] { "Companions" }),
    };

    public string Id { get; }
    public string Name => Baseline.Name;
    public string Race => Baseline.Race;
    public Alignment Alignment => Baseline.Alignment;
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
    /// <summary>The four companion slots; null for an empty one.</summary>
    public Companion?[] Companions { get; }

    internal CharacterDraft(string id, JObject state, Character loaded)
    {
        Id = id;
        State = state;
        Baseline = loaded;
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
    /// The game's own rules for the parts that changed (docs/SAVE_TOOL.md, "The editor's rules"):
    /// what each refusal says, empty when there is none. Only what changed is held to them, so a
    /// value the game itself left outside a rule is not a reason to refuse an edit of something else.
    /// </summary>
    internal static List<string> Problems(Character before, Character after, IReadOnlyCollection<string> parts, ToolGameData data)
    {
        var why = new List<string>();
        Race? race = RaceData.All.FirstOrDefault(r => r.Name == after.Race);
        if (parts.Contains("stats"))
        {
            if (after.Stats.Length != 6) why.Add("A character has six stats.");
            else if (race != null)
                for (int i = 0; i < 6; i++)
                {
                    // the stats a character can reach: the race's minimum (every drain stops there) to its
                    // maximum and five, where an item that raises a stat stops (ItemUse.ApplyStatMods)
                    int lo = race.Min[i], hi = race.Max[i] + 5;
                    if (after.Stats[i] != before.Stats.ElementAtOrDefault(i) && (after.Stats[i] < lo || after.Stats[i] > hi))
                        why.Add($"{RaceData.StatNamesLong[i]} {after.Stats[i]} is outside what a {race.Name} can have: {lo} to {hi} (the race's least, to its most and five, where an item that raises it stops).");
                }
        }
        if (parts.Contains("guilds")) GuildProblems(before, after, race, why);
        if (parts.Contains("pack")) SlotProblems("Pack", before.Pack, after.Pack, data, why, pack: true);
        if (parts.Contains("bank"))
        {
            if (after.Bank.Count > Character.BankSlots) why.Add($"The Bank holds {Character.BankSlots} items at most.");
            SlotProblems("Bank", before.Bank.ToArray(), after.Bank.ToArray(), data, why, pack: false);
        }
        if (parts.Contains("location")) LocationProblems(after, data, why);
        if (parts.Contains("ailments"))
        {
            if (after.PoisonLevel < 0 || after.DiseaseLevel < 0) why.Add("A poison or disease level is never below 0.");
            if (!after.Poisoned && after.PoisonLevel != 0) why.Add("A character who is not poisoned has a poison level of 0 (Cure Poison clears both).");
            if (!after.Diseased && after.DiseaseLevel != 0) why.Add("A character who is not diseased has a disease level of 0 (Cure Disease clears both).");
            if (after.ParalysisLevel != before.ParalysisLevel && after.ParalysisLevel != 0)
                why.Add("Paralysis can only be lifted here (set to 0, as the city gate does): a monster's paralysis also takes Att and Def away, which the editor does not do.");
        }
        if (parts.Contains("companions")) CompanionProblems(before, after, data, why);
        return why;
    }

    private static void GuildProblems(Character before, Character after, Race? race, List<string> why)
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
            if ((was == null || was.Experience != m.Experience) && m.Experience < 0)
                why.Add($"{m.Guild} experience is never below 0.");
            if (was == null)
            {
                // a guild joined here: the guild's own door (GuildDef.Unmet), bar the stats, which a
                // member may lose after joining and so are not a rule of membership
                if (!def.AllowsRace(after.Race)) why.Add($"The {m.Guild} guild does not take a {after.Race} (MDATA1's race mask).");
                if (!def.AllowsAlignment(after.Alignment)) why.Add($"The {m.Guild} guild does not take a {after.Alignment} character (MDATA1).");
            }
        }
    }

    private static void SlotProblems(string where, InventorySlot?[] before, InventorySlot?[] after, ToolGameData data, List<string> why, bool pack)
    {
        int n = Math.Max(before.Length, after.Length);
        for (int i = 0; i < n; i++)
        {
            var b = i < before.Length ? before[i] : null;
            var a = i < after.Length ? after[i] : null;
            if (SameSlot(b, a)) continue;
            string slot = pack ? $"Pack slot {i}" : $"Bank slot {i + 1}";
            if (pack && i == 0) { why.Add("Pack slot 0 is the character's hands and never changes."); continue; }
            if (b is { Equipped: true, ItemId: > 0 })
            {
                why.Add($"{slot} holds {data.ItemName(b.ItemId)}, which is worn: take it off in the game first (wearing changes stats, curses and the hands in use).");
                continue;
            }
            if (a == null || a.ItemId == 0) continue;   // emptied
            if (a.Equipped) why.Add($"{slot}: the editor puts items in unworn; wear it in the game.");
            var it = data.Item(a.ItemId);
            if (it == null || a.ItemId < 0) { why.Add($"{slot}: there is no item {a.ItemId} in MDATA3."); continue; }
            if (!Enum.IsDefined(a.Alignment) || !ToolGameData.AllowsAlignment(it, a.Alignment))
                why.Add($"{slot}: {it.Name} cannot be {a.Alignment} (MDATA3 allows {AlignmentsOf(it)}).");
            if (a.Charges < 0) why.Add($"{slot}: {it.Name} cannot have fewer than 0 charges.");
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
        if (f.Has(c.X, c.Y, Floor.ROCK)) why.Add($"({c.X}, {c.Y}) on level {c.DungeonLevel} is solid rock: nobody stands there alive.");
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
            bool isNew = b == null || b.Ref != a.Ref;
            if (isNew)
            {
                if (m == null) { why.Add($"{slot}: there is no monster {a.Ref} in MDATA5."); continue; }
                if (a.MonsterId != m.Id) why.Add($"{slot}: a companion's Id is its creature's, {m.Id} for the {m.Name}.");
            }
            if (a.MaxHits != (b?.MaxHits ?? a.MaxHits) && !isNew) why.Add($"{slot}: the most hits a companion has are its creature's; only its hits now change here.");
            if (a.Hits < 0 || a.Hits > a.MaxHits) why.Add($"{slot}: hits {a.Hits} are outside 0 to its {a.MaxHits}.");
            if ((isNew || a.BindingLevel != b!.BindingLevel) && !(a.BindingLevel >= 0 && a.BindingLevel <= Binding.Max || a.BindingLevel == Binding.ForLife))
                why.Add($"{slot}: binding {a.BindingLevel} is none the game gives: 0 to {Binding.Max} from the Confinement, or {Binding.ForLife} for life.");
            if (!Enum.IsDefined(a.Alignment)) why.Add($"{slot}: {a.Alignment} is not an alignment.");
            if (a.IdLevel < 0) why.Add($"{slot}: how well it is known is never below 0.");
        }
    }

    /// <summary>A short line of what a part holds, for the editor's summary.</summary>
    public static string Money(decimal m) => m.ToString("#,0.####", CultureInfo.InvariantCulture);
}
