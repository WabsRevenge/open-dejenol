
namespace Mordor.Core.Storage.Tool;

// The places where the Save Tool's later pieces plug in (docs/SAVE_TOOL.md, "Plug points";
// docs/design/SAVES-0.2.md 10, 13). Each is an interface and a registry that a later step fills:
// the tool and the CLI ask the registry, and say plainly when this build has nothing there yet.
//
//   - conversions (steps 7, 10b, 11): IWorldConverter, registered in WorldConverters
//   - event backups: none of its own - every write of the tool takes step 8's Storage.WorldBackups.TakeEvent
//   - the editor's later pages (steps 12, 13): the GUI's ToolPages (OpenDejenol.SaveTool)

/// <summary>A form of saves the converter reads or writes: the names the CLI's <c>--to</c> takes.</summary>
public static class SaveForms
{
    /// <summary>The 0.2 world (docs/design/SAVES-0.2.md 3).</summary>
    public const string V02 = "0.2";
    /// <summary>A 0.1 saves folder, its <c>0.1-files/</c>, or a zip of one.</summary>
    public const string V01 = "0.1";
    /// <summary>The original game's <c>DATA</c> folder (MDATA4 and the rest).</summary>
    public const string Original = "original";

    public static readonly IReadOnlyList<string> All = new[] { V02, V01, Original };
}

/// <summary>What a conversion is asked to do (docs/design/SAVES-0.2.md 10.3).</summary>
public sealed class ConvertRequest
{
    /// <summary>The form the source is in (<see cref="SaveForms"/>).</summary>
    public required string From { get; init; }
    /// <summary>The form to write (<see cref="SaveForms"/>).</summary>
    public required string To { get; init; }
    /// <summary>The source: a folder or a zip. Only ever read.</summary>
    public required string Source { get; init; }
    /// <summary>
    /// The output: a folder that is not there or is empty, or a new zip; never over an existing one.
    /// Null for the conversion in place of a 0.1 saves folder (7.3), which only 0.1 to 0.2 does.
    /// </summary>
    public string? Destination { get; init; }
    /// <summary>The player's Mordor folder: MDATA1 for a 0.1 character's race and guilds, MDATA3/5 for the original's indexes.</summary>
    public string? GameDir { get; init; }
    /// <summary>
    /// New names for the converted copy, by character id or, for a 0.1 source (whose ids are drawn
    /// during the conversion), by its 0.1 file name (<c>Bob.json</c>). Checked against the target's
    /// rules and the names already in the copy.
    /// </summary>
    public IReadOnlyDictionary<string, string> Renames { get; init; } = new Dictionary<string, string>();
    /// <summary>The version written as <c>by</c> and <c>WrittenBy</c>.</summary>
    public string By { get; init; } = "";
}

/// <summary>How a conversion ended, as the CLI's exit codes say it (10.3).</summary>
public enum ConvertStatus
{
    /// <summary>Written and read back equal to the model: exit 0.</summary>
    Done = 0,
    /// <summary>The source would not read: exit 2.</summary>
    SourceUnreadable = 2,
    /// <summary>Characters the target cannot hold under their names, none given a new one: exit 3.</summary>
    RenamesNeeded = 3,
    /// <summary>The output did not read back as the model: exit 4. Nothing of it is kept.</summary>
    OutputDidNotVerify = 4,
    /// <summary>This build has no converter for the pair (<see cref="WorldConverters"/>): exit 5.</summary>
    NotAvailable = 5,
}

/// <summary>A character the target cannot hold under its name.</summary>
public sealed record NeededRename(string Key, string Name, string Why);

/// <summary>What a conversion came to.</summary>
public sealed class ConvertOutcome
{
    public ConvertStatus Status { get; init; }
    /// <summary>The characters that need a new name (<see cref="ConvertStatus.RenamesNeeded"/>).</summary>
    public IReadOnlyList<NeededRename> Renames { get; init; } = Array.Empty<NeededRename>();
    /// <summary>The report's lines: what was converted, dropped, renamed, left in place.</summary>
    public IReadOnlyList<string> Report { get; init; } = Array.Empty<string>();
    /// <summary>Why it did not finish, when it did not.</summary>
    public string? Error { get; init; }
}

