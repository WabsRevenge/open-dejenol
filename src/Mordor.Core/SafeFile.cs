using System.Text;

namespace Mordor.Core;

/// <summary>
/// How every save file is written, so that a game that dies part way through a save - a crash, the
/// process killed, the power cut - keeps the file it had, whole, instead of an empty or half-written
/// one. A port necessity: the original Puts records into its MDATA files in place.
///
/// The text goes to <c>&lt;file&gt;.tmp</c> beside the file, is forced to disk (so a power cut cannot
/// leave the rename done and the contents not), and is then renamed over the file. A rename on one
/// volume is all or nothing on NTFS and on Linux file systems: the file is the old one or the new one,
/// never a mixture. Something else holding the file for a moment - a virus scanner, a sync client -
/// gets a few retries before the save gives up; a save that gives up says so in crash.log
/// (<see cref="Log"/>) and leaves the old file and the .tmp as they are.
/// </summary>
public static class SafeFile
{
    /// <summary>Where a save that could not be written is reported: crash.log, set by the program.</summary>
    public static Action<string>? Log { get; set; }

    public const string TempSuffix = ".tmp";

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>File.WriteAllText's job - UTF-8, no byte-order mark - done safely.</summary>
    public static void WriteAllText(string path, string text) => WriteAllBytes(path, Utf8.GetBytes(text));

    /// <summary>A copy of <paramref name="from"/> at <paramref name="to"/>, written safely.</summary>
    public static void Copy(string from, string to) => WriteAllBytes(to, ReadAllBytes(from));

