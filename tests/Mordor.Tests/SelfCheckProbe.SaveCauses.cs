using System.Text.RegularExpressions;
using Mordor.Core;
using Mordor.Core.Storage;
using Mordor.Core.Storage.Log;

public static partial class SelfCheckProbe
{
    /// <summary>
    /// Why each character save is made (SaveCause; docs/design/SAVES-0.2.md 4.5): the approved
    /// vocabulary, a save with no cause or another refused, every save in the game's windows given
    /// one; and the Bank written at its forty slots (4.1). Only scratch folders.
    /// </summary>
    private static void SaveCauseChecks()
    {
        Console.WriteLine("\nwhy a character is saved (SaveCause), and the Bank at forty slots");
        string scratch = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "mordor-causes-" + Guid.NewGuid().ToString("N")[..8])).FullName;
        try
        {
            CharacterFiles.ForgetAll();
            // the table the owner approved on 2026-11-28, word for word
            Check("SaveCause: the approved causes, word for word, in the design's order", string.Join("|", SaveCause.All),
                  "fight won|monster killed|chest opened|chest teleport|item used|spell cast|stairs|chute|teleported|died|entered area|area reloaded|waited|command"
                  + "|equipped|items moved|body picked up|body dropped|companion let go|companion named|joined party|gave|party changed|party options"
                  + "|exit to main menu|entered dungeon|arrival in town|level up|store|morgue|raised|body delivered|rescued|exchange|guild|raised by"
                  + "|created|converted from 0.1|imported from the original|edited in Save Tool|compacted");

            var c = new Character { Name = "Cause", Guilds = { new GuildMembership { Guild = "Nomad", Level = 1 } } };
            string Refused(Action save)
            {
                try { save(); return "saved"; }
                catch (ArgumentException) { return "refused"; }
            }
            Check("a character save with no cause, an empty one, or one not in the list is refused, and nothing written",
                  $"{Refused(() => c.Save(scratch, null!))} {Refused(() => c.Save(scratch, ""))} {Refused(() => c.Save(scratch, "autosave"))} "
                  + $"{Refused(() => c.Save(scratch, "Fight Won"))} {Directory.Exists(new SaveFolder(scratch).CharactersDir)}",
                  "refused refused refused refused False");
            var party = new Party(c);
            Check("...and so is a party's (Party.SaveAll, TrySaveAll)",
                  $"{Refused(() => party.SaveAll(scratch, ""))} {Refused(() => party.TrySaveAll(scratch, "autosave"))}", "refused refused");
            c.Save(scratch, SaveCause.Created);
            c.Stats[1]++;
            c.Save(scratch, SaveCause.ItemUsed, "Tome of \"Intelligence\"");
            c.Save(scratch, SaveCause.Waited);   // nothing changed
            var read = LogReader.Read(File.ReadAllBytes(new SaveFolder(scratch).CharacterFile(c.Id!)), c.Id);
            Check("each save's cause and detail are its record's; a save that changes nothing adds none",
                  string.Join(" | ", read.Entries.Select(e => e.Cause + (e.Detail != null ? ": " + e.Detail : ""))), "created | item used: Tome of \"Intelligence\"");

            // every save the windows make says why: SaveChar, the city's Save and every Character.Save
            var unsaid = new List<string>();
            var call = new Regex(@"(?<!\w)(SaveChar|Save|SaveAll|TrySaveAll|SaveCharacter)\((?<args>[^;]*)\);");
            foreach (string file in new[] { "DungeonWindow.axaml.cs", "DungeonWindow.Mdi.cs", "DungeonWindow.Mods.cs", "CityWindow.axaml.cs", "CityWindow.Mdi.cs",
                                            "CityWindow.Services.cs", "CityWindow.Store.cs", "TitleWindow.axaml.cs", "CharacterCreationWindow.axaml.cs" })
            {
                string[] lines = PortSource("src/Mordor.App", file).Split('\n');
                for (int i = 0; i < lines.Length; i++)
                {
                    string code = lines[i].Trim();
                    if (code.StartsWith("//")) continue;
                    foreach (Match m in call.Matches(code))
                    {
                        string args = m.Groups["args"].Value;
                        // the world files' own saves take the saves folder alone; a character's always a cause
                        if (Regex.IsMatch(args, @"^\s*(SavesDir|saveDir|Saves\.DirFor\(_gameDir\)|_party\.Members|_gameDir)\s*\)*\s*$")) continue;
                        if (m.Groups[1].Value == "Save" && !args.Contains(',') && !args.Contains("SaveCause.")) { unsaid.Add($"{file}:{i + 1}"); continue; }
                        if (!args.Contains("SaveCause.") && !Regex.IsMatch(args, @"(^|,\s*)cause\b")) unsaid.Add($"{file}:{i + 1}");
                    }
                }
            }
            Check("every character save in the game's windows names its cause (SaveCause)", string.Join(", ", unsaid), "");

            // ---- the Bank at its forty slots, an empty one null (docs/design/SAVES-0.2.md 4.1) ----
            var b = new Character { Name = "Banker", Guilds = { new GuildMembership { Guild = "Nomad", Level = 1 } } };
            b.Bank.Add(new InventorySlot { ItemId = 5 });
            b.Bank.Add(new InventorySlot { ItemId = 7 });
            b.Bank.Add(new InventorySlot { ItemId = 9 });
            b.Bank[1] = new InventorySlot();   // the middle one taken out
            b.Bank[2] = new InventorySlot();   // and the last
            b.Save(scratch, SaveCause.Created);
            var state = LogReader.Read(File.ReadAllBytes(new SaveFolder(scratch).CharacterFile(b.Id!)), b.Id).State!;
            var bank = state["Bank"] as JArray;
            Check("the Bank is written at forty slots, an empty one null",
                  $"{bank?.Items.Count} {bank?.Items.Count(x => x is JNull)} {bank?.Items[0] is JObject}", "40 39 True");
            CharacterFiles.ForgetAll();
            var back = Character.Load(new SaveFolder(scratch).CharacterFile(b.Id!));
            Check("...and read back as the Bank held it, the empty slots at its end dropped",
                  string.Join(",", back.Bank.Select(s => s.ItemId)), "5");
            Check("...a 0.1 file's shorter Bank, its holes items of nought, reads the same",
                  string.Join(",", Character.ParseRaw("{\"Bank\":[{\"ItemId\":0},{\"ItemId\":3},{\"ItemId\":0}]}").Bank.Select(s => s.ItemId)), "0,3");
        }
        finally
        {
            CharacterFiles.ForgetAll();
            try { Directory.Delete(scratch, true); } catch { }
        }
    }
}
