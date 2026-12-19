using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.45 the hero as leader (rules and data: src/Game/HeroLeader45.cs, data/skills.json "leader").
//
// Aura: soldiers of the hero's own clan within LeaderData.Radius deal TroopDamage % more and have TroopArmour more armour.
// It is yes or no per soldier, so several heroes never add up. A hero who lies down, or is in a cave, has no aura (the work
// aura of GameAuthority.HeroSkills.cs follows the same rule). The places are taken twice a second.
//
// Orders (HeroOrderCommand): the soldiers of the clan within the order's radius get a LeaderEffect until it runs out; a newer
// order replaces it (also another hero's: nothing adds up). Soldiers in a tower, on patrol, fleeing, on a trip or told by
// the player to hold (G) keep doing that and only get the bonus. The others obey: Sammeln = they follow the hero, Angriff! =
// they attack the nearest enemy, Halten = they stop and hold their spot without Unit.Holding (nothing to undo or save).
// A later command of a player frees the soldier (LeaderFree). Cooldowns lie in _abilityReady under LeaderRules.ProgressKey.
public sealed partial class GameAuthority
{
    sealed class LeaderEffect
    {
        public LeaderOrder Order;
        public int Hero;
        public double Until;
        /// <summary>The soldier does what the order says (false: it only has the bonus).</summary>
        public bool Obeys;
        public int Slot, Count;
        public double HeroX, HeroZ, Again;
    }

    readonly Dictionary<long, LeaderEffect> _leaderEffects = new();
    readonly Dictionary<(int NetId, string Order), double> _leaderUntil = new();
    readonly List<(int Team, double X, double Z)> _leaderAuras = new();

    /// <summary>A hero gave an order (net id, order, soldiers that heard it).</summary>
    public event Action<int, string, int> HeroOrderGiven;

    /// <summary>The order a soldier is under now, or null (tests).</summary>
    public string LeaderOrderOf(Unit u) => EffectOf(u)?.Order.Id;

    /// <summary>True while a hero of the soldier's clan is near.</summary>
    public bool InLeaderAura(Unit u)
    {
        if (u == null || _leaderAuras.Count == 0) return false;
        double r = LeaderRules.Data.Radius;
        foreach (var a in _leaderAuras)
            if (a.Team == u.Team && (u.X - a.X) * (u.X - a.X) + (u.Z - a.Z) * (u.Z - a.Z) <= r * r) return true;
        return false;
    }

    LeaderEffect EffectOf(Unit u) =>
        _leaderEffects.Count > 0 && u != null && _leaderEffects.TryGetValue(u.Id, out var e) && e.Until > Changes.Now ? e : null;

    /// <summary>Damage factor of a soldier: aura plus Angriff!.</summary>
    public double LeaderDamage(Unit u) => 1 + ((InLeaderAura(u) ? LeaderRules.Data.TroopDamage : 0) + (EffectOf(u)?.Order.Damage ?? 0)) / 100;

    /// <summary>Walking speed factor of a soldier (Angriff!).</summary>
    public double LeaderSpeed(Unit u) => 1 + (EffectOf(u)?.Order.Speed ?? 0) / 100;

    double LeaderArmour(Unit u) => InLeaderAura(u) ? LeaderRules.Data.TroopArmour : 0;

    /// <summary>Share of a hit a soldier still takes (Halten).</summary>
    public double LeaderTaken(Unit u) => 1 - (EffectOf(u)?.Order.Defence ?? 0) / 100;

    /// <summary>Damage factor of a soldier: research times the leader.</summary>
    double TroopDamageFactor(Unit u) => ModifierFactor(u.Team, MilitaryRules.KeyDamage) * LeaderDamage(u);

    /// <summary>The soldier stands under Halten.</summary>
    bool LeaderHolds(Unit u) => EffectOf(u) is { Obeys: true, Order.Id: LeaderOrder.Hold };

    /// <summary>The hero can lead: on his feet, on the surface.</summary>
    bool HeroLeads(int netId, Player p) => p.Vitals.Health > 0 && !HeroIsDown(netId) && !InCaveSpace(p.X, p.Z);

    void HeroOrder(int netId, Player p, string id)
    {
        var o = LeaderRules.Order(id);
        if (o == null) return;
        string key = LeaderRules.ProgressKey(o.Id);
        double now = Changes.Now, left = AbilityCooldown(netId, key);
        string why = p.Vitals.Health <= 0 || HeroIsDown(netId) ? SkillRules.TextAbilityDown
            : p.Swimming ? SkillRules.TextAbilitySwimming
            : InCaveSpace(p.X, p.Z) ? LeaderRules.TextCave
            : left > 1e-6 ? $"{SkillRules.TextAbilityCooldown} ({Math.Ceiling(left):0} s)" : null;
        int team = TeamOf(netId);
        RefreshSoldiers();
        var troops = why != null ? new List<Unit>()
            : _soldiers.Where(u => u.Team == team && Dist(u.X, u.Z, p.X, p.Z) <= o.Radius).OrderBy(u => Dist(u.X, u.Z, p.X, p.Z)).ToList();
        if (why == null && troops.Count == 0) why = LeaderRules.TextNoSoldiers;
        if (why != null)
        {
            Sink?.Send(netId, new NoticeEvent($"{o.Name}: {why}", true));
            SendProgress(netId);
            return;
        }
        int obeying = troops.Count(LeaderMayMove), slot = 0;
        foreach (var u in troops)
        {
            bool obeys = LeaderMayMove(u);
            var e = new LeaderEffect { Order = o, Hero = netId, Until = now + o.Duration, Obeys = obeys, Slot = obeys ? slot++ : 0, Count = obeying };
            _leaderEffects[u.Id] = e;
            if (!obeys) continue;
            if (o.Id == LeaderOrder.Rally) FollowHero(u, e, p, force: true);
            else if (o.Id == LeaderOrder.Hold) TroopIdle(u);
            else ChargeNearest(u, o);
        }
        FlushUnits();
        foreach (var k in _leaderUntil.Keys.Where(k => k.NetId == netId).ToList()) _leaderUntil.Remove(k);
        _leaderUntil[(netId, o.Id)] = now + o.Duration;
        _abilityReady[(netId, key)] = now + o.Cooldown;
        var said = new HeroOrderEvent(netId, o.Id, p.X, p.Z, troops.Count, o.Duration);
        foreach (int other in _players.Keys)
            if (TeamOf(other) == team) Sink?.Send(other, said); // only the own clan hears it
        Sink?.Send(netId, new NoticeEvent($"{o.Name} {troops.Count} {(troops.Count == 1 ? "Soldat" : "Soldaten")}", false));
        SendProgress(netId);
        HeroOrderGiven?.Invoke(netId, o.Id, troops.Count);
        MilitaryChanged?.Invoke($"#{netId} team {team} hero order {o.Id}: {troops.Count} soldiers, {obeying} obey");
    }

