using System.IO.Compression;
using System.Text.Json;

namespace Mordor.Core.Storage.Tool;

/// <summary>What a saves folder or a zip holds, as the Save Tool tells it (docs/design/SAVES-0.2.md 7.1).</summary>
public enum WorldKind
{
    /// <summary>Nothing there, or nothing the game wrote.</summary>
    Empty,
    /// <summary>A 0.2 world: <c>saves-format.json</c> with <c>Format</c> 2.</summary>
    V02,
    /// <summary>A 0.1 saves folder (or zip): 0.1's files at the top, no Format 2 marker.</summary>
    V01,
    /// <summary>A marker whose <c>Format</c> is above this version's.</summary>
    TooNew,
    /// <summary>The original game's saves: its <c>DATA</c> folder, MDATA4.MDR at the top and no marker. Read only, to convert.</summary>
    Original,
}

/// <summary>
/// The world's files read into memory, from a folder or a zip, for the tool's listing and checks:
/// <c>saves-format.json</c>, <c>characters/</c>, <c>world/</c>, <c>mods/</c>
/// and <c>config/settings.ini</c>, by path (forward slashes), and the names at the top level. The
/// backups, logs, recovery and exports are not read (they can be large and are not the world). Only
/// ever reads.
/// </summary>
public sealed class WorldSnapshot
{
    /// <summary>The folder or zip as given.</summary>
    public string Source { get; }
    public bool FromZip { get; }
    /// <summary>The files read, by path inside the source (forward slashes), in ordinal order.</summary>
    public SortedDictionary<string, byte[]> Files { get; } = new(StringComparer.Ordinal);
    /// <summary>A zip's copies of the game data (<c>gamedata/&lt;name&gt;/&lt;file&gt;</c>), kept apart from <see cref="Files"/> and only shown; empty for a folder, whose copies are read where they are.</summary>
    public SortedDictionary<string, byte[]> GameData { get; } = new(StringComparer.Ordinal);
    /// <summary>Every entry at the top level (files and folders), by name, ordinal order.</summary>
    public SortedSet<string> Top { get; } = new(StringComparer.Ordinal);
    /// <summary>Entries that could not be read, and why.</summary>
    public List<string> NotRead { get; } = new();

    private WorldSnapshot(string source, bool zip) { Source = source; FromZip = zip; }

    /// <summary>The parts of a world read in full.</summary>
    private static bool Wanted(string rel)
    {
        int slash = rel.IndexOf('/');
        if (slash < 0) return rel == SaveFolder.FormatName;
        string top = rel[..slash];
        if (top is SaveFolder.CharactersName or SaveFolder.WorldName or SaveFolder.ModsName) return true;
        if (top == SaveFolder.ConfigName) return rel == SaveFolder.ConfigName + "/" + SaveFolder.SettingsName;
        return false;
    }

    /// <summary>A folder or a zip read. Throws <see cref="FileNotFoundException"/> when there is neither.</summary>
    public static WorldSnapshot Load(string source)
    {
        if (Directory.Exists(source)) return ReadFolder(source);
        if (File.Exists(source)) return ReadZip(source);
        throw new FileNotFoundException($"There is no saves folder or zip at {source}.", source);
    }

    private static WorldSnapshot ReadFolder(string dir)
    {
        var s = new WorldSnapshot(dir, false);
        foreach (string e in Directory.EnumerateFileSystemEntries(dir)) s.Top.Add(Path.GetFileName(e));
        foreach (string top in s.Top)
        {
            string full = Path.Combine(dir, top);
            IEnumerable<string> files;
            if (File.Exists(full)) files = new[] { full };
            else if (top is SaveFolder.CharactersName or SaveFolder.WorldName or SaveFolder.ModsName or SaveFolder.ConfigName)
                files = Directory.EnumerateFiles(full, "*", SearchOption.AllDirectories);
            else continue;
            foreach (string f in files)
            {
                string rel = Path.GetRelativePath(dir, f).Replace('\\', '/');
                if (!Wanted(rel)) continue;
                try { s.Files[rel] = SafeFile.ReadAllBytes(f); }
                catch (Exception ex) { s.NotRead.Add($"{rel}: {ex.GetType().Name}: {ex.Message}"); }
            }
        }
        return s;
    }

