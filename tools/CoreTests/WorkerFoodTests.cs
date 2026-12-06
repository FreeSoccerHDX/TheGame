using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.CoreTests;

/// <summary>0.15: food as real items in the stockpile (Nahrung = points), migration of old villages, worker hunger and the food slot.</summary>
public static class WorkerFoodTests
{
    const int Me = NetConst.HostNetId, Team = VillageRules.DefaultTeam;
    const string Food = VillageRules.Food, Bread = "item.bread", Apple = "item.apple", Fish = "item.fish", Wood = "item.wood";

    public static void Register(Action<string, Action> add)
    {
        add("foodstock: food stays real items; Nahrung = points; costs paid from items with exact change; refunds as bread/apples", StockItems);
        add("foodstock: 0.32 every food item has its own cap (no shared Nahrung cap); every food item can be withdrawn at the town centre", CapacityAndWithdraw);
        add("foodstock: 0.32 Nahrung refunds respect the per-item caps; Shift/Ctrl+click deposits one slot or one item", SlotDepositAndRefund);
        add("foodstock: a 0.14 village (village.food) becomes bread and apples on load; version 2 round trip", Migration);
        add("foodstock: the mirror follows food payments (item entries and change) through VillageEvents", MirrorSync);
        add("workerfood: a hungry worker walks to the town centre, fills its slot, eats; hunger drops", FetchAndEat);
        add("workerfood: hungry workers are slower; starving workers stop building until food arrives", HungryAndStarving);
        add("workerfood: the hero gives food into the slot and takes it back (reach, kind, room)", GiveAndTake);
        add("workerfood: hunger rises in the coarse far simulation too; off with hunger/thirst off", CoarseAndNeedsOff);
    }

    // ---------------------------------------------------------------- fixtures

