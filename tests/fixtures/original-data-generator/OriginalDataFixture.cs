using System.Buffers.Binary;
using System.IO.Compression;
using Mordor.Core;
using Mordor.Core.Import;

namespace Mordor.Fixtures;

/// <summary>
/// The original-Mordor fixture, tests/fixtures/original-data.zip (docs/design/SAVES-0.2.md 12): an
/// invented DATA folder built byte by byte at the <see cref="VbLayout"/> offsets, the way the
/// import's own checks build theirs (SelfCheckProbe.Import.cs), with every name and number made up,
/// against the FixtureGame's tables (three races, three guilds, its items and monsters). It holds:
/// <list type="bullet">
/// <item>MDATA4: six characters, a record blanked by a delete between them (its name thirty spaces,
/// the rest left as it was, FRMMENU.BAS:191), and "Ghost" in a record past the count (the original
/// lists none past it); names with Windows-1252 bytes from 0x80-0x9F (<c>Œlwyn</c>, 0x8C;
/// <c>Tam’s Kin</c>, 0x92), one with a byte 1252 leaves undefined (<c>Ghast</c> and 0x81), and
/// <c>Bob</c> beside <c>bob</c>; a dead character with a raise waiting, a poisoned one, one carrying
/// a body from the morgue list, gear worn, a companion, windows, buffers, a password;</item>
/// <item>every world file: MDATA6 (shelves), 7 (a seeded master, a character master, a guild with
/// none), 8 (squares stood on and seen, deepest level 3), 9 (a guild log with curly quotes and a
/// dash), 10 (tallies, a standing group, an emptied room), 12 (two parties and a forgotten group),
/// 13 (a creature and an item recorded, finders with 1252 names), 14 (two records set, the rest
/// sub0595's) and 15 (pens).</item>
/// </list>
/// Built in memory; <see cref="Zip"/> packs it, every entry at one fixed time, so the same tables give
/// the same entries. The generator beside this file (OriginalFixtureGen) writes the zip; selfcheck
/// builds it again and holds the committed zip to it entry for entry.
/// </summary>
public static class OriginalDataFixture
{
    public const string FileName = "original-data.zip";

    // ---- byte writers, as the import's checks have them

