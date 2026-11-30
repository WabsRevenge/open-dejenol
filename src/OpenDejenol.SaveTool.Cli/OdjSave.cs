using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Mordor.Core;
using Mordor.Core.Storage;
using Mordor.Core.Storage.Binary;
using Mordor.Core.Storage.Log;
using Mordor.Core.Storage.Tool;

namespace OpenDejenol.SaveTool.Cli;

/// <summary>
/// <c>odj-save</c> (docs/GAME_EDITOR.md; docs/design/SAVES-0.2.md 10.3). Every command reads its source
/// and never writes it; <c>convert</c> writes only into an empty folder or a new zip.
/// </summary>
public static class OdjSave
{
    /// <summary>The exit codes (10.3).</summary>
    public const int Done = 0, ProblemsFound = 1, SourceUnreadable = 2, RenamesNeeded = 3, OutputDidNotVerify = 4;

    public static string Version =>
        typeof(OdjSave).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? typeof(OdjSave).Assembly.GetName().Version?.ToString() ?? "";

    public const string Usage =
        "odj-save: OpenDejenol's saves converter, checker and inspector (docs/GAME_EDITOR.md)\n"
        + "\n"
        + "  odj-save convert --to 0.2|0.1|original <source> <dest> [--game <game folder>]\n"
        + "                   [--rename <id, 0.1 file or MDATA4.MDR record N>=<name> ...] [--report <report.json>]\n"
        + "      source: a 0.1 folder or zip, a 0.2 world (folder or zip), or the original's DATA folder;\n"
        + "      --game: the Mordor folder (0.1's races and guilds, the original's items and monsters)\n"
        + "  odj-save check <folder|zip> [--game <game folder>]\n"
        + "  odj-save inspect <file.bin>\n"
        + "  odj-save history <id.jsonl | id> [--world <folder|zip>] [--from <seq>]\n"
        + "  odj-save --version\n"
        + "\n"
        + "exit codes: 0 done, 1 problems found, 2 source unreadable (or the command could not start),\n"
        + "            3 renames needed, 4 the output did not verify\n";

    public static int Run(string[] args, TextWriter o, TextWriter e)
    {
        try
        {
            if (args.Length == 0 || args[0] is "help" or "--help" or "-h" or "/?") { o.Write(Usage); return args.Length == 0 ? SourceUnreadable : Done; }
            if (args[0] == "--version") { o.WriteLine($"odj-save {Version}"); return Done; }
            var rest = args[1..];
            return args[0] switch
            {
                "check" => Check(rest, o, e),
                "inspect" => Inspect(rest, o, e),
                "history" => History(rest, o, e),
                "convert" => Convert(rest, o, e),
                _ => Fail(e, $"no command \"{args[0]}\"\n\n" + Usage),
            };
        }
        catch (ArgumentException x) { return Fail(e, x.Message + "\n\n" + Usage); }
    }

    private static int Fail(TextWriter e, string why, int code = SourceUnreadable)
    {
        e.WriteLine("odj-save: " + why.TrimEnd());
        return code;
    }

    /// <summary>The arguments: positionals in order, and each --option's values (an option may be given more than once).</summary>
    private sealed class Args
    {
        public List<string> Positional { get; } = new();
        public Dictionary<string, List<string>> Options { get; } = new(StringComparer.Ordinal);

