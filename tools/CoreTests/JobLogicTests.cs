using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.CoreTests;

/// <summary>0.15 job logic: demand-driven gathering, store-blocked workers switch jobs, idle builders, stockpile caps, worker chop speed.</summary>
public static class JobLogicTests
{
    const int Me = NetConst.HostNetId;
    const int Team = VillageRules.DefaultTeam;
    const string Wood = "item.wood", Water = VillageRules.Water;

    public static void Register(Action<string, Action> add)
    {
        add("joblogic: rules (gather demand, keep gathering, cap clamp, capacity with research, rest 30-60 s, chop factor)", Rules);
        add("joblogic: gatherers only while the store has room; nothing over the cap, nothing chopped left on the ground", DemandDriven);
        add("joblogic: a gatherer blocked by a full store builds a site at once; with nothing to do it rests idle and a new site wakes it", BlockedSwitches);
        add("joblogic: no stockpile path grows a key over its capacity (well, refunds, deposits, drink return)", StockCaps);
        add("joblogic: workers chop trees at a quarter of the speed (gather factor hook restores it)", ChopSpeed);
    }

    sealed class FakeNodes : INodeLookup
    {
        public readonly Dictionary<ResourceId, NodeFacts> Map = new();
        public bool TryGet(ResourceId id, out NodeFacts facts) => Map.TryGetValue(id, out facts);
        public IEnumerable<(ResourceId Id, NodeFacts Facts)> Near(double x, double z, double radius) =>
            Map.Where(kv => Math.Sqrt((kv.Value.X - x) * (kv.Value.X - x) + (kv.Value.Z - z) * (kv.Value.Z - z)) <= radius + kv.Value.ReachRadius)
               .Select(kv => (kv.Key, kv.Value)).ToList();
    }

    sealed class Sink : IEventSink
    {
        public readonly List<GameEvent> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add(e);
        public void Broadcast(GameEvent e) => Events.Add(e);
    }

    sealed class World
    {
        public WorldChanges Changes;
        public FakeNodes Nodes;
        public GameAuthority A;
        public Sink Sink;
        public Inventory Inv;
    }

    static World Setup()
    {
        var w = new World { Changes = new WorldChanges(9) { Now = 100 }, Nodes = new FakeNodes(), Sink = new Sink(), Inv = new Inventory(24) };
        w.A = new GameAuthority(w.Changes, new PileStore(), w.Nodes) { Sink = w.Sink, GroundAt = (x, z) => 2f, Events = new EventBus() };
        w.A.AddPlayer(Me, w.Inv, 0, 0);
        return w;
    }

    static Building Add(World w, string def, int x, int z, bool site = false) =>
        w.A.Buildings.Add(new Building { Def = def, X = x, Z = z, Team = Team, Construction = site ? 0f : null });

    static ResourceId AddTree(World w, long gx, long gz, double x, double z, int units = 30)
    {
        var id = new ResourceId(ResourceKind.Tree, gx, gz);
        w.Nodes.Map[id] = new NodeFacts(ResourceDatabase.Get(ResourceDatabase.BroadleafTree), x, z, 1f, units, 0f, 0.3f);
        return id;
    }

    static void Run(World w, double seconds, Func<bool> until = null)
    {
        for (double t = 0; t < seconds; t += 0.05)
        {
            w.Changes.Now += 0.05;
            w.A.Tick(0.05);
            if (until != null && until()) return;
        }
    }

    static void Priorities(World w, int wood = 0, int stone = 0, int food = 0, int build = 0, int transport = 0) =>
        w.A.SetJobPriorities(Team, new Dictionary<string, int> { ["wood"] = wood, ["stone"] = stone, ["food"] = food, ["build"] = build, ["transport"] = transport });

    static int PiledWood(World w) => w.A.Piles.All.Sum(p => p.Items?.Where(e => e?.Item == Wood).Sum(e => e.Count) ?? 0);

    // ---------------------------------------------------------------- tests

