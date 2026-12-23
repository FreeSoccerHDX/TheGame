using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>Village economy (0.11): stockpile, deposit, construction sites, refunds, training, population, old saves, sync.</summary>
public static class VillageTests
{
    const int Me = NetConst.HostNetId, Team = VillageRules.DefaultTeam;
    const string Wood = "item.wood", Stone = "item.stone", Planks = "item.planks", Apple = "item.apple", Axe = "item.stone_axe";
    const string Food = VillageRules.Food;

    public static void Register(Action<string, Action> add)
    {
        add("village: data loads town centre, storehouse and house (population, drop-off, training, build time)", LoadsData);
        add("village: stockpile add/take, deposit converts food to Nahrung, tools refused, save/load round trip", StockpileAndDeposit);
        add("village: \"Alles einlagern\" at a drop-off moves resources and food, keeps tools; refused at a site and far away", DepositAllCommand);
        add("village: placing pays from the stockpile first, the rest from the inventory; a site works only when finished", ConstructionSite);
        add("village: tearing a site down refunds into the stockpile, a finished building into the inventory", Refunds);
        add("village: hero work needs reach and keeps the rate, then finishes the site", HeroWork);
        add("village: training takes the cost, respects queue and population limit, calls SpawnWorker; cancel refunds", Training);
        add("village: old saves get start stock and one town centre; buildings without Construction are finished", OldSaveMigration);
        add("village: snapshot, VillageEvent deltas and the client mirror carry stockpile and needs setting", SnapshotAndMirror);
        add("village: hunger and thirst off keeps food and water full", NeedsOff);
    }

    // ---------------------------------------------------------------- fixtures

    sealed class Sink : IEventSink
    {
        public readonly List<(int To, GameEvent Event)> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add((netId, e));
        public void Broadcast(GameEvent e) => Events.Add((0, e));
        public List<T> Of<T>() where T : GameEvent => Events.Select(x => x.Event).OfType<T>().ToList();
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
    }

