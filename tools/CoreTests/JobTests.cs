using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.CoreTests;

/// <summary>Job board (0.12): storage capacity, resting on a full store, job choice, carrying, workplaces, sync.</summary>
public static class JobTests
{
    const int Me = NetConst.HostNetId;
    const int Team = VillageRules.DefaultTeam;
    const string Wood = "item.wood", Planks = "item.planks", Apple = "item.apple", Food = VillageRules.Food;
    const string Mill = "building.test_mill";

    public static void Register(Action<string, Action> add)
    {
        add("jobs: storage capacity per item from town centre and storehouses; deposits stop at the limit", Capacity);
        add("jobs: full store -> gatherer rests, checks again only after 3-8 min of game time (fake clock)", RestAndRecheck);
        add("jobs: score and choice by priority, urgency and distance; idle workers build sites by themselves", JobChoice);
        add("jobs: carriers bring an urgent input from the stockpile and take outputs to the store", CarryInputsAndOutputs);
        add("jobs: workplace employment runs the registered tick; WorkersAt, MoveUnitTo, manual order pins", WorkplaceEmployment);
        add("jobs: gatherers stay around their gather point", GatherPoint);
        add("jobs: priorities, resting and capacities reach the clients (JSON)", SyncToClients);
        add("jobs: far from every player (coarse simulation) workplaces still work and carriers still carry", FarJobsCoarse); // 0.12 many units
        add("jobs: five priority levels, weights rise strictly; 0.12 priorities (0..3) migrate on load and only once", PriorityLevels); // 0.13
        add("jobs: workers resting at a full store count as idle for the player; an order wakes them", RestingCountsAsIdle); // 0.13
    }

    // ---------------------------------------------------------------- fixtures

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
        // The real buildings plus a fake production building (one worker, wants 20 wood, keeps outputs).
        string json = File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json"));
        const string fake = "{ \"id\": \"building.test_mill\", \"name\": \"Testmühle\", \"category\": \"Test\", \"sizeX\": 2, \"sizeZ\": 2, \"height\": 2, "
            + "\"cost\": [ { \"item\": \"item.wood\", \"amount\": 1 } ], \"storageSlots\": 4, \"workerSlots\": 1, \"inputs\": [ { \"item\": \"item.wood\", \"amount\": 20 } ] },";
        int at = json.LastIndexOf("\"buildings\": [", StringComparison.Ordinal) + "\"buildings\": [".Length;
        BuildingDatabase.LoadFromJson(json.Insert(at, fake));
        Assert.True(BuildingDatabase.Get(Mill)?.WorkerSlots == 1, "fake mill loaded");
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

    // ---------------------------------------------------------------- tests

