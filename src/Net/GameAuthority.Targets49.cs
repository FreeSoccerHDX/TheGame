using System;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.49 sensible targets of enemies (TargetRules49): whoever hits an enemy gets its attention at once (0.52.1),
// unless it is fighting somebody who hits it too: then only from close by and when it has not reached him for a moment; a raider that runs after somebody it cannot catch gives up, leaves him alone for
// a while and goes on with the raid, so one hero can no longer lead a whole raid around the village.
public sealed partial class GameAuthority
{
    /// <summary>Enemies that turned on a closer attacker, and raiders that gave up on somebody they did not catch (tests, logs).</summary>
    public int TargetsSwitched { get; private set; }
    public int ChasesGivenUp { get; private set; }

    /// <summary>What an enemy fights now (unit id, hero net id; 0 = nothing) (tests).</summary>
    public (long Unit, int Net) EnemyTargetOf(long id) => _combat.TryGetValue(id, out var c) ? (c.TargetUnit, c.TargetNet) : (0, 0);

    void SetTarget49(CombatState c, long unit, int net)
    {
        c.TargetUnit = unit;
        c.TargetNet = net;
        c.LastReach = _combatClock;
        c.TargetHitAt = double.NegativeInfinity;
    }

    /// <summary>Provoke: does the enemy with a target turn on the attacker?</summary>
    bool SwitchesTo49(Unit enemy, CombatState c, long byUnit, int byNet, double fromX, double fromZ)
    {
        if (c.TargetUnit == byUnit && c.TargetNet == byNet) return false;
        var kind = EnemyDatabase.Get(enemy.Kind);
        if (kind == null || kind.Siege) return false;
        if (_combatClock - c.TargetHitAt >= TargetRules49.FightsBackSeconds) return true; // 0.52.1: its target does not fight, this one does
        if (_combatClock - c.LastReach < TargetRules49.SwitchSeconds) return false;
        double close = kind.Reach + kind.Radius + PlayerRadius + TargetRules49.CloseSlack;
        return Dist(enemy.X, enemy.Z, fromX, fromZ) <= Math.Max(close, kind.Range);
    }

    bool Ignored49(CombatState c, long unit, int net) =>
        _combatClock < c.IgnoreUntil && (unit != 0 ? c.IgnoreUnit == unit : c.IgnoreNet == net);

    /// <summary>A raider that has not reached its target for ChaseSeconds lets go of it. True = it did.</summary>
    bool GivesUpChase49(CombatState c, bool raiding)
    {
        if (!raiding || _combatClock - c.LastReach < TargetRules49.ChaseSeconds) return false;
        (c.IgnoreUnit, c.IgnoreNet, c.IgnoreUntil) = (c.TargetUnit, c.TargetUnit != 0 ? 0 : c.TargetNet, _combatClock + TargetRules49.IgnoreSeconds);
        c.TargetUnit = 0;
        c.TargetNet = 0;
        c.HasChase = false;
        ChasesGivenUp++;
        return true;
    }

    /// <summary>A blow of the hero pushes a light enemy back a little, never into something and never off a wall.</summary>
    void PushBack49(Unit u, double fromX, double fromZ)
    {
        if (Units.Get(u.Id) != u || u.Up || FlightRules.Flies(u) || EnemyDatabase.Get(u.Kind) is not { } kind || !TargetRules49.Light(kind)) return;
        double dx = u.X - fromX, dz = u.Z - fromZ, d = Math.Sqrt(dx * dx + dz * dz);
        if (d < 1e-3) return;
        double x = u.X + dx / d * TargetRules49.PushBack, z = u.Z + dz / d * TargetRules49.PushBack;
        if (ObstacleAt(x, z, UnitRules.Radius) || !ClearLine(u.X, u.Z, 2 * x - u.X, 2 * z - u.Z)) return; // twice as far: the way is checked up to its middle
        (u.X, u.Z) = (x, z);
        Mark(u);
    }

    /// <summary>Enemies of this kind near an attacker: how many the warning speaks of.</summary>
    int PackAround49(Unit u)
    {
        int n = 0;
        foreach (var o in Units.All)
            if (o.Kind == u.Kind && CombatRules.IsHostile(o) && Dist(o.X, o.Z, u.X, u.Z) <= TargetRules49.PackRadius) n++;
        return n;
    }

    /// <summary>Wolves of an event for this colony; <paramref name="share"/> 1 = the whole pack (ThreatRules.Pack).</summary>
    int EventPack49(int team, double share)
    {
        int armed = 0;
        foreach (var (id, p) in _players)
            if (TeamOf(id) == team && CombatRules.HeroWeapon(p.Inventory).Slot == GearRules.Weapon) armed++;
        return ThreatRules.Pack(FactsOf(team, fresh: true), armed, share);
    }

    /// <summary>The whole pack in the event data (events.json "count"); a smaller number is its share.</summary>
    const double EventPackFull = 4;
}
