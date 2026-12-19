using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>0.31 walls and building upgrades: wall joints (corners, T, crossings, diagonal steps, gates and towers),
/// the hero's next site along a wall line, the stone defence (data, replacing palisades in place, never another
/// team's), upgrade costs by age, the ramp site on the ramp's own footprint.</summary>
public static class WallTests
{
    const int Me = NetConst.HostNetId;
    const int Team = VillageRules.DefaultTeam;

    public static void Register(Action<string, Action> add)
    {
        add("walls 0.31: joints - straight, line end, corner, T, crossing, diagonal steps, gates and towers", Joints);
        add("walls 0.31: the hero's next site along a wall line (chain order, finished segments bridge, own team only)", LineSites);
        add("walls 0.31: stone wall, gate and tower - data, tier, age, more health, longer range, two archers", StoneData);
        add("walls 0.31: a stone wall line over a palisade replaces it in place (wood back), towers and gates go over walls, never another team's", StoneOverPalisade);
        add("upgrades 0.31: costs by age - raw wood early, planks and stone later, level 3 dearer", UpgradeCosts);
        add("ramp 0.31: the construction site stands on the ramp's own footprint (also diagonal)", RampSite);
    }

    sealed class FakeNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            facts = default;
            return false;
        }
        public IEnumerable<(ResourceId Id, NodeFacts Facts)> Near(double x, double z, double radius) => Array.Empty<(ResourceId, NodeFacts)>();
    }

    sealed class Sink : IEventSink
    {
        public readonly List<GameEvent> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add(e);
        public void Broadcast(GameEvent e) => Events.Add(e);
    }

    static void LoadData() => BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));

    static (GameAuthority A, Inventory Inv, Sink Sink) Setup(double px = 4, double pz = 18)
    {
        LoadData();
        var sink = new Sink();
        var inv = new Inventory(8);
        var a = new GameAuthority(new WorldChanges(77) { Now = 5000 }, new PileStore(), new FakeNodes()) { Sink = sink, Events = new EventBus(), EnemySpawning = false };
        a.Village = new VillageStore();
        a.AddPlayer(Me, inv, px, pz);
        a.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = 0, Z = 0, Team = Team });
        return (a, inv, sink);
    }

    static int Mask(HashSet<(int, int)> cells, int x, int z, int rotation = 0) => WallJoin.Mask(x, z, rotation, (cx, cz) => cells.Contains((cx, cz)));

    static void Joints()
    {
        var none = new HashSet<(int, int)>();
        Assert.Equal(WallJoin.E | WallJoin.W, Mask(none, 0, 0), "lone segment: straight along x");
        Assert.Equal(WallJoin.N | WallJoin.S, Mask(none, 0, 0, 1), "lone segment turned: along z");
        // A straight line along x: middle and ends are straight pieces.
        var line = new HashSet<(int, int)> { (0, 0), (1, 0), (2, 0) };
        Assert.True(WallJoin.Straight(Mask(line, 1, 0)) && WallJoin.Straight(Mask(line, 0, 0)) && WallJoin.Straight(Mask(line, 2, 0)), "line: straight pieces");
        Assert.Equal(WallJoin.E | WallJoin.W, Mask(line, 0, 0, 1), "a line end follows its neighbour, not its rotation");
        // A corner: the old gap (6.png) - the corner cell reaches both ways.
        var corner = new HashSet<(int, int)> { (0, 0), (1, 0), (2, 0), (2, 1), (2, 2) };
        Assert.Equal(WallJoin.W | WallJoin.S, Mask(corner, 2, 0), "corner: west and south arms");
        Assert.False(WallJoin.Straight(Mask(corner, 2, 0)), "corner is a joint");
        Assert.Equal(WallJoin.W | WallJoin.E, Mask(corner, 1, 0), "next to the corner: straight (no diagonal arm past the corner)");
        Assert.Equal(WallJoin.N | WallJoin.S, Mask(corner, 2, 1), "the other side: straight");
        // T-junction and crossing.
        var t = new HashSet<(int, int)> { (0, 0), (1, 0), (2, 0), (1, 1) };
        Assert.Equal(WallJoin.W | WallJoin.E | WallJoin.S, Mask(t, 1, 0), "T: three arms");
        Assert.Equal(3, WallJoin.Arms(Mask(t, 1, 0)), "three arms");
        var cross = new HashSet<(int, int)> { (1, 0), (0, 1), (1, 1), (2, 1), (1, 2) };
        Assert.Equal(4, WallJoin.Arms(Mask(cross, 1, 1)), "crossing: four arms");
        // A diagonal drawn line (Bresenham staircase): the step cells reach each other diagonally.
        var diag = new HashSet<(int, int)>(DefenseRules.LineCells(0, 0, 6, 3));
        foreach (var (x, z) in diag)
        {
            int m = Mask(diag, x, z);
            foreach (var (dx, dz) in new[] { (1, 1), (-1, -1) })
                if (diag.Contains((x + dx, z + dz)) && !diag.Contains((x + dx, z)) && !diag.Contains((x, z + dz)))
                    Assert.True((m & 1 << Array.IndexOf(WallJoin.Dirs, (dx, dz))) != 0, $"diagonal step at ({x}, {z}) joined");
        }
        var pure = new HashSet<(int, int)> { (0, 0), (1, 1), (2, 2) };
        Assert.Equal(WallJoin.NW | WallJoin.SE, Mask(pure, 1, 1), "45° line: diagonal arms");
        // Gates and towers join: a wall next to a gate's end reaches into it (WallJoin.Cells over buildings).
        LoadData();
        var store = new List<Building>
        {
            new() { Def = DefenseRules.Palisade, X = 0, Z = 0 },
            new() { Def = DefenseRules.Gate, X = 1, Z = 0 },
            new() { Def = DefenseRules.Palisade, X = 4, Z = 0 },
            new() { Def = DefenseRules.Watchtower, X = 5, Z = 0 },
            new() { Def = "building.house", X = -3, Z = 0 },
        };
        var cells = WallJoin.Cells(store);
        Assert.True(cells.Contains((3, 0)) && cells.Contains((6, 1)) && !cells.Contains((-3, 0)), "defence cells only (gate 3×1, tower 2×2), no houses");
        Assert.Equal(WallJoin.E | WallJoin.W, Mask(cells, 0, 0), "wall to the gate: straight, east arm into the gate");
        Assert.True((Mask(cells, 4, 0) & (WallJoin.E | WallJoin.W)) == (WallJoin.E | WallJoin.W), "between a gate and a tower: both ways");
        var withPost = new HashSet<(int, int)>(cells) { (4, 1) };
        Assert.Equal(WallJoin.W | WallJoin.E | WallJoin.S, Mask(withPost, 4, 0), "T at the tower");
    }

    static void LineSites()
    {
        LoadData();
        var store = new BuildingStore();
        var list = new List<Building>();
        for (int x = 0; x < 6; x++)
            list.Add(store.Add(new Building { Def = DefenseRules.StoneWall, X = x, Z = 0, Team = Team, Construction = x == 0 || x == 2 ? null : 0f }));
        var foreign = store.Add(new Building { Def = DefenseRules.StoneWall, X = 6, Z = 0, Team = 7, Construction = 0f });
        var far = store.Add(new Building { Def = DefenseRules.StoneWall, X = 20, Z = 0, Team = Team, Construction = 0f });
        var sites = WallJoin.LineSites(list[0], store.All, Team);
        Assert.True(sites.Count == 4 && sites[0].Id == list[1].Id && sites[1].Id == list[3].Id, "nearest along the chain first, the finished one at x=2 bridges: " + string.Join(",", sites.Select(s => s.X)));
        Assert.False(sites.Contains(foreign) || sites.Contains(far), "not another team's, not a separate line");
        Assert.Equal(list[4].Id, WallJoin.LineSites(list[3], store.All, Team).First().Id, "from the middle: the next one on");
        // A diagonal staircase counts as one line, a corner too.
        var store2 = new BuildingStore();
        var first = store2.Add(new Building { Def = DefenseRules.Palisade, X = 0, Z = 0, Team = Team });
        store2.Add(new Building { Def = DefenseRules.Palisade, X = 1, Z = 1, Team = Team, Construction = 0f });
        store2.Add(new Building { Def = DefenseRules.Palisade, X = 1, Z = 2, Team = Team, Construction = 0f });
        Assert.Equal(2, WallJoin.LineSites(first, store2.All, Team).Count, "diagonal step and corner");
    }

    static void StoneData()
    {
        LoadData();
        var wall = BuildingDatabase.Get(DefenseRules.StoneWall);
        var gate = BuildingDatabase.Get(DefenseRules.StoneGate);
        var tower = BuildingDatabase.Get(DefenseRules.StoneTower);
        var pal = BuildingDatabase.Get(DefenseRules.Palisade);
        var wgate = BuildingDatabase.Get(DefenseRules.Gate);
        var wtower = BuildingDatabase.Get(DefenseRules.Watchtower);
        Assert.True(wall != null && gate != null && tower != null, "three stone defence buildings");
        Assert.True(DefenseRules.IsWall(wall) && DefenseRules.IsGate(gate) && DefenseRules.IsTower(tower), "kinds");
        Assert.True(DefenseRules.TierOf(wall) == 1 && DefenseRules.TierOf(gate) == 1 && DefenseRules.TierOf(tower) == 1 && DefenseRules.TierOf(pal) == 0, "tiers");
        Assert.True(wall.Age == "age.iron" && gate.Age == "age.iron" && tower.Age == "age.castle", "later ages (Eisenzeit, tower Ritterzeit)");
        Assert.True(TechRules.BuildingLock(wall, new TechTeamData()) != null, "locked in the first age");
        Assert.True(wall.SizeX == 1 && wall.SizeZ == 1 && gate.SizeX == 3 && gate.SizeZ == 1 && tower.SizeX == 2 && tower.SizeZ == 2, "same sizes as the wooden ones");
        Assert.True(DefenseRules.MaxHealth(wall) >= 2.5f * DefenseRules.MaxHealth(pal) && DefenseRules.MaxHealth(gate) >= 2.5f * DefenseRules.MaxHealth(wgate) && DefenseRules.MaxHealth(tower) > 2f * DefenseRules.MaxHealth(wtower), "much more health");
        Assert.True(wall.Cost.Any(c => c.Item == "item.stone") && !wall.Cost.Any(c => c.Item == "item.wood"), "stone, not raw wood");
        Assert.True(tower.Defense.Range > wtower.Defense.Range && tower.Defense.Damage >= wtower.Defense.Damage && tower.WorkerSlots == 2, "longer range, two archers");
        Assert.True(DefenseRules.ShotSeconds(tower.Defense, 2) < DefenseRules.ShotSeconds(tower.Defense, 1), "two archers shoot more often");
        Assert.True(DefenseRules.MaxSlope(wall) == DefenseRules.MaxSlope(pal), "walls on slopes like palisades");
        Assert.True(DefenseRules.Replaces(wall, pal) && !DefenseRules.Replaces(pal, wall) && !DefenseRules.Replaces(wall, wall), "stone wall over palisade only");
        Assert.True(DefenseRules.Replaces(gate, wall) && DefenseRules.Replaces(gate, pal) && DefenseRules.Replaces(gate, wgate) && !DefenseRules.Replaces(wgate, wall), "stone gate over walls and the wooden gate; a wooden gate not over stone");
        Assert.True(DefenseRules.Replaces(tower, wall) && DefenseRules.Replaces(tower, wtower) && DefenseRules.Replaces(wtower, pal) && !DefenseRules.Replaces(wtower, tower), "towers go over walls");
        Assert.True(!DefenseRules.Replaces(wall, BuildingDatabase.Get("building.house")) && !DefenseRules.Replaces(BuildingDatabase.Get("building.house"), pal), "no other buildings");
        Assert.True(!UpgradeRules.CanUpgrade(wall) && UpgradeRules.CanUpgrade(tower), "no workshop upgrades for walls; towers upgrade (0.31 watchtower menu)");
        Assert.True(BuildingDatabase.Warnings.Count == 0, "no data warnings: " + string.Join("; ", BuildingDatabase.Warnings));
    }

    static void StoneOverPalisade()
    {
        var (a, inv, sink) = Setup();
        a.Village.Add(Team, "item.wood", 40);
        a.Village.Add(Team, "item.stone", 200);
        a.Village.Add(Team, "item.planks", 60);
        a.Handle(Me, new PlaceWallCommand(DefenseRules.Palisade, 0, 20, 7, 20));
        Assert.Equal(8, a.Buildings.All.Count(b => b.Def == DefenseRules.Palisade), "palisade of 8");
        int wood0 = a.Village.Count(Team, "item.wood"), stone0 = a.Village.Count(Team, "item.stone");
        int replaced = 0;
        a.WallsReplaced += (_, n) => replaced += n;
        // A stone line over the middle and one cell further.
        a.Handle(Me, new PlaceWallCommand(DefenseRules.StoneWall, 2, 20, 8, 20));
        Assert.Equal(7, a.Buildings.All.Count(b => b.Def == DefenseRules.StoneWall && b.Z == 20), "seven stone segments");
        Assert.Equal(2, a.Buildings.All.Count(b => b.Def == DefenseRules.Palisade), "two palisade segments left (x 0, 1)");
        Assert.Equal(6, replaced, "six replaced in place");
        Assert.Equal(wood0 + 6 * 4, a.Village.Count(Team, "item.wood"), "their wood went back");
        Assert.Equal(stone0 - 7 * 6, a.Village.Count(Team, "item.stone"), "stone paid");
        Assert.False(a.Buildings.All.GroupBy(b => (b.X, b.Z, b.Level)).Any(g => g.Count() > 1 && g.All(b => DefenseRules.IsWall(BuildingDatabase.Get(b.Def)))), "no two walls on one cell");
        // Stone over stone: nothing.
        a.Handle(Me, new PlaceWallCommand(DefenseRules.StoneWall, 2, 20, 8, 20));
        Assert.Equal(7, a.Buildings.All.Count(b => b.Def == DefenseRules.StoneWall), "no stone over stone");
        // A stone gate over the line replaces three segments; a stone tower over the palisade end too.
        a.Handle(Me, new PlaceBuildingCommand(DefenseRules.StoneGate, 4, 20, 0));
        Assert.True(a.Buildings.All.Any(b => b.Def == DefenseRules.StoneGate) && !a.Buildings.All.Any(b => b.Def == DefenseRules.StoneWall && b.X >= 4 && b.X <= 6), "stone gate over stone walls");
        a.Handle(Me, new PlaceBuildingCommand(DefenseRules.StoneTower, 0, 20, 0));
        Assert.True(a.Buildings.All.Any(b => b.Def == DefenseRules.StoneTower) && !a.Buildings.All.Any(b => b.Def == DefenseRules.Palisade), "stone tower over the palisade end");
        // Never over another team's palisade.
        a.Buildings.Add(new Building { Def = DefenseRules.Palisade, X = 0, Z = 24, Team = 7 });
        a.Buildings.Add(new Building { Def = DefenseRules.Palisade, X = 1, Z = 24, Team = 7 });
        a.Handle(Me, new PlaceWallCommand(DefenseRules.StoneWall, 0, 24, 3, 24));
        Assert.Equal(2, a.Buildings.All.Count(b => b.Def == DefenseRules.Palisade && b.Team == 7), "the other team's palisade stays");
        Assert.Equal(2, a.Buildings.All.Count(b => b.Def == DefenseRules.StoneWall && b.Z == 24), "only the free cells");
        a.Handle(Me, new PlaceBuildingCommand(DefenseRules.StoneGate, 0, 24, 0));
        Assert.False(a.Buildings.All.Any(b => b.Def == DefenseRules.StoneGate && b.Z == 24), "no gate over another team's wall");
    }

    static void UpgradeCosts()
    {
        LoadData();
        int Of(List<BuildCost> c, string item) => c.Where(x => x.Item == item).Sum(x => x.Amount);
        foreach (var def in BuildingDatabase.All.Where(d => UpgradeRules.CanUpgrade(d) && !HousingRules.HasLevels(d) && !WonderRules.Is(d))) // the wonder has costs of its own
        {
            int age = UpgradeRules.AgeOf(def);
            var l2 = UpgradeRules.Cost(def, 2);
            var l3 = UpgradeRules.Cost(def, 3);
            // 0.34: level 3 also takes iron bars (none at level 2); the sums below are the building materials.
            Assert.True(Of(l2, IronRules.Bar) == 0 && Of(l3, IronRules.Bar) == UpgradeRules.IronBars(def, 3) && Of(l3, IronRules.Bar) >= 4, $"{def.Id}: iron bars only at level 3");
            l2 = l2.Where(c => c.Item != IronRules.Bar).ToList();
            l3 = l3.Where(c => c.Item != IronRules.Bar).ToList();
            Assert.True(l2.All(c => c.Item is "item.wood" or "item.planks" or "item.stone") && l3.All(c => c.Item is "item.wood" or "item.planks" or "item.stone" or IndustryRules46.Gear or IndustryRules46.Steel or IndustryRules46.Coil) /* 0.46: machine parts from the Dampfzeit on */, $"{def.Id}: stockpile materials only");
            Assert.True(l3.Sum(c => c.Amount) > l2.Sum(c => c.Amount), $"{def.Id}: level 3 dearer");
            if (!PortalRules.IsPortal(def)) // 0.42: a portal's range is dear (PortalRules.UpgradeCost, PortalTests42)
                Assert.True(l2.Sum(c => c.Amount) >= 25 && l2.Sum(c => c.Amount) <= 40 + 10 * Math.Max(0, age - 2)
                            && l3.Sum(c => c.Amount) >= 55 && l3.Sum(c => c.Amount) <= 80 + 15 * Math.Max(0, age - 2), $"{def.Id}: sane sums ({l2.Sum(c => c.Amount)}, {l3.Sum(c => c.Amount)})");
            Assert.True(Of(l3, "item.planks") > 0 && Of(l3, "item.stone") > 0, $"{def.Id}: level 3 takes planks and stone");
            Assert.True(Of(l3, "item.wood") < Of(l2, "item.wood") || Of(l3, "item.wood") == 0, $"{def.Id}: less raw wood at the higher level");
            if (age == 0) Assert.True(Of(l2, "item.planks") == 0 && Of(l2, "item.wood") > 0, $"{def.Id}: first age: level 2 without planks (no sawmill yet)");
            else Assert.True(Of(l2, "item.planks") > 0 && Of(l3, "item.wood") == 0, $"{def.Id}: later ages: planks from level 2, no raw wood at level 3");
            if (age >= 2) Assert.Equal(0, Of(l2, "item.wood"), $"{def.Id}: craft age: no raw wood at all");
        }
        Assert.Equal(0, UpgradeRules.AgeOf(BuildingDatabase.Get(FoodRules.Hunter)), "hunter: first age");
        Assert.Equal(1, UpgradeRules.AgeOf(BuildingDatabase.Get(FoodRules.Fisher)), "fisher: village age (0.40: tab Wasser)");
        Assert.Equal(1, UpgradeRules.AgeOf(BuildingDatabase.Get(FoodRules.Mill)), "mill: village age");
    }

    static void RampSite()
    {
        LoadData();
        var def = BuildingDatabase.Get(RampRules.SiteDef);
        foreach (var (x0, z0, x1, z1) in new[] { (0.0, -20.0, 0.0, 8.0), (10.0, 10.0, 30.0, 25.0), (5.0, 5.0, -10.0, -3.0) })
        {
            var e = new TerrainEdit { X0 = x0, Z0 = z0, X1 = x1, Z1 = z1, Width = RampRules.Width };
            var (sx, sz) = RampRules.SiteOrigin(e, def);
            var f = Footprint.Of(def, sx, sz, 0);
            double len = e.Length, ux = (x1 - x0) / len, uz = (z1 - z0) / len;
            double along = (f.CenterX - x0) * ux + (f.CenterZ - z0) * uz;
            Assert.True(RampRules.DistanceToAxis(e, f.CenterX, f.CenterZ) < 1.0 && along > -0.8 && along < 2.0, $"site on the corridor at its foot ({x0}, {z0}) -> ({x1}, {z1}): along {along:0.00}");
        }
    }
}
