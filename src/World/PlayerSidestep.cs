using System;
using Godot;

namespace ModularSandbox.World;

/// <summary>
/// 0.38: stuck detection with a small step aside while following a click path. When the figure makes no progress for
/// 0.3 s (a corner of a cave wall, a trunk the smoothed path brushes), it steps about 0.6 m in the free direction that
/// leads best towards its next waypoint, then follows the path again; a few times per walk, before the old repath and
/// give-up of PlayerCharacter take over.
/// </summary>
public partial class PlayerCharacter
{
    const int MaxSidesteps = 3;
    const float SidestepLength = 0.6f, SidestepTime = 0.45f;

    int _sidestepsLeft = MaxSidesteps;
    float _sidestepLeft;
    double _sidestepX, _sidestepZ;

    /// <summary>Steps aside taken since the start (tests).</summary>
    public int Sidesteps { get; private set; }

    /// <summary>Picks a free spot beside the figure towards the next waypoint; false if none or no steps left.</summary>
    bool TrySidestep()
    {
        if (_sidestepsLeft <= 0 || _sidestepLeft > 0f || _obstacles == null || OnStructure) return false;
        double ax = TargetX, az = TargetZ;
        if (_path != null && _pathIndex < _path.Count) (ax, az) = (_path[_pathIndex].X, _path[_pathIndex].Z);
        var to = new Vector2((float)(ax - WorldX), (float)(az - WorldZ));
        if (to.LengthSquared() < 1e-6f) return false;
        to = to.Normalized();
        float ground = GroundAt(WorldX, WorldZ);
        float best = -0.35f;
        Vector2? pick = null;
        for (int k = 0; k < 16; k++)
        {
            float a = k * Mathf.Tau / 16f;
            var dir = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
            double x = WorldX + dir.X * SidestepLength, z = WorldZ + dir.Y * SidestepLength;
            if (_obstacles.NaturalBlocks(x, z, Radius) || _obstacles.ExtraBlocks(x, z, Radius) || _obstacles.CaveBlocks(x, z, Radius - ObstacleField.CaveWallClear + 0.08f)) continue;
            if ((GroundAt(x, z) - ground) / SidestepLength > MaxGrade * 0.9f) continue;
            // Towards the waypoint, but not straight on (that is where it stuck): sideways steps score best.
            float score = dir.Dot(to) - 0.6f * Mathf.Max(0f, dir.Dot(to) - 0.7f);
            if (score > best)
            {
                best = score;
                pick = dir;
            }
        }
        if (pick is not { } d) return false;
        _sidestepsLeft--;
        Sidesteps++;
        _sidestepX = WorldX + d.X * SidestepLength;
        _sidestepZ = WorldZ + d.Y * SidestepLength;
        _sidestepLeft = SidestepTime;
        return true;
    }

    /// <summary>The wish while stepping aside; null when no step is running.</summary>
    Vector2? SidestepWish(double delta)
    {
        if (_sidestepLeft <= 0f) return null;
        _sidestepLeft -= (float)delta;
        var to = new Vector2((float)(_sidestepX - WorldX), (float)(_sidestepZ - WorldZ));
        if (to.Length() < 0.1f || _sidestepLeft <= 0f)
        {
            _sidestepLeft = 0f;
            return null;
        }
        return to.Normalized();
    }
}