    static void Capacity()
    {
        var w = Setup();
        Assert.Equal(int.MaxValue, w.A.StorageCapacity(Team, Wood), "no storage building: no limit");
        Add(w, VillageRules.TownCenter, 0, 0);
        Assert.Equal(200, w.A.StorageCapacity(Team, Wood), "town centre: 200 per item");
        Assert.Equal(int.MaxValue, w.A.StorageCapacity(Team, Food), "0.32: Nahrung (the sum) has no cap of its own");
        Assert.Equal(60, w.A.StorageCapacity(Team, Apple), "0.32: town centre: 60 of each food item");
        var lager = Add(w, VillageRules.Storehouse, 10, 0, site: true);
        Assert.Equal(200, w.A.StorageCapacity(Team, Wood), "a storehouse site adds nothing yet");
        w.A.AddBuildWork(lager.Id, 1000);
        Assert.Equal(300, w.A.StorageCapacity(Team, Wood), "finished storehouse: +100");
        Assert.Equal(90, w.A.StorageCapacity(Team, Apple), "finished storehouse: +30 of each food item");
        Assert.Equal(0, w.A.StorageCapacity(2, Wood) == int.MaxValue ? 0 : 1, "other team without buildings: no limit");

        Assert.Equal(250, w.A.VillageDeposit(Team, Wood, 250), "250 fit");
        Assert.Equal(50, w.A.VillageDeposit(Team, Wood, 100), "only 50 more fit");
        Assert.Equal(300, w.A.VillageCount(Team, Wood), "full");
        Assert.True(w.A.IsStorageFull(Team, Wood), "IsStorageFull");
        Assert.Equal(0, w.A.StorageFree(Team, Wood), "no room");
        Assert.Equal(90, w.A.StorageFree(Team, Apple), "room for apples");

        // "Alles einlagern" keeps what does not fit.
        w.Inv.Add(Wood, 20);
        w.Inv.Add("item.stone", 5);
        w.A.UpdatePosition(Me, 11, -1.5, false);
        w.A.Handle(Me, new VillageDepositCommand(lager.Id));
        Assert.Equal(20, w.Inv.Count(Wood), "wood stays in the inventory");
        Assert.Equal(0, w.Inv.Count("item.stone"), "stone went in");
        Assert.True(w.Sink.Events.OfType<NoticeEvent>().Any(n => n.Text.Contains("Lager voll")), "notice about the full store");

        // Clients compute the same capacity from their buildings.
        Assert.Equal(300, StorageRules.Capacity(w.A.Buildings.All, Team, Wood), "StorageRules");
        Assert.Equal("300 / 300", StorageRules.Text(300, 300), "text");
        Assert.Near(1.0, StorageRules.Fill(300, 300), 1e-9, "fill");
    }

    static void RestAndRecheck()
    {
        var w = Setup();
        Add(w, VillageRules.TownCenter, 0, 0);
        var tree = AddTree(w, 3, 0, 12, 2);
        w.A.VillageDeposit(Team, Wood, 200);
        var ids = new List<long> { w.A.SpawnWorker(Team, 6, 2), w.A.SpawnWorker(Team, 6, 3.5) };
        w.A.OrderUnits(Me, new UnitOrderCommand(ids, UnitOrder.Gather, 12, 2, tree));
        var units = ids.Select(w.A.Units.Get).ToList();
        Run(w, 20, () => units.All(u => u.Resting));
        Assert.True(units.All(u => u.Resting && u.Order == UnitOrder.Gather), "both rest, keeping their order");
        Assert.True(units.All(u => u.Activity == UnitActivity.Rest), "sitting animation");
        Assert.Equal(JobRules.TextResting, UnitRules.JobText(units[0]), "panel text");
        Assert.True(w.Sink.Events.OfType<UnitUpsertEvent>().Any(e => e.Unit.Resting), "resting is sent to clients");
        var waits = units.Select(u => w.A.RestUntil(u) - w.A.JobTime).ToList();
        Assert.True(waits.All(d => d >= JobRules.RestMinSeconds - 1 && d <= JobRules.RestMaxSeconds), $"rests 3-8 min ({string.Join(", ", waits.Select(d => d.ToString("0")))})");
        Assert.True(Math.Abs(waits[0] - waits[1]) > 0.5, "randomised per worker");
        double units0 = w.Changes.UnitsLeft(tree, 30, 0);

        // Something is taken out: they do NOT run off at once.
        w.A.Village.Take(Team, Wood, 60);
        Run(w, JobRules.RestMinSeconds * 0.5); // 0.15: rests are 30-60 s
        Assert.True(units.All(u => u.Resting), "still resting a while later");
        Assert.Near(units0, w.Changes.UnitsLeft(tree, 30, 0), 1e-6, "no chopping while resting");

        // Fake clock: the rest time is over for the first worker -> it gets up and works; the second still sits.
        var first = units.OrderBy(u => w.A.RestUntil(u)).First();
        var second = units.First(u => u != first);
        w.A.JobTime = w.A.RestUntil(first) + 0.01;
        Run(w, 10, () => w.Changes.UnitsLeft(tree, 30, 0) < units0);
        Assert.False(first.Resting, "first worker got up");
        Assert.True(second.Resting, "second worker still rests (its own time)");
        Assert.True(w.Changes.UnitsLeft(tree, 30, 0) < units0, "chops again");

        // Still full at the re-check: rests again for a new random time.
        w.A.VillageDeposit(Team, Wood, 200);
        w.A.JobTime = w.A.RestUntil(second) + 0.01;
        Run(w, 0.2);
        Assert.True(second.Resting && w.A.RestUntil(second) - w.A.JobTime >= JobRules.RestMinSeconds - 1, "full at the check: rests on");

        // A worker delivering into a full store rests at the drop-off with its load.
        var w2 = Setup();
        Add(w2, VillageRules.TownCenter, 0, 0);
        w2.A.VillageDeposit(Team, Wood, 200);
        var pile = w2.A.Piles.Drop(8, 0, new[] { new ItemStack(Wood, 6) });
        long h = w2.A.SpawnWorker(Team, 7, 1);
        w2.A.OrderUnits(Me, new UnitOrderCommand(new List<long> { h }, UnitOrder.Haul, 0, 0, null, pile.Id));
        var hu = w2.A.Units.Get(h);
        Run(w2, 20, () => hu.Resting);
        Assert.True(hu.Resting && hu.CarryCount == 6, "hauler rests with its load at the full store");
    }