    private static void P16(byte[] b, int at, int v) => BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(at), (short)v);
    private static void P32(byte[] b, int at, int v) => BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(at), v);
    private static void PF32(byte[] b, int at, float v) => BinaryPrimitives.WriteSingleLittleEndian(b.AsSpan(at), v);
    private static void P64(byte[] b, int at, long v) => BinaryPrimitives.WriteInt64LittleEndian(b.AsSpan(at), v);
    /// <summary>A fixed string: the bytes, then spaces to its length, as VB pads an assigned one.</summary>
    private static void PStr(byte[] b, int at, byte[] s, int len)
    {
        for (int i = 0; i < len; i++) b[at + i] = i < s.Length ? s[i] : (byte)' ';
    }
    /// <summary>ASCII text as bytes; the 1252 names are spelled out byte by byte below.</summary>
    private static byte[] A(string s) => s.Select(c => c < 0x80 ? (byte)c : throw new ArgumentException(s)).ToArray();
    private static byte[] VarStr(byte[] s)
    {
        var b = new byte[2 + s.Length];
        P16(b, 0, s.Length);
        s.CopyTo(b, 2);
        return b;
    }
    private static byte[] Int16Record(int v) { var b = new byte[2]; P16(b, 0, v); return b; }

    /// <summary>A random-access file as VB3 leaves it: each record at (n - 1) * Len, zeros between, the last one as long as what was put there.</summary>
    private static byte[] RandomFile(int len, IList<byte[]> records)
    {
        var s = new MemoryStream();
        for (int i = 0; i < records.Count; i++)
        {
            var rec = new byte[i == records.Count - 1 ? records[i].Length : len];
            Array.Copy(records[i], rec, Math.Min(records[i].Length, rec.Length));
            s.Write(rec);
        }
        return s.ToArray();
    }

    // ---- the names (Windows-1252)

    /// <summary>Œlwyn: 0x8C is Œ in 1252 (a C1 control in Latin-1).</summary>
    public static readonly byte[] Oelwyn = { 0x8C, (byte)'l', (byte)'w', (byte)'y', (byte)'n' };
    /// <summary>Tam’s Kin: 0x92 is the right single quotation mark.</summary>
    public static readonly byte[] TamsKin = { (byte)'T', (byte)'a', (byte)'m', 0x92, (byte)'s', (byte)' ', (byte)'K', (byte)'i', (byte)'n' };
    /// <summary>Ghast and 0x81, a byte 1252 leaves undefined.</summary>
    public static readonly byte[] Ghast = { (byte)'G', (byte)'h', (byte)'a', (byte)'s', (byte)'t', 0x81 };

    /// <summary>The DATA folder's files by name, against the game's tables (the FixtureGame's: MDATA1 loaded).</summary>
    public static SortedDictionary<string, byte[]> Build(IReadOnlyList<Item> items, IReadOnlyList<Monster> monsters, short itemStamp, short monsterStamp,
                                                         IReadOnlyList<int> levelAreas)
    {
        var files = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        var stamp = VarStr(A(VbLayout.Version));
        var ch = VbLayout.Character;
        int O(string path) => ch.OffsetOf(path);

        // a new character as CHARCREA.BAS's sub1F1F makes one (lines 225-260), then what each has done
        byte[] Fresh(byte[] name, int race, int align, int sex, int[] stats)
        {
            var r = new byte[VbLayout.CharactersLen];
            PStr(r, O("Name"), name, 30);
            P16(r, O("RaceIndex"), race); P16(r, O("Alignment"), align); P16(r, O("M5829"), sex);
            PF32(r, O("Age"), 16 * 365); P16(r, O("Facing"), 1); P64(r, O("Gold"), 1500 * 10000L);
            P16(r, O("MaxHits"), 15); P16(r, O("Hits"), 15); P16(r, O("GuildsJoined(0).Level"), 1);
            P16(r, O("X"), 9); P16(r, O("Y"), 11); P16(r, O("M5943"), -1); P16(r, O("M59BB"), -1);
            P16(r, O("M5914(5)"), 1); P16(r, O("M5914(0)"), -1); P16(r, O("M5914(1)"), -1);
            P16(r, O("M5997(0)"), -1); P16(r, O("M5997(1)"), -1);
            P64(r, O("M5906(6)"), 45900 * 10000L);
            for (int i = 0; i < 10; i++) P16(r, O($"M59B0({i})"), -1);
            for (int s = 0; s < 4; s++) { PStr(r, O($"Companions({s}).Name"), A(" "), 15); P16(r, O($"Companions({s}).Ref"), -1); P16(r, O($"Companions({s}).M57D4"), -1); }
            PStr(r, O("M594C"), A(" "), 10);
            for (int i = 0; i < 6; i++) P16(r, O($"Stats({i})"), stats[i]);
            int ad = Rules.BaseAD + Rules.StatsAD(stats);
            PF32(r, O("Att"), ad); PF32(r, O("Def"), ad);
            return r;
        }

        // ---- MDATA4
        // record 3, Aldric: Brawler 2 (current) and Nomad 4, on level 2, a sword worn, a cap carried, a
        // ring in the bank, a companion, the Dungeon window placed, a password; Att/Def 2 past the sum
        var aldric = Fresh(A("Aldric"), 0, 1, 0, new[] { 15, 11, 12, 16, 10, 14 });
        P16(aldric, O("CurrentGuild"), 1);
        P16(aldric, O("GuildsJoined(0).Level"), 4); P64(aldric, O("GuildsJoined(0).M579B"), 1800 * 10000L);
        P16(aldric, O("GuildsJoined(1).Level"), 2); P64(aldric, O("GuildsJoined(1).M579B"), 650 * 10000L); P64(aldric, O("M579B"), 650 * 10000L);
        P16(aldric, O("GuildsJoined(1).M55CB"), 1); P16(aldric, O("GuildsJoined(1).M57A9"), 3);
        P16(aldric, O("DungeonLevel"), 2); P16(aldric, O("X"), 5); P16(aldric, O("Y"), 7); P16(aldric, O("Facing"), 3); P16(aldric, O("M59BB"), 12);
        P16(aldric, O("MaxHits"), 41); P16(aldric, O("Hits"), 33); P16(aldric, O("SpellPoints"), 9);
        P64(aldric, O("Gold"), 23455000); P64(aldric, O("BankGold"), 10000 * 10000L);
        var sword = items[3];
        P16(aldric, O("Pack(1).Att"), sword.Att); P16(aldric, O("Pack(1).Ref"), 3); P16(aldric, O("Pack(1).Id"), sword.Id);
        P16(aldric, O("Pack(1).Alignment"), 2); P16(aldric, O("Pack(1).Equipped"), 1);
        P16(aldric, O("Pack(2).Def"), items[8].Def); P16(aldric, O("Pack(2).Ref"), 8); P16(aldric, O("Pack(2).Id"), items[8].Id); P16(aldric, O("Pack(2).IdLevel"), 2);
        P16(aldric, O("M5860(1).Ref"), 10); P16(aldric, O("M5860(1).Id"), items[10].Id); P16(aldric, O("M5860(1).Alignment"), 3);
        PStr(aldric, O("Companions(0).Name"), A("Pup"), 15); P16(aldric, O("Companions(0).Ref"), 1); P16(aldric, O("Companions(0).M57D4"), monsters[1].Id);
        P16(aldric, O("Companions(0).Hits"), 7); P16(aldric, O("Companions(0).MaxHits"), 9); P16(aldric, O("Companions(0).Alignment"), 1);
        P16(aldric, O("Companions(0).Att"), monsters[1].Att); P16(aldric, O("Companions(0).Def"), monsters[1].Def);
        P16(aldric, O("Companions(0).BindingLevel"), 6); P16(aldric, O("Companions(0).IdLevel"), 2);
        P64(aldric, O("M5906(0)"), 42 * 10000L); P64(aldric, O("M5906(1)"), 1 * 10000L); P64(aldric, O("M5906(5)"), 3600 * 10000L);
        P16(aldric, O("M5914(3)"), -1); P16(aldric, O("M5914(5)"), 2);
        PStr(aldric, O("M594C"), A("pw"), 10);
        P32(aldric, O("M5958(13).M425F"), 1500); P32(aldric, O("M5958(13).M4258"), 300); P32(aldric, O("M5958(13).M4216"), 7320); P32(aldric, O("M5958(13).M420C"), 3450); P16(aldric, O("M5958(13).M5801"), 2);
        P16(aldric, O("M59B0(0)"), 5);
        P16(aldric, O("Sanctuary.M4E78"), 3); P16(aldric, O("Sanctuary.M4E7D"), 4); P16(aldric, O("Sanctuary.Level"), 1);
        P16(aldric, O("M5962"), 3);
        {
            int statsAD = Rules.StatsAD(new[] { 15, 11, 12, 16, 10, 14 });
            int ga = Math.Max(Rules.GuildAD(GuildData.All[0].Name, 4).att, Rules.GuildAD(GuildData.All[1].Name, 2).att);
            int gd = Math.Max(Rules.GuildAD(GuildData.All[0].Name, 4).def, Rules.GuildAD(GuildData.All[1].Name, 2).def);
            PF32(aldric, O("Att"), Rules.BaseAD + statsAD + ga + sword.Att + 2);
            PF32(aldric, O("Def"), Rules.BaseAD + statsAD + gd + sword.Def + 2);
        }
        // record 4: deleted - the name blanked, the rest as the character left it
        var gone = Fresh(A("Gone"), 0, 1, 0, new[] { 9, 9, 9, 9, 9, 9 });
        PStr(gone, O("Name"), Array.Empty<byte>(), 30);
        // record 5, Œlwyn: Tallkin Chanter 3, dead in town, a raise waiting
        var oelwyn = Fresh(Oelwyn, 1, 0, 1, new[] { 12, 14, 14, 12, 9, 10 });
        P16(oelwyn, O("CurrentGuild"), 2); P16(oelwyn, O("GuildsJoined(0).Level"), 0); P16(oelwyn, O("GuildsJoined(2).Level"), 3);
        P64(oelwyn, O("M579B"), 300 * 10000L); P64(oelwyn, O("GuildsJoined(2).M579B"), 300 * 10000L);
        P16(oelwyn, O("Hits"), 0); P16(oelwyn, O("DeathState"), 1); P64(oelwyn, O("M5906(1)"), 2 * 10000L);
        P16(oelwyn, O("M58DC"), 21); P16(oelwyn, O("M58E9"), 55); PStr(oelwyn, O("M58F9"), A("Healer"), 30);
        P16(oelwyn, O("M5962"), 5);
        // record 6, Tam’s Kin: Stoutling Nomad 1, poisoned, levitating
        var tams = Fresh(TamsKin, 2, 2, 0, new[] { 8, 16, 15, 9, 12, 14 });
        P16(tams, O("Ailments(0)"), 3); P16(tams, O("Ailments(3)"), -1);
        P16(tams, O("M5962"), 6);
        // record 7, Ghast and 0x81: a name 0.2 cannot take as it is
        var ghast = Fresh(Ghast, 0, 1, 0, new[] { 10, 10, 10, 10, 10, 10 });
        // record 8, Bob, carrying a body from the morgue list (M5943 4 and up); record 9, bob
        var bob = Fresh(A("Bob"), 0, 0, 0, new[] { 13, 9, 9, 13, 9, 13 });
        P16(bob, O("GuildsJoined(0).Level"), 2); P64(bob, O("M579B"), 120 * 10000L); P16(bob, O("M5943"), 5);
        var bob2 = Fresh(A("bob"), 1, 2, 1, new[] { 14, 8, 8, 14, 8, 10 });
        P16(bob2, O("CurrentGuild"), 1); P16(bob2, O("GuildsJoined(0).Level"), 0); P16(bob2, O("GuildsJoined(1).Level"), 1);
        // past the count: the last record, short as the original leaves the end of a file
        var ghost = Fresh(A("Ghost"), 0, 1, 0, new[] { 10, 10, 10, 10, 10, 10 }).Take(VbLayout.Character.Size).ToArray();
        files["MDATA4.MDR"] = RandomFile(VbLayout.CharactersLen, new[] { stamp, Int16Record(6), aldric, gone, oelwyn, tams, ghast, bob, bob2, ghost });

        // ---- MDATA6: the shortsword (5 Unaligned), the mace (2 Neutral, 1 Evil)
        var shelves = new List<byte[]> { stamp, Int16Record(itemStamp), Int16Record(items.Count) };
        for (int i = 0; i < items.Count; i++)
        {
            var r = new byte[VbLayout.Shelf.Size];
            if (i == 2) { P16(r, 0, i); P16(r, 2, items[i].Id); P16(r, 4, 5); }
            if (i == 4) { P16(r, 0, i); P16(r, 2, items[i].Id); P16(r, 4 + 2 * 2, 2); P16(r, 4 + 3 * 2, 1); }
            shelves.Add(r);
        }
        files["MDATA6.MDR"] = RandomFile(VbLayout.StoreLen, shelves);

        // ---- MDATA7: the seeded Nomad master, Aldric the Brawlers', no Chanter master
        var gms = new List<byte[]> { stamp };
        foreach (var (name, level) in new[] { (A("Crashland"), 64), (A("Aldric"), 2), (Array.Empty<byte>(), 0) })
        {
            var v = VarStr(name);
            var r = new byte[v.Length + 2];
            v.CopyTo(r, 0);
            P16(r, v.Length, level);
            gms.Add(r);
        }
        files["MDATA7.MDR"] = RandomFile(VbLayout.GuildmastersLen, gms);

        // ---- MDATA8: deepest 3; level 1 square 2,2 stood on with a north wall; level 2 square 5,7 stood
        // on; level 2 square 6,7 seen (an east wall) and not stood on; 901 Longs a level (sub0536)
        var map = new List<byte[]> { stamp, Int16Record(3) };
        for (int i = 0; i < 15 * 901; i++) map.Add(new byte[4]);
        void Square(int level, int x, int y, int word) => P32(map[(level - 1) * 900 + x + 30 * (y - 1) + 2 - 1], 0, word);
        Square(1, 2, 2, (1 << OriginalSaves.BeenHereBit) | (1 << Floor.WALL_NORTH));
        Square(2, 5, 7, 1 << OriginalSaves.BeenHereBit);
        Square(2, 6, 7, 1 << Floor.WALL_EAST);
        files["MDATA8.MDR"] = RandomFile(VbLayout.AutomapLen, map);

        // ---- MDATA9 (Binary): four entries, one with “curly quotes” and a dash
        var log = new MemoryStream();
        log.Write(Int16Record(4));
        void Entry(int guild, int day, byte[] text)
        {
            var e = new byte[8 + text.Length];
            P16(e, 0, guild); P32(e, 2, day); P16(e, 6, text.Length); text.CopyTo(e, 8);
            log.Write(e);
        }
        Entry(0, 45900, A("\"Crashland\" was appointed GuildMaster."));
        Entry(1, 46000, A("\"Aldric\" became the new GuildMaster."));
        Entry(2, 46001, A("\"").Concat(Oelwyn).Concat(A("\" died on level 1.")).ToArray());
        Entry(1, 46002, new byte[] { 0x93 }.Concat(TamsKin).Concat(new byte[] { 0x94, (byte)' ', 0x97, (byte)' ' }).Concat(A("joined our guild.")).ToArray());
        files["MDATA9.MDR"] = log.ToArray();

        // ---- MDATA10 (sub04A3): 15 levels, tallies, level 1 area 3 a standing group and a chest, level 2 area 4 emptied
        var rooms = new List<byte[]> { Int16Record(15) };
        for (int l = 1; l <= 15; l++) rooms.Add(Int16Record(l == 1 ? 19 : l == 2 ? 17 : l - 1 < levelAreas.Count ? levelAreas[l - 1] : 0));
        for (int i = 0; i < 15 * 200 * 5; i++) rooms.Add(new byte[i % 5 == 4 ? VbLayout.Fight.Size : VbLayout.Foe.Size]);
        int Area(int level, int area) => (area - 1) * 5 + 17 + (level - 1) * 1000 - 1;   // index into rooms, from record 1
        var foe = VbLayout.Foe;
        var f0 = rooms[Area(1, 3)];
        P16(f0, foe.OffsetOf("Att"), 15); P16(f0, foe.OffsetOf("Def"), 12); P16(f0, foe.OffsetOf("Hits"), 35); P16(f0, foe.OffsetOf("MaxHits"), 35);
        P16(f0, foe.OffsetOf("Alignment"), 2); P16(f0, foe.OffsetOf("Ref"), 2); P16(f0, foe.OffsetOf("GroupCount"), 3);
        PF32(f0, foe.OffsetOf("M4EE6"), 41234.5f); P16(f0, foe.OffsetOf("IdLevel"), 1); P16(f0, foe.OffsetOf("KnownAs"), 2);
        var fight = rooms[Area(1, 3) + 4];
        P16(fight, 0, 2); P16(fight, 2, 2); P64(fight, 4, 3402500); P16(fight, 12, 3); P16(fight, 14, 2);
        var emptied = rooms[Area(2, 4)];
        P16(emptied, foe.OffsetOf("Ref"), -1); PF32(emptied, foe.OffsetOf("M4EE6"), 50000.125f);
        rooms[^1] = rooms[^1].Take(VbLayout.Fight.Size).ToArray();
        files["MDATA10.MDR"] = RandomFile(VbLayout.RoomsLen, rooms);

        // ---- MDATA12 (fn179B): Aldric's party, a forgotten group, bob's
        files["MDATA12.MDR"] = RandomFile(VbLayout.PartiesLen, new[]
        {
            Int16Record(3),
            VarStr(A("Aldric")), VarStr(A("Bob")), VarStr(Oelwyn), VarStr(Array.Empty<byte>()),
            VarStr(Array.Empty<byte>()), VarStr(Array.Empty<byte>()), VarStr(Array.Empty<byte>()), VarStr(Array.Empty<byte>()),
            VarStr(A("bob")), VarStr(TamsKin), VarStr(Array.Empty<byte>()), VarStr(Array.Empty<byte>()),
        });

        // ---- MDATA13 (sub05AA): creature 1 recorded by Œlwyn, the sword by Tam’s Kin; the rest as a new file's
        var lib = new List<byte[]> { stamp, Int16Record(monsters.Count), Int16Record(items.Count), Int16Record(1), Int16Record(1) };
        var L = VbLayout.Library;
        byte[] LibRecord(short id, bool monster)
        {
            var r = new byte[L.Size];
            P16(r, L.OffsetOf("Id"), id); PStr(r, L.OffsetOf("M5C09"), Array.Empty<byte>(), 30); PStr(r, L.OffsetOf("M5C2F"), Array.Empty<byte>(), 8);
            P16(r, L.OffsetOf("M5C14"), monster ? 0 : -1);
            return r;
        }
        for (int i = 0; i < monsters.Count; i++)
        {
            var r = LibRecord(monsters[i].Id, true);
            if (i == 1)
            {
                P16(r, L.OffsetOf("IdLevel"), 2); P64(r, L.OffsetOf("M5C00"), 3 * 10000L); PStr(r, L.OffsetOf("M5C09"), Oelwyn, 30);
                P32(r, L.OffsetOf("M5C21"), 46000); PStr(r, L.OffsetOf("M5C2F"), A("2"), 8); P16(r, L.OffsetOf("M5C3D"), 1);
            }
            lib.Add(r);
        }
        for (int j = 0; j < items.Count; j++)
        {
            var r = LibRecord(items[j].Id, false);
            if (j == 3)
            {
                P16(r, L.OffsetOf("IdLevel"), 3); PStr(r, L.OffsetOf("M5C09"), TamsKin, 30);
                P32(r, L.OffsetOf("M5C21"), 46001); PStr(r, L.OffsetOf("M5C2F"), A("1"), 8);
            }
            lib.Add(r);
        }
        files["MDATA13.MDR"] = RandomFile(VbLayout.LibraryLen, lib);

        // ---- MDATA14 (sub0595's twelve and Nothing, no stamp): Strength by Aldric, Intelligence by Tam’s Kin
        var hall = new List<byte[]>();
        var seeds = new (long Value, string Holder)[]
        {
            (14, "Crashland"), (15, "Mager"), (18, "Theshal"), (14, "Orgal"), (15, "Alaya"), (17, "Nimblefingers"),
            (1, "Crashland"), (1322451, "Crashland"), (5466453, "Nimblefingers"), (17, "Morgul"), (6, "Ge'nal"), (15, "Nimblefingers"), (0, "Nothing"),
        };
        for (int k = 0; k < seeds.Length; k++)
        {
            var r = new byte[VbLayout.Hall.Size];
            var (value, holder, day) = k == 0 ? (18L, A("Aldric"), 46000) : k == 1 ? (16L, TamsKin, 46001) : (seeds[k].Value, A(seeds[k].Holder), 0);
            P64(r, 0, value * 10000L); PStr(r, 8, holder, 30); P32(r, 38, day);
            hall.Add(r);
        }
        files["MDATA14.MDR"] = RandomFile(VbLayout.HallLen, hall);

        // ---- MDATA15: two of creature 1 Neutral, one of creature 3 Good
        var pens = new List<byte[]> { stamp, Int16Record(monsterStamp), Int16Record(monsters.Count) };
        for (int i = 0; i < monsters.Count; i++)
        {
            var r = new byte[VbLayout.Shelf.Size];
            if (i == 1) { P16(r, 0, i); P16(r, 2, monsters[i].Id); P16(r, 4 + 2, 2); }
            if (i == 3) { P16(r, 0, i); P16(r, 2, monsters[i].Id); P16(r, 4, 1); }
            pens.Add(r);
        }
        files["MDATA15.MDR"] = RandomFile(VbLayout.PensLen, pens);
        return files;
    }

    /// <summary>The files as a zip: entries in ordinal order, every one at the same fixed time.</summary>
    public static byte[] Zip(SortedDictionary<string, byte[]> files)
    {
        var s = new MemoryStream();
        using (var zip = new ZipArchive(s, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, bytes) in files)
            {
                var e = zip.CreateEntry(name, CompressionLevel.Optimal);
                e.LastWriteTime = new DateTimeOffset(2026, 11, 28, 12, 0, 0, TimeSpan.Zero);
                using var w = e.Open();
                w.Write(bytes);
            }
        return s.ToArray();
    }

    /// <summary>The entries of a zip, by name.</summary>
    public static SortedDictionary<string, byte[]> Entries(string zipPath)
    {
        var files = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        using var zip = ZipFile.OpenRead(zipPath);
        foreach (var e in zip.Entries)
        {
            using var r = e.Open();
            var m = new MemoryStream();
            r.CopyTo(m);
            files[e.FullName] = m.ToArray();
        }
        return files;
    }
}
