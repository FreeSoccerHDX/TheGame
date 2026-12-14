using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>0.13 field care: the farmer tends the growing field (walks, waters, weeds), the field ripens sooner, the yield per harvest stays.</summary>
public static class FieldCareTests
{
    const int Team = VillageRules.DefaultTeam;

    public static void Register(Action<string, Action> add)
    {
        add("fieldcare: while the grain grows the farmer walks to random spots on the field and waters, weeds, loosens (job text, tool)", Tending);
        add("fieldcare: a tended field ripens sooner; grain per harvest unchanged, grain per minute rises moderately", CycleTime);
        add("fieldcare: far from every player (coarse simulation) the speed-up is applied without walking", Coarse);
        add("fieldcare: without a worker the field grows at the old speed; the boost never goes past ripe", Untended);
        add("fieldcare: the care action is synced with the unit (JSON round trip) and cleared by a new order", Sync);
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

    sealed class World
    {
        public WorldChanges Changes;
        public GameAuthority A;
        public Sink Sink;
        public Building Field;
        public Unit Farmer;
        public readonly List<double> Harvests = new();
        public readonly List<(string Task, double Add)> Tended = new();
    }

    static World Setup(bool far = false, bool care = true, bool worker = true)
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        var w = new World { Changes = new WorldChanges(7) { Now = 1000 }, Sink = new Sink() };
        w.A = new GameAuthority(w.Changes, new PileStore(), new NoNodes()) { Sink = w.Sink, GroundAt = (x, z) => 2f, FieldCareEnabled = care };
        if (!far) w.A.AddPlayer(NetConst.HostNetId, new Inventory(24), 0, 0);
        w.A.SetJobPriorities(Team, new Dictionary<string, int> { ["wood"] = 0, ["stone"] = 0, ["food"] = JobRules.MaxPriority, ["build"] = 0, ["transport"] = 0 });
        w.Field = w.A.Buildings.Add(new Building { Def = FoodRules.Field, X = 0, Z = 0, Team = Team });
        var f = w.Field.GetFootprint();
        if (worker) w.Farmer = w.A.Units.Get(w.A.SpawnWorker(Team, f.CenterX, f.Z0 - 1.0));
        w.A.FoodProduced += (b, item, n) =>
        {
            if (item == FoodRules.Grain) w.Harvests.Add(w.Changes.Now);
        };
        w.A.FieldTended += (b, u, task, add) => w.Tended.Add((task, add));
        return w;
    }

    static void Run(World w, double seconds, double dt, Func<bool> until = null)
    {
        for (double t = 0; t < seconds; t += dt)
        {
            w.Changes.Now += dt;
            w.A.Tick(dt);
            if (until != null && until()) return;
        }
    }

    /// <summary>Seconds from sowing to ripe and the seconds of one full harvest cycle (harvest to harvest).</summary>
    static (double Grow, double Cycle, int Grain) Measure(World w, double dt)
    {
        Run(w, 60, dt, () => w.Field.Food?.Sown > 0);
        Assert.True(w.Field.Food?.Sown > 0, "sown");
        double sownAt = w.Changes.Now;
        Run(w, FoodRules.GrowSeconds + 5, dt, () => FoodRules.FieldStage(w.Field.Food, w.Changes.Now) == FoodRules.RipeStage);
        double grow = w.Changes.Now - sownAt;
        Run(w, 3 * FoodRules.GrowSeconds, dt, () => w.Harvests.Count >= 1);
        int first = w.A.ExtractFrom(w.Field, i => i == FoodRules.Grain, 999).Count; // a carrier: one harvest fills the field's output
        Run(w, 3 * FoodRules.GrowSeconds, dt, () => w.Harvests.Count >= 2);
        Assert.True(w.Harvests.Count >= 2, "two harvests: " + w.Harvests.Count);
        int grain = first + GameAuthority.StoredCount(w.Field, FoodRules.Grain);
        return (grow, w.Harvests[1] - w.Harvests[0], grain);
    }

