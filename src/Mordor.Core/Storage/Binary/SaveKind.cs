namespace Mordor.Core.Storage.Binary;

/// <summary>
/// What a binary world file holds: the container's <c>kind</c> (docs/SAVE_FORMAT.md). The numbers are
/// the format's and never change; a kind that goes is never reused.
/// </summary>
public enum SaveKind : ushort
{
    Roster = 1,
    Parties = 2,
    World = 3,
    AutomapLevel = 4,
    DungeonLevel = 5,
    Library = 6,
    Records = 7,
    Store = 8,
    Confinement = 9,
    Guildmasters = 10,
    GuildLog = 11,
}

/// <summary>Why a binary world file is damaged (<see cref="SaveFileDamagedException"/>).</summary>
public enum SaveDamage
{
    /// <summary>Shorter than the 20-byte header, or than the payload the header gives.</summary>
    Truncated,
    /// <summary>The first four bytes are not <c>"ODJ" 0x1A</c>.</summary>
    BadMagic,
    /// <summary>Bytes after the payload the header gives.</summary>
    TrailingBytes,
    /// <summary>The payload's SHA-256 does not begin with the header's eight bytes.</summary>
    BadChecksum,
    /// <summary>A whole, checksummed file of another kind than the one asked for.</summary>
    WrongKind,
    /// <summary>
    /// The checksum holds but the payload does not parse: a section or a value runs past its end,
    /// a varint is too long or not in its shortest form, a string is not UTF-8, a section is
    /// repeated, out of order or left unread, a version is 0, a value is out of its range. Only a
    /// writer's fault can give this, never a torn or flipped file.
    /// </summary>
    Malformed,
}

/// <summary>A binary world file that cannot be read: damaged, or written by a newer version.</summary>
public abstract class SaveFileException : Exception
{
    protected SaveFileException(string message) : base(message) { }
}

/// <summary>
/// The file is damaged (docs/design/SAVES-0.2.md 5.1): its magic, length or checksum is wrong, or
/// it does not parse. Nothing of it is read.
/// </summary>
public sealed class SaveFileDamagedException : SaveFileException
{
    public SaveDamage Reason { get; }

    public SaveFileDamagedException(SaveDamage reason, string detail) : base($"damaged ({reason}): {detail}") => Reason = reason;
}

/// <summary>
/// The file was written by a newer version: its kind version, or one of its sections' ids or
/// versions, is past what this build knows. It is refused whole, never read with a part dropped.
/// </summary>
public sealed class SaveFileTooNewException : SaveFileException
{
    public SaveKind Kind { get; }
    /// <summary>The section that is too new, or null when it is the kind version.</summary>
    public ushort? SectionId { get; }
    /// <summary>The version the file has (a section's, or the kind's).</summary>
    public ushort Version { get; }
    /// <summary>The newest version this build reads; 0 for a section id it does not know at all.</summary>
    public ushort Known { get; }

    public SaveFileTooNewException(SaveKind kind, ushort? sectionId, ushort version, ushort known)
        : base(sectionId is ushort s
            ? (known == 0 ? $"too new: {kind} section {s} (version {version}) is not known to this version"
                          : $"too new: {kind} section {s} is version {version}, this version reads up to {known}")
            : $"too new: {kind} is version {version}, this version reads up to {known}")
    {
        Kind = kind; SectionId = sectionId; Version = version; Known = known;
    }
}
