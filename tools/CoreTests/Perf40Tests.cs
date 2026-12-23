using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>0.40 performance: item piles become one without losing anything; the remembered placement answers equal the real ones.</summary>
public static class Perf40Tests
{
    const int Me = NetConst.HostNetId;
    const int Team = VillageRules.DefaultTeam;
    const string Wood = "item.wood", Stone = "item.stone", Pick = "item.stone_pickaxe";

    public static void Register(Action<string, Action> add)
    {
        add("perf40: the same items within 2.5 m join, other items, farther ones and mirrors do not", DropJoins);
        add("perf40: where many piles lie they join from farther away; weapons and tools stay apart from the goods", DenseJoins);
        add("perf40: 3 000 random piles merge over the ticks: every item still there, mirror the same, old ids gone", NothingLost);
        add("perf40: no merging across a cliff, a wall, the shore or a tree", NotAcross);
        add("perf40: wear of tools survives merging, saving, loading and the mirror", WearKept);
        add("perf40: a worker on the way to a merged pile carries from the one that has its items", WorkerFollows);
        add("perf40: PileStore.Near and Get equal a search through all piles after drops, removals and merges", NearIsExact);
        add("perf40: remembered placement answers equal the real check after buildings, nodes and terrain changed", CacheIsExact);
        add("perf40: BuildingStore.Near finds the same after Add, Upsert and Remove; LayoutVersion moves only with the layout", BuildingIndex);
        add("perf40: a wall line of 40 sends the stock once, before the line", WallStockOnce);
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

    static (GameAuthority A, Sink Sink, FakeNodes Nodes) Setup(Func<double, double, float> ground = null)
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        var sink = new Sink();
        var nodes = new FakeNodes();
        var a = new GameAuthority(new WorldChanges(9) { Now = 100 }, new PileStore(), nodes) { Sink = sink, GroundAt = ground ?? ((x, z) => 2f) };
        return (a, sink, nodes);
    }

    static ItemStack[] S(string item, int n) => new[] { new ItemStack(item, n) };

    static Dictionary<string, long> Totals(PileStore s) =>
        s.All.SelectMany(p => p.Items).GroupBy(e => e.Item).ToDictionary(g => g.Key, g => g.Sum(e => (long)e.Count));

    static bool Same(Dictionary<string, long> a, Dictionary<string, long> b) => a.Count == b.Count && a.All(kv => b.TryGetValue(kv.Key, out long n) && n == kv.Value);

    static void Ticks(GameAuthority a, int n)
    {
        for (int i = 0; i < n; i++) a.Tick(1.0 / 30);
    }

    static void DropJoins()
    {
        var (a, _, _) = Setup();
        var p = a.Piles.Drop(0, 0, S(Wood, 5));
        Assert.True(a.Piles.Drop(2.4, 0, S(Wood, 7)) == p, "2.4 m: joins");
        Assert.Equal(12, p.Items.Single().Count, "both counts");
        Assert.True(a.Piles.Drop(0, 2.6, S(Wood, 1)) != p, "2.6 m: a pile of its own");
        Assert.True(a.Piles.Drop(-2.4, 0, S(Stone, 1)) != p, "another item: a pile of its own");
        var mirror = new PileStore();
        var m = mirror.Drop(0, 0, S(Wood, 5));
        Assert.True(mirror.Drop(2.4, 0, S(Wood, 7)) != m, "a store without the authority's check only joins within 1 m");
    }

    static void DenseJoins()
    {
        Assert.True(VillageRules.CanDeposit(Wood) && VillageRules.CanDeposit(Stone) && !VillageRules.CanDeposit(Pick), "the goods of this test");
        var (a, _, _) = Setup();
        // 20 piles of different kinds on a 4 m ring around the centre, put in by id (no joining).
        for (int i = 0; i < 20; i++)
            a.Piles.Upsert(new ItemPile { Id = 100 + i, X = 4 * Math.Cos(i * Math.PI / 10), Z = 4 * Math.Sin(i * Math.PI / 10), Items = { new SlotData { Item = i % 2 == 0 ? Wood : Pick, Count = 1 } } });
        int before = a.Piles.All.Count;
        a.Piles.Drop(0, 0, S(Wood, 3));
        Assert.Equal(before, a.Piles.All.Count, "wood joins a wood pile 4 m away");
        var pick = a.Piles.Drop(0, 0, S(Pick, 1));
        Assert.True(pick.Items.All(e => e.Item == Pick), "a pickaxe joins pickaxes");
        Assert.Equal(before, a.Piles.All.Count, "also from 4 m");
        var sand = a.Piles.Drop(3.0, 0, S(Stone, 2));
        Assert.True(sand.Items.Any(e => e.Item == Wood), "in a crowd stone joins wood next to it");
        Ticks(a, 200);
        Assert.True(a.Piles.All.All(p => p.Items.Select(e => VillageRules.CanDeposit(e.Item)).Distinct().Count() == 1), "goods and tools never in one pile");
        Assert.Equal(10 + 1L, Totals(a.Piles)[Pick], "all pickaxes there");
        Assert.Equal(10 + 3L, Totals(a.Piles)[Wood], "all wood there");
    }

