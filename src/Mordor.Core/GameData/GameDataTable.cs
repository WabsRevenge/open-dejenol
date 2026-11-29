using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace Mordor.Core.GameData;

/// <summary>
/// One table of a copy of the game data, held as the file's bytes and edited in place: a field is
/// written over its own bytes and nothing else changes, so every byte the port does not read - the
/// fields the loaders step over, a record's tail, the records around the tables, the version and the
/// counts - stays as it was (docs/design/SAVES-0.2.md 10.2). <see cref="MdrWriter"/> cannot do
/// this, since it writes only what the port reads and zeroes the rest.
///
/// <para>Records are edited, never added or taken away: the saves refer to table rows.</para>
///
/// <para>A name is the one field whose size can change. VB3 Puts a type holding a variable-length
/// String as the string's length, its characters, and then the fields after it, so a longer or
/// shorter name moves the rest of the record along with it - exactly what Wabbit's Editor or the
/// original's own Put would leave. Here the rest of the record moves as one: the fields and every byte
/// after them. A longer name needs the bytes it pushes off the record's end to be noughts (unused),
/// and room for every field the loader reads after it (<see cref="GameDataLayout.MaxNameLength"/>);
/// a shorter one leaves noughts at the end. Text is stored a byte a character, as the original
/// reads it (Windows-1252) and as the port's loaders read it back (Latin-1); only characters that are
/// the same in both are taken - printable ASCII and U+00A0 to U+00FF.</para>
/// </summary>
public sealed class GameDataTable
{
    /// <summary>The file's bytes, shared by the two tables of MDATA1 (<see cref="Other"/>).</summary>
    private sealed class FileBytes
    {
        public byte[] Bytes = Array.Empty<byte>();
        public bool Changed;
        /// <summary>The file as it was read or last saved: its length and time, to find it changed underneath.</summary>
        public long Length;
        public DateTime WrittenUtc;
    }

    private readonly FileBytes _file;
    private readonly int _firstRecord;

    private byte[] _bytes { get => _file.Bytes; set => _file.Bytes = value; }

    private GameDataTable(GameDataLayout layout, FileBytes file, string? path)
    {
        Layout = layout;
        _file = file;
        Path = path;
        (_firstRecord, Count) = Locate(layout, file.Bytes);
    }

    public GameDataLayout Layout { get; }

    public GameDataKind Kind => Layout.Kind;

    /// <summary>The file this was read from and is saved to (a copy's, or the game folder's own); null for bytes given (<see cref="FromBytes"/>).</summary>
    public string? Path { get; }

    /// <summary>How many records the table has, as its count says.</summary>
    public int Count { get; }

    /// <summary>An edit has been made to the file since it was read or saved (by this table or the other of MDATA1).</summary>
    public bool Changed { get => _file.Changed; private set => _file.Changed = value; }

    /// <summary>The file's bytes as they stand, edits included (a copy).</summary>
    public byte[] Bytes() => (byte[])_bytes.Clone();

