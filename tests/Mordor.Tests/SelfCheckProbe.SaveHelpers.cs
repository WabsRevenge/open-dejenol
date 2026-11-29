using System.Text.Json;
using Mordor.Core;
using Mordor.Core.Storage;

public static partial class SelfCheckProbe
{
    private static readonly JsonSerializerOptions SaveText = new() { WriteIndented = true };

    /// <summary>A character as JSON text, written whole: what a 0.1 file held, and what a character's log holds as its state (docs/CHARACTER_LOG.md).</summary>
    private static void SaveJson(Character c, string path) => File.WriteAllText(path, JsonSerializer.Serialize(c, SaveText));

    /// <summary>A character read from JSON text with the game's checks and the things derived (Character.FromSaveText), as a log's state is read.</summary>
    private static Character LoadJson(string path) => Character.FromSaveText(File.ReadAllText(path), path);

    /// <summary>
    /// A character through the game's own save and load: written as a new log into a scratch saves
    /// folder (cause "created"), every open log let go as at a new start, and read back for play.
    /// </summary>
    private static Character LogRoundTrip(Character c)
    {
        string saves = Path.Combine(Path.GetTempPath(), "mordor-roundtrip-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            c.Save(saves, SaveCause.Created);   // a log of its own there, whatever log it came from
            CharacterFiles.ForgetAll();
            return Character.Load(new SaveFolder(saves).CharacterFile(c.Id!));
        }
        finally
        {
            CharacterFiles.ForgetAll();
            try { Directory.Delete(saves, true); } catch { }
        }
    }
}
