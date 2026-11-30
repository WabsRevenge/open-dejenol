using OpenDejenol.SaveTool;
using System.IO.Compression;
using Mordor.Core;
using Mordor.Core.Storage;
using Mordor.Core.Storage.Binary;
using Mordor.Core.Storage.Tool;
using OpenDejenol.SaveTool.Cli;
using static SaveToolCheck.Checks;

namespace SaveToolCheck;

/// <summary>
/// odj-save (docs/GAME_EDITOR.md; docs/design/SAVES-0.2.md 10.3), run in this process through
/// <see cref="OdjSave.Run"/>: check on both 0.1 fixtures and on 0.2 worlds, inspect on files the codecs
/// wrote (whole, damaged, too new), history on logs the character log wrote (whole, from a seq,
/// corrupted), convert's preflight, its refusals and its plug, and every exit code.
/// </summary>
internal static class CliChecks
{
    private static (int Code, string Out, string Err) Odj(params string[] args)
    {
        var o = new StringWriter();
        var e = new StringWriter();
        int code = OdjSave.Run(args, o, e);
        return (code, o.ToString().Replace("\r\n", "\n"), e.ToString().Replace("\r\n", "\n"));
    }

    /// <summary>odj-save as its own process (the copy beside this program), with nothing of this process's tables read.</summary>
    private static (int Code, string Out, string Err) OdjProcess(params string[] args)
    {
        var psi = new System.Diagnostics.ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "odj-save.exe" : "odj-save"))
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
        };
        foreach (string a in args) psi.ArgumentList.Add(a);
        using var p = System.Diagnostics.Process.Start(psi)!;
        var err = p.StandardError.ReadToEndAsync();
        string output = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return (p.ExitCode, output.Replace("\r\n", "\n"), err.Result.Replace("\r\n", "\n"));
    }

    public static void Run(string scratch)
    {
        Section("odj-save: check, inspect, history and convert, with their exit codes (OpenDejenol.SaveTool.Cli)");
        string game = Game(scratch);
        string z18 = At("tests", "fixtures", "saves-0.1.8.zip"), z17 = At("tests", "fixtures", "saves-0.1.7.zip");
        string hash18 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(z18)));

        var v = Odj("--version");
        Check("--version: the game's version", (v.Code, v.Out.Trim()), (0, "odj-save " + OdjSave.Version));
        True("...which is the version in Mordor.App.csproj", File.ReadAllText(At("src", "Mordor.App", "Mordor.App.csproj")).Contains($"<Version>{OdjSave.Version}</Version>"), OdjSave.Version);
        Check("no command: the usage, exit 2", Odj().Code, OdjSave.SourceUnreadable);
        Check("an unknown command: exit 2", Odj("frobnicate").Code, OdjSave.SourceUnreadable);

        // ---- check
        var c18 = Odj("check", z18, "--game", game);
        Check("check on the 0.1.8 fixture: problems found, exit 1", c18.Code, OdjSave.ProblemsFound);
        foreach (string file in new[] { "Bob.json", "bob.json", "Sara.json", "Abcdefghijklmnopqrstuvwxyzabcde.json" })
            True($"...names {file} as needing a rename", c18.Out.Split('\n').Any(l => l.Contains("PROBLEM") && l.Contains("names") && l.Contains(file)), c18.Out);
        True("...the character in kaizen.json, which the conversion keeps as its 0.1 file", c18.Out.Split('\n').Any(l => l.Contains("PROBLEM") && l.Contains("files") && l.Contains("kaizen.json") && l.Contains("kept as its 0.1 file")), c18.Out);
        True("...Broken.json, which does not read", c18.Out.Split('\n').Any(l => l.Contains("PROBLEM") && l.Contains("Broken.json")), c18.Out);
        True("...and not Aldric, who is fine", !c18.Out.Split('\n').Any(l => l.Contains("PROBLEM") && l.Contains("Aldric.json")), c18.Out);
        Check("...and the zip is untouched by it", Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(z18))), hash18);
        var c17 = Odj("check", z17, "--game", game);
        Check("check on the 0.1.7 fixture (no hard cases): no problems, exit 0", c17.Code, OdjSave.Done);
        if (c17.Code != OdjSave.Done) Note(c17.Out);

        var tw = TestWorld.Make(Path.Combine(scratch, "cli-world"));
        var c02 = Odj("check", tw.Dir);
        Check("check on a 0.2 world with problems: exit 1", c02.Code, OdjSave.ProblemsFound);
        True("...the corrupted log among them", c02.Out.Contains("corrupted") && c02.Out.Contains(tw.Id("Gone")), c02.Out);
        True("...and it took no lock", !File.Exists(new SaveFolder(tw.Dir).LockFile));
        string clean = Path.Combine(scratch, "clean-world");
        Directory.CreateDirectory(Path.Combine(clean, SaveFolder.CharactersName));
        Directory.CreateDirectory(Path.Combine(clean, SaveFolder.WorldName));
        File.Copy(Path.Combine(tw.Dir, SaveFolder.FormatName), Path.Combine(clean, SaveFolder.FormatName));
        File.Copy(tw.LogPath("Aldric"), Path.Combine(clean, SaveFolder.CharactersName, Path.GetFileName(tw.LogPath("Aldric"))));
        File.Copy(tw.LogPath("Brenna"), Path.Combine(clean, SaveFolder.CharactersName, Path.GetFileName(tw.LogPath("Brenna"))));
        File.WriteAllBytes(new SaveFolder(clean).RosterFile, RosterCodec.Encode(new List<string?> { tw.Id("Aldric"), null, tw.Id("Brenna") }));
        File.WriteAllBytes(new SaveFolder(clean).PartiesFile, PartiesCodec.Encode(new SortedDictionary<string, List<string>>(StringComparer.Ordinal) { [tw.Id("Aldric")] = new() { tw.Id("Brenna") } }));
        var cc = Odj("check", clean);
        Check("check on a clean 0.2 world: exit 0", cc.Code, OdjSave.Done);
        if (cc.Code != 0) Note(cc.Out);
        string cleanZip = Path.Combine(scratch, "clean-world.zip");
        ZipFile.CreateFromDirectory(clean, cleanZip);
        Check("...and on a zip of it: exit 0", Odj("check", cleanZip).Code, OdjSave.Done);
        File.WriteAllBytes(new SaveFolder(clean).RosterFile, RosterCodec.Encode(new List<string?> { tw.Id("Aldric"), "zzzzzzzzzzzz" }));
        var cr = Odj("check", clean);
        Check("a roster slot naming nobody: exit 1", cr.Code, OdjSave.ProblemsFound);
        True("...said as a reference problem", cr.Out.Contains("references") && cr.Out.Contains("zzzzzzzzzzzz"), cr.Out);
        Check("check on nothing there: exit 2", Odj("check", Path.Combine(scratch, "no-such")).Code, OdjSave.SourceUnreadable);
        string newer = Path.Combine(scratch, "newer-world");
        Directory.CreateDirectory(newer);
        File.WriteAllText(Path.Combine(newer, SaveFolder.FormatName), "{\"Format\":3,\"WrittenBy\":\"0.9.0\"}");
        Check("check on a newer version's world: exit 1, said", Odj("check", newer).Code, OdjSave.ProblemsFound);

        // ---- inspect
        var f = new SaveFolder(tw.Dir);
        var roster = Odj("inspect", f.RosterFile);
        Check("inspect the roster the codec wrote: exit 0", roster.Code, OdjSave.Done);
        True("...its header: kind 1 (Roster), version 1", roster.Out.Contains("kind 1 (Roster), kind version 1"), roster.Out);
        True("...its sections", roster.Out.Contains("section 1 version 1"), roster.Out);
        True("...and its slots decoded, ids and the blank", roster.Out.Contains($"slot 1: {tw.Id("Aldric")}") && roster.Out.Contains("slot 10: (blank)"), roster.Out);
        var gmOut = Odj("inspect", f.GuildmastersFile);
        True("inspect the guildmasters: the holder's id and name", gmOut.Code == 0 && gmOut.Out.Contains($"guild 0: {tw.Id("Aldric")} \"Aldric\" level 12"), gmOut.Out);
        var recOut = Odj("inspect", f.RecordsFile);
        True("inspect the Hall of Records: each record's holder", recOut.Code == 0 && recOut.Out.Contains("record 0 (Strength): 18 by \"Aldric\" on day 3"), recOut.Out);
        var map = new SharedMap();
        map.Merge(3, new[] { (2, 2), (3, 2), (5, 5) }, 30);
        string level = Path.Combine(scratch, "03.bin");
        File.WriteAllBytes(level, AutomapLevelCodec.Encode(map, 3, 30, 30));
        var lv = Odj("inspect", level);
        True("inspect an automap level: its size and squares, the level from the file's name", lv.Code == 0 && lv.Out.Contains("level 3: 30 by 30") && lv.Out.Contains("explored squares: 3"), lv.Out);
        byte[] damaged = File.ReadAllBytes(f.RosterFile);
        damaged[^1] ^= 0x01;
        string bad = Path.Combine(scratch, "damaged.bin");
        File.WriteAllBytes(bad, damaged);
        var d = Odj("inspect", bad);
        Check("inspect a damaged file: exit 2", d.Code, OdjSave.SourceUnreadable);
        True("...saying why (its checksum)", d.Err.Contains("BadChecksum"), d.Err);
        string tooNew = Path.Combine(scratch, "too-new.bin");
        File.WriteAllBytes(tooNew, new ContainerWriter(SaveKind.Roster, 99).Section(1, 1, w => w.Count(0)).ToArray());
        var tn = Odj("inspect", tooNew);
        True("inspect a newer version's file: its header shown, exit 2", tn.Code == OdjSave.SourceUnreadable && tn.Out.Contains("kind version 99") && tn.Out.Contains("not by this version"), tn.Out + tn.Err);
        Check("inspect a file that is not there: exit 2", Odj("inspect", Path.Combine(scratch, "none.bin")).Code, OdjSave.SourceUnreadable);
        Check("inspect a character log (not a binary file): exit 2", Odj("inspect", tw.LogPath("Aldric")).Code, OdjSave.SourceUnreadable);

        // ---- history
        var h = Odj("history", tw.LogPath("Aldric"));
        Check("history of a log the character log wrote: exit 0", h.Code, OdjSave.Done);
        True("...every record, seq 0 to 4", Enumerable.Range(0, 5).All(s => h.Out.Contains($"seq {s} ")), h.Out);
        True("...with cause and detail", h.Out.Contains("item used (Tome of Intelligence)"), h.Out);
        True("...and each change, old and new", h.Out.Contains("Stats[Int]: 11 -> 12") && h.Out.Contains("GoldOnHand: 500 -> 742.5"), h.Out);
        var hf = Odj("history", tw.Id("Aldric"), "--world", tw.Dir, "--from", "3");
        True("history by id in a world, --from 3: seq 3 and 4 only", hf.Code == 0 && hf.Out.Contains("seq 3 ") && hf.Out.Contains("seq 4 ") && !hf.Out.Contains("seq 2 "), hf.Out);
        var hz = Odj("history", tw.Id("Aldric"), "--world", cleanZip);
        Check("history by id in a zip of a world: exit 0", hz.Code, OdjSave.Done);
        var hg = Odj("history", tw.LogPath("Gone"));
        Check("history of a corrupted log: exit 1", hg.Code, OdjSave.ProblemsFound);
        True("...the record before the bad one, and where it broke", hg.Out.Contains("seq 0 ") && hg.Out.Contains("CORRUPTED at line 2"), hg.Out);
        Check("history of no such file: exit 2", Odj("history", Path.Combine(scratch, "zzzzzzzzzzzz.jsonl")).Code, OdjSave.SourceUnreadable);
        Check("history of an id a world has not: exit 2", Odj("history", "zzzzzzzzzzzz", "--world", tw.Dir).Code, OdjSave.SourceUnreadable);

        // ---- convert: every direction of 10.3 on the fixtures, each into a new folder, each read back
        string dest = Path.Combine(scratch, "converted");
        var cv = Odj("convert", "--to", "0.2", z18, dest, "--game", game, "--report", Path.Combine(scratch, "report.json"));
        Check("convert the 0.1.8 fixture to 0.2: renames needed, exit 3", cv.Code, OdjSave.RenamesNeeded);
        True("...listing Bob.json and bob.json, both", cv.Out.Contains("Bob.json") && cv.Out.Contains("bob.json"), cv.Out);
        Check("...and nothing written", Directory.Exists(dest), false);
        True("...the report says so", File.ReadAllText(Path.Combine(scratch, "report.json")).Contains("\"RenamesNeeded\""));
        var world18 = V01Reader.Read(z18);
        var needing = V01Preflight.Build(world18, null).NeedingRename.Select(c => c.FileName).ToList();
        var renames = needing.Select((file, i) => $"{file}=Renamed{i}").ToList();
        var args = new List<string> { "convert", "--to", "0.2", z18, dest, "--game", game };
        foreach (string r in renames) { args.Add("--rename"); args.Add(r); }
        var clash = new List<string>(args) { "--rename", $"{needing[0]}=Aldric" };
        Check("a new name that is another's ignoring case: still exit 3", Odj(clash.ToArray()).Code, OdjSave.RenamesNeeded);
        var badName = new List<string>(args) { "--rename", $"{needing[0]}=Al|dric" };
        var bn = Odj(badName.ToArray());
        True("a new name the rules refuse: exit 3, with the game's box", bn.Code == OdjSave.RenamesNeeded && bn.Out.Contains(NameRules.Box(NameProblem.Bar).Text), bn.Out);
        Check("a --rename for no character: exit 3", Odj(new List<string>(args) { "--rename", "Nobody.json=X" }.ToArray()).Code, OdjSave.RenamesNeeded);
        Check("...and still nothing written", Directory.Exists(dest), false);
        var cn = Odj(args.ToArray());
        Check("...every one given a new name: converted by step 7's converter, exit 0", cn.Code, OdjSave.Done);
        var back18 = V02Reader.Read(dest);
        var names18 = back18.Characters.Where(c => c.Character != null).Select(c => c.Character!.Name).ToList();
        True("...a 0.2 world, read back: the new names in it, the old ones not, every first line \"converted from 0.1\"",
             Converter.Survey(dest) == SavesState.World && needing.Select((_, i) => $"Renamed{i}").All(names18.Contains) && !names18.Contains("bob")
             && Directory.GetFiles(new SaveFolder(dest).CharactersDir, "*.jsonl").All(f => File.ReadLines(f).First().Contains("\"cause\":\"converted from 0.1\"")),
             string.Join(", ", names18));
        True("...the marker says where it came from", File.ReadAllText(new SaveFolder(dest).FormatFile).Contains("\"ConvertedFrom\":{\"Kind\":\"0.1\""), File.ReadAllText(new SaveFolder(dest).FormatFile));
        Check("...and the tool opens it as a 0.2 world, none needing a name, kaizen (whose file was the mod's) kept as its 0.1 file, to upgrade", ((Func<string>)(() => { using var w = ToolWorld.Open(dest, ApiChecks.Options(readOnly: true)); return $"{w.Kind} {string.Join(",", w.Characters.Where(c => c.Status != ToolCharacterStatus.Ok).Select(c => $"{c.Name}:{c.StatusText}:{c.Id}"))}"; }))(), "V02 kaizen:v0.1:kaizen.json");

        string v17 = Path.Combine(scratch, "converted-17");
        Check("convert the 0.1.7 fixture (nothing to rename) to 0.2: exit 0", Odj("convert", "--to", "0.2", z17, v17, "--game", game).Code, OdjSave.Done);
        Check("convert a 0.2 world to 0.2: exit 2", Odj("convert", "--to", "0.2", v17, Path.Combine(scratch, "x")).Code, OdjSave.SourceUnreadable);

        // 0.2 to 0.1 (step 11's V01Writer)
        string back01 = Path.Combine(scratch, "back-to-0.1");
        var to01 = Odj("convert", "--to", "0.1", v17, back01);
        Check("convert a 0.2 world to 0.1: exit 0", to01.Code, OdjSave.Done);
        Check("...a 0.1 folder the 0.1 reader reads, with the 0.2 world's characters",
              $"{new SaveFolder(back01).Detect()} {V01Reader.Read(back01).Characters.Count(c => c.Character != null)}",
              $"V01 {V02Reader.Read(v17).Characters.Count(c => c.Character != null)}");
        var twins = Odj("convert", "--to", "0.1", tw.Dir, Path.Combine(scratch, "twins-0.1"));
        True("a 0.2 world whose Bob and BOB would share a 0.1 file: exit 3, listed by id", twins.Code == OdjSave.RenamesNeeded && twins.Out.Contains(tw.Id("Bob")) && twins.Out.Contains(tw.Id("BOB")), twins.Out);

        // 0.2 to the original (step 11's OriginalWriter): said not yet tried in the original game itself
        string orig = Path.Combine(scratch, "to-original");
        Check("convert a 0.2 world to the original without the game folder: exit 2", Odj("convert", "--to", "original", v17, orig).Code, OdjSave.SourceUnreadable);
        var toOrig = Odj("convert", "--to", "original", v17, orig, "--game", game);
        Check("...with it: exit 0", toOrig.Code, OdjSave.Done);
        True("...with the warning that the original game has not tried it yet", toOrig.Out.Contains("WARNING: " + BuiltInConverters.OriginalUnverified), toOrig.Out);
        True("...ten DATA files, MDATA4 among them", File.Exists(Path.Combine(orig, "MDATA4.MDR")) && Directory.GetFiles(orig).Length == 10, string.Join(" ", Directory.GetFiles(orig).Select(Path.GetFileName)));
        // a fresh odj-save, as a player runs it, has not read MDATA1 yet: out of 0.2 it must read the races
        // from --game, or every character fails to read and is left out with only a note (found 2026-11-29)
        foreach (string to in new[] { "original", "0.1" })
        {
            string fresh = Path.Combine(scratch, "fresh-process-to-" + to);
            var run = OdjProcess("convert", "--to", to, v17, fresh, "--game", game);
            True($"a fresh odj-save process, 0.2 to {to}: exit 0, no character left out", run.Code == OdjSave.Done && !run.Out.Contains("is not written"), run.Out + run.Err);
        }
        int origChars = OriginalReader.Read(orig, OriginalTables.FromGameFolder(game)).Characters.Count(c => c.Character != null);
        Check("...MDATA4 holds every character of the 0.2 world", origChars, V02Reader.Read(v17).Characters.Count(c => c.Character != null));

        // the original's DATA to 0.2 and to 0.1 (OriginalReader, then step 7's and step 11's writers)
        string data = Path.Combine(scratch, "original-data");
        ZipFile.ExtractToDirectory(At("tests", "fixtures", "original-data.zip"), data);
        string dataHash = string.Join(",", Directory.GetFiles(data).Order(StringComparer.Ordinal).Select(f => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(f)))));
        string fromOrig = Path.Combine(scratch, "from-original");
        var oc = Odj("convert", "--to", "0.2", data, fromOrig, "--game", game);
        True("convert the original's DATA to 0.2: Bob and bob need a new name, exit 3, by their records", oc.Code == OdjSave.RenamesNeeded && oc.Out.Contains("MDATA4.MDR record"), oc.Out);
        var needOrig = WorldConverters.Find(SaveForms.Original, SaveForms.V02)!.Convert(new ConvertRequest
        {
            From = SaveForms.Original, To = SaveForms.V02, Source = data, Destination = fromOrig, GameDir = game,
        }).Renames.Select(n => n.Key).ToList();
        var oargs = new List<string> { "convert", "--to", "0.2", data, fromOrig, "--game", game };
        for (int i = 0; i < needOrig.Count; i++) { oargs.Add("--rename"); oargs.Add($"{needOrig[i]}=Orig{i}"); }
        Check("...each given a new name: exit 0", Odj(oargs.ToArray()).Code, OdjSave.Done);
        True("...a 0.2 world, every first line \"imported from the original\", the marker saying so",
             Converter.Survey(fromOrig) == SavesState.World
             && Directory.GetFiles(new SaveFolder(fromOrig).CharactersDir).All(f => File.ReadLines(f).First().Contains("\"cause\":\"imported from the original\""))
             && File.ReadAllText(new SaveFolder(fromOrig).FormatFile).Contains("\"Kind\":\"original\""), File.ReadAllText(new SaveFolder(fromOrig).FormatFile));
        string origTo01 = Path.Combine(scratch, "original-to-0.1");
        var o01args = new List<string>(oargs) { [2] = "0.1", [4] = origTo01 };
        var o01 = Odj(o01args.ToArray());
        Check("convert the original's DATA to 0.1, with the same renames: exit 0, a 0.1 folder", $"{o01.Code} {new SaveFolder(origTo01).Detect()}", $"{OdjSave.Done} V01");
        Check("the original's DATA is untouched by all of it", string.Join(",", Directory.GetFiles(data).Order(StringComparer.Ordinal).Select(f => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(f))))), dataHash);
        Check("no direction answers the old \"not in this build\" exit 5: every one of 10.3 is registered",
              string.Join(" ", new[] { (SaveForms.V01, SaveForms.V02), (SaveForms.Original, SaveForms.V02), (SaveForms.V02, SaveForms.V01), (SaveForms.V02, SaveForms.Original), (SaveForms.Original, SaveForms.V01) }
                  .Where(p => WorldConverters.Find(p.Item1, p.Item2) == null)), "");

        Directory.CreateDirectory(dest + "-full");
        File.WriteAllText(Path.Combine(dest + "-full", "theirs.txt"), "");
        Check("convert into a folder that is not empty: exit 2, before anything is read", Odj("convert", "--to", "0.2", z17, dest + "-full", "--game", game).Code, OdjSave.SourceUnreadable);
        Check("convert from nothing there: exit 2", Odj("convert", "--to", "0.2", Path.Combine(scratch, "no-such"), Path.Combine(scratch, "y")).Code, OdjSave.SourceUnreadable);
        Check("convert --to something else: exit 2", Odj("convert", "--to", "0.3", z17, Path.Combine(scratch, "y")).Code, OdjSave.SourceUnreadable);

        // the plug: a converter registered for the direction is what convert runs, and its outcome is the exit code
        string fakeDest = Path.Combine(scratch, "fake");
        var fake = new FakeConverter();
        WorldConverters.Register(fake);
        try
        {
            fake.Answer = ConvertStatus.Done;
            var ok = Odj("convert", "--to", "0.2", z17, fakeDest, "--game", game);
            Check("a registered converter runs in the direction's place: its Done is exit 0", ok.Code, OdjSave.Done);
            Check("...given the source, the destination and the game", (fake.Last?.Source, fake.Last?.Destination, fake.Last?.GameDir), ((string?)z17, (string?)fakeDest, (string?)game));
            fake.Answer = ConvertStatus.OutputDidNotVerify;
            Check("...its OutputDidNotVerify is exit 4", Odj("convert", "--to", "0.2", z17, fakeDest, "--game", game).Code, OdjSave.OutputDidNotVerify);
            fake.Answer = ConvertStatus.RenamesNeeded;
            Check("...its RenamesNeeded is exit 3", Odj("convert", "--to", "0.2", z17, fakeDest, "--game", game).Code, OdjSave.RenamesNeeded);
            var fargs = new List<string>(args) { [4] = fakeDest };
            Check("...and the renames given reach it", Odj(fargs.ToArray()).Code == OdjSave.RenamesNeeded && fake.Last?.Renames.Count == renames.Count, true);
        }
        finally { WorldConverters.Reset(SaveForms.V01, SaveForms.V02); }
        True("...and the built-in one is back after", WorldConverters.Find(SaveForms.V01, SaveForms.V02) is not FakeConverter);
        Check("the 0.1.8 fixture is untouched by all of it", Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(z18))), hash18);
    }

    private sealed class FakeConverter : IWorldConverter
    {
        public string From => SaveForms.V01;
        public string To => SaveForms.V02;
        public ConvertStatus Answer { get; set; }
        public ConvertRequest? Last { get; private set; }

        public ConvertOutcome Convert(ConvertRequest request)
        {
            Last = request;
            return new ConvertOutcome { Status = Answer, Report = new[] { "the fake converter ran" } };
        }
    }
}
