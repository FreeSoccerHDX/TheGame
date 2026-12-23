using Gnomeworks.Game;

namespace Gnomeworks.Net;

// After an attack order: when the target is dead, gone or out of reach, the unit goes on with the next enemy close to
// where the order ended, and stops when there is none. Workers look a few metres around; soldiers as far as a defender
// follows, whatever their stance allows on its own - only Standhaft, Fliehen and a held position end the order at once.
// The circle stays around the first target's last place, so nobody is lured across the map from enemy to enemy.
public sealed partial class GameAuthority
{
    /// <summary>The order's target is done: attacks the next enemy near or becomes idle. <paramref name="skip"/> = an enemy it cannot reach.</summary>
    void AttackEnded(Unit u, long skip = 0)
    {
        bool soldier = MilitaryRules.IsSoldier(u);
        var c = CombatOf(u);
        if (!c.Clearing) (c.ClearX, c.ClearZ, c.Clearing) = (u.GoalX, u.GoalZ, true);
        if (skip != 0) c.ClearSkip = skip;
        var next = _unitCoarseMode || Queues(u) /* 0.49: the player's next order goes first */ ? null : soldier ? NextTroopTarget(u, c) : NextWorkerTarget(u, c);
        if (next == null)
        {
            c.Clearing = false;
            c.ClearSkip = 0;
            if (soldier) TroopIdle(u);
            else SetIdle(u);
            return;
        }
        c.HasChase = false;
        {
            u.Order = UnitOrder.Attack;
            u.Target = next.Id;
            (u.GoalX, u.GoalZ) = (next.X, next.Z);
            Mark(u);
        }
        if (soldier) TroopOf(u).Target = next.Id;
    }

    /// <summary>Forgets where an earlier order ended (a new attack order).</summary>
    void NewAttackOrder(Unit u)
    {
        var c = CombatOf(u);
        c.Clearing = false;
        c.ClearSkip = 0;
    }

    Unit NextWorkerTarget(Unit u, CombatState c)
    {
        if (CombatRules.Fraction(u) < CombatRules.WorkerFleeBelow) return null;
        return NearestInCircle(u, c, CombatRules.WorkerFollowUp, t => CombatRules.IsHostile(t) && FlightRules.CanHit(u, t)); // 0.46
    }

    Unit NextTroopTarget(Unit u, CombatState c)
    {
        var def = MilitaryRules.Get(u.Kind);
        if (def == null || def.Siege || MilitaryRules.Holds(u) || MilitaryRules.StanceOf(u) is TroopStance.StandFast or TroopStance.Flee) return null;
        return NearestInCircle(u, c, MilitaryRules.FollowUp, t => IsTroopTarget(u, t));
    }

    Unit NearestInCircle(Unit u, CombatState c, double radius, System.Func<Unit, bool> foe)
    {
        Unit best = null;
        double bestD = double.MaxValue;
        foreach (var t in TroopTargetsNear(c.ClearX, c.ClearZ, radius))
        {
            if (t.Id == c.ClearSkip || Units.Get(t.Id) == null || !foe(t) || Dist(t.X, t.Z, c.ClearX, c.ClearZ) > radius) continue;
            double d = Dist(u.X, u.Z, t.X, t.Z);
            if (d >= bestD) continue;
            (best, bestD) = (t, d);
        }
        return best;
    }
}
