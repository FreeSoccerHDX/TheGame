using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.CoreTests;

/// <summary>Event bus, world statistics and the authority's domain events (roadmap stage 5).</summary>
public static class EventBusTests
{
    public static void Register(Action<string, Action> add)
    {
        add("events: typed publish reaches only handlers of that type, in order", TypedPublish);
        add("events: a throwing handler is logged, the others still run", HandlerException);
        add("events: unsubscribe and subscribe during a dispatch are safe", ChangeDuringDispatch);
        add("events: authority publishes felled tree, gathered items, craft, build and tear-down", AuthorityPublishes);
        add("events: world statistics count bus events and survive save/load", StatsSaveLoad);
        add("entities: data, spawn placement, save/load and snapshot copy", EntityStoreRoundTrip);
    }

    static void TypedPublish()
    {
        var bus = new EventBus();
        var seen = new List<string>();
        using var a = bus.Subscribe<BuildingPlaced>(e => seen.Add("a" + e.BuildingId));
        using var b = bus.Subscribe<BuildingPlaced>(e => seen.Add("b" + e.BuildingId));
        using var c = bus.Subscribe<BuildingRemoved>(e => seen.Add("removed"));
        bus.Publish(new BuildingPlaced(1, 7, "building.chest"));
        Assert.Equal("a7,b7", string.Join(",", seen), "both placed handlers in order, not the removed one");
        Assert.Equal(2, bus.Count<BuildingPlaced>(), "two handlers");
        a.Dispose();
        a.Dispose(); // twice is harmless
        bus.Publish(new BuildingPlaced(1, 8, "building.chest"));
        Assert.Equal("a7,b7,b8", string.Join(",", seen), "a is gone");
        Assert.Equal(2L, bus.Published, "published count");
    }

    static void HandlerException()
    {
        var bus = new EventBus();
        var log = new List<string>();
        bus.Log = log.Add;
        int after = 0;
        bus.Subscribe<VitalsLow>(_ => throw new InvalidOperationException("boom"));
        bus.Subscribe<VitalsLow>(_ => after++);
        bus.Publish(new VitalsLow(1, "food", false));
        Assert.Equal(1, after, "second handler ran");
        Assert.True(log.Count == 1 && log[0].Contains("boom") && log[0].Contains("VitalsLow"), "logged: " + string.Join("; ", log));
    }

    static void ChangeDuringDispatch()
    {
        var bus = new EventBus();
        var seen = new List<string>();
        IDisposable second = null;
        bus.Subscribe<ItemsGained>(e =>
        {
            seen.Add("first");
            second?.Dispose(); // the second must not run any more, even in this dispatch
            bus.Subscribe<ItemsGained>(_ => seen.Add("late"));
        });
        second = bus.Subscribe<ItemsGained>(_ => seen.Add("second"));
        bus.Publish(new ItemsGained(1, "item.wood", 1, "gather"));
        Assert.Equal("first", string.Join(",", seen), "late subscriber not in the running dispatch, unsubscribed one skipped");
        seen.Clear();
        bus.Publish(new ItemsGained(1, "item.wood", 1, "gather"));
        Assert.Equal("first,late", string.Join(",", seen), "next publish sees the subscriber added before it (not the one added during it)");
    }

    sealed class Nodes : INodeLookup
    {
        public readonly Dictionary<ResourceId, NodeFacts> Map = new();
        public bool TryGet(ResourceId id, out NodeFacts facts) => Map.TryGetValue(id, out facts);
    }

    sealed class NullSink : IEventSink
    {
        public void Send(int netId, GameEvent e) { }
        public void Broadcast(GameEvent e) { }
    }

