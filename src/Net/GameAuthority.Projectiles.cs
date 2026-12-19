using System;
using System.Collections.Generic;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.36 projectiles and line of sight (rules: src/Game/Combat36.cs).
// Every arrow (the hero's bow, Bogenschützen, bandit archers, watchtowers) is aimed where its target will be when it
// arrives (ProjectileRules.Lead: units by their velocity, heroes by their measured walk) and its damage waits in
// _projectiles until the flight is over (TickProjectiles, from TickCombat). At arrival the arrow hits only if the target
// still exists and stands within ProjectileRules.HitRadius (+ its body) of the aim point; a hero who turned away dodges.
// The arrow events (ArrowEvent, TroopArrowEvent) carry the aim point; the clients fly the arrow there in the same time.
// Far from every player (coarse simulation) towers still hurt at once, as before. Not saved (under a second of flight).
//
// Line of sight: ground shooters (hero bow, archers, bandit archers) cannot shoot through a finished wall or gate of
// level 0 (ShotBlocked; wall footprints cached, refreshed when the buildings change or every 2 s). Towers shoot over walls.
public sealed partial class GameAuthority
{
    sealed class Projectile
    {
        public long Unit, Building;
        public int Net;
        public double AimX, AimZ, Left;
        public UnitStore Store;
        public Action<Unit> HitUnit;
        public Action<Player> HitHero;
        public Action<Building> HitBuilding;
        /// <summary>0.45: a stone: it lands at its aim point whatever is there (GameAuthority.Siege45.cs).</summary>
        public Action Land;
    }

    readonly List<Projectile> _projectiles = new();
    readonly Dictionary<int, (double X, double Z, double T, double VX, double VZ)> _heroMotion = new();
    readonly List<Footprint> _losWalls = new();
    readonly Dictionary<long, (double T, bool Blocked)> _losCache = new();
    int _losCount = -1;
    double _losTime = double.NegativeInfinity, _projClock, _losNotice;

    /// <summary>0.36: arrows launched, arrived on their target and missed (the target was gone or out of the aim point) (tests, logs).</summary>
    public int ProjectilesLaunched { get; private set; }
    public int ProjectilesHit { get; private set; }
    public int ProjectilesMissed { get; private set; }
    /// <summary>0.36: shots not taken because a wall or gate was in the way (tests, logs).</summary>
    public int ShotsBlocked { get; private set; }
    /// <summary>0.36: an arrow arrived: target unit (0 = hero or building), target hero, hit (tests, logs).</summary>
    public event Action<long, int, bool> ProjectileLanded;
    /// <summary>0.36: arrows still in the air (tests).</summary>
    public int ProjectilesInFlight => _projectiles.Count;

    /// <summary>Velocity of a hero (m/s) measured over the last quarter second (for leading shots at him).</summary>
    (double VX, double VZ) HeroVelocity(int netId) => _heroMotion.TryGetValue(netId, out var m) ? (m.VX, m.VZ) : (0, 0);

    /// <summary>Aim point and flight of a shot from (fx, fz) at a unit (led by its velocity).</summary>
    static (double X, double Z, double Flight) AimAtUnit(double fx, double fz, Unit t, double drop = 0) =>
        ProjectileRules.Lead(fx, fz, t.X, t.Z, t.VX, t.VZ, drop);

    (double X, double Z, double Flight) AimAtHero(double fx, double fz, int netId, Player p)
    {
        var (vx, vz) = HeroVelocity(netId);
        return ProjectileRules.Lead(fx, fz, p.X, p.Z, vx, vz);
    }

    void LaunchAtUnit(Unit t, double aimX, double aimZ, double flight, Action<Unit> hit)
    {
        ProjectilesLaunched++;
        _projectiles.Add(new Projectile { Unit = t.Id, AimX = aimX, AimZ = aimZ, Left = flight, Store = Units, HitUnit = hit });
    }

    void LaunchAtHero(int netId, double aimX, double aimZ, double flight, Action<Player> hit)
    {
        ProjectilesLaunched++;
        _projectiles.Add(new Projectile { Net = netId, AimX = aimX, AimZ = aimZ, Left = flight, Store = Units, HitHero = hit });
    }

    void LaunchAtBuilding(Building b, double flight, Action<Building> hit)
    {
        ProjectilesLaunched++;
        var f = b.GetFootprint();
        _projectiles.Add(new Projectile { Building = b.Id, AimX = f.CenterX, AimZ = f.CenterZ, Left = flight, Store = Units, HitBuilding = hit });
    }

    void TickProjectiles(double dt)
    {
        _projClock += dt;
        TrackHeroMotion();
        if (_projectiles.Count == 0) return;
        for (int i = _projectiles.Count - 1; i >= 0; i--)
        {
            var p = _projectiles[i];
            p.Left -= dt;
            if (p.Left > 0) continue;
            _projectiles.RemoveAt(i);
            Arrive(p);
        }
    }