    static void NothingLost()
    {
        var (a, sink, _) = Setup();
        var rng = new Random(40);
        string[] items = { Wood, Stone, "item.sticks", "item.fiber", Pick };
        var expected = new Dictionary<string, long>();
        for (int i = 0; i < 3000; i++)
        {
            string item = items[rng.Next(items.Length)];
            int n = item == Pick ? 1 : rng.Next(1, 30);
            expected[item] = expected.GetValueOrDefault(item) + n;
            a.Piles.Upsert(new ItemPile { Id = 1 + i, X = rng.NextDouble() * 100 - 50, Z = rng.NextDouble() * 100 - 50, Items = { new SlotData { Item = item, Count = n } } });
        }
        var mirror = new ClientMirror(new WorldChanges(9), new PileStore(), new Inventory(8), 2, _ => { });
        mirror.Piles.ReplaceAll(a.Piles.All.Select(p => p.Clone()).ToList());
        Ticks(a, 3000); // 5 piles a tick
        Assert.True(Same(expected, Totals(a.Piles)), "every item is still there");
        Assert.True(a.Piles.All.Count < 1500, $"merged: {a.Piles.All.Count} left");
        Assert.Equal(3000 - a.Piles.All.Count, a.Piles.MergedCount, "MergedCount");
        foreach (var e in sink.Events.Where(e => e is PileRemovedEvent or PileUpsertEvent)) mirror.Deliver(e);
        Assert.True(mirror.Piles.All.Select(p => (p.Id, p.Items.Sum(e => e.Count))).OrderBy(p => p.Id)
            .SequenceEqual(a.Piles.All.Select(p => (p.Id, p.Items.Sum(e => e.Count))).OrderBy(p => p.Id)), "the client shows the same piles");
        sink.Events.Clear();
        Ticks(a, 600);
        Assert.Equal(0, sink.Events.Count(e => e is PileRemovedEvent), "nothing left to join: no more events");
        Assert.True(a.Piles.MergeRoundDone, "the rounds pause");
    }

    static void NotAcross()
    {
        var cliff = Setup((x, z) => x < 1 ? 2f : 5f).A;
        cliff.Piles.Drop(0.2, 0, S(Wood, 1));
        cliff.Piles.Drop(1.9, 0, S(Wood, 1));
        Ticks(cliff, 60);
        Assert.Equal(2, cliff.Piles.All.Count, "cliff");

        var shore = Setup((x, z) => x < 1 ? GameAuthority.WaterLevel - 0.1f : GameAuthority.WaterLevel + 0.1f).A;
        shore.Piles.Drop(0.2, 0, S(Wood, 1));
        shore.Piles.Drop(1.9, 0, S(Wood, 1));
        Assert.Equal(2, shore.Piles.All.Count, "shore");

        var walled = Setup().A;
        var wall = new Building { Def = "building.stone_wall", X = 1, Z = 0, Rotation = 1, Team = Team };
        walled.Buildings.Add(wall);
        walled.Piles.Drop(0.3, 0.5, S(Wood, 1));
        walled.Piles.Drop(2.6, 0.5, S(Wood, 1));
        Ticks(walled, 60);
        Assert.Equal(2, walled.Piles.All.Count, "wall between them");
        walled.Buildings.Remove(wall.Id);
        Ticks(walled, 30 * 35); // a round after the pause
        Assert.Equal(1, walled.Piles.All.Count, "without the wall they join on a later round");

        var (wood, _, nodes) = Setup();
        nodes.Map[new ResourceId(ResourceKind.Tree, 0, 0)] = new NodeFacts(ResourceDatabase.Get(ResourceDatabase.BroadleafTree), 1.2, 0, 1f, 0, 0f, 0.4f);
        wood.Piles.Drop(0.1, 0, S(Wood, 1));
        wood.Piles.Drop(2.3, 0, S(Wood, 1));
        Assert.Equal(2, wood.Piles.All.Count, "tree between them");
    }