    static void Tending()
    {
        var w = Setup();
        Run(w, 60, 0.1, () => w.Field.Food?.Sown > 0);
        Assert.True(w.Field.Food?.Sown > 0, "sown by the farmer");
        var f = w.Field.GetFootprint();
        var spots = new List<(double X, double Z)>();
        var tasks = new HashSet<string>();
        var texts = new HashSet<string>();
        var tools = new HashSet<string>();
        bool walked = false, worked = false, inside = true, idle = false;
        Run(w, 60, 0.1, () =>
        {
            var u = w.Farmer;
            if (FieldCareRules.IsTask(u.Want))
            {
                tasks.Add(u.Want);
                texts.Add(UnitRules.JobText(u));
                tools.Add(u.Tool ?? "hands");
            }
            walked |= Math.Abs(u.VX) + Math.Abs(u.VZ) > 0.1;
            if (u.Activity == UnitActivity.Work && FieldCareRules.IsTask(u.Want))
            {
                worked = true;
                if (!spots.Any(s => Math.Abs(s.X - u.X) + Math.Abs(s.Z - u.Z) < 0.3)) spots.Add((u.X, u.Z));
                inside &= f.DistanceTo(u.X, u.Z) <= 0.01;
            }
            idle |= u.Activity == UnitActivity.Idle && !(Math.Abs(u.VX) + Math.Abs(u.VZ) > 0.1) && w.A.WorkersAt(w.Field.Id) > 0 && !FieldCareRules.IsTask(u.Want);
            return false;
        });
        Assert.True(worked && walked, $"worked {worked}, walked {walked}");
        Assert.True(spots.Count >= 3, "tended at several spots: " + spots.Count);
        Assert.True(inside, "the spots are on the field");
        Assert.True(tasks.Count >= 2, "different actions: " + string.Join(",", tasks));
        Assert.True(texts.All(t => t is "Feld gießen" or "Unkraut jäten" or "Boden lockern"), "German job texts: " + string.Join(",", texts));
        Assert.True(tools.All(t => t is "can" or "hoe" or "hands"), "tools: " + string.Join(",", tools));
        Assert.True(w.Tended.Count >= 5 && w.Tended.All(t => Math.Abs(t.Add - FieldCareRules.BoostSeconds) < 1e-9), "actions in 60 s: " + w.Tended.Count);
        Assert.False(idle, "never idle at the edge while the grain grows");
        Assert.True(w.Sink.Events.OfType<UnitUpsertEvent>().Any(e => e.Unit.Id == w.Farmer.Id && FieldCareRules.IsTask(e.Unit.Want)), "the action goes out with UnitUpsertEvent");
        // Ripe: the action ends with the harvest (job text back to "Arbeitet").
        Run(w, FoodRules.GrowSeconds + 60, 0.1, () => w.Harvests.Count > 0);
        Run(w, 1, 0.1);
        Assert.True(w.Harvests.Count == 1, "harvested");
        Assert.False(FieldCareRules.IsTask(w.Farmer.Want) && FoodRules.FieldStage(w.Field.Food, w.Changes.Now) == 0, "no care action on the bare field");
    }

    static void CycleTime()
    {
        var old = Measure(Setup(care: false), 0.1);
        var neu = Measure(Setup(), 0.1);
        Assert.True(Math.Abs(old.Grow - FoodRules.GrowSeconds) < 2, "untended growth as before: " + old.Grow);
        double expect = FieldCareRules.TendedGrowSeconds(FieldCareRules.CoarseCycleSeconds);
        Assert.True(neu.Grow < FoodRules.GrowSeconds * 0.75 && neu.Grow > FoodRules.GrowSeconds * 0.45, $"tended growth {neu.Grow:0} s (expected about {expect:0} s)");
        Assert.Equal(FoodRules.GrainPerHarvest * 2, old.Grain, "old: two harvests");
        Assert.Equal(FoodRules.GrainPerHarvest * 2, neu.Grain, "new: two harvests of the same size");
        double oldRate = FoodRules.GrainPerHarvest / old.Cycle * 60, newRate = FoodRules.GrainPerHarvest / neu.Cycle * 60;
        Console.WriteLine(FormattableString.Invariant($"    fieldcare numbers: grow {old.Grow:0.0} -> {neu.Grow:0.0} s, cycle {old.Cycle:0.0} -> {neu.Cycle:0.0} s, grain/min {oldRate:0.00} -> {newRate:0.00} (x{newRate / oldRate:0.00})"));
        Assert.True(newRate / oldRate > 1.3 && newRate / oldRate < 1.9, $"moderately more grain per minute: x{newRate / oldRate:0.00}");
    }