    static void JobChoice()
    {
        // Pure score.
        Assert.Equal(0.0, JobRules.Score(0, 1, 1, 0), "priority off");
        Assert.True(JobRules.Score(2, 0, 5, 0) > JobRules.Score(2, 0, 40, 0), "nearer is better");
        Assert.True(JobRules.Score(2, 1, 20, 0) > JobRules.Score(2, 0, 20, 0), "more urgent is better");
        Assert.True(JobRules.Score(3, 0, 20, 0) > JobRules.Score(1, 0, 20, 0), "higher priority is better");
        Assert.True(JobRules.Score(2, 0, 20, 4) < JobRules.Score(2, 0, 20, 0), "crowded category is less attractive");

        var w = Setup();
        Add(w, VillageRules.TownCenter, 0, 0);
        var near = Add(w, VillageRules.House, 8, 8, site: true);
        var far = Add(w, VillageRules.House, 40, 8, site: true);
        long id = w.A.SpawnWorker(Team, 6, 6);
        var u = w.A.Units.Get(id);
        Run(w, 10);
        Assert.Equal(UnitOrder.Idle, u.Order, "priorities off: stays idle");
        var assigned = new List<JobCategory>();
        w.A.JobAssigned += (_, c) => assigned.Add(c);
        Priorities(w, build: 3);
        Run(w, 3);
        Assert.Equal(UnitOrder.Build, u.Order, "takes the build job");
        Assert.Equal(near.Id, u.Target, "the nearer site");
        Assert.True(u.Auto, "automatic job");
        Assert.True(assigned.SequenceEqual(new[] { JobCategory.Build }), "JobAssigned raised");
        Run(w, 120, () => w.A.Buildings.Get(far.Id)?.Construction == null);
        Assert.True(w.A.Buildings.Get(near.Id).Construction == null && w.A.Buildings.Get(far.Id).Construction == null, "both sites built by itself");

        // Urgency: two mills want wood, the emptier one gets it first.
        var w2 = Setup();
        Add(w2, VillageRules.TownCenter, 0, 0);
        w2.A.VillageDeposit(Team, Wood, 100);
        var a = Add(w2, Mill, 10, 6);
        var b = Add(w2, Mill, 10, -14);
        a.Storage = new List<SlotData> { new() { Slot = 0, Item = Wood, Count = 8 } };
        long c = w2.A.SpawnWorker(Team, 6, -1);
        Priorities(w2, transport: 3);
        Run(w2, 8, () => w2.A.Units.Get(c).Order != UnitOrder.Idle);
        var cu = w2.A.Units.Get(c);
        Assert.Equal(UnitOrder.Carry, cu.Order, "carry job");
        Assert.Equal(b.Id, cu.Target, "to the emptier mill (more urgent)");
        Assert.Equal(Wood, cu.Want, "wood");
        Assert.Equal(0L, cu.Source, "from the stockpile");
    }