    static void AuthorityPublishes()
    {
        Program.LoadRealData();
        RecipeDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "recipes.json")));
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        var tree = new ResourceId(ResourceKind.Tree, 3, 5);
        var changes = new WorldChanges(4242) { Now = 1000 };
        var nodes = new Nodes();
        nodes.Map[tree] = new NodeFacts(ResourceDatabase.Get(ResourceDatabase.BroadleafTree), 10, 20, 4f, 3, 0f, 0.3f);
        var bus = new EventBus();
        var stats = new WorldStats().Attach(bus);
        var authority = new GameAuthority(changes, new PileStore(), nodes) { Sink = new NullSink(), Events = bus, Buildings = new BuildingStore() };
        var inv = new Inventory(24);
        inv.Add("item.stone_axe", 1);
        inv.Add("item.wood", 10);
        authority.AddPlayer(1, inv, 8.8, 20);

        var depleted = new List<NodeDepleted>();
        bus.Subscribe<NodeDepleted>(depleted.Add);
        for (int i = 0; i < 20 && !changes.IsDepleted(tree); i++)
        {
            changes.Now += 2;
            authority.Handle(1, new StrikeNodeCommand(tree));
        }
        Assert.True(changes.IsDepleted(tree), "tree felled");
        Assert.Equal(1, depleted.Count, "one NodeDepleted");
        Assert.True(depleted[0].Tree && depleted[0].Node.Equals(tree) && depleted[0].NetId == 1, "event content");
        Assert.Equal(1L, stats.TreesFelled, "stats: trees");
        Assert.True(stats.ItemsGathered > 0, "stats: gathered items");

        var recipe = RecipeDatabase.Get("recipe.planks");
        authority.Handle(1, new CraftCommand(recipe.Id, 1));
        for (int i = 0; i < 40; i++)
        {
            changes.Now += 0.5;
            authority.Tick(0.5);
        }
        Assert.Equal((long)recipe.Outputs.Sum(o => o.Count), stats.ItemsCrafted, "stats: crafted units");

        inv.Add("item.planks", 6);
        authority.GroundAt = (x, z) => 5f;
        authority.UpdatePosition(1, 30.5, 30.5, false);
        authority.Handle(1, new PlaceBuildingCommand("building.chest", 33, 31, 0));
        Assert.Equal(1L, stats.BuildingsBuilt, "stats: built");
        long id = authority.Buildings.All.Single().Id;
        authority.Handle(1, new RemoveBuildingCommand(id));
        Assert.Equal(1L, stats.BuildingsRemoved, "stats: removed");
        stats.Detach();
        Assert.Equal(0, bus.Count<BuildingPlaced>(), "stats detached");
    }

    static void StatsSaveLoad()
    {
        var bus = new EventBus();
        var stats = new WorldStats().Attach(bus);
        bus.Publish(new NodeDepleted(1, new ResourceId(ResourceKind.Rock, 1, 1), ResourceDatabase.Rock, false));
        bus.Publish(new NodeDepleted(1, new ResourceId(ResourceKind.Tree, 1, 1), ResourceDatabase.BroadleafTree, true));
        bus.Publish(new ItemsGained(1, "item.wood", 3, "gather"));
        bus.Publish(new ItemsGained(1, "item.wood", 9, "pickup"));
        bus.Publish(new VitalsLow(1, "water", true));
        string folder = Program.NewTempFolder("stats");
        stats.Save(folder);
        var back = WorldStats.Load(folder);
        Assert.Equal(1L, back.TreesFelled, "trees");
        Assert.Equal(1L, back.RocksDepleted, "rocks");
        Assert.Equal(3L, back.ItemsGathered, "only gathered items count");
        Assert.Equal(1L, back.VitalsWarnings, "vitals warnings");
        Assert.False(back.Attached, "a loaded copy is not attached");
        Assert.True(back.Summary().Contains("Bäume gefällt 1"), "German summary");
        Assert.Equal(0L, WorldStats.Load(Program.NewTempFolder("nostats")).TreesFelled, "missing file = zeros");
        File.WriteAllText(Path.Combine(folder, WorldStats.FileName), "{ broken");
        Assert.Equal(0L, WorldStats.Load(folder).TreesFelled, "broken file = zeros");
    }

    static void EntityStoreRoundTrip()
    {
        EntityDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "entities.json")));
        Assert.Equal(0, EntityDatabase.Warnings.Count, "entities.json warnings: " + string.Join("; ", EntityDatabase.Warnings));
        var sign = EntityDatabase.Get("entity.signpost");
        Assert.True(sign != null && sign.Name == "Wegweiser" && sign.AtSpawn && sign.Model == "signpost", "signpost type");

        var store = new EntityStore();
        Assert.Equal(1, store.PlaceSpawnEntities(100, 200), "one spawn entity");
        Assert.Equal(0, store.PlaceSpawnEntities(100, 200), "not twice");
        var e = store.All.Single();
        Assert.Equal("Startpunkt", e.DisplayLabel(), "label of the type");

        string folder = Program.NewTempFolder("entities");
        var empty = new EntityStore();
        empty.Load(folder);
        Assert.False(empty.FromFile, "no file yet");
        store.Save(folder);
        var back = new EntityStore();
        back.Load(folder);
        Assert.True(back.FromFile && back.All.Count == 1 && back.All.Single().Type == "entity.signpost" && back.All.Single().X == e.X, "round trip");
        Assert.Equal(2L, back.Add(new Entity { Type = "entity.signpost" }).Id, "next id continues");

        var copy = EntityStore.FromList(new[] { e });
        copy.All.Single().X = -1;
        Assert.True(e.X != -1, "snapshot copy is independent");
    }
}
