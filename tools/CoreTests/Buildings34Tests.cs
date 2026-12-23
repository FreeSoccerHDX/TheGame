using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>
/// 0.34 (agent B) buildings and workers: the hero works only on the field, the mill (6 grain → 1 bread in 30 s) and the
/// bread recipe at the workbench, the sawyers inside the sawmill, sleeping workers (houses, night, long waits, far
/// simulation, save) and the timed tear-down (hero, workers, refund at 100 %, cancel, save).
/// </summary>
public static class Buildings34Tests
{
    const int Me = NetConst.HostNetId;
    const int Team = VillageRules.DefaultTeam;

    public static void Register(Action<string, Action> add)
    {
        add("buildings34: the hero works (Mitarbeiten) only on the field; mill 6 grain → 1 bread in 30 s; bread by hand at the workbench (12 grain, 40 s)", Rules);
        add("buildings34: the sawyers work inside the sawmill (hidden) and come out when the logs are used up", SawmillInside);
        add("buildings34: a worker waiting more than a game hour at the mill sleeps in a house and wakes when grain comes", SleepAfterLongWait);
        add("buildings34: a field worker with nothing to do at night sleeps in a house, wakes in the morning; no house = he stays; an order wakes", SleepAtNight);
        add("buildings34: sleeping works in the far simulation; a frozen clock sends nobody home; Unit.Home is saved (sync = capture)", SleepFarAndSave);
        add("buildings34: tear-down takes half the build time, the hero and workers work on it, refund only at 100 %; cancel; sites at once", DemolishTimed);
        add("buildings34: Building.Demolish is synced and saved (sync = capture); without TimedDemolish the old instant tear-down stays", DemolishSave);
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

    static (GameAuthority A, WorldChanges C, Sink S, Inventory Inv) Setup(double hour = 10, bool far = false, bool clock = true)
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        ItemDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "items.json")));
        var changes = new WorldChanges(9) { Now = 100 };
        var sink = new Sink();
        var inv = new Inventory(24);
        var a = new GameAuthority(changes, new PileStore(), new NoNodes()) { Sink = sink, GroundAt = (x, z) => 2f, Events = new EventBus() };
        a.ConstructionSites = null;
        if (clock) a.Clock = new WorldClock(1, 24 + hour, 2.4) { WeatherOverride = WeatherKind.Clear }; // 1 game hour = 6 s
        a.AddPlayer(Me, inv, far ? 3000 : 0, far ? 3000 : 0);
        a.SetJobPriorities(Team, new Dictionary<string, int> { ["wood"] = 0, ["stone"] = 0, ["food"] = 0, ["build"] = 0, ["transport"] = 0 });
        return (a, changes, sink, inv);
    }

    static void Run(GameAuthority a, WorldChanges c, double seconds, Func<bool> until = null)
    {
        for (double t = 0; t < seconds; t += 0.05)
        {
            c.Now += 0.05;
            a.Tick(0.05);
            if (until != null && until()) return;
        }
    }

    static Unit Order(GameAuthority a, Building b, double dx = 3, double dz = -3)
    {
        var f = b.GetFootprint();
        long id = a.SpawnWorker(Team, f.CenterX + dx, f.Z0 + dz);
        a.Handle(Me, new UnitOrderCommand(new List<long> { id }, UnitOrder.Build, f.CenterX, f.CenterZ, null, b.Id));
        return a.Units.Get(id);
    }

    static void Rules()
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        Assert.True(HeroWorkRules.HeroMayWork(FoodRules.Field), "field: Mitarbeiten");
        foreach (var id in new[] { FoodRules.Mill, FoodRules.Forester, FoodRules.Gatherer, FoodRules.Fisher, FoodRules.Hunter, MineRules.Mine, HerdRules.Coop, HerdRules.Pasture, VillageRules.Well, SawmillRules.Sawmill })
        {
            Assert.False(HeroWorkRules.HeroMayWork(id), id + ": no Mitarbeiten");
            Assert.True(BuildingRoleRules.IsWorkBuilding(BuildingDatabase.Get(id)) == HeroWorkRules.CanWork(BuildingDatabase.Get(id)), id + ": the window still opens like before");
        }
        Assert.Equal(6, FoodRules.GrainPerBread, "6 grain per bread");
        Assert.Equal(30.0, FoodRules.MillSeconds, "30 s at level 1");
        var r = WorkRecipe.Of(FoodRules.Mill);
        Assert.True(r.InputCount == 6 && r.Seconds == 30, "the mill's recipe");
        Assert.True(BuildingUseRules.AcceptsPlayerItem(BuildingDatabase.Get(FoodRules.Mill), FoodRules.Grain), "grain into the mill by hand");
        Assert.True(BuildingUseRules.AcceptsPlayerItem(BuildingDatabase.Get(SawmillRules.Sawmill), SawmillRules.Wood), "logs into the sawmill by hand");
        Assert.False(BuildingUseRules.AcceptsSomePlayerItems(BuildingDatabase.Get(FoodRules.Field)), "the field takes nothing (no inputs)");
        RecipeDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "recipes.json")));
        var bread = RecipeDatabase.Get("recipe.bread_hand");
        Assert.True(bread != null, "recipe.bread_hand exists");
        Assert.Equal("workbench", bread.Station, "at the workbench");
        Assert.True(bread.Inputs.Count == 1 && bread.Inputs[0].Item == FoodRules.Grain && bread.Inputs[0].Count == 12, "12 grain");
        Assert.True(bread.Outputs.Count == 1 && bread.Outputs[0].Item == FoodRules.Bread && bread.Outputs[0].Count == 1, "1 bread");
        Assert.Equal(40.0, (double)bread.Duration, "40 s");
    }

    static void SawmillInside()
    {
        var (a, c, _, _) = Setup(clock: false);
        var mill = a.Buildings.Add(new Building { Def = SawmillRules.Sawmill, X = 4, Z = 4, Team = Team });
        a.InsertInto(mill, SawmillRules.Wood, 2);
        var u = Order(a, mill);
        bool inside = false, cameOut = false;
        a.WorkplaceEntered += (w, b, @in) => cameOut |= !@in && w.Id == u.Id;
        Run(a, c, 3 * SawmillRules.SawSeconds + 10, () =>
        {
            inside |= u.Activity == UnitActivity.Inside;
            return GameAuthority.StoredCount(mill, SawmillRules.Planks) >= 2 * SawmillRules.PlanksPerUnit && u.Activity != UnitActivity.Inside;
        });
        Assert.True(inside, "the sawyer worked inside (hidden)");
        Assert.Equal(2 * SawmillRules.PlanksPerUnit, GameAuthority.StoredCount(mill, SawmillRules.Planks), "2 logs -> 8 planks");
        Assert.True(cameOut && u.Activity != UnitActivity.Inside, "he came out when the logs were used up");
        Assert.True(a.WorksInside(SawmillRules.Sawmill) && a.WorksInside(FoodRules.Mill) && !a.WorksInside(FoodRules.Field) && !a.WorksInside(FoodRules.Forester), "closed vs open workplaces");
    }

    static void SleepAfterLongWait()
    {
        var (a, c, _, _) = Setup(hour: 10);
        a.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = -20, Z = 0, Team = Team });
        var house = a.Buildings.Add(new Building { Def = VillageRules.House, X = 12, Z = 4, Team = Team });
        var mill = a.Buildings.Add(new Building { Def = FoodRules.Mill, X = 4, Z = 4, Team = Team });
        var u = Order(a, mill);
        Run(a, c, 4);
        Assert.True(u.Order == UnitOrder.Work && u.Target == mill.Id && u.Home == 0, "employed, waiting at the door");
        Run(a, c, 3); // half an hour
        Assert.Equal(0L, u.Home, "not home before an hour");
        bool asleep = false;
        Run(a, c, 12, () => asleep = u.Home == house.Id && u.Activity == UnitActivity.Inside);
        Assert.True(asleep, $"asleep in the house after an hour of waiting (home {u.Home}, activity {u.Activity})");
        Assert.Equal(SleepRules.TextAsleep, UnitRules.JobText(u), "panel text");
        Assert.Equal((1, 0), a.SleepCounts(Team), "counted");
        Assert.True(u.Order == UnitOrder.Work && u.Target == mill.Id, "still employed at the mill");
        Assert.Equal(0, a.WorkersAt(mill.Id), "not counted at work while away");
        // Grain comes: he wakes (check every few seconds) and grinds inside the mill.
        a.InsertInto(mill, FoodRules.Grain, FoodRules.GrainPerBread);
        bool woke = false, back = false;
        Run(a, c, 30, () =>
        {
            woke |= u.Home == 0;
            back = woke && u.Activity == UnitActivity.Inside && u.Home == 0;
            return back;
        });
        Assert.True(woke && back, $"woke and went back into the mill (home {u.Home}, activity {u.Activity})");
        Assert.True(a.SleepsStarted == 1 && a.SleepsEnded == 1, "one sleep");
    }

    static void SleepAtNight()
    {
        var (a, c, _, _) = Setup(hour: 22);
        Assert.True(SleepRules.IsNight(a.Clock.Night), "22:00 is night");
        a.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = -20, Z = 0, Team = Team });
        var house = a.Buildings.Add(new Building { Def = VillageRules.House, X = 14, Z = 2, Team = Team });
        var field = a.Buildings.Add(new Building { Def = FoodRules.Field, X = 2, Z = 2, Team = Team });
        field.Food = new FoodState { Sown = c.Now }; // sown: nothing to do while it grows
        var u = Order(a, field);
        u.Auto = true; // 0.49: the village's farmer; one the player placed tends the field at night too
        bool asleep = false;
        Run(a, c, 15, () => asleep = u.Home == house.Id && u.Activity == UnitActivity.Inside);
        Assert.True(asleep, $"the field worker sleeps at night (home {u.Home}, activity {u.Activity}, order {u.Order})");
        Run(a, c, 6);
        Assert.True(u.Home == house.Id && u.Activity == UnitActivity.Inside, "asleep all night");
        // Morning: he wakes and goes back to the field.
        a.Clock.TotalHours += 10; // 08:00
        Assert.False(SleepRules.IsNight(a.Clock.Night), "08:00 is day");
        bool woke = false;
        Run(a, c, 10, () => woke = u.Home == 0 && u.Activity != UnitActivity.Inside);
        Assert.True(woke, "woke in the morning");
        Assert.True(u.Order == UnitOrder.Work && u.Target == field.Id, "back to the field");

        // A player's order wakes a sleeper at once.
        a.Clock.TotalHours += 14; // 22:00
        Run(a, c, 15, () => u.Home != 0 && u.Activity == UnitActivity.Inside);
        Assert.True(u.Home != 0, "asleep again");
        a.Handle(Me, new UnitOrderCommand(new List<long> { u.Id }, UnitOrder.Move, 0, -5));
        Assert.True(u.Home == 0 && u.Activity != UnitActivity.Inside, "the order woke him");

        // No house with a free place: he waits at the field as before.
        var (b, cb, _, _) = Setup(hour: 22);
        var f2 = b.Buildings.Add(new Building { Def = FoodRules.Field, X = 2, Z = 2, Team = Team });
        f2.Food = new FoodState { Sown = cb.Now };
        var w = Order(b, f2);
        Run(b, cb, 15);
        Assert.True(w.Home == 0 && w.Activity != UnitActivity.Inside && w.Order == UnitOrder.Work, "no house: stays at the field");
        // A full house (5 places) takes nobody more.
        var h = b.Buildings.Add(new Building { Def = VillageRules.House, X = 14, Z = 2, Team = Team });
        var sleepers = Enumerable.Range(0, 6).Select(i => b.Units.Get(b.SpawnWorker(Team, 30 + i, 30))).ToList();
        int sent = sleepers.Count(s => b.GoHome(s));
        Assert.Equal(5, sent, "5 places in a house");
    }

    static void SleepFarAndSave()
    {
        // Far simulation: the player is 3 km away.
        var (a, c, _, _) = Setup(hour: 22, far: true);
        var house = a.Buildings.Add(new Building { Def = VillageRules.House, X = 14, Z = 2, Team = Team });
        var field = a.Buildings.Add(new Building { Def = FoodRules.Field, X = 2, Z = 2, Team = Team });
        field.Food = new FoodState { Sown = c.Now };
        var u = Order(a, field);
        u.Auto = true; // 0.49: whom the player placed works on at night
        bool asleep = false;
        Run(a, c, 25, () => asleep = u.Home == house.Id && u.Activity == UnitActivity.Inside);
        Assert.True(asleep, $"far: asleep in the house (home {u.Home}, activity {u.Activity}, x {u.X:0.0} z {u.Z:0.0})");
        Assert.True(a.UnitStats.CoarseSteps > 0, "the far worker ran coarse steps");
        a.Clock.TotalHours += 10;
        bool woke = false;
        Run(a, c, 12, () => woke = u.Home == 0);
        Assert.True(woke, "far: woke in the morning");

        // Save: Unit.Home round trip, sync = capture.
        a.Clock.TotalHours += 14;
        Run(a, c, 25, () => u.Home != 0 && u.Activity == UnitActivity.Inside);
        Assert.True(u.Home == house.Id, "asleep before the save");
        string folder = Program.NewTempFolder("sleep_save"), cap = Program.NewTempFolder("sleep_cap");
        a.Units.Save(folder);
        a.Units.CaptureSave(cap).WriteNow();
        Assert.True(File.ReadAllBytes(Path.Combine(folder, UnitStore.FileName)).SequenceEqual(File.ReadAllBytes(Path.Combine(cap, UnitStore.FileName))), "units: sync = capture");
        var back = new UnitStore();
        back.Load(folder);
        Assert.True(back.Get(u.Id)?.Home == house.Id, "Home saved (loading sets Idle; HomeStep walks him back inside)");
        Assert.False(System.Text.Json.JsonSerializer.Serialize(new Unit()).Contains("Home"), "awake units do not write it");
        var copy = new Unit();
        copy.CopyFrom(u);
        Assert.Equal(house.Id, copy.Home, "mirrors copy it");

        // A frozen clock never sends anybody home (the tours run at a fixed 10:00).
        var (b, cb, _, _) = Setup(hour: 10);
        b.Clock.Frozen = true;
        b.Buildings.Add(new Building { Def = VillageRules.House, X = 14, Z = 2, Team = Team });
        var mill = b.Buildings.Add(new Building { Def = FoodRules.Mill, X = 2, Z = 2, Team = Team });
        var w = Order(b, mill);
        Run(b, cb, 30);
        Assert.True(w.Home == 0 && w.Order == UnitOrder.Work, "frozen clock: waits at the mill");
    }

    static void DemolishTimed()
    {
        var (a, c, sink, inv) = Setup(clock: false);
        a.TimedDemolish = true;
        var houseDef = BuildingDatabase.Get(VillageRules.House);
        float total = DemolishRules.Seconds(houseDef);
        Assert.Equal(VillageRules.BuildSeconds(houseDef) / 2f, total, "half the build time");
        var house = a.Buildings.Add(new Building { Def = VillageRules.House, X = 2, Z = 2, Team = Team });
        var f = house.GetFootprint();
        a.UpdatePosition(Me, f.CenterX, f.Z0 - 1.0, false);
        a.Handle(Me, new RemoveBuildingCommand(house.Id));
        Assert.True(a.Buildings.Get(house.Id) != null && house.Demolish == 0f, "it stands, the tear-down started at 0 %");
        Assert.True(sink.Events.OfType<BuildingUpsertEvent>().Any(e => e.Building.Id == house.Id && e.Building.Demolish == 0f), "broadcast with Demolish");
        Assert.Equal(0, inv.Count("item.wood"), "no refund yet");
        // The hero hammers (one cycle per strike).
        for (int i = 0; i < 3; i++)
        {
            c.Now += VillageRules.HeroCycle + 0.01;
            a.Handle(Me, new HeroBuildCommand(house.Id));
        }
        Assert.True(Math.Abs(house.Demolish.Value - 3f) < 1e-3, $"three strikes = 3 s of work ({house.Demolish})");
        Assert.True(DemolishRules.Progress(house) > 0.2f && DemolishRules.Progress(house) < 0.4f, "progress");
        // An upgrade can not start meanwhile.
        Assert.False(a.StartUpgrade(Me, house.Id), "no upgrade while torn down");
        // A worker with a build order helps; at 100 % the house goes and the wood comes back.
        var u = Order(a, house);
        Assert.Equal(UnitOrder.Build, u.Order, "the worker takes the tear-down as building work");
        bool gone = false;
        Run(a, c, total + 10, () => gone = a.Buildings.Get(house.Id) == null);
        Assert.True(gone, "gone at 100 %");
        // 0.40: the worker did most of it: the goods are his to carry, not in the hero's backpack.
        Assert.Equal(0, inv.Count("item.wood"), "nothing jumps into the backpack");
        Assert.Equal(30, u.CarryCount + a.Piles.All.Sum(p => p.Items.Where(i => i.Item == "item.wood").Sum(i => i.Count)) + (a.Village?.Count(Team, "item.wood") ?? 0), "the house's 30 wood lies there and in his hands");
        Assert.Equal(1, a.DemolishesFinished, "counted");

        // Cancel: nothing lost.
        var h2 = a.Buildings.Add(new Building { Def = VillageRules.House, X = 2, Z = 12, Team = Team });
        var f2 = h2.GetFootprint();
        a.UpdatePosition(Me, f2.CenterX, f2.Z0 - 1.0, false);
        a.Handle(Me, new RemoveBuildingCommand(h2.Id));
        c.Now += 2;
        a.Handle(Me, new HeroBuildCommand(h2.Id));
        Assert.True(h2.Demolish > 0, "work done");
        a.Handle(Me, new RemoveBuildingCommand(h2.Id, Cancel: true));
        Assert.True(a.Buildings.Get(h2.Id) != null && h2.Demolish == null, "cancelled: it stays");
        // A construction site still goes at once with its cost back into the stockpile.
        var site = a.Buildings.Add(new Building { Def = VillageRules.House, X = 12, Z = 12, Team = Team, Construction = 0f });
        var fs = site.GetFootprint();
        a.UpdatePosition(Me, fs.CenterX, fs.Z0 - 1.0, false);
        int wood0 = a.VillageCount(Team, "item.wood");
        a.Handle(Me, new RemoveBuildingCommand(site.Id));
        Assert.True(a.Buildings.Get(site.Id) == null, "site removed at once");
        Assert.True(a.VillageCount(Team, "item.wood") > wood0, "site cost back into the stockpile");
    }

    static void DemolishSave()
    {
        var (a, c, _, inv) = Setup(clock: false);
        a.TimedDemolish = true;
        var house = a.Buildings.Add(new Building { Def = VillageRules.House, X = 2, Z = 2, Team = Team });
        var f = house.GetFootprint();
        a.UpdatePosition(Me, f.CenterX, f.Z0 - 1.0, false);
        a.Handle(Me, new RemoveBuildingCommand(house.Id));
        a.AddDemolishWork(house, 2.5);
        var clone = house.Clone();
        Assert.True(clone.Demolish == 2.5f, "clone keeps it");
        var bytes = NetCodec.Encode(new EventMsg(new BuildingUpsertEvent(house.Clone(), 1)));
        Assert.True(NetCodec.TryDecode(bytes, out var msg, out _) && ((msg as EventMsg)?.Event as BuildingUpsertEvent)?.Building.Demolish == 2.5f, "net keeps it");
        var cmd = NetCodec.Encode(new CommandMsg(new RemoveBuildingCommand(house.Id, true, true)));
        Assert.True(NetCodec.TryDecode(cmd, out var cm, out _) && (cm as CommandMsg)?.Command is RemoveBuildingCommand { Cancel: true, Timed: true }, "command round trip");
        string dir = Program.NewTempFolder("demolish_save"), cap = Program.NewTempFolder("demolish_cap");
        a.Buildings.Save(dir);
        Assert.True(a.Buildings.CaptureSave(cap).Bytes.SequenceEqual(File.ReadAllBytes(Path.Combine(dir, BuildingStore.FileName))), "sync save = capture");
        var store = new BuildingStore();
        store.Load(dir);
        Assert.True(store.Get(house.Id)?.Demolish == 2.5f, "saved");
        Assert.False(System.Text.Json.JsonSerializer.Serialize(new Building { Def = VillageRules.House }).Contains("Demolish"), "not written when none runs");
        // TimedDemolish off (scripted runs): the old instant tear-down, unless the command asks for Timed.
        var (b, cb, _, inv2) = Setup(clock: false);
        var h = b.Buildings.Add(new Building { Def = VillageRules.House, X = 2, Z = 2, Team = Team });
        b.UpdatePosition(Me, f.CenterX, f.Z0 - 1.0, false);
        b.Handle(Me, new RemoveBuildingCommand(h.Id));
        Assert.True(b.Buildings.Get(h.Id) == null && inv2.Count("item.wood") == 30, "instant with refund");
        var h3 = b.Buildings.Add(new Building { Def = VillageRules.House, X = 2, Z = 2, Team = Team });
        b.Handle(Me, new RemoveBuildingCommand(h3.Id, Timed: true));
        Assert.True(b.Buildings.Get(h3.Id) != null && h3.Demolish == 0f, "Timed = true asks for the tear-down over time");
    }
}
