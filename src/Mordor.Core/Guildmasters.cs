using System.Text.Json;

namespace Mordor.Core;

/// <summary>
/// Each guild remembers its highest-ranking member, and rewards them with the guild's crest. The
/// original keeps a record per guild in MDATA2-adjacent storage (gv16CA, written to gc1C1C at
/// record guild+2); the port keeps the same two fields - who, and at what level - beside the
/// saves. FRMCTYG.BAS:434 and <c>modAwardCrest</c> (FRMCTYG.BAS:688).
/// </summary>
public sealed class Guildmasters
{
    /// <summary>mc001E: a guild's crest is the item whose id is 299 plus the guild's index.</summary>
    public const int CrestIdBase = 299;

    /// <summary>The pack is forty slots, of which slot 0 is never used.</summary>
    public const int PackSlots = 40;

    public sealed class Holder
    {
        /// <summary>
        /// The holder's name. In the 0.1 layout it is who holds the guild, as in the original; from
        /// 0.2 it is for display, and <see cref="Id"/> is who holds it (docs/design/SAVES-0.2.md 3.2).
        /// </summary>
        public string Name { get; set; } = "";
        public int Level { get; set; }

        /// <summary>
        /// The holding character's id (<see cref="Character.Id"/>); null for one of the twelve seeded
        /// masters, who are nobody's, for a deleted master kept as a name, and always in the 0.1
        /// layout, where it is not written.
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public string? Id { get; set; }
    }

    /// <summary>
    /// Whether <paramref name="h"/> is this character. By id when the character has one (the 0.2
    /// saves): a seeded master, or a deleted one kept as a name, is then nobody, whatever the
    /// character is called - a deliberate deviation (docs/FIDELITY.md, "Guildmasters by id").
    /// From step 6a of the saves work every character the game loads or saves has an id
    /// (Storage.WorldIds), so the game compares by id; by name only a character with none (one read
    /// from a 0.1 file, which the game no longer plays), as the original compares them: <paramref name="name"/> is the character's name as the
    /// calling routine compares it: sub294F (FRMCTYG.BAS:832), cmdMake_Click (FRMCTYG.BAS:436) and
    /// sub2D18 (FRMMENU.BAS:176).
    /// </summary>
    public static bool IsHolder(Holder h, Character c, string name) =>
        c.Id is string id ? string.Equals(h.Id, id, StringComparison.Ordinal) : h.Name == name;

    /// <summary>Whether a guild's record is its seeded master, as <see cref="Seed"/> installs it: the name and the level, and no id.</summary>
    public static bool IsSeeded(int guild, Holder h) =>
        h.Id == null && guild >= 0 && guild < Seeded.Length && h.Name == Seeded[guild].Name && h.Level == Seeded[guild].Level;

    /// <summary>Guild index → who holds it. A guild nobody has claimed is simply absent.</summary>
    public Dictionary<int, Holder> Held { get; set; } = new();

    /// <summary>
    /// The twelve masters the game installs the first time it builds the guildmaster file
    /// (MODULE2.BAS <c>sub0565</c>, lines 571-630), in guild order. They are why a fresh guild is
    /// not an open seat: to take the Seeker's chair you have to pass Martin at level 77.
    /// </summary>
    public static readonly (string Name, int Level)[] Seeded =
    {
        ("Crashland", 64),          // Nomad
        ("Garth SliceMonger", 56),  // Warrior
        ("Eli", 62),                // Paladin
        ("Shogun", 48),             // Ninja
        ("Maxx", 67),               // Villain
        ("Martin", 77),             // Seeker
        ("Nimblefingers", 56),      // Thief
        ("Kane the Wise Axe", 54),  // Scavenger
        ("Sparrowhawk", 52),        // Mage
        ("Requnix", 61),            // Sorcerer
        ("Merlin", 48),             // Wizard
        ("Hands on Henry", 65),     // Healer
    };

