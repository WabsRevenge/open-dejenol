using System.Buffers.Binary;

namespace Mordor.Core.GameData;

/// <summary>
/// The dungeon (MDATA11) of the game folder, held as the file's bytes and edited in place, as
/// <see cref="GameDataTable"/> edits the other tables: a value is written over its own bytes and
/// nothing else changes, so every byte the port does not read stays as it was. Where the records are
/// is found as <see cref="MdrLoader.LoadDungeon"/> finds them (records of 20 bytes, 1-based): record 1
/// the number of levels, then each level's first record; a level is its header (width, height, level
/// number, the area count, the chute count, the teleporter count), one record a square (its area, a
/// word, and its flags, a Currency), the area count again and 201 area records (a spawn mask, a
/// Long, and a lair, a word), the teleporter count and the header's number of teleporter records,
/// the chute count and the header's number of chute records.
///
/// <para>Nothing moves: the levels, their sizes and their counts are as the file has them. A
/// teleporter or chute record with an X or Y of nought is one the loader drops - an empty slot - so
/// one is added by filling an empty slot and taken away by emptying it; a level with no empty slot
/// takes no more.</para>
/// </summary>
public sealed class DungeonTable
{
    public const string File = "MDATA11.MDR";
    public const int RecordLength = 20;
    /// <summary>The area records every level carries.</summary>
    public const int AreaRecords = 201;

    /// <summary>A level's places in the file (1-based records) and its sizes, as its header has them.</summary>
    public sealed record LevelInfo(int Header, int Width, int Height, int TeleporterSlots, int ChuteSlots)
    {
        public int FirstSquare => Header + 1;
        public int FirstArea => Header + 1 + Width * Height + 1;
        public int FirstTeleporter => FirstArea + AreaRecords + 1;
        public int FirstChute => FirstTeleporter + TeleporterSlots + 1;
    }

    /// <summary>A teleporter record: where it is and where it sends (X and Y from 1, as the file keeps them; Z2 the level, 0 or its own for this one).</summary>
    public readonly record struct Teleporter(short X, short Y, short X2, short Y2, short Z2)
    {
        public bool Empty => X <= 0 || Y <= 0;
    }

    /// <summary>A chute record: where it is (X and Y from 1) and how many levels it drops.</summary>
    public readonly record struct Chute(short X, short Y, short Depth)
    {
        public bool Empty => X <= 0 || Y <= 0;
    }

    private byte[] _bytes;
    // how much of _bytes is the file: the game's own file ends part way through its last record (RecordReader
    // reads what is missing as zeros), so _bytes is padded to whole records and only this much is written back,
    // growing only when an edit lands past it
    private int _used;
    private long _length;
    private DateTime _writtenUtc;
    private readonly List<LevelInfo> _levels;

    private DungeonTable(byte[] bytes, string? path, long length, DateTime written)
    {
        _used = bytes.Length;
        _levels = Locate(bytes);
        int whole = _levels.Count == 0 ? 0 : _levels.Max(l => At(l.FirstChute + l.ChuteSlots));
        _bytes = bytes.Length >= whole ? bytes : Padded(bytes, whole);
        Path = path;
        _length = length;
        _writtenUtc = written;
    }

    private static byte[] Padded(byte[] b, int length)
    {
        var p = new byte[length];
        b.CopyTo(p, 0);
        return p;
    }

    /// <summary>The file this was read from and is saved to; null for bytes given (<see cref="FromBytes"/>).</summary>
    public string? Path { get; }

    /// <summary>An edit has been made since the file was read or saved.</summary>
    public bool Changed { get; private set; }

    public IReadOnlyList<LevelInfo> Levels => _levels;

    /// <summary>The file's bytes as they stand, edits included (a copy).</summary>
    public byte[] Bytes() => _bytes.AsSpan(0, _used).ToArray();

    /// <summary>The game folder's MDATA11 (<see cref="GameFiles.DataFile"/>), to edit and save in place.</summary>
    public static DungeonTable Open(string gameDir)
    {
        string path = GameFiles.DataFile(gameDir, File);
        if (!System.IO.File.Exists(path)) throw new InvalidOperationException($"The game folder has no {File}.");
        var info = new FileInfo(path);
        return new DungeonTable(System.IO.File.ReadAllBytes(path), path, info.Length, info.LastWriteTimeUtc);
    }

