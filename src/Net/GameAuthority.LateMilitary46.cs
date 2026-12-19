using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.46 late military on the authority (rules: src/Game/LateMilitary46.cs).
// - Kanonenturm: ArrowEvent tells the players about the shot (they see a ball, BuildingViewLate46.cs), the damage lands with
//   the ball (Projectile.Land): every enemy round the spot, never own or allied units or heroes. The ball is not stopped by walls.
// - Teslaturm: the only tower without a garrison; it wants power while an enemy is near (RegisterPowerWish) and shoots only
//   with it. TeslaFlashEvent names the hit units in order; the damage is applied at once.
// - Flying units: Walk and CoarseWalk go straight (FlyWalk), raiders ignore walls.
public sealed partial class GameAuthority
{
    /// <summary>A Teslaturm wants power while an enemy is this much farther away than its range (m), and for some seconds after the last one left.</summary>
    const double TeslaWakeMargin = 25, TeslaStaysAwake = 10;

    /// <summary>Damage of balls and flashes ignores this much armour (all there is).</summary>
    const float HeavyPierce = 1000f;

    readonly Dictionary<long, double> _teslaAwake = new();

    /// <summary>Balls landed, enemies hurt by them, flashes and enemies hit by them (tests, logs).</summary>
    public int BallsLanded { get; private set; }
    public int BallHits { get; private set; }
    public int TeslaFlashes { get; private set; }
    public int TeslaHits { get; private set; }

    void RegisterLateMilitary()
    {
        RegisterWorkplace(LateTowerRules.CannonTower, (a, u, b, dt) => a.TowerWork(u, b, dt));
        RegisterPowerWish(LateTowerRules.TeslaTower, (a, b) => a.TeslaWants(b));
    }

    /// <summary>The hostile units and troops at war, listed once per tower step (TickDefense).</summary>
    void ListTowerFoes()
    {
        _hostileScratch.Clear();
        foreach (var u in Units.All)
            if (CombatRules.IsHostile(u)) _hostileScratch.Add(u);
        ListWarTroops(); // 0.43: troops of clans at war (GameAuthority.Combat43.cs)
    }

    /// <summary>
    /// An enemy is near the tower (or was some seconds ago): it charges its coils. A tower that could not get its power wants
    /// it all the time, so that the sign and the warning show before the next raid.
    /// </summary>
    bool TeslaWants(Building b) => _teslaAwake.TryGetValue(b.Id, out double until) && _defenseClock < until || !HasRequiredPower(b);

    /// <summary>A hero's blade does not reach a flying enemy (a notice now and then).</summary>
    bool TooHigh(int netId, Unit u)
    {
        if (!FlightRules.Flies(u)) return false;
        double now = Changes.Now;
        if (now - _tooHighNotice > 4 || now < _tooHighNotice)
        {
            _tooHighNotice = now;
            Sink?.Send(netId, new NoticeEvent(FlightRules.TextOutOfReach, true));
        }
        return true;
    }

    double _tooHighNotice = double.NegativeInfinity;

    /// <summary>From TickDefense, also without power: keeps the tower awake while an enemy is near.</summary>
    void TeslaWatch(Building t, BuildingDef def, List<Unit> foes)
    {
        var f = t.GetFootprint(def);
        double far = TowerRange(t, TowerRules.Range(t, def.Defense)) + TeslaWakeMargin, far2 = far * far;
        foreach (var u in foes)
            if ((u.X - f.CenterX) * (u.X - f.CenterX) + (u.Z - f.CenterZ) * (u.Z - f.CenterZ) <= far2)
            {
                _teslaAwake[t.Id] = _defenseClock + TeslaStaysAwake;
                return;
            }
        if (_teslaAwake.TryGetValue(t.Id, out double until) && _defenseClock >= until) _teslaAwake.Remove(t.Id);
    }

