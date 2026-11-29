using System.IO.Compression;
using System.Reflection;
using System.Text.RegularExpressions;
using Mordor.Core;
using Mordor.Modding;

/// <summary>
/// The mod API on the 0.2 saves folder (docs/design/SAVES-0.2.md 9.1, folded into API version 18): each
/// mod's DataDirectory (the world's <c>mods/&lt;id&gt;/</c>), LocalDirectory (this machine's
/// <c>config/mods/&lt;id&gt;/</c>) and LegacyDataDirectory (<c>0.1-files/</c> after a conversion, else
/// null); mod.json's <c>dataFiles</c> gone with SaveRecovery's list of mod files; ModGame.SavedCharacters;
/// CharacterDeleted with the id; and no way through the API for a mod to write into <c>characters/</c> or
/// <c>world/</c>. Every folder here is a scratch one.
/// </summary>
public static partial class ModProbe
{
    /// <summary>A loaded mod's own context, as its Load was handed it.</summary>
    private static IModContext ContextOf(LoadedMod lm) =>
        (IModContext)typeof(LoadedMod).GetProperty("Context", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(lm)!;

    private static void SavesApiChecks(string scratch, string bundled)
    {
        Console.WriteLine("the mod API on the 0.2 saves folder (API version 18): each mod's folders:");
        string s = Path.Combine(scratch, "saves02");
        var folder = new SaveFolder(s);
        Directory.CreateDirectory(folder.ConfigDir);
        string ini = folder.SettingsFile;
        new ModSettingsStore(ini).SetEnabled("Cartographer", true);
        var log = new List<string>();
        var host = Host(ini, log, bundled);
        var lm = host.Loaded.Single(l => l.Id == "Cartographer");
        var ctx = ContextOf(lm);
        string Rel(string? p) => p == null ? "null" : Path.GetRelativePath(s, p).Replace('\\', '/');
        Check("DataDirectory: the world's mods/<mod id>, LocalDirectory: this machine's config/mods/<mod id>, LegacyDataDirectory: none for a world never converted",
              $"{Rel(ctx.DataDirectory)} {Rel(ctx.LocalDirectory)} {Rel(ctx.LegacyDataDirectory)}", "mods/Cartographer config/mods/Cartographer null");
        Check("... and settings.ini in config/ beside them", Rel(host.Settings.Path), "config/settings.ini");
        Directory.CreateDirectory(folder.LegacyFilesDir);
        var after = Host(ini, log, bundled);
        Check("a world converted from 0.1 (0.1-files there): LegacyDataDirectory is it",
              Rel(ContextOf(after.Loaded.Single(l => l.Id == "Cartographer")).LegacyDataDirectory), "0.1-files");
        Directory.Delete(folder.LegacyFilesDir);
        Check("... looked at as the mod loads: the folder deleted by the player, null at the next start",
              Rel(ContextOf(Host(ini, log, bundled).Loaded.Single(l => l.Id == "Cartographer")).LegacyDataDirectory), "null");
        Check("SaveFolder names them: mods/<id>, config/mods/<id>, 0.1-files",
              $"{Rel(folder.ModDataDirectory("X"))} {Rel(folder.ModLocalDirectory("X"))} {Rel(folder.LegacyFilesDir)} {SaveFolder.LegacyFilesName}",
              "mods/X config/mods/X 0.1-files 0.1-files");

        Console.WriteLine("mod.json dataFiles is gone (API version 18):");
        Check("no ModManifest.DataFiles, no SaveRecovery.ModDataFiles or IsModFile",
              $"{typeof(ModManifest).GetProperty("DataFiles") == null} {typeof(SaveRecovery).GetMethod("ModDataFiles") == null} {typeof(SaveRecovery).GetMethod("IsModFile") == null}",
              "True True True");
        Check("no bundled mod's mod.json names any", Directory.GetFiles(bundled, "mod.json", SearchOption.AllDirectories)
              .Count(f => File.ReadAllText(f).Contains("dataFiles", StringComparison.OrdinalIgnoreCase)), 0);
        Check("... nor any source under src/Mods, src/Mordor.Modding or src/Mordor.Core",
              new[] { "src/Mods", "src/Mordor.Modding", "src/Mordor.Core" }.SelectMany(d => Directory.GetFiles(PortTree.At(d), "*.cs", SearchOption.AllDirectories))
                  .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar))
                  .Count(f => Regex.IsMatch(File.ReadAllText(f), @"\bDataFiles\b|SaveRecovery\.(IsModFile|ModDataFiles)\b")), 0);
        string oldMod = Path.Combine(scratch, "old-manifest");
        Directory.CreateDirectory(oldMod);
        File.WriteAllText(Path.Combine(oldMod, "mod.json"), "{ \"id\": \"Old\", \"assembly\": \"Old.dll\", \"entryType\": \"Old.Mod\", \"dataFiles\": [ \"old.json\" ] }");
        var oldRead = ModManifest.Read(Path.Combine(oldMod, "mod.json"));
        Check("a mod.json built for 17 that still names dataFiles reads, the line ignored", $"{oldRead.Id} {oldRead.Problem ?? "none"}", "Old none");
        Check("a log a mod left in characters/ is taken for a damaged character, as any other there: no mod file is one by name",
              SaveRecovery.MayBeCharacter(Path.Combine(folder.CharactersDir, "dpsmeter" + SaveFolder.CharacterExtension)), true);
        Check("... and none of a mod's own folder is", SaveRecovery.MayBeCharacter(Path.Combine(folder.ModDataDirectory("DpsMeter"), "dpsmeter.json")), false);

