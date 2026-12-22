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
/// Issue #22: in the dungeon, with the keyboard in Objects &amp; Spells' spell box (txtSpell), the
/// Dungeon window's buttons still act. A button queues its key and cmdAction_Click puts the focus on
/// picMaze2 (FRMDUNM.BAS:76-108) before the key is sent (MAINMOD.BAS:1087-1160), so it is never typing.
/// </summary>
static class SpellBoxButtonsCheck
{
    public static int Run(string game)
    {
        Console.WriteLine("\nthe Dungeon window's buttons with the keyboard in the spell box (issue #22):");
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
        string scratch = Path.Combine(Path.GetTempPath(), "mordor-uicheck-spellbox-" + Guid.NewGuid().ToString("N"));
        string? previousSaves = Environment.GetEnvironmentVariable(Saves.EnvDir);
        Environment.SetEnvironmentVariable(Saves.EnvDir, scratch);
        DungeonWindow? window = null;
        try
        {
            // a synthetic square, not a place in the player's dungeon
            var floor = new Floor { Width = 3, Height = 3, LevelNum = 1, Fields = new Floor.Field[9] };
            floor.Areas.AddRange(Enumerable.Repeat(new Floor.Area { LairId = -1 }, 2));
            floor.Fields[1 * 3 + 1].AreaId = 1;
            var hero = new Character
            {
                Name = "Spellbox", Race = RaceData.All[0].Name, CurHits = 50, MaxHits = 50,
                DungeonLevel = 1, X = 1, Y = 1, Area = 1, Facing = 1,
                Guilds = { new GuildMembership { Guild = GuildData.All[0].Name, Level = 1 } },
            };
            var party = new Party(hero);
            party.SaveAll(scratch, SaveCause.Created);
            window = new DungeonWindow(party, new List<Floor> { floor }, game, 1, 1, 1);
            window.Show(); Pump();
            var flags = BindingFlags.NonPublic | BindingFlags.Instance;
            foreach (string name in new[] { "_clock", "_ailmentClock" })
                ((DispatcherTimer?)typeof(DungeonWindow).GetField(name, flags)!.GetValue(window))?.Stop();
            Facing Facing() => ((DungeonNav)typeof(DungeonWindow).GetField("_nav", flags)!.GetValue(window)!).Facing;

            // the box is on Objects & Spells' Spells tab
            var tabs = window.FindControl<TabControl>("SheetTabs")!;
            tabs.SelectedItem = tabs.Items.OfType<TabItem>().Single(t => Equals(t.Header, "Spells")); Pump();
            var spellBox = window.FindControl<TextBox>("SheetSpellText")!;
            bool ClickWithSpellBox(string button)
            {
                // clicked into, as a player does
                var box = spellBox.TranslatePoint(new Point(spellBox.Bounds.Width / 2, spellBox.Bounds.Height / 2), window)!.Value;
                window.MouseDown(box, MouseButton.Left); window.MouseUp(box, MouseButton.Left); Pump();
                window.MouseMove(new Point(1, 1)); Pump();
                if (!spellBox.IsFocused) { Check($"the spell box takes the keyboard before {button}", false); return false; }
                var b = window.FindControl<Button>(button)!;
                var at = b.TranslatePoint(new Point(b.Bounds.Width / 2, b.Bounds.Height / 2), window)!.Value;
                if (window.InputHitTest(at) is not Visual hit || (hit != b && !hit.GetVisualAncestors().Contains(b)))
                {
                    Check($"{button} is in sight to click", false);
                    return false;
                }
                window.MouseDown(at, MouseButton.Left); window.MouseUp(at, MouseButton.Left); Pump();
                window.MouseMove(new Point(1, 1)); Pump();
                return true;
            }

            var before = Facing();
            if (ClickWithSpellBox("TurnLeftBtn"))
                Check("the turn-left button turns, the spell box having had the keyboard", Facing() == DungeonNav.TurnLeft(before));
            int owned = window.OwnedWindows.Count;
            if (ClickWithSpellBox("ExitBtn"))
                Check("Exit asks \"Exit to Main Menu?\", the spell box having had the keyboard", window.OwnedWindows.Count > owned);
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
                Pump();
                window.Close(); Pump();
            }
            Environment.SetEnvironmentVariable(Saves.EnvDir, previousSaves);
            if (new DirectoryInfo(scratch).Parent?.FullName != Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath()))
                || !Path.GetFileName(scratch).StartsWith("mordor-uicheck-spellbox-", StringComparison.Ordinal))
                throw new InvalidOperationException("Refusing cleanup outside the spell box test's temporary folder.");
            if (Directory.Exists(scratch)) Directory.Delete(scratch, true);
        }
        return failed;
    }
}
