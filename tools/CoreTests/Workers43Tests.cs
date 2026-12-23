using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>0.43 (agent E): carrier places by the real load, one no-way block list for every job kind, "Handwerk", store choice, carrier load text.</summary>
public static class Workers43Tests
{
    const int Me = NetConst.HostNetId;
    const int Team = VillageRules.DefaultTeam;
    const string Wood = "item.wood";
    const string Mill = "building.test_mill43";

    public static void Register(Action<string, Action> add)
    {
        add("workers43: carrier places of a job count the researched load (20 → one carrier for 20 wood, not two)", CarryPlaces);
        add("workers43: a pile without a way is not handed out again and again (block per worker and target)", UnreachablePile);
        add("workers43: several blocked targets per worker, each with its own end, at most MaxBlocks", SeveralBlocks);
        add("workers43: workshops are \"Handwerk\": its priority staffs them, \"Bauen\" no longer does", CraftCategory);
        add("workers43: a carrier fetches from the store nearest to the building, as the board scored it", StoreChoice);
        add("workers43: no way to the nearest store: the carrier fetches at the next one", StoreFallback);
        add("workers43: village window carrier text \"Träger 6/8, ausgelastet 75 %\"", PorterText);
    }

    sealed class Sink : IEventSink
    {
        public void Send(int netId, GameEvent e) { }
        public void Broadcast(GameEvent e) { }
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

    static GameAuthority Setup(Func<double, double, float> ground = null)
    {
        LoadBench.LoadData(Program.DataFolder);
        // The real buildings plus a fake production building (one worker, wants 20 wood).
        string json = File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json"));
        const string fake = "{ \"id\": \"building.test_mill43\", \"name\": \"Testmühle\", \"category\": \"Test\", \"sizeX\": 2, \"sizeZ\": 2, \"height\": 2, "
            + "\"cost\": [ { \"item\": \"item.wood\", \"amount\": 1 } ], \"storageSlots\": 4, \"workerSlots\": 1, \"inputs\": [ { \"item\": \"item.wood\", \"amount\": 20 } ] },";
        int at = json.LastIndexOf("\"buildings\": [", StringComparison.Ordinal) + "\"buildings\": [".Length;
        BuildingDatabase.LoadFromJson(json.Insert(at, fake));
        var a = new GameAuthority(new WorldChanges(9) { Now = 100 }, new PileStore(), new NoNodes())
        {
            Sink = new Sink(), GroundAt = ground ?? ((x, z) => 2f), Events = new EventBus(), EnemyMode = EnemyMode.Normal, EnemySpawning = false,
        };
        a.AddPlayer(Me, new Inventory(24), 0, 0);
        return a;
    }

    static Building Add(GameAuthority a, string def, int x, int z) => a.Buildings.Add(new Building { Def = def, X = x, Z = z, Team = Team });

    static void Run(GameAuthority a, double seconds, Func<bool> until = null)
    {
        for (double t = 0; t < seconds; t += GameAuthority.TickSeconds)
        {
            a.Changes.Now += GameAuthority.TickSeconds;
            a.Tick(GameAuthority.TickSeconds);
            if (until != null && until()) return;
        }
    }

    static Dictionary<string, int> Prios(int transport = 0, int build = 0, int craft = 0) =>
        new() { ["transport"] = transport, ["build"] = build, ["craft"] = craft };

    static void Research(GameAuthority a)
    {
        foreach (var t in TechDatabase.All.Where(t => t.Effects.Any(e => e.Modifier == TechRules.KeyCarry))) a.Tech.Team(Team).Researched.Add(t.Id);
        a.Tech.Raise(Team);
    }

    /// <summary>Carriers sent to the mill's 20 wood in the first scan that finds them.</summary>
    static int CarriersForMill(bool researched)
    {
        var a = Setup();
        if (researched) Research(a);
        Add(a, VillageRules.TownCenter, 0, 0);
        a.VillageDeposit(Team, Wood, 200);
        var mill = Add(a, Mill, 14, 0);
        a.SetJobPriorities(Team, Prios(transport: JobRules.VeryHigh));
        for (int i = 0; i < 4; i++) a.SpawnWorker(Team, 6, -3 + i * 2);
        var sent = new HashSet<long>();
        a.JobAssigned += (u, c) => { if (c == JobCategory.Transport && u.Target == mill.Id && u.Want == Wood) sent.Add(u.Id); };
        Run(a, 15, () => sent.Count > 0);
        Run(a, 1);
        return sent.Count;
    }