    static void CarryInputsAndOutputs()
    {
        var w = Setup();
        Add(w, VillageRules.TownCenter, 0, 0);
        w.A.VillageDeposit(Team, Wood, 100);
        var mill = Add(w, Mill, 12, 0);
        Priorities(w, transport: 3);
        var ids = new List<long> { w.A.SpawnWorker(Team, 5, -2), w.A.SpawnWorker(Team, 5, 4) };
        Run(w, 40, () => StoredWood(mill) >= 20);
        Assert.Equal(20, StoredWood(mill), "the mill got the 20 wood it wants");
        Assert.Equal(80, w.A.VillageCount(Team, Wood), "taken from the stockpile");
        Assert.True(w.Sink.Events.OfType<VillageEvent>().Any(e => e.Items != null && e.Items.TryGetValue(Wood, out int n) && n < 100), "stockpile change sent");
        Run(w, 5);
        Assert.True(ids.Select(w.A.Units.Get).All(u => u.Order == UnitOrder.Idle && u.CarryCount == 0), "done: idle again, hands empty");
        Assert.Equal(20, StoredWood(mill), "not more than wanted (half full is not urgent)");

        // Outputs (planks) are taken to the store.
        // 15: whether one or both carriers pick it up in the same scan, the rest (>= OutputCarryMin) is a job again (0.12 fixed unit steps).
        mill.Storage.Add(new SlotData { Slot = 3, Item = Planks, Count = 15 });
        Run(w, 60, () => w.A.VillageCount(Team, Planks) >= 15);
        Assert.Equal(15, w.A.VillageCount(Team, Planks), "planks in the stockpile");
        Assert.True(!mill.Storage.Any(s => s.Item == Planks && s.Count > 0), "mill emptied of planks");
        Assert.Equal(20, StoredWood(mill), "inputs stay");
    }

    static int StoredWood(Building b) => b.Storage?.Where(s => s != null && s.Item == Wood).Sum(s => s.Count) ?? 0;

    static void WorkplaceEmployment()
    {
        var w = Setup();
        Add(w, VillageRules.TownCenter, 0, 0);
        var mill = Add(w, Mill, 12, 0);
        int calls = 0;
        bool moved = false, arrived = false;
        w.A.RegisterWorkplace(Mill, (auth, worker, place, dt) =>
        {
            calls++;
            if (calls == 10) auth.MoveUnitTo(worker, place.X + 6, place.Z + 6);
            if (calls > 10 && !moved && auth.UnitArrived(worker))
            {
                moved = true;
                arrived = Math.Abs(worker.X - (place.X + 6)) < 0.6 && Math.Abs(worker.Z - (place.Z + 6)) < 0.6;
            }
        });
        Assert.Equal(0, w.A.WorkersAt(mill.Id), "nobody yet");
        long id = w.A.SpawnWorker(Team, 4, 4);
        var u = w.A.Units.Get(id);
        long other = w.A.SpawnWorker(Team, 4, 6);
        Priorities(w, food: 3);
        Run(w, 20, () => w.A.WorkersAt(mill.Id) > 0);
        Assert.Equal(1, w.A.WorkersAt(mill.Id), "one worker employed (one slot)");
        var worker = w.A.Units.Get(id).Order == UnitOrder.Work ? u : w.A.Units.Get(other);
        Assert.Equal(UnitOrder.Work, worker.Order, "work order");
        Assert.Equal(mill.Id, worker.Target, "at the mill");
        Assert.Equal(JobRules.TextWorking, UnitRules.JobText(worker), "panel text");
        Assert.Equal(UnitOrder.Idle, (worker == u ? w.A.Units.Get(other) : u).Order, "the second has no slot");
        Run(w, 15, () => moved);
        Assert.True(calls > 10, $"workplace tick runs ({calls})");
        Assert.True(moved && arrived, "MoveUnitTo walks, UnitArrived reports it");
        // A player's order takes the worker away and pins it (not automatic any more).
        w.A.OrderUnits(Me, new UnitOrderCommand(new List<long> { worker.Id }, UnitOrder.Move, 0, 12));
        Assert.Equal(0, w.A.WorkersAt(mill.Id), "left the workplace");
        Assert.False(worker.Auto, "pinned to the player's order");
        Assert.Equal(UnitOrder.Move, worker.Order, "follows the player");
        // The other idle worker fills the free slot.
        Run(w, 10, () => w.A.WorkersAt(mill.Id) > 0);
        Assert.Equal(1, w.A.WorkersAt(mill.Id), "slot filled again");
        // Torn down: the worker becomes idle.
        w.A.Buildings.Remove(mill.Id);
        Run(w, 1);
        Assert.Equal(0, w.A.WorkersAt(mill.Id), "no workplace");
        Assert.True(w.A.Units.All.All(x => x.Order != UnitOrder.Work), "nobody works there any more");
    }

