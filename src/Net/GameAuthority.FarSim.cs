using System;
using System.Collections.Generic;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.30 (roadmap stage 28 "Simulationsstufen S1/S2", docs/PERFORMANCE.md "0.30"): background simulation and
// reconstruction of machines, crafting stations and power networks.
//
// S1 (a player within BuildingLod.ActiveRadius): every machine and crafting station runs each tick as before.
// S2 (farther than BuildingLod.CoarseRadius from every player, also with no player at all on a dedicated server):
// the building collects the elapsed time and runs once a second (BuildingLod.Interval, staggered by id). The
// collected span is worked off in exact sub-steps that end at the next event (a unit finished, the fuel item burnt
// out), so inputs consumed, outputs produced and fuel burnt over time are the same as in S1 (S1 even loses the
// overshoot of the last tick of each unit, S2 does not). Machine state is plain data (progress, slots, fuel): when
// a player comes near the building is reconstructed by working off the pending span at once (Reconstruct), and so
// is every building of a region that enters a guest's interest area (FlushFarBuildings, GameAuthority.Interest.cs)
// before it is sent. Power networks without any member near a player are balanced once a second instead of four
// times (GameAuthority.Power.cs, generators burn the exact elapsed time). Workers inside a mill or a mine far from
// every player step once a second with the same exact sub-steps (CoarseInsideStep, GameAuthority.Units.cs).
// Village production (sawmill, steam engine, farms, herds, fields, forester) is driven by workers, which run the
// coarse unit simulation (0.12), or by 1–2 s timers that already work the same near and far.
// FarSimEnabled = false runs everything in S1 (A/B tests and the bench's --no-farsim).

/// <summary>Distances and timing of the building simulation levels (stage 28).</summary>
public static class BuildingLod
{
    /// <summary>A building within this distance of any player runs every tick (S1).</summary>
    public const double ActiveRadius = UnitLod.ActiveRadius;
    /// <summary>A building farther than this from every player runs coarsely (S2); hysteresis to ActiveRadius.</summary>
    public const double CoarseRadius = UnitLod.CoarseRadius;
    /// <summary>Seconds between two coarse steps of a far building.</summary>
    public const double Interval = 1.0;
    /// <summary>Seconds between two checks which buildings are near.</summary>
    public const double ClassifyInterval = 0.5;
    /// <summary>Most exact sub-steps of one coarse step (each ends at an event: unit done, fuel out).</summary>
    public const int MaxSubSteps = 64;
    /// <summary>A far power network is balanced every this many power intervals (4 × 0.25 s = once a second).</summary>
    public const int PowerFarEvery = 4;
    /// <summary>Length of the first sub-step of a machine that was not working (it may start now).</summary>
    public const double Probe = 0.001;
}

/// <summary>Counters of the building simulation levels (tests, bench, --server-stats).</summary>
public sealed class BuildingSimStats
{
    /// <summary>Simulated buildings (machines and crafting stations) running fully / coarsely at the last check.</summary>
    public int Near, Far;
    /// <summary>Steps of near buildings, coarse steps of far ones, and their exact sub-steps.</summary>
    public long NearSteps, CoarseSteps, SubSteps;
    /// <summary>Far buildings brought up to date early: a player came near, items were handed over, a region entered an interest area, a save.</summary>
    public long Reconstructed;
    /// <summary>Power network balances skipped because the network was far from every player.</summary>
    public long PowerFarSkips;
    /// <summary>Coarse steps of workers inside a mill or a mine.</summary>
    public long InsideCoarseSteps;
}

public sealed partial class GameAuthority
{
    /// <summary>Stage 28: far machines, stations, power networks and workers inside run coarsely (S2). False = S1 everywhere.</summary>
    public bool FarSimEnabled { get; set; } = true;

    public BuildingSimStats FarStats { get; } = new();

    sealed class SimBuilding
    {
        public long Id;
        public double X, Z;
        public bool Coarse;
        /// <summary>Seconds collected since the last coarse step, and the span that triggers the next one (staggered first step).</summary>
        public double Acc, Due = BuildingLod.Interval;
    }

    /// <summary>The first coarse step comes after a share of the interval that depends on the id (staggered, no invented time).</summary>
    static double FirstDue(long id) => BuildingLod.Interval * (1 + (id & 15)) / 16.0;

    readonly List<SimBuilding> _simMachines = new(), _simStations = new();
    readonly Dictionary<long, SimBuilding> _simById = new();
    BuildingStore _simBuildingStore;
    bool _simBuildingsDirty = true;
    double _simLodTimer;

    void OnSimBuildingsChanged(Building b) => _simBuildingsDirty = true;

