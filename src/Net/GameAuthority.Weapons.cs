using System;
using System.Collections.Generic;
using ModularSandbox.Game;

namespace ModularSandbox.Net;

// 0.34 Waffenschmiede (agent D; rules in src/Game/Weapons.cs). Carriers bring wood, stone and iron bars from the stockpile
// ("inputs" in data/buildings.json); the smith forges the weapon WeaponRules.Choose picks (the one the village has the
// fewest of, material in the building, fewer than StockCap in the stockpile); every SmithProduct.Seconds of work its
// material leaves the building's store and the weapon goes in; carriers take weapons to the stockpile one by one
// (JobRules.OutputCarryMinOf). FoodState.Stage = forged weapon (index + 1), Working = the fire glows (every client sees it).
//
// 0.38 (agent F, playtest "Arbeiter sollten auch in eine Waffenschmiede gehen … gelegentlich die Items wegbringen"): the
// smith works INSIDE like the miller and the sawyer (GameAuthority.Inside.cs: UnitActivity.Inside, hidden, listed in the
// window with "Rausholen"). The workplace tick (WeaponSmithWork) walks him to the door (DoorStand: the model front, also
// for a turned building) and decides:
//   1. carrying weapons → to the nearest store (MillDeliver); carrying material → into the smithy;
//   2. the smithy is (nearly) full of weapons (WeaponRules.CarriesOut) and no carrier is already on the way to fetch
//      them → he takes a load of the most numerous weapon out and carries it to the store himself;
//   3. something can be forged → inside (SmithInside counts the batch, comes out when a load is ready or nothing is left);
//   4. else he waits at the door; after WeaponRules.FetchWait sim seconds without a carrier bringing material he walks to
//      the store and fetches the missing input himself (WeaponRules.FetchNeed), then goes back.
// Works with the coarse 1 s step of far workers (registered EventIn). Nothing new is saved: a load in hand is the
// saved Unit.Carry; the fetch target and the wait timer live in the authority's FoodJob and start over after loading.
public sealed partial class GameAuthority
{
    readonly Dictionary<long, double> _smithWorked = new();
    readonly Dictionary<long, (double Next, bool Out, bool In)> _smithCarriers = new();
    double _smithTimer;

    /// <summary>A Waffenschmiede finished a weapon: building, item (tests, logs).</summary>
    public event Action<Building, string> WeaponForged;
    /// <summary>0.38: a smith came out with a load: building, item, count, true = weapons to the store, false = material fetched from the store (tests, logs).</summary>
    public event Action<Unit, Building, string, int, bool> SmithCarried;

    void RegisterWeaponSmith()
    {
        RegisterWorkplace(WeaponRules.Smith, (a, u, b, dt) => a.WeaponSmithWork(u, b, dt));
        RegisterInsideWork(WeaponRules.Smith, (a, u, b, dt) => a.SmithInside(u, b, dt), (u, b) => SmithEventIn(u, b)); // 0.38: the smith works inside
    }

    /// <summary>0.38: where workers enter and leave a building: in front of the middle of the model front (−Z at rotation 0, turned with the building).</summary>
    static (double X, double Z) DoorStand(Building b, Footprint f)
    {
        var (dx, dz) = MineRules.Front(b.Rotation);
        double half = dx != 0 ? f.W * 0.5 : f.D * 0.5, gap = UnitRules.Radius + 0.45;
        return (f.CenterX + dx * (half + gap), f.CenterZ + dz * (half + gap));
    }

    /// <summary>The weapon the smith forges now (index into WeaponRules.Products), -1 = nothing (no material, no room, enough in stock).</summary>
    int SmithPick(Building b)
    {
        int team = VillageRules.TeamOf(b);
        int pick = WeaponRules.Choose(item => StoredCount(b, item), item => Village?.Count(team, item) ?? 0, item => BuildingToggleRules.Enabled(b, item)); // 0.36: locked recipes
        return pick >= 0 && Room(b, WeaponRules.Products[pick].Item) >= 1 ? pick : -1;
    }