    /// <summary>A soldier free to obey: not in a tower, on patrol, fleeing, on a trip or told to hold.</summary>
    static bool LeaderMayMove(Unit u) =>
        u.Order is not (UnitOrder.Work or UnitOrder.Patrol or UnitOrder.Flee) && u.Activity != UnitActivity.Inside && !MilitaryRules.Holds(u) && u.PortalTrip == 0 && u.BoatTrip <= 0;

    void ChargeNearest(Unit u, LeaderOrder o)
    {
        var def = MilitaryRules.Get(u.Kind);
        if (def == null || def.Siege || u.Order is UnitOrder.Attack or UnitOrder.Build || MilitaryRules.StanceOf(u) is TroopStance.Flee or TroopStance.StandFast) return;
        if (FindTroopTarget(u, def, o.Seek, u.X, u.Z, o.Seek) is not { } t) return;
        Reset(u, UnitOrder.Attack);
        NewAttackOrder(u);
        u.Target = t.Id;
        (u.GoalX, u.GoalZ) = (t.X, t.Z);
        TroopOf(u).Target = t.Id;
    }

    /// <summary>Sammeln: a soldier too far from the hero runs to its place beside him (a new way only when he moved on, or after 3 s).</summary>
    void FollowHero(Unit u, LeaderEffect e, Player p, bool force)
    {
        double now = Changes.Now;
        if (!force && Dist(u.X, u.Z, p.X, p.Z) <= LeaderRules.RallyNear(e.Count)) return;
        if (!force && Dist(p.X, p.Z, e.HeroX, e.HeroZ) < 2 && now < e.Again) return;
        var (ox, oz) = LeaderRules.RallyOffset(e.Slot, e.Count);
        (e.HeroX, e.HeroZ, e.Again) = (p.X, p.Z, now + 3);
        Reset(u, UnitOrder.Move);
        (u.GoalX, u.GoalZ) = (p.X + ox, p.Z + oz);
        TroopOf(u).Target = 0;
    }

    /// <summary>A player's command to soldiers ends what Sammeln and Halten make them do (Angriff! keeps its bonus).</summary>
    void LeaderFree(IEnumerable<Unit> units)
    {
        if (_leaderEffects.Count == 0) return;
        foreach (var u in units)
            if (_leaderEffects.TryGetValue(u.Id, out var e) && e.Obeys)
            {
                if (e.Order.Id == LeaderOrder.Charge) e.Obeys = false;
                else _leaderEffects.Remove(u.Id);
            }
    }

    /// <summary>Twice a second: where the leading heroes are, orders that ran out, followers.</summary>
    void TickLeaders()
    {
        _leaderAuras.Clear();
        foreach (var (netId, p) in _players)
            if (HeroLeads(netId, p)) _leaderAuras.Add((TeamOf(netId), p.X, p.Z));
        double now = Changes.Now;
        if (_leaderUntil.Count > 0)
            foreach (var k in _leaderUntil.Where(kv => kv.Value <= now).Select(kv => kv.Key).ToList())
            {
                _leaderUntil.Remove(k);
                _progressDirty.Add(k.NetId);
            }
        if (_leaderEffects.Count == 0) return;
        bool moved = false;
        foreach (var (id, e) in _leaderEffects.ToList())
        {
            var u = Units.Get(id);
            if (u == null || e.Until <= now)
            {
                _leaderEffects.Remove(id);
                continue;
            }
            if (!e.Obeys || e.Order.Id != LeaderOrder.Rally) continue;
            if (u.Order is not (UnitOrder.Idle or UnitOrder.Move) || !_players.TryGetValue(e.Hero, out var p) || !HeroLeads(e.Hero, p) || TeamOf(e.Hero) != u.Team)
            {
                _leaderEffects.Remove(id); // he is down, gone, underground or left the clan
                continue;
            }
            FollowHero(u, e, p, force: false);
            moved = true;
        }
        if (moved) FlushUnits();
    }

    /// <summary>Cooldowns and running orders of a hero for his display (HeroProgressData).</summary>
    void AddLeaderProgress(int netId, Dictionary<string, double> cooldowns, Dictionary<string, double> active)
    {
        foreach (var o in LeaderRules.Data.Orders)
        {
            string key = LeaderRules.ProgressKey(o.Id);
            double left = AbilityCooldown(netId, key);
            if (left > 1e-6) cooldowns[key] = Math.Round(left, 2);
            if (_leaderUntil.TryGetValue((netId, o.Id), out double until) && until > Changes.Now) active[key] = Math.Round(until - Changes.Now, 2);
        }
    }
}