    /// <summary>
    /// Install any master the file does not have yet, logging each appointment as the original
    /// does. Returns how many were installed, which is twelve on a brand new game and nought
    /// afterwards. A guild beyond the seeded twelve is left empty rather than given a made-up name.
    /// </summary>
    public int Seed(string savesDir)
    {
        if (_readOnly) return 0;
        int added = 0;
        for (int g = 0; g < GuildData.All.Count && g < Seeded.Length; g++)
        {
            if (Held.ContainsKey(g) && Held[g].Name != "") continue;
            Held[g] = new Holder { Name = Seeded[g].Name, Level = Seeded[g].Level };
            GuildLog.Append(savesDir, g, GuildLog.Wrote.AppointedGuildmaster(Seeded[g].Name));
            added++;
        }
        if (added > 0) Save(savesDir);
        return added;
    }

    /// <summary>Load the file, installing the original's twelve masters if it is new.</summary>
    public static Guildmasters LoadSeeded(string savesDir)
    {
        var t = Load(savesDir);
        t.Seed(savesDir);
        return t;
    }

    public Holder For(int guild) => Held.TryGetValue(guild, out var h) ? h : new Holder();

    /// <summary>
    /// The line the guild hall shows, <c>sub294F</c> (FRMCTYG.BAS:832) - which has three forms,
    /// and only names a level when the master is somebody else.
    /// </summary>
    public string Describe(int guild, Character viewer)
    {
        var h = For(guild);
        if (IsHolder(h, viewer, viewer.Name)) return " You are the GuildMaster";
        if (h.Name == "") return " There is no GuildMaster";
        return $" {h.Name} (Level {h.Level})";
    }

    /// <summary>
    /// <c>sub2D18</c> (FRMMENU.BAS:174-181), a character deleted: every guild it has a level in and
    /// holds loses its holder, name and id. The holder is found by <see cref="IsHolder"/>, by the
    /// right-trimmed name in the 0.1 layout as the original compares it. The caller then runs
    /// <see cref="Seed"/>, the original's <c>sub0565 True</c>.
    /// </summary>
    public void Vacate(Character ch)
    {
        foreach (var m in ch.Guilds.Where(m => m.Level > 0))
        {
            int g = GuildData.IndexOf(m.Guild);
            if (g >= 0 && Held.TryGetValue(g, out var h) && IsHolder(h, ch, ch.Name.TrimEnd())) { h.Name = ""; h.Id = null; }
        }
    }

    // ---- the title ----

    /// <summary>
    /// Try to take a guild's mastership. FRMCTYG.BAS:434 hands it over when the holder's recorded
    /// level is *below* yours, or when nobody holds it at all - so matching the holder is not
    /// enough, and the sitting master keeps it as they level further.
    ///
    /// The two answers are different things, and the original treats them differently. It fires
    /// the fanfare and the log line only when the name on the record changes, but it re-offers
    /// the crest every time the level test passes, sitting master included - which matters if
    /// they lost it, or had no room for it the first time.
    /// </summary>
    public static (bool qualified, bool changedHands) Claim(Guildmasters table, int guild, Character c)
    {
        int level = c.Guilds.FirstOrDefault(g => GuildData.IndexOf(g.Guild) == guild)?.Level ?? 0;
        if (level <= 0) return (false, false);

        var held = table.For(guild);
        if (held.Level >= level && held.Name != "") return (false, false);

        bool changedHands = !IsHolder(held, c, c.Name);
        table.Held[guild] = new Holder { Name = c.Name, Level = level, Id = c.Id };
        return (true, changedHands);
    }

    // ---- the crest ----

    /// <summary>The guild's crest, or null if MDATA3 has no such item.</summary>
    public static Item? CrestFor(IReadOnlyList<Item> items, int guild) =>
        items.FirstOrDefault(i => i.Id == CrestIdBase + guild);

