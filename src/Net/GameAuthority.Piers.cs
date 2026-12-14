using System;
using System.Collections.Generic;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.40 piers in the authority (agent W; rules: src/Game/Piers.cs). GroundAt answers with the deck of finished piers, so
// path searches, placement, pick-up reach … work over piers without knowing them; BottomAt is the ground below (water map).
// Sites: only a cell somebody can stand next to is built (shore, shallows, a finished cell), so a pier grows outward.
public sealed partial class GameAuthority
{
    readonly PierDecks _pierDecks = new();
    Func<double, double, float> _bottomAt, _walkGround;

    /// <summary>Ground height (world x, z) as people walk on it: the terrain, or the deck of a finished pier (0.40).</summary>
    public Func<double, double, float> GroundAt
    {
        get => _walkGround;
        set
        {
            if (value != null && ReferenceEquals(value, _walkGround)) return;
            _bottomAt = value;
            _walkGround = value == null ? null : (x, z) => _pierDecks.Refresh(Buildings).Raise(x, z, value(x, z));
        }
    }

    /// <summary>Every tick: the unit paths' height cache follows the piers.</summary>
    void TickPiers()
    {
        if (_pierDecks.Refresh(Buildings).Revision == _pierRevision) return;
        _pierRevision = _pierDecks.Revision;
        _groundCache?.Clear();
        PiersOnRoutes();
    }

    int _pierRevision;

    /// <summary>0.40: the terrain alone, below piers.</summary>
    public Func<double, double, float> BottomAt => _bottomAt;

    /// <summary>The pier site can be worked on now (somebody can stand beside it); true for every other building.</summary>
    bool PierSiteReady(Building b) => !PierRules.IsPier(b.Def) || GroundAt == null || PierStand(b.GetFootprint(), b.GetFootprint().CenterX, b.GetFootprint().CenterZ) != null;

    /// <summary>The standing place beside a pier cell nearest to (x, z), or null.</summary>
    (double X, double Z)? PierStand(Footprint f, double x, double z)
    {
        (double, double)? best = null;
        double near = double.MaxValue;
        for (int dz = -1; dz <= 1; dz++)
        for (int dx = -1; dx <= 1; dx++)
        {
            if (dx == 0 && dz == 0) continue;
            double px = f.CenterX + dx * 0.95, pz = f.CenterZ + dz * 0.95;
            float h = GroundAt(px, pz);
            if (h < PierRules.StandLow || h > PierRules.LandHigh + 0.4f) continue;
            double d = Dist(px, pz, x, z) + (h < 0.05f ? 1.5 : 0); // dry feet first
            if (d >= near) continue;
            near = d;
            best = (px, pz);
        }
        return best;
    }

    /// <summary>A drawn pier line: the cells that may be built, from the shore outward (PlaceWall).</summary>
    List<(int X, int Z)> PierLine(BuildingDef def, List<(int X, int Z)> cells, int rotation, List<(double, double)> players) =>
        PierRules.Connected(cells, (x, z) => PlacementProblem(def, x, z, rotation, GroundAt, Nodes, Changes, Buildings, players) == null,
            PierRules.CellsIn(Buildings), BottomAt);
}