        Console.WriteLine("ModGame.SavedCharacters and CharacterDeleted with the id:");
        Character Saved(string name, string id)
        {
            var c = new Character { Name = name, Id = id, Guilds = { new GuildMembership { Guild = "Nomad", Level = 1 } } };
            Check($"... {name} saved into the world for the check", new Party(c).TrySaveAll(s, SaveCause.Command), true);
            return c;
        }
        Saved("Aldric", "a1b2c3d4e5f6");
        Saved("Brenna", "k7m2q9x4h1za");
        var listed = ctx.Game.SavedCharacters;
        Check("every character in the world, loaded or not, by id and name (nobody is in play)",
              string.Join(",", listed.OrderBy(r => r.Name, StringComparer.Ordinal).Select(r => $"{r.Id}={r.Name}")), "a1b2c3d4e5f6=Aldric,k7m2q9x4h1za=Brenna");
        Check("... read each time it is asked: a character saved since is in it", (Saved("Cyrus", "m3n4p5q6r7s8") is var _ ? ctx.Game.SavedCharacters.Count : 0), 3);
        Check("... the static the game reads them with gives the same", string.Join(",", ModHost.SavedCharactersIn(s).Select(r => r.Id).Order(StringComparer.Ordinal)),
              "a1b2c3d4e5f6,k7m2q9x4h1za,m3n4p5q6r7s8");
        host.SavedCharacterSource = () => new[] { new CharacterRef("zz", "Given") };
        Check("a host given its own source (the probes'): that one", string.Join(",", ctx.Game.SavedCharacters.Select(r => $"{r.Id}={r.Name}")), "zz=Given");
        host.SavedCharacterSource = () => throw new IOException("no folder");
        Check("... a source that throws: none, never a throw into the mod", ctx.Game.SavedCharacters.Count, 0);
        host.SavedCharacterSource = null;
        Check("no saves folder at all: none", new ModGame().SavedCharacters.Count, 0);
        var deleted = new List<string>();
        ctx.Events.CharacterDeleted += who => deleted.Add($"{who.Id}={who.Name}");
        host.CharacterDeleted("k7m2q9x4h1za", "Brenna  ");
        host.CharacterDeleted(null, "Nobody");
        Check("CharacterDeleted carries the id and the name (no id: empty)", string.Join(",", deleted), "k7m2q9x4h1za=Brenna,=Nobody");
        Check("... the main menu passes the deleted character's id",
              PortSource("src/Mordor.App", "TitleWindow.axaml.cs").Contains("Mordor.Modding.ModHost.Active.CharacterDeleted(ch.Id, ch.Name.TrimEnd());"), true);

