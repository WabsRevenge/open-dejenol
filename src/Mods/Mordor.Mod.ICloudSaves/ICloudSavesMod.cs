using Mordor.Modding;

namespace Mordor.Mod.ICloudSaves;

/// <summary>
/// iCloud Saves: copies of the saved world kept in the player's iCloud Drive, so a game can be carried
/// on on another Mac (docs/MOBILE_AND_CLOUD.md, Phase M3; docs/MODDING.md, "The iCloud Saves mod").
/// The game's own saving is untouched: this only copies the saves folder up at the game's save points
/// and, when asked at the start, back down (<see cref="CloudSaves"/>, <see cref="CloudSync"/>).
///
/// macOS only. Anywhere else it loads, logs that it has nothing to do, and hooks nothing - so it
/// changes nothing on Windows even when ticked on. Off by default, as every mod is.
///
/// No Harmony (whose patches do not apply on arm64 macOS): it needs only the mod API, two parts of
/// which were added for it in API version 17 - <see cref="ModEvents.Saved"/> (the saves are on disk at
/// a save point) and <see cref="ModActions.MainMenuOpened"/> (the main menu at start, nothing loaded).
///
/// The window is reached only through <see cref="Draw"/>, so loading the mod needs no Avalonia: the
/// game has it, the headless checks do not.
/// </summary>
public sealed class ICloudSavesMod : IMod, IModLifecycle
{
    /// <summary>The window's title, and its toolbar button's.</summary>
    public const string WindowTitle = CloudSaves.Title;

    /// <summary>
    /// The setting (this Mac's settings.ini, never synced) holding why iCloud Drive could not be used
    /// when the player was last told at start, so the box is not put up again at every start.
    /// </summary>
    public const string ToldKey = "ToldNoDrive";

    /// <summary>The mod's behaviour, once loaded on a Mac; null elsewhere.</summary>
    public CloudSaves? Saves { get; private set; }

    public void Load(IModContext ctx)
    {
        if (!OperatingSystem.IsMacOS())
        {
            ctx.Log.Info("macOS only: nothing to do on this system, so nothing is hooked");
            return;
        }
        var settings = ctx.Settings;
        void Report(string what, Exception? ex) { try { ctx.Log.Error(what, ex); } catch { } }
        string world = SavesFolderOf(ctx.DataDirectory);
        // this Mac's record from 0.1, kept in 0.1-files by the conversion, copied over once (1.1.0)
        try
        {
            if (new CloudSync(world, "", Environment.MachineName, stateDir: ctx.LocalDirectory).AdoptLegacyState(ctx.LegacyDataDirectory))
                ctx.Log.Info($"{CloudSync.StateFileName} brought over from 0.1 ({ctx.LegacyDataDirectory}, left as it was)");
        }
        catch (Exception ex) { Report("bringing this Mac's record over from 0.1", ex); }
        var saves = new CloudSaves(world, ICloudDrive.Locate, Environment.MachineName,
                                   () => settings.Get("UploadAtSavePoints"), () => settings.Get("CheckAtStart"),
                                   line => { try { ctx.Log.Info(line); } catch { } }, Report,
                                   toldProblem: () => settings.GetText(ToldKey),
                                   setToldProblem: v => { if (v == "") settings.Remove(ToldKey); else settings.SetText(ToldKey, v); },
                                   stateDir: ctx.LocalDirectory);
        Saves = saves;
        ctx.Events.Saved += p => saves.SavePoint(p.Kind);
        ctx.Actions.MainMenuOpened = saves.MainMenu;
        ctx.UI.AddWindow(WindowTitle, () => Draw.View(saves, Report));
        ctx.Log.Info($"ready: iCloud Drive at {ICloudDrive.CloudDocs}, the world at {world}, this Mac's record in {ctx.LocalDirectory}");
    }

    /// <summary>
    /// The saves folder, the root of the 0.2 layout, from the mod's <see cref="IModContext.DataDirectory"/>:
    /// that is <c>&lt;saves&gt;/mods/ICloudSaves/</c> (docs/MODDING.md), so the folder two above it.
    /// </summary>
    public static string SavesFolderOf(string dataDirectory) =>
        Path.GetDirectoryName(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(dataDirectory)))!)!;

    /// <summary>Switched on again on the main menu: nothing to restart - the hooks were wired once in Load.</summary>
    public void OnEnable() { }

    /// <summary>Switched off: nothing is held open or waiting; every write is finished before its call returns.</summary>
    public void OnDisable() { }

    /// <summary>The way to <see cref="CloudSavesView"/>, typed as object and never inlined (see the class's remarks).</summary>
    private static class Draw
    {
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static object View(CloudSaves saves, Action<string, Exception?> report) => CloudSavesView.Build(saves, report);
    }
}
