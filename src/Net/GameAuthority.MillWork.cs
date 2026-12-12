using System;
using ModularSandbox.Game;

namespace ModularSandbox.Net;

// 0.15 (agent A): the mill as a recipe building (WorkRecipe.Of: 8 grain → 1 bread in FoodRules.MillSeconds).
// The miller walks to the door and goes inside while there is grain for a batch and room for the bread
// (UnitActivity.Inside, like the mine: hidden, not selectable, no path, no separation). Inside he only counts
// the progress of the building's batch (Building.Food.Progress, synced about once a second for the window's
// bar). He comes out when he cannot go on (no grain, no room) and to carry: when a load of bread is ready
// (WorkerCarryCapacity) or nothing more can be ground, he takes the bread out of the mill and carries it to
// the nearest drop-off himself, then goes back in. Carriers still bring the grain (inputs) and may also
// fetch bread. The hero (GameAuthority.HeroWork.cs) adds to the same batch.
public sealed partial class GameAuthority
{
    /// <summary>A worker went into (true) or came out of (false) a mill (tests, logs).</summary>
    public event Action<Unit, Building, bool> MillEntered;

    /// <summary>Batches the mill workers finished (tests, logs).</summary>
    public int MillBatches { get; private set; }

    /// <summary>True when the mill has grain for one batch and room for its bread.</summary>
    bool MillCanGrind(Building b) => Count(b, FoodRules.Grain) >= FoodRules.GrainPerBread && Room(b, FoodRules.Bread) >= 1;

    /// <summary>The WorkplaceTick of the mill: carry bread out, else walk to the door and go inside to grind.</summary>
    void MillWork(Unit u, Building b, double dt)
    {
        if (!FoodCanWork(b)) return;
        var j = FoodJobOf(u, b);
        if (u.Carry != null && u.CarryCount > 0)
        {
            MillDeliver(u, j);
            return;
        }
        if (u.Delivering || u.NoDropOff)
            Mark(u, () =>
            {
                u.Delivering = false;
                u.NoDropOff = false;
            });
        var f = b.GetFootprint();
        var (dx, dz) = DoorStand(b, f); // 0.38: the door of the model, also for a turned mill
        if (!GoTo(u, j, dx, dz)) return;
        bool can = MillCanGrind(b);
        int bread = Count(b, FoodRules.Bread);
        int cap = WorkerCarryCapacity(u.Team);
        if (bread > 0 && (bread >= cap || !can) && FreeOf(u.Team, FoodRules.Bread, fresh: false) > 0
            && NearestDropOff(u, out _) != null)
        {
            // Come out to carry: a load of bread (or the last bread when nothing more can be ground).
            var (item, n) = ExtractFrom(b, it => it == FoodRules.Bread, Math.Min(cap, bread));
            if (item != null && n > 0)
            {
                Mark(u, () =>
                {
                    u.Carry = item;
                    u.CarryCount = n;
                    u.Delivering = true;
                });
                return;
            }
        }
        if (!can)
        {
            u.Activity = UnitActivity.Idle; // waits at the door for grain (the carriers bring it)
            return;
        }
        FoodFace(u, f.CenterX - u.X, f.CenterZ - u.Z);
        Mark(u, () => u.Activity = UnitActivity.Inside);
        MillEntered?.Invoke(u, b, true);
    }

    /// <summary>
    /// A worker inside a mill (StepUnits, before the mines): grinds on; false when he is not one (not employed at
    /// a mill) or comes out (no grain or room, a load of bread is ready, the mill is gone) — the normal step runs then.
    /// </summary>
    bool MillInsideStep(Unit u, double dt)
    {
        if (u.Order != UnitOrder.Work) return false;
        var b = Buildings.Get(u.Target);
        if (b?.Def != FoodRules.Mill) return false;
        if (b.Construction != null || !MillCanGrind(b))
        {
            MillComeOut(u, b);
            return false;
        }
        JobOf(u).AtWork = true; // also after loading a world with a miller inside
        var s = b.Food ??= new FoodState();
        _millWorked[b.Id] = Changes.Now;
        if (!s.Working)
        {
            s.Working = true;
            MarkBuildingDirty(b);
        }
        s.Progress += dt * ProductionFactor(b) * PowerSpeed(b); // 0.15 "production.speed", 0.16 power; the hero at the mill adds to the same batch (GameAuthority.HeroWork.cs)
        if (s.Progress < FoodRules.MillSeconds) return true;
        s.Progress = 0;
        var (item, taken) = ExtractFrom(b, it => it == FoodRules.Grain, FoodRules.GrainPerBread);
        if (item == null || taken < FoodRules.GrainPerBread)
        {
            if (taken > 0) InsertInto(b, FoodRules.Grain, taken);
            MarkBuildingDirty(b);
            return true;
        }
        int put = InsertInto(b, FoodRules.Bread, 1);
        if (put > 0)
        {
            MillBatches++;
            FoodProduced?.Invoke(b, FoodRules.Bread, put);
        }
        MarkBuildingDirty(b);
        if (Count(b, FoodRules.Bread) >= WorkerCarryCapacity(u.Team) || !MillCanGrind(b))
        {
            MillComeOut(u, b); // a load is ready (or the grain is used up): out to carry
            return false;
        }
        return true;
    }

    void MillComeOut(Unit u, Building b)
    {
        Mark(u, () => u.Activity = UnitActivity.Idle);
        if (b != null) MillEntered?.Invoke(u, b, false);
    }

    /// <summary>Carries the bread to the nearest drop-off and deposits it (rests there when the store is full).</summary>
    void MillDeliver(Unit u, FoodJob j)
    {
        if (!u.Delivering) Mark(u, () => u.Delivering = true);
        var drop = NearestDropOff(u, out var f);
        if (drop == null)
        {
            if (!u.NoDropOff) Mark(u, () => u.NoDropOff = true);
            u.Activity = UnitActivity.Idle;
            return;
        }
        if (u.NoDropOff) Mark(u, () => u.NoDropOff = false);
        if (f.DistanceTo(u.X, u.Z) > UnitRules.BuildingReach)
        {
            var (sx, sz) = StandAt(u, f);
            if (GoTo(u, j, sx, sz) && f.DistanceTo(u.X, u.Z) > UnitRules.BuildingReach && ++j.Spot > 3)
            {
                j.Spot = 0;
                RestUnit(u); // cannot get there: try again later
            }
            return;
        }
        j.Moving = false;
        j.Spot = 0;
        u.Activity = UnitActivity.Idle;
        FoodFace(u, f.CenterX - u.X, f.CenterZ - u.Z);
        string item = u.Carry;
        int offered = u.CarryCount;
        int accepted = Math.Clamp(Deposit(u.Team, item, offered), 0, offered);
        UnitDeposited?.Invoke(u, item, offered, accepted);
        Mark(u, () =>
        {
            u.CarryCount -= accepted;
            if (u.CarryCount <= 0)
            {
                u.Carry = null;
                u.CarryCount = 0;
                u.Delivering = false;
            }
        });
        if (u.CarryCount > 0) RestUnit(u); // the store is full: rest (StillBlocked looks at the load)
    }
}
