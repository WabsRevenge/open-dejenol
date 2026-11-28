using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Mordor.Core.Storage.Binary;

/// <summary>
/// The one container every binary world file is (docs/SAVE_FORMAT.md; docs/design/SAVES-0.2.md 5.1):
/// <code>
/// offset size
/// 0      4    magic "ODJ" 0x1A
/// 4      2    kind            (SaveKind)
/// 6      2    kind version
/// 8      4    payload length
/// 12     8    the first 8 bytes of SHA-256 of the payload
/// 20     ...  payload: sections, each u16 id, u16 version, varint length, bytes
/// </code>
/// Little-endian. Sections are written in ascending id order, each at most once, so one state is
/// one file, byte for byte.
/// </summary>
public static class Container
{
    public const int HeaderSize = 20;
    public const int ChecksumSize = 8;

    /// <summary>"ODJ" and 0x1A, which stops a text viewer as PNG's header does.</summary>
    public static ReadOnlySpan<byte> Magic => "ODJ\u001A"u8;

    /// <summary>The first <see cref="ChecksumSize"/> bytes of the payload's SHA-256.</summary>
    public static byte[] Checksum(ReadOnlySpan<byte> payload) => SHA256.HashData(payload)[..ChecksumSize];

    /// <summary>
    /// The header and checksum checked, and the payload cut into its sections; nothing about the
    /// kind's own layout. What the tool's inspector shows of any file. Damaged:
    /// <see cref="SaveDamage.Truncated"/>, <see cref="SaveDamage.BadMagic"/>,
    /// <see cref="SaveDamage.TrailingBytes"/>, <see cref="SaveDamage.BadChecksum"/>, then
    /// <see cref="SaveDamage.Malformed"/> for sections that do not parse.
    /// </summary>
    public static ContainerFile Read(byte[] file)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (file.Length < Magic.Length || !file.AsSpan(0, Magic.Length).SequenceEqual(Magic))
            throw new SaveFileDamagedException(file.Length < Magic.Length ? SaveDamage.Truncated : SaveDamage.BadMagic,
                file.Length < Magic.Length ? $"{file.Length} bytes, shorter than the magic" : "not a binary world file: the magic is not \"ODJ\" 0x1A");
        if (file.Length < HeaderSize)
            throw new SaveFileDamagedException(SaveDamage.Truncated, $"{file.Length} bytes, shorter than the {HeaderSize}-byte header");
        var kind = (SaveKind)BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(4));
        ushort kindVersion = BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(6));
        uint length = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(8));
        long have = file.Length - HeaderSize;
        if (length > have)
            throw new SaveFileDamagedException(SaveDamage.Truncated, $"the header gives a payload of {length} bytes and {have} follow it");
        if (length < have)
            throw new SaveFileDamagedException(SaveDamage.TrailingBytes, $"the header gives a payload of {length} bytes and {have} follow it");
        var payload = file.AsSpan(HeaderSize, (int)length);
        if (!Checksum(payload).AsSpan().SequenceEqual(file.AsSpan(12, ChecksumSize)))
            throw new SaveFileDamagedException(SaveDamage.BadChecksum, "the payload's checksum does not match the header's");

        var sections = new List<ContainerSection>();
        var r = new BinReader(file, HeaderSize, (int)length, $"{kind} payload");
        int lastId = -1;
        while (!r.AtEnd)
        {
            ushort id = r.U16();
            ushort version = r.U16();
            int len = r.Count();
            if (id <= lastId) throw r.Bad(id == lastId ? $"section {id} twice" : $"section {id} after section {lastId}");
            if (version == 0) throw r.Bad($"section {id} has version 0");
            int start = HeaderSize + (int)length - r.Remaining;
            sections.Add(new ContainerSection(id, version, file, start, len));
            r.Skip(len);
            lastId = id;
        }
        return new ContainerFile(kind, kindVersion, sections);
    }

    /// <summary>
    /// <see cref="Read"/>, and the file held to what this build knows of <paramref name="kind"/>:
    /// another kind is <see cref="SaveDamage.WrongKind"/>; a kind version above
    /// <paramref name="knownKindVersion"/>, or a section id not in <paramref name="known"/> or a
    /// section version above its own, is <see cref="SaveFileTooNewException"/>.
    /// </summary>
    public static ContainerFile Open(byte[] file, SaveKind kind, ushort knownKindVersion, params (ushort Id, ushort Version)[] known)
    {
        var c = Read(file);
        if (c.Kind != kind)
            throw new SaveFileDamagedException(SaveDamage.WrongKind, $"a {(Enum.IsDefined(c.Kind) ? c.Kind.ToString() : "kind " + (ushort)c.Kind)} file where {kind} was expected");
        if (c.KindVersion == 0) throw new SaveFileDamagedException(SaveDamage.Malformed, $"{kind} has kind version 0");
        if (c.KindVersion > knownKindVersion) throw new SaveFileTooNewException(kind, null, c.KindVersion, knownKindVersion);
        foreach (var s in c.Sections)
        {
            int at = Array.FindIndex(known, k => k.Id == s.Id);
            if (at < 0) throw new SaveFileTooNewException(kind, s.Id, s.Version, 0);
            if (s.Version > known[at].Version) throw new SaveFileTooNewException(kind, s.Id, s.Version, known[at].Version);
        }
        return c;
    }
}

