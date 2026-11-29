using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Mordor.Core.Storage;

/// <summary>
/// A backup's <c>manifest.json</c> (docs/design/SAVES-0.2.md 8), the browser branch's
/// <c>AutoBackups</c> manifest grown into JSON: every file in the zip with its size and SHA-256, the
/// world's hash over them, and the characters in it - id, name, file, and for a character log its
/// last <c>seq</c> and hash, so a log in the zip can be checked to replay to what was packed and a
/// tool can show the characters without opening their files.
/// </summary>
public sealed class BackupManifest
{
    /// <summary>The manifest's own layout; any other number is refused.</summary>
    public const int CurrentFormat = 1;

    public int Format { get; set; } = CurrentFormat;
    /// <summary><c>daily</c>, or the event's kind (<c>before-restore</c>, ...): the file name's first part.</summary>
    public string Kind { get; set; } = "";
    /// <summary>When it was taken, local time, <c>yyyy-MM-ddTHH:mm:ss</c> (the file name's stamp says the same).</summary>
    public string Taken { get; set; } = "";
    /// <summary>The version of the game or tool that took it; null when none was said.</summary>
    public string? WrittenBy { get; set; }
    /// <summary><see cref="WorldBackups.WorldHashOf"/> of <see cref="Files"/>: two backups of the same world have the same one.</summary>
    public string WorldHash { get; set; } = "";
    public List<BackupFile> Files { get; set; } = new();
    public List<BackupCharacter> Characters { get; set; } = new();
    /// <summary>
    /// Set on a backup of entries that are not the world (<see cref="WorldBackups.TakeEntries"/>: the 0.1
    /// files before the conversion): its files may be anywhere in the saves folder, and its empty
    /// folders are listed here. Such a backup is never restored as a world. Null on a world's backup.
    /// </summary>
    public List<string>? Folders { get; set; }

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public byte[] ToBytes() => JsonSerializer.SerializeToUtf8Bytes(this, Json);

    /// <summary>A manifest read back; throws on JSON that is not one.</summary>
    public static BackupManifest Parse(byte[] bytes) =>
        JsonSerializer.Deserialize<BackupManifest>(bytes, Json) ?? throw new InvalidDataException("the manifest is empty");
}

/// <summary>One file of a backup: its path in the world ('/' between the parts), its size and its SHA-256 (lower-case hex).</summary>
public sealed record BackupFile(string Path, long Bytes, string Sha256);

/// <summary>
/// One character of a backup: its id, its name, its file, and for a log (<c>.jsonl</c>) the last
/// <c>seq</c> and hash it replayed to when packed. A log that did not replay is packed as it is, with
/// <see cref="Damaged"/> saying why and no <see cref="Seq"/> or <see cref="Hash"/>: it is kept, never
/// compacted.
/// </summary>
public sealed record BackupCharacter(string Id, string Name, string File, long? Seq = null, string? Hash = null, string? Damaged = null);

public static partial class WorldBackups
{
    /// <summary>SHA-256 of bytes, lower-case hex.</summary>
    public static string Sha256Of(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    /// <summary>
    /// The world's hash: SHA-256 of each file's path, LF, its SHA-256, LF, the files in ordinal order of
    /// their paths. The same world gives the same hash whenever and wherever it is packed.
    /// </summary>
    public static string WorldHashOf(IEnumerable<BackupFile> files)
    {
        var sb = new StringBuilder();
        foreach (var f in files.OrderBy(f => f.Path, StringComparer.Ordinal))
            sb.Append(f.Path).Append('\n').Append(f.Sha256).Append('\n');
        return Sha256Of(Encoding.UTF8.GetBytes(sb.ToString()));
    }
}