    static void CarryPlaces()
    {
        Assert.Equal(2, CarriersForMill(false), "base load 10: two carriers for 20 wood");
        var probe = Setup();
        Research(probe);
        Assert.True(probe.WorkerCarryCapacity(Team) >= 20, $"research raises the load to {probe.WorkerCarryCapacity(Team)}");
        Assert.Equal(1, CarriersForMill(true), "load 20 after research: one carrier is enough");
    }

    static void UnreachablePile()
    {
        // A closed ring of chests around the pile: the land routes see open land, the path search finds no way in.
        const double px = 26.5, pz = 0.5;
        var a = Setup();
        for (int i = -3; i <= 3; i++)
            foreach (var (x, z) in new[] { (26 + i, -3), (26 + i, 3), (23, i), (29, i) })
                if (a.Buildings.All.All(b => b.X != x || b.Z != z)) a.Buildings.Add(new Building { Def = "building.chest", X = x, Z = z });
        Add(a, VillageRules.TownCenter, -4, -2);
        var pile = a.Piles.Drop(px, pz, new[] { new ItemStack(Wood, 5) });
        a.SetJobPriorities(Team, Prios(transport: JobRules.VeryHigh));
        var u = a.Units.Get(a.SpawnWorker(Team, 4, 6));
        int given = 0, blocked = 0;
        a.JobAssigned += (w, c) => { if (w.Order == UnitOrder.Haul && w.Target == pile.Id) given++; };
        a.NoWayBlocked += (w, t) => { if (t == -pile.Id) blocked++; };
        Run(a, 25);
        Assert.True(given >= 1 && blocked >= 1, $"the board tried once and found no way (given {given}, blocked {blocked})");
        Assert.True(given <= 1, $"not handed out again while blocked (given {given} times in 25 s)");
        Assert.True(a.PileBlockLeft(u.Id, pile.Id) > 0, "the worker is blocked from the pile");
        Run(a, JobRules.UnreachableCooldown + 10);
        Assert.True(given <= 3, $"after the block it may try again, but not every half second (given {given})");
    }

