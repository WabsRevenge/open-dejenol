namespace Mordor.Core.Storage.Binary;

/// <summary>
/// One level of the dungeon's rooms and its respawn tally (<see cref="DungeonState"/>, the
/// original's MDATA10), as <c>world/dungeon/NN.bin</c> (docs/SAVE_FORMAT.md, "dungeon level"):
/// <list type="bullet">
/// <item>section 1, the tally (<see cref="DungeonState.Tally"/>): a zig-zag varint. There only when
/// the level has one (a level without one has its seed value; 0 is a tally like any other).</item>
/// <item>section 2, the rooms (<see cref="DungeonState.Rooms"/>): a count, then each room in
/// ascending area id order: the area id (zig-zag), a presence mask (varint: bit 0 TreasureClass,
/// 1 Lead, 2 Gold, 3 ChestTrap, 4 ChestLock, 5 foes), the present fields as zig-zag varints (Gold
/// as its Currency ten-thousandths), and with bit 5 the foe count and each Foes() record. The
/// records are written up to the last that is not all zero, as the 0.1 files are; each is a
/// 16-bit presence mask (2 bytes, little-endian: bit 0 Ref, 1 KnownAs, 2 GroupCount, 3 Att, 4 Def,
/// 5 Hits, 6 MaxHits, 7 Alignment, 8 IdLevel, 9 Engaged, 10 JoinOffer, 11 Stamp) and the present
/// fields, the ints as zig-zag varints and Stamp as its 8 raw bytes. A field is present when it
/// is not 0; a Stamp when its bits are not all 0, so -0 and every NaN come back bit for bit.
/// There when the level has any room.</item>
/// </list>
/// A room read back has at least the four Foes() records, the missing ones zeroed, as
/// <see cref="DungeonState.Load"/> gives it. Only the keys the game makes ("level:area") belong to
/// a level. The level is the file's name, not in the payload.
/// </summary>
public static class DungeonLevelCodec
{
    public const ushort KindVersion = 1;
    private const ushort TallySection = 1, RoomsSection = 2;
    private static readonly (ushort, ushort)[] Known = { (TallySection, 1), (RoomsSection, 1) };

    private const int RoomFieldBits = 6, FoeFieldBits = 12;

    private static IEnumerable<(int Area, RoomRecord Room)> RoomsOf(DungeonState state, int level)
    {
        foreach (var (k, room) in state.Rooms)
            if (room != null && Keys.Pair(k, out int l, out int a) && l == level) yield return (a, room);
    }

    /// <summary>Whether the state holds anything for this level: no file is needed for one that has nothing.</summary>
    public static bool HasLevel(DungeonState state, int level) => state.Tally.ContainsKey(level) || RoomsOf(state, level).Any();

    public static byte[] Encode(DungeonState state, int level)
    {
        var w = new ContainerWriter(SaveKind.DungeonLevel, KindVersion);
        if (state.Tally.TryGetValue(level, out int tally)) w.Section(TallySection, 1, b => b.VarInt(tally));
        var rooms = RoomsOf(state, level).OrderBy(r => r.Area).ToList();
        if (rooms.Count > 0)
            w.Section(RoomsSection, 1, b =>
            {
                b.Count(rooms.Count);
                foreach (var (area, room) in rooms) Room(b, area, room);
            });
        return w.ToArray();
    }

    private static readonly FoeSlot ZeroFoe = new();

    private static void Room(BinWriter b, int area, RoomRecord r)
    {
        var foes = r.Foes ?? Array.Empty<FoeSlot>();
        int n = foes.Length;
        while (n > 0 && (foes[n - 1] == null || DungeonState.Same(foes[n - 1], ZeroFoe) && Bits(foes[n - 1].Stamp) == 0)) n--;
        long gold = BinWriter.CurrencyRaw(r.Gold);
        int mask = (r.TreasureClass != 0 ? 1 : 0) | (r.Lead != 0 ? 2 : 0) | (gold != 0 ? 4 : 0)
                 | (r.ChestTrap != 0 ? 8 : 0) | (r.ChestLock != 0 ? 16 : 0) | (n > 0 ? 32 : 0);
        b.VarInt(area);
        b.Count(mask);
        if (r.TreasureClass != 0) b.VarInt(r.TreasureClass);
        if (r.Lead != 0) b.VarInt(r.Lead);
        if (gold != 0) b.VarInt(gold);
        if (r.ChestTrap != 0) b.VarInt(r.ChestTrap);
        if (r.ChestLock != 0) b.VarInt(r.ChestLock);
        if (n == 0) return;
        b.Count(n);
        for (int i = 0; i < n; i++) Foe(b, foes[i] ?? ZeroFoe);
    }

