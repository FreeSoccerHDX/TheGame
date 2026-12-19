using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>
/// 0.30 roadmap stage 28 (Simulationsstufen S1/S2): machines, crafting stations, power networks and workers inside a
/// mill far from every player run coarsely (once a second, exact sub-steps) and give the same economic result as the
/// full simulation; they are reconstructed when a player comes near or their region enters a guest's interest area.
/// </summary>
public static class FarSimTests
{
    const int Me = NetConst.HostNetId, Guest = 2;
    const string Stone = "item.stone", Brick = "item.stone_brick", Charcoal = "item.charcoal", Wood = "item.wood", Planks = "item.planks";
    const double Dt = 1.0 / 30.0;

    public static void Register(Action<string, Action> add)
    {
        add("farsim: far furnace and saw produce what near ones do (S1 vs S2, 10 min, refilled like carriers do)", MachinesEquivalent);
        add("farsim: a far crafting station finishes its orders like a near one", StationEquivalent);
        add("farsim: a far power network is balanced once a second and burns the same fuel", PowerEquivalent);
        add("farsim: a far machine is reconstructed exactly when a player comes near", ReconstructOnApproach);
        add("farsim: a region entering a guest's interest area brings its far machines up to date", InterestEnterIsExact);
        add("farsim: a far miller inside the mill steps once a second and grinds like a near one", MillInsideEquivalent);
        add("farsim: FarSimEnabled = false runs everything fully (A/B switch of the bench)", SwitchOff);
    }

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            facts = default;
            return false;
        }
    }

    sealed class Sink : IEventSink
    {
        public readonly List<(int To, GameEvent E)> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add((netId, e));
        public void Broadcast(GameEvent e) => Events.Add((-1, e));
    }

    sealed class World
    {
        public WorldChanges Changes;
        public GameAuthority A;
        public Sink Sink;
        public double Time;
    }

    /// <summary>A world with the host at (px, pz); the buildings stand around the origin.</summary>
    static World Setup(double px, double pz, bool player = true)
    {
        RecipeDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "recipes.json")));
        AttributeDatabase.Reset(); // 0.45: without the base aura of a hero standing near
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        var w = new World { Changes = new WorldChanges(2828) { Now = 500 }, Sink = new Sink() };
        w.A = new GameAuthority(w.Changes, new PileStore(), new NoNodes()) { Sink = w.Sink, GroundAt = (x, z) => 5f, AllowDebugCommands = true };
        if (player) w.A.AddPlayer(Me, new Inventory(24), px, pz, null, new CraftQueue());
        return w;
    }

    static void Run(World w, double seconds, Action<double> every = null)
    {
        int n = (int)Math.Round(seconds / Dt);
        for (int i = 0; i < n; i++)
        {
            w.Changes.Now += Dt;
            w.Time += Dt;
            w.A.Tick(Dt);
            every?.Invoke(w.Time);
        }
    }

    static Building Place(World w, string def, int x, int z, string owner = "p1")
    {
        var b = new Building { Def = def, X = x, Z = z, Owner = owner };
        if (BuildingDatabase.Get(def)?.StorageSlots > 0) b.Storage = new List<SlotData>();
        return w.A.Buildings.Add(b);
    }

    static int Count(List<SlotData> l, string item) => l?.Where(s => s.Item == item).Sum(s => s.Count) ?? 0;

    static bool Close(double a, double b, double rel, double abs) => Math.Abs(a - b) <= Math.Max(abs, rel * Math.Max(Math.Abs(a), Math.Abs(b)));

    /// <summary>Carriers' work: every 30 s the outputs are taken and stone, fuel and wood topped up (the same in both worlds).</summary>
    static void Carriers(World w, Building furnace, Building saw, Dictionary<string, int> taken)
    {
        foreach (var b in new[] { furnace, saw })
            while (true)
            {
                var (item, n) = w.A.ExtractFrom(b, null, 50);
                if (item == null || n <= 0) break;
                taken[item] = taken.GetValueOrDefault(item) + n;
            }
        w.A.InsertInto(furnace, Stone, 20 - Count(furnace.Machine?.Input, Stone));
        if (Count(furnace.Machine?.Fuel, Charcoal) < 2) w.A.InsertInto(furnace, Charcoal, 2);
        w.A.InsertInto(saw, Wood, 3 - Count(saw.Machine?.Input, Wood));
    }

    static (World W, Building Furnace, Building Saw, Dictionary<string, int> Taken) MachineWorld(bool far)
    {
        var w = Setup(far ? 3000 : 12, far ? 3000 : 18);
        var furnace = Place(w, "building.furnace", 10, 20);
        var saw = Place(w, "building.saw", 14, 20);
        var taken = new Dictionary<string, int>();
        Carriers(w, furnace, saw, taken);
        double next = 30;
        Run(w, 600, t =>
        {
            if (t + 1e-9 < next) return;
            next += 30;
            Carriers(w, furnace, saw, taken);
        });
        return (w, furnace, saw, taken);
    }

    static void MachinesEquivalent()
    {
        var near = MachineWorld(false);
        var far = MachineWorld(true);
        Assert.False(near.W.A.IsFarSimulated(near.Furnace.Id), "the near furnace runs fully (S1)");
        Assert.True(far.W.A.IsFarSimulated(far.Furnace.Id) && far.W.A.IsFarSimulated(far.Saw.Id), "the far machines run coarsely (S2)");
        int bricksNear = near.Taken.GetValueOrDefault(Brick) + Count(near.Furnace.Machine.Output, Brick);
        int bricksFar = far.Taken.GetValueOrDefault(Brick) + Count(far.Furnace.Machine.Output, Brick);
        int planksNear = near.Taken.GetValueOrDefault(Planks) + Count(near.Saw.Machine.Output, Planks);
        int planksFar = far.Taken.GetValueOrDefault(Planks) + Count(far.Saw.Machine.Output, Planks);
        Console.WriteLine($"  farsim machines 600 s: bricks near {bricksNear} far {bricksFar}, planks near {planksNear} far {planksFar}, " +
                          $"furnace units near {near.Furnace.Machine.Produced} far {far.Furnace.Machine.Produced}; machine steps near {near.W.A.FarStats.NearSteps} far {far.W.A.FarStats.CoarseSteps} coarse + {far.W.A.FarStats.SubSteps} sub-steps");
        Assert.True(bricksNear > 100, $"the near furnace worked the whole time ({bricksNear})");
        Assert.True(Close(bricksNear, bricksFar, 0.02, 1), $"bricks S1 {bricksNear} vs S2 {bricksFar} within 2 %");
        Assert.True(Close(planksNear, planksFar, 0.02, 6), $"planks S1 {planksNear} vs S2 {planksFar} within 2 %");
        Assert.True(Close(near.Furnace.Machine.Produced, far.Furnace.Machine.Produced, 0.02, 1), "units produced within 2 %");
        Assert.Equal(Count(near.Furnace.Machine.Fuel, Charcoal) > 0, Count(far.Furnace.Machine.Fuel, Charcoal) > 0, "fuel state alike");
        long farWork = far.W.A.FarStats.CoarseSteps + far.W.A.FarStats.SubSteps + far.W.A.FarStats.NearSteps;
        Assert.True(farWork * 5 < near.W.A.FarStats.NearSteps, $"far machines need far fewer steps ({farWork} vs {near.W.A.FarStats.NearSteps})");
    }

    static void StationEquivalent()
    {
        StationState Order() => new() { Orders = new List<StationOrder> { new() { RecipeId = "recipe.planks_workbench", Count = 30 } } };
        var near = Setup(12, 18);
        var far = Setup(3000, 3000);
        var bn = Place(near, "building.workbench", 10, 20);
        var bf = Place(far, "building.workbench", 10, 20);
        bn.Crafting = Order();
        bf.Crafting = Order();
        var samples = new List<(int Near, int Far)>();
        for (int k = 0; k < 6; k++)
        {
            Run(near, 7.3);
            Run(far, 7.3);
            far.A.FlushFarBuildings(); // what a player arriving now would see
            samples.Add((bn.Crafting.Produced, bf.Crafting.Produced));
        }
        Console.WriteLine("  farsim station produced near/far: " + string.Join(" ", samples.Select(s => $"{s.Near}/{s.Far}")));
        Assert.True(far.A.IsFarSimulated(bf.Id), "far station coarse");
        Assert.True(samples.All(s => Math.Abs(s.Near - s.Far) <= 1), "units finished alike at every sample (±1)");
        Run(near, 30);
        Run(far, 30);
        Assert.Equal(30, bn.Crafting.Produced, "near station finished its 30 units");
        Assert.Equal(30, bf.Crafting.Produced, "far station finished its 30 units");
        Assert.Equal(Count(bn.Crafting.Output, Planks), Count(bf.Crafting.Output, Planks), "same planks in the output");
    }

    static (World W, Building Gen, Building Lamp) PowerWorld(bool far)
    {
        var w = Setup(far ? 3000 : 2, far ? 3000 : 2);
        var g = Place(w, PowerRules.BurnerGenerator, 0, 0);
        Place(w, PowerRules.Pole, 2, 0);
        var lamp = Place(w, PowerRules.Lamp, 3, 0);
        g.Storage = new List<SlotData> { new() { Slot = 0, Item = "item.sticks", Count = 30 } }; // 15 s each
        return (w, g, lamp);
    }

    static void PowerEquivalent()
    {
        var near = PowerWorld(false);
        var far = PowerWorld(true);
        int burntNear = 0, burntFar = 0;
        near.W.A.FuelBurned += (b, item) => burntNear++;
        far.W.A.FuelBurned += (b, item) => burntFar++;
        Run(near.W, 200);
        Run(far.W, 200);
        Console.WriteLine($"  farsim power 200 s: sticks burnt near {burntNear} far {burntFar}, far skips {far.W.A.FarStats.PowerFarSkips}, satisfaction near {near.W.A.PowerSatisfaction(near.Lamp)} far {far.W.A.PowerSatisfaction(far.Lamp)}");
        Assert.True(far.W.A.FarStats.PowerFarSkips > 0 && near.W.A.FarStats.PowerFarSkips == 0, "only the far network skips balances");
        Assert.True(burntNear >= 12 && Math.Abs(burntNear - burntFar) <= 1, $"same fuel burnt (near {burntNear}, far {burntFar})");
        Assert.Near(1, far.W.A.PowerSatisfaction(far.Lamp), 1e-6, "far lamp supplied");
        Assert.Near(near.W.A.PowerNetwork(near.Lamp).Supply, far.W.A.PowerNetwork(far.Lamp).Supply, 1e-6, "same supply");
        Run(near.W, 300);
        Run(far.W, 300);
        Assert.Equal(30, burntNear, "near generator used up its 30 sticks");
        Assert.Equal(30, burntFar, "far generator used up its 30 sticks");
        Assert.Near(0, far.W.A.PowerSatisfaction(far.Lamp), 1e-6, "far network without fuel: no power");
    }

    static void ReconstructOnApproach()
    {
        World Make(bool far, out Building f)
        {
            var w = Setup(far ? 3000 : 12, far ? 3000 : 18);
            f = Place(w, "building.furnace", 10, 20);
            w.A.InsertInto(f, Stone, 40);
            w.A.InsertInto(f, Charcoal, 5);
            return w;
        }
        var near = Make(false, out var fn);
        var far = Make(true, out var ff);
        Run(near, 23.37);
        Run(far, 23.37);
        Assert.True(far.A.IsFarSimulated(ff.Id), "coarse while nobody is near");
        far.A.Handle(Me, new DebugInterestCommand("teleport", 12, 18)); // the player arrives
        Run(near, 0.6);
        Run(far, 0.6); // the next classification (every 0.5 s) reconstructs the furnace
        Assert.False(far.A.IsFarSimulated(ff.Id), "full simulation once the player is near");
        Assert.True(far.A.FarStats.Reconstructed > 0, "reconstructed");
        Assert.Equal(fn.Machine.Produced, ff.Machine.Produced, "same units as if the player had been there");
        Assert.Near(fn.Machine.Progress, ff.Machine.Progress, 0.08, "same progress of the running unit");
        Assert.Near(fn.Machine.FuelLeft, ff.Machine.FuelLeft, 0.08, "same fuel left");
        Assert.Equal(Count(fn.Machine.Input, Stone), Count(ff.Machine.Input, Stone), "same stone left");
        Assert.Equal(fn.Machine.Status, ff.Machine.Status, "same status");
    }

    static void InterestEnterIsExact()
    {
        World Make(bool guest, out Building f)
        {
            var w = Setup(0, 0, player: false);
            if (guest)
            {
                w.A.AddPlayer(Guest, new Inventory(24), 6000, 6000, null, new CraftQueue());
                w.A.JoinSnapshot(Guest); // a network guest with an interest area far away
            }
            else w.A.AddPlayer(Me, new Inventory(24), 12, 18, null, new CraftQueue());
            f = Place(w, "building.furnace", 10, 20);
            w.A.InsertInto(f, Stone, 40);
            w.A.InsertInto(f, Charcoal, 5);
            return w;
        }
        var reference = Make(false, out var fr);
        var w = Make(true, out var fg);
        Run(reference, 17.83);
        Run(w, 17.83);
        Assert.True(w.A.IsFarSimulated(fg.Id), "coarse: the guest is far away");
        int before = w.Sink.Events.Count;
        w.A.Handle(Guest, new DebugInterestCommand("teleport", 700, 20)); // 700 m away: the furnace's region enters, the furnace stays far
        var ev = w.Sink.Events.Skip(before).Where(e => e.To == Guest).Select(e => e.E).OfType<InterestEvent>().LastOrDefault();
        Assert.True(ev != null, "an InterestEvent was sent");
        var sent = ev.Buildings.FirstOrDefault(b => b.Id == fg.Id);
        Assert.True(sent?.Machine != null, "the furnace is part of the region");
        Assert.True(w.A.IsFarSimulated(fg.Id), "still far (700 m), only brought up to date");
        Assert.Equal(fr.Machine.Produced, sent.Machine.Produced, "same units as the fully simulated reference");
        Assert.Near(fr.Machine.Progress, sent.Machine.Progress, 0.05, "same progress (no pending second)");
        Assert.Near(fr.Machine.FuelLeft, sent.Machine.FuelLeft, 0.05, "same fuel left");
    }

    // ---------------------------------------------------------------- mill (worker inside)

    sealed class FakeNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            facts = default;
            return false;
        }
        public IEnumerable<(ResourceId Id, NodeFacts Facts)> Near(double x, double z, double radius) => Array.Empty<(ResourceId, NodeFacts)>();
    }

    static (int Batches, long Inside) MillRun(bool far)
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        var changes = new WorldChanges(7) { Now = 1000 };
        var a = new GameAuthority(changes, new PileStore(), new FakeNodes()) { Sink = new Sink(), GroundAt = (x, z) => 2f };
        a.AddPlayer(Me, new Inventory(24), far ? 3000 : 0, far ? 3000 : 0);
        a.SetJobPriorities(VillageRules.DefaultTeam, new Dictionary<string, int> { ["wood"] = 0, ["stone"] = 0, ["food"] = JobRules.MaxPriority, ["build"] = 0, ["transport"] = 0 });
        var mill = a.Buildings.Add(new Building { Def = FoodRules.Mill, X = 0, Z = 0, Team = VillageRules.DefaultTeam });
        var f = mill.GetFootprint();
        a.SpawnWorker(VillageRules.DefaultTeam, f.CenterX, f.Z0 - 1.0);
        int start = a.MillBatches;
        double next = 0, t = 0;
        while (t < 32 * FoodRules.MillSeconds) // 0.34: 30 s per bread (was 240 s at 5 s)
        {
            if (t + 1e-9 >= next)
            {
                next += 10;
                // A carrier takes the bread and brings grain (no drop-off: the miller grinds without carrying).
                while (a.ExtractFrom(mill, it => it == FoodRules.Bread, 50).Count > 0) { }
                a.InsertInto(mill, FoodRules.Grain, 48 - GameAuthority.StoredCount(mill, FoodRules.Grain));
            }
            changes.Now += Dt;
            t += Dt;
            a.Tick(Dt);
        }
        return (a.MillBatches - start, a.FarStats.InsideCoarseSteps);
    }

    static void MillInsideEquivalent()
    {
        var near = MillRun(false);
        var far = MillRun(true);
        Console.WriteLine($"  farsim mill {32 * FoodRules.MillSeconds:0} s: batches near {near.Batches} far {far.Batches}, far inside coarse steps {far.Inside}");
        Assert.True(near.Batches >= 20, $"the near miller ground ({near.Batches})");
        Assert.True(far.Inside > 20 && near.Inside == 0, "only the far miller steps coarsely inside");
        Assert.True(Close(near.Batches, far.Batches, 0.10, 2), $"batches S1 {near.Batches} vs S2 {far.Batches} within 10 %");
    }

    static void SwitchOff()
    {
        var w = Setup(3000, 3000);
        w.A.FarSimEnabled = false;
        var f = Place(w, "building.furnace", 10, 20);
        w.A.InsertInto(f, Stone, 10);
        w.A.InsertInto(f, Charcoal, 1);
        Run(w, 5);
        Assert.False(w.A.IsFarSimulated(f.Id), "S1 everywhere when switched off");
        Assert.True(w.A.FarStats.NearSteps > 100 && w.A.FarStats.CoarseSteps == 0, "every tick a full step");
        w.A.FarSimEnabled = true;
        Run(w, 1);
        Assert.True(w.A.IsFarSimulated(f.Id), "switched on: far again");
    }
}
