namespace Mordor.Core.Storage;

public sealed partial class SaveWorld
{
    /// <summary>
    /// The record order by id, as <c>world/roster.bin</c> holds it (docs/design/SAVES-0.2.md 3.2): each
    /// slot a character id, or null for a blank one. Null until <see cref="AssignIds"/>.
    /// </summary>
    public List<string?>? RosterIds { get; set; }

    /// <summary>
    /// The remembered parties by id, as <c>world/parties.bin</c> holds them: leader id to the other
    /// members' ids, in the party's order. Null until <see cref="AssignIds"/>.
    /// </summary>
    public SortedDictionary<string, List<string>>? PartiesById { get; set; }

    /// <summary>
    /// The conversion's third step (docs/design/SAVES-0.2.md 7.3): every character that read gets an
    /// id (<see cref="SavedCharacter.Id"/> and <see cref="Character.Id"/>), and every reference to a
    /// character by name is turned into one by id. A name refers to the character whose
    /// <see cref="Character.Name"/> is the same, ordinally, as 0.1 matched them on its own system;
    /// no such character, or several, drops the reference with an <see cref="SaveNoteKind.UnresolvedName"/>
    /// note.
    ///
    /// - The roster (<see cref="RosterIds"/>): each record by the name it holds, right-trimmed as
    ///   Roster writes it; a blank record, or one that names nobody, stays a blank slot, so the
    ///   original's record numbers hold; a character the roster has no record of is given a slot at
    ///   the end, in file-name order (<see cref="SaveNoteKind.NotInRoster"/>).
    /// - The remembered parties (<see cref="PartiesById"/>): by the leader's name; the members without
    ///   the leader, as the autoload passes over the leader (Party.LoadFor), at most three.
    /// - A carried body: <see cref="Character.CarryingCharacterId"/> from
    ///   <see cref="Character.CarryingCharacter"/>, which is left as it is.
    /// - The guildmasters (<see cref="Guildmasters"/>, in place): a record that is its guild's seeded
    ///   master (<see cref="Guildmasters.IsSeeded"/>) stays one, with no id, whatever character has the
    ///   name - a character named Crashland is not the Nomads' master; any other is given the id of the
    ///   character of that name, or kept as a name only (a deleted master: shown, nobody's).
    ///
    /// Ids are drawn from <paramref name="source"/> (<see cref="CharacterIdSource.Default"/> when
    /// null). A character that already holds a well-formed id no other file has keeps it, so a second
    /// call changes no id (and its reference notes replace the first call's); one holding anything else
    /// is given a new one (<see cref="SaveNoteKind.IdReplaced"/>).
    /// Files that did not read get no id and are referred to by nothing. Nothing is read or written.
    /// </summary>
    public void AssignIds(CharacterIdSource? source = null)
    {
        source ??= CharacterIdSource.Default;
        var ok = Characters.Where(c => c.Status == CharacterStatus.Ok && c.Character != null).ToList();
        // the references are worked out afresh each call, and said afresh
        Notes.RemoveAll(n => n.Kind is SaveNoteKind.UnresolvedName or SaveNoteKind.NotInRoster);

        // ---- the ids: kept where a file already has a good one, drawn otherwise
        var taken = new HashSet<string>(StringComparer.Ordinal);
        foreach (var c in ok)
        {
            string? had = c.Id ?? c.Character!.Id;
            if (had != null && CharacterId.IsValid(had) && taken.Add(had)) { c.Id = had; c.Character!.Id = had; continue; }
            if (had != null)
                Notes.Add(new SaveNote(SaveNoteKind.IdReplaced, c.FileName,
                    CharacterId.IsValid(had) ? $"held the id {had}, which another file has: given a new one" : $"held \"{had}\", which is not an id: given a new one"));
            c.Id = null;
        }
        foreach (var c in ok)
        {
            if (c.Id != null) continue;
            string id = source.Next(taken.Contains);
            taken.Add(id);
            c.Id = id;
            c.Character!.Id = id;
        }

        var byName = ok.GroupBy(c => c.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
        string? Resolve(string name, string subject, string what, string outcome = "dropped")
        {
            if (byName.TryGetValue(name, out var found) && found.Count == 1) return found[0].Id;
            Notes.Add(new SaveNote(SaveNoteKind.UnresolvedName, subject,
                (found == null ? $"{what} \"{name}\" is no character" : $"{what} \"{name}\" is {found.Count} characters ({string.Join(", ", found.Select(f => f.FileName))})") + ": " + outcome));
            return null;
        }

        // ---- the roster: slot for slot, blanks kept
        var slots = new List<string?>();
        var placed = new HashSet<string>(StringComparer.Ordinal);
        if (RosterRecords != null)
        {
            var byRecordName = ok.GroupBy(c => c.Name.TrimEnd(), StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
            for (int s = 0; s < RosterRecords.Count; s++)
            {
                string record = RosterRecords[s] ?? "";
                if (record.Trim() == "") { slots.Add(null); continue; }
                string subject = $"{SaveFolder.V01.RosterName} record {s + 1}";
                if (!byRecordName.TryGetValue(record, out var found) || found.Count != 1)
                {
                    Notes.Add(new SaveNote(SaveNoteKind.UnresolvedName, subject,
                        found == null ? $"\"{record}\" is no character: a blank slot" : $"\"{record}\" is {found.Count} characters ({string.Join(", ", found.Select(f => f.FileName))}): a blank slot"));
                    slots.Add(null);
                    continue;
                }
                if (!placed.Add(found[0].Id!))
                {
                    Notes.Add(new SaveNote(SaveNoteKind.UnresolvedName, subject, $"\"{record}\" has an earlier record: a blank slot"));
                    slots.Add(null);
                    continue;
                }
                slots.Add(found[0].Id);
            }
        }
        foreach (var c in ok)
        {
            if (placed.Contains(c.Id!)) continue;
            slots.Add(c.Id);
            placed.Add(c.Id!);
            Notes.Add(new SaveNote(SaveNoteKind.NotInRoster, c.FileName, $"\"{c.Name}\" has no record in the roster: given slot {slots.Count}"));
        }
        RosterIds = slots;

        // ---- the remembered parties, by the leader
        var parties = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var p in Parties)
        {
            if (Resolve(p.Leader, p.FileName, "the leader", "the party dropped") is not string leader) continue;
            if (parties.ContainsKey(leader))
            {
                Notes.Add(new SaveNote(SaveNoteKind.UnresolvedName, p.FileName, $"the leader \"{p.Leader}\" has another party file: this one dropped"));
                continue;
            }
            var members = new List<string>();
            foreach (string name in p.Members)
            {
                if (name == p.Leader) continue;
                if (Resolve(name, p.FileName, "the member") is not string id) continue;
                if (id == leader || members.Contains(id))
                    Notes.Add(new SaveNote(SaveNoteKind.UnresolvedName, p.FileName, $"the member \"{name}\" is in the party already: dropped"));
                else if (members.Count == Binary.PartiesCodec.MaxMembers)
                    Notes.Add(new SaveNote(SaveNoteKind.UnresolvedName, p.FileName, $"the member \"{name}\" is past the party's {Binary.PartiesCodec.MaxMembers}: dropped"));
                else members.Add(id);
            }
            parties[leader] = members;
        }
        PartiesById = parties;

        // ---- a carried body
        foreach (var c in ok)
        {
            var ch = c.Character!;
            ch.CarryingCharacterId = ch.CarryingCharacter == "" ? null : Resolve(ch.CarryingCharacter, c.FileName, "the body carried", "no body carried by id");
        }

        // ---- the guildmasters: the seeded stay nobody, the rest by name
        if (Guildmasters != null)
            foreach (var (g, h) in Guildmasters.Held.OrderBy(kv => kv.Key))
            {
                if (h == null) continue;
                h.Id = null;
                if (h.Name == "" || Mordor.Core.Guildmasters.IsSeeded(g, h)) continue;
                h.Id = Resolve(h.Name, $"{SaveFolder.V01.GuildmastersName} guild {g}", "the guildmaster", "kept as a name only");
            }
    }
}
