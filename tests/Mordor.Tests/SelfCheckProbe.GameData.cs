using System.Collections;
using System.Reflection;
using System.Security.Cryptography;
using Mordor.Core;
using Mordor.Core.GameData;

public static partial class SelfCheckProbe
{
    /// <summary>
    /// Game data copies (docs/design/SAVES-0.2.md 10.2; docs/GAME_FILES.md, "Game data copies"), all on
    /// the invented fixture in a scratch folder with a scratch saves folder: the game folder given here
    /// is not used. The fixture's unread bytes are first given values of their own, so that "left as
    /// they were" is tested against something other than noughts.
    ///
    /// A copy is a folder under gamedata/ the player made by copying files (the owner's call,
    /// 2026-11-29): any such folder is listed, one whose name is refused is not; every editable field of
    /// every table is patched in turn and read back through the game's own loader, with only that
    /// field's bytes changed and only that value different; names move the rest of their record;
    /// out-of-range values, read-only fields and names that do not fit are refused, changing nothing;
    /// GameFiles.DataFile answers the chosen copy, the tables and a character's gear see the edit, and
    /// switching back answers the game folder's files again; a copy holding only MDATA3 gives its MDATA3
    /// and the game folder's other files, and a set.json from before is ignored and left alone; the
    /// full/shareware check never looks at a copy; a copy from another game folder is used all the
    /// same; the game folder's files are as they were at the end.
    /// </summary>
    private static void GameDataChecks(string dir)
    {
        Console.WriteLine("\ngame data copies: folders the player made, listed, edited in place field by field, played on, and the game folder left alone (GameDataCopy, GameDataTable)");
        string root = Path.Combine(Path.GetTempPath(), "OpenDejenol-gamedata-" + Guid.NewGuid().ToString("N")[..8]);
        string game = Path.Combine(root, "game"), saves = Path.Combine(root, "saves");
        string? savesWas = Environment.GetEnvironmentVariable(Saves.EnvDir);
        try
        {
            FixtureGame.Write(game);
            var plain = FixtureLoads(game);
            GiveUnreadBytesValues(game);
            Check("game data: the fixture's unread bytes given values, and its loaders read the same", FixtureLoads(game) == plain, true);
            Directory.CreateDirectory(saves);
            Environment.SetEnvironmentVariable(Saves.EnvDir, saves);
            Check("game data: the scratch saves folder is the one in use", Path.GetFullPath(Saves.DirFor(game)), Path.GetFullPath(saves));

            // ---- a copy: a folder under gamedata/ the player made by copying files into it
            var source = SourceState(game);
            Check("game data: no gamedata/ folder: no copy", GameDataCopy.List(saves).Count, 0);
            var copy = new GameDataCopyInfo("My edits", CopyIn(game, saves, "My edits"));
            Check("game data: the copy is gamedata/<name>/ in the saves folder", copy.Dir, new SaveFolder(saves).GameDataCopyDir("My edits"));
            var listed = GameDataCopy.List(saves);
            Check("game data: the folder is listed as a copy, with nothing written into it",
                  $"{string.Join("|", listed.Select(c => $"{c.Name} {c.Dir == copy.Dir}"))} {string.Join(",", Directory.GetFiles(copy.Dir).Select(Path.GetFileName).Order(StringComparer.Ordinal))}",
                  "My edits True MDATA1.MDR,MDATA11.MDR,MDATA2.MDR,MDATA3.MDR,MDATA5.MDR");
            Directory.CreateDirectory(Path.Combine(new SaveFolder(saves).GameDataDir, "con"));
            Directory.CreateDirectory(Path.Combine(new SaveFolder(saves).GameDataDir, "Empty one"));
            Check("game data: any folder is a copy, an empty one too; a folder whose name is refused is not",
                  string.Join(",", GameDataCopy.List(saves).Select(c => c.Name)), "Empty one,My edits");
            Check("game data: ...and it cannot be chosen", GameDataCopy.Choose(saves, "con"), false);
            Directory.Delete(Path.Combine(new SaveFolder(saves).GameDataDir, "con"));
            Directory.Delete(Path.Combine(new SaveFolder(saves).GameDataDir, "Empty one"));
            Check("game data: names refused: empty, a slash, a leading space, a trailing dot, a device, too long",
                  string.Join(" | ", new[] { "", "a/b", " x", "x.", "con", new string('n', GameDataCopy.MaxNameLength + 1) }.Select(n => GameDataCopy.NameRefusal(n) == null ? "taken" : "refused")),
                  "refused | refused | refused | refused | refused | refused");
            Check("game data: names taken: letters, digits, spaces, - _ . ( ) '", string.Join(" | ", new[] { "My edits", "v2.1 (hard)", "Bob's_mod-3", "Ünïcode" }.Select(n => GameDataCopy.NameRefusal(n) ?? "taken")),
                  "taken | taken | taken | taken");

            // ---- the field model: every editable field of every table, through the game's own loader
            var counts = new List<string>();
            foreach (var layout in GameDataFields.All)
            {
                counts.Add($"{layout.Kind} {layout.Fields.Count(f => f.Editable)}/{layout.Fields.Count} end {layout.FieldsEnd} name {layout.MaxNameLength}");
                Check($"game data: {layout.Kind}: each field patched alone reads back through {layout.Loader}, only its own bytes changed",
                      EveryFieldReadsBack(copy.Dir, layout), "");
            }
            Check("game data: fields editable of all, where the loader's reading ends, the longest name",
                  string.Join("; ", counts),
                  "Items 36/37 end 86 name 37; Monsters 61/62 end 134 name 24; Spells 19/20 end 38 name 35; Races 28/29 end 66 name 192; Guilds 64/65 end 242 name 16");
            Check("game data: the offsets end where MdrWriter's records do (a record's written bytes are its name and the fields)",
                  string.Join(" ", GameDataFields.All.Select(l => WrittenEnd(l))), "True True True True True");

            NameChecks(copy.Dir);
            RefusalChecks(copy.Dir);
            Check("game data: editing and saving the copy leaves the game folder's files as they were", SourceState(game) == source, true);
            Check("game data: a game folder, or a folder that is no copy, is never opened as one",
                  $"{Refused(() => GameDataTable.Open(game, GameDataKind.Items)) != "none"} {Refused(() => GameDataTable.Open(Path.Combine(root, "nowhere"), GameDataKind.Items)) != "none"}",
                  "True True");

            PlayChecks(game, saves);
            PartChecks(game, saves);
            GateChecks(game, saves, copy.Dir, root);
            OtherFolderChecks(game, saves, root);
            Check("game data: after all of it the game folder's files are as they were", SourceState(game) == source, true);
        }
        finally
        {
            Environment.SetEnvironmentVariable(Saves.EnvDir, savesWas);
            try { Directory.Delete(root, true); } catch { }
            // the game folder's tables back, for anything after this section
            Mdata1.LoadFrom(dir); RaceData.LoadFrom(dir); GuildData.LoadFrom(dir);
        }
    }

