using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.CoreTests;

/// <summary>Buildings (stage 20): data, footprints, the store's file and the authority's rules.</summary>
public static class BuildingTests
{
    const int Me = NetConst.HostNetId, Other = 2;
    const string Chest = "building.chest", Bench = "building.workbench", Fire = "building.campfire";
    const string Planks = "item.planks", Sticks = "item.sticks", Stone = "item.stone", Wood = "item.wood";
    static readonly ResourceId Rock = new(ResourceKind.Rock, 1, 1);

    public static void Register(Action<string, Action> add)
    {
        add("buildings: data/buildings.json loads the chest, workbench and campfire", LoadsRealData);
        add("buildings: bad entries are skipped or corrected with warnings", LoadWarnings);
        add("buildings: footprint size, cells and origin follow the rotation", FootprintRotation);
        add("buildings: store save/load round trip keeps ids, storage and NextId", StoreRoundTrip);
        add("building authority: place takes the cost, broadcasts, owner and storage", PlaceOk);
        add("building authority: too far, water, steep, missing cost are refused", PlaceRejections);
        add("building authority: overlap with buildings, present nodes and players; depleted nodes are fine", PlaceOverlaps);
        add("building authority: remove refunds the cost, storage and overflow drop as a pile", RemoveRefunds);
        add("building authority: snapshot and client mirror hold the buildings", SnapshotAndMirror);
        add("buildings: old saves with conveyors load (belts, inserters, sorters dropped, rest kept)", OldConveyorSave); // 0.12
    }

    // ---------------------------------------------------------------- fixtures

    sealed class NearNodes : INodeLookup
    {
        public readonly Dictionary<ResourceId, NodeFacts> Map = new();
        public bool TryGet(ResourceId id, out NodeFacts facts) => Map.TryGetValue(id, out facts);

        public IEnumerable<(ResourceId Id, NodeFacts Facts)> Near(double x, double z, double radius)
        {
            foreach (var (id, f) in Map)
            {
                double d = Math.Sqrt((f.X - x) * (f.X - x) + (f.Z - z) * (f.Z - z));
                if (d <= radius + f.ReachRadius) yield return (id, f);
            }
        }
    }

    sealed class Sink : IEventSink
    {
        public readonly List<(int To, GameEvent Event)> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add((netId, e));
        public void Broadcast(GameEvent e) => Events.Add((0, e));
        public List<T> Of<T>(int netId) where T : GameEvent => Events.Where(x => x.To == 0 || x.To == netId).Select(x => x.Event).OfType<T>().ToList();
        public List<T> Broadcasts<T>() where T : GameEvent => Events.Where(x => x.To == 0).Select(x => x.Event).OfType<T>().ToList();
        public void Clear() => Events.Clear();
    }

    sealed class World
    {
        public WorldChanges Changes;
        public PileStore Piles;
        public NearNodes Nodes;
        public GameAuthority Authority;
        public Sink Sink;
        public Inventory Inv;
    }

