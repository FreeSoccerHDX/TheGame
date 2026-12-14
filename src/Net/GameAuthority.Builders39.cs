using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.39 workers sent to a site by hand (construction, upgrade, repair, tear-down): they never stand there with full hands.
// - The load goes first: into the upgrade if it needs that item, to the nearest store if it is near and has room, else as
//   a normal pile beside the site (BuilderLoadRules, PileSpotBeside: not on a footprint or an entrance).
// - An upgrade whose materials still lie reserved in the store: the builder fetches them himself instead of waiting for a
//   carrier. Only when everything is already on the way he waits, and says so (WaitReasons.OnTheWay).
public sealed partial class GameAuthority
{
    const int LoadUndecided = 0, LoadToStore = 1, LoadBesideSite = 2;

    /// <summary>0.39: a builder got rid of his load: unit, item, count, "store", "pile" or "site" (tests, logs).</summary>
    public event Action<Unit, string, int, string> BuilderUnloaded;

    /// <summary>A finished building that can take builders now: a tear-down, or an own one with an upgrade or damage the stockpile can repair.</summary>
    bool WorkForBuilders(Building b, int team) => ConstructionSiteOverride == null && b.Construction == null
        && (DemolishRules.Running(b) || (TeamRules.CanControl(team, VillageRules.TeamOf(b)) && (UpgradeRunning(b) || RepairJobOpen(b))));

    /// <summary>BuildStep: the work at this finished building is its upgrade (a repair without material does not hold it up).</summary>
    bool UpgradeFirst(Building site) => UpgradeRunning(site) && !DemolishRules.Running(site) && (!DefenseRules.NeedsRepair(site) || !RepairAffordable(site));

    static void EndBuilderErrand(UnitBrain b)
    {
        b.LoadPlan = LoadUndecided;
        b.LoadStore = null;
        b.SiteLoad = 0;
        b.Goods = false; // 0.40
    }

    /// <summary>Before building: load and upgrade material; true = this step is used up.</summary>
    bool BuilderErrand(Unit u, UnitBrain b, Building site, Footprint f, double dt)
    {
        bool loaded = u.CarryCount > 0 && u.Carry != null;
        if (loaded && b.SiteLoad != site.Id) return !u.Auto && UnloadFirst(u, b, site, f, dt);
        if (!loaded) b.SiteLoad = 0;
        return !SiteCheck(site) && UpgradeFirst(site) && UpgradeSupplyRules.AnyMissing(site) && FetchForUpgrade(u, b, site, f, dt);
    }

    bool UnloadFirst(Unit u, UnitBrain b, Building site, Footprint f, double dt)
    {
        bool atSite = f.DistanceTo(u.X, u.Z) <= UnitRules.BuildingReach;
        if (!SiteCheck(site) && UpgradeFirst(site) && UpgradeSupplyRules.Missing(site, u.Carry) > 0)
        {
            if (!atSite) return false; // walks there with it
            string needed = u.Carry;
            int put = UpgradeSupplyRules.Deliver(site, needed, u.CarryCount, own: true, out int freed);
            if (freed > 0 && Village != null)
            {
                Village.Add(VillageRules.TeamOf(site), needed, freed);
                SyncVillage(VillageRules.TeamOf(site), needed);
            }
            BroadcastBuilding(site, 0);
            UpgradeSupplied?.Invoke(site, needed, put);
            TakeFromHands(u, put, "site");
            return true;
        }
        if (b.LoadPlan == LoadUndecided)
        {
            var store = NearestDropOff(u, out var sf);
            bool depositable = DepositOverride != null || VillageRules.CanDeposit(u.Carry);
            int free = DepositOverride != null ? int.MaxValue : FreeOf(u.Team, u.Carry, fresh: true);
            bool toStore = store != null && depositable
                && BuilderLoadRules.StoreFirst(sf.DistanceTo(u.X, u.Z), f.DistanceTo(sf.CenterX, sf.CenterZ), f.DistanceTo(u.X, u.Z), free, u.CarryCount);
            b.LoadPlan = toStore ? LoadToStore : LoadBesideSite;
            b.LoadStore = toStore ? store : null;
            b.Handled = false;
            if (toStore) Mark(u, () => u.Delivering = true);
        }
        if (b.LoadPlan == LoadToStore)
        {
            if (BringToStore(u, b, dt)) return true;
            b.LoadPlan = LoadBesideSite; // gone, full or no way: beside the site
            b.LoadStore = null;
            b.HasGoal = false;
            if (u.Delivering) Mark(u, () => u.Delivering = false);
            return false;
        }
        if (!atSite) return false; // walks to the site and puts it down there
        StopWalking(b);
        var (x, z) = PileSpotBeside(u.X, u.Z, f);
        var pile = Piles.Drop(x, z, new[] { new ItemStack(u.Carry, u.CarryCount) });
        if (pile != null) Sink?.Broadcast(new PileUpsertEvent(pile.Clone(), 0));
        TakeFromHands(u, u.CarryCount, "pile");
        b.LoadPlan = LoadUndecided;
        return true;
    }

