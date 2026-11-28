using Mordor.Core;

public static partial class SelfCheckProbe
{
    /// <summary>
    /// 2026-11-27: nothing goes on the automap while the leader is lost. fn0ABD (MAZEMOD.BAS:1500-1509),
    /// the one routine that writes a square's word into the map file, skips the Put unless the
    /// character is on levels 1 to 15 and all three lost flags - the square, the floor and the facing -
    /// are clear, and every map write in the original goes through it. The port had written on the
    /// facing flag everywhere, and on every flag where the caller made no lost test of its own: the
    /// wall bumped in fog, Detect Rock's "been here" bit, the rock of a walk into it.
    /// </summary>
    private static void LostGateChecks()
    {
        Console.WriteLine("\nnothing is written to the automap while lost (fn0ABD, MAZEMOD.BAS:1500-1509)");

        // a leader for each case: knowing where they are, and each of the three flags alone
        var cases = new (string name, Func<Character> who)[]
        {
            ("the floor lost (M59F4(0))", () => new Character { LostLevel = true }),
            ("the square lost (M59F4(1))", () => new Character { LostPosition = true }),
            ("the facing lost (M59F4(2))", () => new Character { LostFacing = true }),
        };
        Character Found() => new Character();

        Floor NewFloor() => new Floor { Width = 4, Height = 4, LevelNum = 1, Fields = new Floor.Field[16] };
        void Set(Floor f, int x, int y, int bit) => f.Fields[y * f.Width + x].Flags |= 1L << bit;
        bool Empty(SharedMap m) => m.Seen.Values.All(v => v == 0) && m.Noticed.Count == 0;
        bool Bit(SharedMap m, int x, int y, int bit) => m.Recorded(1, x, y, 4, bit);

        // ---- the gate itself ----
        Check("known whereabouts on level 1: written", MapRecord.MayWrite(Found(), 1), true);
        Check("on level 15, the last: written", MapRecord.MayWrite(Found(), 15), true);
        Check("level 0 or 16: not (DungeonLevel >= 1 And <= mc015C)",
              (MapRecord.MayWrite(Found(), 0), MapRecord.MayWrite(Found(), 16)).ToString(), "(False, False)");
        foreach (var (name, who) in cases)
            Check($"{name}: not written", MapRecord.MayWrite(who(), 1), false);
        Check("BecomeLost then FoundYourself: written again",
              MapRecord.MayWrite(((Func<Character>)(() => { var c = new Character(); c.BecomeLost(); c.FoundYourself(); return c; }))(), 1), true);

        // ---- a step onto a square (MAZEMOD.BAS:1579-1690) ----
        // (1,1) has its east wall, a north door and a pit; the square to its west has an east wall
        // and the one to its south a north wall, which the step also writes
        var step = NewFloor();
        Set(step, 1, 1, Floor.WALL_EAST); Set(step, 1, 1, Floor.DOOR_NORTH); Set(step, 1, 1, Floor.PIT);
        Set(step, 0, 1, Floor.WALL_EAST); Set(step, 1, 0, Floor.WALL_NORTH);
        {
            var m = new SharedMap();
            MapRecord.OnEntry(m, step, Found(), 1, 1, new Random(1));
            Check("a step, not lost: the square, its pit and both neighbours written",
                  (Bit(m, 1, 1, Floor.WALL_EAST), Bit(m, 1, 1, Floor.DOOR_NORTH), Bit(m, 1, 1, Floor.PIT),
                   Bit(m, 0, 1, Floor.WALL_EAST), Bit(m, 1, 0, Floor.WALL_NORTH)).ToString(),
                  "(True, True, True, True, True)");
        }
        foreach (var (name, who) in cases)
        {
            var m = new SharedMap();
            MapRecord.OnEntry(m, step, who(), 1, 1, new Random(1));
            Check($"a step, {name}: nothing written", Empty(m), true);
        }

        // With only the facing lost the step's own test (1586, 1639: two flags) still builds the word
        // and rolls for the secret door; only fn0ABD refuses. So the roll is spent, and nothing lands.
        var secret = NewFloor();
        Set(secret, 1, 1, Floor.SECRET_DOOR_EAST);
        int After(Character c, out SharedMap m)
        {
            m = new SharedMap();
            var rng = new Random(7);
            MapRecord.OnEntry(m, secret, c, 1, 1, rng);
            return rng.Next();
        }
        int fresh = new Random(7).Next();
        int known = After(Found(), out var mKnown);
        int facing = After(new Character { LostFacing = true }, out var mFacing);
        int square = After(new Character { LostPosition = true }, out var mSquare);
        Check("beside a secret door, not lost: one roll, and the door or its wall written",
              (known != fresh, Bit(mKnown, 1, 1, Floor.SECRET_DOOR_EAST) || Bit(mKnown, 1, 1, Floor.WALL_EAST)).ToString(), "(True, True)");
        Check("the facing lost: the same roll is made (1586), and nothing written (fn0ABD)",
              (facing == known, Empty(mFacing)).ToString(), "(True, True)");
        Check("the square lost: no roll at all (1586), and nothing written",
              (square == fresh, Empty(mSquare)).ToString(), "(True, True)");

        // ---- walking into a wall in fog (MAINMOD2.BAS:3863-3891), the level's north and east edges too ----
        var fog = NewFloor();
        Set(fog, 1, 3, Floor.FOG);                              // on the top edge
        Set(fog, 3, 1, Floor.FOG);                              // on the right edge
        Set(fog, 1, 1, Floor.FOG); Set(fog, 0, 1, Floor.WALL_EAST);   // a wall inside, to the west
        (bool, bool, bool) Bumps(Character c)
        {
            var m = new SharedMap();
            MapRecord.OnBumpInFog(m, c, fog, 1, 3, Facing.North);
            MapRecord.OnBumpInFog(m, c, fog, 3, 1, Facing.East);
            MapRecord.OnBumpInFog(m, c, fog, 1, 1, Facing.West);
            return (Bit(m, 1, 3, Floor.WALL_NORTH), Bit(m, 3, 1, Floor.WALL_EAST), Bit(m, 0, 1, Floor.WALL_EAST));
        }
        Check("a bump in fog, not lost: the north edge, the east edge and the wall to the west written",
              Bumps(Found()).ToString(), "(True, True, True)");
        foreach (var (name, who) in cases)
            Check($"a bump in fog, {name}: nothing written (fn0ABD at MAINMOD2.BAS:3889)",
                  Bumps(who()).ToString(), "(False, False, False)");

        // ---- rock from a spell or a death (MAINMOD2.BAS:1199, 1241, 4565, 5872) and anti-magic
        //      forced onto the map by a refused cast (MAINMOD2.BAS:523, MAZEMOD.BAS:641) ----
        {
            var m = new SharedMap();
            MapRecord.Record(m, Found(), 1, 2, 2, 4, Floor.ROCK);
            MapRecord.RecordWorkedOut(m, Found(), 1, 1, 1, 4, Floor.ANTIMAGIC);
            Check("rock and anti-magic, not lost: written, and the anti-magic known",
                  (Bit(m, 2, 2, Floor.ROCK), Bit(m, 1, 1, Floor.ANTIMAGIC), m.Knows(1, 1, 1, 4, Floor.ANTIMAGIC)).ToString(),
                  "(True, True, True)");
        }
        foreach (var (name, who) in cases)
        {
            var m = new SharedMap();
            MapRecord.Record(m, who(), 1, 2, 2, 4, Floor.ROCK);
            MapRecord.RecordWorkedOut(m, who(), 1, 1, 1, 4, Floor.ANTIMAGIC);
            Check($"rock and anti-magic, {name}: nothing written, nothing known", Empty(m), true);
        }

        // ---- perception ahead (MAZEMOD.BAS:450-600): it says what it saw, lost or not; fn0ABD at 595 writes ----
        var ahead = NewFloor();
        Set(ahead, 1, 2, Floor.PIT);   // facing north from (1,1)
        {
            var m = new SharedMap();
            var said = PerceiveAhead.Look(m, Found(), ahead, 1, 1, Facing.North, new Random(1), 100, "X", false);
            Check("a pit ahead, not lost: said and written",
                  (string.Join("", said), Bit(m, 1, 2, Floor.PIT), m.Knows(1, 1, 2, 4, Floor.PIT)).ToString(),
                  "(You detect a Pit ahead of you., True, True)");
        }
        foreach (var (name, who) in cases)
        {
            var m = new SharedMap();
            var said = PerceiveAhead.Look(m, who(), ahead, 1, 1, Facing.North, new Random(1), 100, "X", false);
            Check($"a pit ahead, {name}: still said by the routine, nothing written",
                  (string.Join("", said), Empty(m)).ToString(), "(You detect a Pit ahead of you., True)");
        }

        // ---- a secret door found by walking through it (MAINMOD2.BAS:3772-3842): the door set and the
        //      wall cleared in one word, both through fn0ABD ----
        var door = NewFloor();
        Set(door, 1, 1, Floor.SECRET_DOOR_EAST);
        SharedMap Through(Character c)
        {
            var m = new SharedMap();
            m.Record(1, 1, 1, 4, Floor.WALL_EAST);   // what the map had shown in its place
            MapRecord.OnPassingThrough(m, c, door, 1, 1, Facing.East);
            return m;
        }
        var opened = Through(Found());
        Check("through a secret door, not lost: the door written and the wall cleared",
              (Bit(opened, 1, 1, Floor.SECRET_DOOR_EAST), Bit(opened, 1, 1, Floor.WALL_EAST)).ToString(), "(True, False)");
        foreach (var (name, who) in cases)
        {
            var m = Through(who());
            Check($"through a secret door, {name}: the wall stays and no door is written",
                  (Bit(m, 1, 1, Floor.SECRET_DOOR_EAST), Bit(m, 1, 1, Floor.WALL_EAST)).ToString(), "(False, True)");
        }
        foreach (var (name, who) in cases)
        {
            var m = new SharedMap();
            m.Record(1, 1, 1, 4, Floor.WALL_EAST);
            MapRecord.Unrecord(m, who(), 1, 1, 1, 4, Floor.WALL_EAST);
            Check($"a wall taken back, {name}: refused", Bit(m, 1, 1, Floor.WALL_EAST), true);
        }

        // ---- the port's own repair of an old save is not a game write and is not gated ----
        {
            var m = new SharedMap();
            MapRecord.BackfillExplored(m, step, new[] { (1, 1) });
            Check("BackfillExplored still fills in an old save's squares (no character, no lost test)",
                  (Bit(m, 1, 1, Floor.WALL_EAST), Bit(m, 1, 1, Floor.PIT)).ToString(), "(True, True)");
        }

        // ---- the dungeon window: every game write goes through the gate ----
        string dun = PortSource("src/Mordor.App", "DungeonWindow.axaml.cs").Replace("\r\n", "\n");
        Check("the dungeon window makes no bare map write (_map.Record, _map.Unrecord, _map.Note)",
              dun.Contains("_map.Record(") || dun.Contains("_map.Unrecord(") || dun.Contains("_map.Note("), false);
        Check("Detect Rock's \"been here\" bit asks the gate (MAINMOD2.BAS:1251)",
              dun.Contains("else if (MapRecord.MayWrite(Leader, _level)) _nav.Explored.Add((ax, ay));"), true);
        Check("the walker's \"been here\" bit follows the gate, on a new level as on the old (MAZEMOD.BAS:1630, 1640)",
              dun.Contains("nav.Mapping = MapRecord.MayWrite(Leader, level);")
              && dun.Contains("foreach (var (lvl, nav) in _navs) nav.Mapping = MapRecord.MayWrite(Leader, lvl);"), true);
        Check("the door walked through is not pre-tested on two flags: the gate decides",
              dun.Contains("MapRecord.OnPassingThrough(_map, Leader, _nav.Floor, wasX, wasY, wasFacing);")
              && !dun.Contains("if (!_ch.LostPosition && !_ch.LostLevel)\n                        MapRecord.OnPassingThrough"), true);
        string ahead2 = PortSource("src/Mordor.Core", "PerceiveAhead.cs");
        Check("perception ahead makes no bare map write", ahead2.Contains("map.Record(") || ahead2.Contains("map.Note("), false);
    }

