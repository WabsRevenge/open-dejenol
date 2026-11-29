using System.Buffers.Binary;
using Mordor.Core.Import;

namespace Mordor.Core.Storage;

/// <summary>
/// Writes a <see cref="SaveWorld"/> as the original game's DATA folder (docs/design/SAVES-0.2.md 10.3,
/// the "0.2 to Original" cell): MDATA4, 6, 7, 8, 9, 10, 12, 13, 14 and 15, byte for byte as the
/// original's own <c>Put</c>s lay them out (<see cref="VbLayout"/>) - the inverse of
/// <see cref="OriginalSaves"/>, field for field, as docs/GAME_FILES.md's "Importing" tables describe
/// it read the other way.
///
/// - **MDATA4**: record 1 the version "1.1" (exactly, or mdrBetaUpdate converts every character,
///   MAINMOD.BAS:155), record 2 the count of characters, then the roster's slots from record 3: a
///   character's T5810, or a blank slot as the original's delete leaves it - the name thirty spaces
///   (FRMMENU.BAS:191) - so the record numbers hold. The count is exactly the characters written, as
///   every loader walks the count's worth of names (MAZEMOD.BAS:203-224). Every fixed string is padded
///   with spaces, as VB pads an assigned one; the original's <c>RTrim</c> strips spaces only.
/// - What the port works out and the original keeps in the record is worked out here as the original
///   would hold it: Att and Def (base, stats, best guild, the gear, and <see cref="Character.ADShift"/>),
///   StatMods, each guild's Att and Def (<see cref="Rules.GuildADSingle"/>), the experience cap
///   (fn13ED), the A/D interval (M59A1), hands used and worn per class (M5700, M586D), the weapon slots
///   (M5997), ItemEffects and ItemResistances (gatherItemEffects, MAINMOD2.BAS:1870-1900), Resistances
///   (recomputeEffects, MAINMOD2.BAS:2790-2820), and the record number (M5962).
/// - The world's files at the sizes the original makes them: MDATA8 901 Longs a level (sub0536),
///   MDATA10 15 levels of 200 areas (sub04A3), MDATA13 a record per monster and per item (sub05AA) with
///   its found counts (records 4 and 5) counted from the records, MDATA14 the twelve records and
///   "Nothing" (sub0595), MDATA6 and MDATA15 a shelf or pen per table index after the tables' stamps.
///
/// Names the original cannot hold (<see cref="NamesNeeded"/>) need a new name for the copy; nothing
/// is written until each has one. History text - Hall holders, guildmaster names, Library finders,
/// guild log lines, a raiser's name - is written with <c>?</c> for a character Windows-1252 lacks,
/// and a note. Lossy, each said in a note: a carried body (put down, as fn04CD does), the deepest
/// level kept with the automap, a room stamp from double to Single, anything 0.1 or 0.2 keeps that
/// the original has no place for (mods' data, Review flags, ids, MonstersSeen, ItemsSeen, ...).
///
/// The source is only read; the output goes into an empty folder; and it is read back with
/// <see cref="OriginalReader"/> and compared with the model, field for field the port keeps, before
/// the result says done. The original game itself has not been run on a written folder by any test:
/// docs/GAME_FILES.md says what the manual run under OTVDM must look at.
/// </summary>
public static class OriginalWriter
{
    /// <summary>The bytes of a name in MDATA4 (<c>Name As String * 30</c>).</summary>
    public const int NameBytes = 30;

    /// <summary>The original's DATA file of that number, MDATA&lt;n&gt;.MDR (gc1C10 to gc1C44, MAIN.TXT:580-593); not a saves-folder name.</summary>
    public static string Mdr(int n) => $"MDATA{n}.MDR";

    // ------------------------------------------------------------------ names

    /// <summary>Why the original cannot hold <paramref name="name"/> as a character's name beside the others, or null.</summary>
    private static string? NameProblem(string id, string name, IReadOnlyDictionary<string, string> names)
    {
        if (name.Trim() == "") return "it is empty";
        if (!Cp1252.TryEncode(name, out var bytes, out var missing))
            return $"it has {(missing.Count == 1 ? "a character" : "characters")} the original's code page, Windows-1252, has not: "
                   + string.Join(" ", missing.Select(m => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(m, 0) is System.Globalization.UnicodeCategory.Control or System.Globalization.UnicodeCategory.Format ? $"U+{(int)m[0]:X4}" : $"{m} (U+{char.ConvertToUtf32(m, 0):X4})"));
        if (bytes.Length > NameBytes) return $"it is {bytes.Length} bytes in Windows-1252, longer than the original's {NameBytes} (Name As String * 30)";
        if (name != name.TrimEnd(' ')) return "it ends in a space, which the original's fixed-length name drops";
        if (name.Contains('|')) return "it has a |, which the original refuses in a name (CHARCREA.BAS:129)";
        if (name.Contains('"')) return "it has a \", which the original's name box does not take (CHARCREA.BAS:420-424)";
        var same = names.Where(n => n.Key != id && string.Equals(n.Value, name, StringComparison.OrdinalIgnoreCase)).Select(n => $"\"{n.Value}\"").ToList();
        if (same.Count > 0) return $"it is the same name as {string.Join(", ", same)} ignoring case: the original loads a character by its name ignoring case (fn04CD), so only one would load";
        return null;
    }

    /// <summary>What needs a new name, with the names as they stand (id to name).</summary>
    public static List<RenameNeeded> NamesNeeded(IReadOnlyDictionary<string, string> names) =>
        names.OrderBy(n => n.Key, StringComparer.Ordinal)
             .Select(n => NameProblem(n.Key, n.Value, names) is string why ? new RenameNeeded(n.Key, n.Value, why) : null)
             .OfType<RenameNeeded>().ToList();

    /// <summary>Why <paramref name="name"/> will not do as the new name of <paramref name="id"/>, or null: the name rules (section 6), and the original's.</summary>
    public static string? RefuseName(string id, string name, IReadOnlyDictionary<string, string> names)
    {
        var (clean, problem) = NameRules.Clean(name);
        if (problem != Mordor.Core.NameProblem.None) return NameRules.Box(problem).Text;
        if (clean != name) return $"it is not as a name is stored (\"{clean}\": trimmed, NFC)";
        if (names.Any(n => n.Key != id && NameRules.Same(n.Value, name))) return "another character in the copy has that name";
        return NameProblem(id, name, new Dictionary<string, string>(names, StringComparer.Ordinal) { [id] = name });
    }

    // ------------------------------------------------------------------ the whole folder

    /// <summary>
    /// <paramref name="world"/> (with ids, <see cref="SaveWorld.AssignIds"/>) written as an original
    /// DATA folder into <paramref name="dest"/>, which must be empty or not there yet (throws before
    /// writing anything otherwise), against <paramref name="tables"/>. Status
    /// <see cref="ConversionStatus.RenamesNeeded"/> writes nothing.
    /// </summary>
    public static ConversionResult Write(SaveWorld world, string dest, OriginalTables tables, ConversionOptions? options = null)
    {
        var chars = V01Writer.Writable(world);
        var current = chars.ToDictionary(c => c.Id!, c => c.Name, StringComparer.Ordinal);
        var (names, still, renamed) = Conversion.ResolveNames(current, NamesNeeded, RefuseName, options);
        if (still.Count > 0)
        {
            var refused = new ConversionResult { Status = ConversionStatus.RenamesNeeded, Destination = dest };
            refused.Renames.AddRange(still);
            return refused;
        }
        Conversion.TakeEmptyDestination(dest);
        var result = new ConversionResult { Status = ConversionStatus.Done, Destination = dest };
        result.Renamed.AddRange(renamed);
        var files = Files(world, chars, names, renamed, tables, result.Notes);
        foreach (var (name, bytes) in files)
        {
            SafeFile.WriteAllBytes(Path.Combine(dest, name), bytes);
            result.Written.Add(name);
        }
        Verify(world, chars, names, renamed, dest, tables, result);
        return result;
    }

