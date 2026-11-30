using System.Text.Json;
using Mordor.Core;
using Mordor.Core.Storage;
using Mordor.Core.Storage.Log;
using Mordor.Core.Storage.Tool;
using static SaveToolCheck.Checks;

namespace SaveToolCheck;

/// <summary>
/// The editor on compacted logs (docs/SAVE_TOOL.md, "The checks"; docs/design/SAVES-0.2.md 4.9): a 0.2 world
/// (<see cref="EditorWorld"/>) whose logs are compacted by the Backups page's Backup (the game's own
/// daily backup, <see cref="ToolWorld.TakeBackup"/>), then each kind of edit made on a one-line compacted
/// log - a field part, rename, the raw JSON, the state - appended after the compacted line, read back by
/// the game's loader, the log replaying from that line; History across one and two compactions, its
/// records before each from the daily backup the compacted line names, and what it shows once those
/// backups are gone; and Restore to this record for a record that is only in a backup.
/// </summary>
internal static class CompactionChecks
{
    private static readonly DateTime Now = new(2026, 11, 29, 9, 0, 0, DateTimeKind.Utc);

    private static ToolWorld Open(EditorWorld ew, ToolGameData data, int minutes = 0) =>
        new Func<ToolWorld>(() =>
        {
            var w = ToolWorld.Open(ew.Dir, new ToolOptions { By = "Save Tool test", Clock = () => Now.AddMinutes(minutes) });
            w.GameData = data;
            return w;
        })();

    private static string[] Lines(EditorWorld ew, string name) => File.ReadAllLines(ew.LogPath(name));

    private static LogReadResult Replay(EditorWorld ew, string name) => LogReader.Read(File.ReadAllBytes(ew.LogPath(name)), ew.Id(name));

    private static Character Loaded(EditorWorld ew, string name) =>
        Character.FromSaveText(Replay(ew, name).State!.ToText(false), ew.LogPath(name));

    private static (string Cause, string? Detail, string? History) Line(string json)
    {
        using var d = JsonDocument.Parse(json);
        var r = d.RootElement;
        return (r.GetProperty("cause").GetString()!, r.TryGetProperty("detail", out var x) ? x.GetString() : null, r.TryGetProperty("history", out var h) ? h.GetString() : null);
    }

    /// <summary>An edit on a compacted log: saved, one line after the compacted one, the log replaying, the first line untouched.</summary>
    private static bool Appended(string what, EditorWorld ew, string name, string firstLine, Func<ToolWorld, EditResult> edit, ToolGameData data, int minutes)
    {
        int before = Lines(ew, name).Length;
        EditResult r;
        using (var w = Open(ew, data, minutes)) r = edit(w);
        if (!True($"{what}: saved", r.Ok, r.Text)) return false;
        var lines = Lines(ew, name);
        Check("...one record appended after the compacted line, which stays the log's first", (lines.Length, lines[0] == firstLine), (before + 1, true));
        var log = Replay(ew, name);
        True("...the log replays from the compacted line, every hash checked", log.Ok, log.Corruption?.ToString());
        return true;
    }