    static World Setup(bool sites = true)
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        var w = new World { Sink = new Sink(), Inv = new Inventory(24) };
        w.A = new GameAuthority(new WorldChanges(5) { Now = 100 }, new PileStore(), new NoNodes())
        {
            Sink = w.Sink,
            GroundAt = (x, z) => 2f,
            ConstructionSites = sites ? _ => true : null,
        };
        w.Inv.Add(Axe, 1);
        w.A.AddPlayer(Me, w.Inv, 10, 10);
        return w;
    }

    static Building Place(World w, string def, int x, int z)
    {
        int before = w.A.Buildings.All.Count;
        w.A.Handle(Me, new PlaceBuildingCommand(def, x, z, 0));
        return w.A.Buildings.All.Count > before ? w.A.Buildings.All.OrderBy(b => b.Id).Last() : null;
    }

    // ---------------------------------------------------------------- tests

    static void LoadsData()
    {
        Setup();
        Assert.Equal(0, BuildingDatabase.Warnings.Count, "warnings: " + string.Join("; ", BuildingDatabase.Warnings));
        var tc = BuildingDatabase.Get(VillageRules.TownCenter);
        Assert.True(tc != null && tc.SizeX == 6 && tc.SizeZ == 6 && tc.Category == "Dorf", "town centre 6×6 in Dorf (0.37)");
        Assert.True(tc.DropOff && tc.Population == 5 && tc.Trains == VillageRules.UnitWorker, "town centre: drop-off, population, trains");
        Assert.Equal(50, tc.TrainCost.Single(c => c.Item == Food).Amount, "worker cost");
        Assert.Near(12, tc.TrainSeconds, 1e-6, "train seconds");
        var lager = BuildingDatabase.Get(VillageRules.Storehouse);
        Assert.True(lager.DropOff && lager.SizeX == 4 && lager.Cost.Single().Item == Wood, "storehouse");
        Assert.Near(15, VillageRules.BuildSeconds(lager), 1e-6, "storehouse build seconds");
        var house = BuildingDatabase.Get(VillageRules.House);
        Assert.True(house.Population == 5 && !house.DropOff, "house");
        // Default build time from the cost: chest = 6 planks → 3 s (clamped 3..60).
        Assert.Near(3, VillageRules.BuildSeconds(BuildingDatabase.Get("building.chest")), 1e-6, "default build time");
        Assert.Equal(12, VillageRules.FoodValue(Apple), "apple food value");
        Assert.True(VillageRules.CanDeposit(Wood) && VillageRules.CanDeposit(Apple) && !VillageRules.CanDeposit(Axe) && VillageRules.CanDeposit("item.sapling_conifer"), "what can be deposited (0.13: saplings too)");
    }

    static void StockpileAndDeposit()
    {
        var w = Setup();
        var s = w.A.Village;
        Assert.Equal(5, w.A.VillageDeposit(Team, Wood, 5), "wood accepted");
        Assert.Equal(3, w.A.VillageDeposit(Team, Apple, 3), "apples accepted");
        Assert.Equal(0, w.A.VillageDeposit(Team, Axe, 1), "tool refused");
        Assert.Equal(0, w.A.VillageDeposit(Team, Wood, 0), "nothing");
        Assert.Equal(5, w.A.VillageCount(Team, Wood), "wood count");
        Assert.Equal(36, w.A.VillageCount(Team, Food), "3 apples = 36 Nahrung");
        Assert.Equal(3, w.A.VillageCount(Team, Apple), "0.15: apples stay real items");
        Assert.Equal(0, w.A.VillageCount(2, Wood), "other team");
        Assert.Equal(2, s.Take(Team, Wood, 2), "take");
        Assert.Equal(3, s.Take(Team, Wood, 10), "take what is there");
        Assert.True(!s.Of(Team).ContainsKey(Wood), "empty entry removed");
        var ev = w.Sink.Of<VillageEvent>();
        Assert.True(ev.Any(e => e.Items != null && e.Items.TryGetValue(Apple, out int n) && n == 3), "event with the new apple count");

        string dir = Program.NewTempFolder("village");
        s.Add(Team, Stone, 7);
        s.SetPopulation(Team, 2, 10);
        s.Save(dir);
        Assert.True(s.LastError == null, "saved: " + s.LastError);
        var back = new VillageStore();
        back.Load(dir);
        Assert.True(back.FromFile && back.LastError == null, "loaded");
        Assert.Equal(7, back.Count(Team, Stone), "stone after load");
        Assert.Equal(36, back.Count(Team, Food), "food after load");
        var missing = new VillageStore();
        missing.Load(Program.NewTempFolder("village_none"));
        Assert.False(missing.FromFile, "no file = new village");
        File.WriteAllText(Path.Combine(dir, VillageStore.FileName), "{ broken");
        back.Load(dir);
        Assert.True(back.LastError != null && back.Count(Team, Stone) == 0, "corrupt file is skipped");
    }

    static void DepositAllCommand()
    {
        var w = Setup();
        var lager = Place(w, VillageRules.Storehouse, 12, 12); // needs 20 wood (0.39)
        Assert.True(lager == null, "no wood: refused");
        w.Inv.Add(Wood, 40);
        lager = Place(w, VillageRules.Storehouse, 12, 12);
        Assert.True(lager != null && lager.Construction != null, "storehouse site");
        w.Inv.Add(Apple, 2);
        w.Inv.Add(Stone, 4);
        w.A.Handle(Me, new VillageDepositCommand(lager.Id));
        Assert.Equal(VillageRules.TextSite, w.Sink.LastNotice, "a site is no drop-off yet");
        Assert.Equal(20, w.Inv.Count(Wood), "nothing moved");
        w.A.AddBuildWork(lager.Id, 100);
        Assert.True(w.A.IsDropOff(lager), "finished storehouse is a drop-off");
        w.A.Handle(Me, new VillageDepositCommand(lager.Id));
        Assert.Equal(20, w.A.VillageCount(Team, Wood), "wood stored");
        Assert.Equal(4, w.A.VillageCount(Team, Stone), "stone stored");
        Assert.Equal(24, w.A.VillageCount(Team, Food), "apples became Nahrung");
        Assert.Equal(0, w.Inv.Count(Wood) + w.Inv.Count(Apple) + w.Inv.Count(Stone), "inventory emptied of resources");
        Assert.Equal(1, w.Inv.Count(Axe) + (w.Inv.Gear(GearRules.Axe).Item == Axe ? 1 : 0), "the axe stays (0.34: in its gear slot)");
        w.A.Handle(Me, new VillageDepositCommand(lager.Id));
        Assert.Equal(VillageRules.TextNothingToStore, w.Sink.LastNotice, "nothing left");
        w.A.UpdatePosition(Me, 80, 80, false);
        w.Inv.Add(Wood, 1);
        w.A.Handle(Me, new VillageDepositCommand(lager.Id));
        Assert.Equal(GameAuthority.TextTooFar, w.Sink.LastNotice, "too far");
        // Only one item kind.
        w.A.UpdatePosition(Me, 10, 10, false);
        w.Inv.Add(Stone, 2);
        w.A.Handle(Me, new VillageDepositCommand(lager.Id, Stone));
        Assert.True(w.Inv.Count(Wood) == 1 && w.Inv.Count(Stone) == 0, "item filter");
    }

    static void ConstructionSite()
    {
        var w = Setup();
        w.A.Village.Add(Team, Wood, 4);
        w.Inv.Add(Wood, 30);
        var lager = Place(w, VillageRules.Storehouse, 12, 12); // 20 wood (0.39): 4 from the stockpile, 16 from the inventory
        Assert.True(lager != null, "placed");
        Assert.Equal(0, w.A.VillageCount(Team, Wood), "stockpile paid first");
        Assert.Equal(14, w.Inv.Count(Wood), "rest from the inventory");
        Assert.True(w.A.IsConstructionSite(lager) && lager.Construction == 0f, "site at 0");
        Assert.Near(0, VillageRules.Progress(lager), 1e-6, "progress 0");
        Assert.False(w.A.AddBuildWork(lager.Id, 5), "not finished after 5 s");
        Assert.Near(5.0 / 15.0, VillageRules.Progress(lager), 1e-4, "progress a third");
        Assert.False(w.A.AddBuildWork(lager.Id, double.NaN), "NaN ignored");
        Assert.False(w.A.AddBuildWork(lager.Id, -3), "negative ignored");
        Assert.True(w.A.AddBuildWork(lager.Id, 20), "finished");
        Assert.False(w.A.IsConstructionSite(lager), "no longer a site");
        Assert.False(w.A.AddBuildWork(lager.Id, 1), "finished sites take no work");
        Assert.True(w.Sink.Of<BuildingUpsertEvent>().Last().Building.Construction == null, "finish broadcast");

        // A chest site is not usable; workbench orders are refused; a machine does not run.
        w.Inv.Add(Planks, 30);
        var chest = Place(w, "building.chest", 8, 12);
        Assert.True(chest?.Construction != null, "chest site");
        w.A.Handle(Me, new StorageTransferCommand(chest.Id, true, w.Inv.ToData().First(s => s.Item == Planks).Slot, -1, 1));
        Assert.Equal(VillageRules.TextSite, w.Sink.LastNotice, "storage refused while a site");
        // Without the site rule (older rule tests) buildings are finished at once.
        var instant = Setup(sites: false);
        instant.Inv.Add(Wood, 20);
        var b = Place(instant, VillageRules.Storehouse, 12, 12);
        Assert.True(b != null && b.Construction == null, "instant without ConstructionSites");
        // Test helper of the tours: only "Dorf" buildings become sites.
        var tour = Setup();
        tour.A.ConstructionSites = def => def.Category == VillageRules.Category;
        tour.Inv.Add(Planks, 6);
        tour.Inv.Add(Wood, 20);
        Assert.True(Place(tour, "building.chest", 12, 12)?.Construction == null, "chest instant in tours");
        Assert.True(Place(tour, VillageRules.Storehouse, 16, 12)?.Construction != null, "storehouse a site in tours");
    }

    static void Refunds()
    {
        var w = Setup();
        w.A.Village.Add(Team, Wood, 20);
        w.Inv.Add(Wood, 30);
        var house = Place(w, VillageRules.House, 12, 12); // 30 wood (0.39): 20 stockpile + 10 inventory
        Assert.True(house?.Construction != null, "house site");
        Assert.Equal(20, w.Inv.Count(Wood), "inventory paid the rest");
        w.A.Handle(Me, new RemoveBuildingCommand(house.Id));
        Assert.True(w.A.Buildings.Get(house.Id) == null, "removed");
        Assert.True(w.A.VillageCount(Team, Wood) == 20 && w.Inv.Count(Wood) == 30, "0.49: everything goes back where it came from");
        Assert.Equal(30, w.Inv.Count(Wood), "inventory as before");
        Assert.Equal(0, w.A.Piles.All.Count, "no pile");
        // A finished building refunds into the inventory as before.
        var house2 = Place(w, VillageRules.House, 12, 12);
        w.A.AddBuildWork(house2.Id, 100);
        int stock = w.A.VillageCount(Team, Wood), inv = w.Inv.Count(Wood);
        w.A.Handle(Me, new RemoveBuildingCommand(house2.Id));
        Assert.Equal(stock, w.A.VillageCount(Team, Wood), "stockpile unchanged");
        Assert.Equal(inv + 30, w.Inv.Count(Wood), "finished: refund into the inventory");
    }

    static void HeroWork()
    {
        var w = Setup();
        w.Inv.Add(Wood, 20);
        var lager = Place(w, VillageRules.Storehouse, 12, 12);
        // Too far: the player stands 1.5 m … beyond the reach.
        w.A.UpdatePosition(Me, 30, 30, false);
        w.A.Handle(Me, new HeroBuildCommand(lager.Id));
        Assert.Equal(GameAuthority.TextTooFar, w.Sink.LastNotice, "too far");
        Assert.Near(0, lager.Construction.Value, 1e-6, "no work from far away");
        w.A.UpdatePosition(Me, 11, 13, false); // next to the footprint (12..14)
        w.A.Handle(Me, new HeroBuildCommand(lager.Id));
        Assert.Near(VillageRules.HeroWorkPerCycle, lager.Construction.Value, 1e-6, "one cycle");
        w.A.Handle(Me, new HeroBuildCommand(lager.Id)); // same moment: rate limit
        Assert.Near(VillageRules.HeroWorkPerCycle, lager.Construction.Value, 1e-6, "rate limited");
        for (int i = 0; i < 20 && lager.Construction != null; i++)
        {
            w.A.Changes.Now += 1.0;
            w.A.Handle(Me, new HeroBuildCommand(lager.Id));
        }
        Assert.True(lager.Construction == null, "finished by the hero");
        Assert.True(w.Sink.Of<NoticeEvent>().Any(n => n.Text.EndsWith("ist fertig")), "finished notice");
    }

    static void Training()
    {
        var w = Setup();
        var tc = w.A.EnsureTownCenter(Team, 10, 10);
        Assert.True(tc != null && tc.Construction == null, "town centre placed");
        w.A.UpdatePosition(Me, tc.GetFootprint().CenterX, tc.GetFootprint().Z0 + 5.2, false);
        w.A.Tick(0.6);
        Assert.Equal(5, w.A.Village.Population(Team).Capacity, "population limit of one town centre");

        w.A.Handle(Me, new TrainUnitCommand(tc.Id, 1));
        Assert.True(w.Sink.LastNotice.StartsWith("Es fehlt: "), "no food: " + w.Sink.LastNotice);
        w.A.Village.Add(Team, Food, 1000);
        w.A.Handle(Me, new TrainUnitCommand(tc.Id, 3));
        Assert.Equal(3, tc.Training.Queued, "3 queued");
        Assert.Equal(850, w.A.VillageCount(Team, Food), "cost taken at once");
        w.A.Handle(Me, new TrainUnitCommand(tc.Id, 5)); // only 2 more fit the population limit
        Assert.Equal(5, tc.Training.Queued, "limited by the population");
        Assert.Equal(750, w.A.VillageCount(Team, Food), "cost of 2");
        w.A.Handle(Me, new TrainUnitCommand(tc.Id, 1));
        Assert.Equal(VillageRules.TextNoRoom, w.Sink.LastNotice, "no room");
        w.A.Handle(Me, new TrainUnitCommand(tc.Id, -2));
        Assert.Equal(3, tc.Training.Queued, "2 cancelled");
        Assert.Equal(850, w.A.VillageCount(Team, Food), "refund");

        var trained = new List<long>();
        w.A.UnitTrained += (b, unit) => trained.Add(unit);
        for (int i = 0; i < 26; i++) w.A.Tick(0.5); // 13 s
        Assert.Equal(1, tc.Training.Trained, "one finished after 13 s");
        Assert.Equal(2, tc.Training.Queued, "two left");
        Assert.Equal(1, trained.Count, "SpawnWorker called once");
        int workers = w.A.WorkerCount(Team); // 0 with the stub of GameAuthority.Units.cs, 1 with real units
        Assert.True(workers <= 1, "worker count");

        // A house adds 5 more; queue limit per building.
        w.Inv.Add(Wood, 30);
        w.A.UpdatePosition(Me, 30, 30, false);
        var house = Place(w, VillageRules.House, 32, 32);
        w.A.Tick(0.6);
        Assert.Equal(5, w.A.Village.Population(Team).Capacity, "a house site adds nothing");
        w.A.AddBuildWork(house.Id, 100);
        w.A.Tick(0.6);
        Assert.Equal(10, w.A.Village.Population(Team).Capacity, "finished house adds 5");
        // Tear the town centre down: the queued units are refunded into the stockpile.
        int food = w.A.VillageCount(Team, Food);
        int queued = tc.Training.Queued;
        w.A.UpdatePosition(Me, tc.GetFootprint().CenterX, tc.GetFootprint().Z0 + 5.2, false);
        w.A.Handle(Me, new RemoveBuildingCommand(tc.Id));
        Assert.Equal(food + queued * 50, w.A.VillageCount(Team, Food), "queued units refunded");
    }

    static void OldSaveMigration()
    {
        var w = Setup();
        // A pre-0.11 buildings file: no Construction, no Team.
        string dir = Program.NewTempFolder("village_old");
        File.WriteAllText(Path.Combine(dir, BuildingStore.FileName),
            """{"version": 1, "nextId": 3, "buildings": [{"id": 1, "def": "building.chest", "x": 30, "z": 30, "rotation": 0, "storage": []}, {"id": 2, "def": "building.workbench", "x": 34, "z": 30}]}""");
        var store = new BuildingStore();
        store.Load(dir);
        Assert.True(store.All.All(b => b.Construction == null && VillageRules.TeamOf(b) == Team), "old buildings are finished, team 1");
        w.A.Buildings = store;
        var village = new VillageStore();
        village.Load(dir);
        Assert.False(village.FromFile, "no village file in an old save");
        w.A.Village = village;
        w.A.SeedStartStock(Team);
        Assert.Equal(100, w.A.VillageCount(Team, Food), "start stock");
        var tc = w.A.EnsureTownCenter(Team, 30, 30);
        Assert.True(tc != null && tc.Construction == null, "town centre added");
        Assert.True(tc.GetFootprint().DistanceTo(30, 30) >= 10, "away from the spawn point");
        Assert.True(store.All.Where(b => b.Id != tc.Id).All(b => !b.GetFootprint().Overlaps(tc.GetFootprint())), "no overlap");
        Assert.True(w.A.EnsureTownCenter(Team, 30, 30) == null, "only one town centre");
        Assert.Equal(1, store.All.Count(b => b.Def == VillageRules.TownCenter), "one");
        // Round trip keeps site state and team.
        w.Inv.Add(Wood, 20);
        var site = Place(w, VillageRules.Storehouse, 12, 12);
        w.A.AddBuildWork(site.Id, 4);
        store.Save(dir);
        var back = new BuildingStore();
        back.Load(dir);
        Assert.Near(4, back.Get(site.Id).Construction ?? -1, 1e-6, "site progress saved");
        Assert.Equal(Team, back.Get(site.Id).Team, "team saved");
    }

    static void SnapshotAndMirror()
    {
        var w = Setup();
        w.A.NeedsEnabled = false;
        w.A.Village.Add(Team, Wood, 9);
        var snap = w.A.Snapshot();
        Assert.True(snap.NeedsEnabled == false, "needs in snapshot");
        // Through JSON like the network does.
        var opts = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var back = JsonSerializer.Deserialize<WorldSnapshot>(JsonSerializer.Serialize(snap, opts), opts);
        var mirror = new ClientMirror(new WorldChanges(5), new PileStore(), new Inventory(8), 2, _ => { });
        mirror.ApplySnapshot(back);
        Assert.Equal(9, mirror.Village.Count(Team, Wood), "stockpile from the snapshot");
        Assert.False(mirror.NeedsEnabled, "needs off from the snapshot");
        int changed = 0;
        mirror.Village.Changed += _ => changed++;
        w.Sink.Events.Clear();
        w.A.VillageDeposit(Team, Apple, 2);
        foreach (var e in w.Sink.Of<VillageEvent>())
        {
            var json = JsonSerializer.Serialize<GameEvent>(e, opts);
            mirror.Deliver(JsonSerializer.Deserialize<GameEvent>(json, opts));
        }
        Assert.Equal(24, mirror.Village.Count(Team, Food), "delta event");
        Assert.Equal(9, mirror.Village.Count(Team, Wood), "other entries kept");
        Assert.True(changed >= 1, "Changed raised");
        var older = new WorldSnapshot();
        var m2 = new ClientMirror(new WorldChanges(5), new PileStore(), new Inventory(8), 2, _ => { });
        m2.ApplySnapshot(older);
        Assert.True(m2.NeedsEnabled, "older servers: needs on");
    }

    static void NeedsOff()
    {
        var w = Setup();
        var v = w.A.VitalsOf(Me);
        v.Set(60, 40);
        w.A.NeedsEnabled = false;
        w.A.Tick(1);
        Assert.Near(PlayerVitals.Max, v.Food, 1e-3, "food full");
        Assert.Near(PlayerVitals.Max, v.Water, 1e-3, "water full");
        for (int i = 0; i < 100; i++) w.A.Tick(10);
        Assert.Near(PlayerVitals.Max, v.Food, 1e-3, "no decay");
        w.A.NeedsEnabled = true;
        w.A.Tick(60);
        Assert.True(v.Food < PlayerVitals.Max, "decay when on");
    }
}