    static void Coarse()
    {
        var w = Setup(far: true);
        var (grow, cycle, grain) = Measure(w, 1.0);
        Assert.True(w.A.UnitStats.CoarseUnits > 0, "coarse simulation");
        double expect = FieldCareRules.TendedGrowSeconds(FieldCareRules.CoarseCycleSeconds);
        Assert.True(Math.Abs(grow - expect) < 12, $"coarse growth {grow:0} s, expected about {expect:0} s");
        Assert.True(w.Tended.Count > 10, "actions counted: " + w.Tended.Count);
        Assert.Equal(FoodRules.GrainPerHarvest * 2, grain, "yield per harvest unchanged");
        Console.WriteLine(FormattableString.Invariant($"    fieldcare coarse: grow {grow:0.0} s, cycle {cycle:0.0} s"));
    }

    static void Untended()
    {
        var w = Setup(worker: false);
        w.Field.Food = new FoodState { Sown = w.Changes.Now, Stage = 1 };
        Run(w, FoodRules.GrowSeconds - 2, 1.0);
        Assert.True(w.Field.Food.Stage < FoodRules.RipeStage, "not ripe before GrowSeconds without a worker");
        Run(w, 4, 1.0);
        Assert.Equal(FoodRules.RipeStage, w.Field.Food.Stage, "ripe after GrowSeconds");
        // The boost stops at ripe.
        var s = new FoodState { Sown = 100 };
        Assert.True(Math.Abs(FieldCareRules.BoostFor(s, 100 + FoodRules.GrowSeconds - 1, 3) - 1) < 1e-9, "only the last second");
        Assert.Equal(0.0, FieldCareRules.BoostFor(s, 100 + FoodRules.GrowSeconds + 5, 3), "nothing past ripe");
        Assert.Equal(0.0, FieldCareRules.BoostFor(new FoodState(), 100, 3), "nothing on a bare field");
    }

    static void Sync()
    {
        var u = new Unit { Id = 5, Order = UnitOrder.Work, Target = 3, Want = FieldCareRules.Water };
        var back = JsonSerializer.Deserialize<Unit>(JsonSerializer.Serialize(u));
        Assert.Equal(FieldCareRules.Water, back.Want, "Want survives JSON");
        var mirror = new Unit();
        mirror.CopyFrom(back);
        Assert.Equal("Feld gießen", UnitRules.JobText(mirror), "job text on the client");
        Assert.Equal("can", mirror.Tool, "watering can in the hand");
        // An old 0.12 unit without the field: plain "Arbeitet".
        var old = JsonSerializer.Deserialize<Unit>("{\"Id\":7,\"Order\":" + (int)UnitOrder.Work + "}");
        Assert.Equal(JobRules.TextWorking, UnitRules.JobText(old), "0.12 unit");
        // A new order clears the action.
        var w = Setup();
        Run(w, 90, 0.1, () => FieldCareRules.IsTask(w.Farmer.Want));
        Assert.True(FieldCareRules.IsTask(w.Farmer.Want), "tending");
        w.A.OrderUnits(NetConst.HostNetId, new UnitOrderCommand(new List<long> { w.Farmer.Id }, UnitOrder.Move, 20, 20));
        Assert.True(w.Farmer.Want == null, "cleared by the move order");
    }
}