        Console.WriteLine("no mod can write into characters/ or world/ through the API:");
        string[] inWorld = { folder.CharactersDir, folder.WorldDir };
        bool Under(string? p, string dir) => p != null && Path.GetFullPath(p).StartsWith(Path.GetFullPath(dir), StringComparison.OrdinalIgnoreCase);
        Check("none of the folders the API hands a mod is in characters/ or world/",
              new[] { ctx.DataDirectory, ctx.LocalDirectory, folder.LegacyFilesDir }.Any(p => inWorld.Any(d => Under(p, d))), false);
        // a parameter typed by Avalonia (absent here, as in every headless run) cannot be a character
        bool TakesCharacter(MethodInfo m)
        {
            try { return m.GetParameters().Any(p => typeof(Character).IsAssignableFrom(p.ParameterType) || typeof(Party).IsAssignableFrom(p.ParameterType)); }
            catch (FileNotFoundException) { return false; }
        }
        MethodInfo[] MethodsOf(Type t)
        {
            try { return t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly); }
            catch (FileNotFoundException) { return Array.Empty<MethodInfo>(); }
        }
        Type[] apiTypes;
        try { apiTypes = typeof(ModHost).Assembly.GetTypes(); }
        catch (ReflectionTypeLoadException ex) { apiTypes = ex.Types.Where(t => t != null).ToArray()!; }
        var writers = apiTypes.Where(t => t.IsPublic)
            .SelectMany(t => MethodsOf(t)
                .Where(m => !m.IsSpecialName && Regex.IsMatch(m.Name, "^(Save|Write|Delete|Persist)") && TakesCharacter(m))
                .Select(m => t.Name + "." + m.Name))
            .ToList();
        Check("the API has no call that saves, writes or deletes a character or a party", string.Join(",", writers), "");
        Check("IModContext hands out no saving at all: its members are named, and none saves",
              string.Join(",", typeof(IModContext).GetProperties().Select(p => p.Name).Order(StringComparer.Ordinal)),
              "DataDirectory,Directory,Events,Game,Harmony,LegacyDataDirectory,LocalDirectory,Log,Manifest,Settings,UI,Actions,Decisions".Split(',').Order(StringComparer.Ordinal).Aggregate((a, b) => a + "," + b));
        var calls = new Regex(@"\.Save\(|\.SaveAll\(|\.TrySaveAll\(|\bCharacterFile\(|\bCharacterNamed\(|\bCharactersDir\b|\bWorldFiles\.Write|\bRosterFile\b|\bPartiesFile\b");
        var offenders = Directory.GetFiles(PortTree.At("src/Mods"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) && calls.IsMatch(File.ReadAllText(f)))
            .Select(Path.GetFileName).ToList();
        Check("no bundled mod saves a character or the world's files itself (Character.Save, Party.SaveAll, a character's path, a world file's write)",
              string.Join(",", offenders), "");
    }

    /// <summary>
    /// A converted world for the migration checks: S with config/settings.ini switching on the three
    /// bundled mods that keep files, and 0.1-files/ holding the real 0.1 files from the fixtures -
    /// cartographer.json and dpsmeter.json from saves-0.1.8.zip, kaizen.json from saves-0.1.7.zip (0.1.8's
    /// kaizen.json holds a character, the collision case of 7.4). Its characters are given, not read.
    /// </summary>
    private static SaveFolder ConvertedWorld(string scratch, string name)
    {
        var folder = new SaveFolder(Path.Combine(scratch, name));
        Directory.CreateDirectory(folder.ConfigDir);
        Directory.CreateDirectory(folder.LegacyFilesDir);
        using (var z18 = ZipFile.OpenRead(PortTree.At("tests", "fixtures", "saves-0.1.8.zip")))
            foreach (string f in new[] { "cartographer.json", "dpsmeter.json" })
                z18.GetEntry(f)!.ExtractToFile(Path.Combine(folder.LegacyFilesDir, f));
        using (var z17 = ZipFile.OpenRead(PortTree.At("tests", "fixtures", "saves-0.1.7.zip")))
            z17.GetEntry("kaizen.json")!.ExtractToFile(Path.Combine(folder.LegacyFilesDir, "kaizen.json"));
        var store = new ModSettingsStore(folder.SettingsFile);
        foreach (string id in new[] { "Cartographer", "DpsMeter", "Kaizen" }) store.SetEnabled(id, true);
        return folder;
    }

    /// <summary>A host on <paramref name="folder"/>'s settings.ini whose world holds <paramref name="world"/>, its mods loaded.</summary>
    private static ModHost WorldHost(SaveFolder folder, string bundled, List<string> log, params CharacterRef[] world)
    {
        var h = new ModHost(new ModSettingsStore(folder.SettingsFile), log.Add) { SavedCharacterSource = () => world };
        h.Discover(new[] { bundled });
        h.LoadEnabled();
        return h;
    }

    /// <summary>Every file under a folder with its SHA-256, to tell that nothing in it changed.</summary>
    private static string TreeHash(string dir) => string.Join("\n", Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)
        .Select(f => Path.GetRelativePath(dir, f) + " " + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(f)))));

    private static dynamic ModOf(ModHost host, string id) => host.Loaded.Single(l => l.Id == id).Instance!;

    private static string Tallied(dynamic t, string id)
    {
        var r = t.For(id);
        return $"{r.Physical}/{r.Magical}/{r.Kills}/{r.XpDamage}/{r.XpChests}";
    }

    private static string Listed(dynamic l, string id) =>
        string.Join(" / ", ((System.Collections.IEnumerable)l.For(id)).Cast<dynamic>().Select(r => $"{r.Kind}:{r.Name}>{r.Target}"));

    private static int CountOf(dynamic e) => ((System.Collections.IEnumerable)e).Cast<object>().Count();

    private static void SavesMigrationChecks(string scratch, string bundled)
    {
        Console.WriteLine("the bundled mods bring their 0.1 files over from 0.1-files, re-keyed by id (docs/design/SAVES-0.2.md 9.2):");
        string aldric = "a1b2c3d4e5f6", brenna = "k7m2q9x4h1za", cyrus = "m3n4p5q6r7s8";
        var folder = ConvertedWorld(scratch, "converted");
        string legacyBefore = TreeHash(folder.LegacyFilesDir);
        var log = new List<string>();
        var world = new[] { new CharacterRef(aldric, "Aldric"), new CharacterRef(brenna, "Brenna"), new CharacterRef(cyrus, "Cyrus") };
        var h = WorldHost(folder, bundled, log, world);
        Check("the three loaded, none faulted", string.Join(",", h.Loaded.Where(l => !l.Faulted).Select(l => l.Id).Order(StringComparer.Ordinal)), "Cartographer,DpsMeter,Kaizen");
        string Mine(string id, string file) => Path.Combine(folder.ModDataDirectory(id), file);

        // the Cartographer: no names in its notes - copied as it is
        Check("Cartographer: 0.1's cartographer.json copied into mods/Cartographer byte for byte",
              File.Exists(Mine("Cartographer", "cartographer.json"))
              && File.ReadAllBytes(Mine("Cartographer", "cartographer.json")).SequenceEqual(File.ReadAllBytes(Path.Combine(folder.LegacyFilesDir, "cartographer.json"))), true);
        dynamic notes = ModOf(h, "Cartographer").Notes;
        Check("... and read: its two colours and its waypoint", $"{(int)notes.ColourCount} {(int)notes.WaypointCount}", "2 1");

        // the DPS Meter: every name to the one character so called
        dynamic tally = ModOf(h, "DpsMeter").Tally;
        Check("DPS Meter: 0.1's tallies by each character's id (Aldric, Brenna, Cyrus as the fixture has them)",
              $"{Tallied(tally, aldric)} {Tallied(tally, brenna)} {Tallied(tally, cyrus)}", "15200/0/87/41000/200 980400/0/1204/9700000/0 300/8800/40/21000/1000");
        string dpsText = File.ReadAllText(Mine("DpsMeter", "dpsmeter.json"));
        Check("... written at once as version 2, keyed by id, no name in it, nothing unmatched",
              $"{dpsText.Contains("\"Version\": 2")} {dpsText.Contains($"\"{brenna}\"")} {dpsText.Contains("Brenna")} {dpsText.Contains("Unmatched")} {CountOf(tally.Characters)}",
              "True True False False 3");
        Check("... the name alone finds nothing", (long)tally.For("Brenna").Total, 0L);

        // Kaizen: the owner and each target to the one character so called
        dynamic lists = ModOf(h, "Kaizen").Lists;
        Check("Kaizen: Cyrus's 0.1 list by Cyrus's id, its target Aldric by Aldric's id, the party-wide row with none",
              Listed(lists, cyrus), $"Spell:Fixture Ward>{aldric} / Item:Test Tonic>");
        string kzText = File.ReadAllText(Mine("Kaizen", "kaizen.json"));
        Check("... written at once as version 2, by id, no name in it",
              $"{kzText.Contains("\"Version\": 2")} {kzText.Contains($"\"{cyrus}\"")} {kzText.Contains("Cyrus") || kzText.Contains("Aldric")} {kzText.Contains("Unmatched")}", "True True False False");
        Check("each says so in mods.log, once",
              string.Join(",", new[] { "cartographer.json", "dpsmeter.json", "kaizen.json" }.Select(f => log.Count(l => l.Contains(f + " brought over from 0.1")))), "1,1,1");

        Check("0.1-files untouched: every file in it as it was", TreeHash(folder.LegacyFilesDir) == legacyBefore, true);
        string probe = Path.Combine(folder.LegacyFilesDir, "written.json");
        string refused;
        try { SafeFile.WriteAllText(probe, "{}"); refused = "written"; }
        catch (Exception ex) { refused = ex.GetType().Name; }
        Check("... read-only by contract, and the game's safe write refuses any write there once a mod has been handed it (SafeFile.RefuseWritesUnder)",
              $"{refused != "written"} {File.Exists(probe)}", "True False");

        Console.WriteLine("the migration runs once: with a mod's own file there, 0.1's is not read again:");
        tally.Reset();
        var rowType = ((object)lists).GetType().Assembly.GetType("Mordor.Mod.Kaizen.BuffRow")!;
        ((object)lists).GetType().GetMethod("Set")!.Invoke(lists, new object[] { cyrus, Array.CreateInstance(rowType, 0) });
        var anySquare = ((System.Collections.IEnumerable)notes.ColoursOn(1)).Cast<dynamic>().First().Item1;
        notes.SetColour(anySquare, null);
        ((IDisposable)tally).Dispose();
        log.Clear();
        var again = WorldHost(folder, bundled, log, world);
        Check("the next start: the reset tallies, the emptied list and the notes as changed - nothing brought over again",
              $"{CountOf(ModOf(again, "DpsMeter").Tally.Characters)} {Listed(ModOf(again, "Kaizen").Lists, cyrus) == ""} {(int)ModOf(again, "Cartographer").Notes.ColourCount} {log.Count(l => l.Contains("brought over from 0.1"))}",
              "0 True 1 0");
        Check("... and 0.1-files still as it was", TreeHash(folder.LegacyFilesDir) == legacyBefore, true);

        Console.WriteLine("a name that matches no character, or several, is kept under Unmatched:");
        var folder2 = ConvertedWorld(scratch, "converted-unmatched");
        log.Clear();
        // no Cyrus in this world, and two characters called Brenna (a hand copy, which 7.6 holds back)
        var h2 = WorldHost(folder2, bundled, log, new CharacterRef(aldric, "Aldric"), new CharacterRef(brenna, "Brenna"), new CharacterRef("b2c3d4e5f6g7", "BRENNA "));
        dynamic t2 = ModOf(h2, "DpsMeter").Tally;
        var unmatched = ((System.Collections.IEnumerable)t2.Unmatched).Cast<dynamic>().Select(p => (string)p.Key).Order(StringComparer.Ordinal);
        Check("DPS Meter: Aldric by id; Brenna (two of them) and Cyrus (none) kept by name under Unmatched",
              $"{Tallied(t2, aldric)} | {string.Join(",", unmatched)} | {CountOf(t2.Characters)}", "15200/0/87/41000/200 | Brenna,Cyrus | 1");
        string dps2 = File.ReadAllText(Path.Combine(folder2.ModDataDirectory("DpsMeter"), "dpsmeter.json"));
        Check("... the file keeps them under \"Unmatched\", and a fresh read finds them there",
              $"{dps2.Contains("\"Unmatched\"")} {dps2.Contains("\"Cyrus\"")} {CountOf(ModOf(WorldHost(folder2, bundled, new List<string>()), "DpsMeter").Tally.Unmatched)}", "True True 2");
        Check("... and said in mods.log", log.Any(l => l.Contains("dpsmeter.json brought over from 0.1") && l.Contains("2 kept unmatched (Brenna, Cyrus)")), true);
        dynamic l2 = ModOf(h2, "Kaizen").Lists;
        var kUnmatched = ((System.Collections.IEnumerable)l2.Unmatched).Cast<dynamic>()
            .Select(p => (string)p.Key + ":" + string.Join("/", ((System.Collections.IEnumerable)p.Value).Cast<dynamic>().Select(r => (string)r.Target)));
        Check("Kaizen: Cyrus's list (no Cyrus) under Unmatched, its target Aldric still re-keyed to Aldric's id; no list by id",
              $"{string.Join(",", kUnmatched)} {CountOf(l2.Characters)}", $"Cyrus:{aldric}/ 0");
        Check("... kept in the file", File.ReadAllText(Path.Combine(folder2.ModDataDirectory("Kaizen"), "kaizen.json")).Contains("\"Unmatched\""), true);

        Console.WriteLine("a world never converted (no 0.1-files): nothing to bring over, nothing written:");
        var folder3 = new SaveFolder(Path.Combine(scratch, "fresh02"));
        Directory.CreateDirectory(folder3.ConfigDir);
        var st3 = new ModSettingsStore(folder3.SettingsFile);
        foreach (string id in new[] { "Cartographer", "DpsMeter", "Kaizen" }) st3.SetEnabled(id, true);
        var h3 = WorldHost(folder3, bundled, log, new CharacterRef(aldric, "Aldric"));
        Check("no mod folder made, no file written",
              Directory.Exists(folder3.ModsDir) ? string.Join(",", Directory.GetFiles(folder3.ModsDir, "*", SearchOption.AllDirectories).Select(Path.GetFileName)) : "none", "none");
        Check("... and the mods running", h3.Loaded.Count(l => !l.Faulted), 3);
        // a version 1 file in a mod's own folder (one written before 1.2.0) is re-keyed the same way
        Directory.CreateDirectory(folder3.ModDataDirectory("DpsMeter"));
        File.WriteAllText(Path.Combine(folder3.ModDataDirectory("DpsMeter"), "dpsmeter.json"), "{ \"Version\": 1, \"Characters\": { \"aldric \": { \"Physical\": 7, \"Kills\": 1 } } }");
        var h4 = WorldHost(folder3, bundled, log, new CharacterRef(aldric, "Aldric"));
        Check("a version 1 file in mods/DpsMeter: re-keyed by id (case and spaces aside) and written as version 2",
              $"{Tallied(ModOf(h4, "DpsMeter").Tally, aldric)} {File.ReadAllText(Path.Combine(folder3.ModDataDirectory("DpsMeter"), "dpsmeter.json")).Contains("\"Version\": 2")}", "7/0/1/0/0 True");
    }
}
