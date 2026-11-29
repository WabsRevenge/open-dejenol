using System.Text.Json;

namespace Mordor.Core;

/// <summary>
/// Which version of the save layout a saves folder holds, so the same saves can move between a PC, a
/// Linux machine and a browser without an older game spoiling what a newer one wrote. A port
/// necessity: the original's MDATA files never changed shape.
///
/// The folder carries <c>saves-format.json</c> at its top: the layout's number (<see cref="Current"/>)
/// and the version that last wrote it, as compact JSON a player or a bug report can read without a
/// tool (docs/design/SAVES-0.2.md 3.3). A game whose own number is lower refuses the folder at the
/// menu, with nothing changed - an old game reading a new save would drop what it does not know of
/// the next time it saved, and the save is the player's. 0.1.7 and 0.1.8 read this same file, so
/// they refuse a 0.2 world ("Format":2) the same way.
///
/// Layout 2 is the 0.2 tree (<see cref="SaveFolder"/>). A folder holding 0.1's files and no Format 2
/// marker is never stamped or written by this game (<see cref="SaveFolder.Detect"/>): the title says
/// so and closes.
///
/// <see cref="Current"/> goes up whenever a saved type gains, loses or renames a field. The self-check
/// keeps a fingerprint of every saved type's fields and fails until it is raised (SelfCheckProbe,
/// SafeSaveChecks), so the number cannot be forgotten.
/// </summary>
public static class SaveFormat
{
    /// <summary>The save layout this game writes: 2, the 0.2 tree. Raise it with any change to a saved type's fields.</summary>
    public const int Current = 2;

    public const string FileName = SaveFolder.FormatName;

    public static string PathFor(string savesDir) => new SaveFolder(savesDir).FormatFile;

    private sealed class Marker
    {
        public int Format { get; set; }
        public string WrittenBy { get; set; } = "";
    }

    /// <summary>The folder's layout number and the version that wrote it; (0, "") with no marker or one that will not read.</summary>
    public static (int Format, string WrittenBy) Read(string savesDir)
    {
        try
        {
            string p = PathFor(savesDir);
            if (!File.Exists(p)) return (0, "");
            return Parse(File.ReadAllText(p));
        }
        catch { return (0, ""); }
    }

    /// <summary>The marker's text as <see cref="Read"/> reads it; throws on text that is no marker.</summary>
    public static (int Format, string WrittenBy) Parse(string json)
    {
        var m = JsonSerializer.Deserialize<Marker>(json);
        return m == null ? (0, "") : (m.Format, m.WrittenBy ?? "");
    }

    /// <summary>The folder was written by a newer game than this one, which must leave it alone.</summary>
    public static bool TooNew(string savesDir, out string writtenBy)
    {
        var (format, by) = Read(savesDir);
        writtenBy = by;
        return format > Current;
    }

    /// <summary>
    /// The folder marked as this layout, written by <paramref name="version"/>: <c>{"Format":2,"WrittenBy":"..."}</c> -
    /// not when a newer game wrote it, not when it holds 0.1's files under no Format 2 marker
    /// (<see cref="SaveFolder.Kind.V01"/>), and not when the marker already says so. Never throws.
    /// </summary>
    public static void Stamp(string savesDir, string version)
    {
        try
        {
            var (format, by) = Read(savesDir);
            if (format > Current || (format == Current && by == version)) return;
            if (!Directory.Exists(savesDir)) return;   // nothing saved yet: the first save makes the folder
            if (format < Current && new SaveFolder(savesDir).Detect() == SaveFolder.Kind.V01) return;
            // what else the marker says - where a converted world came from (ConvertedFrom, 3.3) - is kept
            System.Text.Json.Nodes.JsonObject? kept = null;
            try { kept = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(PathFor(savesDir))) as System.Text.Json.Nodes.JsonObject; }
            catch { }
            if (format != Current || kept == null) kept = new System.Text.Json.Nodes.JsonObject();
            kept["Format"] = Current;
            kept["WrittenBy"] = version;
            SafeFile.WriteAllText(PathFor(savesDir), kept.ToJsonString());
        }
        catch { }
    }
}
