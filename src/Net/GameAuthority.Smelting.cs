using System;
using System.Collections.Generic;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// Schmelze, Köhlerei and (0.45) Ziegelei, Weberei, (0.46) Mechanikwerkstatt, Hochofen, Fabrik (rules in src/Game/Smelting.cs). The worker goes to the door; with material and fire he works inside
// (SmeltInside), else he waits there with the reason (Unit.WaitReason). He carries nothing himself.
// Carriers bring only what SmeltWants says: the ore or wood, and of the fuels the one the player's order picks; wood never
// below the building's reserve (StockFor, checked again when it is taken). Works with the coarse 1 s step.
public sealed partial class GameAuthority
{
    /// <summary>A batch of the Schmelze or Köhlerei is done: building, product, count (tests, logs).</summary>
    public event Action<Building, string, int> Smelted;
    /// <summary>A Schmelze lit a fuel item (tests, logs).</summary>
    public event Action<Building, string> FuelLit;

    void RegisterSmelting()
    {
        foreach (var id in SmeltRules.Workshops)
        {
            RegisterWorkplace(id, (a, u, b, dt) => a.SmeltWork(u, b, dt));
            RegisterInsideWork(id, (a, u, b, dt) => a.SmeltInside(u, b, dt), (u, b) => SmeltEventIn(b));
        }
    }

    /// <summary>How much of an item the village can spare for this building (the wood reserve stays in the stockpile).</summary>
    int StockFor(Building b, string item) => SmeltRules.Available(b, item, Village?.Count(VillageRules.TeamOf(b), item) ?? 0);

    int SmeltStock(Building b, string item) => Village?.Count(VillageRules.TeamOf(b), item) ?? 0;

    bool SmeltStoreFull(Building b) => WorkplaceStoreFull(b, BuildingDatabase.Get(b.Def));

    bool SmeltWants(Building b, string item) => SmeltRules.Wants(b, item, i => StoredCount(b, i), i => SmeltStock(b, i), SmeltStoreFull(b));

    /// <summary>A batch can be made now: material, fire and room for the product.</summary>
    bool SmeltReady(Building b) => SmeltRules.Of(b) is { } p && SmeltRules.Ready(b, i => StoredCount(b, i)) && Room(b, p.Output) >= p.OutputCount;

    /// <summary>BuildingSettingsCommand: fuel order and wood reserve (the caller checked the rights); true = changed.</summary>
    static bool ApplySmeltSettings(Building b, BuildingSettingsCommand c)
    {
        bool changed = !string.IsNullOrEmpty(c.Fuel) && SmeltRules.MoveFuel(b, c.Fuel, c.FuelMove);
        if (c.WoodReserve is int r && SmeltRules.KeepsWood(b.Def)) // 0.42: also the Sägewerk
        {
            r = Math.Clamp(r, 0, SmeltRules.MaxReserve);
            changed |= r != SmeltRules.ReserveOf(b);
            b.WoodReserve = r;
        }
        return changed;
    }

    /// <summary>The workplace tick of the Schmelze and the Köhlerei (see the file header).</summary>
    void SmeltWork(Unit u, Building b, double dt)
    {
        if (b == null || b.Construction != null || SmeltRules.Of(b) is not { } p) return;
        var j = FoodJobOf(u, b);
        if (HandsFull(u, j)) return;
        var f = b.GetFootprint();
        if (!GoToDoor(u, j, b, f)) return;
        if (SmeltReady(b))
        {
            FoodFace(u, f.CenterX - u.X, f.CenterZ - u.Z);
            EnterWorkplace(u, b);
            return;
        }
        u.Activity = UnitActivity.Idle;
        SetWaitReason(u, SmeltRules.Problem(b, i => StoredCount(b, i), i => SmeltStock(b, i), false) ?? SmeltRules.TextNoRoom);
    }

    /// <summary>One step of a worker inside: the fire burns, the batch goes on; false = he comes out.</summary>
    bool SmeltInside(Unit u, Building b, double dt)
    {
        if (SmeltRules.Of(b) is not { } p || !SmeltReady(b)) return false;
        var s = b.Food ??= new FoodState();
        _smithWorked[b.Id] = Changes.Now;
        if (!s.Working)
        {
            s.Working = true;
            MarkBuildingDirty(b);
        }
        double work = dt * ProductionFactor(b) * PowerSpeed(b); // 0.46: the Fabrik runs on power
        s.Progress += p.NeedsFuel ? BurnFuel(b, work) : work;
        if (s.Progress < p.Seconds) return true;
        s.Progress = Math.Clamp(s.Progress - p.Seconds, 0, p.Seconds * 0.5); // the overshoot of a coarse step counts for the next batch
        if (!FinishBatch(b, p.Inputs, p.Output, p.OutputCount)) return false;
        Smelted?.Invoke(b, p.Output, p.OutputCount);
        return SmeltReady(b);
    }

    /// <summary>Burns up to <paramref name="seconds"/> of fuel, lighting the next item of the player's order when one is used up; returns the seconds burnt.</summary>
    double BurnFuel(Building b, double seconds)
    {
        double left = seconds;
        while (left > 1e-9)
        {
            if (b.BurnLeft <= 0)
            {
                string fuel = SmeltRules.NextToBurn(b, i => StoredCount(b, i));
                if (fuel == null || ExtractFrom(b, it => it == fuel, 1).Count <= 0) break;
                b.BurnItem = fuel;
                b.BurnLeft = (float)SmeltRules.BurnSeconds(fuel);
                MarkBuildingDirty(b);
                FuelLit?.Invoke(b, fuel);
            }
            double use = Math.Min(left, b.BurnLeft);
            left -= use;
            b.BurnLeft = (float)(b.BurnLeft - use);
            if (b.BurnLeft <= 1e-4f) b.BurnLeft = 0;
        }
        if (b.BurnLeft <= 0) b.BurnItem = null;
        return seconds - left;
    }

    double SmeltEventIn(Building b)
    {
        double rate = ProductionFactor(b) * PowerSpeed(b);
        return SmeltRules.Of(b) is { } p && rate > 1e-9 ? Math.Max(0, p.Seconds - (b.Food?.Progress ?? 0)) / rate : BuildingLod.Interval;
    }
}
