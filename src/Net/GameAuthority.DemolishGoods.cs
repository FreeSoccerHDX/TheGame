using System;
using System.Collections.Generic;
using System.Linq;
using ModularSandbox.Game;

namespace ModularSandbox.Net;

// 0.40 goods of a tear-down (playtest: "the player suddenly gets the items instead of the worker who takes it down").
// The goods belong to whoever does the work, not to whoever gave the order:
// - The work is counted per hero and for all workers together (_demolishWork, not saved: after a load only the rest counts).
// - A hero who did more than half of it and still stands there gets them into his backpack (the rest beside it, as before).
// - Else they lie as a pile where the building stood and the workers of the tear-down carry them to the store: each takes a
//   load, with room in his hands he first tears down the next building near by (a row of palisades = full hands, few walks),
//   comes back until the pile is gone and then goes on with the next site. A full store: the pile stays, carriers
//   ("Transport") fetch it later. Cancelled sites and replaced walls were paid from the stockpile and go back there
//   (RefundToVillage, ReplaceWalls); what has no room lies beside them.
public sealed partial class GameAuthority
{
    /// <summary>0.40: with room in his hands a worker tears down the next building within this distance (m) before he walks to the store.</summary>
    const double GoodsDetour = 12;

    /// <summary>0.40: the goods of a tear-down: building id, "hero", "workers" (some carry it), or "pile" (tests, logs).</summary>
    public event Action<long, string> DemolishGoods;

    sealed class DemolishShare
    {
        public double Workers;
        public readonly Dictionary<int, double> Heroes = new();
    }

    readonly Dictionary<long, DemolishShare> _demolishWork = new();

    void CountDemolishWork(Building b, double seconds, int hero)
    {
        if (!_demolishWork.TryGetValue(b.Id, out var s)) _demolishWork[b.Id] = s = new DemolishShare();
        if (hero != 0) s.Heroes[hero] = s.Heroes.GetValueOrDefault(hero) + seconds;
        else s.Workers += seconds;
    }

    /// <summary>The hero who gets the goods: he did more than half of the counted work and stands at the building; 0 = nobody.</summary>
    int GoodsHero(Building b, Footprint f)
    {
        if (!_demolishWork.TryGetValue(b.Id, out var s) || s.Heroes.Count == 0) return 0;
        var best = s.Heroes.MaxBy(h => h.Value);
        if (best.Value * 2 <= s.Workers + s.Heroes.Values.Sum()) return 0;
        return _players.TryGetValue(best.Key, out var p) && !p.Swimming && f.DistanceTo(p.X, p.Z) <= HeroBuildReach + ReachSlack ? best.Key : 0;
    }

    /// <summary>
    /// Puts goods down at (x, z): what the store takes in one pile (returned; carriers fetch only piles of such items),
    /// anything else in a second one beside it.
    /// </summary>
    ItemPile DropGoods(double x, double z, IReadOnlyCollection<ItemStack> items)
    {
        ItemPile Put(double px, double pz, List<ItemStack> part)
        {
            var pile = part.Count == 0 ? null : Piles.Drop(px, pz, part);
            if (pile != null) Sink?.Broadcast(new PileUpsertEvent(pile.Clone(), 0));
            return pile;
        }
        var goods = items.Where(i => VillageRules.CanDeposit(i.Item)).ToList();
        var other = items.Where(i => !VillageRules.CanDeposit(i.Item)).ToList();
        var main = Put(x, z, goods);
        Put(x + (goods.Count > 0 ? PileStore.JoinRadius * 1.6 : 0), z, other);
        return main;
    }

