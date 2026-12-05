using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.CoreTests;

/// <summary>0.13 orders: placement after the hero walked there, ordered workers start at once, the hero works at a field and a mill.</summary>
public static class OrderTests
{
    const int Me = NetConst.HostNetId;
    const int Team = VillageRules.DefaultTeam;

    public static void Register(Action<string, Action> add)
    {
        add("orders: a far placement waits until the hero walked there (no site, no worker before), then is placed and built", PlacementAfterWalk);
        add("orders: workers sent to a field or mill are employed at once (no idle wait), extra ones walk next to it", OrderedWorkersStartAtOnce);
        add("orders: the hero works at a field (sows, harvests) and a mill (grinds) like a worker; walking away stops it", HeroWorksAtFieldAndMill);
        add("orders: the hero hews stone at a mine's portal like one miner (straight into the stockpile, waits when full)", HeroWorksAtMine);
        add("orders: the hero plants saplings at a forester (store first, then stockpile) in the work area, one per cycle", HeroWorksAtForester);
    }

    sealed class NoNodes : INodeLookup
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

    static (GameAuthority A, WorldChanges C, Sink S, Inventory Inv) Setup(int build = 0, int food = 0, bool sites = true)
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        var changes = new WorldChanges(9) { Now = 100 };
        var sink = new Sink();
        var inv = new Inventory(24);
        var a = new GameAuthority(changes, new PileStore(), new NoNodes()) { Sink = sink, GroundAt = (x, z) => 2f, Events = new EventBus() };
        a.ConstructionSites = sites ? _ => true : null;
        a.AddPlayer(Me, inv, 0, 0);
        a.SetJobPriorities(Team, new Dictionary<string, int> { ["wood"] = 0, ["stone"] = 0, ["food"] = food, ["build"] = build, ["transport"] = 0 });
        a.VillageDeposit(Team, "item.wood", 500);
        a.VillageDeposit(Team, "item.stone", 500);
        a.VillageDeposit(Team, "item.planks", 500);
        return (a, changes, sink, inv);
    }

    static void Run(GameAuthority a, WorldChanges c, double seconds)
    {
        for (double t = 0; t < seconds; t += 0.05)
        {
            c.Now += 0.05;
            a.Tick(0.05);
        }
    }

    static void PlacementAfterWalk()
    {
        var (a, c, sink, _) = Setup(build: 2);
        var def = BuildingDatabase.Get(VillageRules.Storehouse);
        var pp = new PendingPlacement(def.Id, 40, 0, 0, 0, 1);
        var f = pp.Footprint;
        long worker = a.SpawnWorker(Team, 44, 8); // idle, near the far spot
        double hx = 0, hz = 0;
        Assert.False(PlacementWalk.Arrived(f, hx, hz), "the spot is beyond the reach at the start");
        // Placing from here is refused by the authority: that is why the hero walks there first.
        a.Handle(Me, new PlaceBuildingCommand(def.Id, pp.X, pp.Z, pp.Rotation));
        Assert.True(a.Buildings.All.All(b => b.Def != def.Id), "no site from far away");
        Assert.True(sink.Events.OfType<NoticeEvent>().Any(n => n.Text == BuildRules.TextTooFar), "too far notice");
        // The hero walks towards the approach point; nothing exists until he arrives.
        var (ax, az) = PlacementWalk.ApproachPoint(f, hx, hz);
        Assert.True(f.DistanceTo(ax, az) <= PlacementWalk.StandOff + 1e-6 && !f.Contains(ax, az), $"approach point next to the footprint ({ax:0.0}, {az:0.0})");
        int steps = 0;
        while (!PlacementWalk.Arrived(f, hx, hz) && steps++ < 200)
        {
            double dx = ax - hx, dz = az - hz, d = Math.Sqrt(dx * dx + dz * dz);
            double step = Math.Min(d, 0.5);
            hx += dx / d * step;
            hz += dz / d * step;
            a.UpdatePosition(Me, hx, hz, false);
            Run(a, c, 0.1);
            Assert.True(a.Buildings.All.All(b => b.Def != def.Id), "no site while the hero walks");
            Assert.Equal(UnitOrder.Idle, a.Units.Get(worker).Order, "no worker can start before the site exists");
        }
        Assert.True(PlacementWalk.Arrived(f, hx, hz), "the hero arrives");
        Assert.True(BuildRules.InReach(f, hx, hz), "arrived = within the placement reach");
        a.Handle(Me, new PlaceBuildingCommand(def.Id, pp.X, pp.Z, pp.Rotation, pp.Level));
        var site = a.Buildings.All.FirstOrDefault(b => b.Def == def.Id && b.X == pp.X && b.Z == pp.Z);
        Assert.True(site != null && site.Construction != null, "placed as a site on arrival");
        Run(a, c, 1.0);
        Assert.True(a.Units.Get(worker) is { Order: UnitOrder.Build } u && u.Target == site.Id, "the worker nearby starts building only now");
        // Costs are paid at the placement: an empty stockpile refuses it then.
        var (a2, _, sink2, _) = Setup();
        foreach (var item in new[] { "item.wood", "item.stone", "item.planks" }) a2.Village.Take(Team, item, a2.Village.Count(Team, item));
        a2.UpdatePosition(Me, ax, az, false);
        a2.Handle(Me, new PlaceBuildingCommand(def.Id, pp.X, pp.Z, pp.Rotation));
        Assert.True(a2.Buildings.All.All(b => b.Def != def.Id), "nothing placed without the resources");
        Assert.True(sink2.Events.OfType<NoticeEvent>().Any(n => n.Warning), "a notice says why");
    }

    static void OrderedWorkersStartAtOnce()
    {
        var (a, c, _, _) = Setup(sites: false); // all priorities off: only the player's order employs
        var field = a.Buildings.Add(new Building { Def = FoodRules.Field, X = 2, Z = 2, Team = Team });
        Assert.True(field != null && field.Construction == null, "field placed (finished)");
        var ff = field.GetFootprint();
        long w1 = a.SpawnWorker(Team, ff.CenterX + 10, ff.CenterZ + 6);
        long w2 = a.SpawnWorker(Team, ff.CenterX + 11, ff.CenterZ + 7);
        a.Handle(Me, new UnitOrderCommand(new List<long> { w1, w2 }, UnitOrder.Build, ff.CenterX, ff.CenterZ, null, field.Id));
        var u1 = a.Units.Get(w1);
        var u2 = a.Units.Get(w2);
        int slots = BuildingDatabase.Get(FoodRules.Field).WorkerSlots;
        var hired = new[] { u1, u2 }.Where(u => u.Order == UnitOrder.Work && u.Target == field.Id).ToList();
        Assert.Equal(Math.Min(2, slots), hired.Count, "the field employs the ordered workers at once (its slots)");
        Assert.True(hired.All(u => !u.Auto), "employed by the player (pinned)");
        Assert.True(new[] { u1, u2 }.Except(hired).All(u => u.Order == UnitOrder.Move), "the extra worker walks next to it");
        Assert.True(a.OrderEmployCount >= 1, "counted");
        // It walks there and sows without waiting for the job board.
        Run(a, c, 12);
        Assert.True(field.Food != null && field.Food.Sown != 0, "the ordered worker sowed the field within 12 s");
        Assert.True(hired.All(u => u.Order == UnitOrder.Work && u.Target == field.Id), "still employed there");

        // Mill: an idle worker sent there grinds right away.
        var (b, cb, _, _) = Setup(sites: false);
        var mill = b.Buildings.Add(new Building { Def = FoodRules.Mill, X = 2, Z = 2, Team = Team });
        Assert.True(mill != null, "mill placed");
        b.InsertInto(mill, FoodRules.Grain, FoodRules.GrainPerBread);
        int bread0 = b.MillBatches;
        var mf = mill.GetFootprint();
        long m = b.SpawnWorker(Team, mf.CenterX + 6, mf.Z0 - 4);
        b.Handle(Me, new UnitOrderCommand(new List<long> { m }, UnitOrder.Build, mf.CenterX, mf.CenterZ, null, mill.Id));
        Assert.Equal(UnitOrder.Work, b.Units.Get(m).Order, "the mill employs the worker at once");
        Run(b, cb, FoodRules.MillSeconds + 8);
        Assert.True(b.MillBatches > bread0, "bread ground without the job board");
    }

    static void HeroWorksAtMine()
    {
        var (a, c, sink, inv) = Setup(sites: false);
        var mineDef = BuildingDatabase.Get(MineRules.Mine);
        Assert.True(HeroWorkRules.CanWork(mineDef) && HeroWorkRules.CanWork(MineRules.Mine), "rules: the mine yes");
        Assert.Equal("pickaxe", HeroWorkRules.ToolOf(MineRules.Mine), "pickaxe pose");
        Assert.Equal("öffnen", BuildingUseRules.Verb(mineDef), "hover verb (0.15: the window; Mitarbeiten is a button there)");
        var mine = a.Buildings.Add(new Building { Def = MineRules.Mine, X = 10, Z = 10, Team = Team });
        var (px, pz) = MineRules.Portal(mine, mineDef);
        // No drop-off: nothing to put the stone in, he waits.
        a.UpdatePosition(Me, px, pz, false);
        a.Handle(Me, new HeroWorkCommand(mine.Id));
        Assert.Equal(mine.Id, a.HeroWorkOf(Me), "working at the mine (from the portal)");
        Run(a, c, 1.0);
        Assert.False(a.HeroWorkBusy(Me), "no store: waiting");
        var tc = a.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = -10, Z = -10, Team = Team });
        a.Village.Take(Team, MineRules.Stone, a.VillageCount(Team, MineRules.Stone) - 190); // 10 below the town centre's room
        int stone0 = a.VillageCount(Team, MineRules.Stone);
        double perItem = HeroWorkRules.MineItemSeconds(mineDef);
        Run(a, c, perItem * 3 + 1);
        Assert.True(a.HeroWorkBusy(Me), $"hewing (working at #{a.HeroWorkOf(Me)}, stone {a.VillageCount(Team, MineRules.Stone) - stone0}, free {a.StorageCapacity(Team, MineRules.Stone)})");
        int got = a.VillageCount(Team, MineRules.Stone) - stone0;
        Assert.True(got >= 2 && got <= 4, $"one miner's rate straight into the stockpile: {got} stone in {perItem * 3 + 1:0} s");
        Assert.Equal(got, a.HeroMined, "counted");
        Assert.Equal(0, inv.Count(MineRules.Stone), "nothing in the hero's inventory");
        Assert.Equal(0, a.InsideCount(mine.Id), "he stays outside (visible at the portal)");
        Assert.True(mine.Food == null, "no food state on the mine");
        // A full store: he waits.
        a.VillageDeposit(Team, MineRules.Stone, 1000);
        Run(a, c, perItem + 1);
        Assert.False(a.HeroWorkBusy(Me), "store full: waiting");
        // Walking away stops it.
        a.UpdatePosition(Me, px + 20, pz, false);
        Run(a, c, 0.2);
        Assert.Equal(0L, a.HeroWorkOf(Me), "walking away stops the work");
        Assert.True(sink.Events.OfType<HeroWorkEvent>().Any(e => e.NetId == Me && !e.Working && e.BuildingId == mine.Id), "stop broadcast");
    }

    static void HeroWorksAtForester()
    {
        var (a, c, sink, inv) = Setup(sites: false);
        Assert.True(HeroWorkRules.CanWork(FoodRules.Forester), "rules: the forester yes");
        var forester = a.Buildings.Add(new Building { Def = FoodRules.Forester, X = 0, Z = 0, Team = Team });
        var f = forester.GetFootprint();
        a.UpdatePosition(Me, f.CenterX, f.Z0 - 1.0, false);
        a.Handle(Me, new HeroWorkCommand(forester.Id));
        Assert.Equal(forester.Id, a.HeroWorkOf(Me), "working at the forester");
        // No saplings anywhere: waiting.
        Run(a, c, 1.0);
        Assert.False(a.HeroWorkBusy(Me), "no saplings: waiting");
        // One in the forester's store, two in the stockpile: the store goes first.
        a.InsertInto(forester, ForestryRules.SaplingBroadleaf, 1);
        a.VillageDeposit(Team, ForestryRules.SaplingConifer, 2);
        double cycle = HeroWorkRules.CycleSeconds(FoodRules.Forester);
        Run(a, c, cycle + 0.5);
        Assert.Equal(1, a.HeroPlanted, "one sapling per cycle");
        Assert.Equal(0, GameAuthority.StoredCount(forester, ForestryRules.SaplingBroadleaf), "taken from the forester's store first");
        Assert.Equal(2, a.VillageCount(Team, ForestryRules.SaplingConifer), "stockpile untouched so far");
        Run(a, c, cycle * 2 + 0.5);
        Assert.Equal(3, a.HeroPlanted, "then from the stockpile");
        Assert.Equal(0, a.VillageCount(Team, ForestryRules.SaplingConifer), "stockpile used");
        Assert.Equal(3, a.GrowingSaplings(forester), "three saplings grow in the work area");
        Run(a, c, 1.0);
        Assert.False(a.HeroWorkBusy(Me), "out of saplings: waiting");
        Assert.Equal(0, inv.Count(ForestryRules.SaplingConifer), "nothing from or into the hero's inventory");
    }

    static void HeroWorksAtFieldAndMill()
    {
        var (a, c, sink, inv) = Setup(sites: false);
        var field = a.Buildings.Add(new Building { Def = FoodRules.Field, X = 2, Z = 2, Team = Team });
        var f = field.GetFootprint();
        Assert.True(HeroWorkRules.CanWork(FoodRules.Field) && HeroWorkRules.CanWork(FoodRules.Mill) && !HeroWorkRules.CanWork(VillageRules.House), "rules: field and mill yes, house no");
        Assert.Equal("öffnen", BuildingUseRules.Verb(BuildingDatabase.Get(FoodRules.Field)), "hover verb (0.15: the window; Mitarbeiten is a button there)");
        // Too far: refused.
        a.UpdatePosition(Me, f.CenterX + 20, f.CenterZ, false);
        a.Handle(Me, new HeroWorkCommand(field.Id));
        Assert.Equal(0L, a.HeroWorkOf(Me), "too far: not working");
        // Next to the field: he sows it (no worker there).
        a.UpdatePosition(Me, f.CenterX, f.Z0 - 1.0, false);
        sink.Events.Clear();
        a.Handle(Me, new HeroWorkCommand(field.Id));
        Assert.Equal(field.Id, a.HeroWorkOf(Me), "working at the field");
        Assert.True(sink.Events.OfType<HeroWorkEvent>().Any(e => e.NetId == Me && e.Working && e.BuildingId == field.Id), "start broadcast");
        Run(a, c, 0.2);
        Assert.True(a.HeroWorkBusy(Me) && sink.Events.OfType<HeroWorkEvent>().Any(e => e.Busy), "busy (sowing) broadcast");
        Run(a, c, FoodRules.SowSeconds + 0.5);
        Assert.True(field.Food?.Sown > 0, "the hero sowed the field");
        Run(a, c, 1.0);
        Assert.False(a.HeroWorkBusy(Me), "waiting while the grain grows");
        // Ripe: he harvests the grain into the field's storage (not his inventory).
        a.DebugFoodAdvance(field.Id, FoodRules.GrowSeconds + 1);
        Run(a, c, 1.5);
        Run(a, c, FoodRules.HarvestSeconds + 1);
        Assert.True(GameAuthority.StoredCount(field, FoodRules.Grain) >= FoodRules.GrainPerHarvest, "harvested grain in the field's storage");
        Assert.Equal(0, inv.Count(FoodRules.Grain), "nothing in the hero's inventory");
        // Walking away stops it (with a broadcast).
        sink.Events.Clear();
        a.UpdatePosition(Me, f.CenterX + 15, f.CenterZ, false);
        Run(a, c, 0.2);
        Assert.Equal(0L, a.HeroWorkOf(Me), "walking away stops the work");
        Assert.True(sink.Events.OfType<HeroWorkEvent>().Any(e => e.NetId == Me && !e.Working), "stop broadcast");

        // Mill: grinds bread from grain with nobody employed; Stop ends it.
        var mill = a.Buildings.Add(new Building { Def = FoodRules.Mill, X = 20, Z = 2, Team = Team });
        a.InsertInto(mill, FoodRules.Grain, FoodRules.GrainPerBread * 2);
        var mf = mill.GetFootprint();
        a.UpdatePosition(Me, mf.CenterX, mf.Z0 - 1.0, false);
        a.Handle(Me, new HeroWorkCommand(mill.Id));
        Run(a, c, FoodRules.MillSeconds + 0.5);
        Assert.True(GameAuthority.StoredCount(mill, FoodRules.Bread) >= 1, "the hero ground bread");
        Assert.True(mill.Food?.Working == true, "the mill's sail turns while he works");
        a.Handle(Me, new HeroWorkCommand(mill.Id, true));
        Assert.Equal(0L, a.HeroWorkOf(Me), "stop command ends it");
        Run(a, c, 2.0);
        Assert.False(mill.Food?.Working == true, "the sail stops without him");
    }
}