    static void Rules()
    {
        Assert.True(JobRules.GatherWanted(int.MaxValue, 1000, 10), "no limit: always");
        Assert.True(JobRules.GatherWanted(30, 2, 10), "30 free, 2 out: a third fits");
        Assert.False(JobRules.GatherWanted(29, 2, 10), "29 free, 2 out: no third");
        Assert.False(JobRules.GatherWanted(5, 0, 10), "less than a load free: nobody");
        Assert.True(JobRules.KeepGathering(20, 2, 10), "room for both: go on");
        Assert.False(JobRules.KeepGathering(19, 2, 10), "not for both: stop");
        Assert.False(JobRules.KeepGathering(0, 1, 10), "full: stop");
        Assert.Equal(5, StorageRules.Accept(195, 200, 10), "clamped to the cap");
        Assert.Equal(0, StorageRules.Accept(700, 600, 10), "over the cap: does not grow");
        Assert.Equal(10, StorageRules.Accept(700, int.MaxValue, 10), "no limit");
        Assert.Equal(0, StorageRules.Accept(0, 100, -3), "nothing to add");
        Assert.Equal(1, JobRules.SiteWorkersWhenIdle(0) / 2, "at least one");
        Assert.Equal(8, JobRules.SiteWorkersWhenIdle(4), "twice the slots when idle");
        Assert.Near(0.25, JobRules.WorkerGatherFactor(ResourceKind.Tree), 1e-9, "trees: a quarter");
        Assert.Near(1.0, JobRules.WorkerGatherFactor(ResourceKind.Rock), 1e-9, "rocks unchanged");
        Assert.True(JobRules.HaulRadius >= JobRules.GatherAreaRadius, "piles in the whole gather area are hauled");
        Assert.True(JobRules.RestMinSeconds >= 30 && JobRules.RestMaxSeconds <= 60, "rest 30-60 s");
        for (int i = 0; i < 50; i++)
        {
            double r = JobRules.RestSeconds(i * 7 + 1, i * 3.3);
            Assert.True(r >= 30 && r <= 60, $"rest time {r:0.0} in 30-60 s");
        }
        var tc = new Building { Def = VillageRules.TownCenter, Team = Team };
        var list = new List<Building> { tc };
        Assert.Equal(100, StorageRules.Capacity(list, Team, Water, 0), "water cap without research");
        Assert.Equal(125, StorageRules.Capacity(list, Team, Water, 25), "with +25 % storage research (the HUD shows what the authority enforces)");
        Assert.Equal(int.MaxValue, StorageRules.Capacity(new List<Building>(), Team, Water, 25), "no limit stays no limit");

        var w = Setup();
        Add(w, VillageRules.TownCenter, 0, 0);
        w.A.Tech.Team(Team).Researched.Add(TechDatabase.All.First(t => t.Effects.Any(e => e.Modifier == StoreRules.KeyLevels)).Id); // 0.36: storage research unlocks store levels
        w.A.Tech.Raise(Team); // clears the modifier cache
        Assert.Equal(StorageRules.Capacity(w.A.Buildings.All, Team, Wood, w.A.Tech.Modifier(Team, TechRules.KeyStorage)), w.A.StorageCapacity(Team, Wood), "client formula = authority capacity");
    }

    static void DemandDriven()
    {
        var w = Setup();
        Add(w, VillageRules.TownCenter, 0, 0);
        for (int i = 0; i < 12; i++) AddTree(w, 100 + i, 0, 10 + (i % 4) * 3, -6 + (i / 4) * 6, units: 40);
        w.A.VillageDeposit(Team, Wood, 170); // 30 free = room for three loads
        var ids = Enumerable.Range(0, 6).Select(i => w.A.SpawnWorker(Team, 5, -3 + i)).ToList();
        int maxGatherers = 0;
        Priorities(w, wood: 3);
        Run(w, 240, () =>
        {
            maxGatherers = Math.Max(maxGatherers, ids.Select(w.A.Units.Get).Count(u => u.Order == UnitOrder.Gather && !u.Resting));
            return false;
        });
        Assert.True(maxGatherers >= 1 && maxGatherers <= 3, $"at most three gatherers for 30 free (saw {maxGatherers})");
        Assert.True(w.A.VillageCount(Team, Wood) <= 200, $"never over the cap ({w.A.VillageCount(Team, Wood)})");
        Assert.True(w.A.VillageCount(Team, Wood) >= 190, $"the room got used ({w.A.VillageCount(Team, Wood)})");
        Assert.Equal(0, PiledWood(w), "no chopped wood left on the ground");
        var units = ids.Select(w.A.Units.Get).ToList();
        Assert.True(units.Count(u => u.Order == UnitOrder.Gather && !u.Resting) == 0, "nobody chops on at the full store");
        Assert.True(units.Sum(u => u.Carry == Wood ? u.CarryCount : 0) <= 20, "little wood held in hands");
    }