    /// <summary>One step of bringing the load to the chosen store; false = not possible (any more).</summary>
    bool BringToStore(Unit u, UnitBrain b, double dt)
    {
        var store = b.LoadStore;
        if (store == null || Buildings.Get(store.Id) != store || !DropOffCheck(store)) return false;
        if (DepositOverride == null && FreeOf(u.Team, u.Carry, fresh: false) <= 0) return false;
        var f = store.GetFootprint();
        if (f.DistanceTo(u.X, u.Z) > UnitRules.BuildingReach)
        {
            b.Handled = false;
            var (sx, sz) = StandAt(u, f);
            return Walk(u, b, sx, sz, 0.2, dt) != WalkResult.Failed;
        }
        StopWalking(b);
        Face(u, f.CenterX - u.X, f.CenterZ - u.Z);
        if (DepositOverride == null && StoreHandlingWait(u, b, store, u.CarryCount, true)) return true;
        string item = u.Carry;
        int offered = u.CarryCount, accepted = Math.Clamp(Deposit(u.Team, item, offered), 0, offered);
        UnitDeposited?.Invoke(u, item, offered, accepted);
        TakeFromHands(u, accepted, "store");
        if (u.CarryCount > 0) return false;
        b.LoadPlan = LoadUndecided;
        b.LoadStore = null;
        return true;
    }

    void TakeFromHands(Unit u, int count, string where)
    {
        if (count <= 0) return;
        string item = u.Carry;
        Mark(u, () =>
        {
            u.CarryCount -= count;
            u.Delivering = false;
            if (u.CarryCount > 0) return;
            u.Carry = null;
            u.CarryCount = 0;
        });
        BuilderUnloaded?.Invoke(u, item, count, where);
    }

    /// <summary>The builder brings reserved upgrade materials from the nearest store; true = busy with it (or waiting for the last ones on the way).</summary>
    bool FetchForUpgrade(Unit u, UnitBrain b, Building site, Footprint f, double dt)
    {
        if (u.CarryCount > 0)
        {
            if (f.DistanceTo(u.X, u.Z) > UnitRules.BuildingReach) return false; // BuildStep walks him there
            TakeFromHands(u, DeliverUpgradeMaterial(site, u.Carry, u.CarryCount), "site");
            b.SiteLoad = 0; // a rest is an ordinary load again
            if (u.Want != null) Mark(u, () => u.Want = null);
            return true;
        }
        if (b.Wait > 0 && !b.Handled)
        {
            u.Activity = UnitActivity.Idle;
            SetWaitReason(u, WaitReasons.NoDropOff);
            return true;
        }
        string item = u.Want != null && UpgradeSupplyRules.Waiting(site, u.Want) > 0 ? u.Want
            : site.UpgradeWait?.Where(kv => kv.Value > 0).Select(kv => kv.Key).OrderBy(k => k, StringComparer.Ordinal).FirstOrDefault();
        if (item == null)
        {
            if (u.Want != null) Mark(u, () => u.Want = null);
            if (f.DistanceTo(u.X, u.Z) > UnitRules.BuildingReach) return false;
            if (u.Auto)
            {
                SetIdle(u); // the board has other work until the carriers are there
                return true;
            }
            StopWalking(b);
            u.Activity = UnitActivity.Idle;
            Face(u, f.CenterX - u.X, f.CenterZ - u.Z);
            SetWaitReason(u, WaitReasons.OnTheWay);
            return true;
        }
        if (u.Want != item) Mark(u, () => u.Want = item);
        var store = NearestDropOff(u, out var sf);
        bool noWay = store == null;
        if (!noWay && sf.DistanceTo(u.X, u.Z) > UnitRules.BuildingReach)
        {
            b.Handled = false;
            var (sx, sz) = StandAt(u, sf);
            noWay = Walk(u, b, sx, sz, 0.2, dt) == WalkResult.Failed;
            if (!noWay) return true;
        }
        if (noWay)
        {
            b.Handled = false;
            if (u.Auto) SetIdle(u);
            else b.Wait = 3.0;
            return true;
        }
        StopWalking(b);
        Face(u, sf.CenterX - u.X, sf.CenterZ - u.Z);
        int want = Math.Min(UpgradeSupplyRules.Waiting(site, item), WorkerCarryCapacity(u.Team));
        if (StoreHandlingWait(u, b, store, want, false)) return true;
        int got = TakeUpgradeMaterial(site, item, want);
        if (got <= 0) return true;
        b.SiteLoad = site.Id;
        b.HasGoal = false;
        Mark(u, () => (u.Carry, u.CarryCount) = (item, got));
        return true;
    }

