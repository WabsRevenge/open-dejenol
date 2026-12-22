using Mordor.Core;
using Mordor.Modding;

namespace Mordor.Mod.EngineChanges;

/// <summary>
/// Engine changes: changes to how the game itself works, beyond the original - each a setting of
/// its own, off until ticked. Unlike the Quality of Life mod's, these change what the game does,
/// not how it is played by hand.
///
/// - **More accurate seer** (<see cref="AccurateSeer"/>). The rooms are drawn from seeds
///   (<see cref="ModDecisions.RoomSeed"/>, <see cref="RoomSeeds"/>): a room made afresh is drawn from
///   the world's salt, its level, its area and its stamp, so the same room in the same state holds
///   the same monsters whoever walks in - nothing about how often anything appears changes. And the
///   Seer (<see cref="ModDecisions.SeerSearch"/>) reaches level 15; once his own search has not
///   failed, he looks through the level's rooms, at a chance of 1 - 0.05 x the level, for one the
///   monster stands in or will stand in when next made, names a square of it exactly and makes the
///   room then and there; for an item he names the creatures that really can leave it, best first.
///   He makes nothing that was not coming, and asking again finds the same room, so he cannot be
///   used to farm a monster - only to find one.
/// </summary>
public sealed class EngineChangesMod : IMod, IModLifecycle
{
    public const string AccurateSeer = "AccurateSeer";

    /// <summary>The deepest level the accurate Seer looks on: the dungeon's last.</summary>
    public const int SeerReach = 15;

    /// <summary>The chance the accurate Seer looks through the level's rooms: 1 - 0.05 x the level.</summary>
    public static double Foresight(int level) => Math.Clamp(1.0 - 0.05 * level, 0, 1);

    /// <summary>The world's salt (enginechanges.json in the mod's folder of the world).</summary>
    public WorldSalt Salt { get; private set; } = new(null, null);

    /// <summary>Nothing to put back: the hooks are wired once in <see cref="Load"/>, and the host calls them only while the mod is on.</summary>
    public void OnEnable() { }

    /// <summary>Switched off: the host asks neither question, and rooms and the Seer are the original's.</summary>
    public void OnDisable() { }

    public void Load(IModContext ctx)
    {
        var s = ctx.Settings;
        void Report(string what, Exception ex) { try { ctx.Log.Error(what, ex); } catch { } }
        var salt = Salt = new WorldSalt(Path.Combine(ctx.DataDirectory, WorldSalt.FileName), Report);
        // a world whose salt cannot be kept has no seeds: the Seer must not see a different future
        // each session, so he is then the original's
        ctx.Decisions.RoomSeed = room => s.Get(AccurateSeer) && salt.Value is long v ? RoomSeeds.Seed(v, room) : null;
        ctx.Decisions.SeerSearch = q => s.Get(AccurateSeer) ? new SeerSight(SeerReach, Foresight(q.Level), BestCarriers: true) : null;
        ctx.Log.Info("ready");
    }
}

/// <summary>A room's seed, from the world's salt and the room as it stands (<see cref="RoomRoll"/>).</summary>
public static class RoomSeeds
{
    /// <summary>
    /// SplitMix64 over the salt, the level, the area and the stamp's bits: the same room in the same
    /// state gives the same seed, in every run and on every machine, and any change of them another.
    /// </summary>
    public static int Seed(long salt, RoomRoll room)
    {
        ulong h = Mix((ulong)salt);
        h = Mix(h ^ (ulong)(uint)room.Level);
        h = Mix(h ^ (ulong)(uint)room.AreaId);
        h = Mix(h ^ (ulong)BitConverter.DoubleToInt64Bits(room.Stamp));
        return unchecked((int)(h ^ (h >> 32)));
    }

    private static ulong Mix(ulong z)
    {
        unchecked
        {
            z += 0x9E3779B97F4A7C15;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EB;
            return z ^ (z >> 31);
        }
    }
}

/// <summary>
/// The world's salt: a random number made the first time a room is seeded, and kept in the world
/// (<c>mods/EngineChanges/enginechanges.json</c>), so that two worlds are seeded differently and a
/// world is seeded the same way from one session to the next. Null when there is no file and none
/// can be written.
/// </summary>
public sealed class WorldSalt
{
    public const string FileName = "enginechanges.json";
    private readonly string? _path;
    private readonly Action<string, Exception>? _report;
    private long? _value;
    private bool _tried;

    public WorldSalt(string? path, Action<string, Exception>? report) { _path = path; _report = report; }

    public long? Value
    {
        get
        {
            if (_value != null || _tried || _path == null) return _value;
            _tried = true;
            try
            {
                if (File.Exists(_path)
                    && System.Text.Json.JsonSerializer.Deserialize<Saved>(SafeFile.ReadAllText(_path)) is { Salt: { Length: > 0 } text }
                    && long.TryParse(text, System.Globalization.NumberStyles.HexNumber, null, out long read))
                    return _value = read;
            }
            catch (Exception ex) { _report?.Invoke("reading " + FileName + ", a new salt is made", ex); }
            try
            {
                long made = BitConverter.ToInt64(System.Security.Cryptography.RandomNumberGenerator.GetBytes(8));
                SafeFile.WriteAllText(_path, System.Text.Json.JsonSerializer.Serialize(new Saved { Salt = made.ToString("x16") }));
                return _value = made;
            }
            catch (Exception ex) { _report?.Invoke("writing " + FileName, ex); return null; }
        }
    }

    private sealed class Saved { public string Salt { get; set; } = ""; }
}