    static void BlockedSwitches()
    {
        var w = Setup();
        Add(w, VillageRules.TownCenter, 0, 0);
        var tree = AddTree(w, 200, 0, 12, 2, units: 60);
        long id = w.A.SpawnWorker(Team, 8, 2);
        var u = w.A.Units.Get(id);
        Priorities(w, wood: 3);
        Run(w, 10, () => u.Order == UnitOrder.Gather);
        Assert.Equal(UnitOrder.Gather, u.Order, "gathers while there is room");
        Assert.True(u.Auto, "automatic job");
        // A site waits nearby ("Bauen" still off), then building is switched on: the gatherer keeps gathering.
        var site = Add(w, VillageRules.House, 6, 8, site: true);
        Priorities(w, wood: 3, build: 3);
        Run(w, 1);
        Assert.Equal(UnitOrder.Gather, u.Order, "keeps its gather job while the store has room");
        // The store fills up (e.g. the hero deposits): it switches to the site instead of resting.
        w.A.VillageDeposit(Team, Wood, 200);
        int blocked0 = w.A.StoreBlockedCount;
        Run(w, 30, () => u.Order == UnitOrder.Build);
        Assert.Equal(UnitOrder.Build, u.Order, "switches to building instead of resting");
        Assert.Equal(site.Id, u.Target, "the waiting site");
        Assert.True(w.A.StoreBlockedCount > blocked0, "handed back by the full store");
        Assert.False(u.Resting, "not resting");
        Run(w, 200, () => w.A.Buildings.Get(site.Id)?.Construction == null);
        Assert.True(w.A.Buildings.Get(site.Id)?.Construction == null, "site built");

        // Blocked with nothing else to do: rests idle (30-60 s); a new site wakes it within a few seconds.
        var w3 = Setup();
        Add(w3, VillageRules.TownCenter, 0, 0);
        var tree3 = AddTree(w3, 201, 0, 12, 2, units: 60);
        var r = w3.A.Units.Get(w3.A.SpawnWorker(Team, 8, 2));
        Priorities(w3, wood: 3, build: 3);
        Run(w3, 10, () => r.Order == UnitOrder.Gather);
        w3.A.VillageDeposit(Team, Wood, 200);
        Run(w3, 20, () => r.Resting);
        Assert.True(r.Resting && r.Order == UnitOrder.Idle, $"rests idle when nothing fits (order {r.Order}, resting {r.Resting})");
        double wait = w3.A.RestUntil(r) - w3.A.JobTime;
        Assert.True(wait > 20 && wait <= JobRules.RestMaxSeconds, $"rest time 30-60 s ({wait:0})");
        Assert.True(UnitRules.CountsAsIdle(r), "counts as idle for the player");
        var site2 = Add(w3, VillageRules.House, -8, 8, site: true);
        Run(w3, JobRules.BuildWakeSeconds * 2 + 1, () => r.Order == UnitOrder.Build);
        Assert.Equal(UnitOrder.Build, r.Order, "a resting idle worker takes the new site by itself");
        Assert.Equal(site2.Id, r.Target, "the new site");

        // Idle workers help beyond the site's slots.
        var w2 = Setup();
        Add(w2, VillageRules.TownCenter, 0, 0);
        var small = Add(w2, VillageRules.House, 8, 8, site: true);
        int slots = JobRules.SiteWorkers(BuildingDatabase.Get(VillageRules.House));
        var ids = Enumerable.Range(0, slots + 2).Select(i => w2.A.SpawnWorker(Team, 6, 4 + i * 0.5)).ToList();
        Priorities(w2, build: 3);
        Run(w2, 20, () => ids.All(i => w2.A.Units.Get(i).Order == UnitOrder.Build));
        Assert.Equal(slots + 2, ids.Count(i => w2.A.Units.Get(i).Order == UnitOrder.Build), $"all {slots + 2} idle workers build ({slots} slots)");
    }

