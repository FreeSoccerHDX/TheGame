using System;
using System.Collections.Generic;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// Waffenschmiede (rules in src/Game/Weapons.cs). Carriers bring wood, stone and iron bars from the stockpile ("inputs" in
// data/buildings.json); the smith forges the weapon WeaponRules.Choose picks (the one the village has the fewest of,
// material in the building, fewer than StockCap in the stockpile); every SmithProduct.Seconds of work its material leaves
// the building's store and the weapon goes in; carriers take weapons to the stockpile one by one (TransportRules.IsUrgent).
// FoodState.Stage = forged weapon (index + 1), Working = the fire glows (every client sees it). The smith works inside like
// the miller (GameAuthority.Inside.cs); the workplace tick walks him to the door, where he waits when nothing can be made.
// The Werkzeugmacher (building.toolmaker) runs the same code; what it makes and how many the village wants is in
// GameAuthority.Toolmaker.cs. Works with the coarse 1 s step of far workers (registered EventIn).
public sealed partial class GameAuthority
{
    readonly Dictionary<long, double> _smithWorked = new();
    double _smithTimer;

    /// <summary>A Waffenschmiede finished a weapon: building, item (tests, logs).</summary>
    public event Action<Building, string> WeaponForged;
    void RegisterWeaponSmith()
    {
        RegisterWorkplace(WeaponRules.Smith, (a, u, b, dt) => a.WeaponSmithWork(u, b, dt));
        RegisterInsideWork(WeaponRules.Smith, (a, u, b, dt) => a.SmithInside(u, b, dt), (u, b) => SmithEventIn(u, b)); // 0.38: the smith works inside
        RegisterWorkplace(ToolMakingRules.Toolmaker, (a, u, b, dt) => a.WeaponSmithWork(u, b, dt)); // 0.39: the toolmaker works the same way
        RegisterInsideWork(ToolMakingRules.Toolmaker, (a, u, b, dt) => a.SmithInside(u, b, dt), (u, b) => SmithEventIn(u, b));
    }

    /// <summary>The weapon the smith forges now (index into WeaponRules.Products), -1 = nothing (no material, no room, enough in stock).</summary>
    int SmithPick(Building b)
    {
        int pick = WeaponRules.Pick(WeaponRules.ProductsOf(b.Def), item => StoredCount(b, item), p => ShopOver(b, p), item => BuildingToggleRules.Enabled(b, item)); // 0.36: locked recipes
        return pick >= 0 && Room(b, WeaponRules.ProductsOf(b.Def)[pick].Item) >= 1 ? pick : -1;
    }

    /// <summary>The workplace tick of the Waffenschmiede (see the file header).</summary>
    void WeaponSmithWork(Unit u, Building b, double dt)
    {
        if (b == null || b.Construction != null) return;
        var j = FoodJobOf(u, b);
        if (HandsFull(u, j)) return;
        var f = b.GetFootprint();
        if (!GoToDoor(u, j, b, f)) return;
        if (SmithPick(b) >= 0)
        {
            FoodFace(u, f.CenterX - u.X, f.CenterZ - u.Z);
            EnterWorkplace(u, b); // 0.38: inside the smithy (SmithInside forges)
            return;
        }
        // Nothing to forge: wait at the door; the fire goes out (TickWeapons).
        u.Activity = UnitActivity.Idle;
        var s = b.Food;
        if (s != null && (s.Working || s.Stage != 0))
        {
            (s.Working, s.Stage) = (false, 0);
            MarkBuildingDirty(b);
        }
        ToolmakerRests(u, b); // no tool is needed or none can be made: other work (GameAuthority.Toolmaker.cs)
    }

    /// <summary>0.38: one step of the smith inside (GameAuthority.Inside.cs): forges while there is something to forge; false = he comes out.</summary>
    bool SmithInside(Unit u, Building b, double dt)
    {
        int pick = SmithPick(b);
        if (pick < 0) return false;
        var s = b.Food ??= new FoodState();
        _smithWorked[b.Id] = Changes.Now;
        if (!s.Working || s.Stage != pick + 1)
        {
            (s.Working, s.Stage) = (true, pick + 1);
            MarkBuildingDirty(b);
        }
        var product = WeaponRules.ProductsOf(b.Def)[pick];
        s.Progress += dt * WorkAuraFactor(u);
        if (s.Progress < product.Seconds) return true;
        s.Progress = Math.Clamp(s.Progress - product.Seconds, 0, product.Seconds * 0.5); // the overshoot of a coarse step counts for the next one
        if (!FinishBatch(b, product.Inputs, product.Item, 1)) return false;
        if (CartRules.IsCart(product.Item)) CartMade(VillageRules.TeamOf(b)); // 0.45
        if (b.Def == WeaponRules.Smith) WeaponForged?.Invoke(b, product.Item);
        else ToolForged?.Invoke(b, product.Item);
        return SmithPick(b) >= 0;
    }

    /// <summary>A batch is done: its material leaves the building's store, the product goes in; false = nothing changed (material or room gone meanwhile).</summary>
    bool FinishBatch(Building b, IReadOnlyList<BuildCost> inputs, string product, int amount)
    {
        var taken = new List<(string Item, int Count)>();
        foreach (var c in inputs)
        {
            var (item, n) = ExtractFrom(b, it => it == c.Item, c.Amount);
            if (n > 0) taken.Add((item, n));
            if (n >= c.Amount) continue;
            foreach (var (back, count) in taken) InsertInto(b, back, count); // somebody took it meanwhile: nothing is lost
            return false;
        }
        if (Room(b, product) < amount || InsertInto(b, product, amount) <= 0)
        {
            foreach (var (back, count) in taken) InsertInto(b, back, count);
            return false;
        }
        MarkBuildingDirty(b);
        return true;
    }

    double SmithEventIn(Unit u, Building b)
    {
        var p = WeaponRules.Current(b) ?? (SmithPick(b) is int i and >= 0 ? WeaponRules.ProductsOf(b.Def)[i] : null);
        double rate = WorkAuraFactor(u);
        return p != null && rate > 1e-9 ? Math.Max(0, p.Seconds - (b.Food?.Progress ?? 0)) / rate : BuildingLod.Interval;
    }

    /// <summary>Once a second: a Waffenschmiede nobody worked at for a while lets its fire go out (shown on every client).</summary>
    void TickWeapons(double dt)
    {
        if (Buildings == null || _smithWorked.Count == 0) return;
        _smithTimer += dt;
        if (_smithTimer < 1.0) return;
        _smithTimer = 0;
        double now = Changes.Now;
        foreach (long id in new List<long>(_smithWorked.Keys))
        {
            var b = Buildings.Get(id);
            if (b == null || (!WeaponRules.IsWorkshop(b.Def) && !SmeltRules.Is(b.Def)))
            {
                _smithWorked.Remove(id);
                continue;
            }
            if (now - _smithWorked[id] <= 1.5 + UnitLod.CoarseInterval) continue;
            _smithWorked.Remove(id);
            if (b.Food is { Working: true } s)
            {
                (s.Working, s.Stage) = (false, 0);
                MarkBuildingDirty(b);
            }
        }
    }
}
