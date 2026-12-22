using Mordor.Core;
using Mordor.Modding;

public static partial class ModProbe
{
    /// <summary>
    /// The Engine changes mod: its manifest, the rooms' seeds (<see cref="ModDecisions.RoomSeed"/>)
    /// from the world's salt, and the accurate Seer's answer (<see cref="ModDecisions.SeerSearch"/>).
    /// What the game does with them is SelfCheckProbe's (SeerForesightChecks).
    /// </summary>
    private static void EngineChangesChecks(string scratch, string bundled)
    {
        Console.WriteLine("Engine changes: the manifest, the rooms' seeds and the Seer's answer:");
        var log = new List<string>();
        var world = new SaveFolder(Path.Combine(scratch, "engine"));
        Directory.CreateDirectory(world.ConfigDir);
        var off = Host(world.SettingsFile, log, bundled);
        var em = off.Discovered.FirstOrDefault(d => d.Id == "EngineChanges");
        Check("Engine changes manifest found, no problem", em != null && em.Problem == null, true);
        Check("its name, version and one setting, off",
              $"{em?.Manifest.Name} {em?.Manifest.Version} {string.Join(",", em?.Manifest.Settings.Select(s => s.Key + "=" + s.Default) ?? Array.Empty<string>())}",
              "Engine changes 1.0.0 AccurateSeer=False");
        Check("its setting's label, in a Settings... window of its own headed by its few words",
              $"{em?.Manifest.Settings.Single().Label} | {em?.Manifest.SettingsWindow?.Title} | {em?.Manifest.SettingsWindow?.Intro} | {string.Join(",", em?.Manifest.SettingsWindow?.Groups.SelectMany(g => g.Keys) ?? Array.Empty<string>())}",
              "More accurate seer | Engine changes settings | These are changes to the engine intentionally breaking faithfulness to the original game, which can make it easier or harder. | AccurateSeer");
        Check("not enabled by default (off until ticked, as the others)", off.IsEnabled("EngineChanges"), false);
        var who = new Character { Name = "Ann", Guilds = { new GuildMembership { Guild = "Nomad", Level = 1 } } };
        var room = new RoomRoll(3, 17, 4321.5);
        Check("mods off: no room seeded, the original's Seer", $"{off.RoomSeed(room) == null} {off.SeerSearch(who, null, null, 3) == null}", "True True");

        new ModSettingsStore(world.SettingsFile).SetEnabled("EngineChanges", true);
        var on = Host(world.SettingsFile, log, bundled);
        string saltFile = Path.Combine(world.ModDataDirectory("EngineChanges"), "enginechanges.json");
        Check("on, the setting not ticked: still the original's, and no salt made",
              $"{on.RoomSeed(room) == null} {on.SeerSearch(who, null, null, 3) == null} {File.Exists(saltFile)}", "True True False");

        on.Settings.WriteFlag("EngineChanges", "AccurateSeer", true);
        int? seed = on.RoomSeed(room);
        Check("ticked: a room is seeded, the world's salt kept in the mod's folder of the world", seed != null && File.Exists(saltFile), true);
        Check("the same room in the same state: the same seed", on.RoomSeed(room), seed);
        Check("another stamp, area or level: another seed",
              new[] { on.RoomSeed(room with { Stamp = 4321.75 }), on.RoomSeed(room with { AreaId = 18 }), on.RoomSeed(room with { Level = 4 }) }.All(s => s != null && s != seed), true);
        Check("a room never made (stamp 0) is seeded too, by the salt", on.RoomSeed(room with { Stamp = 0 }) != null, true);
        var again = Host(world.SettingsFile, log, bundled);
        Check("the next session: the salt read back, the same seed", again.RoomSeed(room), seed);

        var other = new SaveFolder(Path.Combine(scratch, "engine2"));
        Directory.CreateDirectory(other.ConfigDir);
        var otherStore = new ModSettingsStore(other.SettingsFile);
        otherStore.SetEnabled("EngineChanges", true);
        otherStore.WriteFlag("EngineChanges", "AccurateSeer", true);
        Check("another world: a salt of its own, so another seed", Host(other.SettingsFile, log, bundled).RoomSeed(room) is int s2 && s2 != seed, true);

        Check("the Seer: reaches 15, sees at 1 - 0.05 x the level, names the best carriers",
              $"{on.SeerSearch(who, null, null, 1)} | {on.SeerSearch(who, null, null, 15)?.Foresight}",
              "SeerSight { Reach = 15, Foresight = 0.95, BestCarriers = True } | 0.25");
        on.Settings.WriteFlag("EngineChanges", "AccurateSeer", false);
        Check("unticked again: the original's at once", $"{on.RoomSeed(room) == null} {on.SeerSearch(who, null, null, 3) == null}", "True True");
        Check("nothing logged as an error", log.Any(l => l.Contains("EngineChanges") && l.Contains("rror")), false);
    }
}
