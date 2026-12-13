using System;
using System.Collections.Generic;
using ModularSandbox.Game;

namespace ModularSandbox.Net;

// 0.39 Schmelze and Köhlerei (agent B; rules in src/Game/Smelting.cs). The workers follow the smith of the Waffenschmiede and
// share his steps (GameAuthority.Weapons.cs: door, SmithFetch, SmithBringIn, CarriersOn, FinishBatch, the fire going out):
//   1. carrying the product → to the nearest store; carrying material → into the building;
//   2. the store has no room for the product → a board worker looks for other work, a placed one rests ("Lager voll");
//   3. a full load of products lies there (or the last ones and nothing to do) and no carrier is coming → carries it out;
//   4. material and fire are there → inside (SmeltInside);
//   5. else he waits at the door with the reason (Unit.WaitReason) and after SmeltRules.FetchWait fetches what the village can spare.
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
        foreach (var id in new[] { SmeltRules.Smelter, SmeltRules.Kiln })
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

    /// <summary>A batch can be made now: material, fire, and room for the product here and (with what lies here already) in the stockpile.</summary>
    bool SmeltReady(Building b) => SmeltRules.Of(b.Def) is { } p && SmeltRules.Ready(b, i => StoredCount(b, i)) && Room(b, p.Output) >= p.OutputCount
        && FreeOf(VillageRules.TeamOf(b), p.Output, fresh: false) - StoredCount(b, p.Output) >= p.OutputCount;

    bool SmeltFetchable(Building b) => !SmeltStoreFull(b) && SmeltFetch(b, UnitRules.CarryCapacity, out _) != null;

    string SmeltFetch(Building b, int carry, out int count) =>
        SmeltRules.FetchNeed(b, BuildingDatabase.Get(b.Def), i => StoredCount(b, i), i => SmeltStock(b, i), carry, out count);

    /// <summary>BuildingSettingsCommand: fuel order and wood reserve (the caller checked the rights); true = changed.</summary>
    static bool ApplySmeltSettings(Building b, BuildingSettingsCommand c)
    {
        bool changed = !string.IsNullOrEmpty(c.Fuel) && SmeltRules.MoveFuel(b, c.Fuel, c.FuelMove);
        if (c.WoodReserve is int r && SmeltRules.HasReserve(b.Def))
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
        if (b == null || b.Construction != null || SmeltRules.Of(b.Def) is not { } p) return;
        var j = FoodJobOf(u, b);
        if (u.Carry != null && u.CarryCount > 0)
        {
            if (JobRules.IsInput(BuildingDatabase.Get(b.Def), u.Carry) && !SmeltRules.Unwanted(b, u.Carry)) SmithBringIn(u, j, b);
            else MillDeliver(u, j);
            return;
        }
        if (u.Delivering || u.NoDropOff)
            Mark(u, () =>
            {
                u.Delivering = false;
                u.NoDropOff = false;
            });
        if (j.Item != null)
        {
            SmithFetch(u, j, b);
            return;
        }
        if (SmeltStoreFull(b))
        {
            StoreBlocked(u);
            return;
        }
        var f = b.GetFootprint();
        if (!GoToDoor(u, j, b, f)) return;
        bool ready = SmeltReady(b);
        int made = StoredCount(b, p.Output), load = WorkerCarryCapacity(u.Team);
        if (made > 0 && (made >= load || !ready) && !CarriersOn(b).Out && NearestDropOff(u, out _) != null)
        {
            var (taken, n) = ExtractFrom(b, it => it == p.Output, Math.Min(Math.Min(made, load), FreeOf(u.Team, p.Output, fresh: true)));
            if (taken != null && n > 0)
            {
                j.Timer = 0;
                Mark(u, () =>
                {
                    u.Carry = taken;
                    u.CarryCount = n;
                    u.Delivering = true;
                });
                SmithCarried?.Invoke(u, b, taken, n, true);
                return;
            }
        }
        if (ready)
        {
            j.Timer = 0;
            FoodFace(u, f.CenterX - u.X, f.CenterZ - u.Z);
            EnterWorkplace(u, b);
            return;
        }
        u.Activity = UnitActivity.Idle;
        SetWaitReason(u, SmeltRules.Problem(b, i => StoredCount(b, i), i => SmeltStock(b, i), false) ?? SmeltRules.TextNoRoom);
        j.Timer += dt;
        if (j.Timer < SmeltRules.FetchWait) return;
        j.Timer = 0;
        if (CarriersOn(b).In || NearestDropOff(u, out _) == null) return; // the carriers bring it
        string need = SmeltFetch(b, load, out int count);
        if (need == null || (count = Math.Min(count, Room(b, need))) <= 0) return;
        j.Item = need;
        j.Load = count;
    }

    /// <summary>One step of a worker inside: the fire burns, the batch goes on; false = he comes out.</summary>
    bool SmeltInside(Unit u, Building b, double dt)
    {
        if (SmeltRules.Of(b.Def) is not { } p || !SmeltReady(b)) return false;
        var s = b.Food ??= new FoodState();
        _smithWorked[b.Id] = Changes.Now;
        if (!s.Working)
        {
            s.Working = true;
            MarkBuildingDirty(b);
        }
        double work = dt * ProductionFactor(b);
        s.Progress += p.NeedsFuel ? BurnFuel(b, work) : work;
        if (s.Progress < p.Seconds) return true;
        s.Progress = Math.Clamp(s.Progress - p.Seconds, 0, p.Seconds * 0.5); // the overshoot of a coarse step counts for the next batch
        if (!FinishBatch(b, p.Inputs, p.Output, p.OutputCount)) return false;
        Smelted?.Invoke(b, p.Output, p.OutputCount);
        if (StoredCount(b, p.Output) >= WorkerCarryCapacity(u.Team) && !CarriersOn(b).Out) return false; // a load is ready: out to carry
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
        double rate = ProductionFactor(b);
        return SmeltRules.Of(b.Def) is { } p && rate > 1e-9 ? Math.Max(0, p.Seconds - (b.Food?.Progress ?? 0)) / rate : BuildingLod.Interval;
    }
}