    private static WorldSnapshot ReadZip(string path)
    {
        var s = new WorldSnapshot(path, true);
        var entries = new List<(string Path, ZipArchiveEntry Entry)>();
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Read);
        foreach (var e in zip.Entries)
        {
            string p = e.FullName.Replace('\\', '/');
            if (p.StartsWith('/') || p.Split('/').Any(x => x == "..")) { s.NotRead.Add($"{p}: not a path inside the zip"); continue; }
            entries.Add((p, e));
        }
        // a zip of the folder itself: its one folder is the world
        var tops = entries.Select(x => x.Path.Split('/')[0]).Distinct(StringComparer.Ordinal).ToList();
        string root = tops.Count == 1 && entries.All(x => x.Path.Contains('/')) ? tops[0] + "/" : "";
        foreach (var (p0, e) in entries)
        {
            string p = p0[root.Length..];
            if (p.Length == 0) continue;
            s.Top.Add(p.Split('/')[0]);
            bool copy = p.StartsWith(SaveFolder.GameDataName + "/", StringComparison.Ordinal) && p.Count(c => c == '/') == 2 && !p.EndsWith('/');
            if (!copy && (p.EndsWith('/') || !Wanted(p))) continue;
            using var st = e.Open();
            var m = new MemoryStream();
            st.CopyTo(m);
            (copy ? s.GameData : s.Files)[p] = m.ToArray();
        }
        return s;
    }

    /// <summary>The marker's Format and WrittenBy, and its GameData copy; (0, "", null) when there is none or it does not read.</summary>
    public (int Format, string WrittenBy, string? GameData) Marker()
    {
        if (!Files.TryGetValue(SaveFolder.FormatName, out var bytes)) return (0, "", null);
        try
        {
            using var doc = JsonDocument.Parse(bytes);
            var r = doc.RootElement;
            int format = r.TryGetProperty("Format", out var f) && f.TryGetInt32(out int n) ? n : 0;
            string by = r.TryGetProperty("WrittenBy", out var w) && w.ValueKind == JsonValueKind.String ? w.GetString() ?? "" : "";
            string? data = r.TryGetProperty("GameData", out var g) && g.ValueKind == JsonValueKind.String ? g.GetString() : null;
            return (format, by, data);
        }
        catch (JsonException) { return (0, "", null); }
    }

    /// <summary>The original's roster, MDATA4.MDR: a folder with it at the top is the original's DATA.</summary>
    public const string OriginalRoster = "MDATA4.MDR";

    /// <summary>What the source is (<see cref="WorldKind"/>).</summary>
    public WorldKind Kind
    {
        get
        {
            var (format, _, _) = Marker();
            if (format > SaveFormat.Current) return WorldKind.TooNew;
            if (format >= SaveFormat.Current) return WorldKind.V02;
            // the original's DATA holds an MDATA9.MDR too, as 0.1 does; never an MDATA4.MDR, which 0.1 does not write
            if (Top.Contains(OriginalRoster, StringComparer.OrdinalIgnoreCase)) return WorldKind.Original;
            if (Top.Any(IsV01Entry)) return WorldKind.V01;
            if (Top.Contains(SaveFolder.CharactersName) || Top.Contains(SaveFolder.WorldName)) return WorldKind.V02;
            return WorldKind.Empty;
        }
    }

    /// <summary>A top-level name 0.1 wrote (docs/design/SAVES-0.2.md 7.1, case 4): its world files, a party, MDATA9, or any other <c>*.json</c>.</summary>
    public static bool IsV01Entry(string name) =>
        !string.Equals(name, SaveFolder.FormatName, StringComparison.OrdinalIgnoreCase)
        && (name.EndsWith(SaveFolder.V01.CharacterExtension, StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, SaveFolder.V01.GuildLogName, StringComparison.OrdinalIgnoreCase));

    /// <summary>The theme the world's settings choose ([Appearance] Theme: Light, Dark or System), Dark with none, as the game does.</summary>
    public string Theme()
    {
        if (!Files.TryGetValue(SaveFolder.ConfigName + "/" + SaveFolder.SettingsName, out var bytes)) return "Dark";
        var ini = Ini.Parse(System.Text.Encoding.UTF8.GetString(bytes).Split('\n').Select(l => l.TrimEnd('\r')));
        string t = ini.Text("Appearance", "Theme");
        return t is "Light" or "System" ? t : "Dark";
    }

    /// <summary>The files under one folder (<c>characters</c>, <c>world</c>), by path.</summary>
    public IEnumerable<KeyValuePair<string, byte[]>> Under(string folder) =>
        Files.Where(kv => kv.Key.StartsWith(folder + "/", StringComparison.Ordinal));
}
