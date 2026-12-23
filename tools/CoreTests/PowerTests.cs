using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>Energy: generators, poles, consumers (roadmap stage 24). Owner: energy agent.</summary>
public static class PowerTests
{
    const string Gen = PowerRules.BurnerGenerator, Pole = PowerRules.Pole, Lamp = PowerRules.Lamp, Wheel = PowerRules.WaterWheel;

    public static void Register(Action<string, Action> add)
    {
        add("power: buildings.json energy defs (generator 10 kW + 1 slot, wheel 20 kW, pole range, lamp 2 kW)", Defs);
        add("power: poles link within range, out-of-range lamp stays alone", Networks);
        add("power: satisfaction = min(1, supply/demand), unfueled generator gives 0", Satisfaction);
        add("power: burner generator burns its fuel and stops when it is empty; stored fuel taken out does not stop the burning item", Fuel);
        add("power: water wheel only works and may only be placed touching water", WaterWheel);
        add("power: removing the middle pole splits the network", RemovalSplits);
        add("power: Building.Power survives clone, net round trip and save/load", SaveRoundTrip);
    }

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts) { facts = default; return false; }
    }

    sealed class NullSink : IEventSink
    {
        public readonly List<GameEvent> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add(e);
        public void Broadcast(GameEvent e) => Events.Add(e);
    }

    static GameAuthority Setup(Func<double, double, float> ground = null)
    {
        RecipeDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "recipes.json")));
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        BuildingDatabase.Get("building.burner_generator").PowerOutput = 10; // the rules of sharing are checked with round numbers (0.49: 16 kW in the game)
        return new GameAuthority(new WorldChanges(77), new PileStore(), new NoNodes())
        {
            Sink = new NullSink(), GroundAt = ground ?? ((x, z) => 5f),
            FarSimEnabled = false, // 0.30: no player here; these are rule tests at 0.25 s resolution (far networks: FarSimTests)
        };
    }

    static Building Place(GameAuthority a, string def, int x, int z)
    {
        var b = new Building { Def = def, X = x, Z = z, Owner = "p1" };
        if (BuildingDatabase.Get(def)?.StorageSlots > 0) b.Storage = new List<SlotData>();
        return a.Buildings.Add(b);
    }

    static void Fuel(Building gen, string item, int count) =>
        gen.Storage = new List<SlotData> { new SlotData { Slot = 0, Item = item, Count = count } };

    static void Run(GameAuthority a, double seconds, double step = 0.25)
    {
        for (double t = 0; t < seconds - 1e-9; t += step) a.Tick(step);
    }

    static void Defs()
    {
        Setup();
        Assert.Equal(0, BuildingDatabase.Warnings.Count, "warnings: " + string.Join("; ", BuildingDatabase.Warnings));
        var gen = BuildingDatabase.Get(Gen);
        Assert.True(gen != null && gen.PowerOutput == 10 /* Setup */ && gen.StorageSlots == 1, "generator");
        Assert.True(BuildingDatabase.Get(Wheel)?.PowerOutput == 20, "wheel");
        Assert.True(BuildingDatabase.Get(Pole)?.PowerRange >= 4, "pole range");
        Assert.True(BuildingDatabase.Get(Lamp)?.PowerUse == 2, "lamp");
    }

    static void Networks()
    {
        var a = Setup();
        var g = Place(a, Gen, 0, 0);
        var p1 = Place(a, Pole, 3, 0);
        var p2 = Place(a, Pole, 10, 0);
        var lamp = Place(a, Lamp, 12, 0);
        var far = Place(a, Lamp, 40, 0);
        var nets = PowerRules.Networks(a.Buildings.All);
        var main = nets.Single(n => n.Contains(g));
        Assert.True(main.Contains(p1) && main.Contains(p2) && main.Contains(lamp), "gen–pole–pole–lamp linked");
        Assert.False(main.Contains(far), "far lamp not linked");
        Assert.Equal(2, nets.Count, "two networks");
        Assert.Equal(1f, a.PowerSatisfaction(Place(a, "building.chest", 50, 50)), "non-consumer always 1");
    }

    static void Satisfaction()
    {
        Assert.Near(0.5, PowerRules.Satisfaction(1, 2), 1e-6, "half");
        Assert.Near(1, PowerRules.Satisfaction(5, 2), 1e-6, "capped at 1");
        Assert.Near(1, PowerRules.Satisfaction(0, 0), 1e-6, "no demand");
        var a = Setup();
        var g = Place(a, Gen, 0, 0);
        Place(a, Pole, 2, 0);
        var lamps = Enumerable.Range(0, 5).Select(i => Place(a, Lamp, 2 + (i % 3) - 1, 2 + i / 3)).ToList();
        a.RecomputePower();
        Assert.Near(0, a.PowerSatisfaction(lamps[0]), 1e-6, "no fuel → 0");
        Fuel(g, "item.wood", 2);
        a.RecomputePower();
        Assert.Near(1, a.PowerSatisfaction(lamps[0]), 1e-6, "10 kW for 10 kW → 1 (0.32: 10 kW generator)");
        Assert.Near(10, a.PowerNetwork(lamps[0]).Supply, 1e-6, "supply 10");
        Assert.Near(10, a.PowerNetwork(lamps[0]).Demand, 1e-6, "demand 10");
        // 20 lamps = 40 kW demand → 0.25
        for (int i = 0; i < 15; i++) Place(a, Lamp, -3 + (i % 5), 3 + i / 5);
        a.RecomputePower();
        Assert.Near(0.25, a.PowerSatisfaction(lamps[0]), 1e-6, "10/40");
        Assert.Near(0.25, lamps[0].Power, 1e-6, "Building.Power mirrors it");
        a.IsConsumerActive = b => b.Id == lamps[0].Id;
        a.RecomputePower();
        Assert.Near(1, a.PowerSatisfaction(lamps[0]), 1e-6, "idle consumers do not count");
    }

    static void Fuel()
    {
        var a = Setup();
        var g = Place(a, Gen, 0, 0);
        Place(a, Pole, 2, 0);
        var lamp = Place(a, Lamp, 3, 0);
        Fuel(g, "item.sticks", 2); // 15 s each
        Run(a, 10);
        Assert.Near(1, a.PowerSatisfaction(lamp), 1e-6, "running");
        Assert.Equal(1, g.Storage.Sum(s => s.Count), "0.32: the first stick was lit (out of the storage) and still burns");
        Run(a, 10);
        Assert.Equal(0, g.Storage.Sum(s => s.Count), "first used up after 15 s, the second lit");
        Assert.Near(1, a.PowerSatisfaction(lamp), 1e-6, "second stick burns");
        Run(a, 12);
        Assert.True(g.BurnItem == null, "both used up");
        Assert.Near(0, a.PowerSatisfaction(lamp), 1e-6, "out of fuel → 0");
        Assert.Near(0, g.Power, 1e-6, "generator shows idle");
        Fuel(g, "item.wood", 2);
        Run(a, 0.5);
        Assert.Near(1, a.PowerSatisfaction(lamp), 1e-6, "refuelled");
        g.Storage.Clear();
        Run(a, 0.5);
        Assert.Near(1, a.PowerSatisfaction(lamp), 1e-6, "0.32: stored fuel taken out, the lit log keeps burning");
        Run(a, 60);
        Assert.Near(0, a.PowerSatisfaction(lamp), 1e-6, "the lit log burnt out → 0");
        Fuel(g, "item.apple", 3);
        Run(a, 0.5);
        Assert.Near(0, a.PowerSatisfaction(lamp), 1e-6, "apples are no fuel");
    }

    static void WaterWheel()
    {
        // water (ground −1) for x < 0, land (+2) otherwise
        Func<double, double, float> ground = (x, z) => x < 0 ? -1f : 2f;
        var a = Setup(ground);
        var def = BuildingDatabase.Get(Wheel);
        Assert.Equal(PowerRules.TextNeedsWater, GameAuthority.PlacementProblem(def, 5, 0, 0, ground, null, null, a.Buildings), "on land refused");
        Assert.Equal(null, GameAuthority.PlacementProblem(def, -1, 0, 0, ground, null, null, a.Buildings), "half in water ok");
        Assert.Equal(null, GameAuthority.PlacementProblem(def, -3, 0, 0, ground, null, null, a.Buildings), "fully in water ok");
        Assert.True(GameAuthority.PlacementProblem(BuildingDatabase.Get(Pole), -1, 0, 0, ground, null, null, a.Buildings) != null, "pole in water refused");
        var wheel = Place(a, Wheel, -1, 0);
        Place(a, Pole, 2, 0);
        var lamp = Place(a, Lamp, 3, 1);
        a.RecomputePower();
        Assert.Near(1, a.PowerSatisfaction(lamp), 1e-6, "wheel in water powers lamp");
        Assert.Near(20, a.PowerNetwork(lamp).Supply, 1e-6, "20 kW");
        a.GroundAt = (x, z) => 2f; // the water is gone
        a.RecomputePower();
        Assert.Near(0, a.PowerSatisfaction(lamp), 1e-6, "dry wheel gives nothing");
        Assert.Near(0, wheel.Power, 1e-6, "wheel idle");
    }

    static void RemovalSplits()
    {
        var a = Setup();
        var g = Place(a, Gen, 0, 0);
        Fuel(g, "item.wood", 5);
        Place(a, Pole, 2, 0);
        var mid = Place(a, Pole, 9, 0);
        Place(a, Pole, 16, 0);
        var lamp = Place(a, Lamp, 17, 0);
        a.RecomputePower();
        Assert.Near(1, a.PowerSatisfaction(lamp), 1e-6, "connected");
        a.Buildings.Remove(mid.Id);
        a.RecomputePower();
        Assert.Near(0, a.PowerSatisfaction(lamp), 1e-6, "split → lamp without supply");
        Assert.Equal(2, PowerRules.Networks(a.Buildings.All).Count, "two networks after removal");
    }

    static void SaveRoundTrip()
    {
        var a = Setup();
        var lamp = Place(a, Lamp, 3, 0);
        a.RecomputePower();
        Assert.Near(0, lamp.Power, 1e-6, "lamp without supply");
        Assert.Near(0, lamp.Clone().Power, 1e-6, "clone keeps power");
        lamp.Power = 0.5f;
        var bytes = NetCodec.Encode(new EventMsg(new BuildingUpsertEvent(lamp.Clone(), 1)));
        Assert.True(NetCodec.TryDecode(bytes, out var msg, out _), "decodes");
        Assert.Near(0.5, ((msg as EventMsg)?.Event as BuildingUpsertEvent)?.Building?.Power ?? -1, 1e-6, "net keeps power");
        string dir = Path.Combine(Path.GetTempPath(), "gw_power_" + Guid.NewGuid().ToString("N"));
        try
        {
            a.Buildings.Save(dir);
            var store = new BuildingStore();
            store.Load(dir);
            Assert.Near(0.5, store.Get(lamp.Id)?.Power ?? -1, 1e-6, "save keeps power");
            Assert.Equal(Lamp, store.Get(lamp.Id)?.Def, "def");
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }
}
