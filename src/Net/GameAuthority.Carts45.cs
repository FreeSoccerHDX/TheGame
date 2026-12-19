using System;
using System.Collections.Generic;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.45 handcarts (rules in src/Game/Carts45.cs). Invariant: every cart is either an item (stock, workshop, pile, hands) or
// Unit.Cart of exactly one carrier. TakeCart and ReturnCart are the only places that change Unit.Cart: one takes the item out
// of the stock, the other puts it back (above the store's cap, so none is ever lost).
public sealed partial class GameAuthority
{
    /// <summary>A carrier took a handcart (true) or it went back into the stock (false) (tests, logs).</summary>
    public event Action<Unit, bool> CartChanged;

    /// <summary>The team knows handcarts.</summary>
    public bool CartsUnlocked(int team) => Modifier(team, CartRules.KeyLoad) > 0;

    /// <summary>Items this worker carries, with his cart (WorkerCarryCapacity = without).</summary>
    public int CarryCapacityOf(Unit u) => CartCapacity(u.Team, u.Cart);

    int CartCapacity(int team, bool cart)
    {
        int normal = WorkerCarryCapacity(team);
        return cart ? CartRules.Capacity(normal, true, Modifier(team, CartRules.KeyLoad)) : normal;
    }

    /// <summary>Workers of the team with a handcart.</summary>
    public int CartsInUse(int team)
    {
        int n = 0;
        foreach (var u in Units.All)
            if (u.Cart && u.Team == team) n++;
        return n;
    }

    /// <summary>A carrier standing at a store takes a cart if one is there.</summary>
    bool TakeCart(Unit u)
    {
        Brain(u).EndCartPlan();
        if (u.Cart || u.Kind != UnitRules.Worker || u.Porter == 0 && u.PorterAt == 0 || Village == null || !CartsUnlocked(u.Team)) return false;
        if (Village.Take(u.Team, CartRules.Item, 1) <= 0) return false;
        Mark(u, () => u.Cart = true);
        SyncVillage(u.Team, CartRules.Item);
        CartChanged?.Invoke(u, true);
        return true;
    }

    void ReturnCart(Unit u)
    {
        if (!u.Cart || Village == null) return;
        Mark(u, () => u.Cart = false);
        Village.Add(u.Team, CartRules.Item, 1);
        SyncVillage(u.Team, CartRules.Item);
        CartChanged?.Invoke(u, false);
    }

    /// <summary>The cart goes back once its carrier has other work, or belongs to a clan that does not know carts (it joined another one) (TickTransport, SetPorter).</summary>
    void CheckCart(Unit u)
    {
        if (!u.Cart) return;
        int normal = WorkerCarryCapacity(u.Team);
        if (!CartRules.Keeps(u, normal) || u.CarryCount <= normal && !CartsUnlocked(u.Team)) ReturnCart(u);
    }

    /// <summary>Walking speed factor of a carrier with a cart.</summary>
    double CartSpeed(Unit u)
    {
        if (!u.Cart) return 1;
        var ways = Ways;
        if (ways.Any && ways.Elevated(u.X, u.Z, u.Up) != null) return CartRules.StairSpeed;
        return ways.PathCells > 0 && ways.PathFactor(u.X, u.Z) > 1 ? CartRules.PathSpeed : CartRules.GroundSpeed;
    }

    // ---------------------------------------------------------------- job board

    /// <summary>Items a carrier on a job brings away or along: carrier places are counted in real loads.</summary>
    int ExpectedLoad(JobBoard board, Unit u)
    {
        if (u.CarryCount > 0) return u.Cart && u.Target != 0 && u.Order == UnitOrder.Carry ? Math.Max(u.CarryCount, board.Carry) : board.Carry; // fetched goods left the building already
        return u.Cart || _brains.TryGetValue(u.Id, out var br) && br.CartPlan ? board.CartCarry : board.Carry;
    }