    /// <summary>The DATA folder's files, by name; nothing written.</summary>
    public static List<(string Name, byte[] Bytes)> Files(SaveWorld world, List<SavedCharacter> chars, IReadOnlyDictionary<string, string> names,
                                                       List<(string Id, string From, string To)> renamed, OriginalTables t, List<string> notes)
    {
        var files = new List<(string, byte[])>();
        var history = new History(notes, renamed);
        string? NameOf(string? id) => id != null && names.TryGetValue(id, out var n) ? n : null;

        // ---- MDATA4: the roster's slots from record 3, trailing blanks left off
        var byId = chars.ToDictionary(c => c.Id!, StringComparer.Ordinal);
        var slots = world.RosterIds!.ToList();
        while (slots.Count > 0 && (slots[^1] == null || !byId.ContainsKey(slots[^1]!))) slots.RemoveAt(slots.Count - 1);
        var mdata4 = new List<byte[]> { VarString(VbLayout.Version), Int16(slots.Count(s => s != null && byId.ContainsKey(s))) };
        for (int s = 0; s < slots.Count; s++)
        {
            if (slots[s] is string id && byId.TryGetValue(id, out var sc))
                mdata4.Add(CharacterRecord(sc.Character!, names[id], s + 3, t, notes, NameOf));
            else
            {
                var blank = new byte[VbLayout.Character.Size];
                Array.Fill(blank, (byte)' ', 0, NameBytes);   // the original's delete: Name = " ", the rest as it was (FRMMENU.BAS:191)
                mdata4.Add(blank);
            }
        }
        files.Add((Mdr(4), RandomFile(VbLayout.CharactersLen, mdata4)));
        foreach (var c in world.Characters.Where(c => !chars.Contains(c)))
            notes.Add($"{c.FileName} is not written: {(c.Status == CharacterStatus.Unreadable ? "it did not read (" + c.Reason + ")" : "it has no id")}");
        foreach (var c in chars)
        {
            var ch = c.Character!;
            string who = $"\"{names[c.Id!]}\"";
            if (ch.CarryingCharacterId != null || ch.CarryingCharacter != "")
                notes.Add($"{who} was carrying a body; the original keeps a carried body by its place in the morgue list and puts it down when the character is next loaded (fn04CD), so it is put down here");
            if (ch.Review != null) notes.Add($"{who}: the Review flag is not carried; the original has none");
            if (ch.Explored.Count > 0) notes.Add($"{who}: the character's own explored squares (the port's) have no place in the original; the shared automap (MDATA8) holds the world's");
        }
        var seen = chars.Where(c => c.Character!.MonstersSeen.Count > 0 || c.Character.ItemsSeen.Count > 0).Select(c => $"\"{names[c.Id!]}\"").ToList();
        if (seen.Count > 0) notes.Add($"the creatures and items each character has seen (the port's own record) have no place in the original: {string.Join(", ", seen)}");
        var tagged = chars.Where(c => c.Character!.ModsWhenLoaded is { Count: > 0 }).Select(c => $"\"{names[c.Id!]}\"").ToList();
        if (tagged.Count > 0) notes.Add($"the mods' tag (Mods) has no place in the original: {string.Join(", ", tagged)}");
        notes.Add("the characters' ids are not carried: the original refers to characters by name and by record");

        // ---- the world
        if (world.Store != null) files.Add((Mdr(6), StoreFile(world.Store, t, notes)));
        if (world.Guildmasters != null) files.Add((Mdr(7), GuildmastersFile(world.Guildmasters, NameOf, history)));
        if (world.Automap != null || world.Dungeon != null) files.Add((Mdr(8), AutomapFile(world.Automap ?? new SharedMap(), world.Dungeon, notes)));
        if (world.GuildLog != null) files.Add((Mdr(9), GuildLogFile(world.GuildLog, history, notes)));
        if (world.Dungeon != null) files.Add((Mdr(10), RoomsFile(world.Dungeon, t, notes)));
        if (world.PartiesById is { Count: > 0 }) files.Add((Mdr(12), PartiesFile(PartiesInOrder(world), NameOf)));
        if (world.Library != null) files.Add((Mdr(13), LibraryFile(world.Library, t, history, notes)));
        if (world.Records != null) files.Add((Mdr(14), HallFile(world.Records, history)));
        if (world.Confinement != null) files.Add((Mdr(15), PensFile(world.Confinement, t, notes)));

        if (world.ModFiles.Count > 0) notes.Add($"the mods' data is not carried (the original has no mods): {string.Join(", ", world.ModFiles.Keys)}");
        if (world.OtherFiles.Count > 0 || world.Folders.Count > 0)
            notes.Add("not carried (settings, logs, backups and other files are the source's): " + string.Join(", ", world.OtherFiles.Concat(world.Folders.Select(f => f + "/"))));
        history.Say();
        return files;
    }

    /// <summary>History text as the original holds it: a renamed character's exact name rewritten, 1252 with <c>?</c> for what it lacks, said once per field.</summary>
    private sealed class History(List<string> notes, List<(string Id, string From, string To)> renamed)
    {
        private readonly Dictionary<string, string> _to = renamed.GroupBy(r => r.From, StringComparer.Ordinal).Where(g => g.Count() == 1)
                                                                 .ToDictionary(g => g.Key, g => g.Single().To, StringComparer.Ordinal);
        private readonly List<string> _lossy = new();

        /// <summary>A holder's or finder's name: the new name if the character was renamed in the copy.</summary>
        public string Name(string name) => _to.TryGetValue(name, out var to) ? to : name;

        public byte[] Bytes(string text, string where)
        {
            byte[] b = Cp1252.EncodeLossy(text, out int replaced);
            if (replaced > 0) _lossy.Add($"{where} (\"{text}\")");
            return b;
        }

        public void Say()
        {
            if (_lossy.Count > 0)
                notes.Add("written with ? for characters Windows-1252 has not: " + string.Join("; ", _lossy));
        }
    }

    // ------------------------------------------------------------------ bytes

    private static byte[] Int16(int v) { var b = new byte[2]; BinaryPrimitives.WriteInt16LittleEndian(b, checked((short)v)); return b; }

    /// <summary>A variable-length String as <c>Put</c> writes it alone in a record: a 2-byte length and the characters.</summary>
    private static byte[] VarString(string s) => VarBytes(Cp1252.EncodeLossy(s, out _));