    static void LoadBuildings() =>
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));

    /// <summary>Flat land at height 2 for x &lt; 100, water beyond; a 3 m step at z ≥ 50 (steep line at z = 50).</summary>
    static float Ground(double x, double z) => x >= 100 ? -2f : z >= 50 ? 5f : 2f;

    static World Setup()
    {
        LoadBuildings();
        var w = new World
        {
            Changes = new WorldChanges(7) { Now = 100 },
            Piles = new PileStore(),
            Nodes = new NearNodes(),
            Sink = new Sink(),
        };
        w.Authority = new GameAuthority(w.Changes, w.Piles, w.Nodes) { Sink = w.Sink, GroundAt = Ground };
        w.Inv = new Inventory(24);
        w.Inv.Add(Planks, 40);
        w.Inv.Add(Sticks, 10);
        w.Inv.Add(Stone, 10);
        w.Inv.Add(Wood, 5);
        w.Authority.AddPlayer(Me, w.Inv, 10, 10);
        return w;
    }

    static void Place(World w, string def, int x, int z, int rot = 0, int netId = Me) =>
        w.Authority.Handle(netId, new PlaceBuildingCommand(def, x, z, rot));

    static string LastNotice(World w, int netId = Me) => w.Sink.Of<NoticeEvent>(netId).LastOrDefault()?.Text;

    // ---------------------------------------------------------------- tests

    static void LoadsRealData()
    {
        LoadBuildings();
        Assert.Equal(0, BuildingDatabase.Warnings.Count, "warnings: " + string.Join("; ", BuildingDatabase.Warnings));
        Assert.True(BuildingDatabase.All.Count >= 5, "count (with platform and stairs of stage 11; later stages add more)");
        var chest = BuildingDatabase.Get(Chest);
        Assert.Equal("Spielerlager", chest.Name, "chest name (0.15: the player-only storage)");
        Assert.Equal(12, chest.StorageSlots, "chest slots");
        Assert.Equal(6, chest.Cost.Single(c => c.Item == Planks).Amount, "chest cost");
        Assert.Equal("chest.png", chest.Icon, "chest icon");
        var bench = BuildingDatabase.Get(Bench);
        Assert.Equal("workbench", bench.Station, "bench station");
        Assert.Equal(2, bench.SizeX, "bench size x");
        Assert.Equal(3, bench.Cost.Count, "bench cost entries");
        var fire = BuildingDatabase.Get(Fire);
        Assert.Equal("campfire", fire.Station, "fire station");
        Assert.Near(6, fire.LightRadius, 1e-6, "fire light");
        Assert.True(BuildingDatabase.Get("building.none") == null, "unknown id");
    }

    static void LoadWarnings()
    {
        try
        {
            LoadWarningsBody();
        }
        finally
        {
            LoadBuildings(); // later tests expect the real definitions
        }
    }

    static void LoadWarningsBody()
    {
        BuildingDatabase.LoadFromJson("""
            {"buildings": [
              {"id": "building.a", "name": "A", "sizeX": 0, "height": -1, "cost": [{"item": "item.planks", "amount": 2}, {"item": "", "amount": 1}]},
              {"name": "no id"},
              {"id": "building.b", "name": "B", "cost": [{"item": "item.nothing", "amount": 1}]},
              {"id": "building.a", "name": "A2"},
            ]}
            """);
        Assert.Equal(1, BuildingDatabase.All.Count, "only building.a stays");
        var a = BuildingDatabase.Get("building.a");
        Assert.Equal("A2", a.Name, "later entry wins");
        Assert.True(BuildingDatabase.Warnings.Any(t => t.Contains("item.nothing")), "unknown cost item warned");
        Assert.True(BuildingDatabase.Warnings.Any(t => t.Contains("without id")), "missing id warned");
        BuildingDatabase.LoadFromJson("""{"buildings": [{"id": "building.c", "name": "C", "sizeX": 0, "height": -1}]}""");
        var c = BuildingDatabase.Get("building.c");
        Assert.Equal(1, c.SizeX, "size clamped");
        Assert.Near(1, c.Height, 1e-6, "height corrected");
        Assert.Throws<JsonException>(() => BuildingDatabase.LoadFromJson("{ nope"), "malformed JSON throws");
        Assert.True(BuildingDatabase.Get("building.c") != null, "old definitions kept after malformed JSON");
    }

    static void FootprintRotation()
    {
        LoadBuildings();
        var bench = BuildingDatabase.Get(Bench);
        var r0 = Footprint.Of(bench, 4, 7, 0);
        Assert.Equal((2, 1), (r0.W, r0.D), "rotation 0 size");
        Assert.True(r0.Cells().SequenceEqual(new[] { (4, 7), (5, 7) }), "cells r0");
        var r1 = Footprint.Of(bench, 4, 7, 1);
        Assert.Equal((1, 2), (r1.W, r1.D), "rotation 1 size");
        Assert.True(r1.Cells().SequenceEqual(new[] { (4, 7), (4, 8) }), "cells r1");
        var r2 = Footprint.Of(bench, 4, 7, 2);
        Assert.Equal((2, 1), (r2.W, r2.D), "rotation 2 size");
        Assert.Equal((1, 2), (Footprint.Of(bench, 0, 0, 3).W, Footprint.Of(bench, 0, 0, 3).D), "rotation 3 size");
        Assert.Near(5.0, r0.CenterX, 1e-9, "centre x");
        Assert.Near(7.5, r0.CenterZ, 1e-9, "centre z");
        Assert.True(r0.Overlaps(r1), "overlap shared cell");
        Assert.False(r0.Overlaps(Footprint.Of(bench, 6, 7, 0)), "touching edges do not overlap");
        Assert.Near(0, r0.DistanceTo(5, 7.5), 1e-9, "inside distance");
        Assert.Near(1, r0.DistanceTo(7, 7.5), 1e-9, "distance east");
        Assert.Equal((4, 7), Footprint.OriginFor(bench, 0, 5.2, 7.4), "origin for centre r0");
        Assert.Equal((5, 6), Footprint.OriginFor(bench, 1, 5.4, 7.2), "origin for centre r1");
        var b = new Building { Def = Bench, X = 4, Z = 7, Rotation = 1 };
        Assert.Equal(r1, b.GetFootprint(), "building footprint");
    }

    static void StoreRoundTrip()
    {
        LoadBuildings();
        string folder = Program.NewTempFolder("buildings");
        var store = new BuildingStore();
        store.Load(folder);
        Assert.Equal(0, store.All.Count, "missing file = empty");
        Assert.True(store.LastError == null, "no error for a missing file");
        var a = store.Add(new Building { Def = Chest, X = 1, Z = 2, Rotation = 0, Owner = "p1", Storage = new List<SlotData> { new() { Slot = 0, Item = Wood, Count = 3 } } });
        var b = store.Add(new Building { Def = Fire, X = 5, Z = 6, Rotation = 3, Owner = "p2" });
        store.Add(new Building { Def = Bench, X = 9, Z = 9 });
        store.Remove(3);
        Assert.Equal(4L, store.NextId, "next id after three adds");
        store.Save(folder);
        Assert.True(store.LastError == null, "save error: " + store.LastError);
        Assert.True(File.Exists(Path.Combine(folder, BuildingStore.FileName)), "file written");
        Assert.False(File.Exists(Path.Combine(folder, BuildingStore.FileName + ".tmp")), "no temp file left");

        var back = new BuildingStore();
        back.Load(folder);
        Assert.True(back.LastError == null, "load error: " + back.LastError);
        Assert.Equal(2, back.All.Count, "two buildings");
        Assert.Equal(4L, back.NextId, "NextId kept (removed id 3 is not reused)");
        var a2 = back.Get(a.Id);
        Assert.Equal(Chest, a2.Def, "def");
        Assert.Equal((1, 2, 0, "p1"), (a2.X, a2.Z, a2.Rotation, a2.Owner), "position and owner");
        Assert.Equal(3, a2.Storage.Single(s => s.Slot == 0).Count, "storage kept");
        Assert.Equal(3, back.Get(b.Id).Rotation, "rotation kept");
        Assert.Equal(4L, back.Add(new Building { Def = Chest }).Id, "next add gets id 4");

        File.WriteAllText(Path.Combine(folder, BuildingStore.FileName), "{ broken");
        var bad = new BuildingStore();
        bad.Load(folder);
        Assert.True(bad.LastError != null && bad.All.Count == 0, "corrupt file skipped");
        bad.Save(folder);
        Assert.True(File.Exists(Path.Combine(folder, BuildingStore.FileName + ".unreadable")), "corrupt file kept as .unreadable");
    }

    static void PlaceOk()
    {
        var w = Setup();
        w.Authority.SetPlayerId(Me, "player-guid");
        w.Authority.AddPlayer(Other, new Inventory(24), 30, 30);
        Place(w, Chest, 12, 10);
        Assert.Equal(1, w.Authority.Buildings.All.Count, "placed: " + LastNotice(w));
        var b = w.Authority.Buildings.All.Single();
        Assert.Equal((Chest, 12, 10, 0, "player-guid"), (b.Def, b.X, b.Z, b.Rotation, b.Owner), "building fields");
        Assert.Equal(12, b.Storage.Count, "chest storage slots");
        Assert.True(b.Storage.All(s => s.Count == 0), "storage empty");
        Assert.Equal(34, w.Inv.Count(Planks), "cost taken");
        var up = w.Sink.Broadcasts<BuildingUpsertEvent>().Single();
        Assert.Equal(b.Id, up.Building.Id, "upsert broadcast to everybody");
        Assert.Equal(Me, up.ByNetId, "by net id");
        Assert.False(ReferenceEquals(up.Building, b), "event carries a copy");
        Assert.True(w.Sink.Events.Any(e => e.To == Me && e.Event is InventorySyncEvent), "inventory sync to the owner");
        Assert.False(w.Sink.Events.Any(e => e.To == Other && e.Event is InventorySyncEvent), "no inventory sync to others");

        Place(w, Bench, 10, 12, 1);
        var bench = w.Authority.Buildings.All.Single(x => x.Def == Bench);
        Assert.True(bench.Storage == null, "no storage on a workbench");
        Assert.Equal(26, w.Inv.Count(Planks), "bench planks taken");
        Assert.Equal(6, w.Inv.Count(Sticks), "bench sticks taken");
        Assert.Equal(8, w.Inv.Count(Stone), "bench stone taken");

        var other = new GameAuthority(new WorldChanges(1), new PileStore(), new NearNodes()) { Sink = new Sink(), GroundAt = Ground };
        var inv = new Inventory(24);
        inv.Add(Planks, 6);
        other.AddPlayer(5, inv, 0, 0);
        other.Handle(5, new PlaceBuildingCommand(Chest, 2, 0, 0));
        Assert.Equal("net:5", other.Buildings.All.Single().Owner, "owner without player id");
    }

    static void PlaceRejections()
    {
        var w = Setup();
        int planks = w.Inv.Count(Planks);

        Place(w, Chest, 30, 10);
        Assert.Equal(BuildRules.TextTooFar, LastNotice(w), "too far");

        w.Authority.UpdatePosition(Me, 97, 10, false);
        Place(w, Chest, 100, 10);
        Assert.Equal(BuildRules.TextWater, LastNotice(w), "water");
        Place(w, Bench, 99, 10); // one cell on land, one in the water
        Assert.Equal(BuildRules.TextWater, LastNotice(w), "half in the water");

        w.Authority.UpdatePosition(Me, 10, 47, false);
        Place(w, Chest, 10, 49, 0); // corners at z = 49 and z = 50: 3 m step
        Assert.Equal(BuildRules.TextTooSteep, LastNotice(w), "steep");

        w.Authority.UpdatePosition(Me, 10, 10, false);
        Place(w, Chest, 10, 10, 5);
        Assert.Equal(0, w.Authority.Buildings.All.Count, "rotation out of range ignored");
        Place(w, "building.nothing", 12, 10);
        Assert.Equal(0, w.Authority.Buildings.All.Count, "unknown def ignored");

        w.Inv.Remove(Stone, w.Inv.Count(Stone));
        Place(w, Fire, 12, 10);
        string notice = LastNotice(w);
        Assert.True(notice != null && notice.StartsWith(BuildRules.TextMissing) && notice.Contains("6 "), "missing cost: " + notice);
        Assert.Equal(0, w.Authority.Buildings.All.Count, "nothing placed");
        Assert.Equal(planks, w.Inv.Count(Planks), "inventory unchanged");
        Assert.Equal(4, w.Inv.Count(Sticks) - 6, "sticks unchanged");
        Assert.Equal(0, w.Sink.Broadcasts<BuildingUpsertEvent>().Count, "no broadcast");
    }

    static void PlaceOverlaps()
    {
        var w = Setup();
        Place(w, Bench, 12, 10, 0); // cells (12,10), (13,10)
        Assert.Equal(1, w.Authority.Buildings.All.Count, "bench placed");
        Place(w, Chest, 13, 10);
        Assert.Equal(BuildRules.TextNoRoom, LastNotice(w), "overlap with a building");
        Place(w, Bench, 13, 9, 1); // cells (13,9), (13,10)
        Assert.Equal(BuildRules.TextNoRoom, LastNotice(w), "rotated overlap");
        Place(w, Chest, 14, 10);
        Assert.Equal(2, w.Authority.Buildings.All.Count, "touching is fine");

        // A rock at (8.5, 13.5) with radius 1: blocks (8,13) while present.
        var rock = ResourceDatabase.Get(ResourceDatabase.Rock);
        w.Nodes.Map[Rock] = new NodeFacts(rock, 8.5, 13.5, 2f, 3, 0f, 1f);
        w.Sink.Clear();
        Place(w, Chest, 8, 13);
        Assert.Equal(BuildRules.TextNoRoom, LastNotice(w), "present node blocks");
        Place(w, Chest, 8, 15); // 1.5 m from the rock centre, rock radius 1 + clearance: free
        Assert.Equal(3, w.Authority.Buildings.All.Count, "spot beside the rock is free: " + LastNotice(w));
        for (int i = 0; i < 3; i++)
        {
            w.Changes.Harvest(Rock, 3, 0f, 1);
            w.Changes.Now += 5;
        }
        Assert.True(w.Changes.IsDepleted(Rock), "rock depleted");
        Place(w, Chest, 8, 13);
        Assert.Equal(4, w.Authority.Buildings.All.Count, "depleted node does not block: " + LastNotice(w));

        // Another player standing on the cell.
        w.Authority.AddPlayer(Other, new Inventory(24), 6.5, 10.5);
        w.Sink.Clear();
        Place(w, Chest, 6, 10);
        Assert.Equal(BuildRules.TextNoRoom, LastNotice(w), "player on the spot");
        Place(w, Chest, 10, 10); // the placing player itself stands at (10, 10): on the corner
        Assert.Equal(BuildRules.TextNoRoom, LastNotice(w), "own figure on the spot");
    }

    static void RemoveRefunds()
    {
        var w = Setup();
        Place(w, Chest, 12, 10);
        var chest = w.Authority.Buildings.All.Single();
        chest.Storage[0].Item = Wood;
        chest.Storage[0].Count = 7;
        int planks = w.Inv.Count(Planks);
        w.Authority.AddPlayer(Other, new Inventory(24), 30, 30);
        w.Sink.Clear();

        w.Authority.UpdatePosition(Me, 40, 10, false);
        w.Authority.Handle(Me, new RemoveBuildingCommand(chest.Id));
        Assert.Equal(BuildRules.TextTooFar, LastNotice(w), "remove too far");
        Assert.Equal(1, w.Authority.Buildings.All.Count, "still standing");

        w.Authority.UpdatePosition(Me, 10, 10, false);
        w.Authority.Handle(Me, new RemoveBuildingCommand(chest.Id));
        Assert.Equal(0, w.Authority.Buildings.All.Count, "removed");
        Assert.Equal(planks + 6, w.Inv.Count(Planks), "full refund");
        var gone = w.Sink.Broadcasts<BuildingRemovedEvent>().Single();
        Assert.Equal((chest.Id, Me), (gone.Id, gone.ByNetId), "removed broadcast");
        Assert.True(w.Sink.Of<ItemsGainedEvent>(Me).Any(g => g.Item == Planks && g.Count == 6), "refund reported");
        var pile = w.Piles.All.Single();
        Assert.Equal(7, pile.Items.Single(i => i.Item == Wood).Count, "storage content on a pile");
        Assert.Near(12.5, pile.X, 1e-6, "pile at the building x");
        Assert.True(w.Sink.Broadcasts<PileUpsertEvent>().Count == 1, "pile broadcast");

        w.Authority.Handle(Me, new RemoveBuildingCommand(chest.Id));
        Assert.True(w.Sink.Events.Any(e => e.To == Me && e.Event is BuildingRemovedEvent r && r.ByNetId == 0), "unknown id answered to the sender");

        // Full inventory: the refund lands on the pile too.
        Place(w, Chest, 12, 10);
        var c2 = w.Authority.Buildings.All.Single();
        foreach (var id in new[] { Wood, Sticks, Stone, Planks, "item.flint", "item.resin", "item.apple" }) w.Inv.Add(id, w.Inv.SpaceFor(id));
        for (int i = 0; i < w.Inv.SlotCount && !w.Inv.IsFull; i++) w.Inv.Add("item.sapling_broadleaf", w.Inv.SpaceFor("item.sapling_broadleaf"));
        Assert.True(w.Inv.SpaceFor(Planks) == 0, "no room for planks");
        w.Sink.Clear();
        w.Authority.Handle(Me, new RemoveBuildingCommand(c2.Id));
        Assert.Equal(0, w.Authority.Buildings.All.Count, "removed with a full inventory");
        Assert.True(w.Piles.All.Sum(p => p.Items.Where(i => i.Item == Planks).Sum(i => i.Count)) >= 6, "refund on a pile");
        Assert.Equal(GameAuthority.TextInventoryFullDropped, LastNotice(w), "notice about the pile");
    }

    static void SnapshotAndMirror()
    {
        var w = Setup();
        Place(w, Chest, 12, 10);
        Place(w, Fire, 8, 8, 2);
        var snap = w.Authority.Snapshot();
        Assert.Equal(2, snap.Buildings.Count, "snapshot buildings");
        Assert.False(ReferenceEquals(snap.Buildings[0], w.Authority.Buildings.Get(snap.Buildings[0].Id)), "snapshot copies");

        // The mirror of a client: snapshot and events through the network JSON options.
        var mirror = new ClientMirror(new WorldChanges(7), new PileStore(), new Inventory(24), Other, _ => { }) { Buildings = new BuildingStore() };
        mirror.ApplySnapshot(RoundTrip(snap));
        Assert.Equal(2, mirror.Buildings.All.Count, "mirror after snapshot");
        Assert.Equal(12, mirror.Buildings.All.Single(b => b.Def == Chest).Storage.Count, "storage in the snapshot");
        w.Authority.AddPlayer(Other, new Inventory(24), 30, 30);
        w.Sink.Clear();
        Place(w, Chest, 14, 10);
        w.Authority.Handle(Me, new RemoveBuildingCommand(w.Authority.Buildings.All.Single(b => b.Def == Fire).Id));
        foreach (var (to, e) in w.Sink.Events)
        {
            if (to == 0 || to == Other) mirror.Deliver(RoundTrip(e));
        }
        var ids = w.Authority.Buildings.All.Select(b => b.Id).OrderBy(i => i).ToList();
        Assert.True(ids.SequenceEqual(mirror.Buildings.All.Select(b => b.Id).OrderBy(i => i)), "mirror equals the authority");
        var cmd = RoundTrip<GameCommand>(new PlaceBuildingCommand(Chest, 3, 4, 1));
        Assert.True(cmd is PlaceBuildingCommand { Def: Chest, X: 3, Z: 4, Rotation: 1 }, "place command JSON");
        Assert.True(RoundTrip<GameCommand>(new RemoveBuildingCommand(9)) is RemoveBuildingCommand { Id: 9 }, "remove command JSON");
    }

    static T RoundTrip<T>(T value) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value, NetCodec.Options), NetCodec.Options);

    /// <summary>0.12: conveyors were removed by design; an old save drops them (no refund) and keeps the rest.</summary>
    static void OldConveyorSave()
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        foreach (var id in new[] { "building.conveyor", "building.inserter", "building.sorter" })
            Assert.True(BuildingDatabase.Get(id) == null && BuildingStore.RemovedDefs.Contains(id), id + " removed");
        string folder = Program.NewTempFolder("buildings_conveyors");
        try
        {
            File.WriteAllText(Path.Combine(folder, BuildingStore.FileName), """
                {"version": 1, "nextId": 6, "buildings": [
                  {"id": 1, "def": "building.chest", "x": 10, "z": 10, "rotation": 1, "storage": [{"slot": 0, "item": "item.stone", "count": 3}]},
                  {"id": 2, "def": "building.inserter", "x": 11, "z": 10, "rotation": 1, "filter": "item.stone", "belt": [{"item": "item.wood", "progress": 0}]},
                  {"id": 3, "def": "building.conveyor", "x": 12, "z": 10, "rotation": 1, "belt": [{"item": "item.stone", "progress": 0.5}]},
                  {"id": 4, "def": "building.sorter", "x": 13, "z": 10, "rotation": 1, "filter": "item.wood", "belt": []},
                  {"id": 5, "def": "building.chest", "x": 14, "z": 10, "rotation": 1}]}
                """);
            var store = new BuildingStore();
            store.Load(folder);
            Assert.True(store.LastError == null, "loads: " + store.LastError);
            Assert.True(store.Get(2) == null && store.Get(3) == null && store.Get(4) == null, "belt, inserter and sorter dropped");
            Assert.Equal(2, store.All.Count(), "two chests left");
            Assert.True(store.Get(1)?.Storage?.Sum(s => s.Count) == 3 && store.Get(5) != null, "chests and their contents kept");
            var added = new Building { Def = Chest, X = 20, Z = 20 };
            store.Add(added);
            Assert.True(added.Id >= 6, $"new ids continue after the old NextId ({added.Id})");
            store.Save(folder);
            string text = File.ReadAllText(Path.Combine(folder, BuildingStore.FileName));
            Assert.False(text.Contains("conveyor") || text.Contains("inserter") || text.Contains("\"belt\"") || text.Contains("\"filter\""), "saved again without conveyor data");
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    }
}
