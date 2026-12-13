using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.CoreTests;

/// <summary>0.39: payments from stockpile + backpack, material that already lies at the building, builders with full hands.</summary>
public static class Payments39Tests
{
    const int Team = VillageRules.DefaultTeam;
    const int Me = NetConst.HostNetId;
    const string Wood = "item.wood", Stone = "item.stone", Planks = "item.planks", Food = VillageRules.Food, Bread = "item.bread";

    public static void Register(Action<string, Action> add)
    {
        add("pay39: plan: own storage, stockpile, backpack; all or nothing; the message names the places", Rules);
        add("pay39: a store upgrade has its material on site at once (also one waiting from an old save); no 'Fehlt' anywhere", StoreUpgrade);
        add("pay39: an upgrade takes the rest from the backpack (delivered at once) and from the building's own storage; cancel refunds once", UpgradeFromPack);
        add("pay39: workers and soldiers are paid with the backpack's rest, food too; the gear slots stay; nothing taken when short", Training);
        add("pay39: cancelled training with a full store: the rest lies beside the building, nothing is lost", RefundFull);
        add("pay39: a hero's repair and a build cost use stockpile, then backpack", RepairAndBuild);
        add("builders39: a worker sent with a full load brings it to the near store, then builds", LoadToStore);
        add("builders39: store full or far: the load lies beside the site (no footprint, no entrance), then he builds", LoadAsPile);
        add("builders39: sent to an upgrade he fetches the reserved material himself; his own load counts; repair too", UpgradeByHand);
        add("builders39: the same far from every player (coarse steps)", Coarse);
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
        public string LastNotice => Events.OfType<NoticeEvent>().LastOrDefault()?.Text ?? "";
    }

    sealed class World
    {
        public WorldChanges C;
        public GameAuthority A;
        public Sink S;
        public Inventory Inv;
        public PileStore Piles;
        public Building Tc;
        public int Count(string item) => A.VillageCount(Team, item);
        /// <summary>Everything of an item: stockpile, hands, piles, backpack, reserved for upgrades.</summary>
        public int Total(string item) => Count(item) + Inv.Count(item) + A.Units.All.Where(u => u.Carry == item).Sum(u => u.CarryCount)
            + Piles.All.Sum(p => p.Items.Where(i => i.Item == item).Sum(i => i.Count));
    }