    /// <summary>The machines and crafting stations (cached; rebuilt when buildings are added or removed).</summary>
    void RefreshSimBuildings()
    {
        if (_simBuildingStore != Buildings)
        {
            if (_simBuildingStore != null)
            {
                _simBuildingStore.Added -= OnSimBuildingsChanged;
                _simBuildingStore.Removed -= OnSimBuildingsChanged;
            }
            _simBuildingStore = Buildings;
            if (Buildings != null)
            {
                Buildings.Added += OnSimBuildingsChanged;
                Buildings.Removed += OnSimBuildingsChanged;
            }
            _simBuildingsDirty = true;
        }
        if (!_simBuildingsDirty || Buildings == null) return;
        _simBuildingsDirty = false;
        var old = new Dictionary<long, SimBuilding>(_simById);
        _simMachines.Clear();
        _simStations.Clear();
        _simById.Clear();
        foreach (var b in Buildings.All)
        {
            var def = BuildingDatabase.Get(b.Def);
            bool machine = MachineRules.IsMachine(def), station = !machine && StationCraftRules.IsCraftStation(def);
            if (!machine && !station) continue;
            if (!old.TryGetValue(b.Id, out var e))
            {
                var f = b.GetFootprint(def);
                e = new SimBuilding { Id = b.Id, X = f.CenterX, Z = f.CenterZ };
                e.Coarse = FarSimEnabled && !NearAnyPlayer(e.X, e.Z, BuildingLod.ActiveRadius);
                e.Due = FirstDue(b.Id); // staggered coarse steps
            }
            _simById[b.Id] = e;
            (machine ? _simMachines : _simStations).Add(e);
        }
    }

    /// <summary>Twice a second: which buildings run fully and which coarsely; far ones coming near are reconstructed.</summary>
    void ClassifySimBuildings(double dt)
    {
        RefreshSimBuildings();
        _simLodTimer -= dt;
        if (_simLodTimer > 0) return;
        _simLodTimer = BuildingLod.ClassifyInterval;
        int near = 0, far = 0;
        Classify(_simMachines, ref near, ref far);
        Classify(_simStations, ref near, ref far);
        FarStats.Near = near;
        FarStats.Far = far;
    }

    void Classify(List<SimBuilding> list, ref int near, ref int far)
    {
        foreach (var e in list)
        {
            if (e.Coarse)
            {
                if (!FarSimEnabled || NearAnyPlayer(e.X, e.Z, BuildingLod.ActiveRadius)) Reconstruct(e);
            }
            else if (FarSimEnabled && !NearAnyPlayer(e.X, e.Z, BuildingLod.CoarseRadius))
            {
                e.Coarse = true;
                e.Acc = 0;
                e.Due = FirstDue(e.Id);
            }
            if (e.Coarse) far++;
            else near++;
        }
    }

    /// <summary>A far building comes near (or is sent to a guest): the pending span is worked off now, it runs fully.</summary>
    void Reconstruct(SimBuilding e)
    {
        CatchUp(e);
        e.Coarse = false;
        e.Acc = 0;
    }

    /// <summary>Works off the pending span of a coarse building (its state is then exact for this moment).</summary>
    void CatchUp(SimBuilding e)
    {
        if (!e.Coarse || e.Acc <= 1e-9) return;
        double span = e.Acc;
        e.Acc = 0;
        var b = Buildings?.Get(e.Id);
        if (b == null) return;
        FarStats.Reconstructed++;
        var def = BuildingDatabase.Get(b.Def);
        bool changed = MachineRules.IsMachine(def) ? RunMachineSpan(b, def, span) : RunStationSpan(b, span);
        if (changed) MarkBuildingDirty(b);
    }

    /// <summary>
    /// Somebody (a carrier, the hero, a script) is about to take from or put into a building: a far one is brought
    /// up to date first, so it hands over what it would hold now (GameAuthority.Logistics.cs InsertInto/ExtractFrom).
    /// </summary>
    void CatchUpFar(Building b)
    {
        if (b != null && _simById.Count > 0 && _simById.TryGetValue(b.Id, out var e) && e.Coarse && e.Acc > 1e-9) CatchUp(e);
    }

    /// <summary>
    /// Brings every coarse building of these regions up to date (a guest's interest area grows: the buildings it is
    /// sent must be exact). Null = all far buildings (saves, tests).
    /// </summary>
    public void FlushFarBuildings(IReadOnlyCollection<RegionKey> regions = null)
    {
        RefreshSimBuildings();
        HashSet<RegionKey> set = regions == null ? null : regions as HashSet<RegionKey> ?? new HashSet<RegionKey>(regions);
        foreach (var e in _simById.Values)
        {
            if (!e.Coarse || e.Acc <= 1e-9) continue;
            if (set != null && !set.Contains(NetInterest.RegionOf(e.X, e.Z))) continue;
            CatchUp(e);
        }
    }

