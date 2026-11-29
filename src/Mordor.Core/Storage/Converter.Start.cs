namespace Mordor.Core.Storage;

public static partial class Converter
{
    // ------------------------------------------------------------------ 0.1 and 0.2 saves together (7.5)

    /// <summary>
    /// The box when a 0.2 world also has 0.1 progress files at its top (<see cref="SavesState.Mixed"/>:
    /// a game from before 0.1.7 played on it, or files copied in by hand). The game cannot tell which
    /// is the player's, so it plays neither and closes; nothing is read, moved or written.
    /// </summary>
    public static string MixedText(string dir, IReadOnlyList<string> stray) =>
        "Your saves folder has saves in both the 0.1 format and the 0.2 format, and OpenDejenol cannot tell which to play.\n\n"
        + $"0.1 files: {string.Join(", ", stray)}\nSaves folder: {dir}\n\n"
        + "Move the 0.1 files out of the saves folder (or delete them) to keep playing the 0.2 saves, then start OpenDejenol again. "
        + $"A single character's file goes in the saves folder's {SaveFolder.CharactersName} folder.\n\nNothing has been changed. OpenDejenol will close now.";
}