    /// <summary>
    /// A copy made as the player makes one: the folder <c>gamedata/&lt;name&gt;/</c> and the game folder's
    /// <paramref name="files"/> (all five when none are named) copied into it. Its folder.
    /// </summary>
    private static string CopyIn(string game, string saves, string name, params string[] files)
    {
        string dir = new SaveFolder(saves).GameDataCopyDir(name);
        Directory.CreateDirectory(dir);
        foreach (string f in files.Length > 0 ? files : GameDataCopy.Files) File.Copy(GameFiles.RealDataFile(game, f), Path.Combine(dir, f));
        return dir;
    }

    /// <summary>What an action threw, or "none".</summary>
    private static string Refused(Action a)
    {
        try { a(); return "none"; }
        catch (Exception e) { return e.Message; }
    }

    /// <summary>The game folder's five files: hash, size, write and creation times.</summary>
    private static string SourceState(string game) =>
        string.Join("; ", GameDataCopy.Files.Select(f =>
        {
            var fi = new FileInfo(GameFiles.RealDataFile(game, f));
            return $"{f} {Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(fi.FullName)))[..16]} {fi.Length} {fi.LastWriteTimeUtc.Ticks} {fi.CreationTimeUtc.Ticks}";
        }));

    /// <summary>Everything the game's loaders make of a folder's five tables, as text.</summary>
    private static string FixtureLoads(string game)
    {
        string D(string f) => GameFiles.RealDataFile(game, f);
        return string.Join("\n", RecordText(MdrLoader.LoadItems(D("MDATA3.MDR"))), RecordText(MdrLoader.LoadMonsters(D("MDATA5.MDR"))),
                           RecordText(MdrLoader.LoadSpells(D("MDATA2.MDR"))), RecordText(MdrLoader.LoadRaces(D("MDATA1.MDR"))),
                           RecordText(MdrLoader.LoadGuilds(D("MDATA1.MDR"))), RecordText(Mdata1.ReadTables(D("MDATA1.MDR"))));
    }

