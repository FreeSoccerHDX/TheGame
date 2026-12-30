using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>0.49: famine recovery, night hours, honest idle reasons, Stopp, queued orders, formations, names.</summary>
public static class Workers49Tests
{
    const int Me = NetConst.HostNetId, Team = VillageRules.DefaultTeam;
    const string Wood = "item.wood";

    public static void Register(Action<string, Action> add)
    {
        add("workers49: famine: everybody starves beside a full gatherer hut: they eat there and the village recovers", FamineFullHut);
        add("workers49: famine: grain in the field, empty mill and store: starving workers carry it, bread is made, all recover", FamineGrainChain);
        add("workers49: famine: orders only (level 0): the starving eat at the building, the placed workers go on", FamineLevel0);
        add("workers49: famine: without any food a starving worker builds a food building, nothing else", FamineBuilds);
        add("workers49: idle workers say why: too far, no way, danger, only carriers wanted, really nothing", IdleWhy);
        add("workers49: Stopp: everybody drops his work and waits a minute, then the village helps itself again", Stop);
        add("workers49: queue: move, tree, site and workplace one after the other, gone targets are skipped", Queue);
        add("workers49: queue: an idle worker starts at once, a normal order forgets the queue, 8 orders at most, soldiers too", QueueRulesHold);
        add("workers49: queue: saved with the unit and goes on after loading", QueueSaved);
        add("workers49: formation: faces the way, soldiers in front, no crossing ways", FormationPlaces);
        add("workers49: gnome names: one of its own for 4096 ids, found again in a text", Names);
    }

    // ---------------------------------------------------------------- fixtures

    sealed class Sink : IEventSink
    {
        public readonly List<GameEvent> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add(e);
        public void Broadcast(GameEvent e) => Events.Add(e);
        public List<T> Of<T>() where T : GameEvent => Events.OfType<T>().ToList();
    }

    sealed class FakeNodes : INodeLookup
    {
        public readonly Dictionary<ResourceId, NodeFacts> Map = new();
        public bool TryGet(ResourceId id, out NodeFacts facts) => Map.TryGetValue(id, out facts);
        public IEnumerable<(ResourceId Id, NodeFacts Facts)> Near(double x, double z, double radius) =>
            Map.Where(kv => Math.Sqrt((kv.Value.X - x) * (kv.Value.X - x) + (kv.Value.Z - z) * (kv.Value.Z - z)) <= radius + kv.Value.ReachRadius)
               .Select(kv => (kv.Key, kv.Value)).ToList();
    }

    sealed class World
    {
        public GameAuthority A;
        public Sink Sink;
        public WorldChanges Changes;
        public FakeNodes Nodes;
        public Building Tc;
    }

