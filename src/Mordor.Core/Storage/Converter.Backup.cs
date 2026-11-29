using System.IO.Compression;
using System.Security.Cryptography;

namespace Mordor.Core.Storage;

/// <summary>
/// An event backup (docs/design/SAVES-0.2.md 8): a zip of some of a saves folder's entries, taken
/// before something changes them, in <c>backups/before-&lt;what&gt;-yyyyMMdd-HHmmss.zip</c>. Written as
/// <c>.tmp</c>, flushed to disk, opened again and checked entry by entry (size and SHA-256 against the
/// bytes it was made from) and only then renamed into place, so a backup that exists is whole. The
/// conversion's is the first; the backups of step 8 (daily, before a restore, an edit or a delete)
/// take this over.
/// </summary>
public static class EventBackup
{
    /// <summary>
    /// The entries <paramref name="relativePaths"/> of <paramref name="root"/> (files, and folders with
    /// everything in them; '/' between the parts) zipped into <c>backups/before-&lt;what&gt;-&lt;stamp&gt;.zip</c>
    /// of <paramref name="root"/> (a second one the same second gets "-2"). Answers the zip's path
    /// relative to <paramref name="root"/>. Throws when it cannot be written or does not check; then no
    /// zip is left behind. Only reads the entries.
    /// </summary>
    public static string Take(string root, string what, IEnumerable<string> relativePaths, DateTime now)
    {
        string dir = new SaveFolder(root).BackupsDir;
        Directory.CreateDirectory(dir);
        string name = $"before-{what}-{Converter.Stamp(now)}";
        string path = Path.Combine(dir, name + ".zip");
        for (int n = 2; File.Exists(path) || File.Exists(path + SafeFile.TempSuffix); n++) path = Path.Combine(dir, $"{name}-{n}.zip");
        Write(root, relativePaths, path);
        return Path.GetRelativePath(root, path).Replace('\\', '/');
    }

    /// <summary>
    /// The zip itself, at <paramref name="zipPath"/>, of the entries of <paramref name="root"/>: written
    /// beside itself, flushed, checked, renamed. Every file is read once, and the zip is checked against
    /// those very bytes.
    /// </summary>
    public static void Write(string root, IEnumerable<string> relativePaths, string zipPath)
    {
        // every file under the entries, by its path in the zip; links and junctions not followed
        var files = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var emptyFolders = new SortedSet<string>(StringComparer.Ordinal);
        var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false };
        foreach (string rel in relativePaths)
        {
            string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(full)) files[rel] = full;
            else if (Directory.Exists(full))
            {
                foreach (string f in Directory.EnumerateFiles(full, "*", options))
                    files[Path.GetRelativePath(root, f).Replace('\\', '/')] = f;
                // an empty folder is kept as a folder entry, so the backup holds the tree as it was
                foreach (string d in Directory.EnumerateDirectories(full, "*", options).Append(full))
                    if (!Directory.EnumerateFileSystemEntries(d).Any()) emptyFolders.Add(Path.GetRelativePath(root, d).Replace('\\', '/') + "/");
            }
        }

        string temp = zipPath + SafeFile.TempSuffix;
        var made = new Dictionary<string, (long Length, byte[] Hash)>(StringComparer.Ordinal);
        try
        {
            using (var fs = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                using (var zip = new ZipArchive(fs, ZipArchiveMode.Create, leaveOpen: true))
                {
                    foreach (string folder in emptyFolders) zip.CreateEntry(folder);
                    foreach (var (entry, full) in files)
                    {
                        byte[] bytes;
                        using (var src = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                        {
                            var buffer = new MemoryStream();
                            src.CopyTo(buffer);
                            bytes = buffer.ToArray();
                        }
                        var e = zip.CreateEntry(entry, CompressionLevel.Optimal);
                        e.LastWriteTime = File.GetLastWriteTime(full);
                        using (var s = e.Open()) s.Write(bytes, 0, bytes.Length);
                        made[entry] = (bytes.Length, SHA256.HashData(bytes));
                    }
                }
                fs.Flush(flushToDisk: true);
            }
            Check(temp, made, emptyFolders);
            File.Move(temp, zipPath);
        }
        catch
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { }
            throw;
        }
    }

    /// <summary>The zip opened again: every entry there, of its size and SHA-256, and nothing else.</summary>
    private static void Check(string zipPath, Dictionary<string, (long Length, byte[] Hash)> made, ICollection<string> folders)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        int files = 0;
        foreach (var e in zip.Entries)
        {
            if (e.FullName.EndsWith('/'))
            {
                if (!folders.Contains(e.FullName)) throw new InvalidDataException($"{zipPath}: an entry {e.FullName} that was not put in");
                continue;
            }
            if (!made.TryGetValue(e.FullName, out var want)) throw new InvalidDataException($"{zipPath}: an entry {e.FullName} that was not put in");
            using var s = e.Open();
            var buffer = new MemoryStream();
            s.CopyTo(buffer);
            if (buffer.Length != want.Length || !SHA256.HashData(buffer.ToArray()).AsSpan().SequenceEqual(want.Hash))
                throw new InvalidDataException($"{zipPath}: {e.FullName} does not read back as it was written");
            files++;
        }
        if (files != made.Count) throw new InvalidDataException($"{zipPath}: {made.Count - files} entries missing");
    }
}
