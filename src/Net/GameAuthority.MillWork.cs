using System;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// The mill as a recipe building (WorkRecipe.Of: grain → bread in FoodRules.MillSeconds). The miller walks to the door and
// goes inside while there is grain for a batch and room for the bread (UnitActivity.Inside, like the mine: hidden, not
// selectable, no path, no separation). Inside he only counts the progress of the building's batch (Building.Food.Progress,
// synced about once a second for the window's bar). He comes out when he cannot go on (no grain, no room). Carriers bring
// the grain and fetch the bread (GameAuthority.Transport.cs). The hero (GameAuthority.HeroWork.cs) adds to the same batch.
public sealed partial class GameAuthority
{
    /// <summary>A worker went into (true) or came out of (false) a mill (tests, logs).</summary>
    public event Action<Unit, Building, bool> MillEntered;

    /// <summary>Batches the mill workers finished (tests, logs).</summary>
    public int MillBatches { get; private set; }

    /// <summary>True when the mill has grain for one batch and room for its bread.</summary>
    bool MillCanGrind(Building b) => Count(b, FoodRules.Grain) >= FoodRules.GrainPerBread && Room(b, FoodRules.Bread) >= 1;

    /// <summary>The WorkplaceTick of the mill: walk to the door and go inside to grind.</summary>
    void MillWork(Unit u, Building b, double dt)
    {
        if (!FoodCanWork(b)) return;
        var j = FoodJobOf(u, b);
        if (HandsFull(u, j)) return;
        var f = b.GetFootprint();
        if (!GoToDoor(u, j, b, f)) return; // 0.39: the entrance (GameAuthority.Entrances.cs)
        bool can = MillCanGrind(b);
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
    /// a mill) or comes out (no grain or room, the mill is gone) — the normal step runs then.
    /// </summary>
    bool MillInsideStep(Unit u, double dt)
    {
        if (u.Order != UnitOrder.Work) return false;
        var b = Buildings.Get(u.Target);
        if (b?.Def != FoodRules.Mill) return false;
        if (b.Construction != null || !HasRequiredPower(b) || !MillCanGrind(b) || ShopToolWaits(u, b)) // 0.45: out for a hammer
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
        s.Progress += dt * RestFactor(u) * ProductionFactor(b) * PowerSpeed(b) * ShopToolSpeed(u, b); // 0.15 "production.speed", 0.16 power; the hero at the mill adds to the same batch (GameAuthority.HeroWork.cs)
        WearShopTool(u, b, dt); // 0.45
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
        if (!MillCanGrind(b))
        {
            MillComeOut(u, b);
            return false;
        }
        return true;
    }

    void MillComeOut(Unit u, Building b)
    {
        PlaceAtDoor(u, b); // 0.39
        Mark(u, () => u.Activity = UnitActivity.Idle);
        if (b != null) MillEntered?.Invoke(u, b, false);
    }

    /// <summary>A worker who came to his workplace with something in his hands brings it to the store first; true = he is busy with it.</summary>
    bool HandsFull(Unit u, FoodJob j)
    {
        if (u.Carry != null && u.CarryCount > 0)
        {
            DeliverOwnLoad(u, j);
            return true;
        }
        if (u.Delivering || u.NoDropOff) Mark(u, () => (u.Delivering, u.NoDropOff) = (false, false));
        return false;
    }

    /// <summary>Carries the load in his hands to the nearest drop-off and deposits it (rests there when the store is full).</summary>
    void DeliverOwnLoad(Unit u, FoodJob j)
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
        if (!GoToDoor(u, j, drop, f)) return; // 0.39: at the entrance side
        if (f.DistanceTo(u.X, u.Z) > UnitRules.BuildingReach + 1.2)
        {
            j.Reached = false;
            if (++j.Spot > 3)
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
