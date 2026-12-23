using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>0.46 (package B): required power. The shipped types are altered in memory, so no test depends on the factory's data.</summary>
public static class Power46Tests
{
    const string Gen = PowerRules.BurnerGenerator, Pole = PowerRules.Pole, Lamp = PowerRules.Lamp, Saw = "building.saw", Wood = "item.wood", Planks = "item.planks";
    const int Team = VillageRules.DefaultTeam;

    public static void Register(Action<string, Action> add)
    {
        add("power46: requiresPower in the data, unaffected types, texts, net round trip", Data);
        add("power46: sharing a supply - full need or nothing, priority, running first, reserve, hold times", Sharing);
        add("power46: required buildings come before lamps; an unservable demand burns no fuel; the window numbers count it", PriorityOverLamps);
        add("power46: no flickering while supply and demand jump every half second", NoFlicker);
        add("power46: a workplace stands still without power (wait reason), works with power, stops again", Workplace);
        add("power46: machines, near and far, make nothing without power and the same with it", NearAndFar);
        add("power46: Kraftwerk - data, research, levels, fuel; runs on with sleeping stokers, stops after they left for good", Plant);
        add("power46: overview per network - production, use, bottleneck, places; only own networks", Overview);
        add("power46: the warning column has one line for all buildings without power", Warning);
    }

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts) { facts = default; return false; }
        public IEnumerable<(ResourceId Id, NodeFacts Facts)> Near(double x, double z, double radius) => Array.Empty<(ResourceId, NodeFacts)>();
    }

    sealed class Sink : IEventSink
    {
        public void Send(int netId, GameEvent e) { }
        public void Broadcast(GameEvent e) { }
    }

    static readonly Dictionary<GameAuthority, WorldChanges> Clocks = new();

    /// <summary>A fresh world with the shipped data; the named types need <paramref name="kw"/> kW (the next Setup reloads the data).</summary>
    static GameAuthority Setup(float kw, params string[] required)
    {
        Reload();
        foreach (string id in required)
        {
            var def = BuildingDatabase.Get(id);
            (def.PowerUse, def.RequiresPower) = (kw, true);
        }
        var changes = new WorldChanges(46) { Now = 500 };
        var a = new GameAuthority(changes, new PileStore(), new NoNodes()) { Sink = new Sink(), GroundAt = (x, z) => 5f, FarSimEnabled = false, Village = new VillageStore() };
        Clocks.Clear();
        Clocks[a] = changes;
        return a;
    }

    static void Reload()
    {
        AttributeDatabase.Reset();
        ItemDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "items.json")));
        RecipeDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "recipes.json")));
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        BuildingDatabase.Get("building.burner_generator").PowerOutput = 10; // the rules of sharing are checked with round numbers (0.49: 16 kW in the game)
    }

    static void Run(GameAuthority a, double seconds, Action every = null, double step = 0.25)
    {
        for (double t = 0; t < seconds - 1e-9; t += step)
        {
            Clocks[a].Now += step;
            a.Tick(step);
            every?.Invoke();
        }
    }

    static Building Place(GameAuthority a, string def, int x, int z)
    {
        var b = new Building { Def = def, X = x, Z = z, Owner = "p1", Team = Team };
        if (BuildingDatabase.Get(def).StorageSlots > 0) b.Storage = new List<SlotData>();
        return a.Buildings.Add(b);
    }

    static void Fuel(Building gen, int logs) => gen.Storage = new List<SlotData> { new() { Slot = 0, Item = Wood, Count = logs } };

    static void Data()
    {
        Reload();
        foreach (var def in BuildingDatabase.All)
            if (def.RequiresPower) Assert.True(PowerNeedRules.Requires(def), $"{def.Id}: requiresPower needs a powerUse");
        var mill = BuildingDatabase.Get(FoodRules.Mill);
        Assert.True(!PowerNeedRules.Requires(mill) && PowerRules.IsIndustry(mill) && PowerNeedRules.Powered(new Building { Def = mill.Id }, mill), "the mill keeps power as an accelerator");
        Assert.False(PowerNeedRules.Requires(BuildingDatabase.Get(SawmillRules.Sawmill)), "the sawmill too");
        Assert.True(PowerNeedRules.Powered(new Building { Def = "building.chest" }), "a chest needs no power");

        BuildingDatabase.LoadFromJson("""{ "buildings": [ { "id": "building.t46", "name": "T", "sizeX": 2, "sizeZ": 2, "powerUse": 40, "requiresPower": true, "workerSlots": 2 }, { "id": "building.bad46", "name": "B", "sizeX": 1, "sizeZ": 1, "requiresPower": true } ] }""");
        var t = BuildingDatabase.Get("building.t46");
        Assert.True(PowerNeedRules.Requires(t) && !PowerRules.IsIndustry(t), "read from json, no accelerator");
        Assert.True(!BuildingDatabase.Get("building.bad46").RequiresPower && BuildingDatabase.Warnings.Any(w => w.Contains("requiresPower")), "requiresPower without powerUse: warning");
        var b = new Building { Def = t.Id, Id = 5, PowerDraw = true };
        Assert.True(!PowerNeedRules.Powered(b, t) && PowerNeedRules.Stopped(b, t), "no power: stands still");
        Assert.Equal(PowerProblem.NotConnected, PowerNeedRules.Problem(b, t, 1), "alone");
        Assert.Equal(PowerProblem.NoSupply, PowerNeedRules.Problem(b, t, 4), "no generator runs");
        b.Power = PowerNeedRules.StoppedShare(30, 40);
        Assert.Near(0.7, b.Power, 1e-4, "share in tenths");
        Assert.Equal(PowerProblem.Shortage, PowerNeedRules.Problem(b, t, 4), "shortage");
        b.Power = PowerNeedRules.StartingShare;
        Assert.True(PowerNeedRules.Problem(b, t, 4) == PowerProblem.Starting && !PowerNeedRules.Powered(b, t), "enough again, starts soon");
        Assert.Equal("Zu wenig Strom", PowerNeedRules.Title(PowerProblem.Shortage), "title");
        var copy = JsonSerializer.Deserialize<Building>(JsonSerializer.Serialize(b.Clone()));
        Assert.True(copy.PowerDraw && Math.Abs(copy.Power - b.Power) < 1e-6, "clone and json keep Power and PowerDraw");
        b.Power = 1;
        Assert.True(PowerNeedRules.Powered(b, t) && !PowerNeedRules.Stopped(b, t), "supplied");
        b.Construction = 0;
        Assert.False(PowerNeedRules.Powered(b, t), "a site never works");
        Reload();
    }

    static PowerClaim Claim(long id, float need, bool wants = true, int priority = 1) => new() { Id = id, Need = need, Wants = wants, Priority = priority };

    static void Sharing()
    {
        var a = Claim(1, 40);
        var b = Claim(2, 40);
        var c = Claim(3, 10);
        var all = new List<PowerClaim> { c, b, a };
        Assert.Near(5, PowerShare.Share(all, 55, 0), 1e-3, "55 kW: 40 + 10, 5 left");
        Assert.True(a.On && !b.On && c.On, "the oldest and the small one that still fits; the second gets nothing at all");
        // more supply: on only after HoldOn
        PowerShare.Share(all, 100, 1);
        PowerShare.Share(all, 100, 1 + PowerNeedRules.HoldOn - 0.5);
        Assert.False(b.On, "waits before it starts");
        PowerShare.Share(all, 100, 1 + PowerNeedRules.HoldOn);
        Assert.True(b.On, "then it starts");
        // a short gap does not stop anything
        PowerShare.Share(all, 0, 20);
        Assert.True(a.On && b.On && c.On, "a gap shorter than HoldOff");
        PowerShare.Share(all, 100, 21);
        PowerShare.Share(all, 0, 30);
        PowerShare.Share(all, 0, 30 + PowerNeedRules.HoldOff);
        Assert.True(!a.On && !b.On && !c.On, "a real outage stops all");
        // the running building keeps its place when an older idle one starts again, and its share between two batches
        var old = Claim(1, 40, wants: false);
        var run = Claim(2, 40);
        var two = new List<PowerClaim> { old, run };
        PowerShare.Share(two, 50, 0);
        Assert.True(run.On && !old.On, "the idle one finds no room");
        run.Wants = false;
        old.Wants = true;
        for (double t = 1; t < PowerNeedRules.PowerReserve; t++) PowerShare.Share(two, 50, t);
        Assert.True(run.On && !old.On, "reserved during a pause");
        for (double t = PowerNeedRules.PowerReserve + 1; t < 40; t++) PowerShare.Share(two, 50, t);
        Assert.True(!run.On && old.On, "a long pause gives it away");
        // priority beats age
        var low = Claim(1, 40, priority: 0);
        var high = Claim(2, 40, priority: 2);
        PowerShare.Share(new List<PowerClaim> { low, high }, 50, 0);
        Assert.True(high.On && !low.On, "high priority first");
    }

    /// <summary>A generator (10 kW), a pole and the consumers around it.</summary>
    static (Building Gen, Building Need, Building Lamp) Net(GameAuthority a)
    {
        var g = Place(a, Gen, 0, 0);
        Place(a, Pole, 3, 0);
        return (g, Place(a, "building.furnace", 5, 0), Place(a, Lamp, 4, 3));
    }

    static void PriorityOverLamps()
    {
        var a = Setup(9, "building.furnace");
        a.RegisterPowerWish("building.furnace", (_, _) => true);
        var (g, need, lamp) = Net(a);
        a.RecomputePower();
        Assert.True(!a.HasRequiredPower(need) && PowerNeedRules.Stopped(need, BuildingDatabase.Get(need.Def)), "no fuel: stands still and says so");
        Assert.Near(0, need.Power, 1e-6, "no power");
        Fuel(g, 10);
        Run(a, 1);
        Assert.Near(PowerNeedRules.StartingShare, need.Power, 1e-4, "starting");
        Assert.False(a.HasRequiredPower(need), "not at once");
        Run(a, PowerNeedRules.HoldOn + 0.5);
        Assert.True(a.HasRequiredPower(need) && a.PowerSatisfaction(need) == 1f, "supplied: 9 of 10 kW");
        Assert.Near(0.5, a.PowerSatisfaction(lamp), 1e-4, "the lamp (2 kW) gets the last kW");
        Assert.Near(11, a.PowerNetwork(need).Demand, 1e-4, "demand 9 + 2");
        Assert.Near(11, PowerInfo.Of(need, a.Buildings.All).Value.Demand, 1e-4, "the same from the mirrored buildings (clients)");
        // a second one does not fit: nothing for it, the first goes on
        var second = Place(a, "building.furnace", 5, 3);
        Run(a, 10);
        Assert.True(a.HasRequiredPower(need) && !a.HasRequiredPower(second), "full need or nothing");
        Assert.Near(0, a.PowerSatisfaction(second), 1e-6, "never half a factory");
        Assert.Equal(PowerProblem.Shortage, PowerNeedRules.Problem(second, BuildingDatabase.Get(second.Def), 5), "cause: shortage");
        second.Priority = 2;
        Run(a, 10);
        Assert.True(!a.HasRequiredPower(need) && a.HasRequiredPower(second), "the player's priority decides");

        // only a demand nobody can serve: the fire does not burn down
        a = Setup(50, "building.furnace");
        a.RegisterPowerWish("building.furnace", (_, _) => true);
        (g, need, lamp) = Net(a);
        a.Buildings.Remove(lamp.Id);
        Fuel(g, 1);
        Run(a, 200);
        Assert.True(!a.HasRequiredPower(need) && g.BurnLeft > 59, $"10 of 50 kW: nothing works, nothing burns ({g.BurnLeft})");
        Reload();
    }

    static void NoFlicker()
    {
        var a = Setup(9, "building.furnace");
        bool wish = true;
        a.RegisterPowerWish("building.furnace", (_, b) => wish || b.X > 5);
        var (g, need, _) = Net(a);
        var other = Place(a, "building.furnace", 6, 3);
        Fuel(g, 50);
        Run(a, 10);
        Assert.True(a.HasRequiredPower(need) && !a.HasRequiredPower(other), "one fits");
        int changes = 0, i = 0;
        bool on = a.HasRequiredPower(need), on2 = a.HasRequiredPower(other);
        void Watch()
        {
            if (a.HasRequiredPower(need) != on) { on = !on; changes++; }
            if (a.HasRequiredPower(other) != on2) { on2 = !on2; changes++; }
            if (++i % 2 == 0) wish = !wish; // its work starts and stops every half second
        }
        Run(a, 60, Watch);
        Assert.Equal(0, changes, "demand jumps: nobody changes");
        wish = true;
        Run(a, 60, () => { if (++i % 2 == 0) a.SetGenerator(0, g.Id, g.Off); if (a.HasRequiredPower(need) != on) { on = !on; changes++; } });
        Assert.Equal(0, changes, "supply jumps: the running one goes on");
        a.SetGenerator(0, g.Id, false);
        Run(a, 5);
        Assert.False(a.HasRequiredPower(need), "a real outage stops it");
        Run(a, 60, () => { if (++i % 2 == 0) a.SetGenerator(0, g.Id, g.Off); if (a.HasRequiredPower(need)) changes++; });
        Assert.Equal(0, changes, "and it does not start for half a second of power");
        Reload();
    }

    static void Workplace()
    {
        var a = Setup(9, SawmillRules.Sawmill);
        a.AddPlayer(NetConst.HostNetId, new Inventory(24), 0, 0);
        a.SetJobPriorities(Team, new Dictionary<string, int> { ["wood"] = 4, ["stone"] = 0, ["food"] = 0, ["build"] = 0, ["transport"] = 0, ["craft"] = 4 });
        var g = Place(a, Gen, 0, 0);
        Place(a, Pole, 3, 0);
        var saw = Place(a, SawmillRules.Sawmill, 5, 0);
        a.InsertInto(saw, Wood, 10);
        var f = saw.GetFootprint();
        var u = a.Units.Get(a.SpawnWorker(Team, f.CenterX, f.Z0 - 1.5));
        Run(a, 30, step: 0.1);
        Assert.True(u.Order == UnitOrder.Work && u.Target == saw.Id, "employed");
        Assert.True(u.Activity == UnitActivity.Idle && u.WaitReason == PowerNeedRules.TextNoPower, $"waits for power ({u.Activity}, {u.WaitReason})");
        Assert.True(saw.PowerDraw && GameAuthority.StoredCount(saw, Planks) == 0 && GameAuthority.StoredCount(saw, Wood) == 10, "nothing sawn");
        Assert.Near(1, a.PowerSpeed(saw), 1e-9, "required power is no accelerator");
        Fuel(g, 10);
        Run(a, 30, step: 0.1);
        int planks = GameAuthority.StoredCount(saw, Planks);
        Assert.True(a.HasRequiredPower(saw) && planks > 0 && u.WaitReason != PowerNeedRules.TextNoPower, $"works with power ({planks} planks)");
        a.SetGenerator(0, g.Id, false);
        Run(a, 4, step: 0.1);
        planks = GameAuthority.StoredCount(saw, Planks);
        Run(a, 20, step: 0.1);
        Assert.Equal(planks, GameAuthority.StoredCount(saw, Planks), "no more planks without power");
        Assert.True(u.Activity != UnitActivity.Inside && u.WaitReason == PowerNeedRules.TextNoPower && saw.Food?.Working != true, "he came out and waits");
        // the work is done: no demand, no fuel
        a.SetGenerator(0, g.Id, true);
        a.ExtractFrom(saw, it => it == Wood, 50);
        Run(a, 10, step: 0.1);
        Assert.False(saw.PowerDraw, "a worker without material draws no power");
        Assert.True(a.HasRequiredPower(saw), "but the power is there");
        Reload();
    }

    static void Plant()
    {
        var a = Setup(0);
        TechDatabase.LoadTechsFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "techs.json")));
        var def = BuildingDatabase.Get(PowerRules.PowerPlant);
        Assert.Equal(0, BuildingDatabase.Warnings.Count, "warnings: " + string.Join("; ", BuildingDatabase.Warnings));
        Assert.True(def is { Age: "age.electric", PowerOutput: 250, WorkerSlots: 2 } && def.Requires.Contains("tech.power_plant"), "Elektrozeit, 250 kW, two stokers");
        Assert.True(TechDatabase.Get("tech.power_plant") is { Age: "age.electric" }, "its research");
        Assert.True(File.Exists(Path.Combine(Program.DataFolder, "..", "assets", "icons", def.Icon)), "icon");
        Assert.True(GeneratorRules.IsFuelGenerator(def) && SmeltRules.HasFuelOrder(def.Id) && UpgradeRules.CanUpgrade(def), "switch, fuel order, upgrades");
        var look = new Building { Def = def.Id };
        for (int tier = 0; tier < 3; tier++)
        {
            look.Tier = tier;
            Assert.Near(250 + 100 * tier, GeneratorRules.Output(look, def), 1e-3, $"level {tier + 1}");
            Assert.Equal(2, UpgradeRules.WorkerSlots(look, def), "two stokers at every level");
        }
        look.Tier = 0;
        Assert.Near(12, PowerRules.FuelSecondsOf(look, def, Wood), 1e-6, "12 s per log");
        Assert.Near(45, PowerRules.FuelSecondsOf(look, def, "item.coal"), 1e-6, "45 s per coal");

        a.AddPlayer(NetConst.HostNetId, new Inventory(24), 0, 0);
        a.SetJobPriorities(Team, new Dictionary<string, int> { ["wood"] = 0, ["stone"] = 0, ["food"] = 0, ["build"] = 0, ["transport"] = 0, ["craft"] = 4 });
        a.Clock = new WorldClock(1, 24 + 12, 24) { WeatherOverride = WeatherKind.Clear };
        a.NightRestEnabled = true;
        var plant = Place(a, PowerRules.PowerPlant, 0, 0);
        Place(a, Pole, 8, 1);
        var lamp = Place(a, Lamp, 9, 3);
        var house = Place(a, VillageRules.House, 0, -14);
        a.InsertInto(plant, "item.coal", 30);
        Run(a, 5, step: 0.1);
        Assert.Near(0, plant.Power, 1e-6, "nobody tends the fire: cold");
        var f = plant.GetFootprint();
        var u = a.Units.Get(a.SpawnWorker(Team, f.CenterX, f.Z0 - 1.5));
        Run(a, 30, step: 0.1);
        Assert.True(u.Target == plant.Id && plant.Power > 0.99f && a.PowerSatisfaction(lamp) > 0.99f, "one stoker is enough");
        Assert.Near(250, a.PowerNetwork(lamp).Supply, 1e-3, "250 kW");
        a.Clock.TotalHours += 12; // midnight
        Run(a, 60, step: 0.1);
        Assert.True(u.Home == house.Id && a.WorkersAt(plant.Id) == 0, "the stoker sleeps");
        Run(a, GameAuthority.PlantCoastSeconds + 30, step: 0.1);
        Assert.True(plant.Power > 0.99f, "the plant runs through the night");
        a.Clock.TotalHours += 9;
        bool gap = false;
        Run(a, 60, () => gap |= plant.Power < 0.99f, 0.1);
        Assert.True(!gap && a.WorkersAt(plant.Id) == 1, "no gap in the morning");
        a.RemoveUnit(u.Id);
        Run(a, GameAuthority.PlantCoastSeconds - 10, step: 0.1);
        Assert.True(plant.Power > 0.99f, "steam for a while");
        Run(a, 20, step: 0.1);
        Assert.True(plant.Power < 0.01f, "then it stops");
        Reload();
    }

    static void Overview()
    {
        var a = Setup(9, "building.furnace");
        a.RegisterPowerWish("building.furnace", (_, _) => true);
        var (g, need, lamp) = Net(a);
        var lonely = Place(a, "building.furnace", 60, 60);
        var foreign = Place(a, Gen, 100, 100);
        foreign.Team = Team + 1;
        Run(a, 1);
        var nets = PowerOverview.Of(Team, a.Buildings.All);
        Assert.Equal(2, nets.Count, "two own networks, not the foreign one");
        var n = nets.Single(x => x.Ids.Contains(g.Id));
        Assert.True(n.Level == 2 && n.Focus == need && n.Generators == 1 && n.Running == 0 && n.Capacity == 10 && n.Supply == 0, "cold generator, the furnace stands still");
        Assert.True(PowerOverview.Bottleneck(n).Contains("Ofen steht still: kein Erzeuger läuft"), PowerOverview.Bottleneck(n));
        Assert.True(PowerOverview.Bottleneck(nets.Single(x => x != n)).Contains("kein Strommast"), "alone");
        Fuel(g, 10);
        Run(a, 10);
        n = PowerOverview.Of(Team, a.Buildings.All).Single(x => x.Ids.Contains(g.Id));
        Assert.True(n.Level == 1 && n.Supply == 10 && n.Required == 9 && n.Extra == 2, "the lamp gets less");
        Assert.True(PowerOverview.Bottleneck(n).Contains("50 %") && PowerOverview.Numbers(n) == "Erzeugung 10 kW · Verbrauch 11 kW (davon Pflicht 9 kW)", PowerOverview.Numbers(n) + " / " + PowerOverview.Bottleneck(n));
        a.Buildings.Remove(lamp.Id);
        Run(a, 1);
        n = PowerOverview.Of(Team, a.Buildings.All).Single(x => x.Ids.Contains(g.Id));
        Assert.True(n.Level == 0 && PowerOverview.Bottleneck(n) == "Alles versorgt, 1 kW frei", PowerOverview.Bottleneck(n));
        Assert.Equal(lonely.Id, PowerOverview.Of(Team, a.Buildings.All)[0].Focus.Id, "the worst network first");
        Reload();
    }

    static void Warning()
    {
        var log = new WarningLog();
        Assert.True(log.Standing(WarningRules.KindPower, "x", 1, false, 0, 0) == null && log.Entries.Count == 0, "no line without a reason to raise it");
        log.Standing(WarningRules.KindPower, WarningRules.TextPower(false, 1, "Fabrik"), 2, true, 5, 6);
        Assert.Equal("Kein Strom: Fabrik steht still", log.Entries[0].Label, "one building");
        log.MarkAllRead();
        log.Add(WarningRules.KindAttack, "Angriff", 3);
        for (int i = 2; i < 80; i++) log.Standing(WarningRules.KindPower, WarningRules.TextPower(true, i, "Fabrik"), 3 + i, false, 7, 8);
        var e = log.Entries.Single(x => x.Kind == WarningRules.KindPower);
        Assert.True(log.Entries.Count == 2 && e.Label == "Zu wenig Strom: 79 Gebäude stehen still" && e.Read && e.X == 7 && log.Entries[1] == e, "80 buildings: one line, updated in place");
        log.Standing(WarningRules.KindPower, e.Text, 200, true, 1, 2);
        Assert.True(log.Entries[0] == e && !e.Read && log.Entries.Count == 2, "raised again: on top and unread");
    }

    static (GameAuthority A, Building Saw, Building Gen) MachineWorld(bool far)
    {
        var a = Setup(8, Saw);
        a.FarSimEnabled = true;
        double p = far ? 3000 : 6;
        a.AddPlayer(NetConst.HostNetId, new Inventory(24), p, p, null, new CraftQueue());
        var g = Place(a, Gen, 0, 0);
        Place(a, Pole, 3, 0);
        var saw = Place(a, Saw, 5, 0);
        a.InsertInto(saw, Wood, 20);
        Run(a, 60, step: 0.1);
        Assert.True((saw.Machine?.Produced ?? 0) == 0 && saw.Machine?.Status == MachineRules.StatusNoPower, $"far={far}: nothing without power ({saw.Machine?.Produced}, {saw.Machine?.Status})");
        Assert.True(saw.PowerDraw, "and it wants some");
        Fuel(g, 2); // 120 s
        Run(a, 300, step: 0.1);
        return (a, saw, g);
    }

    static void NearAndFar()
    {
        var near = MachineWorld(false);
        int made = near.Saw.Machine.Produced;
        bool nearOff = !near.A.HasRequiredPower(near.Saw);
        var far = MachineWorld(true);
        Console.WriteLine($"  power46 machine on 2 logs: near {made}, far {far.Saw.Machine.Produced}, far skips {far.A.FarStats.PowerFarSkips}");
        Assert.True(far.A.FarStats.PowerFarSkips > 0, "the far network is balanced once a second");
        Assert.True(made >= 10 && Math.Abs(made - far.Saw.Machine.Produced) <= 1, $"the same units on the same fuel ({made}, {far.Saw.Machine.Produced})");
        Assert.True(nearOff && !far.A.HasRequiredPower(far.Saw), "both stand still when the fuel is gone");
        Reload();
    }
}