    static void GatherPoint()
    {
        var w = Setup();
        Add(w, VillageRules.TownCenter, -6, -2);
        var t1 = AddTree(w, 1, 0, 4, 0, units: 3);
        var t2 = AddTree(w, 2, 0, 10, 0, units: 3); // within the gather radius
        var t3 = AddTree(w, 5, 0, 26, 0, units: 3); // 22 m away: was in reach of the old "next node" search, not of the gather point
        long id = w.A.SpawnWorker(Team, 2, 2);
        var u = w.A.Units.Get(id);
        w.A.OrderUnits(Me, new UnitOrderCommand(new List<long> { id }, UnitOrder.Gather, 4, 0, t1));
        Assert.Near(4, u.AnchorX, 1e-9, "gather point = the ordered node");
        Run(w, 200, () => u.Order == UnitOrder.Idle && u.CarryCount == 0);
        Assert.True(w.Changes.IsDepleted(t1) && w.Changes.IsDepleted(t2), "both trees near the gather point felled");
        Assert.False(w.Changes.IsDepleted(t3) || w.Changes.UnitsLeft(t3, 3, 0) < 3, "the far tree is left alone");
        Assert.Equal(UnitOrder.Idle, u.Order, "then idle");
    }

    static void SyncToClients()
    {
        var w = Setup();
        Add(w, VillageRules.TownCenter, 0, 0);
        w.A.EnsureJobPriorities(Team, JobRules.DefaultPriorities);
        w.A.EnsureJobPriorities(Team, JobRules.OffPriorities); // only once
        Assert.Equal(JobRules.High, w.A.JobPriority(Team, JobCategory.Build), "defaults set");
        var opts = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var snap = JsonSerializer.Deserialize<WorldSnapshot>(JsonSerializer.Serialize(w.A.Snapshot(), opts), opts);
        var mirror = new ClientMirror(new WorldChanges(9), new PileStore(), new Inventory(8), 2, _ => { });
        mirror.ApplySnapshot(snap);
        Assert.Equal(JobRules.High, JobRules.Priority(mirror.Village.JobsOf(Team), JobCategory.Build), "priorities in the snapshot");
        // A player changes a priority through the command (also through JSON).
        w.Sink.Events.Clear();
        var cmd = JsonSerializer.Deserialize<GameCommand>(JsonSerializer.Serialize<GameCommand>(new JobPriorityCommand("stone", JobRules.VeryHigh), opts), opts);
        w.A.Handle(Me, cmd);
        w.A.Handle(Me, new JobPriorityCommand("nonsense", 3));
        Assert.Equal(JobRules.VeryHigh, w.A.JobPriority(Team, JobCategory.Stone), "stone set to Sehr hoch");
        foreach (var e in w.Sink.Events)
            mirror.Deliver(JsonSerializer.Deserialize<GameEvent>(JsonSerializer.Serialize(e, opts), opts));
        Assert.Equal(JobRules.VeryHigh, JobRules.Priority(mirror.Village.JobsOf(Team), JobCategory.Stone), "mirror got the new priority");
        Assert.Equal(JobRules.Normal, JobRules.Priority(mirror.Village.JobsOf(Team), JobCategory.Wood), "others kept");
        Assert.Equal(1, w.Sink.Events.OfType<JobConfigEvent>().Count(), "one event (the bad command is ignored)");
        // Resting and Auto travel with the unit.
        var u = new Unit { Id = 5, Team = Team, X = 1, Z = 2, Order = UnitOrder.Work, Target = 9, Auto = true, Resting = true };
        var back = (UnitUpsertEvent)JsonSerializer.Deserialize<GameEvent>(JsonSerializer.Serialize<GameEvent>(new UnitUpsertEvent(u), opts), opts);
        mirror.Deliver(back);
        var m = mirror.Units.Get(5);
        Assert.True(m.Resting && m.Auto && m.Order == UnitOrder.Work, "flags mirrored");
        // Capacity: the client computes it from the mirrored buildings.
        Assert.Equal(200, StorageRules.Capacity(mirror.Buildings.All, Team, Wood), "client capacity");
    }
    /// <summary>0.12 many units: a workplace and a carrier 2 km from the only player run in the coarse simulation (one step a second).</summary>
    static void FarJobsCoarse()
    {
        var w = Setup();
        const int X = 2000;
        Add(w, VillageRules.TownCenter, X, 0);
        w.A.VillageDeposit(Team, Wood, 100);
        var mill = Add(w, Mill, X + 12, 0);
        int calls = 0;
        double worked = 0, maxDt = 0;
        w.A.RegisterWorkplace(Mill, (auth, worker, place, dt) =>
        {
            calls++;
            worked += dt;
            maxDt = Math.Max(maxDt, dt);
        });
        var ids = new List<long> { w.A.SpawnWorker(Team, X + 5, -2), w.A.SpawnWorker(Team, X + 5, 4) };
        Priorities(w, food: 3, transport: 2);
        Run(w, 90, () => StoredWood(mill) >= 10 && worked > 20);
        Assert.Equal(2, w.A.UnitStats.CoarseUnits, "both workers run the coarse simulation");
        Assert.Equal(0L, w.A.UnitStats.PathSearches, "no path search far away");
        Assert.Equal(1, w.A.WorkersAt(mill.Id), "one worker employed at the far workplace");
        Assert.True(calls > 0 && worked > 20, $"the workplace tick runs ({calls} calls, {worked:0} s of work)");
        Assert.True(maxDt > 0.5 && maxDt < 1.6, $"at the coarse rate with the gathered time (dt up to {maxDt:0.00} s)");
        Assert.Equal(10, StoredWood(mill), "a far carrier brought a load of the wood the workplace wants (one free worker; half full is not urgent)");
        Assert.Equal(90, w.A.VillageCount(Team, Wood), "taken from the stockpile");
    }

