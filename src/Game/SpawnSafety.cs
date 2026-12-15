using System;

namespace Gnomeworks.Game;

// 0.42 (playtest: "bandits appeared before my eyes next to my mine camp and ran into the village"): no hostile appears close
// to a colony. Every building of any team counts (outposts, mines, stockpiles, walls, not only the town centre), and every
// hero and camera point; the distances are out of sight. Wolves and camps simply skip such places, raids and the enemies of
// events are pushed outwards (away from their target) until they are clear (GameAuthority.SpawnSafety.cs).
// Godot-free: compiled into tools/CoreTests.
public static class SpawnSafety
{
    /// <summary>No hostile appears within this distance (m) of any building's footprint.</summary>
    public const double BuildingKeep = 90;
    /// <summary>No hostile appears within this distance (m) of a hero or a camera point (out of sight).</summary>
    public const double PlayerKeep = 110;
    /// <summary>How far (m) a raid or event spawn may be pushed out beyond its first spot.</summary>
    public const double MaxPush = 260;
    /// <summary>Step (m) of the push outwards.</summary>
    public const double PushStep = 10;
    /// <summary>Side angles (radians) tried at each distance when the straight line is blocked.</summary>
    public static readonly double[] SideAngles = { 0, 0.3, -0.3, 0.6, -0.6, 0.9, -0.9 };

    /// <summary>
    /// How clear a spot is: min(building distance / BuildingKeep, player distance / PlayerKeep); 1 or more = allowed.
    /// Infinity without buildings and players.
    /// </summary>
    public static double Clearance(double buildingDistance, double playerDistance) =>
        Math.Min(buildingDistance / BuildingKeep, playerDistance / PlayerKeep);
}