    static void WearKept()
    {
        var (a, _, _) = Setup();
        var worn = new ItemStack(Pick, 1) { Wear = 17 };
        a.Piles.Upsert(new ItemPile { Id = 1, X = 0, Z = 0, Items = { new SlotData { Item = Pick, Count = 1, Wear = 17 } } });
        a.Piles.Upsert(new ItemPile { Id = 2, X = 2, Z = 0, Items = { new SlotData { Item = Pick, Count = 1 } } });
        Ticks(a, 30);
        var p = a.Piles.All.Single();
        Assert.Equal(1L, p.Id, "the older pile stays");
        Assert.True(p.Items.Select(e => (e.Count, e.Wear)).OrderBy(e => e.Wear).SequenceEqual(new[] { (1, 0), (1, 17) }), "one new and one used pickaxe: " + string.Join(", ", p.Items.Select(e => $"{e.Count}x{e.Wear}")));
        var mirror = new PileStore();
        mirror.Upsert(p.Clone());
        Assert.Equal(17, mirror.All.Single().Items.Sum(e => e.Wear), "mirror");
        string dir = Path.Combine(Program.TempRoot, "perf40piles");
        Directory.CreateDirectory(dir);
        string file = Path.Combine(dir, "piles.json");
        a.Piles.Save(file);
        var loaded = new PileStore();
        loaded.Load(file);
        Assert.Equal(17, loaded.All.Single().Items.Sum(e => e.Wear), "loaded");
        Assert.True(worn.Wear == 17, "fixture");
    }