    /// <summary>A new job bigger than a normal load: he gets a free cart at the store he fetches the goods from, or at one hardly off his way.</summary>
    void PlanCart(Unit u, JobBoard board, OpenJob job)
    {
        if (u.Cart || board.Carts <= 0 || job.Amount <= board.Carry || u.CarryCount > 0 || u.Porter == 0) return;
        var br = Brain(u);
        if (u.Order != UnitOrder.Carry || u.Source != 0)
        {
            var (tx, tz) = (job.X, job.Z);
            if (u.Order == UnitOrder.Carry && Buildings.Get(u.Source) is { } src)
            {
                var sf = src.GetFootprint();
                (tx, tz) = (sf.CenterX, sf.CenterZ);
            }
            double direct = Dist(u.X, u.Z, tx, tz), best = CartRules.MaxDetour;
            long at = 0;
            for (int i = 0; i < board.DropOffs.Count; i++)
            {
                if (KickedFrom(u.Id, board.DropOffs[i].Id)) continue;
                double detour = board.DropFeet[i].DistanceTo(u.X, u.Z) + board.DropFeet[i].DistanceTo(tx, tz) - direct;
                if (detour <= best) (best, at) = (detour, board.DropOffs[i].Id);
            }
            if (at == 0) return;
            br.CartAt = at;
        }
        br.CartPlan = true;
        board.Carts--;
    }

    /// <summary>On the way to the store where he takes a cart for his job; false = he has it or goes without.</summary>
    bool CartErrand(Unit u, UnitBrain b, double dt)
    {
        if (b.CartAt == 0) return false;
        var store = Buildings.Get(b.CartAt);
        if (u.Cart || u.CarryCount > 0 || store == null || (Village?.Count(u.Team, CartRules.Item) ?? 0) <= 0)
        {
            b.EndCartPlan();
            return false;
        }
        var way = WalkToDoor(u, b, store, store.GetFootprint(), dt);
        if (way == WalkResult.Walking) return true;
        StopWalking(b);
        if (way == WalkResult.Arrived) TakeCart(u);
        b.EndCartPlan();
        return true;
    }

    // ---------------------------------------------------------------- workshop

    sealed class CartCount
    {
        public double At = double.NegativeInfinity;
        public int Over;
    }

    readonly Dictionary<int, CartCount> _cartCounts = new();

    /// <summary>Carts of the team above one per carrier (negative = the Werkzeugmacher makes one), less the spare one; counted once a second.</summary>
    int CartsOver(int team, bool spare)
    {
        if (!CartsUnlocked(team)) return 0;
        if (!_cartCounts.TryGetValue(team, out var c)) _cartCounts[team] = c = new CartCount();
        if (JobTime - c.At >= 1 || JobTime < c.At)
        {
            c.At = JobTime;
            int porters = 0, carts = Village?.Count(team, CartRules.Item) ?? 0;
            foreach (var u in Units.All)
            {
                if (u.Team != team) continue;
                if (u.Porter != 0 || u.PorterAt != 0) porters++;
                if (u.Cart) carts++;
                if (u.Carry == CartRules.Item) carts += u.CarryCount;
            }
            foreach (var b in Buildings.All)
                if (b.Def == ToolMakingRules.Toolmaker && VillageRules.TeamOf(b) == team) carts += StoredCount(b, CartRules.Item);
            c.Over = carts - CartRules.Wanted(porters, spare: false);
        }
        return c.Over - (spare ? CartRules.Spare : 0);
    }

    /// <summary>A workshop finished one: count again at once (or it would make one too many).</summary>
    void CartMade(int team)
    {
        if (_cartCounts.TryGetValue(team, out var c)) c.At = double.NegativeInfinity;
    }

    /// <summary>Material only carts need (planks) comes to the workshop only while a cart is wanted; everything else as before.</summary>
    bool CartInputWanted(Building b, string item)
    {
        if (b?.Def != ToolMakingRules.Toolmaker) return true;
        bool cart = false;
        foreach (var p in ToolMakingRules.Products)
            foreach (var c in p.Inputs)
                if (c.Item == item)
                {
                    if (p.Item != CartRules.Item) return true;
                    cart = true;
                }
        return !cart || BuildingToggleRules.Enabled(b, CartRules.Item) && CartsOver(VillageRules.TeamOf(b), spare: true) < 0;
    }
}
