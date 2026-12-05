using System;
using System.Collections.Generic;
using System.Linq;
using ModularSandbox.Game;

namespace ModularSandbox.Net;

/// <summary>Rules of the power system (stage 24), Godot-free and shared by authority, views and tests.</summary>
public static class PowerRules
{
    public const string WaterWheel = "building.water_wheel";
    public const string BurnerGenerator = "building.burner_generator";
    public const string Pole = "building.power_pole";
    public const string Lamp = "building.lamp";
    public const string TextNeedsWater = "Das Wasserrad muss ins Wasser ragen";
    /// <summary>Seconds one unit of fuel keeps a burner generator running.</summary>
    public static readonly Dictionary<string, double> FuelSeconds = new()
    {
        ["item.wood"] = 60, ["item.planks"] = 30, ["item.sticks"] = 15,
    };

    public static bool IsFuel(string item) => item != null && FuelSeconds.ContainsKey(item);
    public static bool NeedsWater(BuildingDef def) => def?.Id == WaterWheel;
    public static bool IsPowerNode(BuildingDef def) => def != null && (def.PowerUse > 0 || def.PowerOutput > 0 || def.PowerRange > 0);

    /// <summary>Water wheel: at least one footprint cell must be water (others may be land). Null = fine.</summary>
    public static string WaterProblem(BuildingDef def, Footprint f, Func<double, double, float> groundAt)
    {
        if (!NeedsWater(def) || groundAt == null) return null;
        return TouchesWater(f, groundAt) ? null : TextNeedsWater;
    }

    public static bool TouchesWater(Footprint f, Func<double, double, float> groundAt)
    {
        if (groundAt == null) return false;
        foreach (var (cx, cz) in f.Cells())
            if (groundAt(cx + 0.5, cz + 0.5) < GameAuthority.WaterLevel) return true;
        return false;
    }

    /// <summary>
    /// Splits the power nodes into networks: a pole links every power node whose footprint centre
    /// lies within its PowerRange (pole↔pole uses the larger range). Generators and consumers only
    /// connect through poles. Returns lists of building ids; nodes without any pole form their own network.
    /// </summary>
    public static List<List<Building>> Networks(IEnumerable<Building> buildings)
    {
        var nodes = buildings.Where(b => IsPowerNode(BuildingDatabase.Get(b.Def))).ToList();
        int n = nodes.Count;
        var parent = Enumerable.Range(0, n).ToArray();
        int Find(int i) { while (parent[i] != i) i = parent[i] = parent[parent[i]]; return i; }
        var defs = nodes.Select(b => BuildingDatabase.Get(b.Def)).ToArray();
        var fps = nodes.Select((b, i) => b.GetFootprint(defs[i])).ToArray();
        for (int i = 0; i < n; i++)
        {
            if (defs[i].PowerRange <= 0) continue;
            for (int j = 0; j < n; j++)
            {
                if (i == j) continue;
                double r = Math.Max(defs[i].PowerRange, defs[j].PowerRange);
                if (defs[j].PowerRange <= 0) r = defs[i].PowerRange;
                // distance from the pole centre to the other building's footprint (big generators reach too)
                if (fps[j].DistanceTo(fps[i].CenterX, fps[i].CenterZ) > r) continue;
                parent[Find(i)] = Find(j);
            }
        }
        return Enumerable.Range(0, n).GroupBy(Find).Select(g => g.Select(i => nodes[i]).ToList()).ToList();
    }

    /// <summary>Satisfaction of a network: min(1, supply / demand); 1 without demand.</summary>
    public static float Satisfaction(float supply, float demand) =>
        demand <= 0f ? 1f : Math.Clamp(supply / demand, 0f, 1f);
}

// Energy: generators, lines, consumers (roadmap stage 24). Owner: energy agent.
public sealed partial class GameAuthority
{
    /// <summary>Seconds between network recomputations.</summary>
    public const double PowerInterval = 0.25;

    /// <summary>Optional hook: does a consumer draw power right now (e.g. a machine with work)? Default: always.</summary>
    public Func<Building, bool> IsConsumerActive { get; set; }

    /// <summary>Per network info by building id: supply and demand in kW (for the info text).</summary>
    readonly Dictionary<long, (float Supply, float Demand)> _powerNet = new();
    readonly Dictionary<long, float> _satisfaction = new();
    readonly Dictionary<long, double> _burnLeft = new();
    double _powerTimer = PowerInterval;

    bool HandlePower(int netId, Player p, GameCommand command) => false;

    /// <summary>Recomputes networks and balances supply/demand. Runs before TickMachines.</summary>
    void TickPower(double dt)
    {
        if (Buildings == null) return;
        _powerTimer += dt;
        if (_powerTimer < PowerInterval) return;
        double step = _powerTimer;
        _powerTimer = 0;
        RecomputePower(step);
    }

    /// <summary>Generator output right now in kW (water wheel needs water, burner generator fuel).</summary>
    public float GeneratorOutput(Building b)
    {
        var def = BuildingDatabase.Get(b?.Def);
        if (def == null || def.PowerOutput <= 0) return 0f;
        if (PowerRules.NeedsWater(def)) return PowerRules.TouchesWater(b.GetFootprint(def), GroundAt) ? def.PowerOutput : 0f;
        if (def.StorageSlots > 0) return HasFuel(b) ? def.PowerOutput : 0f;
        return def.PowerOutput;
    }

