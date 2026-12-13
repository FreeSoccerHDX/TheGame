using System;
using ModularSandbox.Game;

namespace ModularSandbox.Net;

// 0.40 (map types with much water): enemies only start where they can walk to their target. A raid, a warband or the enemies
// of an event that would stand in the sea, on another island or behind a bay appear on the village's own land instead, as
// close as possible to the direction they come from; the ones from over the sea "land with boats" and go home to the place
// where they landed. Bandits of a camp on another island do not march into the sea: only their warband comes. Camps and wolf
// packs prefer ground from which they can walk to the village (hero). On dry ground every place stays what it was.
public sealed partial class GameAuthority
{
    LandReach _landReach;
    Func<double, double, float> _landReachGround;
    int _landReachRevision;

    /// <summary>The dry-way search on the world's ground (samples dropped when somebody digs); null without terrain.</summary>
    LandReach Reach
    {
        get
        {
            if (GroundAt == null) return null;
            int revision = Terrain?.Revision ?? 0;
            if (_landReach == null || _landReachGround != GroundAt)
            {
                _landReachGround = GroundAt;
                _landReach = new LandReach(GroundAt);
            }
            else if (_landReachRevision != revision) _landReach.Clear();
            _landReachRevision = revision;
            return _landReach;
        }
    }

    /// <summary>Can a unit walk from one place to the other (LandReach.OnFoot)? True without terrain.</summary>
    public bool OnFoot(double x0, double z0, double x1, double z1) => Reach?.OnFoot(x0, z0, x1, z1) ?? true;

    /// <summary>True if no dry way at all leads from (x, z) to the team's nearest town centre (the notice speaks of boats).</summary>
    bool OverSea(int team, double x, double z) =>
        NearestTownCentre(team, x, z)?.GetFootprint() is { } f && Reach is { } reach && !reach.Connected(x, z, f.CenterX, f.CenterZ);

    bool DryGround(double x, double z) => (GroundAt?.Invoke(x, z) ?? 1f) > WaterLevel + 0.3f && !InCaveSpace(x, z);

    /// <summary>
    /// Where attackers coming from (fromX, fromZ) start <paramref name="distance"/> m before the village centre (cx, cz):
    /// on the straight line as before, or on the nearest dry ground beside it with a way to the village. Sea = they cannot
    /// walk home to (fromX, fromZ). Null = there is no such place (a tiny island).
    /// </summary>
    (double X, double Z, bool Sea)? AttackStart(double cx, double cz, double fromX, double fromZ, double distance)
    {
        double dx = fromX - cx, dz = fromZ - cz, d = Math.Sqrt(dx * dx + dz * dz);
        if (d < 1) (dx, dz, d) = (1, 0, 1);
        double x = cx + dx / d * distance, z = cz + dz / d * distance;
        if (Reach is not { } reach) return (x, z, false);
        bool sea = !reach.OnFoot(fromX, fromZ, cx, cz);
        if (DryGround(x, z) && reach.OnFoot(x, z, cx, cz)) return (x, z, sea);
        if (reach.Spot(cx, cz, Math.Atan2(dz, dx), distance, DryGround) is not { } s) return null;
        return (s.X, s.Z, sea);
    }
}