    /// <summary>
    /// 2026-11-27, three more places where the dungeon window parted from the original on being
    /// lost: the look ahead (mdrmazPerceiveAhead, MAZEMOD.BAS:450-608) still speaks while lost and
    /// reads the leader's No Perception Messages; a step is written to the map before the square's
    /// effects can lose you (sub0835, MAZEMOD.BAS:1640 before 1730-1741); and the secret-door rolls
    /// on the step are the leader's (abilityChance(m00C0, ...), 1598, 1655, 1680).
    /// </summary>
    private static void LostFollowupChecks()
    {
        Console.WriteLine("\nthe look ahead, the step's write and its secret-door rolls, lost or not (MAZEMOD.BAS:450-608, 1584-1742)");
        string dun = PortSource("src/Mordor.App", "DungeonWindow.axaml.cs").Replace("\r\n", "\n");

        // ---- (a) mdrmazPerceiveAhead: no lost test, the leader's option ----
        string look = Between(dun, "    private List<string> LookAheadLines()", "\n    }\n");
        Check("the look ahead makes no lost test of its own (no M59F4 in MAZEMOD.BAS:450-608)",
              look.Contains("IsLost") || look.Contains("LostPosition") || look.Contains("LostLevel") || look.Contains("LostFacing"), false);
        Check("its one gate is the leader's No Perception Messages (If Chars(m00C0).M5914(mc017E), 464)",
              look.Contains("if (Leader.Options.NoPerceptionMessages) return new();") && !look.Contains("_ch.Options"), true);
        {
            // and what it then does while lost: says what it saw, writes nothing (fn0ABD at 595)
            var fl = new Floor { Width = 4, Height = 4, LevelNum = 1, Fields = new Floor.Field[16] };
            fl.Fields[2 * 4 + 1].Flags |= 1L << Floor.CHUTE;   // facing north from (1,1)
            var lost = new Character(); lost.BecomeLost();
            var m = new SharedMap();
            var said = PerceiveAhead.Look(m, lost, fl, 1, 1, Facing.North, new Random(1), 100, "X", false);
            Check("lost in all three ways, a chute ahead is still announced and not written",
                  (string.Join("", said), m.Recorded(1, 1, 2, 4, Floor.CHUTE)).ToString(), "(You detect a Chute ahead of you., False)");
        }

        // ---- (b) the step's write before the square's effects ----
        string step = Between(dun, "    private void StepForward()", "\n    }\n");
        int worked = step.IndexOf("WorkOutWhereYouAre();", StringComparison.Ordinal);
        int written = step.IndexOf("RecordArrival();", StringComparison.Ordinal);
        int effects = step.IndexOf("string label = AfterMove();", StringComparison.Ordinal);
        int ahead = step.IndexOf("foreach (string line in LookAheadLines()) Log(line);", StringComparison.Ordinal);
        Check("a step: the lost rolls, then the map write, then the square's effects, then the look ahead (1541-1583, 1640, 1703-1893, 1488)",
              worked >= 0 && written > worked && effects > written && ahead > effects, true);
        Check("the re-run square (a teleporter's or a chute's) keeps the same order",
              dun.Contains("        WorkOutWhereYouAre();\n        RecordArrival();\n        return AfterMove();"), true);

        // ---- (c) the secret-door rolls are the leader's ----
        Check("the step's map write and its secret-door rolls are on the leader, Chars(m00C0) (1586, 1598, 1639)",
              dun.Contains("MapRecord.OnEntry(_map, _nav.Floor, Leader, _nav.X, _nav.Y, _rng, Lookup);")
              && !dun.Contains("MapRecord.OnEntry(_map, _nav.Floor, _ch,"), true);
    }