    /// <summary>One shot of a Kanonenturm or Teslaturm whose cooldown is over. False = nobody to shoot at.</summary>
    bool LateTowerShot(Building t, BuildingDef def, TowerState st, List<Unit> foes, int garrison, long guard)
    {
        var d = def.Defense;
        var f = t.GetFootprint(def);
        double range = TowerRange(t, TowerRules.Range(t, d)) * SightFactor(t.X, t.Z);
        float damage = TowerDamage(t, TowerRules.Damage(t, d));
        double interval = DefenseRules.ShotSeconds(d, garrison);
        bool seen = NearAnyPlayer(f.CenterX, f.CenterZ, UnitLod.ActiveRadius);
        // Far from every player: the damage of a second at once, as the other towers do (coarse simulation).
        float share = seen ? 1f : (float)(FarTowerStep / interval);
        if (LateTowerRules.IsTesla(def))
        {
            var chain = LateTowerRules.Chain(d, f.CenterX, f.CenterZ, range, foes);
            if (chain.Count == 0) return false;
            st.Cooldown = seen ? interval : FarTowerStep;
            TeslaFlashes++;
            ArrowShot?.Invoke(t, chain[0]);
            if (seen) SendNear(new TeslaFlashEvent(t.Id, chain.Select(u => u.Id).ToList()), f.CenterX, f.CenterZ);
            for (int n = 0; n < chain.Count; n++)
            {
                TeslaHits++;
                if (HurtUnit(chain[n], LateTowerRules.FlashDamage(d, damage, n) * share, 0, 0, HeavyPierce)) TowerFoeGone(chain[n]);
            }
            return true;
        }
        var target = LateTowerRules.CannonTarget(d, f.CenterX, f.CenterZ, range, foes);
        if (target == null) return false;
        st.Cooldown = seen ? interval : FarTowerStep;
        ArrowShot?.Invoke(t, target);
        if (!seen)
        {
            if (HurtUnit(target, damage * share, guard, 0, HeavyPierce)) TowerFoeGone(target);
            return true;
        }
        // Led by the target's speed over the flight, like an arrow (two rounds are enough).
        double ax = target.X, az = target.Z, flight = 0;
        for (int i = 0; i < 2; i++)
        {
            flight = LateTowerRules.FlightSeconds(Dist(f.CenterX, f.CenterZ, ax, az));
            (ax, az) = (target.X + target.VX * flight, target.Z + target.VZ * flight);
        }
        SendNear(new ArrowEvent(t.Id, target.Id, Math.Round(ax, 2), Math.Round(az, 2)), f.CenterX, f.CenterZ);
        ProjectilesLaunched++;
        int team = VillageRules.TeamOf(t);
        _projectiles.Add(new Projectile { AimX = ax, AimZ = az, Left = flight, Store = Units, Land = () => BallLands(team, d, damage, guard, ax, az) });
        return true;
    }

    void BallLands(int team, DefenseDef d, float damage, long guard, double x, double z)
    {
        BallsLanded++;
        ListTowerFoes(); // war and peace as they are now
        foreach (var u in TowerFoes(team).ToList())
        {
            float blow = LateTowerRules.BallDamage(d, damage, Dist(u.X, u.Z, x, z), CombatRules.RadiusOf(u));
            if (blow <= 0 || u.Activity == UnitActivity.Inside) continue;
            BallHits++;
            HurtUnit(u, blow, guard, 0, HeavyPierce);
        }
    }

    // ---------------------------------------------------------------- flying

    /// <summary>One step of a flying unit: straight to (x, z) over whatever is below.</summary>
    WalkResult FlyWalk(Unit u, UnitBrain b, double x, double z, double reach, double dt)
    {
        b.Path = null;
        b.Search = null;
        (b.HasGoal, b.GoalX, b.GoalZ) = (true, x, z);
        double dx = x - u.X, dz = z - u.Z, d = Math.Sqrt(dx * dx + dz * dz);
        double move = Math.Min(d, UnitRules.Speed * (_unitCoarseMode ? UnitLod.CoarseSpeedFactor : 1) * SpeedOf(u) * dt);
        if (d > 1e-9)
        {
            u.X += dx / d * move;
            u.Z += dz / d * move;
            Face(u, dx, dz);
        }
        u.Activity = UnitActivity.Walk;
        if (d - move > reach) return WalkResult.Walking;
        StopWalking(b);
        return WalkResult.Arrived;
    }

    /// <summary>ShotBlocked between two units; nothing stops a shot from or at a flying one.</summary>
    bool ShotBlocked(Unit a, Unit t) => !FlightRules.Over(a, t) && ShotBlocked(a.X, a.Z, t.X, t.Z, a.Up, t.Up);
    bool ShotBlockedFor(Unit a, Unit t) => !FlightRules.Over(a, t) && ShotBlockedFor(a.Id, a.X, a.Z, t.X, t.Z, a.Up, t.Up);
}
