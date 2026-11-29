using System.Text.Json;

namespace Mordor.Core.Import;

/// <summary>
/// Writes what <see cref="OriginalSaves"/> read into the port's saves folder. The safe way round:
/// <list type="bullet">
/// <item>the world the folder holds is copied first into <c>backups/before-import-&lt;time&gt;</c>
/// inside it - a folder the Options window's Restore can bring back;</item>
/// <item>a character is written only if asked for by name, and the caller asks only after the
/// player has said so for each character whose name the port already has (<see cref="Plan"/>
/// says which); the rest are left alone;</item>
/// <item>the shared world - automap, rooms, store, Library, Hall of Records, guildmasters, pens,
/// guild log - is written only when asked for, and then replaces the port's, which the backup
/// keeps.</item>
/// </list>
/// The original's DATA folder is only ever read.
/// </summary>
public static class SaveImport
{
    /// <summary>One character the import can write, whether the port already has one of that name, and the name compared (<see cref="NameRules.Key"/>).</summary>
    public sealed record CharacterChoice(ImportedCharacter Imported, bool Exists, string File);

    /// <summary>One part of the world the import would write (its file, or its folder for the per-level ones, relative to the saves folder), and whether the saves folder has it already.</summary>
    public sealed record WorldChoice(string File, string Holds, bool Exists);

    public sealed record ImportPlan(List<CharacterChoice> Characters, List<WorldChoice> World);

    public sealed record ImportResult(string? BackupDir, List<string> Written, List<string> Skipped);