    static World Setup(int level = IntelligenceRules.BoardLevel)
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        var w = new World { Sink = new Sink(), Changes = new WorldChanges(5) { Now = 100 }, Nodes = new FakeNodes() };
        w.A = new GameAuthority(w.Changes, new PileStore(), w.Nodes) { Sink = w.Sink, GroundAt = (x, z) => 2f, AllowDebugCommands = true, WorkerStart = level };
        w.Tc = Add(w, VillageRules.TownCenter, 0, 0);
        w.A.AddPlayer(Me, new Inventory(24), 2, 8);
        w.A.SetJobPriorities(Team, JobRules.Keys.ToDictionary(k => k, _ => JobRules.Normal));
        return w;
    }

    static Building Add(World w, string def, int x, int z, bool site = false) =>
        w.A.Buildings.Add(new Building { Def = def, X = x, Z = z, Team = Team, Construction = site ? 0f : null });

    static void Run(World w, double seconds, Func<bool> until = null, double dt = 0.1)
    {
        for (double t = 0; t < seconds - 1e-9; t += dt)
        {
            w.Changes.Now += dt;
            w.A.Tick(dt);
            if (until != null && until()) return;
        }
    }

    static List<Unit> Spawn(World w, int n, double x, double z) =>
        Enumerable.Range(0, n).Select(i => w.A.Units.Get(w.A.SpawnWorker(Team, x + i * 1.2, z))).ToList();

    static int Stock(World w, string key) => w.A.Village.Count(Team, key);
    static int Order(World w, UnitOrder order, IEnumerable<Unit> units, double x = 0, double z = 0, ResourceId? node = null, long target = 0) =>
        w.A.OrderUnits(Me, new UnitOrderCommand(units.Select(u => u.Id).ToList(), order, x, z, node, target));

    static string State(IEnumerable<Unit> units) => string.Join(" | ", units.Select(u => $"#{u.Id} {u.Order} {u.Hunger:0} {u.WaitReason}"));

    // ---------------------------------------------------------------- famine

    static void Starve(IEnumerable<Unit> units)
    {
        foreach (var u in units) u.Hunger = WorkerFoodRules.MaxHunger;
    }

    static void FamineFullHut()
    {
        var w = Setup();
        var hut = Add(w, "building.gatherer", 16, 0);
        w.A.InsertInto(hut, "item.apple", 20); // 140 Nahrung
        var units = Spawn(w, 5, 6, 14);
        Starve(units);
        int ate = 0;
        w.A.UnitAteAtBuilding += (_, b, _) => { if (b == hut) ate++; };
        Run(w, 240, () => units.All(u => !WorkerFoodRules.IsStarving(u)));
        Assert.True(units.All(u => !WorkerFoodRules.IsStarving(u)), "nobody starves any more: " + State(units));
        Assert.True(ate > 0, "they ate at the hut");
        Run(w, 20, () => units.Any(u => u.Order == UnitOrder.Work && u.Target == hut.Id));
        Assert.True(units.Any(u => u.Order == UnitOrder.Work && u.Target == hut.Id), "the hut is worked again: " + State(units));
    }

    static void FamineGrainChain()
    {
        var w = Setup();
        var mill = Add(w, FoodRules.Mill, 16, 0);
        var field = Add(w, FoodRules.Field, 16, 12);
        w.A.InsertInto(field, FoodRules.Grain, 10);
        w.A.VillageDeposit(Team, FoodRules.Grain, 60);
        var units = Spawn(w, 5, 6, 14);
        Starve(units);
        Assert.True(Stock(w, VillageRules.Food) == 0, "no food in the store");
        var worst = new List<string>();
        bool building = false;
        w.A.JobAssigned += (u, cat) =>
        {
            if (WorkerFoodRules.IsStarving(u) && cat is not (JobCategory.Food or JobCategory.Transport)) worst.Add($"{cat}");
            building |= cat == JobCategory.Food;
        };
        Run(w, 900, () => units.All(u => !WorkerFoodRules.IsHungry(u)));
        Assert.True(building, "a starving worker took the mill or the field");
        Assert.True(worst.Count == 0, "starving workers get only food work: " + string.Join(",", worst));
        Assert.True(units.All(u => !WorkerFoodRules.IsHungry(u)), "everybody is fed again: " + State(units) + $" mill {string.Join(",", mill.Storage?.Select(s => $"{s?.Item}{s?.Count}") ?? new string[0])}");
    }

    static void FamineLevel0()
    {
        var w = Setup(IntelligenceRules.OrdersLevel);
        var hut = Add(w, "building.gatherer", 16, 0);
        w.A.InsertInto(hut, "item.apple", 12);
        var units = Spawn(w, 3, 6, 14);
        Order(w, UnitOrder.Build, units.Take(1), 16, 0, null, hut.Id);
        Starve(units);
        Run(w, 120, () => units.All(u => !WorkerFoodRules.IsStarving(u)));
        Assert.True(units.All(u => !WorkerFoodRules.IsStarving(u)), "nobody starves: " + State(units));
        Assert.True(units[0].Order == UnitOrder.Work && units[0].Target == hut.Id, "the placed worker keeps his place");
        Assert.True(units.Skip(1).All(u => u.Order == UnitOrder.Idle), "the others wait for orders");
    }

    static void FamineBuilds()
    {
        var w = Setup();
        var units = Spawn(w, 3, 6, 14);
        Starve(units);
        var house = Add(w, VillageRules.Storehouse, -14, 0, site: true);
        Run(w, 30);
        Assert.True((house.Construction ?? 99) <= 0, "no work on a storehouse while starving");
        Assert.True(units.All(u => u.Order == UnitOrder.Idle && u.WaitReason == WaitReasons.Starving), "and they say why: " + State(units));
        var hut = Add(w, "building.gatherer", 16, 0, site: true);
        Run(w, 60, () => (hut.Construction ?? 99) > 1);
        Assert.True((hut.Construction ?? 99) > 1, "but they build the gatherer's hut: " + State(units));
        Assert.True(units.Where(u => u.Order == UnitOrder.Build).All(u => u.Target == hut.Id), "only that");
    }

    // ---------------------------------------------------------------- idle reasons

    static string WhyIdle(World w, Unit u, double seconds = 12)
    {
        Run(w, seconds, () => u.Order == UnitOrder.Idle && u.WaitReason != null && u.WaitReason != WaitReasons.Looking);
        return u.Order == UnitOrder.Idle ? u.WaitReason : $"{u.Order}";
    }

    static void IdleWhy()
    {
        var w = Setup();
        var u = Spawn(w, 1, 6, 14)[0];
        Assert.True(WhyIdle(w, u) == WaitReasons.NoWork, $"nothing to do at all: {u.WaitReason}");
        var site = Add(w, VillageRules.House, 200, 14, site: true);
        w.A.SetJobPriorities(Team, JobRules.Keys.ToDictionary(k => k, _ => JobRules.Normal)); // looks again at once
        Run(w, 15, () => u.WaitReason?.StartsWith("Baustelle zu weit weg", StringComparison.Ordinal) == true);
        Assert.True(u.WaitReason is "Baustelle zu weit weg (190 m)" or "Baustelle zu weit weg (200 m)", $"names the distance: {u.WaitReason}");
        Assert.True(WaitReasons.Hint(u.WaitReason)?.Contains("Rechtsklick") == true, "and what the player can do");
        w.A.Buildings.Remove(site.Id);
        Assert.True(WaitReasons.TooFar(false, 1234) == "Nächste Arbeit zu weit weg (1230 m)" && WaitReasons.Hint(WaitReasons.LongWay(true, 900)) != null, "texts of the others");
        foreach (string r in new[] { WaitReasons.NoWayToSite, WaitReasons.NoWayToWork, WaitReasons.DangerThere, WaitReasons.EnoughCarriers, WaitReasons.Stopped })
            Assert.True(!string.IsNullOrEmpty(WaitReasons.Hint(r)), $"'{r}' is explained");
    }

    // ---------------------------------------------------------------- Stopp and queue

    static void Stop()
    {
        var w = Setup();
        var hut = Add(w, "building.gatherer", 16, 0);
        var units = Spawn(w, 3, 6, 14);
        Order(w, UnitOrder.Build, units, 16, 0, null, hut.Id);
        Run(w, 1);
        int n = w.A.OrderUnits(Me, new UnitOrderCommand(units.Select(u => u.Id).ToList(), UnitOrder.Idle, 0, 0, Hold: true));
        Assert.True(n == 3 && units.All(u => u.Order == UnitOrder.Idle), "all stand still at once");
        Run(w, 30);
        Assert.True(units.All(u => u.Order == UnitOrder.Idle && u.WaitReason == WaitReasons.Stopped), "nobody calls them back to work: " + State(units));
        Run(w, 60, () => units.Any(u => u.Order == UnitOrder.Work));
        Assert.True(units.Any(u => u.Order == UnitOrder.Work && u.Auto), "after a minute the village helps itself: " + State(units));
        Order(w, UnitOrder.Move, units.Take(1), -20, 20);
        Assert.True(units[0].Order == UnitOrder.Move, "an order works at any time");
    }

    static int Later(World w, UnitOrder order, IEnumerable<Unit> units, double x = 0, double z = 0, ResourceId? node = null, long target = 0) =>
        w.A.OrderUnits(Me, new UnitOrderCommand(units.Select(u => u.Id).ToList(), order, x, z, node, target, Queue: true));

    static ResourceId Tree(World w, long gx, double x, double z)
    {
        var id = new ResourceId(ResourceKind.Tree, gx, 0);
        w.Nodes.Map[id] = new NodeFacts(new ResourceDef { Id = "tree.test", ToolClass = "axe", PerUnit = new List<DropDef> { new() { Item = Wood, Min = 1, Max = 1 } } }, x, z, 2f, 4, 0f, 0.4f);
        return id;
    }

    static void Queue()
    {
        var w = Setup();
        var one = Spawn(w, 1, 6, 14);
        var u = one[0];
        var tree = Tree(w, 1, -14, 14);
        Tree(w, 2, -17, 14); // stays: the queue goes on after the first tree
        var site = Add(w, VillageRules.House, -14, -12, site: true);
        var gone = Add(w, VillageRules.House, 30, -20, site: true);
        var hut = Add(w, "building.gatherer", 16, 0);
        var log = new List<UnitOrder>();
        w.A.QueuedOrderStarted += (_, q) => log.Add(q.Order);
        Order(w, UnitOrder.Move, one, 0, 20);
        Later(w, UnitOrder.Gather, one, -14, 14, tree);
        Later(w, UnitOrder.Build, one, 0, 0, null, gone.Id);
        Later(w, UnitOrder.Build, one, 0, 0, null, site.Id);
        Later(w, UnitOrder.Build, one, 0, 0, null, hut.Id);
        Assert.True(u.Order == UnitOrder.Move && u.Queue is { Length: 4 }, $"four wait behind the walk ({u.Queue?.Length})");
        w.A.Buildings.Remove(gone.Id);
        Run(w, 200, () => u.Order == UnitOrder.Build);
        Assert.True(w.Changes.IsDepleted(tree) && u.Target == site.Id, $"the tree is felled, then the site ({u.Order} #{u.Target})");
        Assert.True(u.CarryCount == 0 && Stock(w, Wood) > 0, "the wood came to the store first");
        w.A.AddBuildWork(site.Id, 10000);
        Run(w, 60, () => u.Order == UnitOrder.Work);
        Assert.True(u.Order == UnitOrder.Work && u.Target == hut.Id && !u.Auto && u.Queue == null, $"at last his workplace ({u.Order})");
        Assert.True(string.Join(",", log) == "Gather,Build,Work" || string.Join(",", log) == "Gather,Build,Build", "started: " + string.Join(",", log));
    }

    static void QueueRulesHold()
    {
        var w = Setup();
        var units = Spawn(w, 2, 6, 14);
        Assert.True(Later(w, UnitOrder.Move, units, 30, 14) == 2 && units.All(u => u.Order == UnitOrder.Move && u.Queue == null), "nothing to wait for: they go at once");
        for (int i = 0; i < 12; i++) Later(w, UnitOrder.Move, units, 30, 20 + i);
        Assert.True(units.All(u => u.Queue.Length == QueueRules.Max), "eight at most");
        Assert.True(w.Sink.Of<OrderNoteEvent>().Any(e => e.Text == QueueRules.TextFull), "and it says so");
        Order(w, UnitOrder.Move, units, 0, 20);
        Assert.True(units.All(u => u.Queue == null), "a normal order forgets them");
        Later(w, UnitOrder.Move, units, 5, 25);
        w.A.OrderUnits(Me, new UnitOrderCommand(units.Select(u => u.Id).ToList(), UnitOrder.Idle, 0, 0, Hold: true));
        Assert.True(units.All(u => u.Queue == null && u.Order == UnitOrder.Idle), "Stopp too");
        var hut = Add(w, "building.gatherer", 16, 0);
        Order(w, UnitOrder.Move, units, 0, 20);
        Later(w, UnitOrder.Build, units, 0, 0, null, hut.Id);
        Later(w, UnitOrder.Move, units, 0, 30);
        Assert.True(units.All(u => u.Queue.Length == 1) && w.Sink.Of<OrderNoteEvent>().Any(e => e.Text == QueueRules.TextStays), "nothing behind a workplace");
        w.A.Handle(Me, new DebugTroopsCommand("spawn", "troop.warrior", 12, 20, 2));
        var troops = w.A.Units.All.Where(MilitaryRules.IsSoldier).ToList();
        Assert.True(troops.Count == 2, "soldiers");
        Order(w, UnitOrder.Move, troops, 12, 30);
        Later(w, UnitOrder.Move, troops, 24, 30);
        Run(w, 40, () => troops.All(t => t.Order == UnitOrder.Idle && t.Queue == null));
        Assert.True(troops.All(t => Math.Abs(t.X - 24) < 3 && Math.Abs(t.Z - 30) < 3), "both corners walked: " + string.Join(" ", troops.Select(t => $"{t.X:0.0},{t.Z:0.0}")));
        var many = Enumerable.Range(1, UnitRules.MaxOrderUnits + 1).Select(i => (long)i).ToList();
        w.A.OrderUnits(Me, new UnitOrderCommand(many, UnitOrder.Move, 0, 0));
        Assert.True(w.Sink.Of<NoticeEvent>().Any(e => e.Text == QueueRules.TextTooMany), "too many units: a notice, not silence");
    }

    static void QueueSaved()
    {
        var w = Setup();
        var u = Spawn(w, 1, 6, 14)[0];
        Order(w, UnitOrder.Move, new[] { u }, 10, 14);
        Later(w, UnitOrder.Move, new[] { u }, 10, 24);
        var back = JsonSerializer.Deserialize<Unit>(JsonSerializer.Serialize(u));
        Assert.True(back.Queue is { Length: 1 } && back.Queue[0] == u.Queue[0], "the waiting order survives");
        var mirror = new Unit { Id = u.Id };
        mirror.CopyFrom(back);
        Assert.True(mirror.Queue?.Length == 1 && QueueRules.Text(mirror) == "danach 1 weiteres Ziel", "and reaches the mirror");
        Assert.True(!JsonSerializer.Serialize(new Unit()).Contains("ueue"), "nothing is written without a queue");
        var w2 = Setup();
        var u2 = w2.A.Units.Add(back);
        Run(w2, 30, () => u2.Order == UnitOrder.Idle && u2.Queue == null);
        Assert.True(Math.Abs(u2.Z - 24) < 1.5, $"walks on after loading ({u2.X:0.0}, {u2.Z:0.0})");
    }

    static void FormationPlaces()
    {
        var units = new List<Unit>();
        for (int i = 0; i < 9; i++) units.Add(new Unit { Id = i + 1, X = i * 1.5, Z = i % 3, Kind = i < 3 ? UnitRules.Worker : i < 6 ? "troop.archer" : "troop.warrior" });
        foreach (var (gx, gz) in new[] { (6.0, 40.0), (6.0, -40.0), (50.0, 1.0), (-40.0, 30.0) })
        {
            var p = Formation.Places(units, u => (u.X, u.Z), gx, gz);
            double fx = gx - units.Average(u => u.X), fz = gz - units.Average(u => u.Z), len = Math.Sqrt(fx * fx + fz * fz);
            double Ahead(int i) => ((p[i].X - gx) * fx + (p[i].Z - gz) * fz) / len;
            Assert.True(Enumerable.Range(6, 3).Min(Ahead) > Enumerable.Range(3, 3).Max(Ahead) + 0.9 && Enumerable.Range(3, 3).Min(Ahead) > Enumerable.Range(0, 3).Max(Ahead) + 0.9, "swordsmen, archers, workers");
            for (int k = 0; k < 9; k += 3)
                for (int a = k; a < k + 3; a++)
                    for (int b = a + 1; b < k + 3; b++)
                    {
                        // Same side at the start and at the end: the straight ways of a row do not cross.
                        double Side(double x, double z) => (x * -fz + z * fx) / len;
                        double before = Side(units[a].X - units[b].X, units[a].Z - units[b].Z), after = Side(p[a].X - p[b].X, p[a].Z - p[b].Z);
                        Assert.True(before * after >= 0, $"units {a} and {b} swap sides on the way to {gx},{gz}");
                    }
            Assert.True(Math.Abs(p.Average(q => q.X) - gx) < 0.01 && Math.Abs(p.Average(q => q.Z) - gz) < 0.01, "around the clicked spot");
            for (int a = 0; a < 9; a++)
                for (int b = a + 1; b < 9; b++)
                    Assert.True(Math.Sqrt(Math.Pow(p[a].X - p[b].X, 2) + Math.Pow(p[a].Z - p[b].Z, 2)) > 1.0, "a place for everybody");
        }
        Assert.True(Formation.Places(units.Take(1).ToList(), u => (u.X, u.Z), 3, 4)[0] == (3.0, 4.0), "one unit: exactly there");
    }

    static void Names()
    {
        var all = Enumerable.Range(1, GnomeNames.Count).Select(i => GnomeNames.Of(i)).ToHashSet();
        Assert.True(all.Count == GnomeNames.Count, $"{all.Count} different names");
        Assert.True(GnomeNames.Of(7) == GnomeNames.Of(7) && GnomeNames.Of(-3).Length > 4, "always the same");
        var units = Enumerable.Range(1, 5).Select(i => new Unit { Id = i }).ToList();
        string text = OrderReasons.Taken(new[] { units[3] });
        Assert.True(text == $"Platz belegt durch {GnomeNames.Of(4)} (von dir eingesetzt)" && OrderReasons.IsTaken(text) && GnomeNames.In(text, units) == units[3], text);
        string many = OrderReasons.Taken(units);
        Assert.True(OrderReasons.IsTaken(many) && many.EndsWith(" … (von dir eingesetzt)", StringComparison.Ordinal) && GnomeNames.In(many, units) == units[0], many);
        Assert.True(GnomeNames.In("Lager voll", units) == null && GnomeNames.In(null, units) == null, "no name, nobody");
        Assert.True(GnomeNames.Full(new Unit { Id = 4, Kind = "troop.archer" }).EndsWith(GnomeNames.Of(4), StringComparison.Ordinal) && GnomeNames.Full(new Unit { Id = 4, Kind = "troop.ram" }).EndsWith("#4", StringComparison.Ordinal), "soldiers have names, a ram a number");
    }
}
