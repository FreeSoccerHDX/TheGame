using System;
using System.Collections.Generic;
using System.Linq;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.CoreTests;

/// <summary>0.13 construction flow: nearby idle workers start on a new site at once; no items into workplaces; costs.</summary>
public static class ConstructionTests
{
    const int Me = NetConst.HostNetId;
    const int Team = VillageRules.DefaultTeam;

    public static void Register(Action<string, Action> add)
    {
        add("construction: a new site calls idle workers within 40 m at once (not far ones, not with Bauen=Aus, not pinned)", SiteCallsWorkers);
        add("construction: items cannot be put into workplaces by hand (chests still take them)", NoItemsIntoWorkplaces);
        add("construction: early buildings cost only wood/stone, later ones need planks that are obtainable", Costs);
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

    static (GameAuthority A, WorldChanges C, Sink S, Inventory Inv) Setup(int build)
    {
        var changes = new WorldChanges(9) { Now = 100 };
        var sink = new Sink();
        var inv = new Inventory(24);
        var a = new GameAuthority(changes, new PileStore(), new NoNodes()) { Sink = sink, GroundAt = (x, z) => 2f, Events = new EventBus() };
        a.ConstructionSites = _ => true;
        a.AddPlayer(Me, inv, 1, -3);
        a.SetJobPriorities(Team, new Dictionary<string, int> { ["wood"] = 0, ["stone"] = 0, ["food"] = 0, ["build"] = build, ["transport"] = 0 });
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

    static void SiteCallsWorkers()
    {
        var (a, c, _, _) = Setup(build: 2);
        long near = a.SpawnWorker(Team, 1, 21); // ~20 m from the site's footprint
        long far = a.SpawnWorker(Team, 1, 102);
        long pinned = a.SpawnWorker(Team, -15, 0);
        // The pinned one gets a player's move order and stands idle at its goal (the board's grace).
        a.Handle(Me, new UnitOrderCommand(new List<long> { pinned }, UnitOrder.Move, -15.5, 0));
        Run(a, c, 1.0);
        Assert.Equal(UnitOrder.Idle, a.Units.Get(pinned).Order, "pinned worker idle after its move");
        a.Handle(Me, new PlaceBuildingCommand(VillageRules.Storehouse, 0, 0, 0));
        var site = a.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.Storehouse);
        Assert.True(site != null && site.Construction != null, "storehouse placed as a site");
        Run(a, c, 1.0);
        var u = a.Units.Get(near);
        Assert.True(u.Order == UnitOrder.Build && u.Target == site.Id && u.Auto, $"near idle worker builds within 1 s (order {u.Order})");
        Assert.Equal(UnitOrder.Idle, a.Units.Get(far).Order, "worker 100 m away stays idle");
        Assert.Equal(UnitOrder.Idle, a.Units.Get(pinned).Order, "worker idle after a player's order stays idle");
        Assert.True(a.SiteCallCount == 1, $"one worker called ({a.SiteCallCount})");

        var (a2, c2, _, _) = Setup(build: 0);
        long w2 = a2.SpawnWorker(Team, 1, 21);
        a2.Handle(Me, new PlaceBuildingCommand(VillageRules.Storehouse, 0, 0, 0));
        Run(a2, c2, 1.0);
        Assert.Equal(UnitOrder.Idle, a2.Units.Get(w2).Order, "Bauen=Aus: the worker stays idle");
        Assert.Equal(0, a2.SiteCallCount, "Bauen=Aus: nobody called");
    }

    static void NoItemsIntoWorkplaces()
    {
        var (a, _, sink, inv) = Setup(build: 0);
        a.ConstructionSites = null; // finished at once
        inv.Add("item.wood", 10);
        a.Handle(Me, new PlaceBuildingCommand("building.fisher", 0, 0, 0));
        var fisher = a.Buildings.All.FirstOrDefault(b => b.Def == "building.fisher");
        if (fisher == null)
        {
            // The fisher needs water: use the field (also a workplace with storage).
            a.Handle(Me, new PlaceBuildingCommand("building.field", -1, -1, 0));
            fisher = a.Buildings.All.FirstOrDefault(b => b.Def == "building.field");
        }
        Assert.True(fisher != null, "workplace placed");
        Assert.True(BuildingUseRules.IsWorkplace(BuildingDatabase.Get(fisher.Def)), "it is a workplace");
        int slot = inv.ToData().First(s => s != null && s.Item == "item.wood").Slot;
        sink.Events.Clear();
        a.Handle(Me, new StorageTransferCommand(fisher.Id, true, slot, -1, 0));
        Assert.Equal(10, inv.Count("item.wood"), "wood stays in the inventory");
        Assert.True((a.Buildings.Get(fisher.Id).Storage ?? new List<SlotData>()).All(s => s == null || s.Count == 0), "workplace storage stays empty");
        Assert.True(sink.Events.OfType<NoticeEvent>().Any(n => n.Text == BuildingUseRules.TextNoPutIn), "refusal notice");

        a.Handle(Me, new PlaceBuildingCommand("building.chest", 3, -6, 0));
        var chest = a.Buildings.All.FirstOrDefault(b => b.Def == "building.chest");
        Assert.True(chest != null, "chest placed");
        a.UpdatePosition(Me, 3.5, -4.5, false);
        a.Handle(Me, new StorageTransferCommand(chest.Id, true, slot, -1, 0));
        Assert.Equal(0, inv.Count("item.wood"), "the chest takes the wood");

        Assert.Equal(BuildingUse.None, BuildingUseRules.UseOf(BuildingDatabase.Get("building.house")), "a house has nothing to use");
        Assert.Equal(BuildingUse.Produce, BuildingUseRules.UseOf(BuildingDatabase.Get("building.mill")), "the mill shows its produce");
        Assert.True(BuildingUseRules.AcceptsPlayerItems(BuildingDatabase.Get("building.burner_generator")), "the generator takes fuel");
    }

    static void Costs()
    {
        var planks = "item.planks";
        int firstAge = 0;
        foreach (var def in BuildingDatabase.All)
        {
            int age = Math.Max(0, TechDatabase.AgeIndex(def.Age));
            if (age == firstAge && def.Category == VillageRules.Category)
                Assert.False(def.Cost.Any(c => c.Item == planks), $"{def.Id} (first age) needs no planks");
        }
        // Later village buildings need planks; planks are hand-craftable (recipe.planks) from the start.
        foreach (var id in new[] { "building.school", "building.mill" })
            Assert.True(BuildingDatabase.Get(id).Cost.Any(c => c.Item == planks), $"{id} needs planks");
        var recipe = RecipeDatabase.Get("recipe.planks");
        Assert.True(recipe != null && recipe.Handcraft && recipe.Outputs.Any(o => o.Item == planks), "planks can be made by hand");
    }
}
