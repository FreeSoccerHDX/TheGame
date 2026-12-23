using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>0.13 tool durability: inventory wear and breaking, the hero's strikes, worker tool slots, wear, fetching from the stockpile.</summary>
public static class ToolTests
{
    const int Seed = 4242;
    const int Me = NetConst.HostNetId;
    const string Axe = "item.stone_axe";
    const string Pick = "item.stone_pickaxe";
    const string FlintAxe = "item.flint_axe";

    public static void Register(Action<string, Action> add)
    {
        add("tools: durability data (tools wear, stack size 1), wear/break in the inventory, sort and save keep the wear", InventoryWear);
        add("tools: old slot data without wear loads as new; piles and chests keep the wear", OldDataPilesChests);
        add("tools: the hero's tool wears per strike and breaks with a notice", HeroToolBreaks);
        add("tools: workers carry the stone kit; tool slots survive JSON (save, snapshot, upsert) compactly", UnitToolData);
        add("tools: a worker's axe wears per harvested unit; without an axe it chops at 40 %", WorkerWearAndSpeed);
        add("tools: a broken axe: the worker fetches one from the stockpile, then works on", WorkerFetchesTool);
        add("tools: coarse simulation wears the tool by the batched strikes", CoarseWear);
        add("tools: 'Alles einlagern' stores unused spare tools, the hero keeps his best", DepositSpareTools);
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

    sealed class CaptureSink : IEventSink
    {
        public readonly List<GameEvent> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add(e);
        public void Broadcast(GameEvent e) => Events.Add(e);
    }

    sealed class World
    {
        public WorldChanges Changes;
        public PileStore Piles;
        public FakeNodes Nodes;
        public GameAuthority A;
        public CaptureSink Sink;
        public Inventory Inv;
        public List<(int Team, string Item, int Count)> Deposits = new();
    }

    static World Setup(double playerX = 0)
    {
        var w = new World { Changes = new WorldChanges(Seed) { Now = 1000 }, Piles = new PileStore(), Nodes = new FakeNodes(), Sink = new CaptureSink(), Inv = new Inventory(8) };
        w.A = new GameAuthority(w.Changes, w.Piles, w.Nodes) { Sink = w.Sink, Events = new EventBus() };
        w.A.AddPlayer(Me, w.Inv, playerX, 0);
        return w;
    }

    static ResourceId AddTree(World w, long gx, long gz, double x, double z, int units = 5)
    {
        var id = new ResourceId(ResourceKind.Tree, gx, gz);
        w.Nodes.Map[id] = new NodeFacts(ResourceDatabase.Get(ResourceDatabase.BroadleafTree), x, z, 1f, units, 0f, 0.3f);
        return id;
    }

    static Building AddChest(World w, int x, int z) => w.A.Buildings.Add(new Building { Def = "building.chest", X = x, Z = z });

    static void UseChestAsDropOff(World w, Building chest)
    {
        w.A.DropOffOverride = b => b.Id == chest.Id;
        w.A.DepositOverride = (team, item, count) =>
        {
            w.Deposits.Add((team, item, count));
            return count;
        };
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

    // ---------------------------------------------------------------- tests

    static void InventoryWear()
    {
        var axe = ItemDatabase.Get(Axe);
        Assert.True(axe.Wears && axe.Durability == 150 && axe.StackSize == 1, "stone axe lasts 150 strikes");
        Assert.True(ItemDatabase.Get(FlintAxe).Durability > axe.Durability, "flint lasts longer");
        Assert.True(ItemDatabase.All.Where(d => d.IsTool).All(d => d.Wears && d.StackSize == 1), "every tool wears out and stacks to 1");
        Assert.False(ItemDatabase.Get("item.wood").Wears, "wood does not wear");
        ItemDatabase.LoadFromJson("{\"items\":[{\"id\":\"x.t\",\"category\":\"tool\",\"toolClass\":\"axe\",\"stackSize\":5,\"durability\":10},{\"id\":\"x.u\",\"durability\":-3}]}");
        Assert.Equal(1, ItemDatabase.Get("x.t").StackSize, "durable items stack to 1");
        Assert.Equal(0, ItemDatabase.Get("x.u").Durability, "negative durability → 0");
        Program.LoadRealData();

        var inv = new Inventory(6);
        inv.Add("item.wood", 5);
        inv.Add(Axe, 2);
        int slot = inv.BestToolSlot("axe");
        Assert.Equal(1, slot, "best axe slot");
        int changes = 0;
        inv.Changed += () => changes++;
        Assert.True(inv.WearSlot(slot, 3, out string broken) && broken == null, "wears");
        Assert.Equal(3, inv[slot].Wear, "wear 3");
        Assert.Equal(147, ToolWear.Left(Axe, inv[slot].Wear), "147 left");
        Assert.Equal(1, changes, "one change event");
        Assert.False(inv.WearSlot(0, 1, out _), "wood does not wear");
        // Sort: the used axe keeps its wear and its own slot.
        inv.Sort();
        Assert.True(Enumerable.Range(0, 6).Count(i => inv[i].Item == Axe) == 2, "two axes after sort");
        Assert.True(Enumerable.Range(0, 6).Any(i => inv[i].Item == Axe && inv[i].Wear == 3), "used axe keeps its wear after sort");
        Assert.True(Enumerable.Range(0, 6).Any(i => inv[i].Item == Axe && inv[i].Wear == 0), "new axe stays new");
        // Save form.
        var back = new Inventory(6);
        back.LoadData(JsonSerializer.Deserialize<List<SlotData>>(JsonSerializer.Serialize(inv.ToData(), GameJson.Write), GameJson.Read));
        Assert.True(Enumerable.Range(0, 6).All(i => back[i] == inv[i]), "JSON round trip keeps wear");
        Assert.False(JsonSerializer.Serialize(new SlotData { Item = "item.wood", Count = 3 }, GameJson.Write).Contains("wear"), "no wear field for unused items");
        // Break.
        int used = Enumerable.Range(0, 6).First(i => inv[i].Item == Axe && inv[i].Wear == 3);
        Assert.True(inv.WearSlot(used, 146, out broken) && broken == null, "one left");
        Assert.Equal(1, ToolWear.Left(Axe, inv[used].Wear), "1 left");
        Assert.True(inv.WearSlot(used, 1, out broken) && broken == Axe, "breaks");
        Assert.True(inv[used].IsEmpty, "slot empty after breaking");
        Assert.Equal("Steinaxt ist zerbrochen", ToolWear.BrokenText(Axe), "notice text");
    }

    static void OldDataPilesChests()
    {
        var old = JsonSerializer.Deserialize<List<SlotData>>("[{\"slot\":0,\"item\":\"item.stone_axe\",\"count\":1}]", GameJson.Read);
        var inv = new Inventory(4);
        inv.LoadData(old);
        Assert.True(inv[0].Item == Axe && inv[0].Wear == 0, "old save: a new axe");

        // A used tool dropped on a pile and picked up again keeps its wear.
        inv.WearSlot(0, 20, out _);
        var piles = new PileStore();
        var pile = piles.Drop(0, 0, new[] { inv.TakeSlot(0), new ItemStack(Axe, 1) });
        Assert.Equal(2, pile.Items.Count, "used and new axe stay apart on the pile");
        Assert.True(pile.Clone().Items.Any(e => e.Wear == 20), "clone keeps the wear");
        var moved = piles.TakeInto(pile, inv);
        Assert.True(Enumerable.Range(0, 4).Any(i => inv[i].Item == Axe && inv[i].Wear == 20), "picked up with its wear");
        Assert.Equal(2, inv.Count(Axe), "both axes picked up");

        // Chest transfer keeps the wear.
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        var w = Setup();
        w.Inv.LoadData(new[] { new SlotData { Slot = 0, Item = Axe, Count = 1, Wear = 42 } });
        var chest = AddChest(w, 1, 0);
        chest.Storage = new List<SlotData>();
        w.A.Handle(Me, new StorageTransferCommand(chest.Id, true, 0, -1, 0));
        Assert.True(chest.Storage.Any(s => s.Item == Axe && s.Wear == 42), "the chest holds the used axe with its wear");
        Assert.True(chest.Clone().Storage.Any(s => s.Wear == 42), "building clone keeps the wear");
        w.A.Handle(Me, new StorageTransferCommand(chest.Id, false, chest.Storage.First(s => s.Item == Axe).Slot, 3, 0));
        Assert.True(w.Inv[3].Item == Axe && w.Inv[3].Wear == 42 || w.Inv.Gear(GearRules.Axe) is { Item: Axe, Wear: 42 }, "back with the hero with its wear (0.34: into the empty axe slot)");
    }

    static void HeroToolBreaks()
    {
        var w = Setup();
        var tree = AddTree(w, 1, 0, 1.5, 0, units: 400);
        w.Inv.Add(Axe, 1);
        string brokeItem = null;
        w.A.HeroToolBroke += (_, item) => brokeItem = item;
        for (int i = 0; i < 10; i++)
        {
            w.Changes.Now += 2;
            w.A.Handle(Me, new StrikeNodeCommand(tree));
        }
        Assert.True(w.Inv.Gear(GearRules.Axe).Item == Axe && w.Inv.Count(Axe) == 0, "0.34: the axe went into its gear slot");
        Assert.Equal(10, w.Inv.Gear(GearRules.Axe).Wear, "one wear per strike");
        var sync = w.Sink.Events.OfType<InventorySyncEvent>().Last();
        Assert.True(sync.Gear != null && sync.Gear.Any(s => s.Item == Axe && s.Wear == 10), "the client hears the wear");
        for (int i = 0; i < 140; i++)
        {
            w.Changes.Now += 2;
            w.A.Handle(Me, new StrikeNodeCommand(tree));
        }
        Assert.Equal(Axe, brokeItem, "the axe broke after 150 strikes");
        Assert.True(w.Inv.Count(Axe) == 0 && w.Inv.Gear(GearRules.Axe).IsEmpty, "axe gone");
        Assert.True(w.Sink.Events.OfType<NoticeEvent>().Any(n => n.Text == "Steinaxt ist zerbrochen"), "notice sent");
        var last = w.Sink.Events.OfType<InventorySyncEvent>().Last();
        Assert.False(last.Slots.Any(s => s.Item == Axe) || (last.Gear?.Any(s => s.Item == Axe) ?? false), "client inventory without the axe");
        w.Sink.Events.Clear();
        w.Changes.Now += 2;
        w.A.Handle(Me, new StrikeNodeCommand(tree));
        Assert.True(w.Sink.Events.OfType<WorkStoppedEvent>().Any(e => e.Reason == GameAuthority.NeedsToolText("axe")), "no axe: work stops");
    }

    static void UnitToolData()
    {
        var w = Setup();
        long id = w.A.SpawnWorker(1, 0, 0);
        var u = w.A.Units.Get(id);
        Assert.True(u.Tool0 == Axe && u.Tool1 == Pick && u.Wear0 == 0 && u.Wear1 == 0, "a new worker carries the stone kit");
        string json = JsonSerializer.Serialize(u, GameJson.Write);
        Assert.False(json.Contains("tools"), "the unused kit costs nothing in the snapshot");
        u.SetTool(0, Axe, 17);
        u.SetTool(1, null, 0);
        json = JsonSerializer.Serialize(u, GameJson.Write);
        var back = JsonSerializer.Deserialize<Unit>(json, GameJson.Read);
        Assert.True(back.Tool0 == Axe && back.Wear0 == 17 && back.Tool1 == null && back.Wear1 == 0, $"tools round trip ({json})");
        var old = JsonSerializer.Deserialize<Unit>("{\"id\":5,\"team\":1,\"x\":1,\"z\":2}", GameJson.Read);
        Assert.True(old.Tool0 == Axe && old.Tool1 == Pick, "units of older saves get the stone kit");
        var copy = new Unit();
        copy.CopyFrom(back);
        Assert.True(copy.Tool0 == Axe && copy.Wear0 == 17 && copy.Tool1 == null, "CopyFrom takes the tools");
        // Save file.
        string folder = Path.Combine(Program.TempRoot, "tool_units");
        w.A.Units.Save(folder);
        var store = new UnitStore();
        store.Load(folder);
        Assert.True(store.Get(id).Wear0 == 17 && store.Get(id).Tool1 == null, "units.json keeps the tool slots");
        // Client mirror through the event codec.
        var mirror = new ClientMirror(new WorldChanges(Seed), new PileStore(), new Inventory(8), 2, _ => { });
        mirror.ApplySnapshot(w.A.Snapshot());
        Assert.True(mirror.Units.Get(id).Wear0 == 17 && mirror.Units.Get(id).Tool1 == null, "snapshot carries the tool slots");
        Assert.True(NetCodec.TryDecode(NetCodec.Encode(new EventMsg(new UnitUpsertEvent(u.Clone()))), out var msg, out string err), err);
        Assert.Equal(17, ((UnitUpsertEvent)((EventMsg)msg).Event).Unit.Wear0, "upsert carries the wear");
        Assert.True(UnitRules.JobText(new Unit { Order = UnitOrder.Gather, GatherKind = ResourceKind.Rock, Tool1 = null }).Contains("ohne Spitzhacke"), "panel says: no pickaxe");
        Assert.Equal(UnitRules.TextFetching, UnitRules.JobText(new Unit { Order = UnitOrder.Gather, Fetching = true }), "panel says: fetching");
        Assert.True(UnitRules.CarryInSlot(0, 7, 10) == 5 && UnitRules.CarryInSlot(1, 7, 10) == 2, "the load fills the carry slots in turn");
        Assert.True(UnitRules.ToolFor(new Unit { Order = UnitOrder.Gather, Tool0 = null }) == null, "bare hands without an axe");
    }

    /// <summary>Harvested units of a worker chopping for <paramref name="seconds"/> (with or without its axe).</summary>
    static (int Taken, Unit U) Chop(bool withAxe, double seconds)
    {
        var w = Setup();
        var tree = AddTree(w, 2, 0, 3, 0, units: 400);
        var chest = AddChest(w, -3, 0);
        UseChestAsDropOff(w, chest);
        long id = w.A.SpawnWorker(1, 1.5, 1);
        var u = w.A.Units.Get(id);
        if (!withAxe) u.SetTool(0, null, 0);
        w.A.OrderUnits(Me, new UnitOrderCommand(new List<long> { id }, UnitOrder.Gather, 3, 0, tree));
        Run(w, seconds);
        return ((int)Math.Round(400 - w.Changes.UnitsLeft(tree, 400, 0)), u);
    }

    static void WorkerWearAndSpeed()
    {
        var (with, u) = Chop(true, 30);
        Assert.True(with > 5, $"chopped with the axe ({with})");
        Assert.Equal(with, u.Wear0, "the axe wore by one per harvested unit");
        Assert.Equal(0, u.Wear1, "the pickaxe stays new");
        var (without, u2) = Chop(false, 30);
        Assert.True(u2.Tool0 == null && u2.Wear0 == 0, "still no axe (stockpile empty)");
        double ratio = without / (double)with;
        Assert.True(ratio > 0.25 && ratio < 0.6, $"bare hands ≈ 40 % ({without} / {with} = {ratio:0.00})");
        Assert.True(UnitRules.JobText(u2).Contains("ohne Axt") || u2.Delivering, $"panel text: {UnitRules.JobText(u2)}");
    }

    static void WorkerFetchesTool()
    {
        var w = Setup();
        var tree = AddTree(w, 2, 0, 8, 0, units: 400);
        var chest = AddChest(w, -3, 0);
        UseChestAsDropOff(w, chest);
        w.A.Village.Add(1, FlintAxe, 1);
        long id = w.A.SpawnWorker(1, 6, 1);
        var u = w.A.Units.Get(id);
        u.SetTool(0, Axe, 148); // two strikes left
        string broke = null, taken = null;
        bool sawFetching = false;
        w.A.UnitToolBroke += (_, item) => broke = item;
        w.A.UnitToolTaken += (_, item) => taken = item;
        w.A.OrderUnits(Me, new UnitOrderCommand(new List<long> { id }, UnitOrder.Gather, 8, 0, tree));
        Run(w, 60, () =>
        {
            sawFetching |= u.Fetching;
            return taken != null && u.Activity == UnitActivity.Work;
        });
        Assert.Equal(Axe, broke, "the stone axe broke");
        Assert.True(sawFetching, "the worker went for a new tool");
        Assert.Equal(FlintAxe, taken, "took the flint axe from the stockpile");
        Assert.True(u.Tool0 == FlintAxe && !u.Fetching, "the flint axe is in its slot");
        Assert.Equal(0, w.A.Village.Count(1, FlintAxe), "stockpile without the axe");
        Assert.True(w.Sink.Events.OfType<VillageEvent>().Any(e => e.Items != null && e.Items.TryGetValue(FlintAxe, out int n) && n == 0), "stockpile change sent");
        Assert.True(w.Sink.Events.OfType<UnitUpsertEvent>().Any(e => e.Unit.Id == id && e.Unit.Fetching), "clients see the fetching");
        Assert.True(w.Sink.Events.OfType<UnitUpsertEvent>().Any(e => e.Unit.Id == id && e.Unit.Tool0 == FlintAxe), "clients see the new axe");
        Assert.Equal(UnitOrder.Gather, u.Order, "back to gathering");
        int before = u.Wear0;
        Run(w, 10);
        Assert.True(u.Wear0 > before, "the new axe wears");

        // At the drop-off a gatherer without a tool takes one with the unload.
        var w2 = Setup();
        var tree2 = AddTree(w2, 2, 0, 3, 0, units: 400);
        var chest2 = AddChest(w2, -3, 0);
        UseChestAsDropOff(w2, chest2);
        long id2 = w2.A.SpawnWorker(1, 1.5, 1);
        var u2 = w2.A.Units.Get(id2);
        u2.SetTool(0, null, 0);
        w2.A.OrderUnits(Me, new UnitOrderCommand(new List<long> { id2 }, UnitOrder.Gather, 3, 0, tree2));
        Run(w2, 2);
        w2.A.Village.Add(1, Axe, 1); // arrives later: the worker finds it on its next stockpile check or delivery
        Run(w2, 60, () => u2.Tool0 != null);
        Assert.Equal(Axe, u2.Tool0, "a gatherer without an axe gets one from the stockpile");
    }

    static void CoarseWear()
    {
        var w = Setup();
        const double X = 2000;
        var t1 = AddTree(w, (long)((X + 8) / ResourceId.TreeGrid), 0, X + 8, 0, units: 5);
        AddTree(w, (long)((X + 12) / ResourceId.TreeGrid), 0, X + 12, 1, units: 5);
        var chest = AddChest(w, (int)X - 3, 0);
        UseChestAsDropOff(w, chest);
        long id = w.A.SpawnWorker(1, X, 2);
        var u = w.A.Units.Get(id);
        w.A.OrderUnits(Me, new UnitOrderCommand(new List<long> { id }, UnitOrder.Gather, X + 8, 0, t1));
        Run(w, 240, () => w.Deposits.Count >= 2);
        Assert.True(w.A.UnitStats.CoarseUnits == 1, "coarse simulation");
        Assert.True(w.Changes.IsDepleted(t1), "first tree felled");
        Assert.True(u.Wear0 >= 5, $"the axe wore by the batched strikes ({u.Wear0})");
    }

    static void DepositSpareTools()
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        var w = Setup();
        w.A.GroundAt = (x, z) => 2f;
        var tc = w.A.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = 2, Z = 2, Team = 1 });
        w.Inv.Add(Axe, 2);
        w.Inv.Add(FlintAxe, 1);
        w.Inv.Add(Pick, 1);
        w.Inv.WearSlot(w.Inv.BestToolSlot("pickaxe"), 5, out _);
        w.Inv.Add("item.wood", 4);
        Assert.True(Enumerable.Range(0, w.Inv.SlotCount).Count(i => VillageRules.IsSpareTool(w.Inv, i)) == 2, "two spare stone axes");
        w.A.Handle(Me, new VillageDepositCommand(tc.Id));
        Assert.Equal(2, w.A.Village.Count(1, Axe), "spare stone axes stored");
        Assert.Equal(FlintAxe, w.Inv.Gear(GearRules.Axe).Item, "the hero keeps his best axe (0.34: in the axe slot)");
        Assert.Equal(Pick, w.Inv.Gear(GearRules.Pickaxe).Item, "the hero keeps his (used) pickaxe (pickaxe slot)");
        Assert.Equal(4, w.A.Village.Count(1, "item.wood"), "wood stored as before");
        Assert.True(w.Sink.Events.OfType<VillageEvent>().Any(e => e.Items != null && e.Items.ContainsKey(Axe)), "stockpile change sent");
        // 0.49: with KeepOwn one stack of provisions and one weapon of a kind stay with the hero.
        const string bread = "item.apple";
        int stack = ItemDatabase.StackSizeOf(bread);
        w.Inv.Add(bread, stack + 5);
        int stored = VillageRules.CountIn(w.A.Village.Of(1), VillageRules.Food);
        w.A.Handle(Me, new VillageDepositCommand(tc.Id, KeepOwn: true));
        Assert.Equal(stack, w.Inv.Count(bread), "one stack of apples stays");
        Assert.True(VillageRules.CountIn(w.A.Village.Of(1), VillageRules.Food) > stored, "the rest is stored");
        w.A.Handle(Me, new VillageDepositCommand(tc.Id));
        Assert.Equal(0, w.Inv.Count(bread), "without the setting everything goes");
        // A deposit of exactly one tool item stores it (unused only); 0.34: gear slots are never stored.
        w.Inv.Add(FlintAxe, 1);
        w.A.Handle(Me, new VillageDepositCommand(tc.Id, FlintAxe));
        Assert.Equal(FlintAxe, w.Inv.Gear(GearRules.Axe).Item, "the equipped flint axe stays");
        Assert.Equal(1, w.A.Village.Count(1, FlintAxe), "flint axe stored on request");
        w.Inv.Add(Pick, 1);
        w.Inv.WearSlot(Enumerable.Range(0, w.Inv.SlotCount).First(i => w.Inv[i].Item == Pick), 5, out _);
        w.A.Handle(Me, new VillageDepositCommand(tc.Id, Pick));
        Assert.Equal(0, w.A.Village.Count(1, Pick), "a used tool is not stored");
    }
}