    /// <summary>True when the building runs coarsely right now (tests).</summary>
    public bool IsFarSimulated(long buildingId)
    {
        RefreshSimBuildings();
        return _simById.TryGetValue(buildingId, out var e) && e.Coarse;
    }

    /// <summary>Steps machines or stations: near ones with <paramref name="dt"/>, far ones once a second with the collected span.</summary>
    void StepSimBuildings(List<SimBuilding> list, bool machines, double dt)
    {
        for (int i = 0; i < list.Count; i++)
        {
            var e = list[i];
            if (e.Coarse)
            {
                e.Acc += dt;
                if (e.Acc < e.Due) continue;
                double span = e.Acc;
                e.Acc = 0;
                e.Due = BuildingLod.Interval;
                var fb = Buildings.Get(e.Id);
                if (fb == null || fb.Construction != null || DefenseRules.Wrecked(fb)) continue; // 0.11: sites do not work, 0.36: nor wrecked buildings
                FarStats.CoarseSteps++;
                bool changed = machines ? RunMachineSpan(fb, BuildingDatabase.Get(fb.Def), span) : RunStationSpan(fb, span);
                if (changed) MarkBuildingDirty(fb);
                continue;
            }
            var b = Buildings.Get(e.Id);
            if (b == null || b.Construction != null || DefenseRules.Wrecked(b)) continue; // 0.36: below 20 % nothing is made
            if (machines)
            {
                FarStats.NearSteps++;
                if (RunMachine(b, BuildingDatabase.Get(b.Def), dt)) MarkBuildingDirty(b);
                continue;
            }
            var s = b.Crafting;
            if (s == null || (s.Orders == null || s.Orders.Count == 0) && !s.Working) continue;
            FarStats.NearSteps++;
            if (RunStation(b, s, dt)) MarkBuildingDirty(b);
        }
    }

    /// <summary>
    /// Runs a machine for <paramref name="span"/> seconds in exact sub-steps: each ends when the current unit is
    /// finished or the burning fuel item is used up, so a long span produces what as many short ticks would.
    /// </summary>
    bool RunMachineSpan(Building b, BuildingDef def, double span)
    {
        if (b == null || def == null || b.Construction != null || !(span > 0)) return false;
        bool changed = false, probed = false;
        for (int i = 0; i < BuildingLod.MaxSubSteps && span > 1e-9; i++)
        {
            var m = b.Machine ??= new MachineState();
            if (m.FuelLeft < 1e-9) m.FuelLeft = 0; // a rounding rest of a sub-step that ended with the fuel is no fuel
            double step = span;
            if (m.Working && m.ActiveRecipe != null)
            {
                double rate = (def.PowerUse > 0 ? Math.Clamp(PowerSatisfaction(b), 0f, 1f) : 1.0) * ProductionFactor(b);
                if (rate > 1e-9) step = Math.Min(step, Math.Max(1e-6, (m.ProgressMax - m.Progress) / rate));
                if (MachineRules.NeedsFuel(def) && m.FuelLeft > 1e-9) step = Math.Min(step, m.FuelLeft);
                probed = false;
            }
            else if (!probed)
            {
                step = Math.Min(step, BuildingLod.Probe); // it may start now (inputs arrived): learn its rate first
                probed = true;
            }
            changed |= RunMachine(b, def, step);
            FarStats.SubSteps++;
            span -= step;
        }
        return changed;
    }

    /// <summary>Runs a crafting station for <paramref name="span"/> seconds in exact sub-steps (one per finished unit).</summary>
    bool RunStationSpan(Building b, double span)
    {
        var s = b?.Crafting;
        if (s == null || b.Construction != null || !(span > 0)) return false;
        if ((s.Orders == null || s.Orders.Count == 0) && !s.Working) return false;
        bool changed = false, probed = false;
        for (int i = 0; i < BuildingLod.MaxSubSteps && span > 1e-9; i++)
        {
            if ((s.Orders == null || s.Orders.Count == 0) && !s.Working) break;
            double step = span;
            if (s.Working && s.ProgressMax > 0)
            {
                step = Math.Min(step, Math.Max(1e-6, s.ProgressMax - s.Progress));
                probed = false;
            }
            else if (!probed)
            {
                step = Math.Min(step, BuildingLod.Probe);
                probed = true;
            }
            changed |= RunStation(b, s, step);
            FarStats.SubSteps++;
            span -= step;
        }
        return changed;
    }