    /// <summary>0.13: Aus + five levels; the weight in the score rises with every level; 0.12 saves keep their names.</summary>
    static void PriorityLevels()
    {
        Assert.Equal(5, JobRules.MaxPriority, "five levels besides Aus");
        var names = Enumerable.Range(0, JobRules.MaxPriority + 1).Select(JobRules.PriorityText).ToList();
        Assert.Equal("Aus|Sehr niedrig|Niedrig|Normal|Hoch|Sehr hoch", string.Join("|", names), "names");
        Assert.Equal(0.0, JobRules.Weight(0), "Aus weighs nothing");
        for (int p = 1; p <= JobRules.MaxPriority; p++)
        {
            Assert.True(JobRules.Weight(p) > JobRules.Weight(p - 1), $"weight rises {p - 1} -> {p}");
            foreach (var (urg, dist, crowd) in new[] { (0.0, 5.0, 0), (1.0, 60.0, 3), (0.5, 20.0, 10) })
                Assert.True(JobRules.Score(p, urg, dist, crowd) > JobRules.Score(p - 1, urg, dist, crowd), $"score rises {p - 1} -> {p} ({urg}, {dist}, {crowd})");
        }
        Assert.Equal(JobRules.Priority(new Dictionary<string, int> { ["wood"] = 99 }, JobCategory.Wood), JobRules.MaxPriority, "clamped");
        // Wells: at least "Niedrig" while anything is on, a higher food priority stays (monotonic).
        for (int p = 0; p <= JobRules.MaxPriority; p++)
        {
            int well = JobRules.WorkPriority(VillageRules.Well, p, true);
            Assert.True(well >= p && well >= JobRules.WellMinPriority, $"well priority {well} for food {p}");
            if (p > 0) Assert.True(well >= JobRules.WorkPriority(VillageRules.Well, p - 1, true), "well priority monotonic");
        }

        // Migration of the 0.12 scale: Aus/Niedrig/Normal/Hoch = 0..3 keep their names.
        Assert.Equal("0 2 3 4", string.Join(" ", new[] { 0, 1, 2, 3 }.Select(JobRules.MigrateFrom012)), "0.12 -> 0.13 values");
        string folder = Path.Combine(Path.GetTempPath(), "ms_jobs_migrate_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            File.WriteAllText(Path.Combine(folder, VillageStore.FileName),
                "{ \"version\": 1, \"teams\": [ { \"team\": 1, \"items\": { \"item.wood\": 5 }, \"workers\": 2, \"capacity\": 5, "
                + "\"jobs\": { \"wood\": 2, \"stone\": 1, \"food\": 0, \"build\": 3, \"transport\": 2 } } ] }");
            var store = new VillageStore();
            store.Load(folder);
            Assert.True(store.LastError == null, $"old file loads ({store.LastError})");
            string Text(VillageStore v) => string.Join(" ", JobRules.Keys.Select(k => $"{k}={JobRules.Priority(v.JobsOf(1), JobRules.Parse(k).Value)}"));
            Assert.Equal("wood=3 stone=2 food=0 build=4 transport=3", Text(store), "0.12 priorities migrated (Normal, Niedrig, Aus, Hoch, Normal)");
            store.Save(folder);
            var again = new VillageStore();
            again.Load(folder);
            Assert.Equal("wood=3 stone=2 food=0 build=4 transport=3", Text(again), "saved on the new scale: not migrated twice");
            Assert.True(File.ReadAllText(Path.Combine(folder, VillageStore.FileName)).Contains("jobScale", StringComparison.OrdinalIgnoreCase), "scale saved");
            // The snapshot of a 0.13 authority is not migrated again on the client.
            var w = Setup();
            w.A.SetJobPriorities(Team, new Dictionary<string, int> { ["wood"] = JobRules.VeryLow, ["build"] = JobRules.VeryHigh });
            var opts = new JsonSerializerOptions(JsonSerializerDefaults.Web);
            var snap = JsonSerializer.Deserialize<WorldSnapshot>(JsonSerializer.Serialize(w.A.Snapshot(), opts), opts);
            var mirror = new ClientMirror(new WorldChanges(9), new PileStore(), new Inventory(8), 2, _ => { });
            mirror.ApplySnapshot(snap);
            Assert.Equal(JobRules.VeryLow, JobRules.Priority(mirror.Village.JobsOf(Team), JobCategory.Wood), "Sehr niedrig in the snapshot");
            Assert.Equal(JobRules.VeryHigh, JobRules.Priority(mirror.Village.JobsOf(Team), JobCategory.Build), "Sehr hoch in the snapshot");
        }
        finally
        {
            try { Directory.Delete(folder, true); } catch (IOException) { }
        }