    /// <summary>What an import into <paramref name="savesDir"/> would do: which characters are new and which the port has.</summary>
    public static ImportPlan Plan(OriginalSaves src, string savesDir)
    {
        var existing = ExistingNames(savesDir);
        var chars = new List<CharacterChoice>();
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var ic in src.Characters)
        {
            if (ic.Character == null) continue;
            string file = NameRules.Key(ic.Name);
            if (!files.Add(file)) continue;   // a second record with the same name, ignoring case: the first wins (noted when read)
            bool exists = Saves.NameTaken(savesDir, ic.Name) || existing.Contains(ic.Name.TrimEnd());
            chars.Add(new CharacterChoice(ic, exists, file));
        }
        var folder = new SaveFolder(savesDir);
        var world = new List<WorldChoice>();
        void W(bool have, string path, string holds)
        {
            if (!have) return;
            string rel = System.IO.Path.GetRelativePath(savesDir, path).Replace('\\', '/');
            world.Add(new WorldChoice(rel, holds, File.Exists(path) || (Directory.Exists(path) && Directory.EnumerateFileSystemEntries(path).Any())));
        }
        W(src.Automap != null, folder.AutomapDir, "the automap (MDATA8)");
        W(src.Dungeon != null || src.DeepestReached != null, folder.DungeonDir, "the rooms, respawn tallies and deepest level (MDATA10, MDATA8)");
        W(src.Store != null, folder.StoreFile, "the General Store's shelves (MDATA6)");
        W(src.Library != null, folder.LibraryFile, "the Library (MDATA13)");
        W(src.Hall != null, folder.RecordsFile, "the Hall of Records (MDATA14)");
        W(src.Guildmasters != null, folder.GuildmastersFile, "the guildmasters (MDATA7)");
        W(src.Pens != null, folder.ConfinementFile, "the Confinement's pens (MDATA15)");
        W(src.GuildLog != null, folder.GuildLogFile, "the guild log (MDATA9)");
        return new ImportPlan(chars, world);
    }

    /// <summary>The names of the characters the saves folder has now, compared as the menu compares them.</summary>
    private static HashSet<string> ExistingNames(string savesDir)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!Directory.Exists(savesDir)) return names;
            foreach (string f in new SaveFolder(savesDir).CharacterCandidates())
            {
                if (!Backups.IsCharacterFile(f)) continue;
                try { names.Add(Character.ReadRaw(f).Name.TrimEnd()); } catch { }
            }
        }
        catch { }
        return names;
    }

    /// <summary>
    /// Copy the world the saves folder holds (<see cref="SaveFolder.WorldFilesToCopy"/>: the marker, the
    /// characters, the world files, the mods' files) into a new <c>backups/before-import-yyyyMMdd-HHmmss</c>
    /// inside it, each at its path. Null when there was nothing to keep. Throws when a copy fails, so
    /// nothing is written over a folder that could not be kept.
    /// </summary>
    public static string? Backup(string savesDir, DateTime now)
    {
        if (!Directory.Exists(savesDir)) return null;
        var folder = new SaveFolder(savesDir);
        var files = folder.WorldFilesToCopy();
        if (files.Count == 0) return null;
        string first = folder.BeforeImportDir(now);
        string dir = first;
        for (int n = 2; Directory.Exists(dir); n++) dir = first + "-" + n;
        var into = new SaveFolder(dir);
        Directory.CreateDirectory(dir);
        foreach (string f in files)
        {
            string to = into.Relative(f);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(to)!);
            File.Copy(folder.Relative(f), to, overwrite: false);
        }
        return dir;
    }

    /// <summary>
    /// Write the chosen characters (by name, as <see cref="ImportedCharacter.Name"/>) and, with
    /// <paramref name="world"/>, the shared files, after <see cref="Backup"/>. Characters go into
    /// the roster in the original's record order; a party is written for a leader written now.
    /// </summary>
    public static ImportResult Apply(OriginalSaves src, string savesDir, IEnumerable<string> characters, bool world, DateTime now)
    {
        var chosen = new HashSet<string>(characters, StringComparer.Ordinal);
        var plan = Plan(src, savesDir);
        string? backup = Backup(savesDir, now);
        Directory.CreateDirectory(savesDir);
        var written = new List<string>();
        var skipped = new List<string>();

        var existing = Roster.Saved(savesDir).Select(p => p.Ch.Name).ToList();
        var writtenNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var choice in plan.Characters)
        {
            string name = choice.Imported.Name;
            if (!chosen.Contains(name)) { skipped.Add(name); continue; }
            var ch = choice.Imported.Character!;
            // a character new to this world is given its own id (Storage.WorldIds); one replacing a
            // character of the name keeps that one's, so the roster, parties and guilds still find it
            ch.Id = Storage.WorldIds.Index(savesDir).FirstOrDefault(e => string.Equals(e.Name.TrimEnd(), name.TrimEnd(), StringComparison.OrdinalIgnoreCase)).Id
                    ?? Storage.WorldIds.New(savesDir);
            // appended to that one's log, so what it was stays in its history; a new one's log begins with it
            ch.Save(savesDir, SaveCause.ImportedFromOriginal);
            Roster.Added(savesDir, name, existing);
            if (!existing.Contains(name)) existing.Add(name);
            writtenNames.Add(name);
            written.Add(SaveFolder.CharactersName + "/" + SaveFolder.CharacterFileName(ch.Id!));
        }
        foreach (var ic in src.Characters.Where(c => c.Character == null)) skipped.Add(ic.Name);

        // a remembered party comes with its leader: world/parties.bin, by id, as Party.SaveParty writes it
        var index = Storage.WorldIds.Index(savesDir);
        var imported = new List<(string Leader, List<string> Members)>();
        foreach (var p in src.Parties)
        {
            if (!writtenNames.Contains(p.Leader)) continue;
            string? leader = Storage.WorldIds.IdOf(index, p.Leader);
            if (leader == null) continue;
            var members = p.Members.Where(m => m != p.Leader).Select(m => Storage.WorldIds.IdOf(index, m)).OfType<string>()
                .Distinct().Where(m => m != leader).Take(Storage.Binary.PartiesCodec.MaxMembers).ToList();
            imported.Add((leader, members));
        }
        if (imported.Count > 0)
        {
            string file = new SaveFolder(savesDir).PartiesFile;
            var parties = Storage.WorldFiles.Read(file, Storage.Binary.PartiesCodec.Decode,
                () => new SortedDictionary<string, List<string>>(StringComparer.Ordinal), "the remembered parties", out bool readOnly);
            if (!readOnly)
            {
                foreach (var (leader, members) in imported) parties[leader] = members;
                Storage.WorldFiles.Write(file, Storage.Binary.PartiesCodec.Encode(parties));
                written.Add(System.IO.Path.GetRelativePath(savesDir, file).Replace('\\', '/'));
            }
        }

        if (world)
        {
            string Rel(string path) => System.IO.Path.GetRelativePath(savesDir, path).Replace('\\', '/');
            var f = new SaveFolder(savesDir);
            if (src.Automap != null) { src.Automap.Save(savesDir); written.Add(Rel(f.AutomapDir)); }
            if (src.Dungeon != null || src.DeepestReached != null)
            {
                var d = src.Dungeon ?? DungeonState.Load(savesDir);
                if (src.DeepestReached is int deepest) d.DeepestReached = deepest;
                d.Save(savesDir);
                written.Add(Rel(f.DungeonDir));
            }
            if (src.Store != null) { src.Store.Save(savesDir); written.Add(Rel(f.StoreFile)); }
            if (src.Library != null) { src.Library.Save(savesDir); written.Add(Rel(f.LibraryFile)); }
            if (src.Hall != null) { src.Hall.Save(savesDir); written.Add(Rel(f.RecordsFile)); }
            if (src.Guildmasters != null)
            {
                // a holder who is a character of this world holds the guild by its id (docs/design/SAVES-0.2.md
                // 3.2); a seeded master, or a name no character has, stays a name, nobody's (SaveWorld.AssignIds)
                var held = Storage.WorldIds.Index(savesDir);
                foreach (var (g, h) in src.Guildmasters.Held)
                    if (h != null) h.Id = h.Name == "" || Guildmasters.IsSeeded(g, h) ? null : Storage.WorldIds.IdOf(held, h.Name);
                src.Guildmasters.Save(savesDir);
                written.Add(Rel(f.GuildmastersFile));
            }
            if (src.Pens != null) { src.Pens.Save(savesDir); written.Add(Rel(f.ConfinementFile)); }
            if (src.GuildLog != null) { GuildLog.Rewrite(savesDir, src.GuildLog); written.Add(Rel(f.GuildLogFile)); }
        }
        return new ImportResult(backup, written, skipped);
    }

    /// <summary>A few lines on what the DATA folder holds, for the preview and the probes.</summary>
    public static List<string> Summary(OriginalSaves src)
    {
        var lines = new List<string> { $"Characters ({src.Characters.Count(c => c.Character != null)} of {src.CharacterCount} in MDATA4):" };
        foreach (var ic in src.Characters)
        {
            if (ic.Character is not Character c) { lines.Add($"  {ic.Name}: not importable - {ic.Refusal}"); continue; }
            string state = c.IsDead ? " - " + DeathStates.Name(c.CauseOfDeath) : "";
            string where = c.DungeonLevel > 0 ? $"level {c.DungeonLevel} at {c.X + 1},{c.Y + 1}" : "in town";
            lines.Add($"  {c.Name}: {c.Race} {c.Guild.Guild} {c.Guild.Level}, {c.CurHits}/{c.MaxHits} hits, "
                      + $"{CharStatFile.FormatNumber(c.GoldOnHand)} gold, {where}{state}");
        }
        if (src.Parties.Count > 0)
            lines.Add("Parties: " + string.Join("; ", src.Parties.Select(p => string.Join(", ", p.Members))));
        lines.Add("Files:");
        foreach (var f in src.Files) lines.Add($"  {f.Name} - {f.Holds}: {f.Status}");
        return lines;
    }
}
