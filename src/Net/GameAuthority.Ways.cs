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
    (float H, int Level, bool On) UnitStand(double x, double z, Func<double, double, float> ground, bool up = false)
    {
        var ways = Ways;
        if (ways.Any && ways.Elevated(x, z, up) is { } h && LevelRules.StepTo(Buildings, ground, h, x, z) is { OnStructure: true } s)
            return (s.Height, s.Level, true);
        return (ground(x, z), 0, false);
    }

    /// <summary>0.37: level a unit's walk to (x, z) must end on: 1 on a wall walk, -1 (any) on stairs, else 0 (the ground).</summary>
    int UnitGoalLevel(double x, double z, bool up = false) // 0.40 up: a unit on the walls sent onto a stone gate stays up there
    {
        var ways = Ways;
        if (!ways.Any) return 0;
        if (ways.OnWalkway(x, z, up)) return 1;
        return ways.Elevated(x, z) != null ? -1 : 0;
    }

    /// <summary>0.37: speed factor of a unit on a path (1 elsewhere).</summary>
    double PathFactor(Unit u)
    {
        var ways = Ways;
        return ways.PathCells == 0 ? 1.0 : ways.PathFactor(u.X, u.Z);
    }

    /// <summary>0.37: one of the two points stands on a wall walk and the other below it: no melee between them.</summary>
    public bool HeightGap(double ax, double az, double bx, double bz, bool aUp = false, bool bUp = false)
    {
        var ways = Ways;
        return (ways.AnyDeck || ways.AnyGate) && ways.OnWalkway(ax, az, aUp) != ways.OnWalkway(bx, bz, bUp);
    }

    /// <summary>0.40: an enemy's target is up on a deck.</summary>
    bool TargetUp(CombatState c) =>
        c.TargetUnit != 0 ? Units.Get(c.TargetUnit)?.Up == true : c.TargetNet != 0 && _players.TryGetValue(c.TargetNet, out var p) && p.Up;

    /// <summary>0.40: after every unit step: who is up on a deck (only with a stone gate about; a unit keeps its height over and under it).</summary>
    void TrackDecks(UnitBrain[] list)
    {
        var ways = Ways;
        if (!ways.AnyGate) return;
        foreach (var b in list)
            if (b?.Unit is { } u) u.Up = ways.StaysUp(u.X, u.Z, u.Up);
    }

    /// <summary>0.37: a shooter on a wall walk (or a target on one) shoots over walls, like a tower.</summary>
    bool OverWalls(double ax, double az, double bx, double bz, bool aUp = false, bool bUp = false)
    {
        var ways = Ways;
        return (ways.AnyDeck || ways.AnyGate) && (ways.OnWalkway(ax, az, aUp) || ways.OnWalkway(bx, bz, bUp));
    }
}
