using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>Crafting stations and chest storage (roadmap stages 21–22). Owner: station agent.</summary>
public static class StationTests
{
    const int Me = NetConst.HostNetId, Other = 2;
    const string Wood = "item.wood", Planks = "item.planks", Apple = "item.apple", Stone = "item.stone";

    public static void Register(Action<string, Action> add)
    {
        add("station: recipes.json station recipes load (station set, not by hand, speed 1), roasted food items exist", StationRecipesFile);
        add("station: orders at the station: ingredients move in, work goes on while away, output taken", CraftAtStation);
        add("station: cancel returns held ingredients, orders merge and are limited, full output waits", StationCancelFullAndOrders);
        add("station: station state in snapshot, net round trip, save file, ExtractFrom output, tear-down pile", StationStateTravels);
        add("station: storage transfer into the chest (stacking, ToSlot, Count) and back", StorageBothWays);
        add("station: storage partial fit, full chest, full inventory", StoragePartial);
        add("station: storage refused out of range, not a storage building, unknown building, empty slot", StorageRefusals);
        add("station: 0.49 take all, put the same, put all (keeps provisions), sort; full and out of range", StorageBulkButtons);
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
            Assert.True(BuildingDatabase.All.Any(b => b.Station == r.Station || b.Machine == r.Station), $"{r.Id}: a building provides {r.Station}");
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
        var recipe = RecipeDatabase.Get("recipe.planks_workbench");

        // The hand queue refuses station recipes with a hint to use the station.
        w.Authority.Handle(Me, new CraftCommand(recipe.Id, 1));
        Assert.Equal(0, w.Queue.Count, "hand queue refuses a workbench recipe");
        Assert.True(w.Sink.Of<NoticeEvent>(Me).Any(n => n.Text == GameAuthority.UseStationText(recipe) && n.Text.Contains("Werkbank")), "use the workbench notice");
        w.Authority.Handle(Me, new CraftCommand("recipe.roasted_apple", 1));
        Assert.True(w.Sink.Of<NoticeEvent>(Me).Any(n => n.Text.Contains("am Lagerfeuer")), "campfire notice");

        // Far away, not a station, wrong station.
        var far = Place(w, "building.workbench", 10 + 8, 20);
        var chest = Place(w, "building.chest", 9, 21);
        var fire = Place(w, "building.campfire", 9, 19);
        w.Sink.Clear();
        w.Authority.Handle(Me, new StationCraftCommand(far.Id, recipe.Id, 1));
        Assert.True(w.Sink.Of<NoticeEvent>(Me).Any(n => n.Text == GameAuthority.TextTooFar), "too far");
        w.Authority.Handle(Me, new StationCraftCommand(chest.Id, recipe.Id, 1));
        Assert.True(w.Sink.Of<NoticeEvent>(Me).Any(n => n.Text == GameAuthority.TextNotStation), "a chest is no station");
        w.Authority.Handle(Me, new StationCraftCommand(fire.Id, recipe.Id, 1));
        Assert.Equal(3, w.Inv.Count(Wood), "nothing taken for refused orders");
        Assert.True(fire.Crafting == null || fire.Crafting.Orders.Count == 0, "campfire does not take workbench recipes");
        w.Authority.Buildings.Remove(far.Id);

        // A workbench 4 m away (footprint centre (14, 20.5)): the order takes the ingredients at once.
        var bench = Place(w, "building.workbench", 13, 20);
        Assert.True(StationRules.Distance(bench, 10, 20) < GameAuthority.StationRange, "bench in range");
        w.Sink.Clear();
        w.Authority.Handle(Me, new StationCraftCommand(bench.Id, recipe.Id, 2));
        Assert.Equal(1, w.Inv.Count(Wood), "2 wood moved into the workbench");
        Assert.True(bench.Crafting?.Orders.Count == 1 && bench.Crafting.Orders[0].Count == 2, "one order of 2");
        Assert.Equal(2, StationCraftRules.HeldIngredients(bench.Crafting).GetValueOrDefault(Wood), "the bench holds 2 wood");
        Assert.True(w.Sink.Broadcasts<BuildingUpsertEvent>().Any(e => e.Building.Id == bench.Id && e.Building.Crafting?.Orders.Count == 1), "order broadcast");
        Assert.Equal(1, w.Sink.Of<InventorySyncEvent>(Me).Count, "inventory synced");
        Assert.Equal(0, w.Queue.Count, "the hand queue stays empty");

        // The bench works on while the player is away; speed 1 (Duration × 1).
        w.Authority.UpdatePosition(Me, 40, 20, false);
        Run(w, recipe.Duration * 0.5);
        Assert.Equal(0, StationCraftRules.OutputCount(bench.Crafting, Planks), "half way: nothing yet");
        Assert.True(bench.Crafting.Working && bench.Crafting.Progress > 0, "working");
        Run(w, recipe.Duration * 1.5 + 0.3);
        Assert.Equal(8, StationCraftRules.OutputCount(bench.Crafting, Planks), "2 × 4 planks in the output");
        Assert.Equal(0, bench.Crafting.Orders.Count, "orders done");
        Assert.Equal(2, bench.Crafting.Produced, "2 units");
        Assert.Equal(StationCraftRules.StatusIdle, bench.Crafting.Status, "idle again");
        Assert.Equal(0, w.Inv.Count(Planks), "nothing in the inventory yet");
        Assert.True(w.Sink.Broadcasts<BuildingUpsertEvent>().Any(e => e.Building.Id == bench.Id && StationCraftRules.OutputCount(e.Building.Crafting, Planks) == 8), "output broadcast");

        // Taking needs reach; part of the stack, then the rest.
        int slot = bench.Crafting.Output.First(d => d.Item == Planks).Slot;
        w.Sink.Clear();
        w.Authority.Handle(Me, new StationTakeCommand(bench.Id, slot, -1, 3));
        Assert.Equal(0, w.Inv.Count(Planks), "too far to take");
        w.Authority.UpdatePosition(Me, 10, 20, false);
        w.Authority.Handle(Me, new StationTakeCommand(bench.Id, slot, -1, 3));
        Assert.Equal(3, w.Inv.Count(Planks), "took 3");
        w.Authority.Handle(Me, new StationTakeCommand(bench.Id, slot, -1, 0));
        Assert.Equal(8, w.Inv.Count(Planks), "took the rest");
        Assert.Equal(0, StationCraftRules.OutputCount(bench.Crafting, Planks), "output empty");
        w.Sink.Clear();
        w.Authority.Handle(Me, new StationTakeCommand(bench.Id, slot, -1, 0));
        Assert.True(w.Sink.Of<NoticeEvent>(Me).Any(n => n.Text == GameAuthority.TextStationOutputEmpty), "empty slot notice");

        // More units than the inventory holds: clamped; none at all: refused with the missing items.
        w.Authority.Handle(Me, new StationCraftCommand(bench.Id, recipe.Id, 5));
        Assert.True(bench.Crafting.Orders.Count == 1 && bench.Crafting.Orders[0].Count == 1 && w.Inv.Count(Wood) == 0, "clamped to 1");
        w.Sink.Clear();
        w.Authority.Handle(Me, new StationCraftCommand(bench.Id, recipe.Id, 1));
        Assert.True(w.Sink.Of<NoticeEvent>(Me).Any(n => n.Text.StartsWith(GameAuthority.TextCraftMissing) && n.Text.Contains("Holz")), "missing notice");
        Assert.Equal(1, bench.Crafting.Orders[0].Count, "nothing added");

        // Hand recipes still work anywhere.
        w.Inv.Add(Wood, 1);
        w.Authority.Handle(Me, new CraftCommand("recipe.planks", 1));
        Assert.Equal(1, w.Queue.Count, "hand recipe anywhere");
        Assert.True(StationRules.Available(RecipeDatabase.Get("recipe.planks"), null, 0, 0), "hand recipe always available");
    }

