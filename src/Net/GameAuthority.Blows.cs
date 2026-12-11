using System;
using System.Collections.Generic;
using ModularSandbox.Game;

namespace ModularSandbox.Net;

// 0.33 combat timing for workers and soldiers (rules: src/Game/UnitStrikes.cs). An attack of an own unit on an enemy
// (WorkerAttackStep, TroopStep → Fight) starts a blow: the players near get a UnitStrikeEvent (the same event as the
// enemies' swings since 0.32; the client starts one swing that hits after the wind-up) and the damage waits in _blows
// until the wind-up is over (TickBlows, from TickCombat). It lands only if the attacker still lives, is not in the
// coarse simulation, still fights that target (worker: order Attack on it; soldier: its troop target, not walking off
// on a move order) and the target is still there and within the reach plus CombatRules.StrikeSlack; archers shoot
// their arrow at that moment.
// Not saved: a blow under way is lost with a save/load (half a second of a fight).
public sealed partial class GameAuthority
{
    sealed class PendingBlow
    {
        public long Attacker, Target;
        public double Left, Reach;
        public float Damage;
        public bool Soldier, Ranged;
        public UnitStore Store;
    }

    readonly List<PendingBlow> _blows = new();
    readonly HashSet<long> _blowing = new();

    /// <summary>0.33: blows of workers and soldiers started, and those that came down on nothing (tests, logs).</summary>
    public int BlowsStarted { get; private set; }
    public int BlowsLanded { get; private set; }
    public int BlowsMissed { get; private set; }

    /// <summary>True while the unit's blow is under way (no second one before it lands).</summary>
    bool BlowPending(long attacker) => _blowing.Contains(attacker);

    /// <summary>Starts a blow of a worker or soldier on a unit; the damage lands after <paramref name="windup"/> s.</summary>
    void StartBlow(Unit u, Unit t, float damage, double reach, float windup, bool soldier, bool ranged)
    {
        if (u == null || t == null || !_blowing.Add(u.Id)) return;
        _blows.Add(new PendingBlow { Attacker = u.Id, Target = t.Id, Left = windup, Reach = reach, Damage = damage, Soldier = soldier, Ranged = ranged, Store = Units });
        BlowsStarted++;
        if (Sink == null) return;
        var e = new UnitStrikeEvent(u.Id, windup);
        double r2 = CombatRules.HitEventRadius * CombatRules.HitEventRadius;
        foreach (var (netId, p) in _players)
        {
            double dx = p.X - u.X, dz = p.Z - u.Z;
            if (dx * dx + dz * dz <= r2) Sink.Send(netId, e);
        }
    }

    void TickBlows(double dt)
    {
        if (_blows.Count == 0) return;
        for (int i = _blows.Count - 1; i >= 0; i--)
        {
            var b = _blows[i];
            b.Left -= dt;
            if (b.Left > 0) continue;
            _blows.RemoveAt(i);
            _blowing.Remove(b.Attacker);
            ResolveBlow(b);
        }
    }

    void ResolveBlow(PendingBlow b)
    {
        var u = Units.Get(b.Attacker);
        var t = Units.Get(b.Target);
        bool still = ReferenceEquals(b.Store, Units) && u != null && t != null && t.Activity != UnitActivity.Inside
                     && !(_brains.TryGetValue(u.Id, out var brain) && brain.Coarse)
                     && (b.Soldier ? MilitaryRules.IsSoldier(u) && u.Order != UnitOrder.Move && TroopOf(u).Target == t.Id : u.Order == UnitOrder.Attack && u.Target == t.Id)
                     && Dist(u.X, u.Z, t.X, t.Z) <= b.Reach + CombatRules.StrikeSlack;
        if (!still)
        {
            BlowsMissed++;
            return;
        }
        if (b.Ranged)
        {
            // 0.36: the arrow flies to where the target will be; its damage lands when it arrives (GameAuthority.Projectiles.cs).
            if (ShotBlocked(u.X, u.Z, t.X, t.Z))
            {
                BlowsMissed++;
                CountBlocked();
                return;
            }
            BlowsLanded++;
            var (ax, az, flight) = AimAtUnit(u.X, u.Z, t);
            SendTroopArrow(u, t, ax, az);
            TroopShot?.Invoke(u, t);
            long by = u.Id;
            float dmg = b.Damage;
            double fx = u.X, fz = u.Z;
            LaunchAtUnit(t, ax, az, flight, hit =>
            {
                if (CombatRules.IsHostile(hit)) Provoke(hit, by, 0, fx, fz);
                HurtUnit(hit, dmg, by, 0);
            });
            return;
        }
        BlowsLanded++;
        if (CombatRules.IsHostile(t)) Provoke(t, u.Id, 0, u.X, u.Z);
        HurtUnit(t, b.Damage, u.Id, 0);
    }

}