    static void StockCaps()
    {
        var w = Setup();
        Add(w, VillageRules.TownCenter, 0, 0);
        int cap = w.A.StorageCapacity(Team, Water);
        w.A.Village.Add(Team, Water, cap + 50); // over the cap (e.g. after a cap reduction)
        int before = w.A.VillageCount(Team, Water);
        var well = Add(w, VillageRules.Well, 10, 0);
        long id = w.A.SpawnWorker(Team, 9, 2);
        Priorities(w, food: 3);
        Run(w, 30);
        Assert.Equal(0, w.A.WorkersAt(well.Id), "no worker sent to a well whose water has no room");
        Assert.Equal(before, w.A.VillageCount(Team, Water), "the well does not grow an over-full water stock");
        Assert.Equal(0, w.A.VillageDeposit(Team, Wood, 0), "nothing");
        w.A.Village.Add(Team, Wood, 250);
        Assert.Equal(0, w.A.VillageDeposit(Team, Wood, 10), "over the cap: deposit takes nothing");
        // A refund (cancelled site) does not lift wood over its cap either.
        var site = Add(w, VillageRules.House, -10, 0, site: true);
        w.A.UpdatePosition(Me, -11, -1.5, false);
        w.A.Handle(Me, new RemoveBuildingCommand(site.Id));
        Assert.True(w.A.Buildings.Get(site.Id) == null, "site removed");
        Assert.Equal(250, w.A.VillageCount(Team, Wood), "refund clamped: still 250");
        // Below the cap the refund fills only up to it.
        w.A.Village.Take(Team, Wood, 55); // 195
        var site2 = Add(w, VillageRules.House, -10, 0, site: true);
        w.A.Handle(Me, new RemoveBuildingCommand(site2.Id));
        Assert.Equal(200, w.A.VillageCount(Team, Wood), "refund up to the cap");
        // The well below the cap fills to the cap and stops there.
        w.A.Village.Take(Team, Water, w.A.VillageCount(Team, Water) - (cap - 2));
        Run(w, 40, () => w.A.VillageCount(Team, Water) >= cap);
        Run(w, 10);
        Assert.Equal(1, w.A.Units.All.Count(u => u.Order == UnitOrder.Work) + w.A.Units.All.Count(u => u.Order == UnitOrder.Idle) , "one worker");
        Assert.Equal(cap, w.A.VillageCount(Team, Water), "well fills to the cap exactly");
    }

    static int ChopUnits(double factorHook, double seconds)
    {
        var w = Setup();
        Add(w, VillageRules.TownCenter, 0, 0);
        var tree = AddTree(w, 300, 0, 8, 2, units: 200);
        if (factorHook > 0) w.A.UnitGatherFactor = _ => factorHook;
        w.A.StoreHandlingScale = 0; // 0.36: chop speed only, without the time at the store
        long id = w.A.SpawnWorker(Team, 7, 2);
        w.A.OrderUnits(Me, new UnitOrderCommand(new List<long> { id }, UnitOrder.Gather, 8, 2, tree));
        Run(w, seconds);
        return (int)Math.Round(200 - w.Changes.UnitsLeft(tree, 200, 0));
    }

    static void ChopSpeed()
    {
        int slow = ChopUnits(0, 60);
        int fast = ChopUnits(4, 60); // the hook times four = the old speed
        Assert.True(slow > 0, $"chops ({slow} units in 60 s)");
        Assert.True(fast >= slow * 3, $"a quarter of the old speed ({slow} vs {fast} units in 60 s)");
    }
}
