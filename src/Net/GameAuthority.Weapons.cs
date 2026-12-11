using System;
using System.Collections.Generic;
using ModularSandbox.Game;

namespace ModularSandbox.Net;

// 0.34 Waffenschmiede (agent D; rules in src/Game/Weapons.cs). One smith works at the front of the building like the
// sawyer: carriers bring wood, stone and iron bars from the stockpile ("inputs" in data/buildings.json); the smith forges
// the weapon WeaponRules.Choose picks (the one the village has the fewest of, material in the building, fewer than
// StockCap in the stockpile); every SmithProduct.Seconds of work its material leaves the building's store and the weapon
// goes in; carriers take weapons to the stockpile one by one (JobRules.OutputCarryMinOf). FoodState.Stage = forged weapon
// (index + 1), Working = the fire glows (every client sees it). Works with the coarse 1 s step of far workers.
public sealed partial class GameAuthority
{
    readonly Dictionary<long, double> _smithWorked = new();
    double _smithTimer;

    /// <summary>A Waffenschmiede finished a weapon: building, item (tests, logs).</summary>
    public event Action<Building, string> WeaponForged;

    void WeaponSmithWork(Unit u, Building b, double dt)
    {
        if (b == null || b.Construction != null) return;
        var j = FoodJobOf(u, b);
        var s = b.Food ??= new FoodState();
        var f = b.GetFootprint();
        var (dx, dz) = FoodStandAt(u, f);
        if (!GoTo(u, j, dx, dz)) return;
        int team = VillageRules.TeamOf(b);
        int pick = WeaponRules.Choose(item => StoredCount(b, item), item => Village?.Count(team, item) ?? 0, item => BuildingToggleRules.Enabled(b, item)); // 0.36: locked recipes
        if (pick < 0 || Room(b, WeaponRules.Products[pick].Item) < 1)
        {
            u.Activity = UnitActivity.Idle;
            if (s.Working || s.Stage != 0)
            {
                (s.Working, s.Stage) = (false, 0);
                MarkBuildingDirty(b);
            }
            return;
        }
        _smithWorked[b.Id] = Changes.Now;
        if (!s.Working || s.Stage != pick + 1)
        {
            (s.Working, s.Stage) = (true, pick + 1);
            MarkBuildingDirty(b);
        }
        u.Activity = UnitActivity.Work;
        FoodFace(u, f.CenterX - u.X, f.CenterZ - u.Z);
        var product = WeaponRules.Products[pick];
        s.Progress += dt * WorkAuraFactor(u);
        if (s.Progress < product.Seconds) return;
        s.Progress = Math.Clamp(s.Progress - product.Seconds, 0, product.Seconds * 0.5); // the overshoot of a coarse step counts for the next one
        var taken = new List<(string Item, int Count)>();
        foreach (var c in product.Inputs)
        {
            var (item, n) = ExtractFrom(b, it => it == c.Item, c.Amount);
            if (n > 0) taken.Add((item, n));
            if (n >= c.Amount) continue;
            foreach (var (back, count) in taken) InsertInto(b, back, count); // somebody took it meanwhile: nothing is lost
            return;
        }
        if (InsertInto(b, product.Item, 1) <= 0)
        {
            foreach (var (back, count) in taken) InsertInto(b, back, count);
            return;
        }
        WeaponForged?.Invoke(b, product.Item);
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
            if (b == null || b.Def != WeaponRules.Smith)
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
