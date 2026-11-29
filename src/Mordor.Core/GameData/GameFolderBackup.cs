using System.Globalization;

namespace Mordor.Core.GameData;

/// <summary>
/// The game folder's data files kept before the Save Tool writes over them (docs/SAVE_TOOL.md, "Game
/// data"): copied as they are into a folder of their own, <c>backups/game-data/&lt;stamp&gt;/</c> in the
/// saves folder. It is a folder, not a zip, so the Backups page and a restore, which take only the
/// zips in <c>backups/</c>, never offer it as a world. To put a file back, copy it into the game folder.
/// </summary>
public static class GameFolderBackup
{
    /// <summary>The folder under <c>backups/</c> the kept files go in, one folder a save.</summary>
    public const string FolderName = "game-data";

    /// <summary>
    /// <paramref name="files"/> (the game folder's files about to be written) copied into a new folder,
    /// stamped with <paramref name="now"/>; its path. Throws when one cannot be copied, and then the
    /// files are not written.
    /// </summary>
    public static string Keep(string savesDir, IEnumerable<string> files, DateTime now)
    {
        string root = Path.Combine(new SaveFolder(savesDir).BackupsDir, FolderName);
        string stamp = now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        string dir = Path.Combine(root, stamp);
        for (int n = 2; Directory.Exists(dir); n++) dir = Path.Combine(root, $"{stamp}-{n}");
        Directory.CreateDirectory(dir);
        foreach (string f in files) SafeFile.Copy(f, Path.Combine(dir, Path.GetFileName(f)));
        return dir;
    }
}
