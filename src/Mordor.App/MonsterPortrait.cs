using System;
using System.Collections.Generic;
using System.IO;
using Avalonia.Media.Imaging;
using Mordor.Core;
using Mordor.Core.Extraction;

namespace Mordor.App;

/// <summary>
/// A creature's picture is its indexed PNG in the selected monster graphics pack. PicId is one-based,
/// matching the original MONS sheet's 10-by-9 order (FRMLIBRA.BAS:104-105, MONSMOD.BAS:4322-4323).
/// The pack's sprites may have different dimensions. One creature is not in that sheet. For Asmodeus,
/// the Library draws the 100x100 "ASMO" resource instead (FRMLIBRA.BAS:108, 114); in a fight he uses
/// the selected pack like anyone else.
/// </summary>
public static class MonsterPortrait
{
    public const int Cell = 60;          // mc0090, FRMLIBRA.BAS:14

    private static Bitmap? _asmodeus;
    private static readonly Dictionary<string, Bitmap> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<(int Level, int Area, int PicId), int> FirstVariantByRoom = new();
    private static string? _packName, _packDirectory;

    public static event Action? PackChanged;

    internal static void SelectPack(string name, string directory, bool forceReload = false)
    {
        if (!forceReload && string.Equals(_packDirectory, directory, StringComparison.OrdinalIgnoreCase)) return;
        _packName = name;
        _packDirectory = directory;
        Cache.Clear();
        FirstVariantByRoom.Clear();
        MonsterGraphics.ClearCustomIcons();
        foreach (var callback in PackChanged?.GetInvocationList() ?? Array.Empty<Delegate>())
        {
            try { ((Action)callback)(); }
            catch (Exception ex) { CrashLog.Note("monster graphics: refreshing a view failed - " + ex.Message); }
        }
    }

    private static Bitmap Load(string name, ref Bitmap? slot) => slot ??= Art.Bitmap(name);

    /// <summary>The selected pack's name, or null until one has been chosen.</summary>
    public static string? PackName => _packName;

    /// <summary>The selected pack's directory, or null until one has been chosen.</summary>
    internal static string? PackDirectory => _packDirectory;

    /// <summary>Asmodeus as the Library draws him: 100x100, out of "ASMO".</summary>
    public static Bitmap Asmodeus100 => Load("asmodeus.png", ref _asmodeus);

    /// <summary>The creature's cell from the sheet, or null if its PicId is off the grid.</summary>
    public static Bitmap? Of(Monster m) => Of(m, groupOrdinal: 0, roomLevel: -1, roomArea: -1);

    /// <summary>Loads the specified same-PicId encounter group's variant for a dungeon room.</summary>
    internal static Bitmap? Of(Monster m, int groupOrdinal, int roomLevel, int roomArea)
    {
        int index = m.PicId - 1;
        if ((uint)index >= MonsterArtPack.ImageCount) return null;
        try
        {
            string directory = _packDirectory ?? MonsterGraphics.DirectoryFor(MonsterArtPack.DefaultPackName)
                ?? throw new DirectoryNotFoundException("the default monster graphics pack is missing");
            var variants = MonsterArtPack.FilesFor(index, directory);
            if (variants.Count == 0 && !string.Equals(directory, MonsterGraphics.DirectoryFor(MonsterArtPack.DefaultPackName), StringComparison.OrdinalIgnoreCase))
            {
                string defaultDirectory = MonsterGraphics.DirectoryFor(MonsterArtPack.DefaultPackName)
                    ?? throw new DirectoryNotFoundException("the default monster graphics pack is missing");
                variants = MonsterArtPack.FilesFor(index, defaultDirectory);
            }
            if (variants.Count == 0) throw new FileNotFoundException($"No sprite exists for PicId {m.PicId} in {directory}");
            var roomKey = (Level: roomLevel, Area: roomArea, PicId: index);
            if (!FirstVariantByRoom.TryGetValue(roomKey, out int firstVariant))
                FirstVariantByRoom[roomKey] = firstVariant = Random.Shared.Next(variants.Count);
            string chosen = MonsterArtPack.VariantForGroup(variants, groupOrdinal, firstVariant);
            if (Cache.TryGetValue(chosen, out var cached)) return cached;
            var picture = new Bitmap(chosen);
            Cache[chosen] = picture;
            return picture;
        }
        catch (Exception ex)
        {
            CrashLog.Note($"monster graphics: loading PicId {m.PicId} failed - {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// What the Library's picMonster shows: Asmodeus's own picture for him, the sheet cell for
    /// everyone else. The size comes back with it, because the two are not the same size.
    /// </summary>
    public static (Bitmap? picture, int width, int height) ForLibrary(Monster m)
    {
        if (Mordor.Core.Asmodeus.Is(m)) return (Asmodeus100, 100, 100);
        var picture = Of(m);
        return (picture, picture?.PixelSize.Width ?? Cell, picture?.PixelSize.Height ?? Cell);
    }
}