    /// <summary>The workers who tore the building down carry the pile away; true = at least one does.</summary>
    bool GoodsToWorkers(Unit finisher, long buildingId, ItemPile pile)
    {
        if (finisher == null || pile == null) return false;
        var crew = new List<Unit> { finisher };
        foreach (var o in Units.All)
            if (o != finisher && o.Order == UnitOrder.Build && o.Target == buildingId && o.Team == finisher.Team) crew.Add(o);
        int left = pile.Items.Sum(i => i?.Count ?? 0);
        bool any = false;
        foreach (var u in crew)
        {
            if (left <= 0) break;
            if (!CarryGoods(u, pile)) continue;
            any = true;
            left -= Math.Max(0, WorkerCarryCapacity(u.Team) - u.CarryCount);
        }
        return any;
    }

    bool CarryGoods(Unit u, ItemPile pile)
    {
        if (NearestDropOff(u, out _) == null || (DepositOverride == null && PileHaulItem(u.Team, pile) == null)) return false;
        bool auto = u.Auto;
        Reset(u, UnitOrder.Haul);
        u.Target = pile.Id;
        u.Auto = auto;
        (u.GoalX, u.GoalZ) = (pile.X, pile.Z);
        var b = Brain(u);
        (b.Goods, b.GoodsX, b.GoodsZ) = (true, pile.X, pile.Z);
        return true;
    }

    /// <summary>HaulStep took a load of goods: with room left he tears down the next building near by first; true = he does.</summary>
    bool GoodsNext(Unit u, UnitBrain b)
    {
        if (!b.Goods || u.CarryCount <= 0 || u.CarryCount >= WorkerCarryCapacity(u.Team) || WorkerLevel(u) <= IntelligenceRules.OrdersLevel) return false;
        var next = NearestBuilding(u, o => DemolishJobOpen(o) && VillageRules.TeamOf(o) == u.Team
            && BuildPriceRules.Refund(o, BuildingDatabase.Get(o.Def)).Any(c => c.Item == u.Carry), GoodsDetour);
        if (next == null) return false;
        var (x, z) = (b.GoodsX, b.GoodsZ);
        BuildNext(u, next);
        (b.Goods, b.GoodsX, b.GoodsZ) = (true, x, z);
        b.SiteLoad = next.Id; // the load stays in his hands
        return true;
    }

    /// <summary>BuildStep: the building he wanted to add to his load is gone: the next one, else the load goes to the store; false = no such load.</summary>
    bool GoodsGoOn(Unit u, UnitBrain b)
    {
        if (!b.Goods || u.CarryCount <= 0) return false;
        if (GoodsNext(u, b)) return true;
        bool auto = u.Auto;
        var (x, z) = (b.GoodsX, b.GoodsZ);
        Reset(u, UnitOrder.Haul); // no pile: HaulStep delivers, then GoodsDone
        u.Auto = auto;
        (u.GoalX, u.GoalZ) = (x, z);
        (b.Goods, b.GoodsX, b.GoodsZ) = (true, x, z);
        return true;
    }

    /// <summary>The goods are in the store (or nothing can be carried): on to the next site near the old one, else idle.</summary>
    void GoodsDone(Unit u, UnitBrain b)
    {
        Building next = null;
        if (b.Goods && WorkerLevel(u) > IntelligenceRules.OrdersLevel)
        {
            double best = UnitRules.NextSiteRadius;
            foreach (var o in Buildings.All)
            {
                if (VillageRules.TeamOf(o) != u.Team || !NextSite(o)) continue;
                double d = o.GetFootprint().DistanceTo(b.GoodsX, b.GoodsZ);
                if (d < best) (best, next) = (d, o);
            }
        }
        if (next == null) SetIdle(u);
        else BuildNext(u, next);
    }

    void BuildNext(Unit u, Building site)
    {
        bool auto = u.Auto;
        Reset(u, UnitOrder.Build);
        u.Target = site.Id;
        u.Auto = auto;
    }

    /// <summary>A site a builder goes on with by himself: not an upgrade that still waits for its turn (GameAuthority.CollectiveUpgrades.cs).</summary>
    bool NextSite(Building b) => SiteOrRepair(b) && (!UpgradeWaits(b) || DefenseRules.NeedsRepair(b) || DemolishRules.Running(b));
}
