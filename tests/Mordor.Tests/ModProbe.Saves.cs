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
        Check("a .json a mod left in characters/ is taken for a damaged character, as any other there: no mod file is one by name",
              SaveRecovery.MayBeCharacter(Path.Combine(folder.CharactersDir, "dpsmeter.json")), true);
        Check("... and none of a mod's own folder is", SaveRecovery.MayBeCharacter(Path.Combine(folder.ModDataDirectory("DpsMeter"), "dpsmeter.json")), false);

        Console.WriteLine("ModGame.SavedCharacters and CharacterDeleted with the id:");
        Character Saved(string name, string id)
        {
            var c = new Character { Name = name, Id = id, Guilds = { new GuildMembership { Guild = "Nomad", Level = 1 } } };
            Check($"... {name} saved into the world for the check", new Party(c).TrySaveAll(s), true);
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
}