    /// <summary>The dungeon read from a file's bytes, to look at or edit in memory; it cannot be saved.</summary>
    public static DungeonTable FromBytes(byte[] bytes) => new((byte[])bytes.Clone(), null, 0, default);

    /// <summary>
    /// Write the edits to the file (SafeFile: whole, or not at all). Refused when the file has changed
    /// since it was read, so one save never undoes another's edits.
    /// </summary>
    public void Save()
    {
        if (Path == null) throw new InvalidOperationException("This dungeon was read from bytes, not from the game folder.");
        var info = new FileInfo(Path);
        if (!info.Exists || info.Length != _length || info.LastWriteTimeUtc != _writtenUtc)
            throw new InvalidOperationException($"{Path} has changed since it was read; open it again to edit it.");
        SafeFile.WriteAllBytes(Path, Bytes());
        info.Refresh();
        _length = info.Length;
        _writtenUtc = info.LastWriteTimeUtc;
        Changed = false;
    }

    private static List<LevelInfo> Locate(byte[] b)
    {
        var levels = new List<LevelInfo>();
        int count = UWord(b, 0);
        for (int i = 0; i < count; i++)
        {
            int header = UWord(b, (1 + i) * RecordLength);
            int at = (header - 1) * RecordLength;
            if (header < 1 || at + 12 > b.Length) throw new InvalidDataException($"level {i + 1} starts at record {header}, past the file's end");
            short w = Word(b, at), h = Word(b, at + 2);
            int chutes = UWord(b, at + 8), teleporters = UWord(b, at + 10);
            var level = new LevelInfo(header, w, h, teleporters, chutes);
            levels.Add(level);
        }
        return levels;
    }

    private LevelInfo L(int level) => level >= 1 && level <= _levels.Count ? _levels[level - 1] : throw new ArgumentOutOfRangeException(nameof(level), $"The dungeon has levels 1 to {_levels.Count}.");

    private static int At(int record) => (record - 1) * RecordLength;

    private int SquareAt(int level, int x, int y)
    {
        var l = L(level);
        if (x < 0 || y < 0 || x >= l.Width || y >= l.Height) throw new ArgumentOutOfRangeException(nameof(x), $"({x}, {y}) is outside level {level}.");
        return At(l.FirstSquare + y * l.Width + x);
    }

    // ------------------------------------------------------------------ squares

    /// <summary>A square's flags (Floor's bits), as the loader reads them: the Currency's whole part.</summary>
    public long Flags(int level, int x, int y) => BinaryPrimitives.ReadInt64LittleEndian(_bytes.AsSpan(SquareAt(level, x, y) + 2)) / 10000;

    /// <summary>
    /// A square's flags set: the Currency moved by the difference, so a fraction the file held (which the
    /// loader drops) stays as it was. Nothing written when they are the same.
    /// </summary>
    public void SetFlags(int level, int x, int y, long flags)
    {
        int at = SquareAt(level, x, y) + 2;
        long raw = BinaryPrimitives.ReadInt64LittleEndian(_bytes.AsSpan(at));
        long now = raw / 10000;
        if (now == flags) return;
        BinaryPrimitives.WriteInt64LittleEndian(_bytes.AsSpan(at), raw + (flags - now) * 10000);
        Touch(at, 8);
        Changed = true;
    }

    /// <summary>One flag (a bit of <see cref="Floor"/>) of a square set or cleared.</summary>
    public void SetFlag(int level, int x, int y, int bit, bool on)
    {
        long f = Flags(level, x, y);
        SetFlags(level, x, y, on ? f | (1L << bit) : f & ~(1L << bit));
    }

    /// <summary>The room (area) a square belongs to.</summary>
    public short AreaId(int level, int x, int y) => Word(_bytes, SquareAt(level, x, y));

    /// <summary>
    /// A square's room set: null when taken, else why not - a room the level has no record for (it
    /// carries <see cref="AreaRecords"/>, 0 to 200), which the game would read past.
    /// </summary>
    public string? SetAreaId(int level, int x, int y, int area)
    {
        if (area < 0 || area >= AreaRecords) return $"A room is 0 to {AreaRecords - 1}: the level holds {AreaRecords} room records.";
        Put(SquareAt(level, x, y), (short)area);
        return null;
    }

