using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>0.16: power poles with a fixed range, the cached network topology, the steam engine and powered industry.</summary>
public static class IndustryTests
{
    const int Team = VillageRules.DefaultTeam;
    const string Wood = "item.wood", Planks = "item.planks";
    const string Pole = PowerRules.Pole, Steam = PowerRules.SteamEngine, Lamp = PowerRules.Lamp;

    public static void Register(Action<string, Action> add)
    {
        add("industry: data – steam engine (Industrie, Dampfkraft, stoker, logs, 50 kW), pole 8 m village building, powered mill and sawmill", Data);
        add("industry: a pole reaches footprints within 8 m of its centre, poles link with the larger range, nothing links without a pole", LinkRules);
        add("industry: grid-bucketed networks equal the brute-force components for 400 random nodes", GridMatchesBruteForce);
        add("industry: the topology is rebuilt only when power buildings change (add, remove, finish), not every tick", CachedTopology);
        add("industry: the steam engine runs with a stoker and logs, burns 1 log / 30 s only while power is drawn", SteamEngine);
        add("industry 0.33: Hochspannungsmast - research, 20 m to poles, 8 m to buildings, carries power over long lines", Pylon);
        add("industry: a sawmill on a pole to a steam engine saws twice as fast; unpowered at base speed; no supply = 0 %", PoweredSawmill);
    }