    private static byte[] VarBytes(byte[] text)
    {
        var b = new byte[2 + text.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(b, checked((ushort)text.Length));
        text.CopyTo(b, 2);
        return b;
    }

    /// <summary>A random-access file as VB leaves it: each record at <c>(n - 1) * Len</c>, zeros to the next, the last one as long as what was put there.</summary>
    public static byte[] RandomFile(int len, IReadOnlyList<byte[]> records)
    {
        if (records.Count == 0) return Array.Empty<byte>();
        var file = new byte[(records.Count - 1) * len + records[^1].Length];
        for (int i = 0; i < records.Count; i++)
        {
            if (records[i].Length > len) throw new ArgumentException($"record {i + 1} is {records[i].Length} bytes, past the file's Len {len}");
            records[i].CopyTo(file, i * len);
        }
        return file;
    }

    /// <summary>A record of a <see cref="VbType"/> filled field by field at its offsets.</summary>
    private sealed class Rec(VbType type)
    {
        public readonly byte[] Bytes = new byte[type.Size];

        private Span<byte> At(string path, VbKind kind)
        {
            var (offset, field) = type.Locate(path);
            if (field.Kind != kind) throw new InvalidOperationException($"{type.Name}.{path} is {field.Kind}, written as {kind}");
            return Bytes.AsSpan(offset, field.ElementSize);
        }

        /// <summary>An Integer; a value past -32768..32767 is held at the end of the range (said by the caller's check).</summary>
        public void I(string path, long v) => BinaryPrimitives.WriteInt16LittleEndian(At(path, VbKind.Integer), (short)Math.Clamp(v, short.MinValue, short.MaxValue));
        public void L(string path, long v) => BinaryPrimitives.WriteInt32LittleEndian(At(path, VbKind.Long), (int)Math.Clamp(v, int.MinValue, int.MaxValue));
        public void S(string path, float v) => BinaryPrimitives.WriteSingleLittleEndian(At(path, VbKind.Single), v);
        public void C(string path, long raw) => BinaryPrimitives.WriteInt64LittleEndian(At(path, VbKind.Currency), raw);
        public void B(string path, bool v) => I(path, v ? -1 : 0);

        /// <summary>A fixed string: the bytes, padded with spaces as VB pads an assigned one, cut at the field's length.</summary>
        public void F(string path, byte[] text)
        {
            var span = At(path, VbKind.FixedString);
            span.Fill((byte)' ');
            text.AsSpan(0, Math.Min(text.Length, span.Length)).CopyTo(span);
        }
    }

    // ------------------------------------------------------------------ MDATA4, a character

    /// <summary>
    /// One character's T5810 record (2887 bytes) as the original holds it in MDATA4 record
    /// <paramref name="recordNo"/>, under <paramref name="name"/> (which the original can hold:
    /// <see cref="NamesNeeded"/>). <paramref name="nameOf"/> gives a character's name by id.
    /// </summary>
    public static byte[] CharacterRecord(Character c, string name, int recordNo, OriginalTables t, List<string> notes, Func<string?, string?>? nameOf = null)
    {
        var r = new Rec(VbLayout.Character);
        string who = $"\"{name}\"";
        var itemById = t.Items.GroupBy(i => i.Id).ToDictionary(g => g.Key, g => g.First());
        Item? Lookup(short id) => itemById.TryGetValue(id, out var it) ? it : null;
        int RefOf(short id) { for (int i = 0; i < t.Items.Count; i++) if (t.Items[i].Id == id) return i; return -1; }
        void Range(string what, long v, long lo, long hi)
        {
            if (v < lo || v > hi) notes.Add($"{who}: {what} {v} is past what the original's field holds ({lo} to {hi}); written as {Math.Clamp(v, lo, hi)}");
        }

        if (!Cp1252.TryEncode(name, out var nameBytes, out _) || nameBytes.Length > NameBytes)
            throw new ArgumentException($"{who} is not a name the original can hold (OriginalWriter.NamesNeeded)");
        r.F("Name", nameBytes);
        int race = RaceData.All.ToList().FindIndex(x => x.Name == c.Race);
        int current = GuildData.All.ToList().FindIndex(g => g.Name == c.Guild.Guild);
        if (race < 0 || current < 0) throw new ArgumentException($"{who}: race {c.Race} or guild {c.Guild.Guild} is not in MDATA1");
        r.I("RaceIndex", race);
        r.I("Alignment", (int)c.Alignment);
        r.I("M5829", (int)c.Sex);
        r.S("Age", c.Age);
        Range("spell points", c.CurSpellPoints, short.MinValue, short.MaxValue);
        r.I("SpellPoints", c.CurSpellPoints);
        r.I("DungeonLevel", c.DungeonLevel);
        r.I("X", c.X + 1);
        r.I("Y", c.Y + 1);
        for (int i = 0; i < 6; i++)
        {
            r.I($"Stats({i})", c.Stats[i]);
            r.I($"StatMods({i})", c.StatWithMods(i, Lookup) - c.Stats[i]);
        }

        // ---- Att and Def: the running totals the import took ADShift from, put back together
        int statsAD = c.StatsADNow(Lookup);
        var (ga, gd) = Rules.BestGuildAD(c);
        int ia = c.Inventory.Where(s => s.Equipped).Sum(s => Lookup(s.ItemId)?.Att ?? 0);
        int id = c.Inventory.Where(s => s.Equipped).Sum(s => Lookup(s.ItemId)?.Def ?? 0);
        r.S("Att", Rules.BaseAD + statsAD + ga + ia + c.ADShift);
        r.S("Def", Rules.BaseAD + statsAD + gd + id + c.ADShift);

        // ---- the pack (slot 0 the Hands, empty) and the bank
        void Slot(string path, InventorySlot? s, string which)
        {
            if (s == null || s.ItemId <= 0) return;
            int rf = RefOf(s.ItemId);
            if (rf < 0) { notes.Add($"{who}: {which} holds item Id {s.ItemId}, which MDATA3 has not; left empty"); return; }
            var it = t.Items[rf];
            r.I(path + ".Att", it.Att);
            r.I(path + ".Def", it.Def);
            r.I(path + ".Ref", rf);
            r.I(path + ".Id", it.Id);
            r.I(path + ".Alignment", (int)s.Alignment);
            r.I(path + ".Charges", s.Charges);
            r.I(path + ".Equipped", s.Equipped ? 1 : 0);                                 // mc0192
            r.I(path + ".IdLevel", 3 - (int)s.Known);                                     // counted down, 0 complete
            r.I(path + ".Cursed", s.SlotCursed ? (it.Cursed != 0 ? it.Cursed : 1) : 0);   // Items(Ref).Cursed, or mc030C
        }
        for (int i = 1; i < Character.PackSize; i++) Slot($"Pack({i})", c.Pack[i], $"pack slot {i + 1}");
        if (c.Bank.Count > Character.BankSlots) notes.Add($"{who}: the bank's slots past {Character.BankSlots} have no place in the original; dropped");
        for (int i = 0; i < Math.Min(c.Bank.Count, Character.BankSlots); i++) Slot($"M5860({i})", c.Bank[i], $"bank slot {i + 1}");

        // ---- what the equipping keeps count of (sub0F74, MAINMOD2.BAS:1835-1848): hands, per class, the weapons
        r.I("M5700", c.HandsUsed(Lookup));
        var weapons = new List<int>();
        for (int i = 1; i < Character.PackSize; i++)
        {
            var s = c.Pack[i];
            if (s == null || !s.Equipped || Lookup(s.ItemId) is not Item it) continue;
            int cls = Character.WearClassOf(it);
            if (cls >= 0 && cls <= 35) r.I($"M586D({cls})", c.WornOfClass(cls, Lookup));
            if (cls == 0) weapons.Add(RefOf(s.ItemId));
        }
        r.I("M5997(0)", weapons.Count > 0 ? weapons[0] : -1);
        r.I("M5997(1)", weapons.Count > 1 ? weapons[1] : -1);

        // ---- gatherItemEffects (MAINMOD2.BAS:1870-1900): the worn items that fit, their effect and resistance bits
        int itemEffects = 0;
        var itemRes = new int[Effects.ResistanceKinds];
        foreach (var s in c.Inventory.Where(s => s.Equipped))
        {
            if (s.Alignment != ItemAlignment.Unaligned && (int)s.Alignment - 1 != (int)c.Alignment) continue;
            if (Lookup(s.ItemId) is not Item it) continue;
            for (int b = 0; b < 6; b++) if ((it.Abilities & (1 << b)) != 0) itemEffects |= 1 << b;
            for (int b = 0; b < Effects.ResistanceKinds; b++) if ((it.ResistanceFlags & (1 << b)) != 0) itemRes[b] = 90;
        }
        r.L("ItemEffects", itemEffects);
        // recomputeEffects (MAINMOD2.BAS:2790-2820): the race's, an item's 90 over it, a spell's if higher
        var raceRes = RaceData.All[race].Resistances;
        for (int b = 0; b < Effects.ResistanceKinds; b++)
        {
            r.I($"ItemResistances({b})", itemRes[b]);
            int res = b < raceRes.Length ? raceRes[b] : 0;
            if (itemRes[b] > 0) res = itemRes[b];
            if (c.SpellResist[b] > res) res = c.SpellResist[b];
            r.I($"Resistances({b})", res);
            r.I($"SpellResistances({b})", c.SpellResist[b]);
        }
        r.L("SpellEffects", c.SpellEffects);

        r.I("Facing", c.Facing);
        r.C("M579B", VbCurrency.FromDouble(c.Guild.Experience).Raw);
        r.C("Gold", c.GoldOnHand.Raw);
        r.C("BankGold", c.GoldInBank.Raw);
        r.I("Hits", c.CurHits);
        r.I("MaxHits", c.MaxHits);
        r.I("M56AF", c.Swings);
        r.I("CurrentGuild", current);

        // ---- the guilds, by index; the current guild's experience also in its slot
        foreach (var m in c.Guilds)
        {
            int g = GuildData.All.ToList().FindIndex(x => x.Name == m.Guild);
            if (g < 0 || g > 15) { notes.Add($"{who}: guild {m.Guild} is not one of MDATA1's sixteen; dropped"); continue; }
            string p = $"GuildsJoined({g})";
            r.I(p + ".Level", m.Level);
            r.C(p + ".M579B", VbCurrency.FromDouble(m.Experience).Raw);
            r.I(p + ".M55CB", m.QuestType);
            r.I(p + ".M57A9", m.QuestTarget);
            r.B(p + ".M57B2", m.QuestDone);
            var (sa, sd) = Rules.GuildADSingle(m.Guild, m.Level);
            r.S(p + ".Att", sa);
            r.S(p + ".Def", sd);
        }

        // ---- companions: a companion, or what an empty slot's last one left (CHARCREA.BAS:257-260 for a fresh one)
        for (int s = 0; s < CompanionSlots.Slots; s++)
        {
            string p = $"Companions({s})";
            var comp = c.Companions[s];
            var rec = comp ?? c.Companions.Remains(s);
            if (rec == null)
            {
                r.F(p + ".Name", new[] { (byte)' ' });
                r.I(p + ".Ref", -1);
                r.I(p + ".M57D4", -1);
                continue;
            }
            r.F(p + ".Name", Cp1252.EncodeLossy(rec.Name, out int lost));
            if (lost > 0) notes.Add($"{who}: companion {s + 1}'s name \"{rec.Name}\" written with ? for characters Windows-1252 has not");
            r.I(p + ".Ref", comp == null ? -1 : rec.Ref);
            r.I(p + ".M57D4", rec.MonsterId);
            r.I(p + ".Hits", rec.Hits);
            r.I(p + ".MaxHits", rec.MaxHits);
            r.I(p + ".Alignment", (int)rec.Alignment - 1);   // the foe's 0 to 2; the port keeps the item scheme, one more
            if (comp != null && comp.Ref >= 0 && comp.Ref < t.Monsters.Count)
            {
                r.I(p + ".Att", t.Monsters[comp.Ref].Att);
                r.I(p + ".Def", t.Monsters[comp.Ref].Def);
            }
            r.I(p + ".BindingLevel", rec.BindingLevel);
            r.I(p + ".IdLevel", rec.IdLevel);
        }
        // Companions(4), past the four mc00E0 walks, stays zero as a new character's (CHARCREA.BAS:256 sets 0 to 3)

        r.I("M58DC", c.RaiseKind);
        r.I("M58E9", c.RaiseChance);
        if (c.RaisedBy != "")
        {
            r.F("M58F9", Cp1252.EncodeLossy(c.RaisedBy, out int lost));
            if (lost > 0) notes.Add($"{who}: the raiser's name \"{c.RaisedBy}\" written with ? for characters Windows-1252 has not");
        }
        // never assigned, the raiser's name is NULs, as a new character's is

        // ---- the tallies (M5906) and the Control Panel (M5914)
        r.C("M5906(0)", VbCurrency.FromDouble(c.Kills).Raw);
        r.C("M5906(1)", VbCurrency.FromDouble(c.Deaths).Raw);
        r.C("M5906(2)", VbCurrency.FromDouble(c.Complications).Raw);
        r.C("M5906(3)", VbCurrency.FromDouble(c.MonsterQuestsDone).Raw);
        r.C("M5906(4)", VbCurrency.FromDouble(c.ItemQuestsDone).Raw);
        r.C("M5906(5)", VbCurrency.FromDouble(c.PlaySeconds).Raw);
        r.C("M5906(6)", VbCurrency.FromDouble(c.CreatedOn).Raw);
        r.B("M5914(0)", c.Options.AutoChangeLevel);
        r.B("M5914(1)", true);   // set at creation (CHARCREA.BAS:250) and read by nothing the port knows of
        r.B("M5914(2)", c.Options.Hide);
        r.B("M5914(3)", c.Options.PreloadCharacter);
        r.B("M5914(4)", c.Options.NoPerceptionMessages);
        r.I("M5914(5)", c.CombatSetting);

        // ---- ailments: 0 to 2 held as levels, 3 to 6 the visible states
        r.I("Ailments(0)", c.PoisonLevel != 0 ? c.PoisonLevel : c.Poisoned ? 1 : 0);
        r.I("Ailments(1)", c.DiseaseLevel != 0 ? c.DiseaseLevel : c.Diseased ? 1 : 0);
        r.I("Ailments(2)", c.ParalysisLevel);
        r.B("Ailments(3)", c.Levitating);
        r.B("Ailments(4)", c.InvisibleNow);
        r.B("Ailments(5)", c.SeeingInvisible);
        r.I("Ailments(6)", c.Protection);

        // ---- death: 0 alive, 1 Dead, 2 Stoned ... 8 Rock (gv0814)
        int death = !c.IsDead ? 0 : c.CauseOfDeath == Rules.DeathOrdinary ? (c.Stoned ? Rules.DeathStoned : 1) : c.CauseOfDeath;
        if (!c.IsDead && c.Stoned) notes.Add($"{who} is stoned and not dead; the original keeps stone as a death state, so it is not written");
        r.I("DeathState", death);
        r.I("M5943", c.CarryingCompanion is >= 0 and < CompanionSlots.Slots ? c.CarryingCompanion : -1);

        byte[] pw = Cp1252.EncodeLossy(c.Password == "" ? Character.NoPassword : c.Password, out int pwLost);
        if (pw.Length > 10 || pwLost > 0) notes.Add($"{who}: the password is cut to the original's ten characters of Windows-1252");
        r.F("M594C", pw);

        // ---- the windows, in twips (pixels at 96 dpi, 15 twips each)
        var win = c.Windows;
        for (int i = 0; i < win.Length && i < 20; i++)
        {
            string p = $"M5958({i})";
            r.L(p + ".M425F", (long)Math.Round(win[i].Left * WindowLayout.TwipsPerPixel));
            r.L(p + ".M4258", (long)Math.Round(win[i].Top * WindowLayout.TwipsPerPixel));
            r.L(p + ".M4216", (long)Math.Round(win[i].Width * WindowLayout.TwipsPerPixel));
            r.L(p + ".M420C", (long)Math.Round(win[i].Height * WindowLayout.TwipsPerPixel));
            r.I(p + ".M5801", win[i].State);
        }

        r.I("M5962", recordNo);
        r.L("M5970", c.ExperienceCap());
        r.I("M59A1", Rules.AdIntervalOf(c.Guild.Guild, c.Guild.Level));
        for (int i = 0; i < SpellBuffers.Count && i < 10; i++) r.I($"M59B0({i})", c.Buffers[i]);
        r.I("M59BB", c.Area ?? -1);
        r.I("Sanctuary.M4E78", c.SanctuaryX);
        r.I("Sanctuary.M4E7D", c.SanctuaryY);
        r.I("Sanctuary.Level", c.SanctuaryLevel);
        r.B("M59F4(0)", c.LostLevel);
        r.B("M59F4(1)", c.LostPosition);
        r.B("M59F4(2)", c.LostFacing);
        return r.Bytes;
    }

    // ------------------------------------------------------------------ the world's files

    /// <summary>MDATA6: the stamp, MDATA3's stamp, the count, then a shelf (T5755) per item table index: M5766 the index and Id the item's when stocked, Align(0-3) the U G N E counts.</summary>
    private static byte[] StoreFile(StoreStock store, OriginalTables t, List<string> notes)
    {
        var recs = new List<byte[]> { VarString(VbLayout.Version), Int16(t.ItemStamp), Int16(t.Items.Count) };
        var placed = new HashSet<short>();
        for (int i = 0; i < t.Items.Count; i++)
        {
            var r = new Rec(VbLayout.Shelf);
            short id = t.Items[i].Id;
            if (placed.Add(id) && store.Counts(id) is int[] counts && counts.Any(n => n > 0))
            {
                r.I("M5766", i);
                r.I("Id", id);
                for (int a = 0; a < 4; a++) r.I($"Align({a})", counts[a]);
            }
            recs.Add(r.Bytes);
        }
        var known = t.Items.Select(i => i.Id).ToHashSet();
        foreach (var k in store.Shelf.Keys.Where(k => !short.TryParse(k.Split(':')[0], out short sid) || !known.Contains(sid)))
            notes.Add($"the store's shelf {k} is of an item MDATA3 has not; dropped");
        return RandomFile(VbLayout.StoreLen, recs);
    }

    /// <summary>MDATA15: the stamp, MDATA5's stamp, the count, then a pen (T5755) per monster table index: Align(0-2) the Good, Neutral, Evil counts (the port's alignment less one).</summary>
    private static byte[] PensFile(Confinement pens, OriginalTables t, List<string> notes)
    {
        if (pens.KeyedBy != Confinement.ByRef)
        {
            pens = Confinement.FromJson(pens.ToV01Json()) ?? new Confinement();
            pens.FromIdKeys(t.Monsters);
        }
        var recs = new List<byte[]> { VarString(VbLayout.Version), Int16(t.MonsterStamp), Int16(t.Monsters.Count) };
        var counts = new Dictionary<int, int[]>();
        foreach (var (rf, align, n) in pens.Entries)
        {
            if (rf < 0 || rf >= t.Monsters.Count || align is < ItemAlignment.Good or > ItemAlignment.Evil)
            { notes.Add($"the pen {rf}:{(int)align} has no place in MDATA15; dropped"); continue; }
            if (!counts.TryGetValue(rf, out var a)) counts[rf] = a = new int[3];
            a[(int)align - 1] = n;
        }
        for (int i = 0; i < t.Monsters.Count; i++)
        {
            var r = new Rec(VbLayout.Shelf);
            if (counts.TryGetValue(i, out var a) && a.Any(n => n > 0))
            {
                r.I("M5766", i);
                r.I("Id", t.Monsters[i].Id);
                for (int k = 0; k < 3; k++) r.I($"Align({k})", a[k]);
            }
            recs.Add(r.Bytes);
        }
        return RandomFile(VbLayout.PensLen, recs);
    }

    /// <summary>MDATA7: the stamp, then per guild (record guild + 2) a T564C: a variable-length name and an Integer level; no master is "".</summary>
    private static byte[] GuildmastersFile(Guildmasters gm, Func<string?, string?> nameOf, History history)
    {
        var recs = new List<byte[]> { VarString(VbLayout.Version) };
        for (int g = 0; g < GuildData.All.Count; g++)
        {
            var h = gm.Held.TryGetValue(g, out var held) ? held : null;
            string name = h == null ? "" : h.Id != null && nameOf(h.Id) is string n ? n : history.Name(h.Name);
            var text = VarBytes(history.Bytes(name, $"the {GuildData.All[g].Name} guildmaster"));
            var rec = new byte[text.Length + 2];
            text.CopyTo(rec, 0);
            BinaryPrimitives.WriteInt16LittleEndian(rec.AsSpan(text.Length), (short)Math.Clamp(h?.Level ?? 0, short.MinValue, short.MaxValue));
            recs.Add(rec);
        }
        return RandomFile(VbLayout.GuildmastersLen, recs);
    }

    /// <summary>
    /// MDATA8: the stamp, the deepest level reached, then per level 901 Longs (sub0536), square x, y of
    /// level L at record <c>(L - 1) * 900 + x + 30 * (y - 1) + 2</c> (fn0A34): its recorded flags, the
    /// squares worked out (the same word, mdrmazPerceiveSquare) and the been-here bit (gc1D50) if stood on.
    /// </summary>
    private static byte[] AutomapFile(SharedMap map, DungeonState? dungeon, List<string> notes)
    {
        const int Squares = 900, PerLevel = 901, Levels = 15;
        var words = new long[Levels * PerLevel];
        int dropped = 0;
        bool noticedApart = false;
        bool Place(int level, int index, long bits)
        {
            if (level < 1 || level > Levels || index < 0 || index >= Squares) { dropped++; return false; }
            words[(level - 1) * Squares + index] |= bits;
            return true;
        }
        static bool Key(string k, out int level, out int index)
        {
            level = index = 0;
            int colon = k.IndexOf(':');
            return colon > 0 && int.TryParse(k[..colon], out level) && int.TryParse(k[(colon + 1)..], out index);
        }
        foreach (var (k, flags) in map.Seen)
            if (Key(k, out int l, out int i)) Place(l, i, flags);
        foreach (var (k, bits) in map.Noticed)
        {
            if (!Key(k, out int l, out int i)) continue;
            long word = bits.Where(b => b is >= 0 and < 32).Aggregate(0L, (w, b) => w | (1L << b));
            if ((word & ~(map.Seen.TryGetValue(k, out long s) ? s : 0)) != 0) noticedApart = true;
            Place(l, i, word);
        }
        foreach (var (l, cells) in map.Explored)
            foreach (int i in cells) Place(l, i, 1L << OriginalSaves.BeenHereBit);
        if (dropped > 0) notes.Add($"{dropped} automap squares are past the original's fifteen levels of 30 by 30; dropped");
        if (noticedApart) notes.Add("the automap's worked-out squares and its recorded flags are one word in the original; squares worked out without the flag recorded now have it");
        int deepest = dungeon?.DeepestReached ?? 1;
        var recs = new List<byte[]> { VarString(VbLayout.Version), Int16(deepest) };
        foreach (long w in words)
        {
            var b = new byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(b, unchecked((int)(uint)(w & 0xFFFFFFFF)));
            recs.Add(b);
        }
        return RandomFile(VbLayout.AutomapLen, recs);
    }

    /// <summary>MDATA9 (Binary, sub0578): an Integer count, then each entry an Integer guild, a Long day, an Integer length and the 1252 text with no prefix.</summary>
    private static byte[] GuildLogFile(IReadOnlyList<GuildLog.Entry> entries, History history, List<string> notes)
    {
        var s = new MemoryStream();
        var two = new byte[2];
        var four = new byte[4];
        int kept = Math.Min(entries.Count, short.MaxValue);
        if (kept < entries.Count) notes.Add($"the guild log's {entries.Count} entries are past the original's Integer count; the first {kept} are written");
        BinaryPrimitives.WriteInt16LittleEndian(two, (short)kept); s.Write(two);
        for (int i = 0; i < kept; i++)
        {
            var e = entries[i];
            byte[] text = history.Bytes(e.Text, $"guild log entry {i + 1}");
            BinaryPrimitives.WriteInt16LittleEndian(two, (short)e.Guild); s.Write(two);
            BinaryPrimitives.WriteInt32LittleEndian(four, (int)Math.Clamp(e.Day, int.MinValue, int.MaxValue)); s.Write(four);
            BinaryPrimitives.WriteInt16LittleEndian(two, (short)Math.Min(text.Length, short.MaxValue)); s.Write(two);
            s.Write(text, 0, Math.Min(text.Length, short.MaxValue));
        }
        return s.ToArray();
    }

    /// <summary>
    /// MDATA10 (sub04A3): record 1 the 15 levels, records 2-16 each level's respawn tally (the port's,
    /// or the level's area count from MDATA11 where it has none), then per level 200 areas of four Foes
    /// (T4E8B) and a Fight (T4F0B), area a of level L from record <c>(a - 1) * 5 + 17 + (L - 1) * 1000</c> (fn0E38).
    /// </summary>
    private static byte[] RoomsFile(DungeonState d, OriginalTables t, List<string> notes)
    {
        const int Levels = 15, Areas = 200;
        var recs = new List<byte[]> { Int16(Levels) };
        for (int l = 1; l <= Levels; l++)
            recs.Add(Int16(d.Tally.TryGetValue(l, out int tally) ? tally : l - 1 < t.LevelAreas.Count ? t.LevelAreas[l - 1] : 0));
        for (int i = 0; i < Levels * Areas * 5; i++) recs.Add(new byte[i % 5 == 4 ? VbLayout.Fight.Size : VbLayout.Foe.Size]);
        int dropped = 0, stamps = 0, extraFoes = 0;
        foreach (var (key, room) in d.Rooms)
        {
            int colon = key.IndexOf(':');
            if (colon <= 0 || !int.TryParse(key[..colon], out int level) || !int.TryParse(key[(colon + 1)..], out int area)
                || level < 1 || level > Levels || area < 1 || area > Areas) { dropped++; continue; }
            int first = (area - 1) * 5 + 17 + (level - 1) * 1000;
            for (int s = 0; s < room.Foes.Length; s++)
            {
                var f = room.Foes[s];
                if (s >= 4) { if (!DungeonState.Same(f, new FoeSlot())) extraFoes++; continue; }
                var r = new Rec(VbLayout.Foe);
                r.I("Att", f.Att); r.I("Def", f.Def); r.I("Hits", f.Hits); r.I("MaxHits", f.MaxHits);
                r.I("Alignment", f.Alignment); r.I("Engaged", f.Engaged); r.I("Ref", f.Ref); r.I("GroupCount", f.GroupCount);
                float stamp = (float)f.Stamp;
                if (stamp != f.Stamp) stamps++;
                r.S("M4EE6", stamp);
                r.I("IdLevel", f.IdLevel); r.I("M4EF9", f.JoinOffer); r.I("KnownAs", f.KnownAs);
                recs[first - 1 + s] = r.Bytes;
            }
            var fight = new Rec(VbLayout.Fight);
            fight.I("TreasureClass", room.TreasureClass);
            fight.I("M4F24", room.Lead);
            fight.C("Gold", VbCurrency.FromDecimal(room.Gold).Raw);
            fight.I("ChestTrap", room.ChestTrap);
            fight.I("ChestLock", room.ChestLock);
            recs[first - 1 + 4] = fight.Bytes;
        }
        if (dropped > 0) notes.Add($"{dropped} rooms are past the original's fifteen levels of 200 areas; dropped");
        if (extraFoes > 0) notes.Add($"{extraFoes} standing groups past a room's four Foes() records have no place in MDATA10; dropped");
        if (stamps > 0) notes.Add($"{stamps} room time stamps are kept to a Single's precision, as the original keeps them (M4EE6)");
        return RandomFile(VbLayout.RoomsLen, recs);
    }

    /// <summary>The remembered parties in the order MDATA12 holds them: by the leader's roster slot (the record order), then by id.</summary>
    public static List<KeyValuePair<string, List<string>>> PartiesInOrder(SaveWorld world)
    {
        var slot = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int s = 0; s < (world.RosterIds?.Count ?? 0); s++) if (world.RosterIds![s] is string id) slot.TryAdd(id, s);
        return (world.PartiesById ?? new()).OrderBy(p => slot.TryGetValue(p.Key, out int s) ? s : int.MaxValue).ThenBy(p => p.Key, StringComparer.Ordinal).ToList();
    }