    static World Setup()
    {
        ItemDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "items.json")));
        RecipeDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "recipes.json")));
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        TechDatabase.LoadAgesFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "ages.json")));
        TechDatabase.LoadTechsFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "techs.json")));
        var w = new World { C = new WorldChanges(39) { Now = 1000 }, S = new Sink(), Inv = new Inventory(24), Piles = new PileStore() };
        w.A = new GameAuthority(w.C, w.Piles, new NoNodes()) { Sink = w.S, GroundAt = (x, z) => 2f, Village = new VillageStore() };
        w.A.AddPlayer(Me, w.Inv, 0, -2);
        w.Tc = w.A.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = 0, Z = 0, Team = Team });
        w.A.SetJobPriorities(Team, new Dictionary<string, int> { ["wood"] = 0, ["stone"] = 0, ["food"] = 0, ["build"] = 0, ["transport"] = 0 });
        return w;
    }

    static bool Run(World w, double seconds, Func<bool> until)
    {
        for (double t = 0; t < seconds; t += 0.1)
        {
            w.C.Now += 0.1;
            w.A.Tick(0.1);
            if (until()) return true;
        }
        return until();
    }

    static Unit Worker(World w, double x, double z, string carry = null, int count = 0)
    {
        var u = w.A.Units.Get(w.A.SpawnWorker(Team, x, z));
        (u.Carry, u.CarryCount) = (carry, count);
        return u;
    }

    static void Send(World w, Unit u, Building b) => w.A.Handle(Me, new UnitOrderCommand(new List<long> { u.Id }, UnitOrder.Build, 0, 0, null, b.Id));

    static List<BuildCost> Cost(params (string Item, int Amount)[] c) => c.Select(x => new BuildCost { Item = x.Item, Amount = x.Amount }).ToList();

    static void Rules()
    {
        Setup();
        var cost = Cost((GearRules.Bow, 3), (Wood, 10));
        var short_ = new PaySource(i => i == Wood ? 20 : 0, i => i == GearRules.Bow ? 1 : 0);
        Assert.True(PayRules.Plan(cost, short_) == null && !PayRules.CanPay(cost, short_), "not payable: no plan at all");
        Assert.Equal("Es fehlt: 2 Bogen (0 im Lager, 1 im Rucksack)", PayRules.Missing(cost, short_), "the user's example");
        var ok = new PaySource(i => 6, i => 50, i => i == Wood ? 3 : 0);
        var plan = PayRules.Plan(Cost((Wood, 5), (Wood, 7)), ok);
        Assert.Equal(new PayPart(Wood, 12, 3, 6, 3), plan.Single(), "own storage, stockpile, backpack; the same item twice is added up");
        Assert.Equal("Es fehlt: 41 Holz (6 im Lager, 3 im Gebäude, 50 im Rucksack)", PayRules.Missing(Cost((Wood, 100)), ok), "with the building's storage");
        Assert.Equal(4, PayRules.Times(Cost((Stone, 13)), ok, 9), "56 / 13");
        Assert.True(PayRules.Missing(cost, new PaySource(i => 99, null)) == null, "enough: no message");
        var inv = new Inventory(4);
        inv.SetGear(GearRules.Weapon, new ItemStack(GearRules.Bow, 1));
        Assert.Equal(0, PayRules.PackCount(inv, GearRules.Bow), "the bow in the weapon slot does not count");
        inv.Add(Bread, 2);
        int bread = VillageRules.FoodValue(Bread);
        Assert.Equal(2 * bread, PayRules.PackCount(inv, Food), "food points of the bag");
        Assert.Equal(bread + 1, PayRules.TakeFromPack(inv, Food, bread + 1, out int change), "covered");
        Assert.True(change == bread - 1 && inv.Count(Bread) == 0, "whole breads, the rest as change");
    }

    static void StoreUpgrade()
    {
        var w = Setup();
        var store = w.A.Buildings.Add(new Building { Def = VillageRules.Storehouse, X = 30, Z = 0, Team = Team });
        var def = BuildingDatabase.Get(store.Def);
        foreach (var c in StoreRules.Cost(StoreRules.KindSpeed, 1, def)) w.A.Village.Add(Team, c.Item, c.Amount);
        Assert.True(w.A.StartUpgrade(Me, store.Id, StoreRules.KindSpeed), "started");
        Assert.True(store.UpgradeMissing == null && store.UpgradeWait == null, "nothing has to be carried");
        Assert.False(StoreRules.SiteBarText(store, def).Contains("fehlt"), "bar: " + StoreRules.SiteBarText(store, def));
        Assert.Equal(0, w.Count(Wood), "paid");
        var f = store.GetFootprint();
        w.A.UpdatePosition(Me, f.CenterX, f.Z0 - 1, false);
        w.S.Events.Clear();
        w.A.Handle(Me, new HeroBuildCommand(store.Id));
        Assert.False(w.S.Events.OfType<NoticeEvent>().Any(n => n.Text.Contains("ehlt")), "no notice: " + w.S.LastNotice);
        Assert.True(store.Upgrade > 0, "the hero builds at once");
        var u = Worker(w, 28, 0);
        Send(w, u, store);
        Assert.True(u.Order == UnitOrder.Build && u.Target == store.Id, "a worker sent there builds (before: he only walked next to it)");
        bool waited = false;
        Assert.True(Run(w, 60, () => { waited |= u.WaitReason != null && u.Order == UnitOrder.Build; return store.Upgrade == null; }), "built");
        Assert.False(waited, "no wait reason on the way");
        Assert.Equal(1, store.SpeedLevel, "level 1");
        // An upgrade of an old save that still waits for carriers.
        store.Upgrade = 0f;
        store.UpgradeKind = StoreRules.KindSpeed;
        store.UpgradeMissing = new Dictionary<string, int> { [Wood] = 30, [Stone] = 10 };
        store.UpgradeWait = new Dictionary<string, int> { [Wood] = 30, [Stone] = 10 };
        Assert.True(Run(w, 3, () => store.UpgradeMissing == null && store.UpgradeWait == null), "settled after loading");
        w.A.Handle(Me, new UpgradeBuildingCommand(store.Id, Cancel: true));
        Assert.Equal(30, w.Count(Wood), "cancel refunds the cost once");
    }

    static void UpgradeFromPack()
    {
        var w = Setup();
        var mine = w.A.Buildings.Add(new Building { Def = "building.mine", X = 25, Z = 0, Team = Team });
        var cost = UpgradeRules.Cost(BuildingDatabase.Get(mine.Def), 2);
        int wood = cost.First(c => c.Item == Wood).Amount, stone = cost.First(c => c.Item == Stone).Amount;
        w.A.Village.Add(Team, Wood, wood - 4);
        w.A.Village.Add(Team, Stone, stone + 2);
        foreach (var c in cost.Where(c => c.Item != Wood && c.Item != Stone)) w.A.Village.Add(Team, c.Item, c.Amount);
        w.Inv.Add(Wood, 3);
        Assert.False(w.A.StartUpgrade(Me, mine.Id), "one wood short");
        Assert.Equal($"Es fehlt: 1 Holz ({wood - 4} im Lager, 3 im Rucksack)", w.S.LastNotice, "notice");
        Assert.True(w.Count(Wood) == wood - 4 && w.Inv.Count(Wood) == 3 && w.Count(Stone) == stone + 2, "nothing taken");
        w.Inv.Add(Wood, 6);
        w.S.Events.Clear();
        w.A.Handle(Me, new UpgradeBuildingCommand(mine.Id));
        Assert.True(mine.Upgrade == 0f, "started: " + w.S.LastNotice);
        Assert.Equal(5, w.Inv.Count(Wood), "4 from the backpack");
        Assert.True(w.S.Events.OfType<InventorySyncEvent>().Any(), "the player sees his new inventory");
        Assert.Equal(wood - 4, UpgradeSupplyRules.Missing(mine, Wood), "the handed-over wood is there, the stockpile's is carried");
        w.A.Handle(Me, new UpgradeBuildingCommand(mine.Id, Cancel: true));
        Assert.True(w.Count(Wood) == wood && w.Inv.Count(Wood) == 5, "refund into the stockpile, nothing twice");
        // Everything from the backpack: nothing to wait for.
        w.A.Village.Take(Team, Wood, 1000);
        w.A.Village.Take(Team, Stone, 1000);
        foreach (var c in cost) w.Inv.Add(c.Item, c.Amount);
        foreach (var c in cost) w.A.Village.Take(Team, c.Item, 1000);
        w.A.Handle(Me, new UpgradeBuildingCommand(mine.Id));
        Assert.True(mine.Upgrade == 0f && mine.UpgradeMissing == null, "all handed over: building can begin");
        // The building's own storage counts and is already there.
        var saw = w.A.Buildings.Add(new Building { Def = SawmillRules.Sawmill, X = -30, Z = 0, Team = Team });
        var sawCost = UpgradeRules.Cost(BuildingDatabase.Get(saw.Def), 2);
        int planks = sawCost.First(c => c.Item == Planks).Amount;
        Assert.Equal(planks, w.A.InsertInto(saw, Planks, planks), "planks in the sawmill");
        w.A.Village.Take(Team, Planks, 1000);
        w.Inv.Remove(Planks, 1000);
        foreach (var c in sawCost.Where(c => c.Item != Planks)) w.A.Village.Add(Team, c.Item, c.Amount);
        Assert.True(w.A.StartUpgrade(Me, saw.Id), "paid with its own planks: " + w.S.LastNotice);
        Assert.True(UpgradeSupplyRules.Missing(saw, Planks) == 0 && PayRules.OwnCount(saw, Planks) == 0, "planks on site, taken from the storage");
        Assert.True(UpgradeSupplyRules.Missing(saw, Stone) > 0, "stone still has to come from the store");
    }

    static void Training()
    {
        var w = Setup();
        w.A.Village.Add(Team, Food, 20);
        w.Inv.Add(Bread, 2);
        int pay = BuildingDatabase.Get(w.Tc.Def).TrainCost.First(c => c.Item == Food).Amount, bread = VillageRules.FoodValue(Bread);
        w.A.Handle(Me, new TrainUnitCommand(w.Tc.Id, 1));
        Assert.Equal(1, w.Tc.Training.Queued, "a worker with bread from the backpack: " + w.S.LastNotice);
        int value = 20 + 2 * bread - pay;
        Assert.Equal(value, w.Count(Food) + w.Inv.Count(Bread) * bread, "exactly the cost is gone");
        var range = w.A.Buildings.Add(new Building { Def = MilitaryRules.ArcheryRange, X = 20, Z = -3, Team = Team });
        for (int i = 0; i < 4; i++) w.A.Buildings.Add(new Building { Def = "building.house", X = -40 + 10 * i, Z = 40, Team = Team });
        w.A.Tech.Team(Team).Age = "age.industry";
        foreach (var t in TechDatabase.All) w.A.Tech.Team(Team).Researched.Add(t.Id);
        w.A.Tech.Raise(Team);
        w.A.UpdatePosition(Me, 21, -4, false);
        var archer = MilitaryRules.Get(MilitaryRules.Archer);
        foreach (var c in archer.Cost.Where(c => c.Item != GearRules.Bow)) w.A.Village.Add(Team, c.Item, c.Amount * 2);
        int wood = w.Count(Wood);
        w.Inv.SetGear(GearRules.Weapon, new ItemStack(GearRules.Bow, 1));
        w.A.Handle(Me, new TrainTroopsCommand(range.Id, MilitaryRules.Archer, 1));
        Assert.Equal("Es fehlt: 1 Bogen (0 im Lager, 0 im Rucksack)", w.S.LastNotice, "the bow in the weapon slot is not used");
        Assert.True(w.Inv.Gear(GearRules.Weapon).Item == GearRules.Bow && w.Count(Wood) == wood, "nothing taken");
        w.Inv.Add(GearRules.Bow, 1);
        w.A.Handle(Me, new TrainTroopsCommand(range.Id, MilitaryRules.Archer, 2));
        Assert.Equal(1, range.Troops.Queue.Count, "one bow: one archer");
        Assert.True(w.Inv.Count(GearRules.Bow) == 0 && w.Inv.Gear(GearRules.Weapon).Item == GearRules.Bow, "the bow of the backpack, not the equipped one");
        w.A.Handle(Me, new TrainTroopsCommand(range.Id, MilitaryRules.Archer, -1));
        Assert.True(w.Count(GearRules.Bow) == 1 && w.Count(Wood) == wood, "cancel: refund into the stockpile");
    }

    static void RefundFull()
    {
        var w = Setup();
        var range = w.A.Buildings.Add(new Building { Def = MilitaryRules.ArcheryRange, X = 20, Z = -3, Team = Team });
        range.Troops = new TroopQueue { Queue = new List<string> { MilitaryRules.Archer } };
        w.A.UpdatePosition(Me, 21, -4, false);
        w.A.Village.Add(Team, Wood, w.A.StorageCapacity(Team, Wood) - 1);
        foreach (var food in VillageRules.FoodItems()) w.A.Village.Add(Team, food, w.A.StorageCapacity(Team, food));
        int wood = w.Total(Wood), bread = w.Total(Bread), need = MilitaryRules.Get(MilitaryRules.Archer).Cost.First(c => c.Item == Wood).Amount;
        w.A.Handle(Me, new TrainTroopsCommand(range.Id, MilitaryRules.Archer, -1));
        Assert.Equal(w.A.StorageCapacity(Team, Wood), w.Count(Wood), "filled up to the cap");
        Assert.Equal(wood + need, w.Total(Wood), "the rest lies on the ground");
        Assert.True(w.Total(Bread) > bread, "the food as bread");
        var f = range.GetFootprint();
        Assert.True(w.Piles.All.All(p => f.DistanceTo(p.X, p.Z) > 0.3), "beside the building");
    }

    static void RepairAndBuild()
    {
        var w = Setup();
        var gate = w.A.Buildings.Add(new Building { Def = DefenseRules.Gate, X = 20, Z = 0, Team = Team });
        w.A.HurtBuilding(gate, 300, 0);
        w.Inv.Add(Wood, 10);
        Assert.Equal(-1, w.A.RepairWork(gate, 1000), "workers have only the stockpile");
        Assert.Equal(1, w.A.RepairWork(gate, 1000, Me), "the hero pays from his backpack");
        Assert.True(w.Inv.Count(Wood) is < 10 and >= 1, $"some wood gone ({w.Inv.Count(Wood)} left)");
        var def = BuildingDatabase.Get(VillageRules.Storehouse);
        var inv = new Inventory(8);
        inv.Add(Wood, 1);
        string text = BuildRules.MissingText(def, inv, w.A.Village.Of(Team));
        Assert.True(text.Contains("(0 im Lager, 1 im Rucksack)"), "build: " + text);
    }

    static (World W, Unit U, Building Site) Site(double siteX, string item, int count, double ux = 12, double uz = -4)
    {
        var w = Setup();
        var site = w.A.Buildings.Add(new Building { Def = "building.house", X = (int)siteX, Z = -2, Team = Team, Construction = 0f });
        var u = Worker(w, ux, uz, item, count);
        Send(w, u, site);
        return (w, u, site);
    }

    static void LoadToStore()
    {
        var (w, u, site) = Site(22, Stone, 10);
        string where = null;
        w.A.BuilderUnloaded += (_, item, n, to) => where = $"{n} {item} {to}";
        Assert.True(Run(w, 60, () => w.Count(Stone) == 10), "the load is in the store first");
        Assert.True(site.Construction == 0f, "not built before");
        Assert.Equal($"10 {Stone} store", where, "event");
        Assert.True(u.Order == UnitOrder.Build && u.Target == site.Id, "still his order");
        Assert.True(Run(w, 120, () => site.Construction == null), "then he builds");
        Assert.True(Run(w, 5, () => u.Order == UnitOrder.Idle) && u.CarryCount == 0 && w.Piles.All.Count == 0, "free afterwards");
    }

    static void LoadAsPile()
    {
        foreach (bool far in new[] { false, true })
        {
            var (w, u, site) = far ? Site(120, Stone, 10, 112) : Site(22, Stone, 10);
            if (!far) w.A.Village.Add(Team, Stone, w.A.StorageCapacity(Team, Stone));
            int total = w.Total(Stone);
            double worked = 0;
            Assert.True(Run(w, 120, () => { worked = site.Construction ?? 99; return w.Piles.All.Count == 1; }), $"a pile (far {far})");
            Assert.Equal(0.0, worked, "before building");
            var pile = w.Piles.All.First();
            var f = site.GetFootprint();
            Assert.True(f.DistanceTo(pile.X, pile.Z) is > 0.3 and < 4, $"beside the site ({f.DistanceTo(pile.X, pile.Z):0.00} m)");
            foreach (var (cx, cz) in EntranceRules.CellsOf(site, BuildingDatabase.Get(site.Def)))
                Assert.False(pile.X > cx - 0.1 && pile.X < cx + 1.1 && pile.Z > cz - 0.1 && pile.Z < cz + 1.1, "not on the entrance");
            Assert.Equal(total, w.Total(Stone), "nothing lost");
            Assert.True(Run(w, 120, () => site.Construction == null), "then he builds");
            if (far) continue;
            // Carriers collect it once the store has room.
            w.A.Village.Take(Team, Stone, 50);
            w.A.SetJobPriorities(Team, new Dictionary<string, int> { ["transport"] = JobRules.MaxPriority });
            Assert.True(Run(w, 120, () => w.Piles.All.Count == 0 && u.CarryCount == 0), "the pile gets collected");
            Assert.Equal(total - 50, w.Count(Stone), "all in the store");
        }
        // A worker in front of the door: the pile does not stay there.
        var (w2, u2, s2) = Site(22, "item.sapling_unknown", 3);
        var door = EntranceRules.CellsOf(s2, BuildingDatabase.Get(s2.Def))[0];
        (u2.X, u2.Z) = (door.X + 0.5, door.Z + 0.5);
        Assert.True(Run(w2, 5, () => w2.Piles.All.Count == 1), "an item the store does not take: a pile");
        var p2 = w2.Piles.All.First();
        Assert.False(p2.X > door.X - 0.1 && p2.X < door.X + 1.1 && p2.Z > door.Z - 0.1 && p2.Z < door.Z + 1.1, "moved off the entrance");
    }

    static void UpgradeByHand()
    {
        var w = Setup();
        var mine = w.A.Buildings.Add(new Building { Def = "building.mine", X = 25, Z = 0, Team = Team });
        var cost = UpgradeRules.Cost(BuildingDatabase.Get(mine.Def), 2);
        foreach (var c in cost) w.A.Village.Add(Team, c.Item, c.Amount);
        int wood = cost.First(c => c.Item == Wood).Amount;
        Assert.True(w.A.StartUpgrade(Me, mine.Id), "started: " + w.S.LastNotice);
        Assert.True(UpgradeSupplyRules.AnyMissing(mine), "reserved in the store");
        // No carriers at all (Transport off): the builder with 10 wood hands them over and fetches the rest.
        var u = Worker(w, 20, -5, Wood, 10);
        Send(w, u, mine);
        Assert.True(u.Order == UnitOrder.Build, "builds (a mine would employ him)");
        Assert.True(Run(w, 240, () => mine.Upgrade == null), $"upgrade done ({mine.Upgrade}, {UpgradeSupplyRules.MissingText(mine)}, {u.WaitReason})");
        Assert.Equal(2, UpgradeRules.Level(mine), "level 2");
        Assert.True(w.Count(Wood) == 10 && w.Total(Wood) == 10, "his 10 wood freed 10 reserved ones, nothing lost or doubled");
        // Repair: a damaged house, full hands.
        var house = w.A.Buildings.Add(new Building { Def = "building.house", X = 22, Z = -25, Team = Team });
        foreach (var c in BuildingDatabase.Get(house.Def).Cost) w.A.Village.Add(Team, c.Item, c.Amount);
        w.A.HurtBuilding(house, 60, 0);
        (u.Carry, u.CarryCount) = (Stone, 10);
        Send(w, u, house);
        Assert.True(u.Order == UnitOrder.Build && u.Target == house.Id, "repairs");
        Assert.True(Run(w, 120, () => house.Damage == 0), "repaired");
        Assert.Equal(0, u.CarryCount, "hands free");
        // A second builder while the last material is on the way: says so, then builds.
        Assert.True(u.Order == UnitOrder.Idle || Run(w, 5, () => u.Order == UnitOrder.Idle), "free again");
    }

    static void Coarse()
    {
        foreach (bool full in new[] { false, true })
        {
            var (w, u, site) = Site(22, Stone, 10);
            w.A.UpdatePosition(Me, 900, 900, false);
            if (full) w.A.Village.Add(Team, Stone, w.A.StorageCapacity(Team, Stone));
            int total = w.Total(Stone);
            Assert.True(Run(w, 200, () => site.Construction == null), $"built (full {full})");
            Assert.True(u.CarryCount == 0 && w.Total(Stone) == total && w.Piles.All.Count == (full ? 1 : 0), "load put away, nothing lost");
        }
    }
}