/// <summary>One section of a container: its id, its version, and its bytes.</summary>
public sealed class ContainerSection
{
    private readonly byte[] _file;
    private readonly int _start;

    public ushort Id { get; }
    public ushort Version { get; }
    public int Length { get; }

    internal ContainerSection(ushort id, ushort version, byte[] file, int start, int length)
    {
        Id = id; Version = version; _file = file; _start = start; Length = length;
    }

    public ReadOnlySpan<byte> Bytes => _file.AsSpan(_start, Length);

    public BinReader Reader(SaveKind kind) => new(_file, _start, Length, $"{kind} section {Id}");
}

/// <summary>A container read: its kind, kind version and sections, in id order.</summary>
public sealed class ContainerFile
{
    public SaveKind Kind { get; }
    public ushort KindVersion { get; }
    public IReadOnlyList<ContainerSection> Sections { get; }

    internal ContainerFile(SaveKind kind, ushort kindVersion, IReadOnlyList<ContainerSection> sections)
    {
        Kind = kind; KindVersion = kindVersion; Sections = sections;
    }

    /// <summary>The section with this id, or null when the file has none.</summary>
    public ContainerSection? Section(ushort id)
    {
        foreach (var s in Sections) if (s.Id == id) return s;
        return null;
    }

    /// <summary>
    /// The section's reader handed to <paramref name="read"/>, and then held to have read all of it;
    /// false, and nothing called, when the file has no such section.
    /// </summary>
    public bool Read(ushort id, Action<BinReader, ushort> read)
    {
        if (Section(id) is not ContainerSection s) return false;
        var r = s.Reader(Kind);
        read(r, s.Version);
        r.End();
        return true;
    }
}

/// <summary>
/// Builds a container: sections added in ascending id order, then <see cref="ToArray"/> puts the
/// header, length and checksum in front of them.
/// </summary>
public sealed class ContainerWriter
{
    private readonly SaveKind _kind;
    private readonly ushort _kindVersion;
    private readonly BinWriter _payload = new();
    private int _lastId = -1;

    public ContainerWriter(SaveKind kind, ushort kindVersion)
    {
        if (kindVersion == 0) throw new ArgumentOutOfRangeException(nameof(kindVersion), "a kind version starts at 1");
        _kind = kind; _kindVersion = kindVersion;
    }

    /// <summary>A section, its body written by <paramref name="write"/>.</summary>
    public ContainerWriter Section(ushort id, ushort version, Action<BinWriter> write)
    {
        if (id <= _lastId) throw new InvalidOperationException($"section {id} after section {_lastId}: sections go in ascending id order, each once");
        if (version == 0) throw new ArgumentOutOfRangeException(nameof(version), "a section version starts at 1");
        var body = new BinWriter();
        write(body);
        _payload.U16(id);
        _payload.U16(version);
        _payload.Count(body.Length);
        _payload.Bytes(body.Written);
        _lastId = id;
        return this;
    }

    public byte[] ToArray()
    {
        var payload = _payload.Written;
        var file = new byte[Container.HeaderSize + payload.Length];
        Container.Magic.CopyTo(file);
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(4), (ushort)_kind);
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(6), _kindVersion);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(8), (uint)payload.Length);
        Container.Checksum(payload).CopyTo(file.AsSpan(12));
        payload.CopyTo(file.AsSpan(Container.HeaderSize));
        return file;
    }
}
