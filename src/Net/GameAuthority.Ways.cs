using System;
using ModularSandbox.Game;

namespace ModularSandbox.Net;

// 0.37 "Wege und Ebenen" in the authority: units on wall walks and stairs (their path searches start and end there),
// faster walking on paths, no melee between a wall walk and the ground below, shots from wall walks over walls
// (GameAuthority.Projectiles.cs), units are not shoved onto or off a wall walk (GameAuthority.UnitSim.cs).
// The rest of the tab (stone ramp, levelling) is in GameAuthority.Terrain.cs; paths are drawn as lines (Defense.cs).
public sealed partial class GameAuthority
{
    readonly WayIndex _ways = new();

    /// <summary>0.37: wall walks, stairs and paths of the world (0.38: refreshed when the buildings or the terrain edits change).</summary>
    public WayIndex Ways
    {
        get
        {
            _ways.Refresh(Buildings, GroundAt, Terrain?.Revision ?? 0);
            return _ways;
        }
    }

    /// <summary>0.37: how a unit at (x, z) stands for a path search: the deck of a wall walk or the slope of stairs, else the ground.</summary>
    (float H, int Level, bool On) UnitStand(double x, double z, Func<double, double, float> ground)
    {
        var ways = Ways;
        if (ways.Any && ways.Elevated(x, z) is { } h && LevelRules.StepTo(Buildings, ground, h, x, z) is { OnStructure: true } s)
            return (s.Height, s.Level, true);
        return (ground(x, z), 0, false);
    }

    /// <summary>0.37: level a unit's walk to (x, z) must end on: 1 on a wall walk, -1 (any) on stairs, else 0 (the ground).</summary>
    int UnitGoalLevel(double x, double z)
    {
        var ways = Ways;
        if (!ways.Any) return 0;
        if (ways.OnWalkway(x, z)) return 1;
        return ways.Elevated(x, z) != null ? -1 : 0;
    }

    /// <summary>0.37: speed factor of a unit on a path (1 elsewhere).</summary>
    double PathFactor(Unit u)
    {
        var ways = Ways;
        return ways.PathCells == 0 ? 1.0 : ways.PathFactor(u.X, u.Z);
    }

    /// <summary>0.37: one of the two points stands on a wall walk and the other below it: no melee between them.</summary>
    public bool HeightGap(double ax, double az, double bx, double bz)
    {
        var ways = Ways;
        return ways.AnyDeck && ways.OnWalkway(ax, az) != ways.OnWalkway(bx, bz);
    }

    /// <summary>0.37: a shooter on a wall walk (or a target on one) shoots over walls, like a tower.</summary>
    bool OverWalls(double ax, double az, double bx, double bz)
    {
        var ways = Ways;
        return ways.AnyDeck && (ways.OnWalkway(ax, az) || ways.OnWalkway(bx, bz));
    }
}
