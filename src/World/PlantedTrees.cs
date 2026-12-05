using System;
using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.World;

/// <summary>
/// 0.13 forestry: the tree of a grid cell including planted trees (ResourceState.Plant, Forestry.cs).
/// A cell with a planted tree shows that tree (once grown) instead of the generator's tree; a cell with a
/// growing sapling holds no tree node. Thread-safe (WorldChanges reads lock).
/// </summary>
public static class PlantedTrees
{
    /// <summary>Like <see cref="DecorRules.TryTree"/>, but a planted tree of the cell wins (null changes: natural only).</summary>
    public static bool TryTree(WorldGenerator gen, WorldChanges changes, long gx, long gz, Span<float> w, out TreeSpot tree)
    {
        if (changes != null && changes.TryGet(new ResourceId(ResourceKind.Tree, gx, gz), out var s) && s.Plant != null)
        {
            tree = default;
            if (!s.Plant.Grown) return false;
            tree = SpotOf(gen, gx, gz, s.Plant);
            return true;
        }
        return DecorRules.TryTree(gen, gx, gz, w, out tree);
    }

    /// <summary>The decoration spot of a planted tree (ground from the generator, turn from the cell).</summary>
    public static TreeSpot SpotOf(WorldGenerator gen, long gx, long gz, TreePlant p)
    {
        ulong h = SplitMix64.Hash(gen?.Seed ?? 0, gx, gz, 47);
        float shade = 0.9f + (float)SplitMix64.Unit(h, 1) * 0.16f;
        return new TreeSpot
        {
            X = p.X,
            Z = p.Z,
            Ground = gen?.Height(p.X, p.Z) ?? 0f,
            Conifer = p.Conifer,
            Scale = p.Scale,
            Stretch = 0.95f + (float)SplitMix64.Unit(h, 2) * 0.15f,
            Angle = (float)(SplitMix64.Unit(h, 0) * Math.PI * 2.0),
            Tint = new Color(shade, shade, shade),
        };
    }
}