    /// <summary>
    /// The table <paramref name="kind"/> of the copy in <paramref name="copyDir"/>: a folder in a
    /// <c>gamedata</c> folder, and not a game folder (no MORDOR.EXE, no fixture marker). The game folder's
    /// own files are opened by <see cref="OpenGameFolder"/>.
    /// </summary>
    public static GameDataTable Open(string copyDir, GameDataKind kind)
    {
        string full = System.IO.Path.GetFullPath(copyDir).TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar);
        if (!string.Equals(System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(full)), SaveFolder.GameDataName, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"{copyDir} is not a copy of the game data (it is not in a {SaveFolder.GameDataName} folder).");
        if (File.Exists(System.IO.Path.Combine(copyDir, "MORDOR.EXE")) || GameFiles.IsFixture(copyDir))
            throw new InvalidOperationException($"{copyDir} is a game folder, not a copy of its data.");
        var layout = GameDataFields.For(kind);
        string path = System.IO.Path.Combine(copyDir, layout.File);
        if (!File.Exists(path)) throw new InvalidOperationException($"The copy has no {layout.File}.");
        return Read(layout, path);
    }

    /// <summary>
    /// The table <paramref name="kind"/> of the game folder's own files (<see cref="GameFiles.RealDataFile"/>:
    /// the folder, or its DATA subfolder), to edit and save in place (the owner's call, 2026-11-29).
    /// </summary>
    public static GameDataTable OpenGameFolder(string gameDir, GameDataKind kind)
    {
        var layout = GameDataFields.For(kind);
        string path = GameFiles.RealDataFile(gameDir, layout.File);
        if (!File.Exists(path)) throw new InvalidOperationException($"The game folder has no {layout.File}.");
        return Read(layout, path);
    }

    private static GameDataTable Read(GameDataLayout layout, string path)
    {
        var info = new FileInfo(path);
        var file = new FileBytes { Bytes = File.ReadAllBytes(path), Length = info.Length, WrittenUtc = info.LastWriteTimeUtc };
        return new GameDataTable(layout, file, path);
    }

    /// <summary>
    /// Why the game folder's data files cannot be saved in place, found by trying: a file marked
    /// read-only, or a folder a file cannot be written to (a save writes beside the file, then moves it
    /// over): an empty probe file written there and deleted at once. Null when they can.
    /// </summary>
    public static string? WriteRefusal(string gameDir)
    {
        foreach (string name in GameDataCopy.Files)
        {
            string path = GameFiles.RealDataFile(gameDir, name);
            if (!File.Exists(path)) continue;
            try
            {
                if (new FileInfo(path).IsReadOnly) return $"{System.IO.Path.GetFileName(path)} is marked read-only.";
                string probe = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(path)!, $".odj-write-check-{Guid.NewGuid():N}");
                File.WriteAllBytes(probe, Array.Empty<byte>());
                File.Delete(probe);
            }
            catch (Exception e) when (e is UnauthorizedAccessException or IOException)
            {
                return e.Message;
            }
        }
        return null;
    }

    /// <summary>The table read from a file's bytes, to look at or to edit in memory; it cannot be saved.</summary>
    public static GameDataTable FromBytes(byte[] bytes, GameDataKind kind) =>
        new(GameDataFields.For(kind), new FileBytes { Bytes = (byte[])bytes.Clone() }, null);

    /// <summary>
    /// The other table of the same file - the guilds of a races table, the races of a guilds table -
    /// over the same bytes, so the edits of both go into one save. Only MDATA1 holds two tables.
    /// </summary>
    public GameDataTable Other(GameDataKind kind)
    {
        var layout = GameDataFields.For(kind);
        if (layout.File != Layout.File) throw new ArgumentException($"{layout.File} is not {Layout.File}: open it on its own.", nameof(kind));
        return new GameDataTable(layout, _file, Path);
    }

    /// <summary>
    /// Write the edits to the copy's file (SafeFile: whole, or not at all). Nothing else is written.
    /// Refused when the file has changed since it was read - saved by another table of it, say - so
    /// one save never undoes another's edits.
    /// </summary>
    public void Save()
    {
        if (Path == null) throw new InvalidOperationException("This table was not read from a copy of the game data.");
        var info = new FileInfo(Path);
        if (!info.Exists || info.Length != _file.Length || info.LastWriteTimeUtc != _file.WrittenUtc)
            throw new InvalidOperationException($"{Path} has changed since it was read; open it again to edit it.");
        SafeFile.WriteAllBytes(Path, _bytes);
        info.Refresh();
        _file.Length = info.Length;
        _file.WrittenUtc = info.LastWriteTimeUtc;
        Changed = false;
    }

    // ------------------------------------------------------------------ where the records are

    /// <summary>The 1-based record of the first entry, and the count, as the loader finds them.</summary>
    private static (int First, int Count) Locate(GameDataLayout layout, byte[] b)
    {
        int len = layout.RecordLength;
        int UWordAtRecord(int rec) => UWord(b, (rec - 1) * len);
        switch (layout.Kind)
        {
            case GameDataKind.Spells: return (3, UWordAtRecord(2));     // version, count, spells
            case GameDataKind.Items: return (4, UWordAtRecord(3));      // version, store code, count, items
            case GameDataKind.Monsters: return (4, UWordAtRecord(3));   // version, a record not read, count, monsters
            default:
            {
                // Mdata1.Read: version, then six counts (races, guilds, ...), the tables from record 8
                int races = UWordAtRecord(2), guilds = UWordAtRecord(3);
                return layout.Kind == GameDataKind.Races ? (8, races) : (8 + races, guilds);
            }
        }
    }

    private static int UWord(byte[] b, int at) =>
        at + 1 < b.Length ? b[at] | (b[at + 1] << 8) : at < b.Length ? b[at] : 0;

    private byte At(int i) => i < _bytes.Length ? _bytes[i] : (byte)0;

    /// <summary>Where record <paramref name="row"/> (0-based in the table) begins in the file.</summary>
    public int RecordStart(int row)
    {
        if (row < 0 || row >= Count) throw new ArgumentOutOfRangeException(nameof(row), $"The table has {Count} records.");
        return (_firstRecord + row - 1) * Layout.RecordLength;
    }

    private int NameLength(int row) => UWord(_bytes, RecordStart(row));

    /// <summary>Where a field of a record begins in the file: after the record's name.</summary>
    public int FieldStart(int row, GameDataField f) => f.Offset < 0 ? RecordStart(row) : RecordStart(row) + 2 + NameLength(row) + f.Offset;

    /// <summary>The record's name, as the loader reads it.</summary>
    public string Name(int row)
    {
        int start = RecordStart(row), n = NameLength(row);
        var b = new byte[n];
        for (int i = 0; i < n; i++) b[i] = At(start + 2 + i);
        return Encoding.Latin1.GetString(b);
    }

    private GameDataField Field(string name) =>
        Layout.Field(name) ?? throw new ArgumentException($"{Layout.File} has no field {name}.", nameof(name));

    // ------------------------------------------------------------------ reading

    /// <summary>A number field's value, as the loader reads it.</summary>
    public double Number(int row, string field) => Number(row, Field(field));

    public double Number(int row, GameDataField f)
    {
        int at = FieldStart(row, f);
        Span<byte> v = stackalloc byte[4];
        for (int i = 0; i < f.Size; i++) v[i] = At(at + i);
        return f.Type switch
        {
            GameDataFieldType.Int16 => BinaryPrimitives.ReadInt16LittleEndian(v),
            GameDataFieldType.Int32 => BinaryPrimitives.ReadInt32LittleEndian(v),
            GameDataFieldType.Single => BinaryPrimitives.ReadSingleLittleEndian(v),
            _ => throw new ArgumentException("The name is text: Name(row) reads it."),
        };
    }

    /// <summary>Any field's value as text, for an editor: the name, or the number as the invariant culture writes it.</summary>
    public string Text(int row, GameDataField f) =>
        f.Type == GameDataFieldType.Name ? Name(row)
        : f.Type == GameDataFieldType.Single ? ((float)Number(row, f)).ToString(CultureInfo.InvariantCulture)
        : Number(row, f).ToString(CultureInfo.InvariantCulture);

    // ------------------------------------------------------------------ writing

    /// <summary>Why <paramref name="value"/> cannot go into the field, or null when it can.</summary>
    public static string? Refusal(GameDataField f, double value)
    {
        if (f.ReadOnlyBecause is string ro) return $"{f.Label} cannot be edited: {ro}";
        if (f.Type == GameDataFieldType.Name) return "The name is text.";
        if (double.IsNaN(value) || double.IsInfinity(value)) return $"{f.Label} must be a number.";
        bool whole = f.Type != GameDataFieldType.Single || f.WholeNumber;
        if (whole && Math.Floor(value) != value) return $"{f.Label} must be a whole number.";
        if (value < f.Min || value > f.Max)
            return $"{f.Label} must be from {f.Min.ToString(CultureInfo.InvariantCulture)} to {f.Max.ToString(CultureInfo.InvariantCulture)}.";
        return null;
    }

    /// <summary>Set a number field. Null when done; otherwise why not, and nothing is changed.</summary>
    public string? Set(int row, string field, double value) => Set(row, Field(field), value);

    public string? Set(int row, GameDataField f, double value)
    {
        if (Refusal(f, value) is string why) return why;
        if (row < 0 || row >= Count) return $"The table has {Count} records.";
        int at = FieldStart(row, f);
        if (at + f.Size > RecordStart(row) + Layout.RecordLength) return $"{f.Label} lies past the end of record {row}.";
        Span<byte> v = stackalloc byte[4];
        switch (f.Type)
        {
            case GameDataFieldType.Int16: BinaryPrimitives.WriteInt16LittleEndian(v, (short)value); break;
            case GameDataFieldType.Int32: BinaryPrimitives.WriteInt32LittleEndian(v, (int)value); break;
            default: BinaryPrimitives.WriteSingleLittleEndian(v, (float)value); break;
        }
        Reach(at + f.Size);
        for (int i = 0; i < f.Size; i++) _bytes[at + i] = v[i];
        Changed = true;
        return null;
    }

    /// <summary>Set any field from an editor's text: the name as it is, a number read in the invariant culture.</summary>
    public string? SetText(int row, GameDataField f, string text)
    {
        if (f.Type == GameDataFieldType.Name) return SetName(row, text);
        if (!double.TryParse((text ?? "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
            return $"{f.Label} must be a number.";
        return Set(row, f, v);
    }

    /// <summary>Why <paramref name="name"/> cannot name a record of this table, or null when it can.</summary>
    public string? NameRefusal(string? name)
    {
        var f = Layout.Name;
        if (f.ReadOnlyBecause is string ro) return $"The name cannot be edited: {ro}";
        if (string.IsNullOrEmpty(name)) return "A name cannot be empty.";
        if (name.Length > Layout.MaxNameLength) return $"A name here is at most {Layout.MaxNameLength} characters.";
        foreach (char c in name)
            if (!(c is >= ' ' and <= '~' || c is >= ' ' and <= 'ÿ'))
                return $"A name cannot hold \"{c}\": the game's files keep Windows-1252 text, and only the characters it shares with Latin-1 are taken.";
        return null;
    }

    /// <summary>
    /// Rename a record, moving the rest of it along with the name (see the class's notes). Null when
    /// done; otherwise why not, and nothing is changed.
    /// </summary>
    public string? SetName(int row, string name)
    {
        if (NameRefusal(name) is string why) return why;
        if (row < 0 || row >= Count) return $"The table has {Count} records.";
        int len = Layout.RecordLength, start = RecordStart(row), old = NameLength(row);
        if (2 + old + Layout.FieldsEnd > len) return $"Record {row}'s name is longer than its record allows; it is left as it is.";
        byte[] nb = Encoding.Latin1.GetBytes(name);
        int delta = nb.Length - old;

        var rec = new byte[len];
        for (int i = 0; i < len; i++) rec[i] = At(start + i);
        // a longer name pushes bytes off the record's end: they must be unused
        for (int i = len - Math.Max(delta, 0); i < len; i++)
            if (rec[i] != 0) return $"There is no room for a name that long: the end of record {row} holds bytes the port does not read, which it would push out.";

        var moved = new byte[len];
        moved[0] = (byte)nb.Length; moved[1] = (byte)(nb.Length >> 8);
        Array.Copy(nb, 0, moved, 2, nb.Length);
        int restFrom = 2 + old, restTo = 2 + nb.Length, rest = len - Math.Max(restFrom, restTo);
        Array.Copy(rec, restFrom, moved, restTo, rest);

        // a record the file stops short of (the last one ends at its type's end) grows by as much as the name
        int had = Math.Clamp(_bytes.Length - start, 0, len);
        int now = Math.Min(len, had + Math.Max(delta, 0));
        Reach(start + now);
        Array.Copy(moved, 0, _bytes, start, now);
        Changed = true;
        return null;
    }

    /// <summary>The file at least <paramref name="end"/> bytes long, as a Put past its end makes it.</summary>
    private void Reach(int end)
    {
        if (end <= _file.Bytes.Length) return;
        Array.Resize(ref _file.Bytes, end);
    }
}