    void Arrive(Projectile a)
    {
        bool hit = false;
        if (!ReferenceEquals(a.Store, Units)) { } // the world was loaded again: lost
        else if (a.Unit != 0)
        {
            var t = Units.Get(a.Unit);
            if (t != null && t.Activity != UnitActivity.Inside && ProjectileRules.Hits(a.AimX, a.AimZ, t.X, t.Z, CombatRules.RadiusOf(t)))
            {
                hit = true;
                a.HitUnit?.Invoke(t);
            }
        }
        else if (a.Net != 0)
        {
            if (_players.TryGetValue(a.Net, out var p) && p.Vitals != null && p.Vitals.Health > 0 && !HeroIsDown(a.Net)
                && ProjectileRules.Hits(a.AimX, a.AimZ, p.X, p.Z, PlayerRadius))
            {
                hit = true;
                a.HitHero?.Invoke(p);
            }
        }
        else if (a.Land != null)
        {
            hit = true;
            a.Land();
        }
        else if (a.Building != 0 && Buildings?.Get(a.Building) is { } b)
        {
            hit = true;
            a.HitBuilding?.Invoke(b);
        }
        if (hit) ProjectilesHit++;
        else ProjectilesMissed++;
        ProjectileLanded?.Invoke(a.Unit, a.Net, hit);
    }

    void TrackHeroMotion()
    {
        foreach (var (netId, p) in _players)
        {
            if (!_heroMotion.TryGetValue(netId, out var m))
            {
                _heroMotion[netId] = (p.X, p.Z, _projClock, 0, 0);
                continue;
            }
            double el = _projClock - m.T;
            if (el < 0.25) continue;
            double vx = (p.X - m.X) / el, vz = (p.Z - m.Z) / el;
            if (vx * vx + vz * vz > 15 * 15) vx = vz = 0; // a teleport or respawn
            _heroMotion[netId] = (p.X, p.Z, _projClock, vx, vz);
        }
        if (_heroMotion.Count > _players.Count + 8) _heroMotion.Clear();
    }

    // ---------------------------------------------------------------- line of sight

    void RefreshLosWalls()
    {
        double now = Changes.Now;
        if (Buildings == null) return;
        if (Buildings.All.Count == _losCount && now - _losTime < 2 && now >= _losTime) return;
        _losCount = Buildings.All.Count;
        _losTime = now;
        _losWalls.Clear();
        _losCache.Clear();
        foreach (var b in Buildings.All)
        {
            if (b.Level != 0 || b.Construction != null) continue;
            var def = BuildingDatabase.Get(b.Def);
            if (LineOfSight.Blocks(def)) _losWalls.Add(b.GetFootprint(def));
        }
    }

    /// <summary>0.36: true if a wall or gate stands between a ground shooter at (ax, az) and its target at (bx, bz).</summary>
    public bool ShotBlocked(double ax, double az, double bx, double bz, bool aUp = false, bool bUp = false)
    {
        RefreshLosWalls();
        if (_losWalls.Count == 0) return false;
        if (OverWalls(ax, az, bx, bz, aUp, bUp)) return false; // 0.37: from (or at) a wall walk the arrow flies over walls (GameAuthority.Ways.cs)
        double minX = Math.Min(ax, bx) - 1, maxX = Math.Max(ax, bx) + 1, minZ = Math.Min(az, bz) - 1, maxZ = Math.Max(az, bz) + 1;
        foreach (var f in _losWalls)
        {
            if (f.X1 < minX || f.X0 > maxX || f.Z1 < minZ || f.Z0 > maxZ) continue;
            if (LineOfSight.Crosses(f, ax, az, bx, bz)) return true;
        }
        return false;
    }

    /// <summary>ShotBlocked for a shooter, remembered for 0.3 s (shooters ask every step while in range).</summary>
    bool ShotBlockedFor(long shooter, double ax, double az, double bx, double bz, bool aUp = false, bool bUp = false)
    {
        double now = Changes.Now;
        RefreshLosWalls();
        if (_losWalls.Count == 0) return false;
        if (_losCache.TryGetValue(shooter, out var c) && now - c.T < 0.3 && now >= c.T) return c.Blocked;
        if (_losCache.Count > 4096) _losCache.Clear();
        bool blocked = ShotBlocked(ax, az, bx, bz, aUp, bUp);
        _losCache[shooter] = (now, blocked);
        return blocked;
    }

    /// <summary>A shot not taken (wall in the way); the hero is told (at most every 2 s).</summary>
    void CountBlocked(int heroNet = 0)
    {
        ShotsBlocked++;
        if (heroNet == 0 || _projClock - _losNotice < 2 && _projClock >= _losNotice) return;
        _losNotice = _projClock;
        Sink?.Send(heroNet, new NoticeEvent(LineOfSight.TextBlocked, true));
    }
}
