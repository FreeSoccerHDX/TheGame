using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks.CoreTests;

/// <summary>0.45 (agent C): caves are harder and richer the farther from the start, bigger worlds have more of them, there is
/// always an easy one near the start; everything follows from the seed.</summary>
public static class Cave45Tests
{
    const int Me = NetConst.HostNetId;

    public static void Register(Action<string, Action> add)
    {
        add("caves45: level by distance, factors and loot grow with the level; names, labels", Rules);
        add("caves45: the number of caves grows with the world", CountBySize);
        add("caves45: worlds: levels follow the distance, an easy cave nearest to the start, the same in every process", Worlds);
        add("caves45: monsters of a far cave have more health, hit harder, are more; the chest holds more", Strength);
        add("caves45: the mouth grid and the strip test answer like a search over every cave", Lookups);
    }

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            facts = default;
            return false;
        }
    }

    static CaveData Load()
    {
        EnemyDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "enemies.json")));
        CaveDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "caves.json")));
        return CaveDatabase.Data;
    }

    static double Away(WorldGenerator g, CaveSite s)
    {
        var (x, z) = g.FindSpawn();
        return Math.Sqrt((s.EntranceX - x) * (s.EntranceX - x) + (s.EntranceZ - z) * (s.EntranceZ - z));
    }

    static void Rules()
    {
        var d = Load();
        Assert.True(d.Levels.Count >= 4 && d.Levels[0].From == 0 && d.Levels[0].Health == 1f && d.Levels[0].Damage == 1f && d.Levels[0].Extra == 0, "level 1 is the cave as it was");
        for (int i = 1; i < d.Levels.Count; i++)
        {
            CaveLevelDef a = d.Levels[i - 1], b = d.Levels[i];
            Assert.True(b.From > a.From && b.Health > a.Health && b.Damage > a.Damage && b.Extra >= a.Extra && b.Loot > a.Loot && b.RuneChance >= a.RuneChance, $"level {i + 1} above level {i}");
            Assert.Equal(i, CaveRules.LevelAt(d, b.From - 1), "just before the border");
            Assert.Equal(i + 1, CaveRules.LevelAt(d, b.From), "at the border");
        }
        Assert.Equal(1, CaveRules.LevelAt(d, 0), "at the start");
        Assert.Equal(d.Levels.Count, CaveRules.LevelAt(d, 1e6), "far out: the last level");
        foreach (var l in d.Levels.SelectMany(l => l.Bonus)) Assert.True(ItemDatabase.Get(l.Item) != null, $"bonus item {l.Item}");
        double Sum(int level, string item) => Enumerable.Range(0, 60).Sum(s => CaveRules.BossLoot(d, s, level).Where(x => x.Item == item).Sum(x => x.Count));
        for (int level = 2; level <= d.Levels.Count; level++)
            foreach (string item in new[] { "item.iron_ore", "item.gold_nugget", "item.cave_crystal" })
                Assert.True(Sum(level, item) > Sum(level - 1, item), $"level {level}: more {item} ({Sum(level - 1, item)} -> {Sum(level, item)})");
        Assert.Equal(string.Join(",", CaveRules.BossLoot(d, 9, 4)), string.Join(",", CaveRules.BossLoot(d, 9, 4)), "loot deterministic");
        var site = new CaveSite { Id = 3, Level = 3 };
        Assert.Equal("Tiefe Grotte · Stufe 3", CaveRules.Label(site, null), "label");
        Assert.Equal("Tiefe Grotte · Stufe 3 (geräumt)", CaveRules.Label(site, new CaveState { Cleared = true }), "label of a cleared cave");
        Assert.True(CaveRules.EnterText(site).Contains("Stufe 3") && CaveRules.EnterText(site).Contains("+80 % Leben"), CaveRules.EnterText(site));
        Assert.Equal(CaveDatabase.MaxCount >= 32, d.Names.Distinct().Count() >= 32, "a name of its own for every cave");
        // A file without levels keeps the built-in ones.
        CaveDatabase.LoadFromJson("{ \"count\": 3 }");
        Assert.True(CaveDatabase.Data.Levels.Count > 1 && CaveRules.CountFor(CaveDatabase.Data, 1e5, 1e5) == 3, "partial file");
        Load();
    }

    static void CountBySize()
    {
        var d = Load();
        int last = 0;
        foreach (int size in new[] { 4096, 10000, 25000, 50000, 100000 })
        {
            int want = CaveRules.CountFor(d, size, size);
            Assert.True(size <= 10000 ? want == d.Count : want > last, $"{size} m: {want} caves (smaller world {last})");
            last = want;
            var g = new WorldGenerator(77, size, size);
            Assert.Equal(want, g.Caves.Sites.Count, $"{size} m: every instance has its place");
            if (size >= 10000) Assert.Equal(want, g.Caves.Open.Count(), $"{size} m: every cave has an entrance");
            foreach (var a in g.Caves.Sites)
                foreach (var b in g.Caves.Sites)
                    if (a.Id < b.Id) Assert.False(a.OriginX < b.MaxX && b.OriginX < a.MaxX && a.OriginZ < b.MaxZ && b.OriginZ < a.MaxZ, $"{size} m: regions {a.Id} and {b.Id} apart");
        }
        Assert.Equal(CaveRules.CountFor(d, 25000, 25000), CaveRules.CountFor(d, 12500, 50000), "the area counts");
    }

    static void Worlds()
    {
        var d = Load();
        foreach (var (seed, size, map) in new[] { (1, 10000, MapType.Continent), (2, 10000, MapType.SmallIslands), (3, 10000, MapType.BigIslands), (4, 25000, MapType.Continent), (5, 25000, MapType.Rivers) })
        {
            var g = new WorldGenerator(seed, size, size, map);
            var open = g.Caves.Open.OrderBy(s => Away(g, s)).ToList();
            string name = $"{map} {size} seed {seed}";
            Assert.True(open.Count > 0, $"{name}: caves");
            Assert.Equal(1, open[0].Level, $"{name}: the nearest cave ({Away(g, open[0]):0} m) is easy");
            foreach (var s in open.Skip(1))
            {
                Assert.Equal(CaveRules.LevelAt(d, Away(g, s)), s.Level, $"{name}: level of cave {s.Id}");
                Assert.Equal(CaveRules.LevelDef(d, s.Level).Extra, s.Extra.Count, $"{name}: additional monsters");
                Assert.Equal(s.Monsters.Count(), s.Monsters.Select(m => m.Index).Distinct().Count(), $"{name}: unique indices");
                Assert.True(s.Extra.All(m => s.Layout.IsFloor((int)m.X, (int)m.Z) && !m.Boss), $"{name}: on the floor");
            }
            if (size >= 25000) Assert.True(open.Select(s => s.Level).Distinct().Count() >= 4, $"{name}: levels step by step ({string.Join(",", open.Select(s => s.Level))})");
            if (size >= 25000) Assert.True(open[^1].Level >= 4, $"{name}: hard caves far out ({open[^1].Level})");
            var again = new WorldGenerator(seed, size, size, map);
            Assert.Equal(string.Join(";", g.Caves.Sites.Select(Text)), string.Join(";", again.Caves.Sites.Select(Text)), $"{name}: deterministic");
        }
        static string Text(CaveSite s) => FormattableString.Invariant($"{s.Id} {s.EntranceX} {s.EntranceZ} {s.Level} {string.Join(",", s.Extra)}");
    }

    static void Strength()
    {
        var d = Load();
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        var g = new WorldGenerator(1234, 10000, 10000);
        var far = g.Caves.Open.OrderByDescending(s => s.Level).First();
        var near = g.Caves.Open.OrderBy(s => Away(g, s)).First();
        Assert.True(far.Level >= 3, $"a far cave ({far.Level})");
        (float Hp, int Count, double Hurt, int Gold) Visit(CaveSite s)
        {
            var changes = new WorldChanges(1234) { Now = 1000 };
            var a = new GameAuthority(changes, new PileStore(), new NoNodes())
            {
                Events = new EventBus(), EnemyMode = EnemyMode.Normal, EnemySpawning = false, GroundAt = g.Height, Caves = g.Caves, AllowDebugCommands = true, Village = new VillageStore(),
            };
            var (ox, oz) = s.OutsidePos;
            a.AddPlayer(Me, new Inventory(16), ox, oz);
            a.Handle(Me, new CaveCommand(s.Id, CaveAction.Enter));
            Assert.True(a.CaveActive(s.Id), $"cave {s.Id} awake");
            int count = a.CaveUnits(s.Id).Count();
            var boss = a.CaveBoss(s.Id);
            float hp = CombatRules.MaxHealth(boss);
            // Beside the boss: the first slam lands.
            double hurt = 0;
            a.BossAttackLanded += (_, hits) => { if (hits > 0 && hurt == 0) hurt = 100 - a.VitalsOf(Me).Health; };
            a.Handle(Me, new DebugCaveCommand(s.Id, "kill"));
            a.UpdatePosition(Me, boss.X + 2, boss.Z, false);
            a.Handle(Me, new DebugCaveCommand(s.Id, "slam"));
            a.VitalsOf(Me).Set(100, 100, 100);
            for (int i = 0; i < 200 && hurt == 0; i++)
            {
                changes.Now += 0.05;
                a.UpdatePosition(Me, boss.X + 2, boss.Z, false);
                a.Tick(0.05);
            }
            // Enemies off: the cave is empty and its chest waits (the same loot as after the boss fell).
            List<ItemStack> chest = null;
            var b = new GameAuthority(changes, new PileStore(), new NoNodes())
            {
                Events = new EventBus(), EnemyMode = EnemyMode.Off, EnemySpawning = false, GroundAt = g.Height, Caves = g.Caves, Village = new VillageStore(),
            };
            b.CaveCleared += (_, c) => chest = c.ToList();
            b.AddPlayer(Me, new Inventory(16), ox, oz);
            b.Handle(Me, new CaveCommand(s.Id, CaveAction.Enter));
            return (hp, count, hurt, chest.Where(x => x.Item == "item.gold_nugget").Sum(x => x.Count));
        }
        var n = Visit(near);
        var f = Visit(far);
        var lv = CaveRules.LevelDef(d, far.Level);
        float mode = EnemyDatabase.Mode(EnemyMode.Normal).Health, plain = EnemyDatabase.Get(d.Boss.Kind).Health * mode;
        Assert.Near(plain, n.Hp, 0.5, "easy cave: the boss as before");
        Assert.Near(plain * lv.Health, f.Hp, 1, "far cave: more health");
        Assert.Equal(far.Layout.Spawns.Count + lv.Extra, f.Count, "far cave: more monsters");
        Assert.Equal(near.Layout.Spawns.Count, n.Count, "easy cave: no more monsters");
        Assert.True(n.Hurt > 0 && f.Hurt > n.Hurt * (1 + (lv.Damage - 1) * 0.5), $"far cave: the slam hurts more ({n.Hurt:0.0} -> {f.Hurt:0.0})");
        Assert.True(f.Gold >= Math.Round(2 * lv.Loot), $"far cave: more gold ({n.Gold} -> {f.Gold})");
    }

    static void Lookups()
    {
        Load();
        var g = new WorldGenerator(9, 50000, 50000);
        var c = g.Caves;
        var open = c.Open.ToList();
        var rnd = new Random(1);
        for (int i = 0; i < 40000; i++)
        {
            double x, z;
            if (i % 4 == 0) (x, z) = (g.MinX + rnd.NextDouble() * g.Width, g.MinZ + rnd.NextDouble() * g.Depth);
            else if (i % 4 == 1)
            {
                var s = c.Sites[rnd.Next(c.Sites.Count)];
                (x, z) = (s.OriginX - 20 + rnd.NextDouble() * (s.SizeX + 40), s.OriginZ - 20 + rnd.NextDouble() * (s.SizeZ + 40));
            }
            else
            {
                var s = open[rnd.Next(open.Count)];
                (x, z) = (s.EntranceX + (rnd.NextDouble() - 0.5) * 50, s.EntranceZ + (rnd.NextDouble() - 0.5) * 50);
                bool close = open.Any(o => Math.Abs(o.EntranceX - x) <= CaveWorld.ShapeRadius && Math.Abs(o.EntranceZ - z) <= CaveWorld.ShapeRadius);
                if ((s.EntranceX - x) * (s.EntranceX - x) + (s.EntranceZ - z) * (s.EntranceZ - z) < 36) Assert.True(c.ClearAt(x, z), "the pad is clear");
                if (!close) Assert.True(!c.ClearAt(x, z) && c.ShapeHeight(x, z, 7f) == 7f, "nothing shaped away from a mouth");
            }
            Assert.True(c.SiteAt(x, z) == c.Sites.FirstOrDefault(s => s.Contains(x, z)), $"site at {x:0}, {z:0}");
        }
        foreach (var s in open) Assert.Near(s.EntranceHeight, c.ShapeHeight(s.OutsidePos.X, s.OutsidePos.Z, s.EntranceHeight + 3), 0.01, "the path in front is flattened");
    }
}