    /// <summary>A builder carrying something he fetched for the upgrade of his site (the lost-material check counts it as on the way).</summary>
    bool BringsToUpgrade(Unit u) => u.Order == UnitOrder.Build && u.Target != 0 && u.CarryCount > 0 && u.Carry != null
        && _brains.TryGetValue(u.Id, out var b) && b.SiteLoad == u.Target;

    /// <summary>
    /// A spot for a pile beside a footprint, near (x, z): on no building and no entrance (the cells in front of a door), not in
    /// a tree or rock, on standable ground of about the same height. Falls back to (x, z).
    /// </summary>
    (double X, double Z) PileSpotBeside(double x, double z, Footprint f)
    {
        const double step = 0.5;
        var near = new List<Building>();
        Buildings?.Near(f.CenterX, f.CenterZ, Math.Max(f.W, f.D) + 12, near);
        var feet = near.Select(o => o.GetFootprint()).ToList();
        feet.Add(f);
        var doors = near.SelectMany(o => EntranceRules.CellsOf(o, BuildingDatabase.Get(o.Def))).ToList();
        double Door(double px, double pz) => doors.Count == 0 ? double.MaxValue
            : doors.Min(c => Dist(px, pz, Math.Clamp(px, c.X, c.X + 1.0), Math.Clamp(pz, c.Z, c.Z + 1.0)));
        bool Free(double px, double pz) => !feet.Any(o => o.DistanceTo(px, pz) < 0.4) && Door(px, pz) >= 0.6;
        float h0 = GroundAt?.Invoke(x, z) ?? 0f;
        var nav = UnitNav(x, z, x, z);
        foreach (double gap in new[] { 0.8, 1.6, 2.4, 3.2 })
        {
            (double X, double Z)? best = null;
            double bestD = double.MaxValue;
            for (double px = f.X0 - gap; px <= f.X1 + gap + 1e-6; px += step)
            for (double pz = f.Z0 - gap; pz <= f.Z1 + gap + 1e-6; pz += step)
            {
                if (f.DistanceTo(px, pz) < 0.5) continue;
                double d = Dist(px, pz, x, z);
                if (d >= bestD || !Free(px, pz) || nav.Natural(px, pz, UnitRules.Radius)) continue;
                if (GroundAt != null && (Math.Abs(GroundAt(px, pz) - h0) > 1f || !TerrainMigrationRules.Standable(GroundAt, px, pz, WaterLevel))) continue;
                if (Piles.Near(px, pz, PileStore.JoinRadius).Any(o => !Free(o.X, o.Z))) continue; // it would join a pile lying in the way
                (best, bestD) = ((px, pz), d);
            }
            if (best != null) return best.Value;
        }
        return (x, z);
    }
}