    /// <summary>MDATA12 (fn179B): an Integer count, then four variable-length names a party, the leader's first, "" for none.</summary>
    private static byte[] PartiesFile(List<KeyValuePair<string, List<string>>> parties, Func<string?, string?> nameOf)
    {
        var groups = parties.Where(p => nameOf(p.Key) != null).ToList();
        var recs = new List<byte[]> { Int16(groups.Count) };
        foreach (var (leader, members) in groups)
        {
            var names = new List<string> { nameOf(leader)! };
            names.AddRange(members.Select(nameOf).OfType<string>().Take(3));
            while (names.Count < 4) names.Add("");
            recs.AddRange(names.Select(VarString));
        }
        return RandomFile(VbLayout.PartiesLen, recs);
    }

    /// <summary>
    /// MDATA13 (sub05AA): the stamp, the monster and item counts, the monsters and items found (the
    /// records with a grade, as the game counts them up, MONSMOD.BAS:3978-3979), then a T5BF1 per
    /// monster table index and per item table index; an empty one as a new file's: the Id, the name
    /// and place in spaces, M5C14 0 for a monster and -1 for an item.
    /// </summary>
    private static byte[] LibraryFile(Librarian.Store lib, OriginalTables t, History history, List<string> notes)
    {
        var monsters = new List<byte[]>();
        var items = new List<byte[]>();
        int monFound = 0, itemFound = 0;
        byte[] Record(LibraryRecord? e, short id, bool monster, string where)
        {
            var r = new Rec(VbLayout.Library);
            r.I("Id", e != null && e.Id != 0 ? e.Id : id);
            r.F("M5C09", Array.Empty<byte>());
            r.F("M5C2F", Array.Empty<byte>());
            r.I("M5C14", monster ? 0 : -1);
            if (e == null) return r.Bytes;
            r.I("IdLevel", e.Known);
            r.C("M5C00", VbCurrency.FromDouble(e.NSeen).Raw);
            r.F("M5C09", history.Bytes(history.Name(e.Name), where + "'s finder"));
            r.I("M5C14", e.MonId);
            r.L("M5C21", e.LastSeen);
            r.F("M5C2F", history.Bytes(e.Location, where + "'s place"));
            r.I("M5C3D", e.NDeaths);
            return r.Bytes;
        }
        var used = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < t.Monsters.Count; i++)
        {
            string key = "mr:" + i;
            var e = lib.Entries.TryGetValue(key, out var found) ? found : null;
            if (e != null) used.Add(key);
            if (e != null && e.Known != 0) monFound++;
            monsters.Add(Record(e, t.Monsters[i].Id, true, $"the Library's {t.Monsters[i].Name}"));
        }
        var placed = new HashSet<short>();
        for (int j = 0; j < t.Items.Count; j++)
        {
            short id = t.Items[j].Id;
            string key = "i:" + id;
            var e = placed.Add(id) && lib.Entries.TryGetValue(key, out var found) ? found : null;
            if (e != null) used.Add(key);
            if (e != null && e.Known != 0) itemFound++;
            items.Add(Record(e, id, false, $"the Library's {t.Items[j].Name}"));
        }
        foreach (var k in lib.Entries.Keys.Where(k => !used.Contains(k) && lib.Entries[k] != null))
            notes.Add($"the Library's record {k} is of nothing in MDATA3 or MDATA5's tables; dropped");
        var recs = new List<byte[]> { VarString(VbLayout.Version), Int16(t.Monsters.Count), Int16(t.Items.Count), Int16(monFound), Int16(itemFound) };
        recs.AddRange(monsters);
        recs.AddRange(items);
        return RandomFile(VbLayout.LibraryLen, recs);
    }

    /// <summary>MDATA14 (sub0595): a T73E9 per record, record k + 1 for record k, then "Nothing"; no stamp (sub0595 writes the first record over it).</summary>
    private static byte[] HallFile(HallRecords hall, History history)
    {
        var recs = new List<byte[]>();
        foreach (HallRecords.Kind k in Enum.GetValues<HallRecords.Kind>())
        {
            var rec = hall.For(k);
            var r = new Rec(VbLayout.Hall);
            r.C("M73F5", rec.Value.Raw);
            r.F("M73FE", history.Bytes(history.Name(rec.Holder), $"the Hall's {HallRecords.Heading(k)}"));
            r.L("M7406", rec.Day);
            recs.Add(r.Bytes);
        }
        var nothing = new Rec(VbLayout.Hall);
        nothing.F("M73FE", Cp1252.EncodeLossy("Nothing", out _));
        recs.Add(nothing.Bytes);
        return RandomFile(VbLayout.HallLen, recs);
    }

    // ------------------------------------------------------------------ read back

    /// <summary>
    /// The folder read back with <see cref="OriginalReader"/> and compared with the model: every
    /// character field for field as the port keeps it (the name the copy's, a carried body put down,
    /// what the original has no place for left out), the roster's slots, the parties, and the world.
    /// </summary>
    private static void Verify(SaveWorld world, List<SavedCharacter> chars, IReadOnlyDictionary<string, string> names,
                               List<(string Id, string From, string To)> renamed, string dest, OriginalTables t, ConversionResult result)
    {
        SaveWorld back;
        try { back = OriginalReader.Read(dest, t.Items, t.Monsters); }
        catch (Exception e) { result.Mismatches.Add($"the folder does not read: {e.GetType().Name}: {e.Message}"); result.Status = ConversionStatus.NotVerified; return; }
        foreach (var n in back.OriginalNotes.Where(n => n.Kind == NoteKind.Refused)) result.Mismatches.Add("the reader refuses: " + n);
        result.Mismatches.AddRange(Compare(world, chars, names, renamed, back));
        if (result.Mismatches.Count > 0) result.Status = ConversionStatus.NotVerified;
    }

    /// <summary>
    /// Where <paramref name="back"/> (an original folder read back) differs from what the model meant,
    /// in words; empty when it is the same in every field the port keeps and the original holds.
    /// Public for the tests' round trips.
    /// </summary>
    public static List<string> Compare(SaveWorld world, List<SavedCharacter> chars, IReadOnlyDictionary<string, string> names,
                                       List<(string Id, string From, string To)> renamed, SaveWorld back)
    {
        var bad = new List<string>();
        var history = new History(new List<string>(), renamed);
        string Hist(string s) => Cp1252.Decode(Cp1252.EncodeLossy(history.Name(s), out _));

        // ---- the characters, by record
        var byId = chars.ToDictionary(c => c.Id!, StringComparer.Ordinal);
        var slots = world.RosterIds!.ToList();
        while (slots.Count > 0 && (slots[^1] == null || !byId.ContainsKey(slots[^1]!))) slots.RemoveAt(slots.Count - 1);
        var meantRoster = slots.Select(s => s != null && byId.ContainsKey(s) ? names[s] : "").ToList();
        if (!(back.RosterRecords ?? new()).SequenceEqual(meantRoster)) bad.Add("MDATA4's records hold other names or blanks than the roster's slots");
        for (int s = 0; s < slots.Count; s++)
        {
            if (slots[s] is not string id || !byId.TryGetValue(id, out var sc)) continue;
            var got = back.CharacterIn(OriginalReader.RecordName(s + 3))?.Character;
            if (got == null) { bad.Add($"MDATA4 record {s + 3} (\"{names[id]}\") does not read back"); continue; }
            string want = PortFields(sc.Character!, names[id], Hist), have = PortFields(got, got.Name, s2 => s2);
            if (want != have) bad.Add($"MDATA4 record {s + 3} (\"{names[id]}\") reads back otherwise: {FirstDifference(want, have)}");
        }

        // ---- parties
        string Party(string leader, IEnumerable<string> members) => leader + ": " + string.Join(",", members);
        var meantParties = PartiesInOrder(world).Where(p => names.ContainsKey(p.Key))
            .Select(p => Party(names[p.Key], new[] { names[p.Key] }.Concat(p.Value.Where(names.ContainsKey).Select(m => names[m]).Take(3)))).ToList();
        var backParties = back.Parties.Select(p => Party(p.Leader, p.Members)).ToList();
        if (!meantParties.SequenceEqual(backParties)) bad.Add("MDATA12's parties read back otherwise");

        // ---- the world
        string Json(object? o) => System.Text.Json.JsonSerializer.Serialize(o);
        if (world.Store != null && Json(world.Store.Shelf.Where(kv => kv.Value > 0).OrderBy(kv => kv.Key, StringComparer.Ordinal))
                                != Json(back.Store?.Shelf.OrderBy(kv => kv.Key, StringComparer.Ordinal)))
            bad.Add("MDATA6's shelves read back otherwise");
        if (world.Confinement != null && world.Confinement.KeyedBy == Confinement.ByRef
            && Json(world.Confinement.Pens.Where(kv => kv.Value > 0).OrderBy(kv => kv.Key, StringComparer.Ordinal))
               != Json(back.Confinement?.Pens.OrderBy(kv => kv.Key, StringComparer.Ordinal)))
            bad.Add("MDATA15's pens read back otherwise");
        if (world.Guildmasters != null)
        {
            string G(Guildmasters gm, Func<Guildmasters.Holder, string> name) =>
                string.Join(",", gm.Held.Where(h => h.Value != null && h.Value.Name != "").OrderBy(h => h.Key).Select(h => $"{h.Key}:{name(h.Value)}:{h.Value.Level}"));
            string want = G(world.Guildmasters, h => h.Id != null && names.TryGetValue(h.Id, out var n) ? n : Hist(h.Name));
            if (back.Guildmasters == null || want != G(back.Guildmasters, h => h.Name)) bad.Add("MDATA7's guildmasters read back otherwise");
        }
        if (world.Automap != null && back.Automap != null)
        {
            // the original keeps one word a square: the recorded flags and the squares worked out together,
            // the been-here bit apart; squares past fifteen levels of 30 by 30 have no place
            static bool Placed(string k) => k.IndexOf(':') is int c && c > 0 && int.TryParse(k[..c], out int l) && int.TryParse(k[(c + 1)..], out int i)
                                            && l is >= 1 and <= 15 && i is >= 0 and < 900;
            var words = new SortedDictionary<string, long>(StringComparer.Ordinal);
            foreach (var (k, f) in world.Automap.Seen) if (Placed(k)) words[k] = (words.TryGetValue(k, out long w0) ? w0 : 0) | f;
            foreach (var (k, bits) in world.Automap.Noticed)
                if (Placed(k)) words[k] = (words.TryGetValue(k, out long w1) ? w1 : 0) | bits.Where(b => b is >= 0 and < 32).Aggregate(0L, (a, b) => a | (1L << b));
            string want = Json(new
            {
                Explored = world.Automap.Explored.Where(e => e.Key is >= 1 and <= 15).Select(e => (e.Key, Cells: e.Value.Where(i => i is >= 0 and < 900).Distinct().Order().ToList()))
                    .Where(e => e.Cells.Count > 0).OrderBy(e => e.Key).Select(e => $"{e.Key}:{string.Join("/", e.Cells)}"),
                Seen = words.Select(kv => (kv.Key, Word: kv.Value & 0xFFFFFFFFL & ~(1L << OriginalSaves.BeenHereBit))).Where(kv => kv.Word != 0).Select(kv => $"{kv.Key}={kv.Word}"),
            });
            string have = Json(new
            {
                Explored = back.Automap.Explored.Where(e => e.Value.Count > 0).OrderBy(e => e.Key).Select(e => $"{e.Key}:{string.Join("/", e.Value.Order())}"),
                Seen = back.Automap.Seen.Where(s => s.Value != 0).OrderBy(s => s.Key, StringComparer.Ordinal).Select(s => $"{s.Key}={s.Value}"),
            });
            if (want != have) bad.Add("MDATA8's automap reads back otherwise");
        }
        if (world.GuildLog != null && Json(world.GuildLog.Select(e => $"{e.Guild} {e.Day} {Hist(e.Text)}")) != Json(back.GuildLog?.Select(e => $"{e.Guild} {e.Day} {e.Text}")))
            bad.Add("MDATA9's guild log reads back otherwise");
        if (world.Dungeon != null)
        {
            string Rooms(DungeonState d) => Json(d.Rooms.Where(r => !DungeonState.Same(r.Value, new RoomRecord())).OrderBy(r => r.Key, StringComparer.Ordinal)
                .Select(r => r.Key + "=" + Json(new
                {
                    Foes = r.Value.Foes.Take(4).Select(f => new { f.Ref, f.KnownAs, f.GroupCount, f.Att, f.Def, f.Hits, f.MaxHits, f.Alignment, f.IdLevel, f.Engaged, f.JoinOffer, Stamp = (float)f.Stamp }),
                    r.Value.TreasureClass, r.Value.Lead, r.Value.Gold, r.Value.ChestTrap, r.Value.ChestLock,
                })));
            if (back.Dungeon == null || Rooms(world.Dungeon) != Rooms(back.Dungeon)) bad.Add("MDATA10's rooms read back otherwise");
            else
            {
                if (world.Dungeon.Tally.Any(kv => kv.Key is >= 1 and <= 15 && (!back.Dungeon.Tally.TryGetValue(kv.Key, out int got) || got != kv.Value)))
                    bad.Add("MDATA10's respawn tallies read back otherwise");
                if (back.Dungeon.DeepestReached != world.Dungeon.DeepestReached) bad.Add("MDATA8's deepest level reads back otherwise");
            }
        }
        if (world.Library != null)
        {
            string L(Librarian.Store lib, Func<string, string> name) => Json(lib.Entries.Where(e => e.Value != null && !Empty(e.Value)).OrderBy(e => e.Key, StringComparer.Ordinal)
                .Select(e => $"{e.Key}={e.Value.Known},{e.Value.NSeen},{name(e.Value.Name)},{e.Value.LastSeen},{name(e.Value.Location)},{e.Value.NDeaths}"));
            static bool Empty(LibraryRecord e) => e.Known == 0 && e.NSeen == 0 && e.Name.Trim() == "" && e.LastSeen == 0 && e.Location.Trim() == "" && e.NDeaths == 0;
            if (back.Library == null || L(world.Library, Hist) != L(back.Library, s => s)) bad.Add("MDATA13's Library reads back otherwise");
        }
        if (world.Records != null)
        {
            string H(HallRecords h, Func<string, string> name) => string.Join("|", Enum.GetValues<HallRecords.Kind>().Select(k => $"{h.For(k).Value.Raw},{name(h.For(k).Holder)},{h.For(k).Day}"));
            if (back.Records == null || H(world.Records, Hist) != H(back.Records, s => s)) bad.Add("MDATA14's Hall of Records reads back otherwise");
        }
        return bad;
    }

    /// <summary>
    /// A character as text, in the fields the original holds and the port keeps (the import's table,
    /// docs/GAME_FILES.md), so a written record can be compared with the model it came from.
    /// </summary>
    public static string PortFields(Character c, string name, Func<string, string> history)
    {
        var o = System.Text.Json.JsonSerializer.SerializeToNode(c)!.AsObject();
        foreach (string m in new[]
                 {
                     "Id", "Format", "Review", "CarryingCharacterId", "CarryingCharacter", "MonstersSeen", "ItemsSeen", "ModsWhenLoaded",
                     "Mods", "Explored", "LegacyInventory", "WindowsRevision", "AilmentSteps", "ADShiftUnsettled", "StatMax",
                     "MaxSpellPoints", "GoldOnHandExact", "GoldInBankExact",
                 })
            o.Remove(m);
        o["Name"] = name;
        // the raiser's name is a String * 30, padded with spaces: the game's " " after a raise offer is turned down
        // (M58F9 = " ", MAINMOD2.BAS:3058-3066) is the same bytes as no name, and reads back as ""
        o["RaisedBy"] = VbFile.RTrim(history(c.RaisedBy));
        // as the original holds them: a password of ten 1252 characters, no area as -1, the bank to
        // its last item, the guilds after the current one by guild index, the tallies and play time
        // to a Currency's ten-thousandth, the windows to the twip, an ailment as its level
        string pw = Cp1252.Decode(Cp1252.EncodeLossy(c.Password == "" ? Character.NoPassword : c.Password, out _)).TrimEnd(' ');
        o["Password"] = pw.Length > 10 ? pw[..10] : pw == "" ? Character.NoPassword : pw;
        o["Area"] = c.Area ?? -1;
        var bank = c.Bank.Take(Character.BankSlots).ToList();
        while (bank.Count > 0 && bank[^1].ItemId <= 0) bank.RemoveAt(bank.Count - 1);
        o["Bank"] = System.Text.Json.JsonSerializer.SerializeToNode(bank);
        var guilds = c.Guilds.Take(1).Concat(c.Guilds.Skip(1).OrderBy(g => GuildData.All.ToList().FindIndex(x => x.Name == g.Guild))).ToList();
        o["Guilds"] = System.Text.Json.JsonSerializer.SerializeToNode(guilds);
        o["PlaySeconds"] = VbCurrency.FromDouble(c.PlaySeconds).ToDouble();
        o["CreatedOn"] = VbCurrency.FromDouble(c.CreatedOn).ToDouble();
        o["Windows"] = System.Text.Json.JsonSerializer.SerializeToNode(c.Windows.Take(20).Select(w => new WindowRect
        {
            Left = Math.Round(w.Left * WindowLayout.TwipsPerPixel) / WindowLayout.TwipsPerPixel,
            Top = Math.Round(w.Top * WindowLayout.TwipsPerPixel) / WindowLayout.TwipsPerPixel,
            Width = Math.Round(w.Width * WindowLayout.TwipsPerPixel) / WindowLayout.TwipsPerPixel,
            Height = Math.Round(w.Height * WindowLayout.TwipsPerPixel) / WindowLayout.TwipsPerPixel,
            State = w.State,
        }).ToArray());
        int poison = c.PoisonLevel != 0 ? c.PoisonLevel : c.Poisoned ? 1 : 0, disease = c.DiseaseLevel != 0 ? c.DiseaseLevel : c.Diseased ? 1 : 0;
        o["Poisoned"] = poison != 0; o["PoisonLevel"] = poison;
        o["Diseased"] = disease != 0; o["DiseaseLevel"] = disease;
        // an ordinary death is DeathState 1 in the original, which reads back as the port's 0
        if (c.IsDead && c.CauseOfDeath == 1) o["CauseOfDeath"] = Rules.DeathOrdinary;
        // an empty companion slot the original holds as a new character's (" ", Ref -1, M57D4 -1) is no remains
        var comps = new System.Text.Json.Nodes.JsonArray();
        for (int s = 0; s < CompanionSlots.Slots; s++)
        {
            var comp = c.Companions[s];
            var left = comp == null ? c.Companions.Remains(s) : null;
            if (left != null && left.Name.Trim() == "" && left.MonsterId is -1 or 0 && left.Hits == 0 && left.MaxHits == 0 && left.IdLevel == 0 && left.BindingLevel == 0)
                left = null;
            var shown = comp ?? left;
            comps.Add(shown == null ? null : System.Text.Json.JsonSerializer.SerializeToNode(new
            {
                Ref = comp == null ? -1 : shown.Ref, shown.MonsterId, Name = Cp1252.Decode(Cp1252.EncodeLossy(shown.Name, out _)).TrimEnd(' ') is var n && n == "" ? " " : n,
                shown.Hits, shown.MaxHits, shown.Alignment, shown.IdLevel, shown.BindingLevel, Vacant = comp == null,
            }));
        }
        o["Companions"] = comps;
        return o.ToJsonString();
    }

    private static string FirstDifference(string a, string b)
    {
        int i = 0;
        while (i < a.Length && i < b.Length && a[i] == b[i]) i++;
        int from = Math.Max(0, i - 40);
        return $"meant ...{a[from..Math.Min(a.Length, i + 40)]}... read ...{b[from..Math.Min(b.Length, i + 40)]}...";
    }
}