    sealed class FakeNodes : INodeLookup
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
        public void Send(int netId, GameEvent e) { }
        public void Broadcast(GameEvent e) { }
    }

    sealed class World
    {
        public WorldChanges Changes;
        public GameAuthority A;
    }

    static void Load()
    {
        ItemDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "items.json")));
        RecipeDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "recipes.json")));
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
    }

    static World Setup()
    {
        Load();
        var w = new World { Changes = new WorldChanges(7) { Now = 1000 } };
        w.A = new GameAuthority(w.Changes, new PileStore(), new FakeNodes()) { Sink = new Sink(), GroundAt = (x, z) => 2f };
        w.A.Village = new VillageStore();
        w.A.AddPlayer(NetConst.HostNetId, new Inventory(24), 0, 0);
        Priorities(w, 0);
        return w;
    }

    static void Priorities(World w, int wood) =>
        w.A.SetJobPriorities(Team, new Dictionary<string, int> { ["wood"] = wood, ["stone"] = 0, ["food"] = 0, ["build"] = 0, ["transport"] = 0, ["craft"] = wood });

    static void Run(World w, double seconds, Func<bool> until = null)
    {
        for (double t = 0; t < seconds; t += 0.1)
        {
            w.Changes.Now += 0.1;
            w.A.Tick(0.1);
            if (until != null && until()) return;
        }
    }

    static Building Add(World w, string def, int x, int z)
    {
        var d = BuildingDatabase.Get(def);
        var b = new Building { Def = def, X = x, Z = z, Team = Team };
        if (d.StorageSlots > 0) b.Storage = new List<SlotData>();
        return w.A.Buildings.Add(b);
    }

    static Building B(string def, int x, int z, long id) => new() { Id = id, Def = def, X = x, Z = z };

    // ---------------------------------------------------------------- tests

    static void Data()
    {
        Load();
        Assert.Equal(0, BuildingDatabase.Warnings.Count, "warnings: " + string.Join("; ", BuildingDatabase.Warnings));
        var steam = BuildingDatabase.Get(Steam);
        Assert.True(steam != null && steam.Age == "age.industry" && steam.Requires?.Contains("tech.steam_power") == true, "steam engine: Industrie + Dampfkraft");
        Assert.True(steam.WorkerSlots == 1 && steam.PowerOutput == 50 && steam.StorageSlots > 0, "one stoker, 50 kW, a log store");
        Assert.True(steam.Inputs?.Any(i => i.Item == Wood) == true, "carriers bring logs");
        Assert.True(File.Exists(Path.Combine(Program.DataFolder, "..", "assets", "icons", steam.Icon)), "steam engine icon");
        Assert.Equal(BuildingRole.Village, BuildingRoleRules.RoleOf(steam), "steam engine: village building");
        var pole = BuildingDatabase.Get(Pole);
        Assert.Near(PowerRules.PoleRange, pole.PowerRange, 1e-6, "pole range is the one constant (8 m)");
        Assert.Equal(BuildingRole.Village, BuildingRoleRules.RoleOf(pole), "pole: village building");
        Assert.Equal(BuildingUse.Power, BuildingUseRules.UseOf(pole), "a click on a pole opens its window");
        Assert.Near(PowerRules.PoleRange, ForestryRules.WorkRadius(pole), 1e-6, "range circle = pole range");
        Assert.True(pole.Cost.Sum(c => c.Amount) <= 5, "poles are cheap");
        foreach (var id in new[] { FoodRules.Mill, SawmillRules.Sawmill })
            Assert.True(PowerRules.IsIndustry(BuildingDatabase.Get(id)), $"{id} is powered industry");
        Assert.False(PowerRules.IsIndustry(BuildingDatabase.Get(Lamp)), "a lamp is no industry");
        Assert.Near(1.0, PowerRules.SpeedFactor(0f), 1e-9, "unpowered: base speed");
        Assert.Near(2.0, PowerRules.SpeedFactor(1f), 1e-9, "full power: twice as fast");
        Assert.Near(1.5, PowerRules.SpeedFactor(0.5f), 1e-9, "half power: 1.5×");
        Assert.Near(PowerRules.SteamSecondsPerLog, PowerRules.FuelSecondsOf(steam, Wood), 1e-9, "logs burn 30 s");
        Assert.Near(0, PowerRules.FuelSecondsOf(steam, Planks), 1e-9, "the steam engine burns logs only");
        TechDatabase.LoadAgesFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "ages.json")));
        TechDatabase.LoadTechsFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "techs.json")));
        Assert.True(TechDatabase.Get("tech.steam_power") != null, "Dampfkraft exists");
    }

    static void LinkRules()
    {
        Load();
        var pole = B(Pole, 0, 0, 1); // centre (0.5, 0.5)
        bool Linked(params Building[] bs) => PowerRules.Networks(bs).Count == 1;
        // lamp 1×1 at x = 8: footprint starts at 8.0 → 7.5 m from the centre; at x = 9: 8.5 m
        Assert.True(Linked(pole, B(Lamp, 8, 0, 2)), "lamp 7.5 m away connects");
        Assert.True(Linked(pole, B(Lamp, 0, 8, 2)), "also along Z");
        Assert.False(Linked(pole, B(Lamp, 9, 0, 2)), "8.5 m: out of range");
        Assert.True(Linked(pole, B(Steam, 8, -1, 2)), "a big building connects when its footprint is in range");
        Assert.False(Linked(B(Steam, 0, 0, 1), B(Lamp, 3, 0, 2)), "no pole: generator and lamp do not connect");
        Assert.True(Linked(pole, B(Pole, 8, 0, 2)), "poles 8 m apart link");
        Assert.False(Linked(pole, B(Pole, 9, 0, 2)), "poles 9 m apart do not");
        var chain = new List<Building> { B(Steam, -4, 0, 1) };
        for (int i = 0; i < 5; i++) chain.Add(B(Pole, i * 7, 0, 10 + i));
        chain.Add(B(SawmillRules.Sawmill, 33, 0, 20));
        Assert.Equal(1, PowerRules.Networks(chain).Count, "a chain of poles carries power 35 m");
        chain.RemoveAt(3);
        Assert.Equal(2, PowerRules.Networks(chain).Count, "a gap splits it");
    }

    static void Pylon()
    {
        Load();
        var def = BuildingDatabase.Get(PowerRules.Pylon);
        Assert.True(def != null && def.PowerRange == 20 && PowerRules.LocalRange(def) == 8, "pylon: 20 m to poles, 8 m to buildings");
        Assert.True(def.Requires.Contains("tech.high_voltage") && def.Age == "age.industry", "pylon needs Hochspannung (Industrie)");
        Assert.True(def.Cost.Any(c => c.Item == "item.iron_ore") && def.Cost.Any(c => c.Item == "item.stone_brick"), "pylon costs metal and stone");
        var tech = TechDatabase.Get("tech.high_voltage");
        Assert.True(tech != null && tech.Requires.Contains("tech.steam_power") && tech.Building == "building.laboratory", "research Hochspannung in the laboratory after Dampfkraft");
        Assert.Equal(8f, PowerRules.LocalRange(BuildingDatabase.Get(Pole)), "wooden pole: one range");
        bool Linked(params Building[] bs) => PowerRules.Networks(bs).Count == 1;
        var a = B(PowerRules.Pylon, 0, 0, 1);
        Assert.True(Linked(a, B(PowerRules.Pylon, 20, 0, 2)), "pylons 20 m apart link");
        Assert.False(Linked(a, B(PowerRules.Pylon, 21, 0, 2)), "21 m: too far");
        Assert.True(Linked(a, B(Pole, 18, 0, 2)), "a wooden pole 18 m from a pylon links (the longer reach counts)");
        Assert.False(Linked(B(Pole, 0, 0, 1), B(Pole, 18, 0, 2)), "two wooden poles 18 m apart do not");
        Assert.True(Linked(a, B(Lamp, 8, 0, 2)), "lamp 7.5 m from a pylon connects");
        Assert.False(Linked(a, B(Lamp, 12, 0, 2)), "lamp 11.5 m from a pylon does not (8 m to buildings)");
        // A long line: engine – pylon … pylon – lamp, 60 m with 4 pylons (wooden poles would need 9).
        var w = Setup();
        var engine = Add(w, Steam, -4, 0);
        for (int i = 0; i < 4; i++) Add(w, PowerRules.Pylon, i * 19, 0);
        var lamp = Add(w, Lamp, 62, 0);
        var f = engine.GetFootprint();
        w.A.SpawnWorker(Team, f.CenterX, f.Z0 - 1.0);
        w.A.InsertInto(engine, Wood, 4);
        Priorities(w, JobRules.MaxPriority);
        Run(w, 30, () => engine.Power > 0.5f);
        Run(w, 1);
        Assert.Near(1, w.A.PowerSatisfaction(lamp), 1e-6, "the lamp 66 m away is lit through four pylons");
        Assert.Near(50, w.A.PowerNetwork(lamp).Supply, 1e-4, "50 kW over the line");
        // Saved like every building (nothing extra).
        var back = System.Text.Json.JsonSerializer.Deserialize<Building>(System.Text.Json.JsonSerializer.Serialize(B(PowerRules.Pylon, 3, 4, 9).Clone()));
        Assert.True(back.Def == PowerRules.Pylon && back.X == 3, "pylon saved and loaded");
    }

    static void GridMatchesBruteForce()
    {
        Load();
        var rng = new Random(16);
        var defs = new[] { Pole, Pole, Lamp, Steam, SawmillRules.Sawmill, FoodRules.Mill, PowerRules.Pylon }; // 0.33: mixed ranges
        var list = new List<Building>();
        for (int i = 0; i < 400; i++) list.Add(new Building { Id = i + 1, Def = defs[rng.Next(defs.Length)], X = rng.Next(-120, 120), Z = rng.Next(-120, 120), Rotation = rng.Next(4) });
        var nodes = PowerRules.Nodes(list);
        var parent = Enumerable.Range(0, nodes.Count).ToArray();
        int Find(int i) { while (parent[i] != i) i = parent[i] = parent[parent[i]]; return i; }
        int pairs = 0;
        for (int i = 0; i < nodes.Count; i++)
        for (int j = i + 1; j < nodes.Count; j++)
            if (PowerRules.Connects(nodes[i], nodes[j]))
            {
                pairs++;
                parent[Find(i)] = Find(j);
            }
        var brute = Enumerable.Range(0, nodes.Count).GroupBy(Find).Select(g => string.Join(",", g.Select(i => nodes[i].B.Id).OrderBy(x => x))).OrderBy(s => s).ToList();
        var grid = PowerRules.Networks(list).Select(n => string.Join(",", n.Select(b => b.Id).OrderBy(x => x))).OrderBy(s => s).ToList();
        Assert.Equal(pairs, PowerRules.Links(nodes).Count, "same number of links");
        Assert.True(brute.SequenceEqual(grid), "same networks");
        Assert.True(grid.Count > 10 && grid.Count < 400, $"a mix of networks ({grid.Count})");
    }

    static void CachedTopology()
    {
        var w = Setup();
        var g = new PowerGraph();
        Add(w, Pole, 0, 0);
        var lamp = Add(w, Lamp, 3, 0);
        Assert.True(g.Update(w.A.Buildings.All), "first build");
        Assert.False(g.Update(w.A.Buildings.All), "unchanged: no rebuild");
        lamp.Power = 0.7f;
        Assert.False(g.Update(w.A.Buildings.All), "a power value is no topology change");
        Add(w, "building.chest", 1, 5);
        Assert.False(g.Update(w.A.Buildings.All), "a chest is no power building");
        var site = Add(w, Lamp, 0, 3);
        site.Construction = 0f;
        Assert.False(g.Update(w.A.Buildings.All), "a site does not count yet");
        Assert.Equal(-1, g.NetworkOf(site.Id), "the site is in no network");
        site.Construction = null;
        Assert.True(g.Update(w.A.Buildings.All), "finished: rebuilt");
        Assert.Equal(g.NetworkOf(lamp.Id), g.NetworkOf(site.Id), "now connected");
        w.A.Buildings.Remove(lamp.Id);
        Assert.True(g.Update(w.A.Buildings.All), "removed: rebuilt");
        Assert.Equal(-1, g.NetworkOf(lamp.Id), "the removed lamp is gone");
        int before = w.A.PowerGraphRebuilds;
        Run(w, 10);
        Assert.True(w.A.PowerGraphRebuilds - before <= 1, $"ticks do not rebuild ({w.A.PowerGraphRebuilds - before})");
    }

    static void SteamEngine()
    {
        var w = Setup();
        var engine = Add(w, Steam, 0, 0);
        Add(w, Pole, 4, 0);
        var lamp = Add(w, Lamp, 5, 2);
        var f = engine.GetFootprint();
        long id = w.A.SpawnWorker(Team, f.CenterX, f.Z0 - 1.0);
        w.A.InsertInto(engine, Wood, 4);
        Run(w, 5);
        Assert.Near(0, engine.Power, 1e-6, "no stoker (priority off): no power");
        Assert.Near(0, w.A.PowerSatisfaction(lamp), 1e-6, "lamp dark");
        Priorities(w, JobRules.MaxPriority);
        Run(w, 30, () => engine.Power > 0.5f);
        Assert.True(w.A.Units.Get(id).Order == UnitOrder.Work && w.A.Units.Get(id).Target == engine.Id, "the board employed the stoker");
        Assert.Near(1, engine.Power, 1e-6, "running");
        Assert.Near(50, w.A.PowerNetwork(lamp).Supply, 1e-6, "50 kW");
        Assert.Near(1, w.A.PowerSatisfaction(lamp), 1e-6, "lamp lit");
        int burned = 0;
        w.A.FuelBurned += (b, item) => { if (b.Id == engine.Id) burned++; };
        Run(w, 65);
        Assert.True(burned == 2, $"2 logs in 65 s ({burned})");
        Assert.Equal(1, GameAuthority.StoredCount(engine, Wood), "1 log left (0.32: one more burns, lit out of the storage)");
        w.A.Buildings.Remove(lamp.Id);
        Run(w, 65);
        Assert.Equal(2, burned, "no demand: no logs burned");
        Assert.Near(1, engine.Power, 1e-6, "still ready");
        w.A.ExtractFrom(engine, it => it == Wood, 10);
        Run(w, 1);
        Assert.Near(1, engine.Power, 1e-6, "0.32: stored logs taken out, the lit log keeps it going");
        w.A.SetGenerator(0, engine.Id, false);
        Run(w, 1);
        Assert.Near(0, engine.Power, 1e-6, "0.32: switched off: stands still");
        Assert.True(engine.BurnLeft > 0, "0.32: the log waits while off");
        // 0.33: an upgraded engine (level 3) delivers 90 kW to the network with its one stoker.
        w.A.SetGenerator(0, engine.Id, true);
        engine.Tier = 2;
        Add(w, Lamp, 5, 2);
        w.A.InsertInto(engine, Wood, 2);
        Run(w, 3);
        Assert.Near(90, w.A.PowerNetwork(engine).Supply, 1e-4, "0.33: level 3 steam engine: 90 kW");
        Assert.Equal(1, UpgradeRules.WorkerSlots(engine, BuildingDatabase.Get(Steam)), "0.33: still one stoker");
    }

    static int SawFor(bool powered, out float power)
    {
        var w = Setup();
        var saw = Add(w, SawmillRules.Sawmill, 0, 0);
        if (powered) Add(w, Pole, 4, 1);
        var engine = Add(w, Steam, 6, 0);
        var sf = saw.GetFootprint();
        for (int i = 0; i < 3; i++) w.A.SpawnWorker(Team, sf.CenterX + i, sf.Z0 - 1.0);
        w.A.InsertInto(saw, Wood, 30);
        w.A.InsertInto(engine, Wood, 6);
        Priorities(w, JobRules.MaxPriority);
        Run(w, 40, () => saw.Food?.Working == true && engine.Power > 0.5f && w.A.WorkersAt(saw.Id) == 2);
        Run(w, 2);
        int sawn = 0;
        w.A.PlanksSawn += (b, n) => sawn += n;
        for (int i = 0; i < 4; i++)
        {
            Run(w, 10);
            w.A.ExtractFrom(saw, it => it == SawmillRules.Planks, 999); // the output never gets full
        }
        power = saw.Power;
        return sawn;
    }

    static void PoweredSawmill()
    {
        int powered = SawFor(true, out float p1), plain = SawFor(false, out float p0);
        Assert.Near(1, p1, 1e-6, "the powered sawmill gets full power");
        Assert.Near(0, p0, 1e-6, "the sawmill without a pole gets none");
        Assert.True(plain >= 32, $"unpowered: base speed (2 sawyers, 40 s → about 40 planks, got {plain})");
        Assert.True(powered >= plain * 1.7, $"powered ×2 ({powered} vs {plain})");
        // A lonely consumer that is idle shows 0 %, not 100 %.
        var w = Setup();
        var lamp = Add(w, Lamp, 0, 0);
        Add(w, Pole, 2, 0);
        w.A.RecomputePower();
        Assert.Near(0, lamp.Power, 1e-6, "no supply = no power");
    }
}