    public static void WriteAllBytes(string path, byte[] bytes)
    {
        try
        {
            Refuse(path);
            if (Path.GetDirectoryName(path) is { Length: > 0 } dir) Directory.CreateDirectory(dir);
            string temp = path + TempSuffix;
            using (var fs = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                fs.Write(bytes, 0, bytes.Length);
                fs.Flush(flushToDisk: true);
            }
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    File.Move(temp, path, overwrite: true);
                    SaveJournal.Wrote(path, bytes);   // the port's save journal: never throws
                    return;
                }
                catch (Exception e) when ((e is IOException or UnauthorizedAccessException) && attempt < 5)
                {
                    Thread.Sleep(40 * attempt);
                }
            }
        }
        catch (Exception e)
        {
            Log?.Invoke($"{path} could not be saved: {e.GetType().Name}: {e.Message}");
            SaveJournal.WriteFailed(path, e);
            throw;
        }
    }

    /// <summary>
    /// <see cref="WriteAllBytes"/> for a world file (docs/design/SAVES-0.2.md 5.3): the same temp, flush
    /// and retries, but a file already there is replaced with <see cref="File.Replace(string, string, string?, bool)"/>,
    /// which keeps the version it replaces as <c>&lt;file&gt;.prev</c> by a rename, at no extra write.
    /// </summary>
    public static void WriteKeepingPrevious(string path, byte[] bytes)
    {
        try
        {
            Refuse(path);
            if (Path.GetDirectoryName(path) is { Length: > 0 } dir) Directory.CreateDirectory(dir);
            string temp = path + TempSuffix;
            using (var fs = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                fs.Write(bytes, 0, bytes.Length);
                fs.Flush(flushToDisk: true);
            }
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    if (File.Exists(path)) File.Replace(temp, path, path + SaveFolder.PreviousSuffix, ignoreMetadataErrors: true);
                    else File.Move(temp, path);
                    SaveJournal.Wrote(path, bytes);
                    return;
                }
                catch (Exception e) when ((e is IOException or UnauthorizedAccessException) && attempt < 5)
                {
                    Thread.Sleep(40 * attempt);
                }
            }
        }
        catch (Exception e)
        {
            Log?.Invoke($"{path} could not be saved: {e.GetType().Name}: {e.Message}");
            SaveJournal.WriteFailed(path, e);
            throw;
        }
    }

    // ---------------------------------------------------------------- folders never written

    private static readonly object RefusedGate = new();
    private static readonly List<string> RefusedDirs = new();

    /// <summary>
    /// A saves folder this game must not write anything into (a 0.1 folder at the title, docs/design/SAVES-0.2.md
    /// 7.1): from now on every write through here under it is refused with an exception, as is the save
    /// journal's and the crash log's (<see cref="IsRefused"/>). A guard behind the title's own check.
    /// </summary>
    public static void RefuseWritesUnder(string dir)
    {
        try
        {
            string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir));
            lock (RefusedGate) if (!RefusedDirs.Contains(full, StringComparer.OrdinalIgnoreCase)) RefusedDirs.Add(full);
        }
        catch { }
    }

    /// <summary>
    /// A folder refused by <see cref="RefuseWritesUnder"/> written into again: the title's, once the
    /// player has said to convert a 0.1 folder (docs/design/SAVES-0.2.md 7.2) or a cut-short conversion
    /// is to be finished.
    /// </summary>
    public static void AllowWritesUnder(string dir)
    {
        try
        {
            string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir));
            lock (RefusedGate) RefusedDirs.RemoveAll(d => string.Equals(d, full, StringComparison.OrdinalIgnoreCase));
        }
        catch { }
    }

    /// <summary>For the tests: every folder refused by <see cref="RefuseWritesUnder"/> let go again.</summary>
    public static void ClearRefused()
    {
        lock (RefusedGate) RefusedDirs.Clear();
    }

    /// <summary>Whether <paramref name="path"/> is in, or is, a folder this game must not write into (<see cref="RefuseWritesUnder"/>).</summary>
    public static bool IsRefused(string path)
    {
        try
        {
            string full = Path.GetFullPath(path);
            lock (RefusedGate)
                foreach (string d in RefusedDirs)
                    if (string.Equals(full, d, StringComparison.OrdinalIgnoreCase)
                        || full.StartsWith(d + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                        || full.StartsWith(d + Path.AltDirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                        return true;
        }
        catch { }
        return false;
    }

    private static void Refuse(string path)
    {
        if (IsRefused(path)) throw new UnauthorizedAccessException($"{path} is in a saves folder this version does not write into");
    }

    // ---------------------------------------------------------------- reading

    /// <summary>How many times a read is tried while the file is held by something else.</summary>
    public const int ReadTries = 5;

    /// <summary>
    /// File.ReadAllText's job, but a file held for a moment by something else - a mod writing its own
    /// file beside the saves and moving it over, a virus scanner, a sync client - is tried again a few
    /// times (<see cref="ReadTries"/>, about a tenth of a second in all) before the read gives up. What
    /// it gives up with is the system's own exception: <see cref="IsBusy"/> tells a file in use from one
    /// that is not there or will not read.
    /// </summary>
    public static string ReadAllText(string path) => Retried(() => File.ReadAllText(path));

    /// <summary>File.ReadAllBytes's job, retried as <see cref="ReadAllText"/> is.</summary>
    public static byte[] ReadAllBytes(string path) => Retried(() => File.ReadAllBytes(path));

    private static T Retried<T>(Func<T> read)
    {
        for (int attempt = 1; ; attempt++)
        {
            try { return read(); }
            // denied access is tried again too: Windows says that of a file being replaced
            catch (Exception e) when ((IsBusy(e) || e is UnauthorizedAccessException) && attempt < ReadTries)
            {
                Thread.Sleep(10 * attempt);
            }
        }
    }

    /// <summary>
    /// Whether a failed open or read was the file being in use by something else - a sharing or lock
    /// violation - and not damage: not a missing file or folder, not content that will not parse (a
    /// JsonException or InvalidDataException is no IOException). Such a file is whole as far as anyone
    /// knows, and is never reported as a damaged save (<see cref="SaveRecovery.Damaged"/>). Away from
    /// Windows, with no sharing modes, it is a plain IOException (a lock another process holds).
    /// </summary>
    public static bool IsBusy(Exception e)
    {
        if (e is not IOException io
            || e is FileNotFoundException or DirectoryNotFoundException or PathTooLongException
                 or EndOfStreamException or DriveNotFoundException)
            return false;
        if (OperatingSystem.IsWindows())
            return (io.HResult & 0xFFFF) is 32 or 33;   // ERROR_SHARING_VIOLATION, ERROR_LOCK_VIOLATION
        return e.GetType() == typeof(IOException);
    }
}
