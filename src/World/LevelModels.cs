using System;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

/// <summary>
/// Low-poly models of the level buildings (roadmap stage 11), hooked into
/// <see cref="BuildingModels.Create"/>. Conventions as there (origin at the footprint centre,
/// front towards −Z), except: the platform's origin is its floor (deck top at y = 0, posts reach
/// down below the ground) and the stairs rise from y = 0 at the back edge (+Z) to
/// <see cref="LevelRules.Height"/> at the front edge (−Z); BuildingView scales them to the real rise.
/// </summary>
public static class LevelModels
{
    /// <summary>Model for a level building id, or null (not a level building).</summary>
    public static Node3D Create(string id, BuildingDef def) => id switch
    {
        "building.platform" or "platform" => Look48.Platform(def.SizeX, def.SizeZ),
        "building.stairs" or "stairs" => Look48.Stairs(def.SizeX, def.SizeZ),
        "building.stone_stairs" or "stone_stairs" => Look48.StoneStairs(def.SizeX, def.SizeZ), // 0.37
        _ => null,
    };

    /// <summary>Metadata flag of the vertical support posts (BuildingView stretches them down to the ground).</summary>
    public const string PostMeta = "support_post";
}
