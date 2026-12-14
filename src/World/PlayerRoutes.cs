using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

// The hero's long ways (Game/LandRoutes.cs): a click across a river or behind a cliff leads over the ford, pass, ramp or
// pier. The route is searched first (in slices over a few frames), then every leg gets the usual path search; he sets off
// as soon as the first one is found, the others are added while he walks.
public partial class PlayerCharacter
{
    /// <summary>Height samples per frame for a route (about 2 ms).</summary>
    const int RouteWorkPerFrame = 2000;
    /// <summary>States of the path search towards a place nobody gets to on foot: only to come as close as possible.</summary>
    const int NoWayBudget = 30000;

    LandRoutes _routes;
    int _routesPiers = -1, _routesTerrain = -1;
    LandRoute _way;
    int _wayAt, _legFrom, _detours;
    LandRoutes.Leg _leg;
    /// <summary>The route is still searched.</summary>
    bool _asking;
    /// <summary>The running search adds a leg to the path.</summary>
    bool _append;

    /// <summary>A route around water or cliffs leads the current walk (tests).</summary>
    public bool OnRoute => _way != null;
    /// <summary>Length (m) of that route (tests).</summary>
    public double RouteLength { get; private set; }

    void InitRoutes()
    {
        _routes = new LandRoutes(WalkHeight, WaterLevel, (x0, z0, x1, z1) => _gen.Edits?.AnyIn(x0, z0, x1, z1) == true);
        _routesPiers = _routesTerrain = -1;
    }

    /// <summary>Terrain with the decks of finished piers.</summary>
    float WalkHeight(double x, double z)
    {
        float h = _gen.Height(x, z);
        return PierDecks.Shown?.Raise(x, z, h) ?? h;
    }

    /// <summary>The route to the target, then the first leg's search; while it is searched <see cref="_asking"/> stays on.</summary>
    void AskRoute()
    {
        _asking = false;
        _way = null;
        bool water = Swimming || WalkHeight(TargetX, TargetZ) < WaterLevel - SwimEnterDepth; // he swims there
        if (!OnStructure && Level == 0 && _goalLevel <= 0 && !water)
        {
            if (PierDecks.Shown is { } piers && piers.Revision != _routesPiers)
            {
                _routes.SetPiers(piers.Cells);
                _routesPiers = piers.Revision;
            }
            int terrain = _gen.Edits?.Revision ?? 0;
            if (terrain != _routesTerrain) _routes.Clear();
            _routesTerrain = terrain;
            _routes.Work = RouteWorkPerFrame;
            switch (_routes.Ask(WorldX, WorldZ, TargetX, TargetZ, true, Time.GetTicksMsec() / 1000.0, out var way))
            {
                case RouteAnswer.Pending:
                    _asking = true;
                    return;
                case RouteAnswer.None:
                    BeginSearch(NoWayBudget);
                    return;
                case RouteAnswer.Route:
                    _way = way;
                    _wayAt = 0;
                    RouteLength = way.LengthFrom(WorldX, WorldZ, TargetX, TargetZ);
                    break;
            }
        }
        BeginSearch(NavLimits.Hero.Budget);
    }

    NavSearch SearchLeg(double x, double z, float height, int level, bool on)
    {
        _routes.Work = RouteWorkPerFrame;
        _legFrom = _wayAt;
        _leg = _routes.NextLeg(_way, ref _wayAt, x, z, TargetX, TargetZ);
        return NavSearch.ForHero(_nav, x, z, height, level, on, _leg.X, _leg.Z, _leg.Last ? _goalLevel : -1);
    }

    /// <summary>A search of a route's leg ended: adds its path and begins the next one; false = this was no leg (or the last one's path is the whole rest).</summary>
    bool LegFound(NavSearch s)
    {
        if (_way == null) return false;
        bool there = _leg.Last || s.Path.Count > 0 && (s.Path[^1].X - _leg.X) * (s.Path[^1].X - _leg.X) + (s.Path[^1].Z - _leg.Z) * (s.Path[^1].Z - _leg.Z) < 16;
        if (!there)
        {
            // A wall or a building fills the ford or pass: another way around.
            _routes.Close(_way, _legFrom, _wayAt, s.Path.Count > 0 ? s.Path[^1].X : WorldX, s.Path.Count > 0 ? s.Path[^1].Z : WorldZ, Time.GetTicksMsec() / 1000.0);
            _way = null;
            _append = false;
            if (++_detours > 6) return false;
            AskRoute();
            return true;
        }
        if (_append && _path != null) _path.AddRange(s.Path);
        bool added = _append;
        _append = false;
        if (_leg.Last) return added;
        if (!_leg.Inner) _wayAt++;
        var p = s.Path.Count > 0 ? s.Path[^1] : new NavPoint(WorldX, WorldZ, Level, OnStructure ? _surface : GroundAt(WorldX, WorldZ), OnStructure);
        _search = SearchLeg(p.X, p.Z, p.Height, p.Level, p.OnStructure);
        _searchMs = 0;
        _append = true;
        return added;
    }
}
