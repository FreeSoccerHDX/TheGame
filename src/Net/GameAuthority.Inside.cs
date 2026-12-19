using System;
using System.Collections.Generic;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

/// <summary>
/// 0.34: one step of a worker inside a closed workplace (GameAuthority.RegisterInsideWork): true = he works on inside,
/// false = he comes out (no material, no room, a load to carry) and the normal workplace tick runs again.
/// </summary>
public delegate bool InsideWorkTick(GameAuthority authority, Unit worker, Building workplace, double dt);

// 0.34 closed workplaces (agent B): like the mill and the mine, workers of a closed building (sawmill; new ones of other
// packages – bakery, smelter, workshops – register the same way) disappear inside while they work: UnitActivity.Inside
// (synced with UnitUpsertEvent: hidden, not selectable, not attackable, no path, no separation). The workplace tick walks
// the worker to the door and calls EnterWorkplace; from then on StepUnits (and the far simulation's CoarseInsideStep) runs
// only the registered inside step, which counts the batch. When it returns false he comes out at the door and the
// workplace tick takes over again (wait for carriers, carry products out). Field, forester, quarry, gatherer, fisher and
// hunter stay outside (open work). Inside workers are not saved apart: a loaded worker inside goes on (the step runs).
public sealed partial class GameAuthority
{
    readonly Dictionary<string, (InsideWorkTick Step, Func<Unit, Building, double> EventIn)> _insideWork = new();

    /// <summary>A worker went into (true) or came out of (false) a closed workplace registered with RegisterInsideWork (tests, logs).</summary>
    public event Action<Unit, Building, bool> WorkplaceEntered;

    /// <summary>
    /// Registers the inside step of a closed workplace type. <paramref name="eventIn"/> (optional): seconds until the
    /// worker's next event at the current speed (batch done), for the exact sub-steps of the far simulation.
    /// </summary>
    public void RegisterInsideWork(string buildingDefId, InsideWorkTick step, Func<Unit, Building, double> eventIn = null)
    {
        if (string.IsNullOrEmpty(buildingDefId)) return;
        if (step == null) _insideWork.Remove(buildingDefId);
        else _insideWork[buildingDefId] = (step, eventIn);
    }

    /// <summary>True for a building type whose workers work inside (registered closed workplace, the mill or a mine).</summary>
    public bool WorksInside(string defId) => defId != null && (_insideWork.ContainsKey(defId) || defId == FoodRules.Mill || HeroWorkRules.IsMine(defId));

    /// <summary>The workplace tick of a closed building: the worker at the door goes inside (hidden) and works there.</summary>
    public void EnterWorkplace(Unit u, Building b)
    {
        if (u == null || b == null || u.Activity == UnitActivity.Inside) return;
        var f = b.GetFootprint();
        Face(u, f.CenterX - u.X, f.CenterZ - u.Z);
        Mark(u, () => u.Activity = UnitActivity.Inside);
        WorkplaceEntered?.Invoke(u, b, true);
    }

    /// <summary>StepUnits: a worker inside a registered closed workplace; false = not one, or he came out.</summary>
    bool ClosedInsideStep(Unit u, double dt)
    {
        if (u.Order != UnitOrder.Work || _insideWork.Count == 0) return false;
        var b = Buildings.Get(u.Target);
        if (b == null || !_insideWork.TryGetValue(b.Def, out var w)) return false;
        if (b.Construction != null || !HasRequiredPower(b) || ShopToolWaits(u, b) || !w.Step(this, u, b, dt * RestFactor(u) * ShopToolSpeed(u, b))) // 0.45: with a hammer he works faster
        {
            LeaveWorkplace(u, b);
            return false;
        }
        JobOf(u).AtWork = true; // also after loading a world with a worker inside
        WearShopTool(u, b, dt);
        return true;
    }

    void LeaveWorkplace(Unit u, Building b)
    {
        PlaceAtDoor(u, b); // 0.39: out at the entrance (GameAuthority.Entrances.cs)
        Mark(u, () => u.Activity = UnitActivity.Idle);
        if (b != null) WorkplaceEntered?.Invoke(u, b, false);
    }

    /// <summary>InsideEventIn for registered closed workplaces; NaN = not one.</summary>
    double ClosedEventIn(Unit u, Building b) =>
        b != null && _insideWork.TryGetValue(b.Def, out var w) ? (w.EventIn?.Invoke(u, b) / ShopToolSpeed(u, b) ?? BuildingLod.Interval) / RestFactor(u) : double.NaN;

    // ---------------------------------------------------------------- sawmill

    /// <summary>The sawmill has a log to saw and room for the planks.</summary>
    bool SawmillCanSaw(Building b) => Count(b, SawmillRules.Wood) >= SawmillRules.WoodPerUnit && Room(b, SawmillRules.Planks) >= SawmillRules.PlanksPerUnit;

    /// <summary>A sawyer inside the sawmill: saws while there are logs and room (the carriers bring logs and take the planks).</summary>
    bool SawmillInside(Unit u, Building b, double dt)
    {
        if (!SawmillCanSaw(b)) return false;
        var s = b.Food ??= new FoodState();
        _sawWorked[b.Id] = Changes.Now;
        if (!s.Working)
        {
            s.Working = true;
            MarkBuildingDirty(b);
        }
        s.Progress += dt * PowerSpeed(b); // 0.16: powered sawmill saws faster (GameAuthority.Industry.cs)
        if (s.Progress < SawmillRules.SawSeconds) return true;
        s.Progress = Math.Clamp(s.Progress - SawmillRules.SawSeconds, 0, SawmillRules.SawSeconds * 0.5); // 0.30: the overshoot of a coarse (1 s) step counts for the next unit
        var (item, taken) = ExtractFrom(b, it => it == SawmillRules.Wood, SawmillRules.WoodPerUnit);
        if (item == null || taken < SawmillRules.WoodPerUnit)
        {
            if (taken > 0) InsertInto(b, SawmillRules.Wood, taken);
            return false;
        }
        int put = InsertInto(b, SawmillRules.Planks, SawmillRules.PlanksPerUnit);
        if (put > 0) PlanksSawn?.Invoke(b, put);
        MarkBuildingDirty(b);
        return SawmillCanSaw(b);
    }

    double SawmillEventIn(Unit u, Building b)
    {
        double rate = PowerSpeed(b);
        return rate > 1e-9 ? Math.Max(0, SawmillRules.SawSeconds - (b.Food?.Progress ?? 0)) / rate : BuildingLod.Interval;
    }
}