    // ------------------------------------------------------------------ rooms

    /// <summary>A room's spawn mask (a bit a MonsterKind) and lair (a monster's Id, 0 for none).</summary>
    public (int SpawnMask, short Lair) Area(int level, int area)
    {
        int at = AreaAt(level, area);
        return (BinaryPrimitives.ReadInt32LittleEndian(_bytes.AsSpan(at)), Word(_bytes, at + 4));
    }

    public void SetSpawnMask(int level, int area, int mask)
    {
        int at = AreaAt(level, area);
        if (BinaryPrimitives.ReadInt32LittleEndian(_bytes.AsSpan(at)) == mask) return;
        BinaryPrimitives.WriteInt32LittleEndian(_bytes.AsSpan(at), mask);
        Touch(at, 4);
        Changed = true;
    }

    public void SetLair(int level, int area, short lair) => Put(AreaAt(level, area) + 4, lair);

    private int AreaAt(int level, int area)
    {
        var l = L(level);
        if (area < 0 || area >= AreaRecords) throw new ArgumentOutOfRangeException(nameof(area), $"A room is 0 to {AreaRecords - 1}.");
        return At(l.FirstArea + area);
    }

    // ------------------------------------------------------------------ teleporters and chutes

    public Teleporter TeleporterAt(int level, int slot)
    {
        int at = SlotAt(L(level).FirstTeleporter, L(level).TeleporterSlots, slot);
        return new Teleporter(Word(_bytes, at), Word(_bytes, at + 2), Word(_bytes, at + 4), Word(_bytes, at + 6), Word(_bytes, at + 8));
    }

    public void SetTeleporter(int level, int slot, Teleporter t)
    {
        int at = SlotAt(L(level).FirstTeleporter, L(level).TeleporterSlots, slot);
        Put(at, t.X); Put(at + 2, t.Y); Put(at + 4, t.X2); Put(at + 6, t.Y2); Put(at + 8, t.Z2);
    }

    public Chute ChuteAt(int level, int slot)
    {
        int at = SlotAt(L(level).FirstChute, L(level).ChuteSlots, slot);
        return new Chute(Word(_bytes, at), Word(_bytes, at + 2), Word(_bytes, at + 4));
    }

    public void SetChute(int level, int slot, Chute c)
    {
        int at = SlotAt(L(level).FirstChute, L(level).ChuteSlots, slot);
        Put(at, c.X); Put(at + 2, c.Y); Put(at + 4, c.Depth);
    }

    /// <summary>The first empty teleporter slot of a level (a record the loader drops), or -1 when every slot is used.</summary>
    public int FreeTeleporterSlot(int level) => Enumerable.Range(0, L(level).TeleporterSlots).FirstOrDefault(s => TeleporterAt(level, s).Empty, -1);

    /// <summary>The first empty chute slot of a level, or -1.</summary>
    public int FreeChuteSlot(int level) => Enumerable.Range(0, L(level).ChuteSlots).FirstOrDefault(s => ChuteAt(level, s).Empty, -1);

    private static int SlotAt(int first, int slots, int slot) =>
        slot >= 0 && slot < slots ? At(first + slot) : throw new ArgumentOutOfRangeException(nameof(slot), $"The level has {slots} slot{(slots == 1 ? "" : "s")}.");

    // ------------------------------------------------------------------ bytes

    private void Put(int at, short v)
    {
        if (Word(_bytes, at) == v) return;
        BinaryPrimitives.WriteInt16LittleEndian(_bytes.AsSpan(at), v);
        Touch(at, 2);
        Changed = true;
    }

    // an edit past the file's end makes the file that much longer when saved
    private void Touch(int at, int n) => _used = Math.Max(_used, at + n);

    private static short Word(byte[] b, int at) => at + 1 < b.Length ? BinaryPrimitives.ReadInt16LittleEndian(b.AsSpan(at)) : (short)0;
    private static int UWord(byte[] b, int at) => at + 1 < b.Length ? b[at] | (b[at + 1] << 8) : 0;
}