    /// <summary>
    /// Every byte of the five tables' records that no loader keeps - the fields stepped over, the
    /// records' tails but their last twelve bytes (left nought, room for a longer name) - and of the
    /// count records past their counts, given a value of its own. Version records and MDATA11 untouched.
    /// </summary>
    private static void GiveUnreadBytesValues(string game)
    {
        var rng = new Random(2026_11_28);
        foreach (var file in GameDataFields.All.GroupBy(l => l.File))
        {
            string path = Path.Combine(game, file.Key);
            byte[] b = File.ReadAllBytes(path);
            int len = file.First().RecordLength;
            var kept = new bool[b.Length];
            var tables = new List<(int Start, int End)>();
            void Keep(int from, int count) { for (int i = from; i < from + count && i < b.Length; i++) kept[i] = true; }
            Keep(0, len);                                   // record 1, the version
            foreach (var layout in file)
            {
                var t = GameDataTable.FromBytes(b, layout.Kind);
                for (int row = 0; row < t.Count; row++)
                {
                    int start = t.RecordStart(row);
                    Keep(start, 2 + t.Name(row).Length);
                    foreach (var f in layout.Fields.Where(f => f.Type != GameDataFieldType.Name)) Keep(t.FieldStart(row, f), f.Size);
                    tables.Add((start, start + len - 12));
                }
            }
            if (file.Key == "MDATA1.MDR")
            {
                Mdata1.Layout l;
                using (var rr = new RecordReader(path, len)) l = Mdata1.Read(rr);
                for (int rec = 2; rec <= 7; rec++) Keep((rec - 1) * len, 2);
                for (int i = len; i < 7 * len && i < b.Length; i++) if (!kept[i]) b[i] = (byte)rng.Next(1, 256);
                // the four name tables after the guilds: a name and an index each, left alone whole
                int first = l.ItemTypes.First;
                Keep((first - 1) * len, b.Length - (first - 1) * len);
            }
            else
            {
                // the count, and the items' store code: the rest of those records is free
                foreach (int rec in file.Key == "MDATA2.MDR" ? new[] { 2 } : new[] { 2, 3 }) Keep((rec - 1) * len, 2);
                int lastHeader = file.Key == "MDATA2.MDR" ? 2 : 3;
                for (int i = len; i < lastHeader * len && i < b.Length; i++) if (!kept[i]) b[i] = (byte)rng.Next(1, 256);
            }
            foreach (var (s, e) in tables)
                for (int i = s; i < e && i < b.Length; i++) if (!kept[i]) b[i] = (byte)rng.Next(1, 256);
            File.WriteAllBytes(path, b);
        }
    }

    /// <summary>A value of the field's type, not its current one, inside its range.</summary>
    private static double NewValue(GameDataField f, double now) => f.Type switch
    {
        GameDataFieldType.Int16 => now + 1234 <= f.Max ? now + 1234 : now - 1234,
        GameDataFieldType.Int32 => now + 123_457 <= f.Max ? now + 123_457 : now - 123_457,
        _ => f.WholeNumber ? (now + 3 <= f.Max ? now + 3 : now - 3) : now + 1.25,
    };

    private static IList LoadTable(GameDataKind kind, string path) => kind switch
    {
        GameDataKind.Items => MdrLoader.LoadItems(path),
        GameDataKind.Monsters => MdrLoader.LoadMonsters(path),
        GameDataKind.Spells => MdrLoader.LoadSpells(path),
        GameDataKind.Races => MdrLoader.LoadRaces(path),
        _ => MdrLoader.LoadGuilds(path),
    };

