using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.CoreTests;

// 0.40: one stone wall (data, old worlds, the retired id, walking over corners, gates and through towers) and the
// z-fighting scan (CoplanarScan) with made-up faces.
static class Walls40Tests
{
    const int Me = 1, Team = 1;

    public static void Register(Action<string, Action> add)
    {
        add("walls 0.40: one stone wall – data, retired id building.wall_walk (known, not offered, placing it gives the stone wall), gate and tower go over it", Data);
        add("walls 0.40: old worlds – thin walls and wall walks become the one wall: no health, progress or refund lost, once only, saved and loaded", OldWorld);
        add("walls 0.40: the walkway runs on over corners, diagonal steps, a stone gate and through a stone tower, not over wooden or 45° ones", WalkOn);
        add("walls 0.40: under and over a gate – the ground path stays, a unit keeps its height there (StaysUp), no melee or push between the two", GateHeights);
        add("walls 0.40: on a slope the wall still stands; decks more than a step apart do not connect", Slope);
        add("z-fighting 0.40: the scan finds coplanar faces of two colours, turned ones too, not hidden, opposite, far or equal ones", Scan);
    }

    static void Load() => BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
    static float Flat(double x, double z) => 1f;

    static void Data()
    {
        Load();
        Assert.True(BuildingDatabase.Warnings.Count == 0, "no data warnings: " + string.Join("; ", BuildingDatabase.Warnings));
        var wall = BuildingDatabase.Get(DefenseRules.StoneWall);
        var old = BuildingDatabase.Get(WayRules.WallWalk);
        Assert.True(wall.Category == "Verteidigung" && WayRules.IsWalkway(wall) && DefenseRules.TierOf(wall) == 1, "the stone wall: Verteidigung, walkable, tier 1");
        Assert.True(old != null && !BuildingDatabase.All.Contains(old) && BuildingDatabase.Resolve(WayRules.WallWalk) == wall && BuildingDatabase.Resolve(DefenseRules.StoneWall) == wall, "the old id is known, not offered and resolves to the stone wall");
        Assert.True(BuildingDatabase.All.Count(d => DefenseRules.IsWall(d) && DefenseRules.TierOf(d) >= 1) == 1, "one stone wall in the menu");
        Assert.True(DefenseRules.MaxHealth(old) == DefenseRules.MaxHealth(wall) && string.Join(",", old.Cost.Select(c => c.Item + c.Amount)) == string.Join(",", wall.Cost.Select(c => c.Item + c.Amount)), "same health and price as the wall walk had");
        var gate = BuildingDatabase.Get(DefenseRules.StoneGate);
        var tower = BuildingDatabase.Get(DefenseRules.StoneTower);
        Assert.True(DefenseRules.Replaces(gate, wall) && DefenseRules.Replaces(tower, wall) && DefenseRules.Replaces(gate, old) && !DefenseRules.Replaces(wall, old), "gate and tower go over it");
        Assert.True(WayRules.IsPassage(gate) && WayRules.IsPassage(tower) && !WayRules.IsPassage(BuildingDatabase.Get(DefenseRules.Gate)), "stone gate and tower carry the walkway");
        // A mod may retire its own type; an unknown replacement is reported and ignored.
        BuildingDatabase.LoadFromJson("{\"buildings\":[{\"id\":\"a\",\"name\":\"A\"},{\"id\":\"b\",\"name\":\"B\",\"replacedBy\":\"a\"},{\"id\":\"c\",\"name\":\"C\",\"replacedBy\":\"x\"}]}");
        Assert.True(BuildingDatabase.All.Count == 2 && BuildingDatabase.Resolve("b").Id == "a" && BuildingDatabase.Resolve("c").Id == "c" && BuildingDatabase.Warnings.Count == 1, "replacedBy in a mod");
        Load();
        // The old id in a command builds the stone wall.
        var a = new GameAuthority(new WorldChanges(77), new PileStore(), new NoNodes()) { GroundAt = Flat, Village = new VillageStore() };
        a.AddPlayer(Me, new Inventory(40), 0.5, 0.5);
        a.Village.Add(Team, "item.stone", 200);
        a.Village.Add(Team, "item.planks", 60);
        a.Handle(Me, new PlaceWallCommand(WayRules.WallWalk, 2, 2, 5, 2));
        Assert.True(a.Buildings.All.Count == 4 && a.Buildings.All.All(b => b.Def == DefenseRules.StoneWall), "a line of the old id becomes stone walls");
        a.Handle(Me, new PlaceBuildingCommand(WayRules.WallWalk, 2, 4, 0));
        Assert.Equal(5, a.Buildings.All.Count(b => b.Def == DefenseRules.StoneWall), "a single one too");
    }

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts) { facts = default; return false; }
        public IEnumerable<(ResourceId Id, NodeFacts Facts)> Near(double x, double z, double radius) => Array.Empty<(ResourceId, NodeFacts)>();
    }

    static void OldWorld()
    {
        Load();
        var def = BuildingDatabase.Get(DefenseRules.StoneWall);
        float seconds = VillageRules.BuildSeconds(def);
        string dir = Path.Combine(Path.GetTempPath(), "walls40_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            // A world of 0.39: thin walls (600 health) and wall walks (900), finished, damaged and half built.
            File.WriteAllText(Path.Combine(dir, BuildingStore.FileName), """
                {"version":1,"nextId":20,"buildings":[
                 {"id":1,"def":"building.stone_wall","x":0,"z":0},
                 {"id":2,"def":"building.stone_wall","x":1,"z":0,"damage":450},
                 {"id":3,"def":"building.stone_wall","x":2,"z":0,"construction":4},
                 {"id":4,"def":"building.wall_walk","x":3,"z":0,"damage":300},
                 {"id":5,"def":"building.wall_walk","x":4,"z":0,"construction":6},
                 {"id":6,"def":"building.palisade","x":5,"z":0,"oldPrice":true}]}
                """);
            var store = new BuildingStore();
            store.Load(dir);
            Assert.True(store.LastError == null && store.All.Count == 6, "the old file loads: " + store.LastError);
            var report = StoneWallRules.Convert(store, 0);
            Assert.True(report.Walls == 3 && report.Walks == 2, $"converted {report}");
            void Check(BuildingStore s, string when)
            {
                Assert.True(s.All.Count == 6 && s.All.Count(b => b.Def == DefenseRules.StoneWall) == 5, when + ": one wall type");
                Assert.True(DefenseRules.Health(s.Get(1)) >= 600 && DefenseRules.Health(s.Get(2)) >= 150 && Math.Abs(DefenseRules.Health(s.Get(4)) - 600) < 0.01, when + ": no health lost");
                Assert.Near(0.5, VillageRules.Progress(s.Get(3), def), 1e-3, when + ": a half built thin wall stays half built");
                Assert.Near(6 / seconds, VillageRules.Progress(s.Get(5), def), 1e-3, when + ": the wall walk's progress stays");
                int Back(long id, string item) => BuildPriceRules.Refund(s.Get(id), BuildingDatabase.Get(s.Get(id).Def)).Where(c => c.Item == item).Sum(c => c.Amount);
                Assert.True(Back(1, "item.stone") == 4 && Back(1, "item.planks") == 1 && Back(4, "item.stone") == 6 && Back(4, "item.planks") == 2, when + ": each gives back what was paid");
                Assert.Equal(2, Back(6, "item.wood"), when + ": the palisade is untouched");
            }
            Check(store, "converted");
            store.Save(dir);
            var again = new BuildingStore();
            again.Load(dir);
            var second = StoneWallRules.Convert(again, StoneWallRules.Version);
            Assert.True(second.Walls == 0 && second.Walks == 0, "nothing to do the second time");
            Check(again, "saved and loaded");
            // A wall built today gives back today's price, and an alias that turns up later is still converted.
            var now = again.Add(new Building { Def = DefenseRules.StoneWall, X = 9, Z = 0 });
            again.Add(new Building { Def = WayRules.WallWalk, X = 10, Z = 0 });
            Assert.True(StoneWallRules.Convert(again, StoneWallRules.Version).Walks == 1 && !now.OldPrice && BuildPriceRules.Refund(now, def).First(c => c.Item == "item.stone").Amount == 6, "new walls and a late alias");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }


    static BuildingStore Walls(params (int X, int Z)[] cells)
    {
        Load();
        var s = new BuildingStore();
        foreach (var (x, z) in cells) s.Add(new Building { Def = DefenseRules.StoneWall, X = x, Z = z, Team = Team });
        return s;
    }

    static NavSearch Walk(BuildingStore s, double ax, double az, double bx, double bz, int goal = 1, float from = 3.6f, int level = 1, bool gates = true, Func<double, double, float> ground = null)
    {
        var nav = new NavWorld { Ground = ground ?? Flat, Buildings = s, Passable = b => gates && DefenseRules.IsGate(BuildingDatabase.Get(b.Def)) };
        return NavSearch.Run(nav, ax, az, from, level, level > 0, bx, bz, goal);
    }

    static void WalkOn()
    {
        // Corner and diagonal steps.
        var s = Walls((0, 0), (1, 0), (2, 0), (3, 0), (3, 1), (3, 2), (4, 3), (5, 4), (6, 4));
        var r = Walk(s, 0.5, 0.5, 6.5, 4.5);
        Assert.True(r.Status == NavStatus.Found && r.Path.All(p => p.Level == 1 && p.OnStructure), $"over the corner and the diagonal steps: {r.Status}");
        // Not along the parapets (0.5 m to either side of the middle): corner points keep 30 cm from an open side (diagonal steps are too narrow for it).
        var straight = Walls((0, 0), (1, 0), (2, 0), (3, 0), (4, 0), (5, 0));
        straight.Add(new Building { Def = "building.stairs", X = 0, Z = 1, Rotation = 0, Team = Team });
        var climb = Walk(straight, 0.5, 8, 5.5, 0.5, level: 0, from: 1f);
        Assert.True(climb.Status == NavStatus.Found && climb.Path.Where(p => p.Level == 1 && p.Z < 1).All(p => p.Z is > 0.25 and < 0.75), "from the stairs onto the middle of the wall: " + string.Join(" ", climb.Path.Select(p => $"{p.X:0.00}/{p.Z:0.00}/{p.Level}")));
        // Wall, stone gate (3 wide), wall, stone tower (2x2), wall.
        foreach (string gate in new[] { DefenseRules.StoneGate, DefenseRules.Gate })
            foreach (string tower in new[] { DefenseRules.StoneTower, DefenseRules.Watchtower })
            {
                s = Walls((0, 0), (1, 0), (5, 0), (6, 0), (9, 0), (10, 0));
                s.Add(new Building { Def = gate, X = 2, Z = 0, Team = Team });
                s.Add(new Building { Def = tower, X = 7, Z = 0, Team = Team });
                bool stoneGate = gate == DefenseRules.StoneGate, stoneTower = tower == DefenseRules.StoneTower;
                Assert.Equal(stoneGate, Walk(s, 0.5, 0.5, 6.5, 0.5).Status == NavStatus.Found, $"over {gate}");
                Assert.Equal(stoneTower, Walk(s, 5.5, 0.5, 10.5, 0.5).Status == NavStatus.Found, $"through {tower}");
                // Closed for enemies below, still a deck above.
                Assert.Equal(stoneGate, Walk(s, 0.5, 0.5, 6.5, 0.5, gates: false).Status == NavStatus.Found, $"over the closed {gate}");
            }
        // Sites carry nobody; a gate at 45° neither.
        s = Walls((0, 0), (1, 0), (5, 0));
        var site = s.Add(new Building { Def = DefenseRules.StoneGate, X = 2, Z = 0, Team = Team, Construction = 0f });
        Assert.True(Walk(s, 0.5, 0.5, 5.5, 0.5).Status != NavStatus.Found, "not over a building site");
        Assert.False(WalkwayRules.Carries(new Building { Def = DefenseRules.StoneGate, Rotation = 4 }, BuildingDatabase.Get(DefenseRules.StoneGate)), "a gate at 45° does not carry the walkway");
        Assert.True(site != null, "site");
    }

    static void GateHeights()
    {
        var s = Walls((0, 0), (1, 0), (5, 0), (6, 0));
        s.Add(new Building { Def = DefenseRules.StoneGate, X = 2, Z = 0, Team = Team });
        // Through the gate on the ground, under the deck.
        var r = Walk(s, 3.5, -3, 3.5, 4, 0, 1f, 0);
        Assert.True(r.Status == NavStatus.Found && r.Path.All(p => p.Level == 0 && Math.Abs(p.Height - 1f) < 0.01f), "through the gate on the ground");
        Assert.True(LevelRules.StepTo(s, Flat, 1f, 3.5, 0.5) is { Level: 0, OnStructure: false } && LevelRules.StepTo(s, Flat, 3.6f, 3.5, 0.5) is { Level: 1, OnStructure: true }, "two heights in the gate");
        Assert.True(LevelRules.StepTo(s, Flat, 1f, 0.5, 0.5) == null, "no ground inside a wall");
        var ways = new WayIndex();
        ways.Refresh(s, Flat);
        Assert.True(ways.AnyGate && ways.DeckCells == 4, "the gate's deck is kept apart");
        bool Go(params double[] xs)
        {
            bool up = false;
            foreach (double x in xs) up = ways.StaysUp(x, 0.5, up);
            return up;
        }
        Assert.True(Go(0.5, 1.5, 2.5, 3.5, 4.5), "from the wall onto the gate: up");
        bool below = false;
        foreach (double z in new[] { -2.0, -0.5, 0.2, 0.5 }) below = ways.StaysUp(3.5, z, below);
        Assert.False(below, "from the ground into the gate: down");
        Assert.True(ways.Elevated(3.5, 0.5, true) is { } h && Math.Abs(h - 3.6f) < 0.01f && ways.Elevated(3.5, 0.5) == null, "heights over and under the gate");
        Assert.True(ways.OnWalkway(3.5, 0.5, true) && !ways.OnWalkway(3.5, 0.5) && ways.OnWalkway(0.5, 0.5), "on the walkway only when up");
        // In the authority: a worker ordered along the wall crosses the gate on top.
        var a = new GameAuthority(new WorldChanges(77), new PileStore(), new NoNodes()) { GroundAt = Flat, Village = new VillageStore(), Buildings = s };
        Assert.True(a.HeightGap(3.5, 0.5, 3.5, 0.5, true, false) && !a.HeightGap(3.5, 0.5, 0.5, 0.5, true) && !a.HeightGap(3.5, 0.5, 3.5, 3), "melee only at one height");
    }

    static void Slope()
    {
        Load();
        var def = BuildingDatabase.Get(DefenseRules.StoneWall);
        Assert.True(DefenseRules.MaxSlope(def) >= 1.5f, "the wall stands on slopes like before");
        var s = Walls((0, 0), (1, 0), (2, 0), (3, 0), (4, 0));
        Assert.True(Walk(s, 0.5, 0.5, 4.5, 0.5, from: 1f + 0.4f + LevelRules.Height, ground: (x, z) => 1f + 0.4f * (float)x).Status == NavStatus.Found, "a gentle slope: connected");
        Assert.True(Walk(s, 0.5, 0.5, 4.5, 0.5, from: 1f + 1.1f + LevelRules.Height, ground: (x, z) => 1f + 1.1f * (float)x).Status != NavStatus.Found, "steps of 1.1 m: not");
    }

    // ---------------------------------------------------------------- CoplanarScan

    static readonly Vector3 Red = new(0.8f, 0.2f, 0.2f), Blue = new(0.2f, 0.2f, 0.8f);

    /// <summary>A box as triangles, turned around Y by <paramref name="yaw"/>.</summary>
    static void Box(List<CoplanarScan.Tri> list, Vector3 centre, Vector3 size, Vector3 colour, int part, float yaw = 0f)
    {
        var turn = Matrix4x4.CreateRotationY(yaw);
        foreach (int axis in new[] { 0, 1, 2 })
            foreach (float side in new[] { -1f, 1f })
            {
                Vector3 P(float u, float v)
                {
                    var p = axis == 0 ? new Vector3(side, u, v) : axis == 1 ? new Vector3(u, side, v) : new Vector3(u, v, side);
                    return Vector3.Transform(centre + p * size * 0.5f, turn);
                }
                var n = Vector3.TransformNormal(axis == 0 ? new Vector3(side, 0, 0) : axis == 1 ? new Vector3(0, side, 0) : new Vector3(0, 0, side), turn);
                list.Add(CoplanarScan.Make(P(-1, -1), P(1, -1), P(1, 1), n, colour, part).Value);
                list.Add(CoplanarScan.Make(P(-1, -1), P(1, 1), P(-1, 1), n, colour, part).Value);
            }
    }

    static int Hits(Action<List<CoplanarScan.Tri>> build)
    {
        var list = new List<CoplanarScan.Tri>();
        build(list);
        return CoplanarScan.Find(list).Count;
    }

    static void Scan()
    {
        foreach (float yaw in new[] { 0f, 0.4f, MathF.PI / 4 })
        {
            Assert.True(Hits(l => { Box(l, new(0, 0.5f, 0), new(1, 1, 1), Red, 0, yaw); Box(l, new(0.3f, 0.5f, 0.2f), new(1, 1, 1), Blue, 1, yaw); }) > 0, $"two tops in one plane, turned {yaw}");
            Assert.True(Hits(l => { Box(l, new(0, 0.5f, 0), new(1, 1, 1), Red, 0, yaw); Box(l, new(0, 0.3f, 0), new(1, 0.1f, 1.02f), Blue, 1, yaw); }) > 0, $"a band's ends flush with the wall, turned {yaw}");
            Assert.Equal(0, Hits(l => { Box(l, new(0, 0.5f, 0), new(1, 1, 1), Red, 0, yaw); Box(l, new(0, 0.3f, 0), new(1.02f, 0.1f, 1.02f), Blue, 1, yaw); }), $"a band 1 cm proud all round, turned {yaw}");
        }
        Assert.True(Hits(l => { Box(l, new(0, 0.5f, 0), new(1, 1, 1), Red, 0); Box(l, new(0, 0.502f, 0), new(0.5f, 1, 0.5f), Blue, 1); }) > 0, "2 mm apart");
        Assert.Equal(0, Hits(l => { Box(l, new(0, 0.5f, 0), new(1, 1, 1), Red, 0); Box(l, new(0.3f, 0.5f, 0), new(1, 1, 1), Red, 1); }), "the same colour");
        Assert.Equal(0, Hits(l => { Box(l, new(0, 0.5f, 0), new(1, 1, 1), Red, 0); Box(l, new(1, 0.5f, 0), new(1, 1, 1), Blue, 1); }), "side by side: the touching faces look at each other");
        Assert.Equal(0, Hits(l =>
        {
            Box(l, new(0, 0.5f, 0), new(1, 1, 1), Red, 0);
            Box(l, new(0.2f, 0.5f, 0), new(1, 1, 0.8f), Blue, 1);
            Box(l, new(0, 1.1f, 0), new(4, 0.3f, 4), Red, 2); // a lid over both tops: reaches down to 0.95
        }), "hidden under a lid");
        Assert.True(Hits(l =>
        {
            Box(l, new(0, 0.5f, 0), new(1, 1, 1), Red, 0);
            Box(l, new(0.2f, 0.5f, 0), new(1, 1, 0.8f), Blue, 1);
            Box(l, new(0, 2.5f, 0), new(2, 0.1f, 2), Red, 2);
        }) > 0, "under a roof with open sides it shows");
    }
}