    static bool HasFuel(Building b) => b.Storage != null && b.Storage.Any(s => s != null && s.Count > 0 && PowerRules.IsFuel(s.Item));

    /// <summary>Recomputes all networks now (also used by tests); <paramref name="dt"/> burns fuel.</summary>
    public void RecomputePower(double dt = 0)
    {
        _powerNet.Clear();
        var alive = new HashSet<long>();
        foreach (var net in PowerRules.Networks(Buildings.All.Where(b => b.Construction == null))) // 0.11: sites do not work
        {
            float supply = 0f, demand = 0f;
            foreach (var b in net)
            {
                var def = BuildingDatabase.Get(b.Def);
                supply += GeneratorOutput(b);
                if (def.PowerUse > 0 && (IsConsumerActive == null || IsConsumerActive(b))) demand += def.PowerUse;
            }
            float sat = PowerRules.Satisfaction(supply, demand);
            foreach (var b in net)
            {
                alive.Add(b.Id);
                _powerNet[b.Id] = (supply, demand);
                var def = BuildingDatabase.Get(b.Def);
                float value = def.PowerUse > 0 ? sat : def.PowerOutput > 0 ? (GeneratorOutput(b) > 0 ? 1f : 0f) : (supply > 0 ? 1f : 0f);
                _satisfaction[b.Id] = value;
                if (Math.Abs(b.Power - value) > 0.005f)
                {
                    b.Power = value;
                    MarkBuildingDirty(b);
                }
                if (dt > 0 && def.StorageSlots > 0 && def.PowerOutput > 0 && demand > 0) BurnFuel(b, dt);
            }
        }
        foreach (var id in _satisfaction.Keys.Where(id => !alive.Contains(id)).ToList()) _satisfaction.Remove(id);
        foreach (var id in _burnLeft.Keys.Where(id => !alive.Contains(id)).ToList()) _burnLeft.Remove(id);
    }

    /// <summary>Burns fuel of a burner generator: the first fuel unit in storage is used up after FuelSeconds of running.</summary>
    void BurnFuel(Building b, double dt)
    {
        double used = _burnLeft.GetValueOrDefault(b.Id) + dt;
        while (true)
        {
            var slot = b.Storage?.FirstOrDefault(s => s != null && s.Count > 0 && PowerRules.IsFuel(s.Item));
            if (slot == null)
            {
                used = 0;
                break;
            }
            double need = PowerRules.FuelSeconds[slot.Item];
            if (used < need) break;
            used -= need;
            slot.Count--;
            if (slot.Count <= 0) b.Storage.Remove(slot);
            MarkBuildingDirty(b);
        }
        _burnLeft[b.Id] = used;
    }

    /// <summary>Supply and demand (kW) of the network a building belongs to; (0, 0) if none.</summary>
    public (float Supply, float Demand) PowerNetwork(Building b) =>
        b != null && _powerNet.TryGetValue(b.Id, out var v) ? v : (0f, 0f);

    /// <summary>
    /// Share of the requested power a consumer gets this tick, 0..1. Buildings without a power need
    /// (BuildingDef.PowerUse = 0) always get 1. Machines and conveyors scale their speed with it.
    /// </summary>
    public float PowerSatisfaction(Building b)
    {
        if (b == null) return 1f;
        var def = BuildingDatabase.Get(b.Def);
        if (def == null || def.PowerUse <= 0) return 1f;
        return _satisfaction.TryGetValue(b.Id, out var s) ? s : 0f;
    }
}

/// <summary>Client-side summary of a power network from mirrored buildings (Building.Power of generators = producing).</summary>
public static class PowerInfo
{
    /// <summary>Supply/demand in kW of the network that contains <paramref name="b"/>, or null if b is no power building.</summary>
    public static (float Supply, float Demand)? Of(Building b, IEnumerable<Building> all)
    {
        if (b == null || all == null || !PowerRules.IsPowerNode(BuildingDatabase.Get(b.Def))) return null;
        var net = PowerRules.Networks(all).FirstOrDefault(n => n.Any(x => x.Id == b.Id));
        if (net == null) return null;
        float supply = 0f, demand = 0f;
        foreach (var x in net)
        {
            var def = BuildingDatabase.Get(x.Def);
            if (def.PowerOutput > 0 && x.Power > 0.5f) supply += def.PowerOutput;
            demand += def.PowerUse;
        }
        return (supply, demand);
    }

    /// <summary>"Netz: 30/2 kW (100 %)" for the hover text; "" for buildings without power.</summary>
    public static string Text(Building b, IEnumerable<Building> all)
    {
        var info = Of(b, all);
        if (info == null) return "";
        var (s, d) = info.Value;
        int pct = (int)Math.Round(PowerRules.Satisfaction(s, d) * 100f);
        return $"Netz: {s:0}/{d:0} kW ({pct} %)";
    }
}