    /// <summary>
    /// Put the field's value into a record the loader made, by the field's name: a property, or an
    /// element of one (<c>Min[2]</c>), converted to the type the loader keeps it as.
    /// </summary>
    private static void SetLoaded(object record, string field, object value)
    {
        int br = field.IndexOf('[');
        string name = br < 0 ? field : field[..br];
        var p = record.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance)
                ?? throw new MissingMemberException(record.GetType().Name, name);
        if (br < 0)
        {
            var t = p.PropertyType;
            p.SetValue(record, value is string ? value : t.IsEnum ? Enum.ToObject(t, Convert.ToInt32(value)) : Convert.ChangeType(value, t));
            return;
        }
        int index = int.Parse(field[(br + 1)..^1]);
        var array = (Array)p.GetValue(record)!;
        var e = array.GetType().GetElementType()!;
        // the guild's highest spell levels are Singles kept as int: (int)r.GetFloat()
        array.SetValue(e == typeof(int) && value is double d ? (int)d : Convert.ChangeType(value, e), index);
    }

    /// <summary>Each editable number field patched alone and saved: the bytes and the loader's records checked. Empty when all are right.</summary>
    private static string EveryFieldReadsBack(string copyDir, GameDataLayout layout)
    {
        var wrong = new List<string>();
        string path = Path.Combine(copyDir, layout.File);
        var fields = layout.Fields.Where(f => f.Editable && f.Type != GameDataFieldType.Name).ToList();
        for (int k = 0; k < fields.Count; k++)
        {
            var f = fields[k];
            var t = GameDataTable.Open(copyDir, layout.Kind);
            int row = k % t.Count;
            byte[] before = File.ReadAllBytes(path);
            var want = LoadTable(layout.Kind, path);
            double v = NewValue(f, t.Number(row, f));
            if (t.Set(row, f, v) is string why) { wrong.Add($"{f.Name}: {why}"); continue; }
            int at = t.FieldStart(row, f);
            t.Save();
            byte[] after = File.ReadAllBytes(path);
            var moved = Enumerable.Range(0, Math.Max(before.Length, after.Length))
                .Where(i => (i < before.Length ? before[i] : -1) != (i < after.Length ? after[i] : -1)).ToList();
            if (moved.Count == 0 || moved.Any(i => i < at || i >= at + f.Size)) { wrong.Add($"{f.Name}: bytes {string.Join(",", moved.Take(6))} changed, not {at}..{at + f.Size - 1}"); continue; }
            SetLoaded(want[row]!, f.Name, f.Type == GameDataFieldType.Single ? (object)(float)v : v);
            var got = LoadTable(layout.Kind, path);
            for (int i = 0; i < want.Count; i++)
                if (RecordText(want[i]) != RecordText(got[i])) { wrong.Add($"{f.Name}: record {i} reads otherwise"); break; }
            if (GameDataTable.Open(copyDir, layout.Kind).Number(row, f) != (f.Type == GameDataFieldType.Single ? (float)v : v)) wrong.Add($"{f.Name}: the table reads it otherwise");
        }
        return wrong.Count == 0 ? "" : $"{wrong.Count} of {fields.Count}: " + string.Join("; ", wrong.Take(5));
    }

    /// <summary>The fixture's records, as MdrWriter wrote them, end where the layout says the loader's reading does.</summary>
    private static bool WrittenEnd(GameDataLayout layout)
    {
        string scratch = Path.Combine(Path.GetTempPath(), "OpenDejenol-gamedata-end-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            FixtureGame.Write(scratch);
            var t = GameDataTable.FromBytes(File.ReadAllBytes(Path.Combine(scratch, layout.File)), layout.Kind);
            byte[] b = t.Bytes();
            for (int row = 0; row < t.Count; row++)
            {
                int start = t.RecordStart(row), end = start + 2 + t.Name(row).Length + layout.FieldsEnd;
                // the writer writes the fields and leaves the tail nought; a last field of nought is
                // possible, so the test is the tail, and that the fields reach into the record
                for (int i = end; i < start + layout.RecordLength && i < b.Length; i++) if (b[i] != 0) return false;
                if (end > start + layout.RecordLength) return false;
            }
            return t.Count > 0;
        }
        finally { try { Directory.Delete(scratch, true); } catch { } }
    }

    private static void NameChecks(string copyDir)
    {
        foreach (var kind in new[] { GameDataKind.Items, GameDataKind.Monsters, GameDataKind.Spells })
        {
            var layout = GameDataFields.For(kind);
            string path = Path.Combine(copyDir, layout.File);
            foreach (int delta in new[] { 2, -3 })
            {
                var t = GameDataTable.Open(copyDir, kind);
                int row = Math.Min(2, t.Count - 1), start = t.RecordStart(row);
                string old = t.Name(row), name = delta > 0 ? old + "Xy" : old[..Math.Max(1, old.Length - 3)];
                byte[] before = File.ReadAllBytes(path);
                var want = LoadTable(kind, path);
                string? why = t.SetName(row, name);
                t.Save();
                byte[] after = File.ReadAllBytes(path);
                SetLoaded(want[row]!, "Name", name);
                var got = LoadTable(kind, path);
                bool othersSame = Enumerable.Range(0, want.Count).All(i => RecordText(want[i]) == RecordText(got[i]));
                // the rest of the record, unread bytes and all, moved along by the change in length
                int d = name.Length - old.Length, len = layout.RecordLength;
                bool restMoved = Enumerable.Range(2 + old.Length, len - 2 - old.Length - Math.Max(d, 0)).All(i => after[start + i + d] == before[start + i]);
                bool outsideSame = before.Length == after.Length
                    && Enumerable.Range(0, before.Length).Where(i => i < start || i >= start + len).All(i => before[i] == after[i]);
                Check($"game data: {kind}: a name {(delta > 0 ? "longer" : "shorter")} by {Math.Abs(d)} reads back, the rest of its record moved with it, nothing else changed",
                      $"{why ?? "done"} {got[row]!.GetType().GetProperty("Name")!.GetValue(got[row]) as string == name} {othersSame} {restMoved} {outsideSame}", "done True True True True");
            }
        }
        var items = GameDataTable.Open(copyDir, GameDataKind.Items);
        byte[] was = items.Bytes();
        string full = new string('W', GameDataFields.Items.MaxNameLength);
        Check("game data: a name that would push unread bytes off its record's end is refused, nothing changed",
              $"{(items.SetName(1, full) ?? "taken").StartsWith("There is no room")} {items.Bytes().AsSpan().SequenceEqual(was)} {items.Changed}", "True True False");
        Check("game data: race and guild names are not edited (characters keep them by name)",
              $"{GameDataTable.Open(copyDir, GameDataKind.Races).SetName(0, "Newfolk")}|{GameDataTable.Open(copyDir, GameDataKind.Guilds).SetName(1, "Newguild")}",
              "The name cannot be edited: A character keeps its race and guilds by name, so a renamed one would no longer be found.|"
              + "The name cannot be edited: A character keeps its race and guilds by name, so a renamed one would no longer be found.");
    }

    private static void RefusalChecks(string copyDir)
    {
        var items = GameDataTable.Open(copyDir, GameDataKind.Items);
        var guilds = GameDataTable.Open(copyDir, GameDataKind.Guilds);
        byte[] was = items.Bytes(), guildsWas = guilds.Bytes();
        var said = new List<string?>
        {
            items.Set(1, "Att", 32768), items.Set(1, "Att", -32769), items.Set(1, "Att", 1.5),
            items.Set(1, "Price", 2147483648.0), items.Set(1, "DamageMod", double.NaN), items.Set(1, "DamageMod", 1e39),
            items.Set(1, "Id", 5), items.Set(items.Count, "Att", 1),
            items.SetName(1, ""), items.SetName(1, "Euro €"), items.SetName(1, new string('a', GameDataFields.Items.MaxNameLength + 1)),
            items.SetText(1, GameDataFields.Items.Field("Att")!, "lots"),
            guilds.Set(0, "SpellMax[0]", 2.5), guilds.Set(0, "SpellMax[0]", 16_777_217),
        };
        Check("game data: refused - out of range, not whole, not a number, read only, no such row, bad names",
              string.Join(" ", said.Select(s => s == null ? "taken" : "refused")), string.Join(" ", Enumerable.Repeat("refused", said.Count)));
        Check("game data: ...the first says why", said[0], "Attack must be from -32768 to 32767.");
        Check("game data: ...the Id says why", said[6], "Id cannot be edited: The saves and the other tables refer to a record by its Id, so it is not edited.");
        Check("game data: ...and nothing changed", $"{items.Bytes().AsSpan().SequenceEqual(was)} {guilds.Bytes().AsSpan().SequenceEqual(guildsWas)} {items.Changed} {guilds.Changed}", "True True False False");
        Check("game data: the edges are taken", string.Join(" ", new[] { items.Set(1, "Att", 32767), items.Set(1, "Att", -32768), items.Set(1, "Price", int.MinValue),
              guilds.Set(0, "SpellMax[0]", 16_777_216), items.SetText(1, GameDataFields.Items.Field("DamageMod")!, "2.5") }.Select(s => s ?? "taken")),
              "taken taken taken taken taken");

        // the two tables of MDATA1 share their bytes, and a stale save is refused
        var races = GameDataTable.Open(copyDir, GameDataKind.Races);
        var theirGuilds = races.Other(GameDataKind.Guilds);
        races.Set(0, "BonusPoints", 7); theirGuilds.Set(0, "QuestPercent", 33);
        var stale = GameDataTable.Open(copyDir, GameDataKind.Guilds);
        races.Save();
        string staleSaid = Refused(() => { stale.Set(0, "QuestPercent", 34); stale.Save(); });
        string mdata1 = Path.Combine(copyDir, "MDATA1.MDR");
        Check("game data: races and guilds of one MDATA1 saved together; a table read before that save cannot overwrite it",
              $"{MdrLoader.LoadRaces(mdata1)[0].BonusPoints} {MdrLoader.LoadGuilds(mdata1)[0].QuestPercent} {staleSaid.Contains("has changed since it was read")}", "7 33 True");
    }

    /// <summary>The game on the copy: DataFile, the tables, a character's gear; and back to the game folder's files.</summary>
    private static void PlayChecks(string game, string saves)
    {
        // a copy of its own, with none of the field checks' edits in it
        string copyDir = CopyIn(game, saves, "Play");
        string real3 = GameFiles.RealDataFile(game, "MDATA3.MDR");
        var items = GameDataTable.Open(copyDir, GameDataKind.Items);
        int swordRow = Enumerable.Range(0, items.Count).First(r => items.Name(r) == "Test Sword");
        double swordAtt = MdrLoader.LoadItems(real3).First(i => i.Name == "Test Sword").Att;
        items.Set(swordRow, "Att", swordAtt + 50);
        items.Save();
        var races = GameDataTable.Open(copyDir, GameDataKind.Races);
        races.Set(0, "BonusPoints", 16);
        races.Other(GameDataKind.Guilds).Set(0, "GoldFactor", 9);
        races.Save();

        Check("game data: with no copy chosen, DataFile answers the game folder's files", GameFiles.DataFile(game, "MDATA3.MDR"), real3);
        Check("game data: a copy that is not there cannot be chosen", GameDataCopy.Choose(saves, "Nobody"), false);
        Check("game data: choose the copy", GameDataCopy.Choose(saves, "Play"), true);
        Check("game data: ...the setting is [Game data] Copy= in config/settings.ini",
              File.ReadAllText(new SaveFolder(saves).SettingsFile).Contains("[Game data]") && Ini.Read(new SaveFolder(saves).SettingsFile).Text("Game data", "Copy") == "Play", true);
        Check("game data: DataFile answers the copy's MDATA1, 2, 3, 5 and 11",
              string.Join(" ", GameDataCopy.Files.Select(f => GameFiles.DataFile(game, f) == Path.Combine(copyDir, f))), "True True True True True");
        Check("game data: ...and the game folder's for a file a copy does not hold", GameFiles.DataFile(game, "MDATA4.MDR"), GameFiles.RealDataFile(game, "MDATA4.MDR"));

        // the game's own loaders, through DataFile, as the windows call them
        Mdata1.LoadFrom(game); RaceData.LoadFrom(game); GuildData.LoadFrom(game);
        var played = MdrLoader.LoadItems(GameFiles.DataFile(game, "MDATA3.MDR"));
        Check("game data: playing on the copy: the race, the guild and the item as edited",
              $"{RaceData.All[0].BonusPoints} {GuildData.All[0].GoldFactor} {played.First(i => i.Name == "Test Sword").Att}", $"16 9 {swordAtt + 50}");
        int AttackWith(List<Item> table)
        {
            var c = Character.Create("Edith", RaceData.All[0], Alignment.Neutral, Sex.Female, new[] { 12, 12, 12, 12, 12, 12 });
            var sword = table.First(i => i.Name == "Test Sword");
            c.PutInPack(new InventorySlot { ItemId = sword.Id });
            c.Inventory.First(s => s.ItemId == sword.Id).Equipped = true;
            return CombatEngine.WornSum(c, id => table.FirstOrDefault(i => i.Id == id), i => i.Att);
        }
        int onCopy = AttackWith(played);
        Check("game data: ...a character's worn attack with the sword is the copy's", onCopy, (int)swordAtt + 50);

        // switching back
        Check("game data: choose the game folder's own files again", GameDataCopy.Choose(saves, ""), true);
        Mdata1.LoadFrom(game); RaceData.LoadFrom(game); GuildData.LoadFrom(game);
        var back = MdrLoader.LoadItems(GameFiles.DataFile(game, "MDATA3.MDR"));
        Check("game data: ...DataFile answers the game folder's file, and the game reads its values",
              $"{GameFiles.DataFile(game, "MDATA3.MDR") == real3} {RaceData.All[0].BonusPoints} {GuildData.All[0].GoldFactor} {AttackWith(back)}",
              $"True {FixtureGame.Races()[0].BonusPoints} {FixtureGame.Guilds()[0].GoldFactor} {(int)swordAtt}");
        // a chosen copy that has gone: the game folder's files, without a word
        var settings = Ini.Read(new SaveFolder(saves).SettingsFile);
        settings.Set("Game data", "Copy", "Gone away");
        settings.Write(new SaveFolder(saves).SettingsFile);
        Check("game data: a setting naming a copy that is not there reads the game folder's files", GameFiles.DataFile(game, "MDATA3.MDR"), real3);
        // the chosen copy's folder taken away by the player: the game folder's files, the setting left as it is
        GameDataCopy.Choose(saves, "Play");
        foreach (string f in GameDataCopy.Files) File.Delete(Path.Combine(copyDir, f));
        Directory.Delete(copyDir);
        Check("game data: the chosen copy's folder gone: the game folder's files read, the setting as it was, the copy no longer listed",
              $"{GameFiles.DataFile(game, "MDATA3.MDR") == real3} '{GameDataCopy.Chosen(saves)}' {GameDataCopy.List(saves).Any(c => c.Name == "Play")}", "True 'Play' False");
        GameDataCopy.Choose(saves, "");
        Mdata1.LoadFrom(game); RaceData.LoadFrom(game); GuildData.LoadFrom(game);
    }

    /// <summary>
    /// A copy holding one file: listed, and chosen, that file the copy's and the others the game
    /// folder's. A set.json from an earlier version beside it is ignored and left as it is.
    /// </summary>
    private static void PartChecks(string game, string saves)
    {
        string dir = CopyIn(game, saves, "Items only", "MDATA3.MDR");
        string setJson = Path.Combine(dir, "set.json");
        const string oldSet = "{ \"Format\": 1, \"Name\": \"Items only\", \"Files\": [] }";
        File.WriteAllText(setJson, oldSet);
        var items = GameDataTable.Open(dir, GameDataKind.Items);
        int swordRow = Enumerable.Range(0, items.Count).First(r => items.Name(r) == "Test Sword");
        items.Set(swordRow, "Def", 55);
        items.Save();
        Check("game data: a folder with only MDATA3 copied in is listed", GameDataCopy.List(saves).Any(c => c.Name == "Items only" && c.Dir == dir), true);
        Check("game data: ...its other tables are not opened from it", Refused(() => GameDataTable.Open(dir, GameDataKind.Monsters)), "The copy has no MDATA5.MDR.");
        Check("game data: ...chosen", GameDataCopy.Choose(saves, "Items only"), true);
        Check("game data: ...DataFile answers its MDATA3, and the game folder's MDATA1, 2, 5 and 11",
              string.Join(" ", GameDataCopy.Files.Select(f => GameFiles.DataFile(game, f) == (f == "MDATA3.MDR" ? Path.Combine(dir, f) : GameFiles.RealDataFile(game, f)))),
              "True True True True True");
        Check("game data: ...the game reads the copy's item and the game folder's monsters",
              $"{MdrLoader.LoadItems(GameFiles.DataFile(game, "MDATA3.MDR")).First(i => i.Name == "Test Sword").Def} {MdrLoader.LoadMonsters(GameFiles.DataFile(game, "MDATA5.MDR")).Count == FixtureGame.Monsters().Count}",
              "55 True");
        Check("game data: the set.json from before is ignored and left as it was",
              $"{File.Exists(setJson) && File.ReadAllText(setJson) == oldSet} {string.Join(",", Directory.GetFiles(dir).Select(Path.GetFileName).Order(StringComparer.Ordinal))}",
              "True MDATA3.MDR,set.json");
        GameDataCopy.Choose(saves, "");
        File.Delete(setJson);
        File.Delete(Path.Combine(dir, "MDATA3.MDR"));
        Directory.Delete(dir);
    }

    /// <summary>The full/shareware check reads the game folder alone, whatever copy is chosen.</summary>
    private static void GateChecks(string game, string saves, string copyDir, string root)
    {
        var was = GameFiles.Check(game);
        // a copy dressed as the full game: fifteen levels, and a monster and an item found on the fifteenth
        var floors = FixtureGame.Dungeon();
        MdrWriter.WriteDungeon(Path.Combine(copyDir, "MDATA11.MDR"), Enumerable.Range(0, GameFiles.FullLevels).Select(i => floors[i % floors.Count]).ToList());
        var items = GameDataTable.Open(copyDir, GameDataKind.Items); items.Set(1, "Floor", GameFiles.FullLevels); items.Save();
        var monsters = GameDataTable.Open(copyDir, GameDataKind.Monsters); monsters.Set(1, "LevelFound", GameFiles.FullLevels); monsters.Save();
        // the copy's files in a folder of their own, with the fixture's marker: that folder is the full game
        string alone = Path.Combine(root, "copy-alone");
        Directory.CreateDirectory(alone);
        File.Copy(Path.Combine(game, FixtureGame.MarkerFile), Path.Combine(alone, FixtureGame.MarkerFile));
        foreach (string f in GameDataCopy.Files) File.Copy(Path.Combine(copyDir, f), Path.Combine(alone, f));
        GameDataCopy.Choose(saves, "My edits");
        var now = GameFiles.Check(game);
        Check("game data: the full/shareware check ignores the chosen copy: the shareware stays the shareware, though the copy alone reads as the full game",
              $"{was.Verdict} {now.Verdict} {now.Reason == was.Reason} {GameFiles.Check(alone).Verdict}", "Limited Limited True Full");
        Check("game data: ...while the game itself reads the copy's fifteen levels", MdrLoader.LoadDungeon(GameFiles.DataFile(game, "MDATA11.MDR")).Count, GameFiles.FullLevels);
        GameDataCopy.Choose(saves, "");
    }

    /// <summary>A copy made from another game folder is offered and used like any other.</summary>
    private static void OtherFolderChecks(string game, string saves, string root)
    {
        string other = Path.Combine(root, "other-game");
        FixtureGame.Write(other);
        var changed = FixtureGame.Items();
        changed.First(i => i.Name == "Test Sword").Def = 77;
        MdrWriter.WriteItems(Path.Combine(other, "MDATA3.MDR"), changed, FixtureGame.Version);
        CopyIn(other, saves, "Other");
        Check("game data: a copy made from another game folder is listed like any other",
              string.Join(",", GameDataCopy.List(saves).Select(c => c.Name)), "My edits,Other");
        Check("game data: ...chosen, the game reads it", $"{GameDataCopy.Choose(saves, "Other")} {MdrLoader.LoadItems(GameFiles.DataFile(game, "MDATA3.MDR")).First(i => i.Name == "Test Sword").Def}", "True 77");
        GameDataCopy.Choose(saves, "");
    }
}