    /// <summary>
    /// Hand the new master their guild's crest. The original checks the pack and the item bank
    /// first, so a second term as master awards nothing; then takes the first free pack slot,
    /// drops the crest in completely identified, and says so. A full pack loses the crest
    /// outright - it is not held over.
    ///
    /// <c>modAwardCrest</c> (FRMCTYG.BAS:688-721): a crest (item id 299 + guild) anywhere in pack
    /// slots 1-39 or in any of the forty vault slots means no award at all, and nothing is said.
    ///
    /// The vault pass also runs the "BANK ITEM SORTER: Remapping Item #n" repair
    /// (FRMCTYG.BAS:705-717), which re-points a vault record whose table index (Ref) no longer
    /// matches the item id it was stored with. The port stores the item id itself and has no
    /// separate table index to drift, so there is nothing to remap and that line has no
    /// equivalent here.
    ///
    /// Returns whether the crest was given, and whatever should be shown (null if nothing).
    /// </summary>
    public enum Award { NotApplicable, AlreadyHeld, NoRoom, Given }

    /// <summary>
    /// <c>modAwardCrest</c> writes "was awarded the crest" to the guild log (FRMCTYG.BAS:730) BEFORE it looks
    /// for a free slot - so the log records the award even when the pack was full and the crest
    /// was lost. Callers should log on <see cref="Award.NoRoom"/> as well as <see cref="Award.Given"/>.
    /// </summary>
    public static (Award award, string? message) AwardCrest(Character c, int guild, IReadOnlyList<Item> items)
    {
        var crest = CrestFor(items, guild);
        if (crest == null) return (Award.NotApplicable, null);
        // Items(Pack(l0170).Ref).Id = l0172 (FRMCTYG.BAS:698-702)
        if (c.Inventory.Any(s => s.ItemId == crest.Id)) return (Award.AlreadyHeld, null);
        // M5860(l0170).Ref > 0 and Items(Ref).Id = l0172, then "If l0176 = True Then Exit Sub"
        // (FRMCTYG.BAS:703-721)
        if (c.Bank.Take(Character.BankSlots).Any(s => s.ItemId > 0 && s.ItemId == crest.Id))
            return (Award.AlreadyHeld, null);

        if (c.FirstFreeSlot() < 0)
            return (Award.NoRoom, $"You were awarded the '{crest.Name}', but you had no room on your character for it!");

        c.PutInPack(new InventorySlot
        {
            ItemId = crest.Id,
            Known = IdLevel.All,
            Identified = true,
            Charges = (short)crest.Charges,
            // FRMCTYG.BAS:745 copies the item's curse onto the slot without equipping it, the same
            // as the chest route. No crest in MDATA3 is cursed - 0 of 12 - so this never fires; it
            // is here because the original writes it, not because it can do anything.
            SlotCursed = crest.Cursed != 0,
        });
        return (Award.Given, $"Congratulations!  For achieving the title of Guildmaster, you have been awarded the "
                    + $"'{crest.Name}'!\n\nMay the Crest help you with survival, exploration and bring you luck.");
    }

    // ---- storage ----

    /// <summary>
    /// The guildmasters as <c>world/guildmasters.bin</c> holds them (GuildmastersCodec): each holder by
    /// character id, or none for a seeded master, the name for display. A file that will not read is
    /// set aside, and the table read is empty and never saved this run - nor seeded, so the guild log
    /// gets no second set of appointments (Storage.WorldFiles).
    /// </summary>
    public static Guildmasters Load(string savesDir)
    {
        var t = Storage.WorldFiles.Read(new SaveFolder(savesDir).GuildmastersFile, Storage.Binary.GuildmastersCodec.Decode, () => new Guildmasters(), "the guildmasters", out bool readOnly);
        t._readOnly = readOnly;
        return t;
    }

    /// <summary>Set on a table whose file could not be read: never saved or seeded, so the file is not written over.</summary>
    private bool _readOnly;

    /// <summary>guildmasters.json's text, the 0.1 file, as 0.1 read it, nobody seeded; throws on text that is no such file (Storage.V01Reader).</summary>
    public static Guildmasters FromJson(string json) => JsonSerializer.Deserialize<Guildmasters>(json) ?? new Guildmasters();

    /// <summary>The table as 0.1 wrote guildmasters.json, indented (the size report's yardstick, and a 0.1 writer's).</summary>
    public string ToV01Json() => JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });

    public void Save(string savesDir)
    {
        try { Storage.WorldFiles.Write(new SaveFolder(savesDir).GuildmastersFile, Storage.Binary.GuildmastersCodec.Encode(this), _readOnly); }
        catch { }
    }
}
