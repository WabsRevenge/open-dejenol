using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mordor.Core;
using Mordor.Core.Extraction;
using Mordor.Modding;

namespace Mordor.App;

internal static class MonsterGraphics
{
    private const string SettingsModId = "Graphics";
    private const string SettingsKey = "MonsterPack";
    private const string LargeMonstersKey = "UseLargeMonsters";
    private static readonly Dictionary<string, Avalonia.Media.IImage> CustomIcons = new(StringComparer.OrdinalIgnoreCase);

    public static bool UseLargeMonsters => ModHost.Active.Settings.ReadFlag(SettingsModId, LargeMonstersKey, false);

    public static void SetUseLargeMonsters(bool enabled) =>
        ModHost.Active.Settings.WriteFlag(SettingsModId, LargeMonstersKey, enabled);

    public static string CustomPackRoot => Path.Combine(UserFolders.Local, "graphics");

    public static IReadOnlyList<string> PackNames()
    {
        var names = new List<string>();
        if (Art.Dir != null && MonsterArtPack.IsComplete(Path.Combine(Art.Dir, MonsterArtPack.DefaultPackName)))
            names.Add(MonsterArtPack.DefaultPackName);
        if (!Directory.Exists(CustomPackRoot)) return names;
        names.AddRange(Directory.EnumerateDirectories(CustomPackRoot, "monsters_*")
            .Select(Path.GetFileName)
            .Where(name => name != null && IsPackName(name)
                && MonsterArtPack.IsComplete(Path.Combine(CustomPackRoot, name)))
            .Cast<string>()
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase));
        return names;
    }

    public static string SelectedName
    {
        get
        {
            string? configured = ModHost.Active.Settings.Read(SettingsModId, SettingsKey);
            return PackNames().FirstOrDefault(name => string.Equals(name, configured, StringComparison.OrdinalIgnoreCase))
                ?? MonsterArtPack.DefaultPackName;
        }
    }

    public static string? DirectoryFor(string name)
    {
        if (string.Equals(name, MonsterArtPack.DefaultPackName, StringComparison.OrdinalIgnoreCase))
        {
            string? dir = Art.Dir == null ? null : Path.Combine(Art.Dir, MonsterArtPack.DefaultPackName);
            return dir != null && MonsterArtPack.IsComplete(dir) ? dir : null;
        }
        if (!IsPackName(name)) return null;
        string custom = Path.Combine(CustomPackRoot, name);
        return MonsterArtPack.IsComplete(custom) ? custom : null;
    }

    public static void ApplySelection()
    {
        try
        {
            string selected = SelectedName;
            if (DirectoryFor(selected) is string directory) MonsterPortrait.SelectPack(selected, directory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashLog.Note("graphics selection: reading the installed packs failed - " + ex.Message);
            string? fallback = DirectoryFor(MonsterArtPack.DefaultPackName);
            if (fallback != null) MonsterPortrait.SelectPack(MonsterArtPack.DefaultPackName, fallback);
        }
    }

    public static void Select(string name)
    {
        string directory = DirectoryFor(name)
            ?? throw new InvalidDataException($"The monster graphics pack '{name}' is missing or incomplete.");
        ModHost.Active.Settings.Write(SettingsModId, SettingsKey, name);
        MonsterPortrait.SelectPack(name, directory);
    }

    public static string Import(string dllPath) => MonsterArtPack.ImportMg11(dllPath, CustomPackRoot);

    public static string ImportZip(string zipPath, string packName) => MonsterArtPack.ImportZip(zipPath, CustomPackRoot, packName);

    public static void SelectImported(string packName, string directory)
    {
        string name = "monsters_" + packName;
        ModHost.Active.Settings.Write(SettingsModId, SettingsKey, name);
        MonsterPortrait.SelectPack(name, directory, forceReload: true);
    }

    public static void SelectImported(string directory) => SelectImported("custom", directory);

    public static Avalonia.Media.IImage? CustomIcon(string name)
    {
        if (CustomIcons.TryGetValue(name, out var cached)) return cached;
        string? directory = MonsterPortrait.PackDirectory;
        if (directory == null || !Directory.Exists(directory)) return null;
        string encounterName = name switch { "Peace" => "encounter_peace", "Fight" => "encounter_fight", "box" => "encounter_box", "chest" => "encounter_chest", _ => name };
        string[] files = Directory.EnumerateFiles(directory).ToArray();
        string? path = files
            .OrderBy(file => string.Equals(Path.GetFileNameWithoutExtension(file), encounterName, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .FirstOrDefault(file => (string.Equals(Path.GetFileNameWithoutExtension(file), name, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(Path.GetFileNameWithoutExtension(file), encounterName, StringComparison.OrdinalIgnoreCase))
                && (string.Equals(Path.GetExtension(file), ".png", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(Path.GetExtension(file), ".jpg", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(Path.GetExtension(file), ".jpeg", StringComparison.OrdinalIgnoreCase)));
        if (path == null) return null;
        try
        {
            var bitmap = new Avalonia.Media.Imaging.Bitmap(path);
            CustomIcons[name] = bitmap;
            return bitmap;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            CrashLog.Note($"graphics pack: loading {Path.GetFileName(path)} failed - {ex.Message}");
            return null;
        }
    }

    public static Avalonia.Media.IImage? EncounterIcon(string name) => CustomIcon("encounter_" + name);

    /// <summary>Maze sheets in the selected graphics pack, with extracted art as the fallback.</summary>
    public static Avalonia.Media.Imaging.Bitmap MazeArt(string name)
    {
        string? directory = MonsterPortrait.PackDirectory;
        if (directory != null)
        {
            foreach (string ext in new[] { ".png", ".jpg", ".jpeg" })
            {
                string path = Path.Combine(directory, Path.GetFileNameWithoutExtension(name) + ext);
                if (File.Exists(path))
                {
                    try { return new Avalonia.Media.Imaging.Bitmap(path); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                    { CrashLog.Note($"graphics pack: loading {Path.GetFileName(path)} failed - {ex.Message}"); }
                }
            }
        }
        return Art.Bitmap(name);
    }

    internal static void ClearCustomIcons() => CustomIcons.Clear();

    private static bool IsPackName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || !name.StartsWith("monsters_", StringComparison.OrdinalIgnoreCase)) return false;
        string suffix = name["monsters_".Length..];
        return suffix.Length > 0 && suffix.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-')
            && string.Equals(Path.GetFileName(name), name, StringComparison.Ordinal);
    }
}
