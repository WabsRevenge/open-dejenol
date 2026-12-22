using System.IO.Compression;

namespace Mordor.Core.Extraction;

/// <summary>Indexed monster sprites extracted from MG11.DLL's 10-by-9 MONS sheet.</summary>
public static class MonsterArtPack
{
    public const int Columns = 10;
    public const int Rows = 9;
    public const int ImageCount = Columns * Rows;
    public const string DefaultPackName = "monsters_default";
    public const string CustomPackName = "monsters_custom";

    public static string FileName(int zeroBasedIndex)
    {
        if ((uint)zeroBasedIndex >= ImageCount) throw new ArgumentOutOfRangeException(nameof(zeroBasedIndex));
        return $"{zeroBasedIndex + 1:00}.png";
    }

    public static bool IsComplete(string directory) =>
        Directory.Exists(directory);

    /// <summary>The base sprite and alphabetic variants for a monster, in stable filename order.</summary>
    public static IReadOnlyList<string> FilesFor(int zeroBasedIndex, string directory)
    {
        string baseName = FileName(zeroBasedIndex)[..^4];
        if (!Directory.Exists(directory)) return Array.Empty<string>();
        string[] files = Directory.EnumerateFiles(directory)
            .Where(IsSupportedImage)
            .Where(path =>
            {
                string stem = Path.GetFileNameWithoutExtension(path);
                if (!stem.StartsWith(baseName, StringComparison.OrdinalIgnoreCase)) return false;
                return stem.Length == baseName.Length || stem[baseName.Length..].All(char.IsAsciiLetter);
            })
            .OrderBy(path => Path.GetFileNameWithoutExtension(path), StringComparer.OrdinalIgnoreCase)
            .ThenBy(path => Path.GetExtension(path), StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return files.Any(path => string.Equals(Path.GetFileNameWithoutExtension(path), baseName, StringComparison.OrdinalIgnoreCase))
            ? files
            : Array.Empty<string>();
    }

    /// <summary>Selects a group variant, wrapping only after every variant has been used.</summary>
    public static string VariantForGroup(IReadOnlyList<string> variants, int groupOrdinal, int firstVariantIndex)
    {
        ArgumentNullException.ThrowIfNull(variants);
        if (variants.Count == 0) throw new ArgumentException("at least one monster image variant is required", nameof(variants));
        if (groupOrdinal < 0) throw new ArgumentOutOfRangeException(nameof(groupOrdinal));
        if ((uint)firstVariantIndex >= (uint)variants.Count) throw new ArgumentOutOfRangeException(nameof(firstVariantIndex));
        return variants[(firstVariantIndex + groupOrdinal) % variants.Count];
    }

    /// <summary>Writes the indexed sprites from a sheet evenly divided into the original 10-by-9 grid.</summary>
    public static void WriteFromSheet(RgbaImage sheet, string directory)
    {
        if (sheet.Width % Columns != 0 || sheet.Height % Rows != 0)
            throw new InvalidDataException($"monster sheet is {sheet.Width}x{sheet.Height}, which cannot be divided into {Columns} columns and {Rows} rows");
        int width = sheet.Width / Columns, height = sheet.Height / Rows;
        Directory.CreateDirectory(directory);
        for (int i = 0; i < ImageCount; i++)
        {
            var sprite = sheet.Crop(i % Columns * width, i / Columns * height, width, height);
            File.WriteAllBytes(Path.Combine(directory, FileName(i)), Png.Encode(sprite));
        }
    }

    /// <summary>Imports the MONS resource from an MG11.DLL as a replaceable custom monster pack.</summary>
    public static string ImportMg11(string dllPath, string packRoot)
    {
        var module = NeModule.Read(dllPath);
        var resource = module.Find("MORDOR", "MONS")
            ?? throw new InvalidDataException("MG11.DLL does not contain the MORDOR/MONS monster sheet");
        var sheet = Dib.DecodeBmpFile(module.Data(resource));
        if (sheet.Width % Columns != 0 || sheet.Height % Rows != 0)
            throw new InvalidDataException($"the MONS resource is {sheet.Width}x{sheet.Height}; its size must divide evenly into {Columns} columns and {Rows} rows");

        Directory.CreateDirectory(packRoot);
        string destination = Path.Combine(packRoot, CustomPackName);
        string staging = destination + ".part-" + Guid.NewGuid().ToString("N")[..8];
        string backup = destination + ".backup-" + Guid.NewGuid().ToString("N")[..8];
        Directory.CreateDirectory(staging);
        try
        {
            WriteFromSheet(sheet, staging);
            bool hadPrevious = Directory.Exists(destination);
            if (hadPrevious) Directory.Move(destination, backup);
            try { Directory.Move(staging, destination); }
            catch
            {
                if (hadPrevious && Directory.Exists(backup)) Directory.Move(backup, destination);
                throw;
            }
            if (hadPrevious) TryDelete(backup);
            return destination;
        }
        catch
        {
            TryDelete(staging);
            throw;
        }
    }

    /// <summary>Imports indexed PNG or JPG images and optional named icons from a ZIP into a named custom pack.</summary>
    public static string ImportZip(string zipPath, string packRoot, string packName)
    {
        ValidatePackName(packName);
        const int MaxEntries = 20_000;
        const long MaxFileBytes = 64L * 1024 * 1024;
        const long MaxPackBytes = 512L * 1024 * 1024;
        string destination = Path.Combine(packRoot, "monsters_" + packName);
        string staging = destination + ".part-" + Guid.NewGuid().ToString("N")[..8];
        string backup = destination + ".backup-" + Guid.NewGuid().ToString("N")[..8];
        Directory.CreateDirectory(packRoot);
        Directory.CreateDirectory(staging);
        try
        {
            using var archiveFile = File.OpenRead(zipPath);
            using var archive = new ZipArchive(archiveFile, ZipArchiveMode.Read);
            if (archive.Entries.Count > MaxEntries)
                throw new InvalidDataException($"the ZIP contains more than {MaxEntries} entries");

            var matched = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in archive.Entries)
            {
                string leafName = entry.FullName.Replace('\\', '/').Split('/').Last();
                string? packFileName = CanonicalPackImageName(leafName);
                if (packFileName == null) continue;
                if (!matched.TryAdd(packFileName, entry))
                    throw new InvalidDataException($"the ZIP contains duplicate graphics file '{packFileName}'");
                if (entry.Length > MaxFileBytes)
                    throw new InvalidDataException($"'{packFileName}' exceeds the {MaxFileBytes / 1024 / 1024} MB file limit");
            }

            long totalBytes = 0;
            foreach (var (name, entry) in matched)
            {
                totalBytes = checked(totalBytes + entry.Length);
                if (totalBytes > MaxPackBytes)
                    throw new InvalidDataException($"the ZIP's graphics exceed the {MaxPackBytes / 1024 / 1024} MB pack limit");
                string outputPath = Path.Combine(staging, name);
                using var input = entry.Open();
                using var output = new FileStream(outputPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                byte[] buffer = new byte[81920];
                long copied = 0;
                int read;
                while ((read = input.Read(buffer, 0, buffer.Length)) != 0)
                {
                    copied = checked(copied + read);
                    if (copied > MaxFileBytes || copied > entry.Length)
                        throw new InvalidDataException($"'{name}' expands beyond its declared size");
                    output.Write(buffer, 0, read);
                }
                if (copied != entry.Length)
                    throw new InvalidDataException($"'{name}' did not match its declared size");
            }

            bool hadPrevious = Directory.Exists(destination);
            if (hadPrevious) Directory.Move(destination, backup);
            try { Directory.Move(staging, destination); }
            catch
            {
                if (hadPrevious && Directory.Exists(backup)) Directory.Move(backup, destination);
                throw;
            }
            if (hadPrevious) TryDelete(backup);
            return destination;
        }
        catch
        {
            TryDelete(staging);
            throw;
        }
    }

    private static void ValidatePackName(string packName)
    {
        if (string.IsNullOrWhiteSpace(packName) || packName.Length > 40
            || string.Equals(packName, "default", StringComparison.OrdinalIgnoreCase)
            || !packName.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-'))
            throw new InvalidDataException("the pack name must be 1-40 letters, numbers, underscores, or hyphens, and cannot be 'default'");
    }

    private static string? CanonicalPackImageName(string name)
    {
        string extension = Path.GetExtension(name);
        if (!IsSupportedImage(name)) return null;
        string stem = Path.GetFileNameWithoutExtension(name);
        if (new[] { "maze_overlays", "maze_corridor", "maze_backdrop" }.Any(candidate =>
            string.Equals(candidate, stem, StringComparison.OrdinalIgnoreCase)))
            return stem.ToLowerInvariant() + extension.ToLowerInvariant();
        string? icon = new[] { "Peace", "Fight", "box", "chest", "encounter_fight", "encounter_peace", "encounter_box", "encounter_chest", "encounter_chest2", "encounter_boss" }
            .FirstOrDefault(candidate => string.Equals(candidate, stem, StringComparison.OrdinalIgnoreCase));
        if (icon != null) return icon + extension.ToLowerInvariant();
        if (stem.Length < 2 || !char.IsAsciiDigit(stem[0]) || !char.IsAsciiDigit(stem[1])) return null;
        if (!int.TryParse(stem[..2], out int index) || index < 1 || index > ImageCount) return null;
        string variant = stem[2..];
        if (variant.Length != 0 && !variant.All(char.IsAsciiLetter)) return null;
        return $"{index:00}{variant}{extension.ToLowerInvariant()}";
    }

    private static bool IsSupportedImage(string path) =>
        string.Equals(Path.GetExtension(path), ".png", StringComparison.OrdinalIgnoreCase)
        || string.Equals(Path.GetExtension(path), ".jpg", StringComparison.OrdinalIgnoreCase)
        || string.Equals(Path.GetExtension(path), ".jpeg", StringComparison.OrdinalIgnoreCase);

    private static void TryDelete(string directory)
    {
        try { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