    private static long Bits(double d) => BitConverter.DoubleToInt64Bits(d);

    private static int[] Ints(FoeSlot f) =>
        new[] { f.Ref, f.KnownAs, f.GroupCount, f.Att, f.Def, f.Hits, f.MaxHits, f.Alignment, f.IdLevel, f.Engaged, f.JoinOffer };

    private static void Foe(BinWriter b, FoeSlot f)
    {
        var ints = Ints(f);
        int mask = 0;
        for (int i = 0; i < ints.Length; i++) if (ints[i] != 0) mask |= 1 << i;
        if (Bits(f.Stamp) != 0) mask |= 1 << 11;
        b.U16((ushort)mask);
        foreach (int v in ints) if (v != 0) b.VarInt(v);
        if (Bits(f.Stamp) != 0) b.Double(f.Stamp);
    }

    private static FoeSlot Foe(BinReader r)
    {
        int mask = r.U16();
        if (mask >> FoeFieldBits != 0) throw r.Bad($"a Foes() record's mask {mask:X4} has bits past its {FoeFieldBits} fields");
        int I(int bit) => (mask & (1 << bit)) != 0 ? NonZero(r) : 0;
        var f = new FoeSlot
        {
            Ref = I(0), KnownAs = I(1), GroupCount = I(2), Att = I(3), Def = I(4), Hits = I(5), MaxHits = I(6),
            Alignment = I(7), IdLevel = I(8), Engaged = I(9), JoinOffer = I(10),
        };
        if ((mask & (1 << 11)) != 0)
        {
            f.Stamp = r.Double();
            if (Bits(f.Stamp) == 0) throw r.Bad("a Stamp written that is 0");
        }
        return f;
    }

    /// <summary>A field the mask says is there: 0 would have been left out.</summary>
    private static int NonZero(BinReader r)
    {
        int v = r.Int32();
        if (v == 0) throw r.Bad("a field written that is 0");
        return v;
    }

    private static (int Area, RoomRecord Room) Room(BinReader r)
    {
        int area = r.Int32();
        ulong mask = r.VarUInt();
        if (mask >> RoomFieldBits != 0) throw r.Bad($"a room's mask {mask:X} has bits past its {RoomFieldBits} fields");
        var room = new RoomRecord();
        if ((mask & 1) != 0) room.TreasureClass = NonZero(r);
        if ((mask & 2) != 0) room.Lead = NonZero(r);
        if ((mask & 4) != 0)
        {
            long gold = r.VarInt();
            if (gold == 0) throw r.Bad("a Gold written that is 0");
            room.Gold = VbCurrency.FromRaw(gold).ToDecimal();
        }
        if ((mask & 8) != 0) room.ChestTrap = NonZero(r);
        if ((mask & 16) != 0) room.ChestLock = NonZero(r);
        if ((mask & 32) != 0)
        {
            int n = r.Count(2);
            if (n == 0) throw r.Bad("a foe count of 0 written");
            if (n > room.Foes.Length) room.Foes = Enumerable.Range(0, n).Select(_ => new FoeSlot()).ToArray();
            for (int i = 0; i < n; i++) room.Foes[i] = Foe(r);
            if (DungeonState.Same(room.Foes[n - 1], ZeroFoe) && Bits(room.Foes[n - 1].Stamp) == 0) throw r.Bad("a trailing Foes() record that is all zero");
        }
        return (area, room);
    }

    /// <summary>
    /// The level's file into <paramref name="into"/>: whatever the state held for
    /// <paramref name="level"/> (its tally and rooms) is replaced by the file's.
    /// </summary>
    public static void Decode(byte[] file, DungeonState into, int level)
    {
        var c = Container.Open(file, SaveKind.DungeonLevel, KindVersion, Known);
        int? tally = null;
        var rooms = new List<(int Area, RoomRecord Room)>();
        c.Read(TallySection, (r, _) => tally = r.Int32());
        c.Read(RoomsSection, (r, _) =>
        {
            int n = r.Count(2);
            for (int i = 0; i < n; i++)
            {
                var room = Room(r);
                if (rooms.Count > 0 && room.Area <= rooms[^1].Area) throw r.Bad($"area {room.Area} after area {rooms[^1].Area}");
                rooms.Add(room);
            }
        });

        into.Tally.Remove(level);
        if (tally is int t) into.Tally[level] = t;
        foreach (var (k, _) in into.Rooms.Where(kv => Keys.Pair(kv.Key, out int l, out _) && l == level).ToList()) into.Rooms.Remove(k);
        foreach (var (area, room) in rooms) into.Rooms[Keys.Pair(level, area)] = room;
    }
}
