using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.World;

namespace ModularSandbox.CoreTests;

/// <summary>0.16 caves: data, the room generator (deterministic, connected, boss room reachable), where caves lie in the
/// world, entering and leaving, waking and sleeping, monsters that stay dead, the boss with its slam, chest, clearing,
/// respawn, saves, and that workers never enter.</summary>
public static class CaveTests
{
    const int Me = NetConst.HostNetId;
    const int Seed = 1234;

    public static void Register(Action<string, Action> add)
    {
        add("caves: caves.json and the cave creatures load; loot items exist; the rune hook is optional", Data);
        add("caves: the room generator is deterministic for a seed and differs between seeds", Deterministic);
        add("caves: every layout is connected, the boss room is reachable and holds the boss and the chest", Connected);
        add("caves: instances lie in the deep sea of the world corners, entrances on hills; heights and walls", WorldPlacement);
        add("caves: enter at the entrance (not from afar), the cave wakes, leave at the exit, it sleeps when empty", EnterLeave);
        add("caves: killed monsters stay dead; the boss falls: cleared, chest, loot to the inventory; respawn later", BossAndChest);
        add("caves: the boss slams the ground: warning first, damage only inside the circle", BossSlam);
        add("caves 0.40: slam and club sweep take turns; the boss stands still; exactly the announced area hurts, at the announced tick", BossAttacks40);
        add("caves: caves.json state round trip, snapshot; workers are never ordered into a cave", SavesAndWorkers);
        add("caves 0.31: mouths at a cliff face, open ground in front, terrain shaped, nothing grows there, settlements stay", CliffMouths);
        add("caves 0.34: cave minimap bits: reveal around the hero, not through walls, encode/decode, store round trip", MapRules);
        add("caves 0.34: the authority reveals per player and cave, sends only to that player, keeps it after leaving; saved (sync = capture), old files load", MapAuthority);
        Cave38Tests.Register(add); // 0.38: real caves (walls, ceiling, decoration; Cave38Tests.cs)
    }

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            facts = default;
            return false;
        }
    }

    sealed class Sink : IEventSink
    {
        public readonly List<(int To, GameEvent E)> Sent = new();
        public void Send(int netId, GameEvent e) => Sent.Add((netId, e));
        public void Broadcast(GameEvent e) => Sent.Add((0, e));
        public IEnumerable<T> Of<T>() => Sent.Select(s => s.E).OfType<T>();
    }

    static WorldGenerator _gen;

    static void LoadData()
    {
        EnemyDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "enemies.json")));
        CaveDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "caves.json")));
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
    }

    static WorldGenerator Gen() => _gen ??= new WorldGenerator(Seed, 4096, 4096);

    sealed class W
    {
        public GameAuthority A;
        public WorldChanges Changes;
        public Sink Sink;
        public Inventory Inv;
        public CaveSite Site;
    }

    static W Setup(EnemyMode mode = EnemyMode.Normal)
    {
        LoadData();
        var gen = Gen();
        var w = new W { Changes = new WorldChanges(Seed) { Now = 1000 }, Sink = new Sink(), Inv = new Inventory(16) };
        w.A = new GameAuthority(w.Changes, new PileStore(), new NoNodes())
        {
            Sink = w.Sink, Events = new EventBus(), EnemyMode = mode, EnemySpawning = false, GroundAt = gen.Height, Caves = gen.Caves,
            AllowDebugCommands = true,
        };
        w.A.Village = new VillageStore();
        w.Site = gen.Caves.Open.First();
        var (ox, oz) = w.Site.OutsidePos;
        w.A.AddPlayer(Me, w.Inv, ox, oz);
        return w;
    }

    static void Run(W w, double seconds, Func<bool> until = null)
    {
        for (double t = 0; t < seconds; t += 0.05)
        {
            w.Changes.Now += 0.05;
            w.A.Tick(0.05);
            if (until != null && until()) return;
        }
    }

    static (double X, double Z) Pos(W w)
    {
        w.A.TryGetPosition(Me, out double x, out double z);
        return (x, z);
    }

    // ---------------------------------------------------------------- tests

    static void Data()
    {
        LoadData();
        var d = CaveDatabase.Data;
        Assert.True(d.Count > 0 && d.Width >= 16 && d.Cell >= 1 && d.RoomsMax >= d.RoomsMin, "numbers");
        Assert.True(d.Enemies.Count >= 3, "enemy pool");
        foreach (var e in d.Enemies) Assert.True(EnemyDatabase.Get(e.Kind) != null, $"cave kind {e.Kind} in enemies.json");
        var boss = EnemyDatabase.Get(d.Boss.Kind);
        Assert.True(boss != null && boss.Health >= 200, "boss kind with much health");
        foreach (var g in d.Boss.Guards) Assert.True(EnemyDatabase.Get(g) != null, $"guard {g}");
        foreach (var l in d.Loot) Assert.True(ItemDatabase.Get(l.Item) != null, $"loot item {l.Item}");
        foreach (var k in new[] { "bat", "spider", "skeleton" })
        foreach (var l in EnemyDatabase.Get(k).Loot)
            Assert.True(ItemDatabase.Get(l.Item) != null, $"{k} loot {l.Item}");
        Assert.Equal("Fledermausgrotte", CaveRules.NameOf(0), "German name");
        var loot = CaveRules.BossLoot(d, 77);
        Assert.True(loot.Any(s => s.Item == "item.iron_ore") && loot.Any(s => s.Item == "item.gold_nugget"), "ore and gold in the chest");
        Assert.Equal(string.Join(",", loot), string.Join(",", CaveRules.BossLoot(d, 77)), "loot deterministic");
        // The rune hook (TODO merge): when set, a rune can come; unset nothing breaks.
        CaveRules.RuneLoot = _ => new List<ItemStack> { new("item.flint", 1) };
        bool any = Enumerable.Range(0, 20).Any(i => CaveRules.BossLoot(d, i).Count > CaveRules.BossLoot(new CaveData { Loot = d.Loot, RuneChance = 0 }, i).Count);
        CaveRules.RuneLoot = null;
        Assert.True(any, "rune hook adds to the chest");
        CaveDatabase.LoadFromJson("{ \"count\": 3 }");
        Assert.True(CaveDatabase.Data.Count == 3 && CaveDatabase.Data.Enemies.Count > 0, "partial file keeps the defaults");
        CaveDatabase.Reset();
    }

    static void Deterministic()
    {
        LoadData();
        var a = CaveGenerator.Generate(42);
        var b = CaveGenerator.Generate(42);
        Assert.True(a.Floor.SequenceEqual(b.Floor), "same floor");
        Assert.Equal(string.Join(";", a.Spawns), string.Join(";", b.Spawns), "same monsters");
        Assert.Equal(a.Exit, b.Exit, "same exit");
        var c = CaveGenerator.Generate(43);
        Assert.False(a.Floor.SequenceEqual(c.Floor), "another seed, another cave");
        // Two generators of a world agree on the caves (server and client).
        var g1 = new WorldGenerator(99, 4096, 4096);
        var g2 = new WorldGenerator(99, 4096, 4096);
        Assert.Equal(g1.Caves.Sites.Count, g2.Caves.Sites.Count, "same number of caves");
        for (int i = 0; i < g1.Caves.Sites.Count; i++)
        {
            var s1 = g1.Caves.Sites[i];
            var s2 = g2.Caves.Sites[i];
            Assert.True(s1.OriginX == s2.OriginX && s1.EntranceX == s2.EntranceX && s1.EntranceZ == s2.EntranceZ && s1.Layout.Floor.SequenceEqual(s2.Layout.Floor), $"cave {i} identical");
        }
    }

    static void Connected()
    {
        LoadData();
        var d = CaveDatabase.Data;
        for (int seed = 0; seed < 300; seed++)
        {
            var l = CaveGenerator.Generate(seed);
            Assert.True(l.Connected(), $"seed {seed}: every floor cell reachable from the exit");
            Assert.True(l.Rooms.Count >= 3 && l.Rooms.Count <= d.RoomsMax, $"seed {seed}: room count {l.Rooms.Count}");
            var dist = l.Distances(l.Exit.X, l.Exit.Z);
            var boss = l.Spawns.Single(s => s.Boss);
            int bd = dist[(int)boss.Z * l.Width + (int)boss.X];
            Assert.True(bd > 0, $"seed {seed}: boss reachable");
            var br = l.Rooms[l.BossRoom];
            Assert.True(boss.X >= br.X && boss.X < br.X + br.W && boss.Z >= br.Z && boss.Z < br.Z + br.D, $"seed {seed}: boss in the boss room");
            Assert.True(l.IsFloor((int)l.Chest.X, (int)l.Chest.Z) && dist[(int)l.Chest.Z * l.Width + (int)l.Chest.X] > 0, $"seed {seed}: chest reachable");
            Assert.True(l.StartRoom != l.BossRoom, "start and boss room differ");
            foreach (var s in l.Spawns) Assert.True(l.IsFloor((int)s.X, (int)s.Z), $"seed {seed}: monster {s.Index} on the floor");
            foreach (var (tx, tz) in l.Torches) Assert.True(l.IsFloor((int)Math.Floor(tx), (int)Math.Floor(tz)), $"seed {seed}: torch on the floor");
            Assert.Equal(l.Spawns.Count, l.Spawns.Select(s => s.Index).Distinct().Count(), "unique spawn indices");
            // The boss room is the deepest part: farther from the exit than the average room.
            double avg = l.Rooms.Average(r => (double)Math.Max(0, dist[(int)r.CenterZ * l.Width + (int)r.CenterX]));
            Assert.True(bd >= avg * 0.9, $"seed {seed}: boss room deep ({bd} vs {avg:0})");
        }
    }

    static void WorldPlacement()
    {
        LoadData();
        var gen = Gen();
        var caves = gen.Caves;
        Assert.True(caves.Sites.Count == CaveDatabase.Data.Count, $"all {CaveDatabase.Data.Count} instances placed ({caves.Sites.Count})");
        var open = caves.Open.ToList();
        Assert.True(open.Count >= 3, $"entrances found ({open.Count})");
        foreach (var s in caves.Sites)
        {
            Assert.True(gen.HeightWithoutCaves(s.OriginX + s.SizeX / 2, s.OriginZ + s.SizeZ / 2) < -6f, $"cave {s.Id} lies in the deep sea");
            Assert.True(gen.InBounds(s.OriginX, s.OriginZ) && gen.InBounds(s.MaxX, s.MaxZ), $"cave {s.Id} inside the world");
            var (ex, ez) = s.ExitPos;
            Assert.Near(s.Floor, gen.Height(ex, ez), CaveShape.BumpHeight + 0.01, "exit on the floor"); // 0.38: gentle floor bumps
            Assert.Near(s.WallTop, gen.Height(s.OriginX + 1, s.OriginZ + 1), 1e-4, "rock at the margin");
            Assert.True(!caves.WallAt(ex, ez, 0.3) && caves.WallAt(s.OriginX + 1, s.OriginZ + 1, 0.3), "walls");
            Assert.True(caves.SiteAt(ex, ez) == s, "site lookup");
            foreach (var o in caves.Sites)
                if (o != s) Assert.False(o.Contains(ex, ez), "regions do not overlap");
        }
        // The first cave lies within reach of the spawn (fine search there), in both a small and a big world.
        foreach (var g in new[] { gen, new WorldGenerator(Seed, 16384, 16384) })
        {
            var (spx, spz) = g.FindSpawn();
            double nearest = g.Caves.Open.Min(s => Math.Sqrt((s.EntranceX - spx) * (s.EntranceX - spx) + (s.EntranceZ - spz) * (s.EntranceZ - spz)));
            Assert.True(nearest <= CaveDatabase.Data.FirstNear + 1, $"a cave near the spawn ({nearest:0} m)");
        }
        foreach (var s in open)
        {
            float h = gen.Height(s.EntranceX, s.EntranceZ);
            Assert.True(h >= 10f, $"entrance {s.Id} in the hills ({h:0.0} m)");
            Assert.False(caves.InCave(s.EntranceX, s.EntranceZ), "entrance outside the instances");
            var (ox, oz) = s.OutsidePos;
            Assert.True(gen.Height(ox, oz) > 0.5f, "dry ground in front of the mouth");
            foreach (var o in open)
                if (o != s) Assert.True(Math.Sqrt((o.EntranceX - s.EntranceX) * (o.EntranceX - s.EntranceX) + (o.EntranceZ - s.EntranceZ) * (o.EntranceZ - s.EntranceZ)) >= CaveDatabase.Data.MinSpacing - 1, "entrances apart");
        }
        Assert.False(gen.InCave(0, 0), "the world centre is no cave");
    }

    static void EnterLeave()
    {
        var w = Setup();
        var s = w.Site;
        w.A.Handle(Me, new DebugCaveCommand(s.Id, "teleport"));
        // From afar: refused.
        w.A.UpdatePosition(Me, s.EntranceX + 40, s.EntranceZ, false);
        w.A.Handle(Me, new CaveCommand(s.Id, CaveAction.Enter));
        Assert.False(s.Contains(Pos(w).X, Pos(w).Z), "too far: still outside");
        Assert.True(w.Sink.Of<NoticeEvent>().Any(n => n.Text == GameAuthority.TextTooFar), "too far notice");
        var (ox, oz) = s.OutsidePos;
        w.A.UpdatePosition(Me, ox, oz, false);
        w.A.Handle(Me, new CaveCommand(s.Id, CaveAction.Enter));
        var (x, z) = Pos(w);
        Assert.True(s.Contains(x, z) && s.FloorAt(x, z), "inside on the floor");
        Assert.True(w.Sink.Of<CaveTravelEvent>().Any(t => t.Inside && t.Cave == s.Id), "travel event");
        Assert.True(w.A.CaveActive(s.Id) && w.A.CaveUnits(s.Id).Count() == s.Layout.Spawns.Count, "the cave woke with all its monsters");
        Assert.True(w.A.CaveUnits(s.Id).All(u => s.Contains(u.X, u.Z) && s.FloorAt(u.X, u.Z)), "monsters inside on the floor");
        Assert.Equal(s.Id, w.A.CaveOf(Me), "CaveOf");
        var (ex, ez) = s.ExitPos;
        w.A.UpdatePosition(Me, ex, ez, false);
        w.A.Handle(Me, new CaveCommand(s.Id, CaveAction.Leave));
        Assert.True(!s.Contains(Pos(w).X, Pos(w).Z) && w.Sink.Of<CaveTravelEvent>().Any(t => !t.Inside), "left at the exit");
        Run(w, CaveDatabase.Data.SleepSeconds + 1.5);
        Assert.False(w.A.CaveActive(s.Id), "empty cave sleeps");
        Assert.False(w.A.Units.All.Any(u => s.Contains(u.X, u.Z)), "its monsters are gone");
    }

    static void BossAndChest()
    {
        var w = Setup();
        var s = w.Site;
        var (ox, oz) = s.OutsidePos;
        w.A.UpdatePosition(Me, ox, oz, false);
        w.A.Handle(Me, new CaveCommand(s.Id, CaveAction.Enter));
        int before = w.A.CaveUnits(s.Id).Count();
        w.A.Handle(Me, new DebugCaveCommand(s.Id, "kill"));
        var state = w.A.CaveStates.Get(s.Id);
        Assert.Equal(before - 1, state.Killed.Count, "all but the boss killed");
        Assert.True(w.A.CaveBoss(s.Id) != null && !state.Cleared, "boss alive");
        // Leave: after SleepSeconds the cave sleeps, its units are gone.
        var (ex, ez) = s.ExitPos;
        w.A.UpdatePosition(Me, ex, ez, false);
        w.A.Handle(Me, new CaveCommand(s.Id, CaveAction.Leave));
        Assert.False(s.Contains(Pos(w).X, Pos(w).Z), "left the cave");
        Run(w, CaveDatabase.Data.SleepSeconds + 1.5);
        Assert.False(w.A.CaveActive(s.Id), "sleeps");
        Assert.False(w.A.Units.All.Any(u => s.Contains(u.X, u.Z)), "no units left inside");
        // Back in: only the boss wakes.
        (ox, oz) = s.OutsidePos;
        w.A.UpdatePosition(Me, ox, oz, false);
        w.A.Handle(Me, new CaveCommand(s.Id, CaveAction.Enter));
        Assert.Equal(1, w.A.CaveUnits(s.Id).Count(), "killed monsters stay dead");
        // The chest is locked while the boss lives.
        var (cx, cz) = s.ChestPos;
        w.A.UpdatePosition(Me, cx, cz + 1, false);
        w.A.Handle(Me, new CaveCommand(s.Id, CaveAction.OpenChest));
        Assert.True(w.Sink.Of<NoticeEvent>().Any(n => n.Text == CaveRules.TextChestLocked), "locked");
        // Boss down (the hero's hits).
        var boss = w.A.CaveBoss(s.Id);
        w.A.Handle(Me, new DebugCaveCommand(s.Id, "boss-low"));
        w.A.UpdatePosition(Me, boss.X + 0.9, boss.Z, false);
        w.Inv.Add("item.spear", 1);
        for (int i = 0; i < 40 && w.A.Units.Get(boss.Id) != null; i++)
        {
            w.A.UpdatePosition(Me, boss.X + 0.9, boss.Z, false);
            w.A.Handle(Me, new HitEnemyCommand(boss.Id));
            w.Changes.Now += 2;
        }
        Assert.True(w.A.Units.Get(boss.Id) == null, "boss fell");
        state = w.A.CaveStates.Get(s.Id);
        Assert.True(state.Cleared && state.Chest.Count > 0, "cleared, chest filled");
        Assert.True(w.Sink.Of<CaveStateEvent>().Any(e => e.State.Cleared), "state broadcast");
        w.A.UpdatePosition(Me, cx, cz + 1, false);
        int ore = w.Inv.Count("item.iron_ore");
        w.A.Handle(Me, new CaveCommand(s.Id, CaveAction.OpenChest));
        Assert.True(w.Inv.Count("item.iron_ore") > ore && w.Inv.Count("item.gold_nugget") > 0, "ore and gold in the inventory");
        state = w.A.CaveStates.Get(s.Id);
        Assert.True(state.Chest.Count == 0 && state.Looted, "chest empty");
        // Respawn after RespawnSeconds (while nobody is inside).
        w.A.UpdatePosition(Me, ex, ez, false);
        w.A.Handle(Me, new CaveCommand(s.Id, CaveAction.Leave));
        w.A.Handle(Me, new DebugCaveCommand(s.Id, "respawn-due"));
        Run(w, 1.0);
        state = w.A.CaveStates.Get(s.Id);
        Assert.True(!state.Cleared && state.Killed.Count == 0, "monsters moved in again");
    }

    static void BossSlam()
    {
        var w = Setup();
        var s = w.Site;
        var (ox, oz) = s.OutsidePos;
        w.A.UpdatePosition(Me, ox, oz, false);
        w.A.Handle(Me, new CaveCommand(s.Id, CaveAction.Enter));
        w.A.Handle(Me, new DebugCaveCommand(s.Id, "kill"));
        var boss = w.A.CaveBoss(s.Id);
        var def = CaveDatabase.Data.Boss;
        float hp = w.A.VitalsOf(Me).Health;
        // Stand next to the boss until the warning comes; then step out of the circle.
        Run(w, def.SlamEvery + 1, () =>
        {
            w.A.UpdatePosition(Me, boss.X + 1.0, boss.Z, false);
            return w.Sink.Of<BossSlamEvent>().Any();
        });
        var slam = w.Sink.Of<BossSlamEvent>().FirstOrDefault();
        Assert.True(slam != null && slam.Radius > 1 && slam.Seconds > 0.5f, "warning circle sent");
        float atWarning = w.A.VitalsOf(Me).Health;
        // Out of the circle and out of the boss's reach: no slam damage.
        double away = slam.Radius + 6;
        var pos = s.FloorAt(slam.X + away, slam.Z) ? (slam.X + away, slam.Z) : (slam.X - away, slam.Z);
        Run(w, slam.Seconds + 0.2, () =>
        {
            w.A.UpdatePosition(Me, pos.Item1, pos.Item2, false);
            return false;
        });
        Assert.True(w.A.VitalsOf(Me).Health >= atWarning - 0.01f || !s.FloorAt(pos.Item1, pos.Item2), "dodged");
        // Next slam: stay inside.
        w.Sink.Sent.Clear();
        float before = w.A.VitalsOf(Me).Health;
        // 0.40: the slam takes turns with the club sweep, so it is the next but one attack.
        Run(w, 2 * (def.SlamEvery + def.SlamDelay + 3), () =>
        {
            w.A.VitalsOf(Me).Set(100, 100, 100);
            w.A.UpdatePosition(Me, boss.X + 0.6, boss.Z, false);
            return w.Sink.Of<CombatHitEvent>().Any(h => h.TargetNet == Me && Math.Abs(h.Amount - def.SlamDamage) < 0.01f);
        });
        Assert.True(w.Sink.Of<CombatHitEvent>().Any(h => h.TargetNet == Me && Math.Abs(h.Amount - def.SlamDamage) < 0.01f), $"slam hit inside (hp {before} → {w.A.VitalsOf(Me).Health})");
    }

    /// <summary>0.40: both special attacks: the hit area is the announced one (to 5 cm), the time too, and he keeps his place.</summary>
    static void BossAttacks40()
    {
        Assert.True(BossAttackRules.InArea(0, 0, 0, 4, 140, 0, -3.9), "straight ahead (facing 0 = -Z)");
        Assert.True(!BossAttackRules.InArea(0, 0, 0, 4, 140, 0, 1), "behind");
        Assert.True(!BossAttackRules.InArea(0, 0, 0, 4, 140, 0, -4.1), "too far");
        double half = 70 * Math.PI / 180;
        Assert.True(BossAttackRules.InArea(0, 0, 0, 4, 140, 3 * Math.Sin(half - 0.02), -3 * Math.Cos(half - 0.02)), "just inside the side");
        Assert.True(!BossAttackRules.InArea(0, 0, 0, 4, 140, 3 * Math.Sin(half + 0.02), -3 * Math.Cos(half + 0.02)), "just outside the side");
        Assert.True(BossAttackRules.InArea(0, 0, 3.1, 4, 140, 0.2, 3) && BossAttackRules.InArea(0, 0, -3.1, 4, 140, -0.2, 3), "across the ±180° seam");
        Assert.True(BossAttackRules.InArea(5, 5, 1, 3.6, 360, 5, 8.6 - 1e-6), "a circle has no direction");
        Assert.True(BossAttackRules.Label(BossAttack.Slam) != BossAttackRules.Label(BossAttack.Sweep), "different texts");

        var w = Setup();
        var s = w.Site;
        var def = CaveDatabase.Data.Boss;
        Assert.True(def.SweepRadius > 2 && def.SweepArc is > 60 and < 200 && def.SweepDelay >= 1 && def.SweepDamage > 0, "sweep numbers");
        var (ox, oz) = s.OutsidePos;
        w.A.UpdatePosition(Me, ox, oz, false);
        w.A.Handle(Me, new CaveCommand(s.Id, CaveAction.Enter));
        w.A.Handle(Me, new DebugCaveCommand(s.Id, "kill"));
        var boss = w.A.CaveBoss(s.Id);
        var landed = new List<(BossSlamEvent E, int Hits)>();
        w.A.BossAttackLanded += (e, hits) => landed.Add((e, hits));
        var seen = new List<string>();
        // Where the hero waits for the impact, as (share of the radius, degrees off the facing); expected hit or not.
        var cases = new (double R, double Turn, bool Slam, bool Sweep)[] { (0.98, 0, true, true), (1.02, 0, false, false), (0.5, 180, true, false), (0.5, 66, true, true), (0.5, 74, true, false) };
        foreach (var k in cases)
            for (int round = 0; round < 2; round++)
            {
                // Next to the boss until he starts; alternate attacks.
                int before = w.Sink.Of<BossSlamEvent>().Count();
                Run(w, def.SlamEvery + 4, () =>
                {
                    w.A.VitalsOf(Me).Set(100, 100, 100);
                    w.A.UpdatePosition(Me, boss.X + 0.5, boss.Z, false);
                    return w.Sink.Of<BossSlamEvent>().Count() > before;
                });
                var e = w.Sink.Of<BossSlamEvent>().Last();
                Assert.True(w.Sink.Of<BossSlamEvent>().Count() == before + 1, "an attack was announced");
                bool sweep = e.Kind == (int)BossAttack.Sweep;
                seen.Add(sweep ? "w" : "s");
                Assert.True(e.Seconds == (sweep ? def.SweepDelay : def.SlamDelay) && e.Radius == (sweep ? def.SweepRadius : def.SlamRadius) && (sweep ? e.Arc == def.SweepArc : e.Arc >= 360), "the event carries the numbers");
                double a = e.Facing + k.Turn * Math.PI / 180, r = e.Radius * k.R;
                double px = e.X - Math.Sin(a) * r, pz = e.Z - Math.Cos(a) * r;
                int n = landed.Count, ticks = 0;
                w.A.VitalsOf(Me).Set(100, 100, 100);
                Run(w, e.Seconds + 1, () =>
                {
                    if (landed.Count == n) ticks++;
                    w.A.UpdatePosition(Me, px, pz, false);
                    Assert.True(landed.Count > n || (Math.Abs(boss.X - e.X) < 1e-6 && Math.Abs(boss.Z - e.Z) < 1e-6 && Math.Abs(boss.Facing - e.Facing) < 1e-4), "he stands still and keeps his direction");
                    return landed.Count > n;
                });
                Assert.True(landed.Count == n + 1, "it came down");
                Assert.True(Math.Abs((ticks + 1) * 0.05 - e.Seconds) <= 0.051, $"at the announced time ({(ticks + 1) * 0.05:0.00} s of {e.Seconds})");
                bool hit = landed[^1].Hits == 1, want = sweep ? k.Sweep : k.Slam;
                Assert.True(hit == want, $"{(sweep ? "sweep" : "slam")} at {k.R:0.00} r, {k.Turn:0} degrees: hit {hit}, wanted {want}");
                Assert.True(w.A.VitalsOf(Me).Health < 99 == want, "damage fits");
            }
        Assert.True(string.Concat(seen).Contains("sw") && string.Concat(seen).Contains("ws") && !string.Concat(seen).Contains("ss"), "they take turns: " + string.Concat(seen));
    }

    static void SavesAndWorkers()
    {
        var store = new CaveStore();
        var st = store.Of(3);
        st.Cleared = true;
        st.ClearedAt = 55;
        st.Killed.AddRange(new[] { 1, 4 });
        st.Chest.Add(new ItemStack("item.gold_nugget", 3));
        string folder = Program.NewTempFolder("caves");
        store.Save(folder);
        Assert.True(store.LastError == null, "saved: " + store.LastError);
        var back = new CaveStore();
        back.Load(folder);
        var b = back.Get(3);
        Assert.True(back.FromFile && b != null && b.Cleared && b.ClearedAt == 55 && b.Killed.SequenceEqual(new[] { 1, 4 }) && b.Chest.Single().Count == 3, "round trip");
        var empty = new CaveStore();
        empty.Load(Program.NewTempFolder("nocaves"));
        Assert.True(!empty.FromFile && !empty.All.Any(), "old worlds: no file, untouched caves");

        var w = Setup();
        w.A.CaveStates.Of(w.Site.Id).Visited = true;
        Assert.True(w.A.Snapshot().Caves.Any(c => c.Id == w.Site.Id && c.Visited), "snapshot carries the states");
        var mirror = new ClientMirror(new WorldChanges(Seed), new PileStore(), new Inventory(8), 2, _ => { });
        mirror.ApplySnapshot(w.A.Snapshot());
        Assert.True(mirror.Caves.Get(w.Site.Id)?.Visited == true, "client mirror");
        mirror.Deliver(new CaveStateEvent(new CaveState { Id = w.Site.Id, Cleared = true }));
        Assert.True(mirror.Caves.Get(w.Site.Id).Cleared, "state event");

        var units = w.A.Units;
        var worker = units.Add(new Unit { Team = VillageRules.DefaultTeam, Kind = UnitRules.Worker, X = w.Site.OutsidePos.X, Z = w.Site.OutsidePos.Z });
        var (ex, ez) = w.Site.ExitPos;
        w.A.Handle(Me, new UnitOrderCommand(new List<long> { worker.Id }, UnitOrder.Move, ex, ez));
        Assert.True(w.Sink.Of<NoticeEvent>().Any(n => n.Text == CaveRules.TextNoWorkers), "refused");
        Assert.True(worker.Order != UnitOrder.Move, "the worker did not take the order");
        Assert.True(w.A.Caves.WallAt(w.Site.OriginX + 2, w.Site.OriginZ + 2, 0.25), "walls are unit obstacles");
    }

    static void CliffMouths()
    {
        LoadData();
        foreach (int seed in new[] { Seed, 7, 4242, 31337 })
        {
            var gen = seed == Seed ? Gen() : new WorldGenerator(seed, 8192, 8192);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            int legacy = gen.Caves.LegacyEntrances.Count;
            long legacyMs = watch.ElapsedMilliseconds;
            var open = gen.Caves.Open.ToList();
            long ms = watch.ElapsedMilliseconds - legacyMs;
            Console.WriteLine($"    seed {seed}: {open.Count} mouths in {ms} ms (with the settlements), 0.16 places {legacy} in {legacyMs} ms");
            Assert.True(open.Count >= Math.Min(3, gen.Caves.LegacyEntrances.Count), $"seed {seed}: mouths found ({open.Count})");
            foreach (var s in open)
            {
                var (fx, fz) = s.FrontDir;
                double bx = -fx, bz = -fz;
                float h = gen.Height(s.EntranceX, s.EntranceZ);
                Assert.Near(s.EntranceHeight, h, 0.05, $"cave {s.Id}: the pad lies at the mouth's height");
                Assert.True(gen.BaseHeight(s.EntranceX + bx * 8, s.EntranceZ + bz * 8) - s.EntranceHeight >= 5f, $"cave {s.Id}: a cliff rises behind the mouth");
                Assert.True(gen.Height(s.EntranceX + bx * 2.5, s.EntranceZ + bz * 2.5) - h >= 3f, $"cave {s.Id}: the shaped rock face stands right behind the opening");
                for (double d = 1; d <= 9; d += 1)
                {
                    float g = gen.Height(s.EntranceX + fx * d, s.EntranceZ + fz * d);
                    Assert.True(Math.Abs(g - h) < 0.6f, $"cave {s.Id}: the path in front is flat ({d} m: {g - h:0.00})");
                    Assert.True(gen.AtCaveMouth(s.EntranceX + fx * d, s.EntranceZ + fz * d), $"cave {s.Id}: nothing grows on the path");
                }
                for (double d = 10; d <= 18; d += 2)
                    Assert.True(gen.BaseHeight(s.EntranceX + fx * d, s.EntranceZ + fz * d) - h < 2.5f, $"cave {s.Id}: no hill in front ({d} m)");
                Assert.False(gen.InSettlement(s.EntranceX, s.EntranceZ), $"cave {s.Id}: not in an NPC settlement");
                Assert.True(gen.Caves.BlocksMouth((int)Math.Floor(s.EntranceX + fx * 4) - 1, (int)Math.Floor(s.EntranceZ + fz * 4) - 1,
                    (int)Math.Floor(s.EntranceX + fx * 4) + 1, (int)Math.Floor(s.EntranceZ + fz * 4) + 1), $"cave {s.Id}: no building on the path");
                Assert.False(gen.AtCaveMouth(s.EntranceX + 40, s.EntranceZ + 40), "trees grow away from the mouth");
            }
            // The settlements keep the 0.16 entrance places for their distance check: same sites as without the new mouths.
            Assert.True(gen.Caves.LegacyEntrances.Count >= 1, "the 0.16 places are known");
        }
    }

    // ---------------------------------------------------------------- 0.34 cave minimap

    static void MapRules()
    {
        LoadData();
        var lay = CaveGenerator.Generate(42);
        var bits = CaveMapRules.New(lay);
        Assert.Equal((lay.Width * lay.Depth + 7) / 8, bits.Length, "one bit per cell");
        var start = lay.Rooms[lay.StartRoom];
        int cx = (int)start.CenterX, cz = (int)start.CenterZ;
        Assert.True(lay.IsFloor(cx, cz), "start room centre is floor");
        int added = CaveMapRules.Reveal(lay, bits, cx, cz);
        int r = CaveMapRules.RevealRadius;
        Assert.True(added > 0 && added == CaveMapRules.Count(bits) && added <= (2 * r + 1) * (2 * r + 1), $"revealed around the hero ({added})");
        Assert.True(CaveMapRules.Explored(lay, bits, cx, cz), "own cell explored");
        Assert.Equal(0, CaveMapRules.Reveal(lay, bits, cx, cz), "nothing new from the same cell");
        for (int z = 0; z < lay.Depth; z++)
        for (int x = 0; x < lay.Width; x++)
            if (CaveMapRules.Explored(lay, bits, x, z))
            {
                Assert.True((x - cx) * (x - cx) + (z - cz) * (z - cz) <= r * r, $"cell {x},{z} within the radius");
                Assert.True(CaveMapRules.Visible(lay, cx, cz, x, z), $"cell {x},{z} in sight");
            }
        // A wall hides what lies behind it: a line through rock is not visible.
        bool blockedSeen = false;
        for (int z = 0; z < lay.Depth && !blockedSeen; z++)
        for (int x = 0; x < lay.Width && !blockedSeen; x++)
            if (lay.IsFloor(x, z) && Math.Abs(x - cx) + Math.Abs(z - cz) <= r && !CaveMapRules.Visible(lay, cx, cz, x, z))
            {
                blockedSeen = true;
                Assert.False(CaveMapRules.Explored(lay, bits, x, z), $"floor {x},{z} behind rock stays dark");
            }
        Assert.Equal(0, CaveMapRules.Reveal(lay, CaveMapRules.New(lay), -3, 5), "outside the layout: nothing");
        Assert.True(CaveMapRules.FloorCount(lay, bits) > 0 && CaveMapRules.FloorCount(lay, bits) <= CaveMapRules.Count(bits), "floor count");
        // Encode / decode.
        var back = CaveMapRules.Decode(CaveMapRules.Encode(bits), lay);
        Assert.True(back.SequenceEqual(bits), "round trip");
        Assert.Equal(0, CaveMapRules.Count(CaveMapRules.Decode("not base64 !!", lay)), "broken text = nothing explored");
        Assert.Equal(bits.Length, CaveMapRules.Decode("", lay).Length, "empty text fits the layout");
        // Store: per player and cave.
        var store = new CaveMapStore();
        Array.Copy(bits, store.Of("anna", 2, lay), bits.Length);
        Assert.True(store.Get("bert", 2) == null && store.Get("anna", 3) == null, "other players and caves have nothing");
        var data = store.ToData();
        Assert.True(data.Count == 1 && data[0].Player == "anna" && data[0].Cave == 2, "only explored maps are saved");
        var loaded = new CaveMapStore();
        loaded.LoadData(data.Append(new CaveMapData { Player = "x", Cave = 1, Cells = "%%%" }).Append(null));
        Assert.True(loaded.Of("anna", 2, lay).SequenceEqual(bits) && loaded.Get("x", 1) == null, "store round trip; broken entries skipped");
    }

    static void MapAuthority()
    {
        var w = Setup();
        var s = w.Site;
        const int Other = 2;
        w.A.SetPlayerId(Me, "anna");
        w.A.AddPlayer(Other, new Inventory(8), s.OutsidePos.X + 3, s.OutsidePos.Z);
        w.A.SetPlayerId(Other, "bert");
        Run(w, 0.6);
        Assert.False(w.Sink.Of<CaveMapEvent>().Any(), "outside: no cave map");
        var (ox, oz) = s.OutsidePos;
        w.A.UpdatePosition(Me, ox, oz, false);
        w.A.Handle(Me, new CaveCommand(s.Id, CaveAction.Enter));
        Run(w, 0.6);
        var mine = w.Sink.Sent.Where(e => e.E is CaveMapEvent).ToList();
        Assert.True(mine.Count >= 1 && mine.All(e => e.To == Me), "the map goes to the explorer only");
        int first = CaveMapRules.Count(w.A.CaveMapOf(Me, s.Id));
        Assert.True(first > 0, "cells around the exit revealed");
        var ev = (CaveMapEvent)mine.Last().E;
        Assert.True(ev.Cave == s.Id && CaveMapRules.Decode(ev.Cells, s.Layout).SequenceEqual(w.A.CaveMapOf(Me, s.Id)), "event carries the authority's bits");
        Assert.True(w.A.CaveMapOf(Other, s.Id) == null, "the other player has explored nothing");
        int sent = mine.Count;
        Run(w, 1.0);
        Assert.Equal(sent, w.Sink.Of<CaveMapEvent>().Count(), "standing still: nothing new is sent");
        // Walk into another room: more cells.
        var lay = s.Layout;
        var far = lay.Rooms.OrderByDescending(r => Math.Abs(r.CenterX - lay.Rooms[lay.StartRoom].CenterX) + Math.Abs(r.CenterZ - lay.Rooms[lay.StartRoom].CenterZ)).First();
        var (fx, fz) = s.World(far.CenterX, far.CenterZ);
        w.A.UpdatePosition(Me, fx, fz, false);
        Run(w, 0.6, () => false);
        int second = CaveMapRules.Count(w.A.CaveMapOf(Me, s.Id));
        Assert.True(second > first && w.Sink.Of<CaveMapEvent>().Count() > sent, $"walking explores more ({first} -> {second}) and is sent");
        // Leave and enter again: kept, and sent again in full at once.
        var (ex, ez) = s.ExitPos;
        w.A.UpdatePosition(Me, ex, ez, false);
        w.A.Handle(Me, new CaveCommand(s.Id, CaveAction.Leave));
        Run(w, 0.6);
        int beforeEnter = w.Sink.Of<CaveMapEvent>().Count();
        w.A.UpdatePosition(Me, ox, oz, false);
        w.A.Handle(Me, new CaveCommand(s.Id, CaveAction.Enter));
        Run(w, 0.3);
        var again = w.Sink.Of<CaveMapEvent>().Skip(beforeEnter).ToList();
        Assert.True(again.Count >= 1 && CaveMapRules.Count(CaveMapRules.Decode(again[0].Cells, lay)) >= second, "entering again: the explored part is still there");

        // Saved with the cave states: sync = capture, load, old files without maps.
        string sa = Program.NewTempFolder("cavemaps_sync"), sb = Program.NewTempFolder("cavemaps_capture");
        w.A.CaveStates.Save(sa);
        var cap = w.A.CaveStates.CaptureSave(sb);
        Assert.True(cap.Bytes != null && cap.Bytes.SequenceEqual(File.ReadAllBytes(Path.Combine(sa, CaveStore.FileName))), "capture = sync save");
        var back = new CaveStore();
        back.Load(sa);
        Assert.True(back.LastError == null && back.Maps.Get("anna", s.Id)?.SequenceEqual(w.A.CaveMapOf(Me, s.Id)) == true, "maps load by player id");
        Assert.True(back.Maps.Get("bert", s.Id) == null, "nothing for the other player");
        string old = Program.NewTempFolder("cavemaps_old");
        File.WriteAllText(Path.Combine(old, CaveStore.FileName), "{ \"version\": 1, \"caves\": [ { \"id\": 0, \"visited\": true } ] }");
        var oldStore = new CaveStore();
        oldStore.Load(old);
        Assert.True(oldStore.LastError == null && oldStore.Get(0)?.Visited == true && oldStore.Maps.Count == 0, "0.16-0.33 caves.json loads without maps");
        // The snapshot does not carry anybody's map.
        Assert.False(System.Text.Json.JsonSerializer.Serialize(w.A.Snapshot().Caves).Contains("cells"), "maps stay out of the snapshot");
    }
}