    /// <summary>The original's side of <see cref="LostFollowupChecks"/>, read out of the decompiled source.</summary>
    private static void LostFollowupSourceChecks()
    {
        Console.WriteLine("\nthe look ahead and the step's order, in the source (MAZEMOD.BAS:450-608, 1511-1896)");
        string Norm(string s) => s.Replace("\r\n", "\n");
        string maze = Norm(PortSource("decompiled-named", "MAZEMOD.BAS"));
        string main2 = Norm(PortSource("decompiled-named", "MAINMOD2.BAS"));

        // (a)
        string look = Between(maze, "Sub mdrmazPerceiveAhead ()\n", "\nEnd Sub\n");
        Check("mdrmazPerceiveAhead tests no lost flag", look.Contains("M59F4"), false);
        Check("and leaves early only on the leader's option, the edge of the level or a side it cannot see past",
              look.Contains("    If  Chars(m00C0).M5914(mc017E) Then\n        Exit Sub\n    End If\n")
              && System.Text.RegularExpressions.Regex.Matches(look, "Exit Sub").Count == 5, true);
        Check("mdrmazShowMaze runs it unconditionally, last (1488)",
              maze.Contains("\n    End If\n    mdrmazPerceiveAhead\n    extsub05E7\n    frmDungeonMain!shpMazeBox.BorderStyle = 0\n"), true);

        // (b)
        string sq = Between(maze, "Sub sub0835 (p026E As Integer)\n", "\nEnd Sub\n");
        int write = sq.IndexOf("If  fn0ABD(Chars(m00C0).X, Chars(m00C0).Y, l027C) = False Then", StringComparison.Ordinal);
        int rotator = sq.IndexOf("    If  l028E(gc1D38) Then\n", StringComparison.Ordinal);
        int loses = sq.IndexOf("            Chars(m00C0).M59F4(mc007E) = True\n            Chars(m00C0).M59F4(mc00B2) = True\n", StringComparison.Ordinal);
        int teleporter = sq.IndexOf("    If  l028E(BitTeleporter) <> False Then\n", StringComparison.Ordinal);
        int chute = sq.IndexOf("    If  l028E(gc1D40) <> False Then\n", StringComparison.Ordinal);
        Check("sub0835 writes the square (1640) before the rotator loses you (1730-1735) and before the teleporter and chute (1788, 1839)",
              write >= 0 && rotator > write && loses > rotator && teleporter > write && chute > write, true);
        int sub = main2.IndexOf("                                sub0835 Chars(m00A6).DungeonLevel\n", StringComparison.Ordinal);
        int show = sub < 0 ? -1 : main2.IndexOf("                            mdrmazShowMaze\n", sub, StringComparison.Ordinal);
        Check("and a step runs sub0835 then mdrmazShowMaze, so the look ahead comes after (MAINMOD2.BAS:3854, 3862)",
              sub >= 0 && show > sub && show - sub < 400, true);

        // (c)
        int Count(string s, string what) => System.Text.RegularExpressions.Regex.Matches(s, System.Text.RegularExpressions.Regex.Escape(what)).Count;
        Check("the three secret-door rolls of a step are the leader's: abilityChance(m00C0, mc0180, False) / 5 (1598, 1655, 1680)",
              Count(sq, "If  Int(Rnd * 100) < (abilityChance(m00C0, mc0180, False) / 5) Then"), 3);
        Check("and none of the step's rolls is on Me", Count(sq, "abilityChance(Me"), 0);
    }