    static void StationCancelFullAndOrders()
    {
        var w = Setup();
        w.Inv.Add(Apple, 3);
        w.Inv.Add("item.pine_nuts", 8);
        var fire = Place(w, "building.campfire", 11, 20);
        var roast = RecipeDatabase.Get("recipe.roasted_apple");
        w.Authority.Handle(Me, new StationCraftCommand(fire.Id, roast.Id, 3));
        Assert.Equal(0, w.Inv.Count(Apple), "3 apples at the fire");
        Run(w, roast.CraftSeconds * 1.5);
        Assert.Equal(1, StationCraftRules.OutputCount(fire.Crafting, "item.roasted_apple"), "one roasted");
        // Cancel the running order: the 2 held apples come back, the roasted one stays in the output.
        w.Authority.Handle(Me, new StationCancelCommand(fire.Id, 0));
        Assert.Equal(2, w.Inv.Count(Apple), "2 apples back");
        Assert.True(fire.Crafting.Orders.Count == 0 && fire.Crafting.Progress == 0 && !fire.Crafting.Working, "nothing left to do");
        Run(w, roast.CraftSeconds + 0.5);
        Assert.Equal(1, StationCraftRules.OutputCount(fire.Crafting, "item.roasted_apple"), "nothing more roasted");

        // Same recipe merges; different recipes queue up to MaxOrders; cancel all returns everything.
        w.Authority.Handle(Me, new StationCraftCommand(fire.Id, roast.Id, 1));
        w.Authority.Handle(Me, new StationCraftCommand(fire.Id, roast.Id, 1));
        Assert.True(fire.Crafting.Orders.Count == 1 && fire.Crafting.Orders[0].Count == 2, "merged into one order of 2");
        for (int i = 0; i < 4; i++) w.Authority.Handle(Me, new StationCraftCommand(fire.Id, "recipe.roasted_pine_nuts", 1));
        Assert.Equal(2, fire.Crafting.Orders.Count, "pine nuts merged into one order");
        Assert.Equal(0, w.Inv.Count("item.pine_nuts"), "8 pine nuts at the fire");
        w.Authority.Handle(Me, new StationCancelCommand(fire.Id, 1));
        Assert.Equal(8, w.Inv.Count("item.pine_nuts"), "pine nuts back (second order)");
        w.Authority.Handle(Me, new StationCancelCommand(fire.Id, -1));
        Assert.True(w.Inv.Count(Apple) == 2 && fire.Crafting.Orders.Count == 0, "cancel all returns the apples");
        var ups = 0;
        for (int i = 0; i < StationCraftRules.MaxOrders + 1; i++)
        {
            string id = i % 2 == 0 ? roast.Id : "recipe.roasted_pine_nuts";
            w.Inv.Add(Apple, 1);
            w.Inv.Add("item.pine_nuts", 2);
            w.Sink.Clear();
            w.Authority.Handle(Me, new StationCraftCommand(fire.Id, id, 1));
            ups += w.Sink.Broadcasts<BuildingUpsertEvent>().Count;
        }
        Assert.Equal(StationCraftRules.MaxOrders, fire.Crafting.Orders.Count, "at most MaxOrders orders");
        Assert.Equal(StationCraftRules.MaxOrders, ups, "the last order refused");
        Assert.True(w.Sink.Of<NoticeEvent>(Me).Any(n => n.Text.StartsWith(GameAuthority.TextStationOrdersFull)), "orders full notice");
        w.Authority.Handle(Me, new StationCancelCommand(fire.Id, -1));

        // Output full: the station waits, taking frees it.
        var full = Enumerable.Range(0, StationCraftRules.OutputSlots).Select(i => new SlotData { Slot = i, Item = Stone, Count = ItemDatabase.StackSizeOf(Stone) }).ToList();
        fire.Crafting.Output = full;
        w.Authority.Handle(Me, new StationCraftCommand(fire.Id, roast.Id, 1));
        Run(w, roast.CraftSeconds + 1);
        Assert.Equal(StationCraftRules.StatusOutputFull, fire.Crafting.Status, "output full status");
        Assert.True(!fire.Crafting.Working && fire.Crafting.Orders.Count == 1, "waits with the order");
        w.Authority.Handle(Me, new StationTakeCommand(fire.Id, 2, -1, 0));
        Run(w, roast.CraftSeconds + 0.3);
        Assert.True(fire.Crafting.Orders.Count == 0 && StationCraftRules.OutputCount(fire.Crafting, "item.roasted_apple") >= 1, "goes on after taking");
    }