    /// <summary>Finished weapons in the smithy.</summary>
    static int SmithWeapons(Building b)
    {
        int n = 0;
        foreach (var p in WeaponRules.Products) n += StoredCount(b, p.Item);
        return n;
    }

    /// <summary>Free storage slots of a building.</summary>
    static int FreeSlots(Building b)
    {
        int slots = UpgradeRules.StorageSlots(b, BuildingDatabase.Get(b.Def)), used = 0;
        foreach (var s in b.Storage ?? new List<SlotData>())
            if (s != null && s.Count > 0 && !string.IsNullOrEmpty(s.Item)) used++;
        return Math.Max(0, slots - used);
    }

    /// <summary>The workplace tick of the Waffenschmiede (see the file header).</summary>
    void WeaponSmithWork(Unit u, Building b, double dt)
    {
        if (b == null || b.Construction != null) return;
        var j = FoodJobOf(u, b);
        var def = BuildingDatabase.Get(b.Def);
        if (u.Carry != null && u.CarryCount > 0)
        {
            if (JobRules.IsInput(def, u.Carry)) SmithBringIn(u, j, b);
            else MillDeliver(u, j); // weapons (or anything else in hand) to the nearest store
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
        var f = b.GetFootprint();
        var (dx, dz) = DoorStand(b, f);
        if (!GoTo(u, j, dx, dz)) return;
        int team = VillageRules.TeamOf(b);
        int weapons = SmithWeapons(b);
        if (WeaponRules.CarriesOut(weapons, FreeSlots(b)) && !CarriersOn(b).Out && NearestDropOff(u, out _) != null)
        {
            // Out with a load: the weapon the smithy holds most of (a carrier on the way fetches them instead).
            string item = null;
            int most = 0;
            foreach (var p in WeaponRules.Products)
            {
                int n = StoredCount(b, p.Item);
                if (n > most && FreeOf(team, p.Item, fresh: false) > 0) (item, most) = (p.Item, n);
            }
            if (item != null)
            {
                var (taken, n) = ExtractFrom(b, it => it == item, Math.Min(most, WorkerCarryCapacity(u.Team)));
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
        }
        if (SmithPick(b) >= 0)
        {
            j.Timer = 0;
            FoodFace(u, f.CenterX - u.X, f.CenterZ - u.Z);
            EnterWorkplace(u, b); // 0.38: inside the smithy (SmithInside forges)
            return;
        }
        // Nothing to forge: wait at the door; the fire goes out (TickWeapons), after a while he fetches material himself.
        u.Activity = UnitActivity.Idle;
        var s = b.Food;
        if (s != null && (s.Working || s.Stage != 0))
        {
            (s.Working, s.Stage) = (false, 0);
            MarkBuildingDirty(b);
        }
        j.Timer += dt;
        if (j.Timer < WeaponRules.FetchWait) return;
        j.Timer = 0;
        if (CarriersOn(b).In || Village == null) return; // the carriers bring it
        string need = WeaponRules.FetchNeed(item => StoredCount(b, item), item => Village.Count(team, item), item => BuildingToggleRules.Enabled(b, item),
            WorkerCarryCapacity(u.Team), out int count);
        if (need == null || NearestDropOff(u, out _) == null) return;
        count = Math.Min(count, Room(b, need));
        if (count <= 0) return;
        j.Item = need;
        j.Load = count;
    }

    /// <summary>0.38: carriers of the team on the way to the smithy: to take weapons out (Source) / to bring material (Target). Looked up every CarrierScan s.</summary>
    (bool Out, bool In) CarriersOn(Building b)
    {
        double now = Changes.Now;
        if (_smithCarriers.TryGetValue(b.Id, out var c) && now < c.Next) return (c.Out, c.In);
        bool o = false, i = false;
        int team = VillageRules.TeamOf(b);
        foreach (var w in Units.All)
        {
            if (w.Order != UnitOrder.Carry || w.Team != team) continue;
            if (w.Source == b.Id) o = true;
            if (w.Target == b.Id) i = true;
            if (o && i) break;
        }
        _smithCarriers[b.Id] = (now + WeaponRules.CarrierScan, o, i);
        return (o, i);
    }

    /// <summary>0.38: the smith walks to the nearest store and takes the material named in the job (j.Item, j.Load).</summary>
    void SmithFetch(Unit u, FoodJob j, Building b)
    {
        var drop = NearestDropOff(u, out var f);
        if (drop == null || Village == null)
        {
            j.Item = null;
            return;
        }
        if (f.DistanceTo(u.X, u.Z) > UnitRules.BuildingReach)
        {
            var (sx, sz) = StandAt(u, f);
            if (GoTo(u, j, sx, sz) && f.DistanceTo(u.X, u.Z) > UnitRules.BuildingReach && ++j.Spot > 3)
            {
                j.Spot = 0;
                j.Item = null; // cannot get there: back to the door, try again later
            }
            return;
        }
        j.Moving = false;
        j.Spot = 0;
        string item = j.Item;
        j.Item = null;
        int n = Math.Min(j.Load, Village.Count(u.Team, item));
        if (n <= 0) return;
        int took = Village.Take(u.Team, item, n);
        if (took <= 0) return;
        SyncVillage(u.Team, item);
        FoodFace(u, f.CenterX - u.X, f.CenterZ - u.Z);
        Mark(u, () =>
        {
            u.Carry = item;
            u.CarryCount = took;
            u.Delivering = false;
        });
        SmithCarried?.Invoke(u, b, item, took, false);
    }

    /// <summary>0.38: the smith brings fetched material to the door and puts it into the smithy (what does not fit goes back to the store).</summary>
    void SmithBringIn(Unit u, FoodJob j, Building b)
    {
        var f = b.GetFootprint();
        var (dx, dz) = DoorStand(b, f);
        if (!GoTo(u, j, dx, dz)) return;
        string item = u.Carry;
        int put = InsertInto(b, item, u.CarryCount);
        int left = u.CarryCount - Math.Max(0, put);
        if (left > 0) left -= Math.Clamp(Deposit(u.Team, item, left), 0, left); // no room any more: back into the stockpile
        Mark(u, () =>
        {
            u.Carry = left > 0 ? item : null;
            u.CarryCount = Math.Max(0, left);
            u.Delivering = false;
        });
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
        var product = WeaponRules.Products[pick];
        s.Progress += dt * WorkAuraFactor(u);
        if (s.Progress < product.Seconds) return true;
        s.Progress = Math.Clamp(s.Progress - product.Seconds, 0, product.Seconds * 0.5); // the overshoot of a coarse step counts for the next one
        var taken = new List<(string Item, int Count)>();
        foreach (var c in product.Inputs)
        {
            var (item, n) = ExtractFrom(b, it => it == c.Item, c.Amount);
            if (n > 0) taken.Add((item, n));
            if (n >= c.Amount) continue;
            foreach (var (back, count) in taken) InsertInto(b, back, count); // somebody took it meanwhile: nothing is lost
            return false;
        }
        if (InsertInto(b, product.Item, 1) <= 0)
        {
            foreach (var (back, count) in taken) InsertInto(b, back, count);
            return false;
        }
        MarkBuildingDirty(b);
        WeaponForged?.Invoke(b, product.Item);
        if (WeaponRules.CarriesOut(SmithWeapons(b), FreeSlots(b)) && !CarriersOn(b).Out) return false; // a load is ready: out to carry
        return SmithPick(b) >= 0;
    }

    double SmithEventIn(Unit u, Building b)
    {
        var p = WeaponRules.Current(b) ?? (SmithPick(b) is int i and >= 0 ? WeaponRules.Products[i] : null);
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
            if (b == null || b.Def != WeaponRules.Smith)
            {
                _smithWorked.Remove(id);
                _smithCarriers.Remove(id);
                continue;
            }
            if (now - _smithWorked[id] <= 1.5 + UnitLod.CoarseInterval) continue;
            _smithWorked.Remove(id);
            _smithCarriers.Remove(id);
            if (b.Food is { Working: true } s)
            {
                (s.Working, s.Stage) = (false, 0);
                MarkBuildingDirty(b);
            }
        }
    }
}
