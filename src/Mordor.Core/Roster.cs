using System.Text.Json;
using Mordor.Core.Storage;
using Mordor.Core.Storage.Binary;

namespace Mordor.Core;

/// <summary>
/// The order the characters are listed in. The original keeps every character as a record of
/// MDATA4.MDR and lists them by walking the records, skipping the blank ones
/// (<c>mdrmazGetChars</c>, MAZEMOD.BAS:203-224), so the Character List, the Load picker and the
/// Exchange picker all show creation order. A deleted character's record is only blanked
/// (<c>sub2D18</c>, FRMMENU.BAS:191-192), and the next new character goes into the first blank
/// record it finds, or on the end when there is none (<c>fn04ED</c>, MAINMOD.BAS:384-402).
///
/// The port keeps one file per character, which has no order of its own, so <c>world/roster.bin</c>
/// stands in for the record order: one slot per record, each a character's id or blank
/// (RosterCodec; docs/design/SAVES-0.2.md 3.2). This class still answers and takes names, as 0.1's
/// did; the ids are the names of the characters' logs (Storage.WorldIds).
/// Characters it does not know follow in the order the caller found them.
/// </summary>
public static class Roster
{
    /// <summary>A slot whose character has no file now: its id kept behind this mark, never a name, so the record stays as it was.</summary>
    private const char Unknown = '\u0001';

    /// <summary>
    /// The records as stored, a character's name each, "" for a blank one. Missing or unreadable is
    /// empty. A record whose character has no file stands as a mark no name matches, so it is neither
    /// listed nor taken by a new character, as 0.1 kept a missing character's name.
    /// </summary>
    public static List<string> Records(string savesDir) => Read(savesDir, out _);

    private static List<string> Read(string savesDir, out bool readOnly)
    {
        var slots = WorldFiles.Read(new SaveFolder(savesDir).RosterFile, RosterCodec.Decode, () => new List<string?>(), "the roster", out readOnly);
        if (slots.Count == 0) return new();
        var index = WorldIds.Index(savesDir);
        return slots.Select(id => id == null ? "" : WorldIds.Of(index, id)?.Name.TrimEnd() ?? Unknown + id).ToList();
    }

    /// <summary>roster.json's text, the 0.1 file, as 0.1 read it; throws on text that is no roster (Storage.V01Reader).</summary>
    public static List<string> Parse(string json) => JsonSerializer.Deserialize<List<string>>(json) ?? new();

    private static void Write(string savesDir, List<string> records)
    {
        try
        {
            var index = WorldIds.Index(savesDir);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var slots = new List<string?>();
            foreach (string r in records)
            {
                string? id = r.Trim() == "" ? null
                           : r.Length > 1 && r[0] == Unknown ? r[1..]
                           : WorldIds.IdOf(index, r) ?? WorldIds.ForName(r);
                // one character is one record (RosterCodec): a second record of it stays blank
                slots.Add(id != null && seen.Add(id) ? id : null);
            }
            WorldFiles.Write(new SaveFolder(savesDir).RosterFile, RosterCodec.Encode(slots));
        }
        catch { }
    }

    private static bool Same(string a, string b) =>
        string.Equals(a.TrimEnd(), b.TrimEnd(), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// <paramref name="found"/> put in record order: the ones the roster names first, in its
    /// order, and then the rest as they came.
    /// </summary>
    public static List<T> Order<T>(string savesDir, IEnumerable<T> found, Func<T, string> nameOf)
    {
        var records = Records(savesDir);
        var left = found.ToList();
        var ordered = new List<T>();
        foreach (string r in records)
        {
            if (r.Trim() == "") continue;
            int i = left.FindIndex(x => Same(nameOf(x), r));
            if (i < 0) continue;
            ordered.Add(left[i]);
            left.RemoveAt(i);
        }
        ordered.AddRange(left);
        return ordered;
    }

    /// <summary>
    /// A new character's record: the first blank one, or a new one on the end (fn04ED). The
    /// characters already on disk that the roster does not know are written in first, in the
    /// order given, so the order they were being shown in does not change under them. Nothing is
    /// written over a roster that could not be read.
    /// </summary>
    public static void Added(string savesDir, string name, IEnumerable<string> existing)
    {
        var records = Read(savesDir, out bool readOnly);
        if (readOnly) return;
        foreach (string e in existing)
            if (!Same(e, name) && e.Trim() != "" && !records.Any(r => Same(r, e))) records.Add(e.TrimEnd());
        if (records.Any(r => Same(r, name))) { Write(savesDir, records); return; }
        int hole = records.FindIndex(r => r.Trim() == "");
        if (hole >= 0) records[hole] = name.TrimEnd();
        else records.Add(name.TrimEnd());
        Write(savesDir, records);
    }

    /// <summary>
    /// Every saved character that may be played, with its log, in record order - the port's
    /// MorgueList. Characters the roster does not know follow in file-name order, which is how the
    /// menu listed them before. The folder is scanned (Storage.CharacterFiles.Scan): a corrupted log,
    /// and a character that waits for the Save Tool (a name to change, a review), are left out of
    /// every list and told to the player at the main menu; a file held by something else for the
    /// moment is left out of this list only.
    /// </summary>
    public static List<(string File, Character Ch)> Saved(string savesDir)
    {
        var found = new List<(string, Character)>();
        if (!Directory.Exists(savesDir)) return found;
        foreach (var e in CharacterFiles.Scan(savesDir))
        {
            if (e.Status != CharacterFileStatus.Ok) continue;
            try
            {
                var c = Character.Load(e.File);
                if (!string.IsNullOrWhiteSpace(c.Name)) found.Add((e.File, c));
            }
            catch (Exception ex) when (SafeFile.IsBusy(ex)) { SaveRecovery.Busy(e.File, ex); }
            catch (Exception ex)
            {
                // a log that replays but whose character the game cannot read (a race or guild not in MDATA1): said, and left out
                SaveRecovery.Log?.Invoke($"character file {e.File} could not be read for play: {ex.GetType().Name}: {ex.Message}");
            }
        }
        return Order(savesDir, found, p => p.Item2.Name);
    }

    /// <summary>A deleted character's record is blanked, not removed (sub2D18). Nothing is written over a roster that could not be read.</summary>
    public static void Removed(string savesDir, string name, IEnumerable<string> existing) =>
        Removed(savesDir, name, null, existing);

    /// <summary>
    /// <see cref="Removed(string, string, IEnumerable{string})"/> for the character itself, whose file may
    /// already be gone: its record found by its id as well as its name.
    /// </summary>
    public static void Removed(string savesDir, Character ch, IEnumerable<string> existing) =>
        Removed(savesDir, ch.Name, ch.Id, existing);

    private static void Removed(string savesDir, string name, string? id, IEnumerable<string> existing)
    {
        var records = Read(savesDir, out bool readOnly);
        if (readOnly) return;
        foreach (string e in existing)
            if (e.Trim() != "" && !Same(e, name) && !records.Any(r => Same(r, e))) records.Add(e.TrimEnd());
        for (int i = 0; i < records.Count; i++)
            if (Same(records[i], name) || (id != null && records[i] == Unknown + id)) records[i] = "";
        Write(savesDir, records);
        WorldIds.Forget(name);
    }
}