    static void StationStateTravels()
    {
        var w = Setup();
        w.Inv.Add(Wood, 3);
        var bench = Place(w, "building.workbench", 13, 20);
        var recipe = RecipeDatabase.Get("recipe.planks_workbench");
        w.Authority.Handle(Me, new StationCraftCommand(bench.Id, recipe.Id, 3));
        Run(w, recipe.CraftSeconds + 0.3);
        Assert.True(bench.Crafting.Orders[0].Count == 2 && StationCraftRules.OutputCount(bench.Crafting, Planks) == 4, "1 done, 2 open");

        // Snapshot, clone, net round trip, mirror.
        var snap = w.Authority.Snapshot();
        var sb = snap.Buildings.Single(b => b.Id == bench.Id);
        Assert.True(sb.Crafting != null && !ReferenceEquals(sb.Crafting, bench.Crafting) && sb.Crafting.Orders[0].Count == 2, "snapshot copy");
        var cmd = NetRoundTrip(new CommandMsg(new StationCraftCommand(bench.Id, recipe.Id, 7))).Command as StationCraftCommand;
        Assert.True(cmd != null && cmd.BuildingId == bench.Id && cmd.RecipeId == recipe.Id && cmd.Count == 7, "craft command round trip");
        Assert.True(NetRoundTrip(new CommandMsg(new StationCancelCommand(bench.Id, -1))).Command is StationCancelCommand { Index: -1 }, "cancel round trip");
        Assert.True(NetRoundTrip(new CommandMsg(new StationTakeCommand(bench.Id, 2, 5, 3))).Command is StationTakeCommand { FromSlot: 2, ToSlot: 5, Count: 3 }, "take round trip");
        var ev = NetRoundTrip(new EventMsg(new BuildingUpsertEvent(bench.Clone(), Me))).Event as BuildingUpsertEvent;
        Assert.True(ev?.Building?.Crafting?.Orders[0].Count == 2 && StationCraftRules.OutputCount(ev.Building.Crafting, Planks) == 4, "event round trip keeps the station");
        var mirror = new ClientMirror(new WorldChanges(4242), new PileStore(), new Inventory(24), Other, _ => { });
        mirror.ApplySnapshot(snap);
        Assert.Equal(4, StationCraftRules.OutputCount(mirror.Buildings.Get(bench.Id)?.Crafting, Planks), "mirror sees the output");

        // Saved and loaded with the buildings.
        string folder = Path.Combine(Path.GetTempPath(), "gw_station_" + Guid.NewGuid().ToString("N"));
        try
        {
            w.Authority.Buildings.Save(folder);
            var store = new BuildingStore();
            store.Load(folder);
            var lb = store.Get(bench.Id);
            Assert.True(store.LastError == null && lb?.Crafting?.Orders[0].Count == 2 && StationCraftRules.OutputCount(lb.Crafting, Planks) == 4, "saved and loaded");
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }

        // ExtractFrom (carriers, machines) takes from the output.
        var taken = w.Authority.ExtractFrom(bench, null, 3);
        Assert.True(taken.Item == Planks && taken.Count == 3 && StationCraftRules.OutputCount(bench.Crafting, Planks) == 1, "ExtractFrom the output");

        // Tearing down drops the held ingredients and the output as a pile.
        w.Authority.Handle(Me, new RemoveBuildingCommand(bench.Id));
        Assert.True(w.Authority.Buildings.Get(bench.Id) == null, "bench gone");
        int PileCount(string item) => w.Authority.Piles.All.SelectMany(pl => pl.Items).Where(i => i.Item == item).Sum(i => i.Count);
        Assert.True(PileCount(Wood) == 2 && PileCount(Planks) >= 1, $"pile with 2 wood and the plank (wood {PileCount(Wood)}, planks {PileCount(Planks)})");
    }

