namespace Mordor.Core.Storage.Binary;

/// <summary>
/// The Library (<see cref="Librarian.Store"/>, the original's MDATA13), <c>world/library.bin</c>
/// (docs/SAVE_FORMAT.md, "library"):
/// <list type="bullet">
/// <item>section 1, the strings: a count, then every distinct finder name, location and odd key,
/// ascending by ordinal (UTF-16 code unit) order, each once. There when there is any.</item>
/// <item>section 2, the records: a count, then each record as its key and its fields. The key is a
/// varint form - 0 <c>"mr:index"</c>, 1 <c>"i:itemId"</c>, 2 <c>"m:id"</c> (before 2026-10-18), each
/// followed by the number, zig-zag; 3 any other key, followed by its string's index - and the
/// records go in (form, number) order, form 3 by its string's. Then Id, Known, NSeen (zig-zag), Name
/// (string index), MonId, LastSeen (zig-zag), Location (string index), NDeaths (zig-zag). There when
/// there is any.</item>
/// </list>
/// A record that is null is no record (as <see cref="Librarian.Store.Load"/> drops it), and a null
/// Name or Location is written as "", what a new record holds. What the store knows only while the
/// game runs (ReadOnly, MovedAside, MonstersUnsettled) is not in the file: the loader decides it.
/// </summary>
public static class LibraryCodec
{
    public const ushort KindVersion = 1;
    private const ushort StringsSection = 1, RecordsSection = 2;
    private static readonly (ushort, ushort)[] Known = { (StringsSection, 1), (RecordsSection, 1) };

    private const int Other = 3;
    private static readonly string[] Prefixes = { Librarian.Store.MonsterPrefix, Librarian.Store.ItemPrefix, Librarian.Store.LegacyMonsterPrefix };

    private static (int Form, int Number) KeyOf(string key)
    {
        for (int f = 0; f < Prefixes.Length; f++)
            if (Keys.Prefixed(key, Prefixes[f], out int n)) return (f, n);
        return (Other, 0);
    }

    public static byte[] Encode(Librarian.Store store)
    {
        var records = store.Entries.Where(kv => kv.Value != null)
            .Select(kv => (Key: kv.Key, Parsed: KeyOf(kv.Key), Rec: kv.Value))
            .OrderBy(e => e.Parsed.Form).ThenBy(e => e.Parsed.Number).ThenBy(e => e.Key, StringComparer.Ordinal).ToList();
        var strings = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var e in records)
        {
            strings.Add(e.Rec.Name ?? "");
            strings.Add(e.Rec.Location ?? "");
            if (e.Parsed.Form == Other) strings.Add(e.Key);
        }
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (string s in strings) index[s] = index.Count;

        var w = new ContainerWriter(SaveKind.Library, KindVersion);
        if (strings.Count > 0)
            w.Section(StringsSection, 1, b => { b.Count(strings.Count); foreach (string s in strings) b.String(s); });
        if (records.Count > 0)
            w.Section(RecordsSection, 1, b =>
            {
                b.Count(records.Count);
                foreach (var (key, (form, number), rec) in records)
                {
                    b.Count(form);
                    if (form == Other) b.Count(index[key]); else b.VarInt(number);
                    b.VarInt(rec.Id);
                    b.VarInt(rec.Known);
                    b.VarInt(rec.NSeen);
                    b.Count(index[rec.Name ?? ""]);
                    b.VarInt(rec.MonId);
                    b.VarInt(rec.LastSeen);
                    b.Count(index[rec.Location ?? ""]);
                    b.VarInt(rec.NDeaths);
                }
            });
        return w.ToArray();
    }

    /// <summary>The file as a store: its records, and nothing else set.</summary>
    public static Librarian.Store Decode(byte[] file)
    {
        var c = Container.Open(file, SaveKind.Library, KindVersion, Known);
        var strings = new List<string>();
        c.Read(StringsSection, (r, _) =>
        {
            int n = r.Count();
            for (int i = 0; i < n; i++)
            {
                string s = r.String();
                if (i > 0 && string.CompareOrdinal(strings[^1], s) >= 0) throw r.Bad("the strings out of order, or one twice");
                strings.Add(s);
            }
        });
        var store = new Librarian.Store();
        c.Read(RecordsSection, (r, _) =>
        {
            string Str()
            {
                int i = r.Count(0);
                if (i >= strings.Count) throw r.Bad($"string {i} of {strings.Count}");
                return strings[i];
            }
            int n = r.Count(10);
            (int Form, long Number, int Str)? last = null;
            for (int k = 0; k < n; k++)
            {
                int form = r.Count(0);
                if (form > Other) throw r.Bad($"a key of form {form}");
                string key;
                (int, long, int) order;
                if (form == Other)
                {
                    int at = r.Count(0);
                    if (at >= strings.Count) throw r.Bad($"string {at} of {strings.Count}");
                    key = strings[at];
                    if (KeyOf(key).Form != Other) throw r.Bad($"the key {key} written as an odd one");
                    order = (form, 0, at);
                }
                else
                {
                    int number = r.Int32();
                    key = Prefixes[form] + number.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    order = (form, number, 0);
                }
                if (last is { } l && order.CompareTo(l) <= 0) throw r.Bad($"the record {key} out of order, or twice");
                last = order;
                store.Entries[key] = new LibraryRecord
                {
                    Id = r.Int16(), Known = r.Int16(), NSeen = r.VarInt(), Name = Str(),
                    MonId = r.Int16(), LastSeen = r.Int32(), Location = Str(), NDeaths = r.Int16(),
                };
            }
        });
        return store;
    }
}
