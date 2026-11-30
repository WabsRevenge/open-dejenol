using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

namespace Mordor.Core;

/// <summary>
/// <c>world.lock</c> at the top of the saves folder (docs/design/SAVES-0.2.md 10.2): present while a
/// game has the world open, holding its process id, the machine, when it started and when it last
/// said it was still there - refreshed every minute. A second game started on the same folder finds
/// it and is refused with a box (the title), so two copies never write one world, which the save
/// journal could only report after the fact. A port necessity: the original ran once per machine.
///
/// A lock is <b>stale</b>, and taken over, when it names this machine and its process is gone (or is
/// another program that took the id since), or when it has not been refreshed for
/// <see cref="StaleAfter"/> (a game killed on another machine sharing the folder). A lock that will not
/// read is stale too: it can only be a write cut short. The game editor (a later step) opens a locked
/// world read-only.
/// </summary>
public sealed class WorldLock : IDisposable
{
    /// <summary>How often the lock says the game is still there.</summary>
    public static readonly TimeSpan RefreshEvery = TimeSpan.FromMinutes(1);

    /// <summary>How long a lock may go unrefreshed before it is taken for a game that died without letting go.</summary>
    public static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(5);

    /// <summary>What the lock file holds.</summary>
    public sealed record Holder(int Pid, string Machine, DateTime Started, DateTime Refreshed, DateTime? ProcessStarted = null)
    {
        /// <summary>"process 1234 on DESKTOP, since 28 November 2026 12:03": for the box.</summary>
        public string Describe() =>
            $"process {Pid} on {Machine}, since {Started.ToLocalTime().ToString("d MMMM yyyy HH:mm", CultureInfo.InvariantCulture)}";
    }

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    private readonly string _path;
    private readonly Holder _mine;
    private readonly Timer _timer;
    private readonly object _gate = new();
    private bool _released;

    /// <summary>The lock file this holds.</summary>
    public string Path => _path;

    private WorldLock(string path, Holder mine)
    {
        _path = path;
        _mine = mine;
        _timer = new Timer(_ => Refresh(), null, RefreshEvery, RefreshEvery);
    }

    /// <summary>For the tests: whether a process id is a live process of this machine that started at that time (null: any start).</summary>
    public static Func<int, DateTime?, bool> IsRunning { get; set; } = Running;

    private static bool Running(int pid, DateTime? started)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            if (p.HasExited) return false;
            if (started is DateTime s)
            {
                try { return Math.Abs((p.StartTime.ToUniversalTime() - s).TotalSeconds) < 5; }
                catch { return true; }   // a process whose start cannot be read is taken as the one
            }
            return true;
        }
        catch { return false; }
    }

    /// <summary>The lock as the file holds it, or null when there is none or it does not read.</summary>
    public static Holder? Read(string savesDir)
    {
        try
        {
            string p = new SaveFolder(savesDir).LockFile;
            if (!File.Exists(p)) return null;
            return JsonSerializer.Deserialize<Holder>(File.ReadAllText(p), Json);
        }
        catch { return null; }
    }

    /// <summary>
    /// Whether <paramref name="h"/> is another game that still has the world: a live process of this
    /// machine (not this one), or a lock of another machine refreshed within <see cref="StaleAfter"/>.
    /// </summary>
    public static bool HeldByOther(Holder h, DateTime nowUtc)
    {
        bool here = string.Equals(h.Machine, Environment.MachineName, StringComparison.OrdinalIgnoreCase);
        if (here)
        {
            if (h.Pid == Environment.ProcessId) return false;
            return IsRunning(h.Pid, h.ProcessStarted);
        }
        return nowUtc - h.Refreshed < StaleAfter;
    }

    /// <summary>
    /// The world in <paramref name="savesDir"/> taken for this game: the lock written (the folder made
    /// if it is not there yet), and refreshed every minute until <see cref="Dispose"/>. Null when another
    /// game has it (<paramref name="other"/> says which), or when the lock cannot be written
    /// (<paramref name="error"/>) - then nothing was written.
    /// </summary>
    public static WorldLock? Take(string savesDir, out Holder? other, out string? error)
    {
        other = null;
        error = null;
        var now = DateTime.UtcNow;
        if (Read(savesDir) is Holder h && HeldByOther(h, now)) { other = h; return null; }
        DateTime? started = null;
        try { using var me = Process.GetCurrentProcess(); started = me.StartTime.ToUniversalTime(); } catch { }
        var mine = new Holder(Environment.ProcessId, Environment.MachineName, now, now, started);
        string path = new SaveFolder(savesDir).LockFile;
        try
        {
            Directory.CreateDirectory(savesDir);
            Write(path, mine);
        }
        catch (Exception e) { error = e.Message; return null; }
        return new WorldLock(path, mine);
    }

    private static void Write(string path, Holder h) =>
        SafeFile.WriteAllText(path, JsonSerializer.Serialize(h, Json));

    /// <summary>The lock said to be still held, now - what the timer does every minute. Never throws.</summary>
    public void Refresh()
    {
        lock (_gate)
        {
            if (_released) return;
            try
            {
                // a lock someone else has taken over meanwhile (this game was taken for dead) is theirs now
                // nor a lock that is gone (the folder deleted, or moved): it is not made again
                if (ReadPath(_path) is not Holder there || there.Pid != _mine.Pid || there.Machine != _mine.Machine) return;
                Write(_path, _mine with { Refreshed = DateTime.UtcNow });
            }
            catch { }
        }
    }

    private static Holder? ReadPath(string path)
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<Holder>(File.ReadAllText(path), Json) : null; }
        catch { return null; }
    }

    /// <summary>The world let go: the lock removed, if it is still this game's. Never throws.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_released) return;
            _released = true;
            _timer.Dispose();
            try
            {
                if (ReadPath(_path) is Holder there && there.Pid == _mine.Pid && there.Machine == _mine.Machine) File.Delete(_path);
            }
            catch { }
        }
    }

    // ------------------------------------------------------------------ the game's one lock

    private static readonly object HeldGate = new();
    private static WorldLock? _held;

    /// <summary>The lock this game holds, or null: taken at the title (<see cref="TakeForGame"/>), let go as the program ends.</summary>
    public static WorldLock? Held { get { lock (HeldGate) return _held; } }

    /// <summary>
    /// The title's take: the world locked for the rest of the run, once - a second call on the folder
    /// already held answers true at once. False when another game has it (<paramref name="other"/>);
    /// a lock that cannot be written at all (a read-only folder) does not stop the game, and says so
    /// in crash.log (<paramref name="error"/>).
    /// </summary>
    public static bool TakeForGame(string savesDir, out Holder? other, out string? error)
    {
        other = null;
        error = null;
        lock (HeldGate)
        {
            if (_held != null && SamePath(System.IO.Path.GetDirectoryName(_held._path) ?? "", savesDir)) return true;
            _held?.Dispose();
            _held = Take(savesDir, out other, out error);
            return other == null;
        }
    }

    /// <summary>The game's lock let go (the program ending). Never throws.</summary>
    public static void ReleaseForGame()
    {
        lock (HeldGate)
        {
            _held?.Dispose();
            _held = null;
        }
    }

    private static bool SamePath(string a, string b)
    {
        try { return string.Equals(System.IO.Path.GetFullPath(a).TrimEnd('\\', '/'), System.IO.Path.GetFullPath(b).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase); }
        catch { return false; }
    }
}
