using System.Text;
using Mordor.Core.Storage.Binary;
using Mordor.Core.Storage.Log;

namespace Mordor.Core.Storage;

public static partial class Converter
{
    /// <summary>
    /// What was written to <paramref name="dir"/> read back with <see cref="V02Reader"/> - every log
    /// replayed, every hash checked, every character read as the game reads one - and compared with the
    /// prepared model, part by part and field by field (docs/design/SAVES-0.2.md 7.3 step 5): null when
    /// they are the same, else the parts that differ. Only reads.
    /// </summary>
    public static string? Verify(SaveWorld model, string dir)
    {
        SaveWorld back;
        try { back = V02Reader.ReadFolder(dir); }
        catch (Exception e) { return $"the written folder would not read ({e.GetType().Name}: {e.Message})"; }
        var differs = new List<string>();
        void Same(string part, string a, string b)
        {
            if (!string.Equals(a, b, StringComparison.Ordinal)) differs.Add(part);
        }

        Same("the marker", $"{SaveFormat.Current}", $"{back.Format}");
        foreach (var n in back.NotesOf(SaveNoteKind.Damaged)) differs.Add($"{n.Subject} ({n.Text})");

        // ---- the characters, by id: the log's state as the game reads it, against the model's
        var wrote = Converted(model).ToDictionary(c => c.Id!, StringComparer.Ordinal);
        var read = back.Characters.Where(c => c.Status == CharacterStatus.Ok && c.Id != null).ToDictionary(c => c.Id!, StringComparer.Ordinal);
        foreach (var c in back.Characters.Where(c => c.Status != CharacterStatus.Ok)) differs.Add($"{c.FileName} did not read back ({c.Reason})");
        foreach (var (id, c) in wrote)
        {
            if (!read.TryGetValue(id, out var r)) { differs.Add($"the character {id} ({c.FileName}) is not there"); continue; }
            Same($"the character {id} ({c.FileName})", CharacterText(c.Character!), CharacterText(r.Character!));
        }
        foreach (string id in read.Keys.Where(k => !wrote.ContainsKey(k))) differs.Add($"the character {id} was not written by the conversion");
        // the characters kept as their 0.1 files: each byte for byte
        foreach (var c in model.Characters.Where(c => c.KeptAs != null))
        {
            string kept = Path.Combine(new SaveFolder(dir).CharactersDir, c.KeptAs!);
            if (!File.Exists(kept) || !File.ReadAllBytes(kept).AsSpan().SequenceEqual(model.Entries[c.FileName]))
                differs.Add($"{c.FileName} is not kept as it was in {SaveFolder.CharactersName}/{c.KeptAs}");
        }

        // ---- the world
        Same("the roster", string.Join(",", (model.RosterIds ?? new()).Select(s => s ?? "-")), string.Join(",", (back.RosterIds ?? new()).Select(s => s ?? "-")));
        Same("the remembered parties", PartiesDump(model.PartiesById), PartiesDump(back.PartiesById));
        Same("the automap", MapDump(model.Automap), MapDump(back.Automap));
        Same("the dungeon", DungeonDump(model.Dungeon), DungeonDump(back.Dungeon));
        Same("the Library", LibraryDump(model.Library), LibraryDump(back.Library));
        Same("the Hall of Records", HallDump(model.Records), HallDump(back.Records));
        Same("the store", model.Store == null ? "(none)" : CountsDump(model.Store.Shelf), back.Store == null ? "(none)" : CountsDump(back.Store.Shelf));
        Same("the pens", model.Confinement == null ? "(none)" : $"{model.Confinement.KeyedBy}|{CountsDump(model.Confinement.Pens)}",
                         back.Confinement == null ? "(none)" : $"{back.Confinement.KeyedBy}|{CountsDump(back.Confinement.Pens)}");
        Same("the guildmasters", MastersDump(model.Guildmasters), MastersDump(back.Guildmasters));
        Same("the guild log", model.GuildLog == null ? "(none)" : string.Join("\n", model.GuildLog.Select(e => $"{e.Guild},{e.Day},{e.Text}")),
                              back.GuildLog == null ? "(none)" : string.Join("\n", back.GuildLog.Select(e => $"{e.Guild},{e.Day},{e.Text}")));
        Same("the settings", Hash(model.Entries.GetValueOrDefault(SaveFolder.V01.SettingsName)), Hash(back.Entries.GetValueOrDefault(V02Reader.SettingsEntry)));
        Same("the mods' folders (empty)", "", string.Join(",", back.ModFiles.Keys));
        return differs.Count == 0 ? null : string.Join("; ", differs);
    }

