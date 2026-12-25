using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>0.46 drones (carry, build, net, power, loss of the port, saving, clans, many of them) and worker level 5.</summary>
public static class Drones46Tests
{
    const int Me = NetConst.HostNetId, Team = VillageRules.DefaultTeam;
    const string Wood = "item.wood", Planks = "item.planks", Mill = "building.test_mill46", Port = DroneRules.Port;

    public static void Register(Action<string, Action> add)
    {
        add("drones46: data – port with required power, research of three steps and level 5, texts", Data);
        add("drones46: flight – starts and ends on the ground, the same place at the same second", Flight);
        add("drones46: they bring material and clear products and piles without any worker, nothing lost", Carry);
        add("drones46: only within the range of the port, more range and drones per level", Range);
        add("drones46: with carriers on the same board nothing is ordered twice", SharedBoard);
        add("drones46: no power: they land with their load and go on later", Outage);
        add("drones46: the port is gone: the loads lie there as a pile", PortGone);
        add("drones46: store full: the load waits on the pad until there is room", StoreFull);
        add("drones46: saved and loaded in the air, the flight goes on", SaveLoad);
        add("drones46: sites, repairs and upgrades (with material) only after the Baudrohnen", Build);
        add("drones46: the net hands goods on from port to port, also upgrade material", Net);
        add("drones46: another clan's goods and sites are left alone, a conquered port works for its new clan", Clans);
        add("drones46: a guest gets every flight and counts the same place", Guest);
        add("drones46: a far port counts once a second and brings the same", FarPort);
        add("drones46: 200 drones cost little", Many);
        add("drones50: the same course to the last message as before the drones got a class of their own", Course);
        add("drones46: worker level 5 – the nearest free worker gets the job, jobs reach farther", Network);
    }