    // ---------------------------------------------------------------- workers inside (mill, mine)

    /// <summary>
    /// A coarse worker inside a mill or a mine works off <paramref name="span"/> seconds in exact sub-steps (each
    /// ends at a finished batch or a full load); when he comes out the rest of the span goes to his coarse step.
    /// </summary>
    void CoarseInsideStep(Unit u, UnitBrain brain, double span)
    {
        FarStats.InsideCoarseSteps++;
        for (int i = 0; i < BuildingLod.MaxSubSteps && span > 1e-9; i++)
        {
            double eventIn = InsideEventIn(u);
            double step = Math.Min(span, Math.Max(1e-6, eventIn + 1e-7)); // a hair past the event (the rules compare with <)
            if (MillInsideStep(u, step) || ClosedInsideStep(u, step) || (u.Activity == UnitActivity.Inside && MineInsideStep(u, step))) // 0.34: closed workplaces (before the mine)
            {
                span -= step;
                continue;
            }
            // He came out: if the sub-step reached his event (batch, load) it was used, else nothing was done.
            double rest = eventIn <= step + 1e-9 ? span - step : span;
            if (rest > 1e-6) StepUnit(u, brain, rest);
            return;
        }
        u.VX = u.VZ = 0f;
    }

    /// <summary>Seconds until the inside worker's next event: the mill's batch is ground or the miner's load is full.</summary>
    double InsideEventIn(Unit u)
    {
        var b = u.Order == UnitOrder.Work ? Buildings.Get(u.Target) : null;
        if (b == null) return BuildingLod.Probe;
        if (b.Def == FoodRules.Mill)
        {
            double rate = RestFactor(u) * ProductionFactor(b) * PowerSpeed(b) * ShopToolSpeed(u, b);
            return rate > 1e-9 ? (FoodRules.MillSeconds - (b.Food?.Progress ?? 0)) / rate : BuildingLod.Interval;
        }
        if (ClosedEventIn(u, b) is var closed && !double.IsNaN(closed)) return closed; // 0.34 (GameAuthority.Inside.cs)
        var def = BuildingDatabase.Get(b.Def);
        if (!MineRules.IsMine(def)) return BuildingLod.Probe;
        var j = MineJobOf(u, b);
        if (j.Item == null) return BuildingLod.Probe;
        double r = j.Rate * GatherSpeedOf(u, ResourceKind.Rock) * DrillSpeed(b, def);
        return r > 1e-9 ? (MineLoad(def, u.Team) - j.Progress) / r : BuildingLod.Interval;
    }

    // ---------------------------------------------------------------- tests (DebugInterestCommand "farsim-…")

    /// <summary>Notice to the sender of the "farsim-…" test ops: "Testmaschine 12 far=True produced=3 progress=1.25 status=Arbeitet".</summary>
    public const string FarSimNotice = "Testmaschine ";

    /// <summary>
    /// Test ops (AllowDebugCommands): "farsim-machine" places a furnace at (X, Z) with Count stone and 3 charcoal;
    /// "farsim-info" reports the furnace Count; "farsim-remove" removes it. Each answers with a <see cref="FarSimNotice"/>.
    /// </summary>
    bool HandleFarSimDebug(int netId, DebugInterestCommand d)
    {
        if (d.Op == null || !d.Op.StartsWith("farsim-", StringComparison.Ordinal)) return false;
        Building b = null;
        switch (d.Op)
        {
            case "farsim-machine":
                if (BuildingDatabase.Get("building.furnace") == null) return true;
                b = Buildings.Add(new Building { Def = "building.furnace", X = (int)Math.Floor(d.X), Z = (int)Math.Floor(d.Z), Team = TeamOf(netId), Owner = "test" });
                InsertInto(b, "item.stone", Math.Clamp(d.Count, 1, 100));
                InsertInto(b, "item.charcoal", 3);
                Sink?.Broadcast(new BuildingUpsertEvent(b.Clone(), 0));
                break;
            case "farsim-info":
                b = Buildings.Get(d.Count);
                break;
            case "farsim-remove":
                if (Buildings.Remove(d.Count)) Sink?.Broadcast(new BuildingRemovedEvent(d.Count, 0));
                Sink?.Send(netId, new NoticeEvent(FarSimNotice + d.Count + " removed", false));
                return true;
        }
        if (b?.Machine == null) return true;
        RefreshSimBuildings();
        var m = b.Machine;
        Sink?.Send(netId, new NoticeEvent(FormattableString.Invariant(
            $"{FarSimNotice}{b.Id} far={IsFarSimulated(b.Id)} produced={m.Produced} progress={m.Progress:0.00} status={m.Status}"), false));
        return true;
    }
}