    static void WorkerFollows()
    {
        var (a, _, _) = Setup();
        a.AddPlayer(Me, new Inventory(24), 0, 0);
        a.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = -20, Z = -4, Team = Team });
        a.Piles.Upsert(new ItemPile { Id = 1, X = 12, Z = 0, Items = { new SlotData { Item = Wood, Count = 3 } } });
        a.Piles.Upsert(new ItemPile { Id = 2, X = 14, Z = 0, Items = { new SlotData { Item = Wood, Count = 4 } } });
        long id = a.SpawnWorker(Team, 0, 6);
        a.Handle(Me, new UnitOrderCommand(new List<long> { id }, UnitOrder.Haul, 14, 0, Target: 2));
        var u = a.Units.Get(id);
        Assert.Equal(2L, u.Target, "sent to the second pile");
        Ticks(a, 5);
        Assert.Equal(1, a.Piles.All.Count, "merged meanwhile");
        Assert.Equal(1L, u.Target, "walks to the pile that has its items");
        Ticks(a, 30 * 60);
        Assert.Equal(7, a.Village.Count(Team, Wood) + u.CarryCount + (int)Totals(a.Piles).GetValueOrDefault(Wood), "nothing lost on the way");
        Assert.True(a.Village.Count(Team, Wood) > 0, "and brings wood into the store");
    }

    static void NearIsExact()
    {
        var (a, _, _) = Setup();
        var rng = new Random(7);
        for (int i = 0; i < 400; i++)
        {
            a.Piles.Drop(rng.NextDouble() * 80 - 40, rng.NextDouble() * 80 - 40, S(rng.Next(2) == 0 ? Wood : Stone, 1));
            if (i % 5 == 4) a.Piles.Remove(a.Piles.All.ToList()[rng.Next(a.Piles.All.Count)].Id);
            if (i % 7 == 0) Ticks(a, 1);
            double x = rng.NextDouble() * 80 - 40, z = rng.NextDouble() * 80 - 40, r = rng.NextDouble() * (i % 9 == 0 ? 500 : 20);
            var want = a.Piles.All.Where(p => Math.Sqrt((p.X - x) * (p.X - x) + (p.Z - z) * (p.Z - z)) <= r).Select(p => p.Id).OrderBy(id => id);
            Assert.True(a.Piles.Near(x, z, r).Select(p => p.Id).OrderBy(id => id).SequenceEqual(want), $"step {i}");
            Assert.True(a.Piles.All.All(p => a.Piles.Get(p.Id) == p), "Get");
        }
    }

    static void CacheIsExact()
    {
        var terrain = new TerrainEditStore();
        var (a, _, nodes) = Setup((x, z) => terrain.Apply(x, z, 2f + (x > 30 ? (float)Math.Min(8, (x - 30) * 2) : 0f) - (z < -40 ? 3f : 0f)));
        var rng = new Random(3);
        for (int i = 0; i < 60; i++)
            nodes.Map[new ResourceId(ResourceKind.Tree, i - 30, i % 11 - 5)] = new NodeFacts(ResourceDatabase.Get(ResourceDatabase.BroadleafTree), i - 30 + 0.5, i % 11 - 5 + 0.5, 1f, 0, 0f, 0.4f);
        using var cache = new PlacementCache(a.GroundAt, nodes, a.Changes, a.Buildings);
        var defs = new[] { VillageRules.Storehouse, VillageRules.TownCenter, "building.palisade", "building.stone_wall", "building.gate", MineRules.Mine }.Select(BuildingDatabase.Get).ToArray();
        Assert.True(defs.All(d => d != null), "all types known");
        int free = 0, refused = 0;
        void Compare(string when)
        {
            for (int pass = 0; pass < 2; pass++)
            {
                var r = new Random(11);
                for (int i = 0; i < 1500; i++)
                {
                    var def = defs[r.Next(defs.Length)];
                    int x = r.Next(-45, 45), z = r.Next(-50, 45), rot = r.Next(4);
                    string real = GameAuthority.PlacementProblem(def, x, z, rot, a.GroundAt, nodes, a.Changes, a.Buildings, info: new SpotInfo(true)); // 0.49: sites clear trees and rocks
                    Assert.Equal(real, cache.Problem(def, x, z, rot, 0), $"{when}: {def.Id} at {x},{z} turn {rot} pass {pass}");
                    if (real == null) free++;
                    else refused++;
                }
            }
        }
        Compare("empty");
        int checks = cache.Checks;
        Compare("again");
        Assert.Equal(checks, cache.Checks, "nothing changed: no real check any more");
        for (int i = 0; i < 12; i++) a.Buildings.Add(new Building { Def = defs[rng.Next(3)].Id, X = rng.Next(-40, 40), Z = rng.Next(-40, 40), Team = Team });
        Compare("with buildings");
        a.Buildings.Remove(a.Buildings.All.ToList()[3].Id);
        Compare("one removed");
        foreach (var id in nodes.Map.Keys.Take(20).ToList()) a.Changes.Harvest(id, 1, 0f, 1);
        Assert.True(nodes.Map.Keys.Take(20).All(a.Changes.IsDepleted), "felled");
        Compare("trees felled");
        // A pad raises the ground: its edge is too steep where it was flat (remembered heights and answers must go).
        var house = defs[0];
        int flat = -1;
        for (int x = -38; x < 20; x++)
            if (cache.Problem(house, x, 20, 0, 0) == null) { flat = x; break; }
        Assert.True(cache.Problem(house, flat, 20, 0, 0) == null, "a free spot before the ground changed");
        terrain.Upsert(PadRules.Make(1, new Footprint(flat + 1, 10, 12, 20), 9f));
        Assert.True(GameAuthority.PlacementProblem(house, flat, 20, 0, a.GroundAt, nodes, a.Changes, a.Buildings) != null, "the real check refuses it now");
        Assert.True(cache.Problem(house, flat, 20, 0, 0) != null, "and so does the memory");
        Compare("terrain changed");
        Assert.True(free > 500 && refused > 500, $"both answers seen: {free} free, {refused} refused");
    }

    static void BuildingIndex()
    {
        var (a, _, _) = Setup();
        var store = a.Buildings;
        var rng = new Random(5);
        for (int i = 0; i < 200; i++)
        {
            long v = store.LayoutVersion;
            var b = store.Add(new Building { Def = i % 3 == 0 ? VillageRules.TownCenter : "building.palisade", X = rng.Next(-150, 150), Z = rng.Next(-150, 150), Team = Team });
            Assert.True(store.LayoutVersion != v, "Add moves the version");
            if (i % 6 == 5) store.Remove(store.All.ToList()[rng.Next(store.All.Count)].Id);
            if (i % 4 == 0)
            {
                var clone = store.All.ToList()[rng.Next(store.All.Count)].Clone();
                clone.X += 70;
                store.Upsert(clone);
            }
            double x = rng.Next(-150, 150), z = rng.Next(-150, 150);
            var near = store.Near(x, z, 25).Select(n => n.Id).ToHashSet();
            foreach (var o in store.All)
                if (o.GetFootprint().DistanceTo(x, z) <= 25) Assert.True(near.Contains(o.Id), $"step {i}: {o.Def} {o.Id} missing");
        }
    }

    static void WallStockOnce()
    {
        var (a, sink, _) = Setup();
        a.AddPlayer(Me, new Inventory(24), 20, 3);
        a.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = 0, Z = 12, Team = Team });
        var def = BuildingDatabase.Get("building.palisade");
        foreach (var c in def.Cost) a.Village.Add(Team, c.Item, c.Amount * 100);
        var before = def.Cost.ToDictionary(c => c.Item, c => a.Village.Count(Team, c.Item));
        sink.Events.Clear();
        a.Handle(Me, new PlaceWallCommand(def.Id, 0, 0, 39, 0));
        var line = sink.Events.OfType<BuildingsPlacedEvent>().Single();
        Assert.Equal(40, line.Buildings.Count, "40 segments");
        foreach (var c in def.Cost) Assert.Equal(before[c.Item] - 40 * c.Amount, a.Village.Count(Team, c.Item), "paid " + c.Item);
        var stock = sink.Events.Select((e, i) => (E: e, I: i)).Where(e => e.E is VillageEvent).ToList();
        Assert.True(stock.Count >= 1 && stock.Count <= 2, $"stock events: {stock.Count}");
        Assert.True(stock[0].I < sink.Events.IndexOf(line), "the stock comes before the line");
    }
}
