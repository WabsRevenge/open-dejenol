namespace Mordor.Core.Storage.Binary;

/// <summary>
/// The remembered parties (the original's MDATA12; in 0.1 one <c>party-&lt;leader&gt;.json</c> each, by
/// name), <c>world/parties.bin</c> (docs/SAVE_FORMAT.md, "parties"): section 1, a count, then each
/// party in ascending leader id order: the leader's id (8 bytes), a count of the other members, at
/// most three, and their ids (8 bytes each) in the party's order - the order the autoload takes them
/// back in (Party.LoadFor). There when there is any party. Keyed by the leader's id, a deleted
/// leader's party goes with the leader (docs/design/SAVES-0.2.md 3.2).
/// </summary>
public static class PartiesCodec
{
    public const ushort KindVersion = 1;
    private const ushort PartiesSection = 1;
    private static readonly (ushort, ushort)[] Known = { (PartiesSection, 1) };

    /// <summary>The most members a remembered party holds besides its leader.</summary>
    public const int MaxMembers = Party.MaxSize - 1;

    /// <summary>Leader id to the other members' ids, in the party's order.</summary>
    public static byte[] Encode(IReadOnlyDictionary<string, List<string>> parties)
    {
        ArgumentNullException.ThrowIfNull(parties);
        var sorted = parties.OrderBy(p => p.Key, StringComparer.Ordinal).ToList();
        foreach (var (leader, members) in sorted)
        {
            if (!CharacterId.IsValid(leader)) throw new ArgumentException($"leader \"{leader}\" is not a character id", nameof(parties));
            if (members == null) throw new ArgumentException($"the party of {leader} has no member list", nameof(parties));
            if (members.Count > MaxMembers) throw new ArgumentException($"the party of {leader} has {members.Count} members besides the leader; a party holds {MaxMembers}", nameof(parties));
            var seen = new HashSet<string>(StringComparer.Ordinal) { leader };
            foreach (string m in members)
            {
                if (!CharacterId.IsValid(m)) throw new ArgumentException($"member \"{m}\" of the party of {leader} is not a character id", nameof(parties));
                if (!seen.Add(m)) throw new ArgumentException($"{m} is twice in the party of {leader}, or is its leader", nameof(parties));
            }
        }
        var w = new ContainerWriter(SaveKind.Parties, KindVersion);
        if (sorted.Count > 0)
            w.Section(PartiesSection, 1, b =>
            {
                b.Count(sorted.Count);
                foreach (var (leader, members) in sorted)
                {
                    b.Id(leader);
                    b.Count(members.Count);
                    foreach (string m in members) b.Id(m);
                }
            });
        return w.ToArray();
    }

    /// <summary>Leader id to the other members' ids, in ordinal (bit) order of the leaders; empty when the file has none.</summary>
    public static SortedDictionary<string, List<string>> Decode(byte[] file)
    {
        var c = Container.Open(file, SaveKind.Parties, KindVersion, Known);
        var parties = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
        c.Read(PartiesSection, (r, _) =>
        {
            int n = r.Count(9);
            string? last = null;
            for (int i = 0; i < n; i++)
            {
                string leader = r.Id();
                if (last != null && string.CompareOrdinal(leader, last) <= 0) throw r.Bad($"the party of {leader} after the party of {last}");
                last = leader;
                int m = r.Count(8);
                if (m > MaxMembers) throw r.Bad($"the party of {leader} has {m} members besides the leader");
                var seen = new HashSet<string>(StringComparer.Ordinal) { leader };
                var members = new List<string>(m);
                for (int k = 0; k < m; k++)
                {
                    string id = r.Id();
                    if (!seen.Add(id)) throw r.Bad($"{id} twice in the party of {leader}, or its leader");
                    members.Add(id);
                }
                parties[leader] = members;
            }
        });
        return parties;
    }
}