    /// <summary>A character as its log holds it, canonical (RFC 8785, nulls left out): two are the same character exactly when these are equal.</summary>
    public static string CharacterText(Character c) => CanonicalJson.Text(JNode.From(LogNode(c)).WithoutNullMembers());

    private static string Hash(byte[]? bytes) => bytes == null ? "(none)" : System.Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));

    // the dumps the comparison is made by: every field the files keep, in key order, so two dumps are
    // equal exactly when the states are as the files hold them (as selfcheck's codec round trips)

    private static string PartiesDump(SortedDictionary<string, List<string>>? p) =>
        p == null ? "(none)" : string.Join(";", p.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => $"{kv.Key}={string.Join(",", kv.Value)}"));

    /// <summary>The automap: the levels explored (cells as sets), Seen and Noticed under the game's own keys ("level:index"), Noticed's bits as sets.</summary>
    public static string MapDump(SharedMap? m)
    {
        if (m == null) return "(none)";
        var sb = new StringBuilder();
        foreach (var (l, cells) in m.Explored.OrderBy(kv => kv.Key)) sb.Append($"E{l}=[{string.Join(",", (cells ?? new()).Distinct().OrderBy(i => i))}];");
        foreach (var (k, v) in m.Seen.Where(kv => Keys.Pair(kv.Key, out _, out _)).OrderBy(kv => kv.Key, StringComparer.Ordinal)) sb.Append($"S{k}={v};");
        foreach (var (k, v) in m.Noticed.Where(kv => Keys.Pair(kv.Key, out _, out _)).OrderBy(kv => kv.Key, StringComparer.Ordinal))
            sb.Append($"N{k}=[{string.Join(",", (v ?? new()).Distinct().OrderBy(i => i))}];");
        return sb.ToString();
    }

    private static string FoeDump(FoeSlot f) =>
        $"{f.Ref},{f.KnownAs},{f.GroupCount},{f.Att},{f.Def},{f.Hits},{f.MaxHits},{f.Alignment},{f.IdLevel},{f.Engaged},{f.JoinOffer},{BitConverter.DoubleToInt64Bits(f.Stamp):X16}";

    private static readonly string ZeroFoe = FoeDump(new FoeSlot());

    /// <summary>A room, its Foes() records up to the last that is not all zero (the rest read as zero), the stamps by their bits.</summary>
    private static string RoomDump(RoomRecord r)
    {
        var foes = r.Foes ?? Array.Empty<FoeSlot>();
        int n = foes.Length;
        while (n > 0 && FoeDump(foes[n - 1]) == ZeroFoe) n--;
        return $"{r.TreasureClass},{r.Lead},{BinWriter.CurrencyRaw(r.Gold)},{r.ChestTrap},{r.ChestLock}|" + string.Join("|", foes.Take(n).Select(FoeDump));
    }

    /// <summary>The dungeon: the deepest level, the tallies, and every room under the game's own key form.</summary>
    public static string DungeonDump(DungeonState? d) =>
        d == null ? "(none)" :
        $"D{d.DeepestReached}#" + string.Join(";", d.Tally.OrderBy(kv => kv.Key).Select(kv => $"T{kv.Key}={kv.Value}"))
        + "#" + string.Join(";", d.Rooms.Where(kv => kv.Value != null && Keys.Pair(kv.Key, out _, out _))
                                       .OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Key + "=" + RoomDump(kv.Value)));

    private static string LibraryDump(Librarian.Store? s) =>
        s == null ? "(none)" :
        string.Join(";", s.Entries.Where(kv => kv.Value != null).OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv =>
        {
            var e = kv.Value;
            return $"{kv.Key}={e.Id},{e.Known},{e.NSeen},{e.Name ?? ""},{e.MonId},{e.LastSeen},{e.Location ?? ""},{e.NDeaths}";
        }));

    private static string HallDump(HallRecords? h) =>
        h == null ? "(none)" :
        string.Join(";", h.Records.Where(kv => kv.Value != null).OrderBy(kv => kv.Key).Select(kv => $"{kv.Key}={kv.Value.Value.Raw},{kv.Value.Holder ?? ""},{kv.Value.Day}"));

    private static string CountsDump(Dictionary<string, int> d) =>
        string.Join(";", d.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => $"{kv.Key}={kv.Value}"));

    private static string MastersDump(Guildmasters? g) =>
        g == null ? "(none)" :
        string.Join(";", g.Held.Where(kv => kv.Value != null).OrderBy(kv => kv.Key).Select(kv => $"{kv.Key}={kv.Value.Name},{kv.Value.Level},{kv.Value.Id ?? "-"}"));
}