    // ---------------------------------------------------------------- storage

    static void StorageBulkButtons()
    {
        var w = Setup();
        var chest = Place(w, "building.chest", 11, 20);
        w.Inv.Add(Wood, 30);
        w.Inv.Add(Stone, 5);
        w.Inv.Add(Apple, 10);
        void Do(StorageBulk a, bool keep = true) => w.Authority.Handle(Me, new StorageBulkCommand(chest.Id, a, keep));
        Do(StorageBulk.PutSame);
        Assert.Equal(30, w.Inv.Count(Wood), "nothing of it in the chest yet");
        Assert.True(w.Sink.Of<NoticeEvent>(Me).Any(n => n.Warning), "and the player is told");
        Do(StorageBulk.PutAll);
        Assert.Equal(0, w.Inv.Count(Wood) + w.Inv.Count(Stone), "materials put in");
        Assert.Equal(10, w.Inv.Count(Apple), "provisions stay");
        w.Inv.Add(Wood, 7);
        w.Inv.Add(Planks, 3);
        Do(StorageBulk.PutSame);
        Assert.Equal(37, StorageCount(w, chest.Id, Wood), "wood joins the wood");
        Assert.Equal(3, w.Inv.Count(Planks), "planks were not there: they stay");
        Do(StorageBulk.PutAll, false);
        Assert.Equal(10, StorageCount(w, chest.Id, Apple), "without the setting the provisions go too");
        w.Authority.Handle(Me, new StorageTransferCommand(chest.Id, false, 0, -1, 0)); // a hole in the first slot
        Do(StorageBulk.Sort);
        var slots = Storage(w, chest.Id).Select(s => s.Slot).OrderBy(i => i).ToList();
        Assert.True(slots.Select((s, i) => s == i).All(x => x), "sorted without holes");
        int before = Storage(w, chest.Id).Sum(s => s.Count) + Enumerable.Range(0, w.Inv.SlotCount).Sum(i => w.Inv[i].Count);
        Do(StorageBulk.TakeAll);
        Assert.Equal(0, Storage(w, chest.Id).Sum(s => s.Count), "all taken");
        Assert.Equal(before, Enumerable.Range(0, w.Inv.SlotCount).Sum(i => w.Inv[i].Count), "nothing lost");
        // Full inventory: the rest stays inside, with a notice.
        chest.Storage = new List<SlotData> { new() { Slot = 0, Item = Stone, Count = 50 }, new() { Slot = 1, Item = Stone, Count = 50 } };
        w.Inv.LoadData(new List<SlotData>());
        w.Inv.Add(Wood, 23 * 50);
        w.Sink.Clear();
        Do(StorageBulk.TakeAll);
        Assert.Equal(100, StorageCount(w, chest.Id, Stone) + w.Inv.Count(Stone), "nothing lost");
        Assert.True(StorageCount(w, chest.Id, Stone) > 0 && w.Sink.Of<NoticeEvent>(Me).Any(n => n.Text == GameAuthority.TextInventoryFull), "full inventory said");
        w.Authority.UpdatePosition(Me, 80, 20, false);
        int inside = StorageCount(w, chest.Id, Stone);
        Do(StorageBulk.TakeAll);
        Assert.Equal(inside, StorageCount(w, chest.Id, Stone), "out of range refused");
    }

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