    sealed class Sink : IEventSink
    {
        public Action<GameEvent> On;
        public void Send(int netId, GameEvent e) { }
        public void Broadcast(GameEvent e) => On?.Invoke(e);
    }

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts) { facts = default; return false; }
        public IEnumerable<(ResourceId Id, NodeFacts Facts)> Near(double x, double z, double radius) => Array.Empty<(ResourceId, NodeFacts)>();
    }

    static GameAuthority Make(BuildingStore buildings = null)
    {
        var a = new GameAuthority(new WorldChanges(9) { Now = 100 }, new PileStore(), new NoNodes())
        {
            Sink = new Sink(), GroundAt = (x, z) => 2f, Events = new EventBus(), EnemyMode = EnemyMode.Normal, EnemySpawning = false, WorkerStart = 2, Buildings = buildings ?? new BuildingStore(),
        };
        a.AddPlayer(Me, new Inventory(24), 0, 0);
        return a;
    }

    /// <summary>Town centre at (0, 0), no workers; the test mill wants 30 wood. The port needs no power unless Power(true).</summary>
    static GameAuthority Setup(params string[] techs)
    {
        LoadBench.LoadData(Program.DataFolder);
        string json = File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json"));
        const string fake = "{ \"id\": \"building.test_mill46\", \"name\": \"Testmühle\", \"category\": \"Test\", \"sizeX\": 2, \"sizeZ\": 2, \"height\": 2, "
            + "\"cost\": [ { \"item\": \"item.wood\", \"amount\": 1 } ], \"storageSlots\": 4, \"workerSlots\": 1, \"inputs\": [ { \"item\": \"item.wood\", \"amount\": 30 } ] },";
        int at = json.LastIndexOf("\"buildings\": [", StringComparison.Ordinal) + "\"buildings\": [".Length;
        BuildingDatabase.LoadFromJson(json.Insert(at, fake));
        Power(true);
        var a = Make();
        Add(a, VillageRules.TownCenter, 0, 0);
        a.Village.Add(Team, VillageRules.Food, 500);
        a.SetJobPriorities(Team, new Dictionary<string, int> { ["wood"] = 0, ["stone"] = 0, ["food"] = 0, ["build"] = JobRules.Normal, ["craft"] = 0, ["transport"] = JobRules.VeryHigh });
        foreach (string t in techs.Length > 0 ? techs : new[] { "tech.drone_port" }) Learn(a, t);
        a.Tick(0.05);
        foreach (var u in a.Units.All.ToList()) a.RemoveUnit(u.Id);
        return a;
    }

    static void Power(bool on) => PowerNeedRules.SetForTest(Port, on ? 0 : 40); // without a network: needed = not there

    static void Learn(GameAuthority a, string tech)
    {
        var t = a.Tech.Team(Team);
        if (!t.Researched.Contains(tech)) t.Researched.Add(tech);
        a.Tech.Raise(Team);
    }

    static Building Add(GameAuthority a, string def, int x, int z, int team = Team, int tier = 0)
    {
        var b = new Building { Def = def, X = x, Z = z, Owner = "p1", Team = team, Tier = tier };
        var d = BuildingDatabase.Get(def);
        if (d.StorageSlots > 0) b.Storage = Enumerable.Range(0, d.StorageSlots).Select(i => new SlotData { Slot = i, Item = "", Count = 0 }).ToList();
        return a.Buildings.Add(b);
    }

    static double Run(GameAuthority a, double seconds, Func<bool> until = null, Action every = null, double step = 0.05)
    {
        double t = 0;
        for (; t < seconds && until?.Invoke() != true; t += step)
        {
            a.Changes.Now += step;
            a.Tick(step);
            every?.Invoke();
        }
        return t;
    }

    /// <summary>All of an item: village stock, buildings, piles, hands of workers and drones, parcels.</summary>
    static int All(GameAuthority a, string item) =>
        a.Village.Teams.Sum(t => a.Village.Count(t.Team, item)) + a.Buildings.All.Sum(b => GameAuthority.StoredCount(b, item)) + a.Piles.All.Sum(p => p.Items.Where(i => i.Item == item).Sum(i => i.Count))
        + a.Units.All.Where(u => u.Carry == item).Sum(u => u.CarryCount) + a.Buildings.All.Sum(b => InPort(b, item));

    static int InPort(Building b, string item) =>
        (b.Drones ?? new()).Where(d => d.Item == item).Sum(d => d.Count) + (b.Parcels ?? new()).Where(p => p.Item == item).Sum(p => p.Count);

    static bool AllHome(Building port) => port.Drones != null && port.Drones.All(d => d.Phase == DronePhase.Docked);

    static void Data()
    {
        LoadBench.LoadData(Program.DataFolder);
        var def = BuildingDatabase.Get(Port);
        Assert.True(def is { Age: "age.electric", RequiresPower: true, PowerUse: > 0 } && def.Requires.Contains("tech.drone_port"), "the port");
        foreach (var (id, age, key) in new[] { ("tech.drone_port", "age.electric", DroneRules.KeyCarry), ("tech.drone_build", "age.electric", DroneRules.KeyBuild), ("tech.drone_net", "age.gnometech", DroneRules.KeyNet) })
        {
            var t = TechDatabase.Get(id);
            Assert.True(t != null && t.Age == age && t.Effects.Any(e => e.Modifier == key), id);
            Assert.True(TechRules.EffectLines(t).Any(l => l.StartsWith("Drohnen")), $"{id}: {string.Join(" | ", TechRules.EffectLines(t))}");
        }
        var five = TechRules.WorkerTech(5);
        Assert.True(five is { Id: "tech.workers_network", Age: "age.electric" }, "level 5");
        Assert.Equal("Stufe 5 – Vernetzt", IntelligenceRules.LevelText(5), "name");
        Assert.Equal("Stufe 4 – Programmierbar", IntelligenceRules.LevelText(4), "name of level 4");
        Assert.True(IntelligenceRules.Description(5).Contains("kürzesten Weg") && IntelligenceRules.Description(4).Contains("Wenn-dann"), "descriptions");
        var b = new Building { Def = Port, Tier = 1 };
        Assert.Equal("Drohnen 6 → 8 · Reichweite 80 m → 100 m", UpgradeRules.EffectText(b, def), "upgrade");
        Assert.True(UpgradeRules.CanUpgrade(def) && BuildingUseRules.OpensWindow(def), "window and upgrade");
    }

    static void Flight()
    {
        var d = new Drone { Phase = DronePhase.Fetch, X0 = 10, Z0 = 0, H0 = 0.6f, X1 = 100, Z1 = 0, H1 = 5, Time = DroneRules.FlightSeconds(90, true) };
        Assert.True(Math.Abs(d.Time - 13) < 1e-4, $"90 m take {d.Time} s with loading");
        double last = -1;
        for (double t = 0; t <= d.Time; t += 0.1)
        {
            var (x, _) = DroneRules.At(d, t);
            Assert.True(x >= last && x is >= 10 and <= 100, "straight on");
            Assert.True(last < 0 || x - last < DroneRules.Speed * 0.1 * 1.35, $"never faster ({x - last} m in 0.1 s)");
            last = x;
        }
        var (w0, u0) = DroneRules.Place(d, 0);
        var (w1, u1) = DroneRules.Place(d, 12);
        Assert.True(w0 == 0 && u0 == 0 && w1 == 1 && u1 < 1e-6, "starts and lands");
        Assert.True(Math.Abs(DroneRules.HeightAt(d, 0.5, DroneRules.Place(d, 6).Up) - DroneRules.Cruise) < 1e-3, "cruising height");
    }

    static void Carry()
    {
        var a = Setup();
        a.Village.Add(Team, Wood, 100);
        var port = Add(a, Port, 14, 0);
        var mill = Add(a, Mill, 30, 20);
        GameAuthority Auth() => a;
        a.InsertInto(mill, Planks, 20);
        a.Piles.Drop(25, -20, new[] { new ItemStack(Wood, 7) });
        int wood = All(a, Wood), planks = All(a, Planks);
        double t = Run(a, 120, () => GameAuthority.StoredCount(mill, Wood) == 30 && GameAuthority.StoredCount(mill, Planks) <= 10 && a.Piles.All.Count() == 0 && AllHome(port), () =>
        {
            Assert.Equal(wood, All(Auth(), Wood), "wood at every moment");
            Assert.Equal(planks, All(Auth(), Planks), "planks at every moment");
        });
        Assert.True(t < 60, $"done after {t:0} s: {GameAuthority.StoredCount(mill, Wood)} wood, {GameAuthority.StoredCount(mill, Planks)} planks left, {a.Piles.All.Count()} piles, {DroneRules.CountText(port)}");
        Assert.True(a.Village.Count(Team, Planks) >= 10, "products in the stock (a small rest waits, as for carriers: TransportRules.OutputReady)");
        Assert.True(a.Units.All.Count == 0, "no inhabitants");
        Assert.Equal("4 im Hafen", DroneRules.CountText(port), "window");
        Assert.True(a.Village.Count(Team, VillageRules.Food) >= 500, "they eat nothing");
        // Priority 0 for carrying: they stay.
        a.SetJobPriorities(Team, new Dictionary<string, int> { ["transport"] = 0, ["build"] = 3 });
        a.InsertInto(mill, Planks, 20);
        Run(a, 10, () => !AllHome(port));
        Assert.True(AllHome(port), "carrying switched off");
    }

    static void Range()
    {
        var a = Setup();
        a.Village.Add(Team, Wood, 100);
        var port = Add(a, Port, 14, 0);
        var far = Add(a, Mill, 14 + 78, 0);
        Run(a, 20);
        Assert.True(GameAuthority.StoredCount(far, Wood) == 0 && AllHome(port) && port.Drones.Count == 4, "too far for level 1");
        port.Tier = 1;
        Run(a, 60, () => GameAuthority.StoredCount(far, Wood) == 30);
        Assert.True(GameAuthority.StoredCount(far, Wood) == 30 && port.Drones.Count == 6, "level 2 gets there with six drones");
        a = Setup("tech.drill_rods");
        a.Village.Add(Team, Wood, 100);
        port = Add(a, Port, 14, 0);
        Add(a, Mill, 30, 0);
        Run(a, 10);
        Assert.True(AllHome(port), "not without the research");
    }

    static void SharedBoard()
    {
        var a = Setup();
        a.Village.Add(Team, Wood, 400);
        var port = Add(a, Port, 14, 0);
        var mills = Enumerable.Range(0, 4).Select(i => Add(a, Mill, 24 + i * 6, 14)).ToList();
        for (int i = 0; i < 8; i++) a.SpawnWorker(Team, 6, 6 + i);
        a.Handle(Me, new TransportCommand(TransportCommand.Count, Value: 8));
        int returned = 0, drone = 0, unit = 0;
        a.Drones.Carried += (_, at, item, n, taken) =>
        {
            if (taken) return;
            if (at == 0 && item == Wood) returned += n;
            else drone += n;
        };
        a.GoodsCarried += (_, _, _, n, taken) => { if (!taken) unit += n; };
        for (int round = 0; round < 6; round++)
        {
            foreach (var m in mills) a.ExtractFrom(m, i => i == Wood, 30);
            Run(a, 60, () => mills.All(m => GameAuthority.StoredCount(m, Wood) == 30), () =>
            {
                foreach (var m in mills)
                {
                    int way = a.Units.All.Where(u => u.Order == UnitOrder.Carry && u.Target == m.Id).Sum(u => Math.Max(u.CarryCount, 10)) + port.Drones.Where(d => d.Item == Wood && d.Receiver == m.Id).Sum(d => Math.Max(d.Plan, d.Count));
                    int have = GameAuthority.StoredCount(m, Wood);
                    Assert.True(have + way <= 30, $"{have} there and {way} on the way for 30");
                }
            });
        }
        Assert.Equal(0, returned, "nothing came back");
        Assert.True(drone > 50 && unit > 50, $"both carry ({drone} by drones, {unit} by carriers)");
    }

    static void Outage()
    {
        var a = Setup();
        a.Village.Add(Team, Wood, 100);
        var port = Add(a, Port, 14, 0);
        var mill = Add(a, Mill, 50, 10);
        Run(a, 60, () => port.Drones?.Any(d => d.Loaded) == true);
        int loaded = port.Drones.Sum(d => d.Count);
        Assert.True(loaded > 0, "on the way");
        Power(false);
        Run(a, 40, () => AllHome(port), () => Assert.Equal(100, All(a, Wood), "nothing lost"));
        Assert.True(AllHome(port) && InPort(port, Wood) >= loaded, $"landed with the load: {DroneRules.WaitingText(port)}");
        int waits = InPort(port, Wood);
        Run(a, 20);
        Assert.True(AllHome(port) && InPort(port, Wood) == waits && GameAuthority.StoredCount(mill, Wood) + waits <= 30, "they stay down");
        Assert.True(DroneRules.WaitingText(port).Contains("Holz"), DroneRules.WaitingText(port));
        Power(true);
        Run(a, 60, () => GameAuthority.StoredCount(mill, Wood) == 30 && AllHome(port));
        Assert.True(GameAuthority.StoredCount(mill, Wood) == 30 && InPort(port, Wood) == 0 && All(a, Wood) == 100, $"power is back: they go on ({GameAuthority.StoredCount(mill, Wood)} there, {InPort(port, Wood)} in the port, {All(a, Wood)} in all, {DroneRules.CountText(port)} | {string.Join("; ", port.Drones.Select(d => $"{d.Phase} {d.Item} {d.Count} to {d.Target}"))})");
    }

    static void PortGone()
    {
        var a = Setup();
        a.Village.Add(Team, Wood, 100);
        var port = Add(a, Port, 14, 0);
        var mill = Add(a, Mill, 50, 10);
        Run(a, 60, () => port.Drones?.Count(d => d.Loaded) >= 2);
        a.Buildings.Remove(port.Id);
        Assert.Equal(100, All(a, Wood), "the loads lie there at once");
        Assert.True(a.Piles.All.Count() > 0 && a.Piles.All.All(p => Math.Abs(p.X - 17.5) < 8 && Math.Abs(p.Z - 3) < 8), "beside the port");
        Run(a, 20);
        Assert.True(GameAuthority.StoredCount(mill, Wood) == 0 && a.Drones.Counts().Ports == 0 && All(a, Wood) == 100, "no more drones");
    }

    static void StoreFull()
    {
        var a = Setup();
        int room = a.StorageFree(Team, Planks);
        a.Village.Add(Team, Planks, room - 5);
        var port = Add(a, Port, 14, 0);
        var mill = Add(a, Mill, 40, 10);
        a.InsertInto(mill, Planks, 20);
        int all = All(a, Planks);
        Run(a, 40, null, () => Assert.Equal(all, All(a, Planks), "nothing lost"));
        Assert.True(a.StorageFree(Team, Planks) == 0 && AllHome(port) && InPort(port, Planks) > 0, $"the rest waits on the pad: {DroneRules.WaitingText(port)}");
        a.Village.Take(Team, Planks, 100);
        Run(a, 60, () => InPort(port, Planks) == 0 && AllHome(port));
        Assert.True(InPort(port, Planks) == 0 && All(a, Planks) == all - 100, "room again");
    }

    static void SaveLoad()
    {
        var a = Setup();
        a.Village.Add(Team, Wood, 100);
        var port = Add(a, Port, 14, 0);
        var mill = Add(a, Mill, 50, 10);
        Run(a, 60, () => port.Drones?.Any(d => d.Loaded) == true);
        var opt = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        var copy = JsonSerializer.Deserialize<Building>(JsonSerializer.Serialize(port, opt), opt);
        for (int i = 0; i < port.Drones.Count; i++)
        {
            var (o, n) = (port.Drones[i], copy.Drones[i]);
            Assert.True(o.Phase == n.Phase && o.T == n.T && o.Time == n.Time && o.X1 == n.X1 && o.Item == n.Item && o.Count == n.Count && o.Target == n.Target && o.Plan == n.Plan, $"drone {i}");
        }
        var store = new BuildingStore();
        foreach (var b in a.Buildings.All) store.Upsert(b.Id == port.Id ? copy : b.Clone());
        var c = Make(store);
        c.Village.Add(Team, Wood, a.Village.Count(Team, Wood));
        c.SetJobPriorities(Team, new Dictionary<string, int> { ["transport"] = 5 });
        Learn(c, "tech.drone_port");
        c.Tick(0.05);
        foreach (var u in c.Units.All.ToList()) c.RemoveUnit(u.Id);
        Run(c, 90, () => GameAuthority.StoredCount(c.Buildings.Get(mill.Id), Wood) == 30 && AllHome(c.Buildings.Get(port.Id)));
        Assert.True(GameAuthority.StoredCount(c.Buildings.Get(mill.Id), Wood) == 30 && All(c, Wood) == 100, $"goes on after loading ({GameAuthority.StoredCount(c.Buildings.Get(mill.Id), Wood)} there, {All(c, Wood)} in all)");
    }

    static void Build()
    {
        var a = Setup();
        var port = Add(a, Port, 14, 0);
        var site = Add(a, Mill, 30, 10);
        site.Construction = 0;
        var hurt = Add(a, VillageRules.House, 30, -20);
        hurt.Damage = 40;
        foreach (var c in BuildingDatabase.Get(hurt.Def).Cost) a.Village.Add(Team, c.Item, 60);
        Run(a, 15);
        Assert.True(AllHome(port) && site.Construction == 0 && hurt.Damage == 40, "not before the research");
        Learn(a, "tech.drone_build");
        bool builders = false;
        Run(a, 120, () => site.Construction == null && hurt.Damage == 0 && AllHome(port), () => builders |= DroneRules.CountText(port).Contains("bau"));
        Assert.True(site.Construction == null, $"built ({site.Construction} s)");
        Assert.True(hurt.Damage == 0, $"repaired ({hurt.Damage} left)");
        Assert.True(builders && AllHome(port), "and home again");
        // An upgrade: the drones bring the reserved material, then build.
        foreach (var c in UpgradeRules.Cost(BuildingDatabase.Get(Port), 2)) a.Village.Add(Team, c.Item, c.Amount);
        a.Handle(Me, new UpgradeBuildingCommand(port.Id));
        Assert.True(port.Upgrade != null, "started");
        Run(a, 200, () => port.Tier == 1);
        Assert.True(port.Tier == 1 && port.Upgrade == null, $"upgraded by its own drones ({port.Upgrade}, {UpgradeSupplyRules.MissingText(port)}; {string.Join("; ", port.Drones.Select(d => $"{d.Phase} {d.Item} {d.Count} up {d.Up}"))}; stock {a.Village.Count(Team, Planks)} planks)");
    }

    static void Net()
    {
        var a = Setup("tech.drone_port", "tech.drone_build");
        a.Village.Add(Team, Wood, 100);
        var one = Add(a, Port, 14, 0);
        var two = Add(a, Port, 514, 0);
        var mill = Add(a, Mill, 530, 10);
        a.InsertInto(mill, Planks, 20);
        Run(a, 30);
        Assert.True(GameAuthority.StoredCount(mill, Wood) == 0 && GameAuthority.StoredCount(mill, Planks) == 20 && AllHome(one) && AllHome(two), "no store near the second port: nothing without the net");
        Learn(a, "tech.drone_net");
        bool parcel = false;
        int all = All(a, Wood);
        Run(a, 400, () => GameAuthority.StoredCount(mill, Wood) == 30 && a.Village.Count(Team, Planks) == 20 && AllHome(one) && AllHome(two), () =>
        {
            parcel |= two.Parcels != null || one.Parcels != null;
            Assert.Equal(all, All(a, Wood), "wood at every moment");
        });
        Assert.True(GameAuthority.StoredCount(mill, Wood) == 30, $"the material came over both ports ({GameAuthority.StoredCount(mill, Wood)})");
        Assert.True(a.Village.Count(Team, Planks) == 20 && parcel, "and the products back");
        foreach (var c in UpgradeRules.Cost(BuildingDatabase.Get(Mill), 2)) a.Village.Add(Team, c.Item, c.Amount);
        a.Handle(Me, new UpgradeBuildingCommand(mill.Id));
        if (mill.Upgrade == null) a.StartUpgrade(Me, mill.Id);
        Run(a, 400, () => mill.Tier == 1);
        Assert.True(mill.Tier == 1, $"an upgrade far away ({mill.Upgrade}, {UpgradeSupplyRules.MissingText(mill)}; stock {a.Village.Count(Team, "item.stone")} stone; {string.Join("; ", one.Drones.Concat(two.Drones).Select(d => $"{d.Phase} {d.Item} {d.Count} up {d.Up}"))}; parcels {DroneRules.WaitingText(one)} / {DroneRules.WaitingText(two)})");
    }

    static void Clans()
    {
        var a = Setup("tech.drone_port", "tech.drone_build", "tech.drone_net");
        a.Village.Add(Team, Wood, 100);
        var port = Add(a, Port, 14, 0);
        var theirs = Add(a, Mill, 30, 10, team: 2);
        a.InsertInto(theirs, Planks, 20);
        var site = Add(a, Mill, 30, -10, team: 2);
        site.Construction = 0;
        Run(a, 20);
        Assert.True(AllHome(port) && GameAuthority.StoredCount(theirs, Wood) == 0 && GameAuthority.StoredCount(theirs, Planks) == 20 && site.Construction == 0, "not their business");
        // The port changes hands with loads in the air: they belong to the new clan, nothing vanishes.
        var mine = Add(a, Mill, 50, 10);
        Run(a, 60, () => port.Drones.Any(d => d.Loaded));
        port.Team = 2;
        int before = GameAuthority.StoredCount(mine, Wood);
        Run(a, 40, null, () => Assert.Equal(100, All(a, Wood), "nothing lost"));
        Assert.True(GameAuthority.StoredCount(mine, Wood) == before, "it no longer serves its old clan");
        // A clan without any player or worker: its drones work as well.
        const int alone = 77;
        a.Tech.Team(alone).Researched.Add("tech.drone_port");
        a.Tech.Raise(alone);
        a.SetJobPriorities(alone, new Dictionary<string, int> { ["transport"] = JobRules.Normal });
        Add(a, VillageRules.Storehouse, 300, 0, team: alone);
        Add(a, Port, 314, 0, team: alone);
        var far = Add(a, Mill, 330, 10, team: alone);
        a.VillageDeposit(alone, Wood, 100);
        Run(a, 60, () => GameAuthority.StoredCount(far, Wood) == 30);
        Assert.True(GameAuthority.StoredCount(far, Wood) == 30, $"another clan's own drones ({GameAuthority.StoredCount(far, Wood)} wood, stock {a.Village.Count(alone, Wood)})");
    }

    static void Guest()
    {
        var a = Setup("tech.drone_port", "tech.drone_build", "tech.drone_net");
        a.Village.Add(Team, Wood, 100);
        var port = Add(a, Port, 14, 0);
        var mill = Add(a, Mill, 50, 10);
        a.Tick(0.05);
        var opt = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        var copy = port.Clone();
        long bytes = 0;
        int sent = 0;
        ((Sink)a.Sink).On = e =>
        {
            if (e is not DronesEvent) return;
            string text = JsonSerializer.Serialize<GameEvent>(e, opt);
            bytes += text.Length;
            sent++;
            var got = (DronesEvent)JsonSerializer.Deserialize<GameEvent>(text, opt);
            DroneRules.Apply(copy, got.Drones, got.Parcels);
        };
        Run(a, 60, () => GameAuthority.StoredCount(mill, Wood) == 30 && AllHome(port), () =>
        {
            foreach (var d in copy.Drones)
                if (d.Flying) d.T += 0.05f; // a client's picture counts on
            for (int i = 0; i < port.Drones.Count; i++)
            {
                var (x, z) = DroneRules.At(port.Drones[i], port.Drones[i].T);
                var (cx, cz) = DroneRules.At(copy.Drones[i], copy.Drones[i].T);
                Assert.True(Math.Abs(x - cx) + Math.Abs(z - cz) < 5, $"drone {i}: server {x:0.0}/{z:0.0} {port.Drones[i].Phase}, guest {cx:0.0}/{cz:0.0} {copy.Drones[i].Phase}");
            }
        });
        Run(a, 1);
        Assert.True(GameAuthority.StoredCount(mill, Wood) == 30 && AllHome(copy), "the guest saw all of it");
        Assert.True(sent is > 3 and < 40 && bytes < 12000, $"{sent} messages, {bytes} bytes for three loads");
    }

    static void FarPort()
    {
        double[] t = new double[2];
        for (int k = 0; k < 2; k++)
        {
            var a = Setup();
            a.FarSimEnabled = k == 1;
            a.Village.Add(Team, Wood, 200);
            Add(a, VillageRules.Storehouse, 3000, 0);
            var port = Add(a, Port, 3014, 0);
            var mill = Add(a, Mill, 3050, 10);
            t[k] = Run(a, 120, () => GameAuthority.StoredCount(mill, Wood) == 30);
            Assert.True(GameAuthority.StoredCount(mill, Wood) == 30 && port.Drones.Count == 4, $"far={k}: brought");
        }
        Assert.True(Math.Abs(t[0] - t[1]) <= 2.5, $"as fast as near ones ({t[0]:0.0} s and {t[1]:0.0} s)");
    }

    static void Many()
    {
        var a = Setup("tech.drone_port", "tech.drone_build", "tech.drone_net");
        a.Village.Add(Team, Wood, 100_000);
        var mills = new List<Building>();
        for (int i = 0; i < 25; i++)
        {
            int x = i % 5 * 90 - 180, z = i / 5 * 90 + 40;
            Add(a, Port, x, z, tier: 2);
            Add(a, VillageRules.Storehouse, x + 12, z);
            for (int k = 0; k < 6; k++) mills.Add(Add(a, Mill, x + 6 * k, z + 30));
        }
        Run(a, 5);
        double ms = 0, worst = 0;
        int ticks = 0, most = 0;
        for (int round = 0; round < 20; round++)
        {
            foreach (var m in mills) a.ExtractFrom(m, i => i == Wood, 30);
            // 0.47 (r47a): CPU time of this process, not the wall clock: beside a full test run a tick can wait for a core.
            var cpu0 = System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime;
            for (int i = 0; i < 60; i++)
            {
                var w = System.Diagnostics.Stopwatch.StartNew();
                a.Tick(0.05);
                double one = w.Elapsed.TotalMilliseconds;
                if (round == 0) continue; // warm up
                worst = Math.Max(worst, one);
                ticks++;
            }
            if (round > 0) ms += (System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime - cpu0).TotalMilliseconds;
            most = Math.Max(most, a.Drones.Counts().Flying);
        }
        var (ports, drones, _) = a.Drones.Counts(Team);
        Console.WriteLine($"       drones46: {drones} drones in {ports} ports, up to {most} in the air: whole tick {ms / ticks:0.00} ms (worst {worst:0.0} ms)");
        Assert.True(drones == 200 && most > 150, $"{drones} drones, {most} in the air");
        Assert.True(ms / ticks < 1.5, $"{ms / ticks:0.00} ms CPU per tick");
    }

    /// <summary>
    /// 0.50: a fixed course over every kind of task (material, products, piles, sites, repair, upgrade, net, outage, full store, a port gone, with and
    /// without workers), written down by the code of 0.49: every message and the state once a second. A change of the rules changes the sums on purpose.
    /// </summary>
    static void Course()
    {
        string alone = CourseSum(workers: false), shared = CourseSum(workers: true);
        Console.WriteLine($"       drones50: course {alone} / {shared}");
        Assert.Equal(CourseAlone, alone, "drones alone");
        Assert.Equal(CourseShared, shared, "with workers on the same board");
    }

    const string CourseAlone = "B496F45926FDD885", CourseShared = "CC94602826AB70DC";

    static string CourseSum(bool workers)
    {
        var a = Setup("tech.drone_port", "tech.drone_build", "tech.drone_net");
        var text = new System.Text.StringBuilder();
        var opt = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        ((Sink)a.Sink).On = e =>
        {
            if (e is DronesEvent or PileUpsertEvent or PileRemovedEvent) text.Append(JsonSerializer.Serialize<GameEvent>(e, opt)).Append('\n');
        };
        int carried = 0, built = 0, relayed = 0;
        a.Drones.Carried += (port, at, item, n, taken) => text.Append(FormattableString.Invariant($"carry {port.Id} {at} {item} {n} {taken} {carried++}\n"));
        a.Drones.Built += (port, site, done) => text.Append(FormattableString.Invariant($"build {port.Id} {site.Id} {done} {built++}\n"));
        void Go(double seconds)
        {
            int tick = 0;
            Run(a, seconds, every: () =>
            {
                if (++tick % 20 != 0) return;
                foreach (var b in a.Buildings.All.OrderBy(x => x.Id)) text.Append(JsonSerializer.Serialize(b, opt)).Append('\n');
                foreach (var u in a.Units.All.OrderBy(x => x.Id)) text.Append(FormattableString.Invariant($"unit {u.Id} {u.X:0.000} {u.Z:0.000} {u.Order} {u.Carry} {u.CarryCount}\n"));
                foreach (string item in new[] { Wood, Planks, "item.stone" }) text.Append(FormattableString.Invariant($"{item} {a.Village.Count(Team, item)}\n"));
                if (a.Buildings.All.Any(b => b.Parcels != null)) relayed++;
            });
        }
        a.Village.Add(Team, Wood, 400);
        a.Village.Add(Team, "item.stone", 200);
        var one = Add(a, Port, 14, 0);
        var two = Add(a, Port, 514, 0, tier: 2);
        var three = Add(a, Port, 60, 60, tier: 1);
        Add(a, VillageRules.Storehouse, 40, 40);
        var near = Add(a, Mill, 30, 10);
        var far = Add(a, Mill, 530, 10);
        a.InsertInto(far, Planks, 20);
        a.InsertInto(near, Planks, 13);
        a.Piles.Upsert(new ItemPile { X = 20, Z = 20, Items = { new SlotData { Slot = 0, Item = Wood, Count = 17 }, new SlotData { Slot = 1, Item = "item.stone", Count = 5 } } });
        var site = Add(a, Mill, 44, 14);
        site.Construction = 0;
        var hurt = Add(a, VillageRules.House, 30, -20);
        hurt.Damage = 40;
        if (workers)
            for (int i = 0; i < 4; i++) a.SpawnWorker(Team, 3 + i, 6);
        Go(60);
        foreach (var c in UpgradeRules.Cost(BuildingDatabase.Get(Mill), 2)) a.Village.Add(Team, c.Item, c.Amount);
        a.StartUpgrade(Me, far.Id);
        Go(20);
        Power(false);
        Go(15);
        Power(true);
        a.ExtractFrom(near, i => i == Wood, 30);
        Go(100);
        near.Tier = 1;
        a.ExtractFrom(far, i => i == Wood, 30);
        Go(6);
        a.Buildings.Remove(three.Id);
        Go(20);
        a.Buildings.Remove(two.Id);
        Go(40);
        Assert.True(carried > 20 && built > 5 && relayed > 0 && site.Construction == null && hurt.Damage == 0, $"{carried} carried, {built} built, {relayed} s with parcels: the course has every task");
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text.ToString())))[..16];
    }

    static void Network()
    {
        (long Far, long Near, GameAuthority A) World(int level)
        {
            var a = Setup("tech.drill_rods");
            for (int l = 1; l <= level; l++) Learn(a, TechRules.WorkerTech(l).Id);
            Run(a, 2);
            Assert.Equal(level, a.IntelligenceOf(Team), "level");
            long far = a.SpawnWorker(Team, 5, 60), near = a.SpawnWorker(Team, 5, 12);
            return (far, near, a);
        }
        foreach (int level in new[] { 4, 5 })
        {
            var (far, near, a) = World(level);
            Run(a, 1);
            long first = 0;
            a.JobAssigned += (u, _) => { if (first == 0) first = u.Id; };
            var site = Add(a, Mill, 8, 10);
            site.Construction = 0;
            Run(a, 20, () => first != 0);
            if (level == 5) Assert.True(first == near && a.NetworkHandOvers > 0, $"level 5: the near worker first ({first}, near {near}, {a.NetworkHandOvers} handed over)");
            else Assert.Equal(0L, a.NetworkHandOvers, "below level 5 nobody asks around");
        }
        foreach (int level in new[] { 4, 5 })
        {
            var (far, near, a) = World(level);
            a.RemoveUnit(near);
            a.RemoveUnit(far);
            a.SpawnWorker(Team, 0, 200);
            var site = Add(a, Mill, 0, -20);
            site.Construction = 0;
            bool went = false;
            Run(a, 20, () => went = a.Units.All.Any(u => u.Order == UnitOrder.Build));
            Assert.Equal(level == 5, went, $"level {level}: a job 220 m away");
        }
    }
}
