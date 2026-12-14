using System;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// Long ways of units (Game/LandRoutes.cs): whenever deep water or a cliff lies on the straight line, the way leads over
// fords, passes, ramps and piers. Walk (and CoarseWalk far from every player) asks RouteStep for the next leg and walks it
// with the usual path search. Workers, soldiers and enemies use the same routes; where the village's people do not get
// through (a wall without a gate), that place is avoided for five minutes (one after something was built or torn down), enemies stay in front of it and lay siege.
// Work per step is counted in height samples (RouteWorkPerStep); who has to wait stands still for some steps.
public sealed partial class GameAuthority
{
    /// <summary>Height samples per unit step for routes (about 1 µs each; nothing is sampled on known ground).</summary>
    public const int RouteWorkPerStep = 800;
    /// <summary>Farther than this nobody sets off straight into ground that cannot be judged.</summary>
    const double BlindWalk = 110;
    /// <summary>While the target moves less than this, the route to it is kept.</summary>
    const double RouteGoalSlack = 12;
    /// <summary>A corner of a route counts as reached from here (a crowd never gets onto the same spot).</summary>
    const double LegReach = 2.5;

    LandRoutes _routes;
    Func<double, double, float> _routesGround;
    int _routesTerrain;
    long _routesLayout;

    /// <summary>The routes of this world (tests, statistics); null without terrain.</summary>
    public LandRoutes Routes
    {
        get
        {
            if (GroundAt == null) return null;
            int terrain = Terrain?.Revision ?? 0;
            if (_routes == null || _routesGround != GroundAt)
            {
                _routesGround = GroundAt;
                _routes = new LandRoutes(GroundAt, WaterLevel, (x0, z0, x1, z1) => Terrain?.AnyIn(x0, z0, x1, z1) == true) { Work = RouteWorkPerStep };
                PiersOnRoutes();
            }
            else if (terrain != _routesTerrain) _routes.Clear();
            _routesTerrain = terrain;
            return _routes;
        }
    }

    /// <summary>The piers changed (GameAuthority.Piers.cs).</summary>
    void PiersOnRoutes() => _routes?.SetPiers(_pierDecks.Refresh(Buildings).Cells);

    /// <summary>Every unit step.</summary>
    void RefillRoutes()
    {
        if (Routes is not { } r) return;
        r.Work = RouteWorkPerStep;
        if (Buildings.LayoutVersion == _routesLayout) return;
        _routesLayout = Buildings.LayoutVersion;
        if (r.AnyClosed) r.LayoutChanged();
    }

    enum RouteState { Go, Wait, None }

    static void ForgetRoute(UnitBrain b)
    {
        b.Way = null;
        b.LegLast = true;
        b.LegKnown = false;
    }

    /// <summary>The unit's next leg (b.LegX, b.LegZ; b.LegLast = the target itself) on its way to (x, z).</summary>
    RouteState RouteStep(Unit u, UnitBrain b, double x, double z)
    {
        (b.LegX, b.LegZ, b.LegLast, b.LegKnown) = (x, z, true, true);
        if (Routes is not { } routes || u.Up || InCaveSpace(u.X, u.Z) || InCaveSpace(x, z) || UnitGoalLevel(x, z, u.Up) > 0) return RouteState.Go;
        if (b.Way == null || b.WayRevision != routes.Revision || Dist(b.WayX, b.WayZ, x, z) > RouteGoalSlack)
        {
            b.Way = null;
            b.LegKnown = false;
            double d = Dist(u.X, u.Z, x, z);
            switch (routes.Ask(u.X, u.Z, x, z, !CombatRules.IsHostile(u), JobTime, out var way))
            {
                case RouteAnswer.Pending:
                    return RouteState.Wait;
                case RouteAnswer.None:
                case RouteAnswer.Unsure when d > BlindWalk:
                    if (!CombatRules.IsHostile(u)) SetWaitReason(u, WaitReasons.NoWay);
                    return RouteState.None;
                case RouteAnswer.Route:
                    (b.Way, b.WayAt, b.WayRevision, b.WayX, b.WayZ) = (way, 0, routes.Revision, x, z);
                    (b.PathLength, b.PathStraight) = (way.LengthFrom(u.X, u.Z, x, z), d); // LongDetour
                    break;
            }
            b.LegKnown = true;
            if (b.Way == null) return RouteState.Go;
        }
        b.LegFrom = b.WayAt;
        var leg = routes.NextLeg(b.Way, ref b.WayAt, u.X, u.Z, x, z);
        (b.LegX, b.LegZ, b.LegLast, b.LegInner) = (leg.X, leg.Z, leg.Last, leg.Inner);
        return RouteState.Go;
    }

    /// <summary>The path of a leg ended: on to the next one, or around if the fine search did not get through.</summary>
    void LegEnded(Unit u, UnitBrain b)
    {
        b.Path = null;
        b.LegKnown = false;
        if (b.LegLast || b.Way == null) return;
        if (Dist(u.X, u.Z, b.LegX, b.LegZ) <= LegReach + 1.5)
        {
            if (!b.LegInner) b.WayAt++;
            b.Tries = 0;
            return;
        }
        if (CombatRules.IsHostile(u)) return; // a wall: three tries, then the siege rules decide
        _routes?.Close(b.Way, b.LegFrom, b.WayAt, u.X, u.Z, JobTime);
        b.Way = null;
        b.Tries = ++b.Detours > 8 ? 99 : 0;
    }

    /// <summary>
    /// How much longer (m) the way to (x, z) is than the straight line from (x0, z0): 0 on open ground and where it is not
    /// known yet, infinite when nobody gets there on foot.
    /// </summary>
    public double WayExtra(double x0, double z0, double x, double z)
    {
        if (_routes == null || InCaveSpace(x0, z0) || InCaveSpace(x, z)) return 0;
        return _routes.Ask(x0, z0, x, z, true, JobTime, out var way) switch
        {
            RouteAnswer.None => double.PositiveInfinity,
            RouteAnswer.Route => Math.Max(0, way.LengthFrom(x0, z0, x, z) - Dist(x0, z0, x, z)),
            _ => 0,
        };
    }

    /// <summary>The extra way of a board job: to its source (store, building), then to the building.</summary>
    double WayExtra(Unit u, OpenJob job, long source)
    {
        var first = job.Order != UnitOrder.Carry || job.Source != 0 || source < 0 ? null : source > 0 ? Buildings.Get(source) : job.StoreDrop;
        if (first == null) return WayExtra(u.X, u.Z, job.X, job.Z);
        var f = first.GetFootprint();
        return WayExtra(u.X, u.Z, f.CenterX, f.CenterZ) + WayExtra(f.CenterX, f.CenterZ, job.X, job.Z);
    }

    /// <summary>A tree or rock an automatic gatherer takes: not behind a river or cliff with a long way around (the rule of LongDetour).</summary>
    bool WayShort(Unit u, double x, double z)
    {
        double d = Dist(u.X, u.Z, x, z);
        return d + WayExtra(u.X, u.Z, x, z) <= d * PathDetourFactor + PathDetourSlack;
    }
}