    static void SeveralBlocks()
    {
        var a = Setup();
        var block = typeof(GameAuthority).GetMethod("BlockTarget", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.True(block != null, "BlockTarget exists");
        void Block(long unit, long target, double seconds) => block.Invoke(a, new object[] { unit, target, a.JobTime + seconds, false });
        Block(7, 100, 10);
        Block(7, 200, 30);
        Assert.True(a.KickCooldownLeft(7, 100) > 9 && a.KickCooldownLeft(7, 200) > 29, "two targets of one worker blocked at once");
        Assert.Equal(0.0, a.KickCooldownLeft(8, 100), "other workers are free");
        a.JobTime += 15;
        Assert.Equal(0.0, a.KickCooldownLeft(7, 100), "the first block ran out");
        Assert.True(a.KickCooldownLeft(7, 200) > 14, "the second still holds");
        for (int i = 0; i < GameAuthority.MaxBlocks + 3; i++) Block(7, 1000 + i, 60 + i);
        int held = Enumerable.Range(0, GameAuthority.MaxBlocks + 3).Count(i => a.KickCooldownLeft(7, 1000 + i) > 0) + (a.KickCooldownLeft(7, 200) > 0 ? 1 : 0);
        Assert.Equal(GameAuthority.MaxBlocks, held, "at most MaxBlocks per worker");
        Assert.True(a.KickCooldownLeft(7, 1000 + GameAuthority.MaxBlocks + 2) > 0, "the newest block is kept");
    }

    static void CraftCategory()
    {
        foreach (var id in new[] { ToolMakingRules.Toolmaker, "building.weapon_smith", "building.smelter", "building.charcoal_kiln", "building.sawmill", "building.steam_engine", "building.harbour" })
            Assert.Equal(JobCategory.Craft, JobRules.CategoryOf(BuildingDatabase.Get(id) ?? throw new AssertException(id + " missing")), id + " is Handwerk");
        Assert.Equal("Handwerk", JobRules.NameOf(JobCategory.Craft), "named Handwerk");
        Assert.Equal(JobRules.CategoryCount, JobRules.Keys.Length, "a key per category");
        Assert.True(JobRules.DefaultPriorities.ContainsKey("craft"), "new games have a Handwerk priority");
        foreach (bool craft in new[] { false, true })
        {
            var a = Setup();
            Add(a, VillageRules.TownCenter, 0, 0);
            var shop = Add(a, "building.weapon_smith", 12, 0); // the toolmaker only calls when a tool is needed
            a.SetJobPriorities(Team, Prios(build: JobRules.VeryHigh, craft: craft ? JobRules.Normal : 0));
            a.SpawnWorker(Team, 6, 4);
            Run(a, 15, () => a.Units.All.Any(u => u.Order == UnitOrder.Work && u.Target == shop.Id));
            bool works = a.Units.All.Any(u => u.Order == UnitOrder.Work && u.Target == shop.Id);
            Assert.Equal(craft, works, (craft ? "Handwerk on: the weapon smith gets a worker" : "only Bauen on: nobody goes to the weapon smith")
                + $" ({string.Join(", ", a.Units.All.Select(u => $"{u.Kind} {u.Order} {u.WaitReason}"))}; craft {a.JobPriority(Team, JobCategory.Craft)})");
        }
    }

    static void StoreChoice()
    {
        var a = Setup();
        // The town centre stands next to the worker, a storehouse next to the mill far away.
        Add(a, VillageRules.TownCenter, -40, 0);
        var house = Add(a, VillageRules.Storehouse, 30, 0);
        a.VillageDeposit(Team, Wood, 100);
        var mill = Add(a, Mill, 40, 0);
        a.SetJobPriorities(Team, Prios(transport: JobRules.VeryHigh));
        var u = a.Units.Get(a.SpawnWorker(Team, -33, 0));
        double nearestOnFetch = double.NaN;
        Run(a, 60, () =>
        {
            if (u.CarryCount > 0 && double.IsNaN(nearestOnFetch)) nearestOnFetch = house.GetFootprint().DistanceTo(u.X, u.Z);
            return !double.IsNaN(nearestOnFetch);
        });
        Assert.True(!double.IsNaN(nearestOnFetch), "the carrier took wood");
        Assert.True(nearestOnFetch < 6, $"from the storehouse by the mill, not the town centre next to him ({nearestOnFetch:0.0} m from the storehouse)");
    }

    static void StoreFallback()
    {
        // As StoreChoice, but the worker found no way to the storehouse a moment ago: he fetches at the town centre
        // instead of leaving the stock alone until the block runs out.
        var a = Setup();
        var tc = Add(a, VillageRules.TownCenter, -40, 0);
        var house = Add(a, VillageRules.Storehouse, 30, 0);
        a.VillageDeposit(Team, Wood, 100);
        Add(a, Mill, 40, 0);
        var u = a.Units.Get(a.SpawnWorker(Team, -33, 0));
        var block = typeof(GameAuthority).GetMethod("BlockTarget", BindingFlags.Instance | BindingFlags.NonPublic);
        block.Invoke(a, new object[] { u.Id, house.Id, a.JobTime + 120, false });
        a.SetJobPriorities(Team, Prios(transport: JobRules.VeryHigh));
        double tcOnFetch = double.NaN;
        Run(a, 20, () =>
        {
            if (u.CarryCount > 0 && double.IsNaN(tcOnFetch)) tcOnFetch = tc.GetFootprint().DistanceTo(u.X, u.Z);
            return !double.IsNaN(tcOnFetch);
        });
        Assert.True(!double.IsNaN(tcOnFetch), $"the carrier took wood although the storehouse is blocked for him ({u.Order} {u.WaitReason})");
        Assert.True(tcOnFetch < 6, $"from the town centre ({tcOnFetch:0.0} m from it)");
    }

    static void PorterText()
    {
        Assert.Equal("Träger 6/8, ausgelastet 67 % · automatisch nach Priorität", TransportRules.PortersText(6, 4, 8, true), "automatic");
        Assert.Equal("Träger 0/3 · fest eingestellt", TransportRules.PortersText(0, 0, 3, false), "fixed, none yet");
        Assert.Equal(75, TransportRules.Load(8, 6), "share in percent");
        Assert.Equal(100, TransportRules.Load(2, 5), "never above 100");
    }
}