        // Effect on the board: one idle worker between a site (Bauen) and a tree (Holz) the same distance away
        // takes the category with the higher priority, whichever it is.
        foreach (var (wood, build, expect) in new[] { (JobRules.VeryHigh, JobRules.VeryLow, UnitOrder.Gather), (JobRules.VeryLow, JobRules.VeryHigh, UnitOrder.Build),
                     (JobRules.High, JobRules.Normal, UnitOrder.Gather), (JobRules.Low, JobRules.Normal, UnitOrder.Build) })
        {
            var w = Setup();
            Add(w, VillageRules.TownCenter, 0, 0);
            Add(w, VillageRules.House, 14, 8, site: true);
            AddTree(w, 3, 0, 18, -4);
            Priorities(w, wood: wood, build: build);
            long id = w.A.SpawnWorker(Team, 15, 2);
            var u = w.A.Units.Get(id);
            Run(w, 20, () => u.Order != UnitOrder.Idle);
            Assert.Equal(expect, u.Order, $"wood {JobRules.PriorityText(wood)}, build {JobRules.PriorityText(build)}");
        }
    }

    /// <summary>0.13: a worker resting at a full store counts as idle for the player (counter, "."); an order wakes it.</summary>
    static void RestingCountsAsIdle()
    {
        Assert.True(UnitRules.CountsAsIdle(new Unit { Order = UnitOrder.Idle }), "idle");
        Assert.False(UnitRules.CountsAsIdle(new Unit { Order = UnitOrder.Gather }), "working");
        Assert.True(UnitRules.CountsAsIdle(new Unit { Order = UnitOrder.Gather, Resting = true }), "resting gatherer");
        Assert.True(UnitRules.CountsAsIdle(new Unit { Order = UnitOrder.Work, Resting = true }), "resting at a workplace");
        Assert.False(UnitRules.CountsAsIdle(null), "null");

        var w = Setup();
        Add(w, VillageRules.TownCenter, 0, 0);
        var tree = AddTree(w, 3, 0, 12, 2);
        w.A.VillageDeposit(Team, Wood, 200);
        var ids = new List<long> { w.A.SpawnWorker(Team, 6, 2), w.A.SpawnWorker(Team, 6, 3.5), w.A.SpawnWorker(Team, -6, 3.5) };
        w.A.OrderUnits(Me, new UnitOrderCommand(ids.Take(2).ToList(), UnitOrder.Gather, 12, 2, tree));
        var units = ids.Select(w.A.Units.Get).ToList();
        Run(w, 20, () => units[0].Resting && units[1].Resting);
        int Idle() => w.A.Units.All.Count(u => u.Team == Team && UnitRules.CountsAsIdle(u));
        Assert.True(units[0].Resting && units[1].Resting && units[2].IsIdle, "two rest, one idle");
        Assert.Equal(3, Idle(), "idle count includes the resting ones");
        Assert.Equal(2, w.A.Units.All.Count(u => u.Team == Team && u.IsIdle == false && UnitRules.CountsAsIdle(u)), "two of them wait");
        // The job board's own rest is unchanged: they still rest, keeping their order.
        Assert.True(units.Take(2).All(u => u.Order == UnitOrder.Gather), "order kept");
        // A player order wakes one.
        w.A.OrderUnits(Me, new UnitOrderCommand(new List<long> { ids[0] }, UnitOrder.Move, 3, 3));
        Assert.False(units[0].Resting, "ordered worker woke up");
        Assert.Equal(2, Idle(), "no longer idle");
    }
}