        public static Args Parse(string[] args, params string[] withValue)
        {
            var a = new Args();
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i].StartsWith("--", StringComparison.Ordinal))
                {
                    if (!withValue.Contains(args[i])) throw new ArgumentException($"no option {args[i]} here");
                    if (i + 1 >= args.Length) throw new ArgumentException($"{args[i]} needs a value");
                    if (!a.Options.TryGetValue(args[i], out var list)) a.Options[args[i]] = list = new List<string>();
                    list.Add(args[++i]);
                }
                else a.Positional.Add(args[i]);
            }
            return a;
        }

        public string? One(string option) => Options.TryGetValue(option, out var l) ? l[^1] : null;
        public IReadOnlyList<string> All(string option) => Options.TryGetValue(option, out var l) ? l : Array.Empty<string>();
    }

    // ------------------------------------------------------------------ check

    private static int Check(string[] args, TextWriter o, TextWriter e)
    {
        var a = Args.Parse(args, "--game");
        if (a.Positional.Count != 1) throw new ArgumentException("check takes one folder or zip");
        string source = a.Positional[0];
        if (!Directory.Exists(source) && !File.Exists(source)) return Fail(e, $"there is no folder or zip at {source}");
        ToolWorld world;
        try { world = ToolWorld.Open(source, new ToolOptions { ReadOnly = true, GameDir = a.One("--game"), FindGameDir = FindGame }); }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException or InvalidDataException)
        { return Fail(e, $"{source} could not be read: {x.Message}"); }
        using (world)
        {
            var report = world.Check();
            if (report.Unreadable != null) return Fail(e, $"{source} could not be read: {report.Unreadable}");
            o.WriteLine($"{source}: {KindText(report.Kind)}, {report.Characters} character file{(report.Characters == 1 ? "" : "s")}");
            foreach (var c in world.Characters)
                o.WriteLine($"  {c.Id,-12}  {c.StatusText,-13}  {c.Name}");
            foreach (var f in report.Findings) o.WriteLine("  " + f);
            o.WriteLine(report.HasProblems ? $"{report.Problems} problem{(report.Problems == 1 ? "" : "s")} found" : "no problems found");
            return report.HasProblems ? ProblemsFound : Done;
        }
    }

    private static string KindText(WorldKind k) => k switch
    {
        WorldKind.V02 => "a 0.2 world",
        WorldKind.V01 => "0.1 saves",
        WorldKind.TooNew => "a newer version's saves",
        _ => "no world",
    };

    /// <summary>The game folder for a 0.1 source's MDATA1 when no --game is given: the one the game itself would find. Asked only for a 0.1 source.</summary>
    private static string? FindGame()
    {
        try { return GameFolder.Resolve().Found?.Dir; }
        catch { return null; }
    }

    // ------------------------------------------------------------------ inspect

    private static int Inspect(string[] args, TextWriter o, TextWriter e)
    {
        var a = Args.Parse(args);
        if (a.Positional.Count != 1) throw new ArgumentException("inspect takes one file");
        string path = a.Positional[0];
        byte[] bytes;
        try { bytes = File.ReadAllBytes(path); }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { return Fail(e, $"{path} could not be read: {x.Message}"); }
        o.WriteLine($"{path}: {bytes.Length} bytes");
        try
        {
            var lines = BinInspector.Describe(bytes, path);
            foreach (string l in lines) o.WriteLine("  " + l);
            return lines.Any(l => l.StartsWith("decoded: not by this version", StringComparison.Ordinal)) ? SourceUnreadable : Done;
        }
        catch (SaveFileDamagedException x) { return Fail(e, $"{path} is damaged: {x.Message}"); }
    }

    // ------------------------------------------------------------------ history

    private static int History(string[] args, TextWriter o, TextWriter e)
    {
        var a = Args.Parse(args, "--world", "--from");
        if (a.Positional.Count != 1) throw new ArgumentException("history takes one log file, or one id with --world");
        long from = 0;
        if (a.One("--from") is string f && !long.TryParse(f, NumberStyles.None, CultureInfo.InvariantCulture, out from))
            throw new ArgumentException($"--from takes a seq, not \"{f}\"");
        string what = a.Positional[0];
        byte[] bytes;
        string id;
        if (a.One("--world") is string worldPath)
        {
            id = what.EndsWith(CharacterLog.Extension, StringComparison.Ordinal) ? Path.GetFileNameWithoutExtension(what) : what;
            WorldSnapshot snap;
            try { snap = WorldSnapshot.Load(worldPath); }
            catch (Exception x) when (x is IOException or UnauthorizedAccessException or InvalidDataException) { return Fail(e, $"{worldPath} could not be read: {x.Message}"); }
            if (!snap.Files.TryGetValue($"{SaveFolder.CharactersName}/{id}{CharacterLog.Extension}", out bytes!))
                return Fail(e, $"{worldPath} has no character {id} (characters/{id}{CharacterLog.Extension})");
        }
        else
        {
            string path = File.Exists(what) || what.EndsWith(CharacterLog.Extension, StringComparison.Ordinal) ? what : what + CharacterLog.Extension;
            try { bytes = File.ReadAllBytes(path); }
            catch (Exception x) when (x is IOException or UnauthorizedAccessException) { return Fail(e, $"{path} could not be read: {x.Message}"); }
            id = CharacterLog.IdOfPath(path);
        }
        var h = CharacterHistory.Read(bytes, id);
        o.WriteLine($"character {id}: {h.Records.Count} record{(h.Records.Count == 1 ? "" : "s")}"
                    + (h.Records.Count > 0 ? $", now \"{(h.Records[^1].State["Name"] as JString)?.Value}\"" : ""));
        foreach (string l in h.Lines(from)) o.WriteLine("  " + l);
        return h.Ok ? Done : ProblemsFound;
    }

    // ------------------------------------------------------------------ convert

    private static int Convert(string[] args, TextWriter o, TextWriter e)
    {
        var a = Args.Parse(args, "--to", "--game", "--rename", "--report");
        string to = a.One("--to") ?? throw new ArgumentException("convert needs --to 0.2, 0.1 or original");
        if (!SaveForms.All.Contains(to)) throw new ArgumentException($"--to takes 0.2, 0.1 or original, not \"{to}\"");
        if (a.Positional.Count != 2) throw new ArgumentException("convert takes a source and a destination");
        string source = a.Positional[0], dest = a.Positional[1];
        var renames = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string r in a.All("--rename"))
        {
            int eq = r.IndexOf('=');
            if (eq <= 0) throw new ArgumentException($"--rename takes <id or 0.1 file>=<name>, not \"{r}\"");
            renames[r[..eq]] = r[(eq + 1)..];
        }
        string? reportPath = a.One("--report");

        if (!Directory.Exists(source) && !File.Exists(source)) return Fail(e, $"there is no folder or zip at {source}");
        if (File.Exists(dest) || (Directory.Exists(dest) && Directory.EnumerateFileSystemEntries(dest).Any()))
            return Fail(e, $"{dest} is not empty: a conversion writes into an empty folder or a new zip, never over anything");

        string? game = a.One("--game");
        string from;
        V01Preflight? pre = null;
        ToolWorld world;
        try { world = ToolWorld.Open(source, new ToolOptions { ReadOnly = true, GameDir = game, FindGameDir = FindGame }); }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException or InvalidDataException)
        { return Fail(e, $"{source} could not be read: {x.Message}"); }
        using (world)
        {
            switch (world.Kind)
            {
                case WorldKind.V01:
                    from = SaveForms.V01;
                    if (world.V01 == null) return Fail(e, $"{source} could not be read: {world.V01Error}");
                    pre = V01Preflight.Build(world.V01, renames);
                    break;
                case WorldKind.V02: from = SaveForms.V02; break;
                case WorldKind.Original: from = SaveForms.Original; break;
                case WorldKind.TooNew: return Fail(e, $"{source} was written by a newer OpenDejenol ({world.WrittenBy})");
                default:
                    return Fail(e, $"{source} holds no saves this version knows");
            }
        }
        if (from == to) return Fail(e, $"{source} is {from} already");

        if (pre != null)
        {
            o.WriteLine($"{source}: 0.1 saves, {pre.Characters.Count} character file{(pre.Characters.Count == 1 ? "" : "s")}");
            foreach (var c in pre.Characters)
                o.WriteLine($"  {c.FileName,-24}  {ToolCharacter.Words(c.Status),-13}  {c.Name}{(c.NewName != c.Name ? " -> " + c.NewName : "")}"
                            + (c.Reasons.Count > 0 ? "  (" + string.Join("; ", c.Reasons) + ")" : ""));
            foreach (string k in pre.UnknownKeys) o.WriteLine($"  --rename {k}=...: no character has that file name or id");
            var needed = pre.NeedingRename.ToList();
            if (needed.Count > 0 || pre.UnknownKeys.Count > 0)
            {
                o.WriteLine($"{needed.Count} character{(needed.Count == 1 ? " needs" : "s need")} a new name for the converted copy: "
                            + "give each one with --rename <0.1 file>=<name>");
                Report(reportPath, ConvertStatus.RenamesNeeded, needed.Select(n => new NeededRename(n.FileName, n.Name, string.Join("; ", n.Reasons))).ToList(), null, null);
                return RenamesNeeded;
            }
        }

        var converter = WorldConverters.Find(from, to);
        if (converter == null) return Fail(e, $"there is no conversion from {from} to {to}");
        // the original's DATA written by the port reads back in the port; the original game itself has not had it yet
        if (to == SaveForms.Original) o.WriteLine("WARNING: " + BuiltInConverters.OriginalUnverified);
        var outcome = converter.Convert(new ConvertRequest
        {
            From = from, To = to, Source = source, Destination = dest, GameDir = game, Renames = renames, By = "odj-save " + Version,
        });
        foreach (string l in outcome.Report) o.WriteLine("  " + l);
        foreach (var n in outcome.Renames) o.WriteLine($"  needs a new name: {n.Key} \"{n.Name}\": {n.Why}");
        if (outcome.Error != null) e.WriteLine("odj-save: " + outcome.Error);
        Report(reportPath, outcome.Status, outcome.Renames, outcome.Report, outcome.Error);
        return (int)outcome.Status;
    }

    private static void Report(string? path, ConvertStatus status, IReadOnlyList<NeededRename>? renames, IReadOnlyList<string>? lines, string? error)
    {
        if (path == null) return;
        var doc = new
        {
            status = status.ToString(),
            exitCode = (int)status,
            renamesNeeded = (renames ?? Array.Empty<NeededRename>()).Select(r => new { key = r.Key, name = r.Name, why = r.Why }),
            report = lines ?? Array.Empty<string>(),
            error,
            by = "odj-save " + Version,
        };
        File.WriteAllText(path, JsonSerializer.Serialize(doc, new JsonSerializerOptions { WriteIndented = true }));
    }
}