    public static void Run(string scratch)
    {
        Section("the editor on compacted logs: edits, History and Restore across the daily backup (Mordor.Core Storage/Tool)");
        string game = Game(scratch);
        var data = ToolGameData.Load(game);
        var ew = EditorWorld.Make(Path.Combine(scratch, "compaction-world"), game);
        string mira = ew.Id("Mira");

        // three records of Mira's before the backup: created (seq 0), gold (1), stats (2)
        using (var w = Open(ew, data))
        {
            var d = w.Draft(mira, out _)!;
            d.GoldOnHand = 1600;
            True("before the backup: Mira's gold 1,600 saved", w.SaveCharacter(d).Ok);
        }
        using (var w = Open(ew, data, 1))
        {
            var d = w.Draft(mira, out _)!;
            d.Stats[0] = 14;
            True("...and her Strength 14", w.SaveCharacter(d).Ok);
        }
        var beforeBackup = Replay(ew, "Mira");
        Check("...her log three records long", Lines(ew, "Mira").Length, 3);

        // ---- the Backups page's Backup: the game's daily backup, then every log compacted against it
        EditResult taken;
        using (var w = Open(ew, data, 2)) taken = w.TakeBackup();
        True("Backup: a daily backup taken", taken.Ok && taken.Backup != null && Path.GetFileName(taken.Backup).StartsWith(WorldBackups.DailyKind + "-", StringComparison.Ordinal), taken.Text);
        string daily1 = Path.GetFileName(taken.Backup ?? "");
        var compacted = Lines(ew, "Mira");
        var first = Line(compacted[0]);
        Check("...Mira's log one compacted line naming that backup", (compacted.Length, first.Cause, first.History), (1, CharacterLog.CompactedCause, (string?)daily1));
        var afterBackup = Replay(ew, "Mira");
        Check("...the compacted line holds the character she was, at the same seq and hash",
              (afterBackup.Seq, afterBackup.Hash, afterBackup.State!.DeepEquals(beforeBackup.State!)), (beforeBackup.Seq, beforeBackup.Hash, true));

        // ---- gap 1: each kind of edit on a compacted log
        string line0 = compacted[0];
        if (Appended("a field part on the compacted log: gold 1,700", ew, "Mira", line0, w => { var d = w.Draft(mira, out _)!; d.GoldOnHand = 1700; return w.SaveCharacter(d); }, data, 3))
            Check("...read back by the game's loader: 1,700 on hand, Strength 14 kept from before the backup", (Loaded(ew, "Mira").GoldOnHand.ToDecimal(), Loaded(ew, "Mira").Stats[0]), (1700m, 14));
        if (Appended("a rename on the compacted log: Mira to Mirelle", ew, "Mira", line0, w => w.Rename(mira, "Mirelle", rewriteReferences: true), data, 4))
            Check("...read back: Mirelle", Loaded(ew, "Mira").Name, "Mirelle");
        if (Appended("the raw JSON on the compacted log: Kills 9", ew, "Mira", line0, w => w.SaveRaw(mira, w.RawText(mira)!.Replace("\"Kills\": 0", "\"Kills\": 9")), data, 5))
            Check("...read back: 9 kills", Loaded(ew, "Mira").Kills, 9);
        if (Appended("the state on the compacted log: dead", ew, "Mira", line0, w => { var d = w.Draft(mira, out _)!; d.Life = Life.Dead; return w.SaveCharacter(d); }, data, 6))
            Check("...read back: dead, no hits", (Loaded(ew, "Mira").IsDead, Loaded(ew, "Mira").CurHits), (true, 0));
        if (Appended("...and raised again", ew, "Mira", line0, w => { var d = w.Draft(mira, out _)!; d.Life = Life.Alive; return w.SaveCharacter(d); }, data, 7))
            Check("...read back: alive, every hit back", (Loaded(ew, "Mira").IsDead, Loaded(ew, "Mira").CurHits == Loaded(ew, "Mira").MaxHits), (false, true));

        // ---- gap 2: History across the compaction
        int lastSeq = (int)Replay(ew, "Mira").Seq;
        using (var w = Open(ew, data, 8))
        {
            var h = w.History(mira)!;
            Check("History across the compaction: every record from created on, in order, the compacted line left out",
                  string.Join(",", h.Records.Select(r => r.Seq)), string.Join(",", Enumerable.Range(0, lastSeq + 1)));
            Check("...the ones before it read from the daily backup the compacted line names", string.Join(",", h.FromBackups), daily1);
            Check("...their causes as the log had them, then the edits after", string.Join(",", h.Records.Select(r => r.Entry.Cause)),
                  string.Join(",", new[] { "created" }.Concat(Enumerable.Repeat(ToolWorld.Cause, lastSeq))));
            True("...the gold edit from before the backup with its change, old and new", h.At(1)?.Changes.Any(c => c.Field.StartsWith("GoldOnHand", StringComparison.Ordinal) && c.New == "1600") == true,
                 string.Join(" | ", h.At(1)?.Changes.Select(c => c.ToString()) ?? Array.Empty<string>()));
            True("...the first edit after it compared with the compacted state, not with nothing", h.At(3)?.Changes.Any(c => c.Field.StartsWith("GoldOnHand", StringComparison.Ordinal) && c.Old == "1600" && c.New == "1700") == true,
                 string.Join(" | ", h.At(3)?.Changes.Select(c => c.ToString()) ?? Array.Empty<string>()));
        }

        // a second compaction: History follows the chain back through both dailies
        EditResult taken2;
        using (var w = Open(ew, data, 60)) taken2 = w.TakeBackup();
        string daily2 = Path.GetFileName(taken2.Backup ?? "");
        True("a second Backup: another daily, Mira's log one line again, naming it", taken2.Ok && daily2 != daily1 && Lines(ew, "Mira").Length == 1 && Line(Lines(ew, "Mira")[0]).History == daily2, taken2.Text);
        using (var w = Open(ew, data, 61))
        {
            var h = w.History(mira)!;
            Check("History across two compactions: every record still, through both dailies, the newest first in its list",
                  $"{string.Join(",", h.Records.Select(r => r.Seq))} | {string.Join(",", h.FromBackups)}",
                  $"{string.Join(",", Enumerable.Range(0, lastSeq + 1))} | {daily2},{daily1}");
        }

        // ---- gap 3: Restore to a record only a backup holds (seq 1: gold 1,600, Strength as created)
        using (var w = Open(ew, data, 62))
        {
            var h = w.History(mira)!;
            var then = h.At(1)!;
            int linesNow = Lines(ew, "Mira").Length;
            var changes = w.RestoreChanges(mira, 1, then.State, out var refusal);
            True("Restore to record 1, which only the oldest daily holds: its changes listed", changes != null && changes.Count > 0, refusal?.Text);
            var r = w.RestoreRecord(mira, 1, then.State);
            True("...restored: one record appended, detail \"restored to record 1\"", r.Ok && Lines(ew, "Mira").Length == linesNow + 1 && Line(Lines(ew, "Mira")[^1]).Detail == "restored to record 1", r.Text);
        }
        var restored = Loaded(ew, "Mira");
        Check("...read back by the game's loader: gold 1,600 and Strength 12 as record 1 had them, the name kept (Mirelle)",
              (restored.GoldOnHand.ToDecimal(), restored.Stats[0], restored.Name), (1600m, 12, "Mirelle"));
        True("...the log replays from its compacted line", Replay(ew, "Mira").Ok);

        // ---- gap 2, the end of the chain: the backups gone
        File.Delete(Path.Combine(new SaveFolder(ew.Dir).BackupsDir, daily1));
        using (var w = Open(ew, data, 63))
        {
            var h = w.History(mira)!;
            Check("the older daily deleted: History reaches back only through the newer one, from its first record kept",
                  $"{h.Records[0].Seq} {h.Records[0].Entry.Cause} | {string.Join(",", h.FromBackups)}", $"2 {CharacterLog.CompactedCause} | {daily2}");
        }
        File.Delete(Path.Combine(new SaveFolder(ew.Dir).BackupsDir, daily2));
        using (var w = Open(ew, data, 64))
        {
            var h = w.History(mira)!;
            Check("both dailies deleted: History is the log alone, its compacted line first (still naming the backup that is gone), nothing from a backup",
                  $"{h.Records[0].Entry.Cause} {h.Records[0].Entry.History} | {h.FromBackups.Count} | {h.Ok}", $"{CharacterLog.CompactedCause} {daily2} | 0 | True");
            Check("...and History says so: the backup named is gone, the records before it cannot be shown",
                  OpenDejenol.SaveTool.HistoryWindow.OlderRecords(h.Records[0].Entry.History, h.FromBackups), $", the records before it were in {daily2}, which is gone: they cannot be shown");
            True("...Restore to the compacted line still works: the state it holds", w.RestoreChanges(mira, h.Records[0].Seq, h.Records[0].State, out var why) != null, why?.Text);
        }
    }
}
