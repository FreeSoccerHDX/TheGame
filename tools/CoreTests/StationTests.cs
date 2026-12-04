using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.CoreTests;

/// <summary>Crafting stations and chest storage (roadmap stages 21–22). Owner: station agent.</summary>
public static class StationTests
{
    const int Me = NetConst.HostNetId, Other = 2;
    const string Wood = "item.wood", Planks = "item.planks", Apple = "item.apple", Stone = "item.stone";

    public static void Register(Action<string, Action> add)
    {
        add("station: recipes.json station recipes load (station set, not by hand, speed 1), roasted food items exist", StationRecipesFile);
        add("station: craft refused without station / too far, accepted near station, takes Duration × 1", CraftAtStation);
        add("station: a due unit pauses while the player is away from the station, finishes when back", PausedAwayFromStation);
        add("station: storage transfer into the chest (stacking, ToSlot, Count) and back", StorageBothWays);
        add("station: storage partial fit, full chest, full inventory", StoragePartial);
        add("station: storage refused out of range, not a storage building, unknown building, empty slot", StorageRefusals);
        add("station: storage changes go to everybody; snapshot and net round trip carry the content", StorageEventsAndSnapshot);
    }

    // ---------------------------------------------------------------- fixtures

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            facts = default;
            return false;
        }
    }

    sealed class CaptureSink : IEventSink
    {
        public readonly List<(int To, GameEvent Event)> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add((netId, e));
        public void Broadcast(GameEvent e) => Events.Add((0, e));
        public List<T> Of<T>(int netId) where T : GameEvent =>
            Events.Where(x => x.To == 0 || x.To == netId).Select(x => x.Event).OfType<T>().ToList();
        public List<T> Broadcasts<T>() where T : GameEvent => Events.Where(x => x.To == 0).Select(x => x.Event).OfType<T>().ToList();
        public void Clear() => Events.Clear();
    }

    sealed class World
    {
        public WorldChanges Changes;
        public GameAuthority Authority;
        public CaptureSink Sink;
        public Inventory Inv;
        public CraftQueue Queue;
    }

    static void LoadData()
    {
        RecipeDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "recipes.json")));
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        Assert.True(BuildingDatabase.Get("building.chest")?.StorageSlots > 0, "chest def with storage");
        Assert.Equal("workbench", BuildingDatabase.Get("building.workbench")?.Station, "workbench station");
        Assert.Equal("campfire", BuildingDatabase.Get("building.campfire")?.Station, "campfire station");
    }

    static World Setup(double x = 10, double z = 20)
    {
        LoadData();
        var w = new World
        {
            Changes = new WorldChanges(4242) { Now = 500 },
            Sink = new CaptureSink(),
            Inv = new Inventory(24),
            Queue = new CraftQueue(),
        };
        w.Authority = new GameAuthority(w.Changes, new PileStore(), new NoNodes()) { Sink = w.Sink };
        w.Authority.AddPlayer(Me, w.Inv, x, z, null, w.Queue);
        return w;
    }

    static Building Place(World w, string def, int x, int z, int rotation = 0)
    {
        var b = new Building { Def = def, X = x, Z = z, Rotation = rotation, Owner = "p1" };
        if (BuildingDatabase.Get(def)?.StorageSlots > 0) b.Storage = new List<SlotData>();
        return w.Authority.Buildings.Add(b);
    }

    static void Run(World w, double seconds, double step = 0.1)
    {
        for (double t = 0; t < seconds - 1e-9; t += step)
        {
            w.Changes.Now += step;
            w.Authority.Tick(step);
        }
    }

    static List<SlotData> Storage(World w, long id) => w.Authority.Buildings.Get(id).Storage ?? new List<SlotData>();

    static int StorageCount(World w, long id, string item) => Storage(w, id).Where(s => s.Item == item).Sum(s => s.Count);

    // ---------------------------------------------------------------- data

    static void StationRecipesFile()
    {
        LoadData();
        Assert.Equal(0, RecipeDatabase.Warnings.Count, "recipe warnings: " + string.Join("; ", RecipeDatabase.Warnings));
        Assert.Equal(0, RecipeDatabase.CheckReferences().Count, "unknown items: " + string.Join("; ", RecipeDatabase.CheckReferences()));
        var station = RecipeDatabase.All.Where(r => r.NeedsStation).ToList();
        Assert.True(station.Any(r => r.Station == "workbench"), "workbench recipes");
        Assert.True(station.Any(r => r.Station == "campfire"), "campfire recipes");
        foreach (var r in station)
        {
            Assert.False(r.Handcraft, $"{r.Id}: not by hand");
            Assert.Near(r.Duration * RecipeDatabase.StationMultiplier, r.CraftSeconds, 1e-6, $"{r.Id}: station speed 1");
            Assert.True(BuildingDatabase.All.Any(b => b.Station == r.Station), $"{r.Id}: a building provides {r.Station}");
            Assert.True(r.DisplayName.Length > 1 && !r.DisplayName.StartsWith("item."), $"{r.Id}: German name");
        }
        foreach (var r in RecipeDatabase.All.Where(r => !r.NeedsStation))
            Assert.Near(r.HandcraftSeconds, r.CraftSeconds, 1e-6, $"{r.Id}: hand recipes keep their time");

        var bench = RecipeDatabase.Get("recipe.planks_workbench");
        var hand = RecipeDatabase.Get("recipe.planks");
        Assert.True(bench.Outputs[0].Count > hand.Outputs[0].Count && bench.CraftSeconds < hand.CraftSeconds, "workbench planks: more and faster");
        var roasted = ItemDatabase.Get("item.roasted_apple");
        Assert.True(roasted != null && roasted.Food > ItemDatabase.Get(Apple).Food, "roasted apple feeds more than an apple");
        Assert.True(ItemDatabase.Get("item.roasted_pine_nuts")?.IsConsumable == true, "roasted pine nuts are food");

        // The loader reads "station" and forces handcraft off.
        RecipeDatabase.LoadFromJson(@"{ ""recipes"": [ { ""id"": ""recipe.x"", ""outputs"": [ { ""item"": ""item.planks"" } ], ""station"": "" workbench "", ""handcraft"": true, ""duration"": 3 } ] }");
        var x = RecipeDatabase.Get("recipe.x");
        Assert.True(x.Station == "workbench" && !x.Handcraft && Math.Abs(x.CraftSeconds - 3) < 1e-9, "station trimmed, not by hand, 3 s");
    }

    // ---------------------------------------------------------------- crafting at stations

    static void CraftAtStation()
    {
        var w = Setup();
        w.Inv.Add(Wood, 3);
        w.Inv.Add(Apple, 2);

        // No station at all.
        w.Authority.Handle(Me, new CraftCommand("recipe.planks_workbench", 1));
        Assert.Equal(0, w.Queue.Count, "refused without a workbench");
        Assert.True(w.Sink.Of<NoticeEvent>(Me).Any(n => n.Text == StationRules.NeedText("workbench") && n.Text.Contains("Werkbank")), "workbench notice");
        w.Authority.Handle(Me, new CraftCommand("recipe.roasted_apple", 1));
        Assert.True(w.Sink.Of<NoticeEvent>(Me).Any(n => n.Text == "Dafür brauchst du ein Lagerfeuer in der Nähe"), "campfire notice");

        // A campfire does not help with workbench recipes; a workbench far away neither.
        Place(w, "building.campfire", 30, 20);
        var far = Place(w, "building.workbench", 10 + 8, 20);
        w.Sink.Clear();
        w.Authority.Handle(Me, new CraftCommand("recipe.planks_workbench", 1));
        Assert.Equal(0, w.Queue.Count, "refused: workbench 8 m away");
        w.Authority.Buildings.Remove(far.Id);

        // A workbench 4 m away (footprint centre (14, 20.5) for origin (13, 20), 2×1): accepted.
        var bench = Place(w, "building.workbench", 13, 20);
        Assert.True(StationRules.Distance(bench, 10, 20) < GameAuthority.StationRange, "bench in range");
        w.Sink.Clear();
        w.Authority.Handle(Me, new CraftCommand("recipe.planks_workbench", 2));
        Assert.Equal(1, w.Queue.Count, "queued near the workbench");
        var job = w.Queue.Current;
        Assert.Near(RecipeDatabase.Get("recipe.planks_workbench").Duration, job.Duration, 1e-6, "speed 1 at the workbench");
        Run(w, job.Duration * 2 + 0.3);
        Assert.Equal(0, w.Queue.Count, "done");
        Assert.Equal(8, w.Inv.Count(Planks), "2 × 4 planks");
        Assert.Equal(1, w.Inv.Count(Wood), "2 wood used");

        // Rotated workbench: footprint 1×2, centre (X + 0.5, Z + 1).
        var rotated = new Building { Def = "building.workbench", X = 0, Z = 0, Rotation = 1 };
        var c = StationRules.Center(rotated, BuildingDatabase.Get("building.workbench"));
        Assert.True(Math.Abs(c.X - 0.5) < 1e-9 && Math.Abs(c.Z - 1) < 1e-9, $"rotated centre ({c.X}, {c.Z})");

        // Moving away: the next station craft is refused (StationRange from the footprint centre).
        w.Authority.UpdatePosition(Me, 14 + GameAuthority.StationRange + 0.5, 20.5, false);
        w.Sink.Clear();
        w.Authority.Handle(Me, new CraftCommand("recipe.planks_workbench", 1));
        Assert.Equal(0, w.Queue.Count, "refused when walked away");
        Assert.True(w.Sink.Of<NoticeEvent>(Me).Any(n => n.Warning && n.Text.Contains("Werkbank")), "notice when too far");

        // Hand recipes still work anywhere.
        w.Authority.Handle(Me, new CraftCommand("recipe.planks", 1));
        Assert.Equal(1, w.Queue.Count, "hand recipe anywhere");
        Assert.True(StationRules.Available(RecipeDatabase.Get("recipe.planks"), null, 0, 0), "hand recipe always available");
    }

    static void PausedAwayFromStation()
    {
        var w = Setup();
        w.Inv.Add(Apple, 3);
        Place(w, "building.campfire", 11, 20);
        w.Authority.Handle(Me, new CraftCommand("recipe.roasted_apple", 2));
        Assert.Equal(1, w.Queue.Count, "queued at the campfire");
        double d = w.Queue.Current.Duration;
        w.Authority.UpdatePosition(Me, 40, 20, false); // walked away
        w.Sink.Clear();
        Run(w, d * 3);
        Assert.Equal(0, w.Inv.Count("item.roasted_apple"), "nothing roasted while away");
        Assert.Equal(3, w.Inv.Count(Apple), "nothing taken while away");
        Assert.Equal(2, w.Queue.Current.Count, "job still there");
        Assert.Equal(1, w.Sink.Of<NoticeEvent>(Me).Count(n => n.Text.Contains("pausiert")), "one pause notice");
        Assert.True(w.Sink.Of<NoticeEvent>(Me).Any(n => n.Text.Contains("kein Lagerfeuer")), "pause text names the campfire");

        w.Authority.UpdatePosition(Me, 10, 20, false); // back
        Run(w, 0.2);
        Assert.Equal(1, w.Inv.Count("item.roasted_apple"), "the due unit finishes at once when back");
        Run(w, d + 0.3);
        Assert.Equal(2, w.Inv.Count("item.roasted_apple"), "second unit after its full time");
        Assert.Equal(1, w.Inv.Count(Apple), "two apples used");
        Assert.Equal(0, w.Queue.Count, "queue empty");
    }

    // ---------------------------------------------------------------- storage

    static void StorageBothWays()
    {
        var w = Setup();
        var chest = Place(w, "building.chest", 11, 20);
        w.Inv.Add(Wood, 30);   // slot 0
        w.Inv.Add(Stone, 5);   // slot 1

        // Whole stack, anywhere.
        w.Authority.Handle(Me, new StorageTransferCommand(chest.Id, true, 0, -1, 0));
        Assert.Equal(0, w.Inv.Count(Wood), "wood left the inventory");
        Assert.Equal(30, StorageCount(w, chest.Id, Wood), "30 wood in the chest");
        Assert.Equal(0, Storage(w, chest.Id)[0].Slot, "into the first slot");

        // Part of a stack into a given slot.
        w.Authority.Handle(Me, new StorageTransferCommand(chest.Id, true, 1, 5, 2));
        Assert.Equal(3, w.Inv.Count(Stone), "3 stone stay");
        Assert.True(Storage(w, chest.Id).Any(s => s.Slot == 5 && s.Item == Stone && s.Count == 2), "2 stone in slot 5");

        // Stacking: more wood tops up the wood stack (stack size 50) and then uses a new slot.
        w.Inv.Add(Wood, 30);
        int woodSlot = Enumerable.Range(0, w.Inv.SlotCount).First(i => w.Inv[i].Item == Wood);
        w.Authority.Handle(Me, new StorageTransferCommand(chest.Id, true, woodSlot, -1, 0));
        var woods = Storage(w, chest.Id).Where(s => s.Item == Wood).OrderBy(s => s.Slot).ToList();
        Assert.True(woods.Count == 2 && woods[0].Count == 50 && woods[1].Count == 10 && woods[1].Slot == 1, "topped up to 50, rest 10 in slot 1: " + string.Join(",", woods.Select(s => $"{s.Slot}:{s.Count}")));

        // Given slot with another item: goes anywhere it fits (stacks onto the stone in slot 5).
        int stoneSlot = Enumerable.Range(0, w.Inv.SlotCount).First(i => w.Inv[i].Item == Stone);
        w.Authority.Handle(Me, new StorageTransferCommand(chest.Id, true, stoneSlot, 0, 1));
        Assert.True(Storage(w, chest.Id).Any(s => s.Slot == 5 && s.Count == 3), "stone stacked in slot 5");

        // Back: part of the wood stack into the inventory, then a whole stack into a given slot.
        w.Authority.Handle(Me, new StorageTransferCommand(chest.Id, false, 0, -1, 20));
        Assert.Equal(20, w.Inv.Count(Wood), "20 wood back");
        Assert.Equal(40, StorageCount(w, chest.Id, Wood), "40 wood left in the chest");
        w.Authority.Handle(Me, new StorageTransferCommand(chest.Id, false, 5, 10, 0));
        Assert.True(w.Inv[10].Item == Stone && w.Inv[10].Count == 3, "stone stack into inventory slot 10");
        Assert.False(Storage(w, chest.Id).Any(s => s.Slot == 5), "slot 5 empty");
        Assert.True(w.Sink.Of<InventorySyncEvent>(Me).Count >= 6, "inventory synced after every transfer");
    }

    static void StoragePartial()
    {
        var w = Setup();
        var chest = Place(w, "building.chest", 11, 20);
        int slots = BuildingDatabase.Get("building.chest").StorageSlots;
        // Fill the chest except 7 wood of space: slots-1 stone stacks and one wood stack of 43.
        var content = new List<SlotData>();
        for (int i = 0; i < slots - 1; i++) content.Add(new SlotData { Slot = i, Item = Stone, Count = 50 });
        content.Add(new SlotData { Slot = slots - 1, Item = Wood, Count = 43 });
        chest.Storage = content;
        w.Inv.Add(Wood, 20);
        w.Sink.Clear();
        w.Authority.Handle(Me, new StorageTransferCommand(chest.Id, true, 0, -1, 0));
        Assert.Equal(50, StorageCount(w, chest.Id, Wood), "7 fit");
        Assert.Equal(13, w.Inv.Count(Wood), "13 stay in the inventory");
        Assert.True(w.Sink.Of<NoticeEvent>(Me).Any(n => n.Text == GameAuthority.TextStorageFull), "chest full notice");

        // Nothing fits any more: refused, nothing changes, no broadcast.
        w.Sink.Clear();
        w.Authority.Handle(Me, new StorageTransferCommand(chest.Id, true, 0, -1, 0));
        Assert.Equal(13, w.Inv.Count(Wood), "unchanged");
        Assert.Equal(0, w.Sink.Broadcasts<BuildingUpsertEvent>().Count, "no upsert when nothing moved");

        // Full inventory: taking back moves only what fits.
        var w2 = Setup();
        var chest2 = Place(w2, "building.chest", 11, 20);
        chest2.Storage = new List<SlotData> { new() { Slot = 3, Item = Wood, Count = 30 } };
        for (int i = 0; i < w2.Inv.SlotCount - 1; i++) w2.Inv.Add(Stone, 50);
        w2.Inv.Add(Wood, 45); // last slot: 5 space
        w2.Authority.Handle(Me, new StorageTransferCommand(chest2.Id, false, 3, -1, 0));
        Assert.Equal(50, w2.Inv.Count(Wood), "5 taken");
        Assert.Equal(25, StorageCount(w2, chest2.Id, Wood), "25 stay in the chest");
        Assert.True(w2.Sink.Of<NoticeEvent>(Me).Any(n => n.Text == GameAuthority.TextInventoryFull), "inventory full notice");
    }

    static void StorageRefusals()
    {
        var w = Setup();
        var chest = Place(w, "building.chest", 11 + 8, 20);
        var bench = Place(w, "building.workbench", 9, 18);
        w.Inv.Add(Wood, 10);

        w.Authority.Handle(Me, new StorageTransferCommand(chest.Id, true, 0, -1, 0));
        Assert.Equal(10, w.Inv.Count(Wood), "out of range: nothing moved");
        Assert.True(w.Sink.Of<NoticeEvent>(Me).Any(n => n.Text == GameAuthority.TextTooFar), "too far notice");

        w.Sink.Clear();
        w.Authority.Handle(Me, new StorageTransferCommand(bench.Id, true, 0, -1, 0));
        Assert.Equal(10, w.Inv.Count(Wood), "workbench: nothing moved");
        Assert.True(bench.Storage == null || bench.Storage.Count == 0, "workbench has no storage");
        Assert.True(w.Sink.Of<NoticeEvent>(Me).Any(n => n.Text == GameAuthority.TextNotStorage), "not a storage notice");

        w.Sink.Clear();
        w.Authority.Handle(Me, new StorageTransferCommand(999, true, 0, -1, 0));
        Assert.True(w.Sink.Of<BuildingRemovedEvent>(Me).Any(e => e.Id == 999), "unknown building: the sender's mirror drops it");

        w.Authority.UpdatePosition(Me, 19.5, 20.5, false);
        w.Sink.Clear();
        w.Authority.Handle(Me, new StorageTransferCommand(chest.Id, true, 7, -1, 0));
        w.Authority.Handle(Me, new StorageTransferCommand(chest.Id, false, 0, -1, 0));
        w.Authority.Handle(Me, new StorageTransferCommand(chest.Id, true, 99, -1, 0));
        Assert.Equal(0, w.Sink.Events.Count, "empty or invalid slots: silently ignored");
        w.Authority.Handle(Other, new StorageTransferCommand(chest.Id, true, 0, -1, 0));
        Assert.Equal(0, w.Sink.Events.Count, "unknown player ignored");
    }

    static void StorageEventsAndSnapshot()
    {
        var w = Setup();
        var otherInv = new Inventory(24);
        w.Authority.AddPlayer(Other, otherInv, 12, 21);
        var chest = Place(w, "building.chest", 11, 20);
        int changed = 0;
        w.Authority.Buildings.Changed += b => changed++;
        w.Inv.Add(Wood, 12);
        w.Sink.Clear();
        w.Authority.Handle(Me, new StorageTransferCommand(chest.Id, true, 0, -1, 5));
        var ups = w.Sink.Broadcasts<BuildingUpsertEvent>();
        Assert.Equal(1, ups.Count, "one broadcast upsert");
        Assert.Equal(Me, ups[0].ByNetId, "by the mover");
        Assert.True(!ReferenceEquals(ups[0].Building, chest) && ups[0].Building.Storage.Single().Count == 5, "a copy with the content");
        Assert.Equal(1, changed, "store raised Changed (host view refreshes)");
        Assert.Equal(0, w.Sink.Of<InventorySyncEvent>(Other).Count, "the other player's inventory is not synced");
        Assert.Equal(1, w.Sink.Of<InventorySyncEvent>(Me).Count, "own inventory synced");

        // The other player takes from the same chest.
        w.Authority.Handle(Other, new StorageTransferCommand(chest.Id, false, 0, -1, 2));
        Assert.Equal(2, otherInv.Count(Wood), "other player took 2");
        Assert.Equal(3, StorageCount(w, chest.Id, Wood), "3 left");

        var snap = w.Authority.Snapshot();
        var sb = snap.Buildings.Single(b => b.Id == chest.Id);
        Assert.True(sb.Storage.Single().Count == 3 && !ReferenceEquals(sb.Storage, chest.Storage), "snapshot carries a copy of the content");

        // Net round trip of command, event and snapshot; the mirror applies the upsert.
        var cmd = NetRoundTrip(new CommandMsg(new StorageTransferCommand(chest.Id, true, 4, -1, 7))).Command as StorageTransferCommand;
        Assert.True(cmd != null && cmd.BuildingId == chest.Id && cmd.IntoStorage && cmd.FromSlot == 4 && cmd.ToSlot == -1 && cmd.Count == 7, "command round trip");
        var ev = NetRoundTrip(new EventMsg(new BuildingUpsertEvent(chest.Clone(), Me))).Event as BuildingUpsertEvent;
        Assert.True(ev?.Building?.Storage?.Single().Count == 3, "event round trip keeps storage");
        var mirror = new ClientMirror(new WorldChanges(4242), new PileStore(), new Inventory(24), Other, _ => { });
        mirror.ApplySnapshot(snap);
        Assert.Equal(3, mirror.Buildings.Get(chest.Id)?.Storage?.Single().Count ?? -1, "mirror snapshot storage");
        int mirrorChanged = 0;
        mirror.Buildings.Changed += b => mirrorChanged++;
        var later = chest.Clone();
        later.Storage[0].Count = 1;
        mirror.Deliver(new BuildingUpsertEvent(later, Me));
        Assert.True(mirrorChanged == 1 && mirror.Buildings.Get(chest.Id).Storage[0].Count == 1, "mirror follows the upsert (Changed)");
    }

    static T NetRoundTrip<T>(T message) where T : NetMessage
    {
        byte[] bytes = NetCodec.Encode(message);
        Assert.True(NetCodec.TryDecode(bytes, out var decoded, out string error), $"{typeof(T).Name} decodes ({error})");
        Assert.True(decoded is T, $"{typeof(T).Name} keeps its type");
        return (T)decoded;
    }
}