    sealed class Sink : IEventSink
    {
        public readonly List<GameEvent> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add(e);
        public void Broadcast(GameEvent e) => Events.Add(e);
        public List<T> Of<T>() where T : GameEvent => Events.OfType<T>().ToList();
        public string LastNotice => Of<NoticeEvent>().LastOrDefault()?.Text;
    }

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            facts = default;
            return false;
        }
    }

    sealed class World
    {
        public GameAuthority A;
        public Sink Sink;
        public Inventory Inv;
        public Building Tc;
        public WorldChanges Changes;
    }

    static World Setup(double px = 2, double pz = 5.5)
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        var w = new World { Sink = new Sink(), Inv = new Inventory(24), Changes = new WorldChanges(5) { Now = 100 } };
        w.A = new GameAuthority(w.Changes, new PileStore(), new NoNodes()) { Sink = w.Sink, GroundAt = (x, z) => 2f, AllowDebugCommands = true };
        w.Tc = w.A.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = 0, Z = 0, Team = Team });
        w.A.AddPlayer(Me, w.Inv, px, pz);
        return w;
    }

    static void Run(World w, double seconds, double dt = 0.1, Func<bool> until = null)
    {
        for (double t = 0; t < seconds - 1e-9; t += dt)
        {
            w.Changes.Now += dt;
            w.A.Tick(dt);
            if (until != null && until()) return;
        }
    }

    static int Stock(World w, string key) => w.A.Village.Count(Team, key);

    // ---------------------------------------------------------------- stockpile

    static void StockItems()
    {
        var w = Setup();
        var s = w.A.Village;
        Assert.True(VillageRules.IsFood(Bread) && VillageRules.IsFood(Apple) && !VillageRules.IsFood(Wood) && !VillageRules.IsFood(Food), "food items");
        Assert.True(VillageRules.FoodItems().Contains(Fish) && VillageRules.FoodItems().Contains("item.egg"), "food item list from items.json");
        Assert.Equal(2, w.A.VillageDeposit(Team, Bread, 2), "bread accepted");
        Assert.Equal(3, w.A.VillageDeposit(Team, Apple, 3), "apples accepted");
        Assert.Equal(2, Stock(w, Bread), "bread stays bread");
        Assert.Equal(3, Stock(w, Apple), "apples stay apples");
        Assert.Equal(2 * 30 + 3 * 12, Stock(w, Food), "Nahrung = points of all food");
        Assert.Equal(0, s.RawCount(Team, Food), "no abstract entry");
        // A cost of 50 Nahrung: from the food with the most points (bread 60 > apples 36), change kept exactly.
        Assert.Equal(50, s.Take(Team, Food, 50), "50 taken");
        Assert.Equal(96 - 50, Stock(w, Food), "exactly 50 less");
        Assert.True(s.RawCount(Team, Food) < 30, "only a small change entry");
        Assert.Equal(46, s.Take(Team, Food, 1000), "rest taken, no more than there is");
        Assert.Equal(0, Stock(w, Food), "empty");
        Assert.Equal(0, s.Of(Team).Count(kv => kv.Value > 0 && (VillageRules.IsFood(kv.Key) || kv.Key == Food)), "no food entries left");
        // Refund / grant: points come back as bread and apples, the rest as change.
        s.Add(Team, Food, 100);
        Assert.Equal(100, Stock(w, Food), "100 back");
        Assert.Equal(3, Stock(w, Bread), "3 bread");
        Assert.Equal(10, s.RawCount(Team, Food), "10 change (less than an apple)");
        // Training pays and refunds through the same rules.
        s.Add(Team, Food, 400);
        int before = Stock(w, Food);
        w.A.Handle(Me, new TrainUnitCommand(w.Tc.Id, 2));
        Assert.Equal(before - 100, Stock(w, Food), "two workers cost 100 Nahrung");
        w.A.Handle(Me, new TrainUnitCommand(w.Tc.Id, -2));
        Assert.Equal(before, Stock(w, Food), "cancelled: refunded exactly");
        Assert.Equal(Stock(w, Food), VillageRules.CountIn(s.Of(Team), Food), "Nahrung of a stockpile view (UI, research costs)");
        Assert.True(TechRules.MissingCost(new[] { new BuildCost { Item = Food, Amount = 100 } }, s.Of(Team)) == null, "research sees the food items as Nahrung");
        Assert.True(BuildRules.Have(Food, null, s.Of(Team)) == Stock(w, Food), "build costs see Nahrung too");
        Assert.True(VillageRules.FoodBreakdown(s.Of(Team)).Contains("Brot"), "breakdown names the food: " + VillageRules.FoodBreakdown(s.Of(Team)));
    }

    static void SlotDepositAndRefund()
    {
        var w = Setup();
        int cap = w.A.StorageCapacity(Team, Bread);
        // Training costs still spend Nahrung across the food items; a refund comes back only as far as the caps allow.
        w.A.Village.Take(Team, Food, 1_000_000);
        w.A.Village.Add(Team, Fish, 20); // 300 Nahrung
        int before = Stock(w, Food);
        w.A.Handle(Me, new TrainUnitCommand(w.Tc.Id, 2));
        Assert.Equal(before - 100, Stock(w, Food), "two workers cost 100 Nahrung from the fish");
        w.A.Village.Add(Team, Bread, cap - Stock(w, Bread)); // bread full
        w.A.Handle(Me, new TrainUnitCommand(w.Tc.Id, -2));
        Assert.Equal(cap, Stock(w, Bread), "the refund does not lift bread above its cap");
        Assert.True(Stock(w, Apple) <= w.A.StorageCapacity(Team, Apple), "nor apples");
        // Shift+click: one slot (the whole stack); Ctrl+click: one item.
        w.A.Village.Take(Team, Food, 1_000_000);
        w.Inv.Add(Apple, 7);
        w.Inv.Add(Wood, 4);
        int slot = Enumerable.Range(0, w.Inv.SlotCount).First(i => w.Inv[i].Item == Apple);
        w.A.Handle(Me, new VillageDepositCommand(w.Tc.Id, null, slot, 1));
        Assert.Equal(6, w.Inv.Count(Apple), "Ctrl+click: one apple went in");
        Assert.Equal(1, Stock(w, Apple), "one apple in the stockpile");
        w.A.Handle(Me, new VillageDepositCommand(w.Tc.Id, null, slot));
        Assert.Equal(0, w.Inv.Count(Apple), "Shift+click: the rest of the stack went in");
        Assert.Equal(7, Stock(w, Apple), "seven apples in the stockpile");
        Assert.Equal(4, w.Inv.Count(Wood), "the other slot stays");
        // A full item stays in the inventory.
        w.A.Village.Add(Team, Apple, cap - Stock(w, Apple));
        w.Inv.Add(Apple, 3);
        slot = Enumerable.Range(0, w.Inv.SlotCount).First(i => w.Inv[i].Item == Apple);
        w.A.Handle(Me, new VillageDepositCommand(w.Tc.Id, null, slot));
        Assert.Equal(3, w.Inv.Count(Apple), "full: apples stay");
        Assert.Equal(cap, Stock(w, Apple), "not above the cap");
        // An empty slot does nothing.
        int empty = w.Inv.FirstEmptySlot();
        w.A.Handle(Me, new VillageDepositCommand(w.Tc.Id, null, empty));
        Assert.Equal(cap, Stock(w, Apple), "nothing changed");
    }

    static void CapacityAndWithdraw()
    {
        var w = Setup();
        Assert.Equal(int.MaxValue, w.A.StorageCapacity(Team, Food), "0.32: Nahrung is only the sum (no cap)");
        int cap = w.A.StorageCapacity(Team, Bread);
        Assert.True(cap > 0 && cap < w.A.StorageCapacity(Team, Wood), "a food item has a lower cap than wood: " + cap);
        Assert.Equal(cap, w.A.StorageCapacity(Team, Fish), "every food item the same cap");
        w.A.Village.Add(Team, Fish, cap); // fish full
        Assert.Equal(0, w.A.VillageDeposit(Team, Fish, 5), "no more fish");
        int bread0 = Stock(w, Bread);
        Assert.Equal(Math.Min(10, cap - bread0), w.A.VillageDeposit(Team, Bread, 10), "full fish do not block bread");
        Assert.Equal(cap - bread0, w.A.StorageFree(Team, Bread) + Math.Min(10, cap - bread0), "free bread room in items");
        Assert.True(Stock(w, Fish) <= cap && Stock(w, Bread) <= cap, "never above the per-item caps");
        // Withdraw real food items at the town centre.
        w.A.Village.Add(Team, Apple, 8);
        w.A.Handle(Me, new VillageWithdrawCommand(w.Tc.Id, Apple, 5));
        Assert.Equal(5, w.Inv.Count(Apple), "5 apples in the inventory");
        Assert.Equal(3, Stock(w, Apple), "3 left");
        w.A.Handle(Me, new VillageWithdrawCommand(w.Tc.Id, Fish, 4));
        Assert.Equal(4, w.Inv.Count(Fish), "fish can be taken out too");
        Assert.False(VillageRules.CanWithdraw(Food), "the sum itself cannot be taken");
        Assert.True(VillageRules.CanWithdraw(Bread), "bread can");
    }

    static void Migration()
    {
        string dir = Program.NewTempFolder("foodmig");
        File.WriteAllText(Path.Combine(dir, VillageStore.FileName),
            """{"version": 1, "teams": [{"team": 1, "items": {"village.food": 100, "item.wood": 7}, "workers": 0, "capacity": 5}]}""");
        var v = new VillageStore();
        v.Load(dir);
        Assert.True(v.LastError == null && v.FromFile, "old file loaded: " + v.LastError);
        Assert.Equal(3, v.Count(Team, Bread), "90 Nahrung → 3 bread");
        Assert.Equal(1, v.Count(Team, Apple), "the rest → one apple (rounded up)");
        Assert.Equal(0, v.RawCount(Team, Food), "no abstract Nahrung left");
        Assert.Equal(102, v.Count(Team, Food), "Nahrung about the same");
        Assert.Equal(7, v.Count(Team, Wood), "other entries kept");
        v.Save(dir);
        Assert.True(File.ReadAllText(Path.Combine(dir, VillageStore.FileName)).Contains("\"version\": 2") || File.ReadAllText(Path.Combine(dir, VillageStore.FileName)).Contains("\"Version\": 2"), "saved as version 2");
        var back = new VillageStore();
        back.Load(dir);
        Assert.Equal(3, back.Count(Team, Bread), "bread after reload");
        Assert.Equal(102, back.Count(Team, Food), "no second migration");
    }

    static void MirrorSync()
    {
        var w = Setup();
        w.A.Village.Add(Team, Bread, 4);
        w.A.Village.Add(Team, Fish, 3);
        var opts = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var snap = JsonSerializer.Deserialize<WorldSnapshot>(JsonSerializer.Serialize(w.A.Snapshot(), opts), opts);
        var mirror = new ClientMirror(new WorldChanges(5), new PileStore(), new Inventory(8), 2, _ => { });
        mirror.ApplySnapshot(snap);
        Assert.Equal(165, mirror.Village.Count(Team, Food), "Nahrung from the snapshot");
        w.Sink.Events.Clear();
        w.A.Handle(Me, new TrainUnitCommand(w.Tc.Id, 1)); // 50 Nahrung
        foreach (var e in w.Sink.Of<VillageEvent>())
            mirror.Deliver(JsonSerializer.Deserialize<GameEvent>(JsonSerializer.Serialize<GameEvent>(e, opts), opts));
        Assert.Equal(Stock(w, Food), mirror.Village.Count(Team, Food), "Nahrung equal after the payment");
        foreach (var key in VillageRules.FoodItems().Append(Food))
            Assert.Equal(w.A.Village.RawCount(Team, key), mirror.Village.RawCount(Team, key), "entry " + key);
    }

    // ---------------------------------------------------------------- workers

    static Unit Worker(World w, double x, double z)
    {
        long id = w.A.SpawnWorker(Team, x, z);
        return w.A.Units.Get(id);
    }

    static void FetchAndEat()
    {
        var w = Setup();
        w.A.Village.Add(Team, Bread, 5);
        var u = Worker(w, 14, 2);
        Assert.True(u.Hunger == 0 && u.FoodCount == 0, "a new worker is full, empty slot");
        var ate = new List<string>();
        w.A.UnitAte += (unit, item) => ate.Add(item);
        w.A.Handle(Me, new DebugHungerCommand(u.Id, WorkerFoodRules.FetchAt + 1));
        Run(w, 1);
        Assert.True(u.FoodTrip, "goes to fetch food");
        Assert.Equal(WorkerFoodRules.TextFetching, UnitRules.JobText(u), "label");
        Run(w, 20, until: () => ate.Count > 0);
        Assert.True(ate.Count == 1 && ate[0] == Bread, "ate bread");
        Assert.False(u.FoodTrip, "trip over");
        Assert.True(u.Hunger < WorkerFoodRules.EatAt, "hunger dropped: " + u.Hunger);
        Assert.Equal(WorkerFoodRules.SlotCapacity(Bread) - 1, u.FoodCount, "the rest stays in the slot");
        Assert.Equal(5 - WorkerFoodRules.SlotCapacity(Bread), Stock(w, Bread), "taken from the stockpile");
        Assert.True(w.Sink.Of<UnitUpsertEvent>().Any(e => e.Unit.Id == u.Id && e.Unit.FoodItem == Bread), "slot sent to clients");
        // Hunger rises slowly: 2 Nahrung a minute.
        float h0 = u.Hunger;
        Run(w, 60, dt: 0.5);
        Assert.Near(h0 + 2, u.Hunger, 0.2, "2 points a minute");
    }

    static void HungryAndStarving()
    {
        var w = Setup();
        var fed = Worker(w, 10, 10);
        var hungry = Worker(w, 10, 14);
        w.A.Handle(Me, new DebugHungerCommand(hungry.Id, WorkerFoodRules.HungryAt + 5));
        Assert.True(WorkerFoodRules.IsHungry(hungry) && !WorkerFoodRules.IsStarving(hungry), "hungry, not starving");
        w.A.Handle(Me, new UnitOrderCommand(new List<long> { fed.Id }, UnitOrder.Move, 40, 10));
        w.A.Handle(Me, new UnitOrderCommand(new List<long> { hungry.Id }, UnitOrder.Move, 40, 14));
        Run(w, 4);
        double a = fed.X - 10, b = hungry.X - 10;
        Assert.True(b > 0.4 * a && b < 0.8 * a, $"hungry walks slower: {b:0.0} m vs {a:0.0} m");
        Assert.True(UnitRules.JobText(hungry).Contains("hungrig"), "label says hungrig: " + UnitRules.JobText(hungry));

        // Starving and no food in stock: no build work.
        var site = w.A.Buildings.Add(new Building { Def = VillageRules.Storehouse, X = 12, Z = -12, Team = Team, Construction = 0f });
        var starving = Worker(w, 10, -8);
        w.A.Handle(Me, new DebugHungerCommand(starving.Id, WorkerFoodRules.MaxHunger));
        w.A.Handle(Me, new UnitOrderCommand(new List<long> { starving.Id }, UnitOrder.Build, 13, -11, null, site.Id));
        Run(w, 8);
        Assert.Near(0, site.Construction ?? -1, 1e-6, "no work while starving");
        Assert.Equal(WorkerFoodRules.TextStarving, UnitRules.JobText(starving), "status hungrig");
        // Food arrives: it fetches, eats and builds again.
        w.A.Village.Add(Team, Apple, 10);
        Run(w, 40, until: () => (site.Construction ?? 99) > 0.5);
        Assert.True(starving.Hunger < WorkerFoodRules.HungryAt, "fed: " + starving.Hunger);
        Assert.True(site.Construction == null || site.Construction > 0.5, "builds again");
    }

    static void GiveAndTake()
    {
        var w = Setup(px: 10, pz: 10);
        var u = Worker(w, 11, 10);
        w.Inv.Add(Bread, 5);
        w.Inv.Add(Apple, 3);
        w.Inv.Add(Wood, 3);
        Assert.Equal(Bread, WorkerFoodRules.FoodToGive(w.Inv, u), "the most nourishing food is offered");
        w.A.Handle(Me, new WorkerFoodCommand(u.Id, Wood, 2));
        Assert.True(u.FoodCount == 0 && w.Sink.LastNotice == WorkerFoodRules.TextNotFood, "wood is no food");
        w.A.Handle(Me, new WorkerFoodCommand(u.Id, Bread, 5));
        Assert.True(u.FoodItem == Bread && u.FoodCount == WorkerFoodRules.SlotCapacity(Bread), "slot filled up to its room");
        Assert.Equal(5 - u.FoodCount, w.Inv.Count(Bread), "from the inventory");
        w.A.Handle(Me, new WorkerFoodCommand(u.Id, Apple, 1));
        Assert.True(u.FoodItem == Bread && w.Sink.LastNotice == WorkerFoodRules.TextSlotOther, "one kind per slot");
        w.A.Handle(Me, new WorkerFoodCommand(u.Id, Bread, -10));
        Assert.True(u.FoodCount == 0 && u.FoodItem == null && w.Inv.Count(Bread) == 5, "taken back");
        // Too far.
        w.A.UpdatePosition(Me, 60, 60, false);
        w.A.Handle(Me, new WorkerFoodCommand(u.Id, Apple, 1));
        Assert.True(u.FoodCount == 0 && w.Inv.Count(Apple) == 3, "too far: nothing");
        // A worker eats what it got from the hero.
        w.A.UpdatePosition(Me, 10, 10, false);
        w.A.Handle(Me, new WorkerFoodCommand(u.Id, Apple, 3));
        w.A.Handle(Me, new DebugHungerCommand(u.Id, WorkerFoodRules.EatAt + 1));
        Run(w, 1);
        Assert.True(u.FoodCount == 2 && u.Hunger < WorkerFoodRules.EatAt, "ate one apple from the slot");
    }

    static void CoarseAndNeedsOff()
    {
        var w = Setup(px: 2000, pz: 2000); // nobody near: coarse simulation
        var u = Worker(w, 20, 20);
        Run(w, 120, dt: 0.25);
        Assert.True(w.A.UnitStats.CoarseSteps > 0, "coarse steps ran");
        Assert.Near(4, u.Hunger, 0.5, "4 points in two minutes, coarse");
        w.A.NeedsEnabled = false;
        float h = u.Hunger;
        Run(w, 60, dt: 0.25);
        Assert.Near(h, u.Hunger, 1e-4, "no hunger with needs off");
    }
}
