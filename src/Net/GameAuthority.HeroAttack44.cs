using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.44 (plan43, package B): the explicit attack order on a foreign hero. TroopCommand Op "attack_hero" (Value = the hero's
// net id) gives the selected soldiers UnitOrder.Attack with Target 0 and remembers the hero here; the soldier step
// (GameAuthority.Military.cs, case Attack) chases and strikes him (Combat43Rules.HeroBlow) until he is down, protected, out
// of the war or farther than MilitaryRules.OrderedChaseLimit - then the usual follow-up (AttackEnded) takes over.
public sealed partial class GameAuthority
{
    /// <summary>Soldier -> hero (net id) it was ordered to attack.</summary>
    readonly Dictionary<long, int> _heroOrders = new();

    /// <summary>Attack orders on heroes taken so far (tests).</summary>
    public int HeroAttackOrders { get; private set; }

    /// <summary>The hero a soldier is ordered to attack (0 = none; tests).</summary>
    public int HeroOrderOf(long unitId) =>
        _heroOrders.TryGetValue(unitId, out int net) && Units.Get(unitId) is { Order: UnitOrder.Attack, Target: 0 } ? net : 0;

    /// <summary>Checks and applies TroopCommand "attack_hero"; returns the number of soldiers that took it (0 = refused).</summary>
    int HeroAttackCommand(int netId, TroopCommand c)
    {
        if (c.Units == null || c.Units.Count == 0 || TooManyUnits(netId, c.Units)) return 0;
        int team = TeamOf(netId), hero = c.Value;
        var all = c.Units.Distinct().Select(Units.Get).Where(MilitaryRules.IsSoldier).ToList();
        var units = all.Where(u => MayCommandTroops(team, u.Team)).ToList();
        if (units.Count == 0)
        {
            if (all.Count > 0) MilitaryRefuse(netId, MilitaryRules.TextNotYourTroops, $"attack_hero for {all.Count} soldiers of team {all[0].Team}");
            return 0;
        }
        units.RemoveAll(u => MilitaryRules.Get(u.Kind)?.Siege == true);
        if (units.Count == 0)
        {
            MilitaryRefuse(netId, HeroAttackRules.TextNoFighter, $"attack_hero #{hero} with rams only");
            return 0;
        }
        if (!_players.TryGetValue(hero, out var p)) return 0;
        int heroTeam = TeamOf(hero);
        string why = HeroAttackRules.Refusal(team, heroTeam, StanceOf(team, heroTeam), PvpEnabled);
        if (why == null && (p.Swimming || p.Vitals == null || p.Vitals.Health <= 0 || HeroIsDown(hero) || HeroProtected(hero))) why = HeroAttackRules.TextHeroOut;
        if (why != null)
        {
            MilitaryRefuse(netId, why, $"attack_hero #{hero} of team {heroTeam}");
            return 0;
        }
        LeaderFree(units); // 0.45
        RaidFree(units); // 0.53
        ClearQueues(units); // 0.49
        foreach (var u in units)
        {
            Reset(u, UnitOrder.Attack);
            NewAttackOrder(u);
            (u.GoalX, u.GoalZ) = (p.X, p.Z);
            TroopOf(u).Target = 0;
            _troopHero.Remove(u.Id);
            _heroOrders[u.Id] = hero;
        }
        FlushUnits();
        HeroAttackOrders++;
        MilitaryChanged?.Invoke($"#{netId} team {team} {units.Count} soldiers attack hero #{hero} of team {heroTeam}");
        return units.Count;
    }

    /// <summary>
    /// The soldier step of an ordered attack on a hero (UnitOrder.Attack with Target 0); false = no hero order (the unit
    /// order goes on as usual).
    /// </summary>
    bool HeroOrderStep(Unit u, UnitBrain b, TroopState s, TroopDef def, double dt)
    {
        if (!_heroOrders.TryGetValue(u.Id, out int net)) return false;
        if (u.Target != 0)
        {
            _heroOrders.Remove(u.Id); // a newer order on a unit
            return false;
        }
        if (!IsHeroTarget(u, net, out var p) || Dist(u.X, u.Z, p.X, p.Z) > MilitaryRules.OrderedChaseLimit)
        {
            _heroOrders.Remove(u.Id);
            AttackEnded(u); // the next enemy close by, else it guards here
            return true;
        }
        (u.GoalX, u.GoalZ) = (p.X, p.Z);
        s.Target = 0;
        double reach = MilitaryRules.AttackReach(def, PlayerRadius, TroopRangeFactor(u, def));
        bool blocked = def.Ranged ? !FlightRules.Flies(u) && ShotBlockedFor(u.Id, u.X, u.Z, p.X, p.Z, u.Up, p.Up) : HeightGap(u.X, u.Z, p.X, p.Z, u.Up, p.Up);
        if (Dist(u.X, u.Z, p.X, p.Z) <= reach && !blocked)
        {
            StopWalking(b);
            CombatOf(u).HasChase = false;
            if (u.Activity != UnitActivity.Work) _unitsDirty.Add(u.Id);
            u.Activity = UnitActivity.Work;
            Face(u, p.X - u.X, p.Z - u.Z);
            if (s.Cooldown <= 0)
            {
                s.Cooldown = def.AttackSeconds;
                StrikeHero(u, def, net, p);
            }
            return true;
        }
        var c = CombatOf(u);
        c.Returning = false;
        Chase(u, b, c, p.X, p.Z, reach, dt);
        if (u.Order != UnitOrder.Attack || u.Target != 0) _heroOrders.Remove(u.Id); // unreachable: the follow-up took over
        return true;
    }
}
