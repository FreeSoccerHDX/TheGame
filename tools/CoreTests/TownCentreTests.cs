using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.CoreTests;

/// <summary>Town centre services (0.13): water stock and its capacity, the well, drinking from the stock, taking items out.</summary>
public static class TownCentreTests
{
    const int Me = NetConst.HostNetId, Team = VillageRules.DefaultTeam;
    const string Wood = "item.wood", Water = VillageRules.Water;

    public static void Register(Action<string, Action> add)
    {
        add("towncentre: water stock capacity from town centre and storehouses (sites do not count); start stock has water", WaterCapacity);
        add("towncentre: withdraw takes real items into the inventory (amount, space, reach); Nahrung and Wasser stay", Withdraw);
        add("towncentre: drinking raises water over several seconds and pays from the water stock; leftovers go back", DrinkFromStock);
        add("towncentre: drinking is refused with an empty stock, stops when the stock runs out, when walking away and with needs off", DrinkLimits);
        add("towncentre: a well with a worker fills the water stock up to the capacity, also in the coarse far simulation", WellFills);
        add("towncentre: a well is staffed with \"Nahrung\" off (at least Niedrig), but not when every job is off", WellAlwaysStaffed);
        add("towncentre: an old village without water gets the start water once (flag saved), a village with water keeps its stock", StartWaterOnce);
        add("towncentre 0.31: the hero drinks at a finished well for free; the town centre refers to the well; no hero work at the well", DrinkAtWell);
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

    /// <summary>A finished town centre at (0, 0) (4×4) and, unless far, the player just in front of it.</summary>
    static World Setup(bool player = true)
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        var w = new World { Sink = new Sink(), Inv = new Inventory(24), Changes = new WorldChanges(5) { Now = 100 } };
        w.A = new GameAuthority(w.Changes, new PileStore(), new NoNodes()) { Sink = w.Sink, GroundAt = (x, z) => 2f };
        w.Tc = w.A.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = 0, Z = 0, Team = Team });
        if (player) w.A.AddPlayer(Me, w.Inv, 2, 5.5);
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

    // ---------------------------------------------------------------- tests

    static void WaterCapacity()
    {
        var w = Setup();
        Assert.Equal(100, w.A.StorageCapacity(Team, Water), "town centre: 100 water");
        var lager = w.A.Buildings.Add(new Building { Def = VillageRules.Storehouse, X = 10, Z = 0, Team = Team });
        Assert.Equal(150, w.A.StorageCapacity(Team, Water), "storehouse +50");
        lager.Construction = 0f;
        Assert.Equal(100, w.A.StorageCapacity(Team, Water), "a storehouse site does not count");
        Assert.Equal(int.MaxValue, StorageRules.Capacity(new List<Building>(), Team, Water), "no storage building: no limit");
        Assert.True(VillageRules.StartStock.TryGetValue(Water, out int start) && start > 0 && start <= 100, "a new village starts with water");
        Assert.Equal("Wasser", VillageRules.NameOf(Water), "name");
        Assert.True(VillageRules.BarKeys.Contains(Water), "shown in the resource bar");
        Assert.False(VillageRules.CanWithdraw(Water) || VillageRules.CanWithdraw(VillageRules.Food), "abstract keys cannot be taken out");
        var well = BuildingDatabase.Get(VillageRules.Well);
        Assert.True(well != null && well.WorkerSlots == 1 && string.IsNullOrEmpty(well.Age) && well.Cost.Count > 0, "well: cheap, first age, one worker");
    }

    static void Withdraw()
    {
        var w = Setup();
        w.A.Village.Add(Team, Wood, 30);
        w.A.Village.Add(Team, VillageRules.Food, 50);
        w.A.Handle(Me, new VillageWithdrawCommand(w.Tc.Id, Wood, 10));
        Assert.Equal(10, w.Inv.Count(Wood), "10 wood in the inventory");
        Assert.Equal(20, Stock(w, Wood), "20 left in the stockpile");
        Assert.True(w.Sink.Of<InventorySyncEvent>().Count > 0 && w.Sink.Of<VillageEvent>().Any(e => e.Items?.GetValueOrDefault(Wood) == 20), "inventory and stockpile synced");
        w.A.Handle(Me, new VillageWithdrawCommand(w.Tc.Id, VillageRules.Food, 10));
        w.A.Handle(Me, new VillageWithdrawCommand(w.Tc.Id, Water, 10));
        Assert.Equal(50, Stock(w, VillageRules.Food), "Nahrung stays");
        w.A.Handle(Me, new VillageWithdrawCommand(w.Tc.Id, Wood, -5));
        Assert.Equal(20, Stock(w, Wood), "negative amount ignored");
        // Inventory space: fill all but one stack of room.
        var inv = w.Inv;
        int stack = ItemDatabase.StackSizeOf("item.stone");
        for (int i = 0; i < 23; i++) inv.Add("item.stone", stack);
        int space = inv.SpaceFor(Wood);
        w.A.Village.Add(Team, Wood, 200);
        int before = Stock(w, Wood);
        w.A.Handle(Me, new VillageWithdrawCommand(w.Tc.Id, Wood, 100000));
        Assert.Equal(before - space, Stock(w, Wood), "only what fits is taken");
        Assert.Equal(0, inv.SpaceFor(Wood), "inventory full now");
        // Too far away.
        w.A.UpdatePosition(Me, 40, 40, false);
        int s = Stock(w, Wood);
        inv.Remove("item.stone", stack);
        w.A.Handle(Me, new VillageWithdrawCommand(w.Tc.Id, Wood, 5));
        Assert.Equal(s, Stock(w, Wood), "refused far away");
        Assert.Equal(GameAuthority.TextTooFar, w.Sink.LastNotice, "too far notice");
    }

    static void DrinkFromStock()
    {
        var w = Setup();
        w.A.Village.Add(Team, Water, 60);
        var v = w.A.VitalsOf(Me);
        v.Set(v.Food, 30f);
        w.A.Handle(Me, new TownDrinkCommand(w.Tc.Id));
        Assert.True(w.A.IsDrinkingAtTownCentre(Me), "drinking started");
        var start = w.Sink.Of<TownDrinkEvent>().LastOrDefault();
        Assert.True(start != null && start.Active && start.PerSecond > 0, "start event");
        Run(w, 3.0);
        Assert.True(v.Water > 40f && v.Water < 80f, $"rises over time, not at once (water {v.Water})");
        Assert.True(Stock(w, Water) < 60, "stock goes down while drinking");
        Run(w, 10.0, until: () => !w.A.IsDrinkingAtTownCentre(Me));
        Assert.Equal(PlayerVitals.Max, v.Water, "full at the end");
        Assert.False(w.A.IsDrinkingAtTownCentre(Me), "drinking ended");
        int paid = 60 - Stock(w, Water);
        Assert.True(paid >= 35 && paid <= 36, $"70 points (+ decay meanwhile) cost 35..36 units, leftover returned: paid {paid}");
        var end = w.Sink.Of<TownDrinkEvent>().Last();
        Assert.False(end.Active, "end event");
        Assert.Equal(VillageRules.TextDrinkDone, w.Sink.LastNotice, "done notice");
        // Not thirsty: refused.
        w.A.Handle(Me, new TownDrinkCommand(w.Tc.Id));
        Assert.False(w.A.IsDrinkingAtTownCentre(Me), "not thirsty: refused");
        // Coarse steps (dt 1 s) pay the same.
        v.Set(v.Food, 50f);
        w.A.Village.Add(Team, Water, 30);
        int s0 = Stock(w, Water);
        w.A.Handle(Me, new TownDrinkCommand(w.Tc.Id));
        Run(w, 10, dt: 1.0, until: () => !w.A.IsDrinkingAtTownCentre(Me));
        Assert.Equal(PlayerVitals.Max, v.Water, "full with 1 s steps");
        Assert.True(s0 - Stock(w, Water) is >= 25 and <= 26, $"50 points cost 25..26 units: {s0} -> {Stock(w, Water)}");
    }

    static void DrinkLimits()
    {
        var w = Setup();
        var v = w.A.VitalsOf(Me);
        v.Set(v.Food, 30f);
        // Empty stock.
        w.A.Handle(Me, new TownDrinkCommand(w.Tc.Id));
        Assert.False(w.A.IsDrinkingAtTownCentre(Me), "empty stock: refused");
        Assert.Equal(VillageRules.TextNoWaterStock, w.Sink.LastNotice, "„Kein Wasser im Lager“");
        // The stock runs out while drinking.
        w.A.Village.Add(Team, Water, 5);
        w.A.Handle(Me, new TownDrinkCommand(w.Tc.Id));
        Run(w, 5.0, until: () => !w.A.IsDrinkingAtTownCentre(Me));
        Assert.False(w.A.IsDrinkingAtTownCentre(Me), "stopped when the stock ran out");
        Assert.Near(40, v.Water, 0.6, "5 units = 10 points");
        Assert.Equal(0, Stock(w, Water), "stock used up");
        Assert.Equal(VillageRules.TextNoWaterStock, w.Sink.LastNotice, "notice when it runs out");
        // Walking away stops it.
        w.A.Village.Add(Team, Water, 50);
        w.A.Handle(Me, new TownDrinkCommand(w.Tc.Id));
        Run(w, 1.0);
        float mid = v.Water;
        w.A.UpdatePosition(Me, 2, 30, false);
        Run(w, 0.2);
        Assert.False(w.A.IsDrinkingAtTownCentre(Me), "walking away stops drinking");
        Run(w, 2.0);
        Assert.True(v.Water <= mid + 3f, "no more water after walking away");
        // Far away from the start: refused.
        w.A.Handle(Me, new TownDrinkCommand(w.Tc.Id));
        Assert.False(w.A.IsDrinkingAtTownCentre(Me), "too far: refused");
        // Stop command.
        w.A.UpdatePosition(Me, 2, 5.5, false);
        w.A.Handle(Me, new TownDrinkCommand(w.Tc.Id));
        Assert.True(w.A.IsDrinkingAtTownCentre(Me), "drinking again");
        w.A.Handle(Me, new TownDrinkCommand(w.Tc.Id, true));
        Assert.False(w.A.IsDrinkingAtTownCentre(Me), "stopped by command");
        // Needs off.
        w.A.NeedsEnabled = false;
        w.A.Handle(Me, new TownDrinkCommand(w.Tc.Id));
        Assert.False(w.A.IsDrinkingAtTownCentre(Me), "needs off: refused");
        Assert.Equal(VillageRules.TextNeedsOff, w.Sink.LastNotice, "needs off notice");
        // Commands survive the wire.
        foreach (GameCommand c in new GameCommand[] { new TownDrinkCommand(7, true), new VillageWithdrawCommand(7, Wood, 3), new DebugVitalsCommand(50, 20) })
            Assert.Equal(c, System.Text.Json.JsonSerializer.Deserialize<GameCommand>(System.Text.Json.JsonSerializer.Serialize(c, NetCodec.Options), NetCodec.Options), $"round trip {c.GetType().Name}");
    }

    static void WellAlwaysStaffed()
    {
        var w = Setup(player: false);
        Assert.Equal(JobRules.Low, JobRules.WorkPriority(VillageRules.Well, 0, true), "rule: wells at least Niedrig");
        Assert.Equal(0, JobRules.WorkPriority(VillageRules.Well, 0, false), "rule: all off stays off");
        Assert.Equal(0, JobRules.WorkPriority(FoodRules.Field, 0, true), "rule: other food buildings follow Nahrung");
        Assert.Equal(JobRules.High, JobRules.WorkPriority(VillageRules.Well, JobRules.High, true), "rule: a higher priority stays");
        // "Nahrung" off, something else on: the well gets a worker, a field does not.
        w.A.SetJobPriorities(Team, new Dictionary<string, int> { ["wood"] = 0, ["stone"] = 0, ["food"] = 0, ["build"] = 0, ["transport"] = 1 });
        var well = w.A.Buildings.Add(new Building { Def = VillageRules.Well, X = 8, Z = 0, Team = Team });
        var field = w.A.Buildings.Add(new Building { Def = FoodRules.Field, X = 14, Z = 0, Team = Team });
        var f = well.GetFootprint();
        w.A.SpawnWorker(Team, f.CenterX, f.Z0 - 1.0);
        w.A.SpawnWorker(Team, f.CenterX + 1, f.Z0 - 1.0);
        Run(w, 20);
        Assert.Equal(1, w.A.WorkersAt(well.Id), "the job board staffs the well with Nahrung off");
        Assert.Equal(0, w.A.WorkersAt(field.Id), "the field stays empty with Nahrung off");
        int a = Stock(w, Water);
        Run(w, 10);
        Assert.True(Stock(w, Water) > a, $"the well draws water: {a} -> {Stock(w, Water)}");
        // Switching Nahrung off again (other jobs on) keeps the well worker.
        w.A.SetJobPriorities(Team, new Dictionary<string, int> { ["food"] = 0, ["wood"] = 1 });
        Run(w, 2);
        Assert.Equal(1, w.A.WorkersAt(well.Id), "the well worker stays when Nahrung goes off");
        // Every job off: the well worker stops too.
        w.A.SetJobPriorities(Team, JobRules.OffPriorities);
        Run(w, 2);
        Assert.Equal(0, w.A.WorkersAt(well.Id), "all off: nobody at the well");
    }

    static void StartWaterOnce()
    {
        var w = Setup(player: false);
        var store = w.A.Village;
        // An old 0.12 village: no water, no flag.
        Assert.False(store.StartWaterGiven(Team), "no flag at the start");
        int start = VillageRules.StartStock[Water];
        Assert.Equal(start, w.A.EnsureStartWater(Team), "the start water is given once");
        Assert.Equal(start, Stock(w, Water), "in the stock");
        store.Take(Team, Water, start);
        Assert.Equal(0, w.A.EnsureStartWater(Team), "not a second time");
        Assert.Equal(0, Stock(w, Water), "the empty stock stays empty");
        // The flag survives saving and loading.
        string dir = Path.Combine(Path.GetTempPath(), "ms_core_startwater_" + Guid.NewGuid().ToString("N"));
        try
        {
            store.Save(dir);
            var loaded = new VillageStore();
            loaded.Load(dir);
            Assert.True(loaded.StartWaterGiven(Team), "flag saved");
            // A village file without the flag (0.12) loads with false.
            File.WriteAllText(Path.Combine(dir, VillageStore.FileName), "{\"Version\":1,\"Teams\":[{\"Team\":1,\"Items\":{\"item.wood\":5}}]}");
            loaded.Load(dir);
            Assert.False(loaded.StartWaterGiven(Team), "0.12 file: no flag");
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
        // A village that already has water only gets the flag.
        var w2 = Setup(player: false);
        w2.A.Village.Add(Team, Water, 7);
        Assert.Equal(0, w2.A.EnsureStartWater(Team), "water there: nothing given");
        Assert.True(w2.A.Village.StartWaterGiven(Team) && Stock(w2, Water) == 7, "flag set, stock unchanged");
    }

    static void WellFills()
    {
        foreach (bool far in new[] { false, true })
        {
            var w = Setup(player: !far);
            w.A.SetJobPriorities(Team, new Dictionary<string, int> { ["wood"] = 0, ["stone"] = 0, ["food"] = JobRules.MaxPriority, ["build"] = 0, ["transport"] = 0 });
            var well = w.A.Buildings.Add(new Building { Def = VillageRules.Well, X = 8, Z = 0, Team = Team });
            var f = well.GetFootprint();
            w.A.SpawnWorker(Team, f.CenterX, f.Z0 - 1.0);
            Run(w, 20);
            Assert.True(w.A.WorkersAt(well.Id) == 1, $"the job board employs a worker at the well (far {far})");
            int a = Stock(w, Water);
            Run(w, 20);
            int b = Stock(w, Water);
            Assert.True(b - a >= 8 && b - a <= 11, $"about 0.5 water per second (far {far}): {a} -> {b}");
            // No worker, no water.
            w.A.SetJobPriorities(Team, new Dictionary<string, int> { ["food"] = 0 });
            w.A.OrderUnits(Me, new UnitOrderCommand(w.A.Units.All.Select(u => u.Id).ToList(), UnitOrder.Idle, 0, 0));
            Run(w, 2);
            int c = Stock(w, Water);
            Run(w, 10);
            Assert.Equal(c, Stock(w, Water), $"without a worker the stock stays (far {far})");
            // Full stock: the worker waits, the stock stays at the capacity.
            w.A.Village.Add(Team, Water, 100 - Stock(w, Water));
            w.A.SetJobPriorities(Team, new Dictionary<string, int> { ["food"] = JobRules.MaxPriority });
            Run(w, 30);
            Assert.Equal(100, Stock(w, Water), $"never above the capacity (far {far})");
        }
    }

    static void DrinkAtWell()
    {
        var w = Setup();
        w.A.NeedsEnabled = true;
        w.A.Village.Add(Team, Water, 60);
        int stock0 = Stock(w, Water);
        var v = w.A.VitalsOf(Me);
        // Without a well the town centre still serves (the start, old worlds).
        Assert.True(VillageRules.TownCentreDrinkAllowed(w.A.Buildings.All, Team), "no well yet: the town centre serves");
        var site = w.A.Buildings.Add(new Building { Def = VillageRules.Well, X = 3, Z = 6, Team = Team, Construction = 0.2f });
        Assert.True(VillageRules.TownCentreDrinkAllowed(w.A.Buildings.All, Team), "a well site does not count");
        v.Set(v.Food, 30f);
        w.A.Handle(Me, new TownDrinkCommand(site.Id));
        Assert.False(w.A.IsDrinkingAtTownCentre(Me), "no drinking at a well site");
        site.Construction = null;
        Assert.False(VillageRules.TownCentreDrinkAllowed(w.A.Buildings.All, Team), "a finished well takes over");
        // At the town centre: refused with the hint to the well.
        w.A.Handle(Me, new TownDrinkCommand(w.Tc.Id));
        Assert.False(w.A.IsDrinkingAtTownCentre(Me), "the town centre refuses once there is a well");
        Assert.Equal(VillageRules.TextUseWell, w.Sink.LastNotice, "hint to the well");
        // At the well: the water rises over a few seconds, free (the stock stays).
        w.A.Handle(Me, new TownDrinkCommand(site.Id));
        Assert.True(w.A.IsDrinkingAtTownCentre(Me) && w.A.DrinkingAt(Me) == site.Id, "drinking at the well");
        // 0.36: sips in a fixed rhythm: nothing before the first sip of the gesture, then one sip every WellSipSeconds.
        Run(w, 1.0);
        Assert.True(v.Water < 30.5f, $"no water before the first sip ({v.Water:0.0})");
        var sipTimes = new List<double>();
        float last = v.Water;
        double clock = 1.0;
        while (clock < 12 && w.A.IsDrinkingAtTownCentre(Me))
        {
            Run(w, 0.1);
            clock += 0.1;
            if (v.Water > last + 1f) sipTimes.Add(clock);
            last = v.Water;
        }
        Assert.True(sipTimes.Count >= 2, $"several sips ({sipTimes.Count})");
        Assert.Near(VillageRules.WellSipPhase * VillageRules.WellSipSeconds, sipTimes[0], 0.11, "first sip at the sip of the gesture");
        for (int i = 1; i < sipTimes.Count; i++)
            Assert.Near(VillageRules.WellSipSeconds, sipTimes[i] - sipTimes[i - 1], 0.11, $"sip {i} in the fixed rhythm");
        Assert.True(w.Sink.Of<VitalsEvent>().Count() >= sipTimes.Count, "every sip is reported at once");
        Assert.Equal(0, VillageRules.WellSipsDue(1.0), "rule: no sip before the phase");
        Assert.Equal(1, VillageRules.WellSipsDue(1.5), "rule: first sip");
        Assert.Equal(2, VillageRules.WellSipsDue(1.44 + 2.4), "rule: second sip exactly one rhythm later");
        Run(w, 12, until: () => !w.A.IsDrinkingAtTownCentre(Me));
        Assert.Near(PlayerVitals.Max, v.Water, 0.01, "full after a few seconds");
        Assert.Equal(stock0, Stock(w, Water), "the well's water is free (stock unchanged)");
        Assert.Equal(VillageRules.TextDrinkDone, w.Sink.LastNotice, "done notice");
        // Walking away stops it.
        v.Set(v.Food, 20f);
        w.A.Handle(Me, new TownDrinkCommand(site.Id));
        w.A.UpdatePosition(Me, 30, 30, false);
        Run(w, 0.5);
        Assert.False(w.A.IsDrinkingAtTownCentre(Me), "walking away stops drinking at the well");
        // The hero does not work at the well (workers do).
        w.A.UpdatePosition(Me, 2, 5.5, false);
        w.A.Handle(Me, new HeroWorkCommand(site.Id));
        Assert.Equal(VillageRules.TextWellNoWork, w.Sink.LastNotice, "no hero work at the well");
        // Needs off: refused.
        w.A.NeedsEnabled = false;
        w.A.Handle(Me, new TownDrinkCommand(site.Id));
        Assert.False(w.A.IsDrinkingAtTownCentre(Me), "needs off: no drinking");
    }
}
