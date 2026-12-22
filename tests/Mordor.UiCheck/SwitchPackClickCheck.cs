using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Mordor.App;
using Mordor.Core;

/// <summary>
/// Issue #16: in the dungeon, a click on another member's name in Party Information and then a
/// click on a pack line in Objects &amp; Spells. The second click activates the window, whose
/// Form_Activate repaints it for the new member (sub1536); the press must still select the line.
/// </summary>
static class SwitchPackClickCheck
{
    public static int Run(string game)
    {
        Console.WriteLine("\nclicking the pack straight after switching member in Party Information (issue #16):");
        int failed = 0;
        void Check(string name, bool ok)
        {
            Console.WriteLine($"  {(ok ? "ok  " : "FAIL")}  {name}");
            if (!ok) failed++;
        }
        void Pump()
        {
            for (int i = 0; i < 6; i++)
            {
                Dispatcher.UIThread.RunJobs();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            }
        }
        Mdata1.LoadFrom(game); RaceData.LoadFrom(game); GuildData.LoadFrom(game);
        string scratch = Path.Combine(Path.GetTempPath(), "mordor-uicheck-switchpack-" + Guid.NewGuid().ToString("N"));
        string? previousSaves = Environment.GetEnvironmentVariable(Saves.EnvDir);
        Environment.SetEnvironmentVariable(Saves.EnvDir, scratch);
        DungeonWindow? window = null;
        try
        {
            // a synthetic square, not a place in the player's dungeon
            var floor = new Floor { Width = 3, Height = 3, LevelNum = 1, Fields = new Floor.Field[9] };
            floor.Areas.AddRange(Enumerable.Repeat(new Floor.Area { LairId = -1 }, 2));
            floor.Fields[1 * 3 + 1].AreaId = 1;
            Character Make(string name) => new()
            {
                Name = name, Race = RaceData.All[0].Name, CurHits = 50, MaxHits = 50,
                DungeonLevel = 1, X = 1, Y = 1, Area = 1, Facing = 1,
                Guilds = { new GuildMembership { Guild = GuildData.All[0].Name, Level = 1 } },
            };
            var first = Make("Switch first");
            var second = Make("Switch second");
            second.Pack[2] = new InventorySlot { ItemId = 1, Known = IdLevel.All };
            var party = new Party(first, second);
            party.SaveAll(scratch, SaveCause.Created);
            window = new DungeonWindow(party, new List<Floor> { floor }, game, 1, 1, 1);
            window.Show(); Pump();
            var flags = BindingFlags.NonPublic | BindingFlags.Instance;
            foreach (string name in new[] { "_clock", "_ailmentClock" })
                ((DispatcherTimer?)typeof(DungeonWindow).GetField(name, flags)!.GetValue(window))?.Stop();
            int ShownSlot() => (int)typeof(DungeonWindow).GetField("_shownSlot", flags)!.GetValue(window)!;

            Point Centre(Control c) => c.TranslatePoint(new Point(c.Bounds.Width / 2, c.Bounds.Height / 2), window)!.Value;
            void Click(Point p, bool pumpBetween)
            {
                window.MouseDown(p, MouseButton.Left);
                if (pumpBetween) Pump();
                window.MouseUp(p, MouseButton.Left); Pump();
                window.MouseMove(new Point(1, 1)); Pump();   // away, so the next click is not a double one
            }

            var rows = window.FindControl<StackPanel>("PartyRows")!;
            Click(Centre((Control)rows.Children[1]), pumpBetween: false);
            Check("a click on the second name puts the commands on them, the windows not yet repainted",
                  party.SelectedIndex == 1 && ShownSlot() == 0);

            var pack = window.FindControl<ListBox>("PackList")!;
            pack.SelectedIndex = 0; Pump();
            var line = pack.ContainerFromIndex(2) as Control;
            var at = line == null ? default : Centre(line);
            bool uncovered = line != null && window.InputHitTest(at) is Visual hit
                             && (hit == line || hit.GetVisualAncestors().Contains(line));
            Check("the pack's third line is in sight to click", uncovered);
            if (uncovered)
            {
                // the press and release apart, as a hand makes them: the posted repaint runs between
                Click(at, pumpBetween: true);
                Check("the click on the line selects it, the first time", pack.SelectedIndex == 2);
                Check("and Objects & Spells is repainted for the second member", ShownSlot() == 1);
            }
        }
        catch (Exception ex)
        {
            Check("could be driven (" + ex + ")", false);
        }
        finally
        {
            if (window != null)
            {
                foreach (var child in window.OwnedWindows.ToArray()) child.Close();
                window.Close(); Pump();
            }
            Environment.SetEnvironmentVariable(Saves.EnvDir, previousSaves);
            if (new DirectoryInfo(scratch).Parent?.FullName != Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath()))
                || !Path.GetFileName(scratch).StartsWith("mordor-uicheck-switchpack-", StringComparison.Ordinal))
                throw new InvalidOperationException("Refusing cleanup outside the switch test's temporary folder.");
            if (Directory.Exists(scratch)) Directory.Delete(scratch, true);
        }
        return failed;
    }
}
