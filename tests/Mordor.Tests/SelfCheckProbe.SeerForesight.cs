using Mordor.Core;

public static partial class SelfCheckProbe
{
    /// <summary>
    /// The Engine changes mod's accurate Seer, the game's side: a room drawn from a seed of its own
    /// is the same whoever walks in (fn0D4D's side source), the Seer finds and makes the room a
    /// creature will stand in (<see cref="Seer.Foresee"/>), and names an item's real carriers
    /// (<see cref="Seer.BestCarriers"/>). Without a seed nothing of it happens: the original.
    /// </summary>
    private static void SeerForesightChecks(string dir)
    {
        Console.WriteLine("\nthe Engine changes mod's Seer: rooms drawn from their own seeds, and the Seer who sees them");
        var all = MdrLoader.LoadMonsters(Path.Combine(dir, "MDATA5.MDR"));
        var items = MdrLoader.LoadItems(Path.Combine(dir, "MDATA3.MDR"));
        const int level = 2;   // past level 1's newbie rule
        var floor = MdrLoader.LoadDungeon(Path.Combine(dir, "MDATA11.MDR"))[level - 1];
        var now = new DateTime(2026, 12, 6, 12, 0, 0);
        int header = floor.HeaderAreaCount;

        // each area's first square in the Seer's walk that is neither rock nor a stud
        var plain = new List<(int x, int y, int id)>();
        var seenIds = new HashSet<int>();
        for (int x = 0; x < floor.Width; x++)
            for (int y = 0; y < floor.Height; y++)
            {
                int id = floor.AreaIdAt(x, y);
                if (id > 0 && !floor.Has(x, y, Floor.ROCK) && !floor.Has(x, y, Floor.STUD) && seenIds.Add(id)) plain.Add((x, y, id));
            }
        Random? Seeded(RoomRoll r) => new Random(unchecked(r.Level * 1000003 + r.AreaId * 7919 + (int)r.Stamp));
        static string Made(Encounter e) =>
            string.Join(";", e.Foes.Select(f => $"{f.Ref}x{f.GroupCount}/{f.Hits}")) + $" g{e.Gold} c{e.TreasureClass}/{e.ChestTrap}/{e.ChestLock}";

        // two who walk in as differently as the routine can tell: alignment, charisma, guild level, identify skill
        var a = new Character { Name = "A", Alignment = Alignment.Neutral, Guilds = { new GuildMembership { Guild = "Nomad", Level = 40 } } };
        a.Stats[(int)Stat.Cha] = 25;
        var b = new Character { Name = "B", Alignment = Alignment.Evil, Guilds = { new GuildMembership { Guild = "Nomad", Level = 1 } } };
        var rooms = plain.Take(40).ToList();
        Check("level 2 has areas enough to try", rooms.Count >= 20, true);
        int sameSplit = rooms.Count(s =>
        {
            var r = new RoomRoll(level, s.id, 0);
            return Made(EncounterGenerator.Generate(all, level, Seeded(r)!, floor, s.x, s.y, a, a, side: new Random(1)))
                == Made(EncounterGenerator.Generate(all, level, Seeded(r)!, floor, s.x, s.y, b, b, side: new Random(2)));
        });
        Check("a room from its own seed: the same monsters, counts, hits, gold and chest whoever walks in", sameSplit, rooms.Count);
        int sameOne = rooms.Count(s =>
        {
            var r = new RoomRoll(level, s.id, 0);
            return Made(EncounterGenerator.Generate(all, level, Seeded(r)!, floor, s.x, s.y, a, a))
                == Made(EncounterGenerator.Generate(all, level, Seeded(r)!, floor, s.x, s.y, b, b));
        });
        Check("... which one source for every draw, the original's, would not give: some rooms differ", sameOne < rooms.Count, true);

        // walking in: the same room whoever, and whatever the game's own source has done before
        var s1 = rooms[3];
        var st1 = new DungeonState();
        var st2 = new DungeonState();
        var in1 = EncounterGenerator.InRoom(all, floor, level, s1.x, s1.y, st1, now, new Random(11), b, b, null, Seeded);
        var in2 = EncounterGenerator.InRoom(all, floor, level, s1.x, s1.y, st2, now, new Random(12), a, a, null, Seeded);
        Check("walking into a due room with a seed: the same room for anyone", in1 != null && in2 != null && Made(in1) == Made(in2), true);
        var plainIn = EncounterGenerator.InRoom(all, floor, level, s1.x, s1.y, new DungeonState(), now, new Random(11), b, b, null);
        var plainIn2 = EncounterGenerator.InRoom(all, floor, level, s1.x, s1.y, new DungeonState(), now, new Random(11), b, b, null, _ => null);
        Check("no seed, or a null one: the original, the game's one source", plainIn != null && plainIn2 != null && Made(plainIn) == Made(plainIn2), true);

        // ---- the Seer ----
        var s5 = rooms[5];
        var e5 = EncounterGenerator.Refill(all, floor, level, s5.x, s5.y, now, new Random(3), a, a, null, Seeded(new RoomRoll(level, s5.id, 0)));
        var target = all[e5.Foes[0].Ref];
        int want = e5.Foes[0].Ref;
        var state = new DungeonState();
        var seen = Seer.Foresee(all, floor, level, target, state, now, Seeded, new Random(4), b, null);
        Check($"he finds a room {target.Name} leads (it leads area {s5.id}'s next group)", seen != null, true);
        if (seen is not { } at) return;
        int area = floor.AreaIdAt(at.x - 1, at.y - 1);
        var stored = state.LoadRoom(level, area);
        Check("the square he names is the first plain one of its area in his walk, 1-based",
              plain.Any(p => p.id == area && p.x == at.x - 1 && p.y == at.y - 1), true);
        Check("... and no later in his walk than the room it was known to lead", plain.FindIndex(p => p.id == area) <= 5, true);
        Check("the room he named is made and stored: led by it, standing", stored.Foes[0].Ref == want && stored.Foes[0].GroupCount > 0, true);
        Check("only that room is stored; the others he looked at are left as they were", state.Rooms.Count, 1);
        Check("it is no longer due: it waits for the party", state.RefillDue(level, area, header, now), false);
        var walk = EncounterGenerator.InRoom(all, floor, level, at.x - 1, at.y - 1, state, now.AddMinutes(5), new Random(9), out bool written, a, a, null, Seeded);
        Check("walking in later finds the group he saw, read back, not made again",
              walk != null && !written && walk.Foes[0].Ref == want && !walk.Fresh, true);
        string before = Made(walk!);
        var seenAgain = Seer.Foresee(all, floor, level, target, state, now.AddMinutes(1), Seeded, new Random(5), a, null);
        Check("asking again: the same square, and nothing more made", seenAgain == seen && state.Rooms.Count == 1 && Made(EncounterGenerator.InRoom(all, floor, level, at.x - 1, at.y - 1, state, now.AddMinutes(2), new Random(6), a, a, null, Seeded)!) == before, true);

        var bare = new DungeonState();
        Check("no seed for the rooms: he does not look (a fresh roll he could repeat), and makes nothing",
              Seer.Foresee(all, floor, level, target, bare, now, _ => null, new Random(4), b, null) == null && bare.Rooms.Count == 0, true);
        var deep = all.Where(m => m.Id != 0 && m.LevelFound >= 12).First();
        var none = new DungeonState();
        Check($"a creature no room of level 2 makes ({deep.Name}, level {deep.LevelFound}): nothing found, nothing made",
              Seer.Foresee(all, floor, level, deep, none, now, Seeded, new Random(4), b, null) == null && none.Rooms.Count == 0, true);
        Check("a creature not in the table: nothing", Seer.Foresee(all, floor, level, new Monster { Id = 9999 }, new DungeonState(), now, Seeded, new Random(4), b, null), ((int, int)?)null);

        // ---- items: the real carriers, best first ----
        var namer = all.First(m => m.Id != 0 && m.ItemChance > 0 && m.Items.Any(e => e < -1));
        short named = (short)(Math.Abs(namer.Items.First(e => e < -1)) - 2);
        var it = items.First(i => i.Id == named);
        var best = Seer.BestCarriers(all, items, it);
        Check($"the best carriers of {it.Name}: one to three, the same answer twice",
              best.Count is >= 1 and <= 3 && best.Select(c => c.def.Name).SequenceEqual(Seer.BestCarriers(all, items, it).Select(c => c.def.Name)), true);
        Check("\"(very strong)\" for exactly those whose treasure names the item",
              best.All(c => c.certain == c.def.Items.Any(e => e < -1 && Math.Abs(e) - 2 == it.Id)), true);
        Check("none whose treasure cannot reach it", best.All(c => c.certain || (it.Floor <= c.def.ItemDropLevel || Asmodeus.Is(c.def))), true);
        Check("his sentence, every carrier in order",
              Seer.CarriersInOrder(new List<(Monster, bool)> { (new Monster { Name = "Kobold" }, false), (new Monster { Name = "Orc" }, true) }),
              "The creature(s) known as Kobold and Orc (very strong) come to me as possible carriers for the item you seek.");
        Check("none: his own words for it", Seer.CarriersInOrder(new List<(Monster, bool)>()), Seer.NoSpecificCarrier);

        // ---- the port's wiring ----
        string combat = PortSource("src/Mordor.Core", "Combat.cs").Replace("\r\n", "\n");
        Check("fn0D4D: the side source is the one source unless one is given; only the misidentification and the offer draw from it",
              combat.Contains("var sideRng = side ?? rng;")
              && combat.Contains("s.KnownAs = KnownAsIndex(all, m0284, reader, item, side, range);")
              && combat.Contains("int t = Int(side.NextDouble() * 3000) + 1;")
              && combat.Contains("s.JoinOffer = Int(side.NextDouble() * most) + 1;")
              && System.Text.RegularExpressions.Regex.Matches(combat, @"side\.NextDouble\(\)|sideRng\.NextDouble\(\)").Count == 2, true);
        Check("... and the lock is drawn on every square with one, kept only where it may be; without one, as the original",
              combat.Contains("bool lockable = !Square(Floor.ANTIMAGIC) && !Square(Floor.EXTINGUISHER);\n            if (lockable || side != null)\n            {\n                int t = Int(Rnd() * 100) + 1;\n                if (lockable && t <= lm.LockedChance && e.TreasureClass > 1) e.ChestLock = 1;"), true);
        // a seeded room walked into by an anti-magic square: the same groups and gold before the lock's bonus
        var anti = rooms.FirstOrDefault(s => Enumerable.Range(0, floor.Width).Any(x => Enumerable.Range(0, floor.Height).Any(y =>
            floor.AreaIdAt(x, y) == s.id && floor.Has(x, y, Floor.ANTIMAGIC))));
        if (anti.id > 0)
        {
            var (ax, ay) = Enumerable.Range(0, floor.Width).SelectMany(x => Enumerable.Range(0, floor.Height).Select(y => (x, y)))
                .First(p => floor.AreaIdAt(p.x, p.y) == anti.id && floor.Has(p.x, p.y, Floor.ANTIMAGIC));
            var r = new RoomRoll(level, anti.id, 0);
            var onPlain = EncounterGenerator.Generate(all, level, Seeded(r)!, floor, anti.x, anti.y, a, a, side: new Random(1));
            var onAnti = EncounterGenerator.Generate(all, level, Seeded(r)!, floor, ax, ay, a, a, side: new Random(1));
            Check("a seeded room from an anti-magic square: the same groups, the chest unlocked",
                  string.Join(";", onPlain.Foes.Select(f => $"{f.Ref}x{f.GroupCount}/{f.Hits}")) == string.Join(";", onAnti.Foes.Select(f => $"{f.Ref}x{f.GroupCount}/{f.Hits}"))
                  && onAnti.ChestLock == 0, true);
        }
        string city = PortSource("src/Mordor.App", "CityWindow.axaml.cs").Replace("\r\n", "\n");
        Check("the town's Seer asks the mods, reaches as far as told, sees, and saves the room he made",
              city.Contains("var sight = Mordor.Modding.ModHost.Active.SeerSearch(_ch, mon, item, level);")
              && city.Contains("if (level > (sight?.Reach ?? Seer.DeepestHeCanReach))")
              && city.Contains("if (sight != null && _rng.NextDouble() < sight.Foresight)")
              && city.Contains("Seer.Foresee(_monsters, dungeon[level - 1], level, mon!, state, DateTime.Now, DungeonWindow.RoomSource, _rng, _ch, Lookup) is { } seen)\n                {\n                    state.Save(SavesDir);")
              && city.Contains("? Seer.CarriersInOrder(Seer.BestCarriers(_monsters, _items, item!))"), true);
        Check("the dungeon makes its rooms from the same seeds",
              PortSource("src/Mordor.App", "DungeonWindow.axaml.cs").Replace("\r\n", "\n").Contains("_ch, _party.Leader, Lookup,\n                                              RoomSource);"), true);
    }
}