/// <summary>
/// One direction of the converter (docs/design/SAVES-0.2.md 10.3): reads <see cref="ConvertRequest.Source"/>
/// into a <see cref="SaveWorld"/>, writes it out in <see cref="ConvertRequest.To"/>'s form, reads the
/// output back and compares it with the model before it says done. Never writes the source.
/// </summary>
public interface IWorldConverter
{
    string From { get; }
    string To { get; }
    ConvertOutcome Convert(ConvertRequest request);
}

/// <summary>
/// The converters this build has, by direction. The tool and <c>odj-save convert</c> look here and
/// answer <see cref="ConvertStatus.NotAvailable"/> for a direction with none.
/// <list type="bullet">
/// <item>TODO(step 7): register the 0.1 to 0.2 converter (<c>Mordor.Core.Storage.Converter</c>; a null
/// <see cref="ConvertRequest.Destination"/> is the conversion in place of 7.3).</item>
/// <item>TODO(step 10b): the original's DATA to 0.2 (<c>OriginalSaves</c>, names as Windows-1252).</item>
/// <item>TODO(step 11): 0.2 to 0.1 (<c>V01Writer</c>) and 0.2 to the original (<c>OriginalWriter</c>),
/// each reading the 0.2 world with step 7's <c>V02Reader</c>.</item>
/// </list>
/// </summary>
public static class WorldConverters
{
    private static readonly object Gate = new();
    private static readonly Dictionary<(string, string), IWorldConverter> ByPair = new();

    /// <summary>A converter added (or put in place of the one there) for its direction.</summary>
    public static void Register(IWorldConverter converter)
    {
        lock (Gate) ByPair[(converter.From, converter.To)] = converter;
    }

    /// <summary>For the tests: a direction's converter taken away again.</summary>
    public static void Unregister(string from, string to)
    {
        lock (Gate) ByPair.Remove((from, to));
    }

    /// <summary>The converter for this direction, or null when this build has none.</summary>
    public static IWorldConverter? Find(string from, string to)
    {
        lock (Gate) return ByPair.TryGetValue((from, to), out var c) ? c : null;
    }

    /// <summary>The step of the design that brings a direction this build lacks: for the message.</summary>
    public static string StepFor(string from, string to) => (from, to) switch
    {
        (SaveForms.V01, SaveForms.V02) => "step 7, the 0.1 to 0.2 converter",
        (SaveForms.Original, SaveForms.V02) => "step 10b, the original's saves to 0.2",
        (SaveForms.V02, SaveForms.V01) => "step 11, 0.2 back to 0.1",
        (SaveForms.V02, SaveForms.Original) => "step 11, 0.2 back to the original",
        _ => "no step: this direction is not one of the converter's",
    };
}

/// <summary>The event backup a write of the tool took first: its zip, or why none could be made.</summary>
public sealed record BackupTaken(string? Path, string? Error)
{
    public bool Ok => Error == null;
}

/// <summary>
/// The event backups the tool takes before it writes (docs/design/SAVES-0.2.md 8, 10.2): step 8's own
/// <see cref="WorldBackups.TakeEvent"/>, <c>backups/before-&lt;what&gt;-&lt;stamp&gt;.zip</c>, checked whole
/// against its manifest before it is in place and kept with the game's (the last 10 of each kind).
/// </summary>
public static class ToolBackups
{
    /// <summary>
    /// The world in <paramref name="savesDir"/> kept before <paramref name="what"/> ("edit",
    /// "gamedata-edit"), stamped <paramref name="now"/> (local time). An error, and then nothing may be
    /// written, when it could not be made; a world with nothing in it to keep needs none (no path).
    /// </summary>
    public static BackupTaken Take(string savesDir, string what, DateTime now)
    {
        try { return new BackupTaken(WorldBackups.TakeEvent(savesDir, what, now)?.Path, null); }
        catch (Exception e) { return new BackupTaken(null, $"{e.GetType().Name}: {e.Message}"); }
    }
}