    /// <summary>The original's side of <see cref="LostGateChecks"/>, read out of the decompiled source.</summary>
    private static void LostGateSourceChecks()
    {
        Console.WriteLine("\nfn0ABD and its callers, in the source (MAZEMOD.BAS:1500-1509)");
        string Norm(string s) => s.Replace("\r\n", "\n");
        string maze = Norm(PortSource("decompiled-named", "MAZEMOD.BAS"));
        string main2 = Norm(PortSource("decompiled-named", "MAINMOD2.BAS"));
        Check("MAZEMOD.BAS: mc007E = 1, m0088 = 0, mc00B2 = 2, mc015C = 15",
              maze.Contains("Const mc007E = 1 ' &H1%\n") && maze.Contains("Const m0088 = 0 ' &H0%\n")
              && maze.Contains("Const mc00B2 = 2 ' &H2%\n") && maze.Contains("Const mc015C = 15 ' &HF%\n"), true);
        Check("fn0ABD writes only on levels 1 to 15 with all three flags clear",
              maze.Contains("Function fn0ABD (p0266, p0268, p026A) As Integer\nDim l026C As Integer\n"
                          + "    If  Chars(m00C0).DungeonLevel >= 1 And Chars(m00C0).DungeonLevel <= mc015C Then\n"
                          + "        If  Chars(m00C0).M59F4(mc007E) = False And Chars(m00C0).M59F4(m0088) = False And Chars(m00C0).M59F4(mc00B2) = False Then\n"
                          + "            l026C = ((Chars(m00C0).DungeonLevel - 1) * (mc01AC * mc01AE)) + fn0B01(p0266, p0268)\n"
                          + "            Put #gv1B58, l026C + 2, p026A\n"), true);
        int Count(string s, string what) => System.Text.RegularExpressions.Regex.Matches(s, System.Text.RegularExpressions.Regex.Escape(what)).Count;
        Check("it is the only Put of a square's word: MAZEMOD.BAS", Count(maze, "Put #gv1B58, l026C + 2"), 1);
        Check("the calls of fn0ABD: five in MAZEMOD.BAS (595, 641, 1640, 1663, 1688)", Count(maze, "If  fn0ABD("), 5);
        Check("and ten in MAINMOD2.BAS (1199, 1241, 1251, 3782, 3802, 3822, 3842, 3889, 4565, 5872)", Count(main2, "If  fn0ABD("), 10);
    }
}
