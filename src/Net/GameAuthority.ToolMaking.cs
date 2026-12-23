using System;
using System.Collections.Generic;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.15 toolmaking (rules and texts in src/Game/ToolMaking.cs). A worker without the tool its work needs (it
// broke, or it never had one) goes on a tool trip — at most once per UnitRules.ToolCheckSeconds, decided in
// PlanToolTrip (no per-tick search):
//   1. a ready tool of the class in the team's stockpile (best first; 0.13 behaviour): walk to the nearest
//      drop-off and take it;
//   2. else the best tool it can make (items.json "workerCost", best ToolPower first) whose material the
//      stockpile holds and whose workshop ("workerStation", the village building Werkzeugmacher) the team has
//      finished: walk to the drop-off, take the material (StageStock), carry it to the workshop
//      (StageStation), make the tool there for a few seconds (StageCraft, hammering), put it into the slot.
//      Wooden tools have no workshop: the worker carves them on the spot at the stockpile — a fresh village
//      without a Werkzeugmacher (or without stone) is never stuck, and a carved tool needs no bench;
//   3. else it works on with bare hands (slower) and looks again later.
// Gatherers run the trip from GatherStep (u.Fetching → FetchToolStep), field workers (rake) from FieldWork
// (FieldToolTrip). A new order or job ends the trip (ToolsOnReset): material already taken goes back.
// Shared state: Unit.Fetching / Making / MakeStage and the tool slots go to clients in UnitUpsertEvent when
// they change; the stockpile with VillageEvent. The crafting timer and the chosen workshop stay on the authority.
public sealed partial class GameAuthority
{
    /// <summary>A worker made a tool for itself: unit, item (tests, logs).</summary>
    public event Action<Unit, string> UnitToolMade;
    /// <summary>A worker took the material for a tool from the stockpile: unit, item to make (tests, logs).</summary>
    public event Action<Unit, string> UnitToolMaterialTaken;

    sealed class ToolTrip
    {
        public long Station;
        public double Timer;
    }

    readonly Dictionary<long, ToolTrip> _toolTrips = new();

    ToolTrip TripOf(Unit u)
    {
        if (!_toolTrips.TryGetValue(u.Id, out var t)) _toolTrips[u.Id] = t = new ToolTrip();
        return t;
    }

    /// <summary>A finished workshop of the team for this station id nearest to the unit, or null.</summary>
    Building ToolStationFor(Unit u, string station) =>
        station == null || Buildings == null ? null : NearestBuilding(u, b => b.Def == station && b.Construction == null && b.Team == u.Team, double.MaxValue);

    /// <summary>
    /// The best tool of a class the worker can make now (material in the stockpile, workshop finished), or
    /// null; <paramref name="station"/> = its workshop (null for tools made on the spot).
    /// </summary>
    ItemDef MakeableTool(Unit u, string toolClass, out Building station)
    {
        station = null;
        var list = ToolDefs(toolClass);
        if (list == null || Village == null || toolClass == ShopToolRules.Class) return null; // 0.45: hammers come from the Werkzeugmacher only
        foreach (var def in list)
        {
            if (!ToolKnown(u.Team, def.Id) || !ToolMakingRules.Affordable(def, item => Village.Count(u.Team, item))) continue; // 0.49: iron and steel need their research
            if (def.WorkerStation == null) return def;
            station = ToolStationFor(u, def.WorkerStation);
            if (station != null) return def;
        }
        station = null;
        return null;
    }

    /// <summary>Starts a tool trip for a missing tool of the class (ready tool, or making one); false = bare hands for now.</summary>
    bool PlanToolTrip(Unit u, UnitBrain b, string toolClass)
    {
        if (UnitRules.ToolSlotOf(toolClass) < 0 || UnitRules.HasTool(u, toolClass)) return false;
        string making = null;
        long station = 0;
        if (StockTool(u.Team, toolClass) != null) b.ToolOrderAt = double.NaN;
        else
        {
            if (OrderTool(u, b, toolClass)) return false; // 0.39: the toolmaker makes it (GameAuthority.Toolmaker.cs)
            var def = MakeableTool(u, toolClass, out var ws);
            if (def == null) return false;
            making = def.Id;
            station = ws?.Id ?? 0;
        }
        _toolTrips[u.Id] = new ToolTrip { Station = station };
        {
            u.Fetching = true;
            u.Making = making;
            u.MakeStage = ToolMakingRules.StageStock;
            Mark(u);
        }
        b.HasGoal = false;
        return true;
    }

    /// <summary>Ends the trip (the tool is in the slot, or nothing to get); <paramref name="refund"/> puts taken material back.</summary>
    void EndToolTrip(Unit u, UnitBrain b, bool refund)
    {
        if (refund) RefundToolMaterial(u);
        _toolTrips.Remove(u.Id);
        if (u.Fetching || u.Making != null || u.MakeStage != 0)
            {
                u.Fetching = false;
                u.Making = null;
                u.MakeStage = 0;
                Mark(u);
            }
        if (b != null)
        {
            StopWalking(b);
            b.HasGoal = false;
        }
    }

    /// <summary>Material taken for a tool not made yet goes back into the stockpile.</summary>
    void RefundToolMaterial(Unit u)
    {
        if (u.Making == null || u.MakeStage == ToolMakingRules.StageStock || Village == null) return;
        var def = ItemDatabase.Get(u.Making);
        if (!ToolMakingRules.Makeable(def)) return;
        var keys = new List<string>();
        foreach (var c in def.WorkerCost)
        {
            if (c == null || c.Amount <= 0) continue;
            Village.Add(u.Team, c.Item, c.Amount);
            keys.Add(c.Item);
        }
        SyncVillage(u.Team, keys.ToArray());
    }

    /// <summary>A new order or job (Reset): the trip ends, material already taken goes back.</summary>
    void ToolsOnReset(Unit u)
    {
        if (u.Fetching || u.Making != null) EndToolTrip(u, null, refund: true);
    }

    /// <summary>Takes the worker cost of the tool from the stockpile; false (nothing taken) if something is missing.</summary>
    bool TakeToolMaterial(Unit u, ItemDef def)
    {
        if (!ToolMakingRules.Affordable(def, item => Village.Count(u.Team, item))) return false;
        var keys = new List<string>();
        foreach (var c in def.WorkerCost)
        {
            if (c == null || c.Amount <= 0) continue;
            Village.Take(u.Team, c.Item, c.Amount);
            keys.Add(c.Item);
        }
        SyncVillage(u.Team, keys.ToArray());
        UnitToolMaterialTaken?.Invoke(u, def.Id);
        return true;
    }

    /// <summary>
    /// One step of a tool trip for a tool of <paramref name="toolClass"/> (gatherers and field workers).
    /// Ends the trip itself (Fetching false) when the tool is in the slot or there is nothing to get.
    /// </summary>
    void ToolTripStep(Unit u, UnitBrain b, string toolClass, double dt)
    {
        int slot = UnitRules.ToolSlotOf(toolClass);
        if (slot < 0 || UnitRules.HasTool(u, toolClass))
        {
            EndToolTrip(u, b, refund: true);
            return;
        }
        var trip = TripOf(u);
        if (u.Making == null || u.MakeStage == ToolMakingRules.StageStock)
        {
            // To the stockpile (the nearest drop-off): a ready tool, or the material.
            var drop = CachedDropOff(u, b, out var f);
            if (drop == null)
            {
                EndToolTrip(u, b, refund: false);
                b.NextToolCheck = JobTime + UnitRules.ToolCheckSeconds;
                return;
            }
            var way = WalkToDoor(u, b, drop, f, dt); // 0.39: at the entrance side
            if (way != WalkResult.Arrived)
            {
                if (way == WalkResult.Failed)
                {
                    EndToolTrip(u, b, refund: false);
                    b.NextToolCheck = JobTime + UnitRules.ToolCheckSeconds;
                }
                return;
            }
            StopWalking(b);
            u.Activity = UnitActivity.Idle;
            // At the stockpile: ready tool first (it may have arrived meanwhile), then the material (the plan may have to change).
            if (TakeToolFromStock(u, toolClass))
            {
                EndToolTrip(u, b, refund: false);
                b.NextToolCheck = JobTime + UnitRules.ToolCheckSeconds;
                return;
            }
            var def = u.Making != null ? ItemDatabase.Get(u.Making) : null;
            Building ws = null;
            if (def == null || !TakeToolMaterial(u, def))
            {
                def = MakeableTool(u, toolClass, out ws);
                if (def == null || !TakeToolMaterial(u, def))
                {
                    EndToolTrip(u, b, refund: false); // nothing to get: bare hands for now
                    b.NextToolCheck = JobTime + UnitRules.ToolCheckSeconds;
                    return;
                }
                trip.Station = ws?.Id ?? 0;
            }
            byte stage = def.WorkerStation == null ? ToolMakingRules.StageCraft : ToolMakingRules.StageStation;
            {
                u.Making = def.Id;
                u.MakeStage = stage;
                Mark(u);
            }
            trip.Timer = 0;
            b.HasGoal = false;
            if (stage == ToolMakingRules.StageCraft) trip.Station = drop.Id; // carved on the spot, facing the stockpile
            return;
        }
        var made = ItemDatabase.Get(u.Making);
        if (made == null)
        {
            EndToolTrip(u, b, refund: false);
            return;
        }
        if (u.MakeStage == ToolMakingRules.StageStation)
        {
            // Carry the material to the workshop (the chosen one, or the nearest finished one if it is gone).
            var ws = trip.Station != 0 ? Buildings.Get(trip.Station) : null;
            if (ws == null || ws.Construction != null || ws.Def != made.WorkerStation)
            {
                ws = ToolStationFor(u, made.WorkerStation);
                trip.Station = ws?.Id ?? 0;
            }
            if (ws == null)
            {
                EndToolTrip(u, b, refund: true); // no workshop any more: the material goes back
                b.NextToolCheck = JobTime + UnitRules.ToolCheckSeconds;
                return;
            }
            var wf = ws.GetFootprint();
            var way = WalkToDoor(u, b, ws, wf, dt);
            if (way != WalkResult.Arrived)
            {
                if (way == WalkResult.Failed)
                {
                    EndToolTrip(u, b, refund: true);
                    b.NextToolCheck = JobTime + UnitRules.ToolCheckSeconds;
                }
                return;
            }
            StopWalking(b);
            trip.Timer = 0;
            { u.MakeStage = ToolMakingRules.StageCraft; Mark(u); }
            return;
        }
        // Making: hammer (workshop) or carve (stockpile) for a few seconds, then the tool goes into its slot.
        StopWalking(b);
        u.Activity = UnitActivity.Work;
        if (trip.Station != 0 && Buildings.Get(trip.Station) is { } at)
        {
            var af = at.GetFootprint();
            Face(u, af.CenterX - u.X, af.CenterZ - u.Z);
        }
        trip.Timer += dt;
        if (trip.Timer < ToolMakingRules.Seconds(made)) return;
        string item = made.Id;
        {
            u.MakeStage = ToolMakingRules.StageStock; // material used up: nothing to refund
            u.SetTool(slot, item, 0);
            Mark(u);
        }
        EndToolTrip(u, b, refund: false);
        b.NextToolCheck = JobTime + UnitRules.ToolCheckSeconds;
        EndToolOrder(u); // 0.39
        UnitToolMade?.Invoke(u, item);
    }

    // ---------------------------------------------------------------- field workers (rake)

    /// <summary>
    /// FieldWork hook: a field worker without a rake goes on a tool trip (checked at most every
    /// ToolCheckSeconds); true while it is on the trip (the field work waits).
    /// </summary>
    bool FieldToolTrip(Unit u, double dt)
    {
        if (!u.Fetching && u.Tool2 != null) return false; // the usual case: one field check
        var b = Brain(u);
        if (u.Fetching)
        {
            ToolTripStep(u, b, ToolMakingRules.Rake, dt);
            if (!u.Fetching) _foodJobs.Remove(u.Id); // back to the field: the field work starts over
            return true;
        }
        if (JobTime < b.NextToolCheck) return false;
        b.NextToolCheck = JobTime + UnitRules.ToolCheckSeconds;
        if (!PlanToolTrip(u, b, ToolMakingRules.Rake)) return false;
        JobOf(u).HasMove = false; // the job's own walking stops; the trip walks
        StopWalking(b);
        return true;
    }

    /// <summary>Time factor of field work for the worker: with a rake 1 / its power, bare hands 1 / NoToolFactor.</summary>
    double FieldToolTime(Unit u)
    {
        var tool = UnitTool(u, Brain(u), ToolMakingRules.Rake);
        return (tool != null ? 1.0 / Math.Max(0.1, tool.ToolPower) : 1.0 / UnitRules.NoToolFactor) * FieldWeatherTime(u); // 0.19: rain and snow
    }

    /// <summary>One field action done: the rake wears by one (and may break).</summary>
    void WearFieldTool(Unit u) => WearUnitTool(u, Brain(u), ToolMakingRules.Rake, 1);
}
