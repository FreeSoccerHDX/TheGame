using System;
using System.Collections.Generic;
using ModularSandbox.Game;

namespace ModularSandbox.World;

/// <summary>
/// Round obstacles (tree trunks, larger rocks) around a position, evaluated from the same
/// deterministic rules that place the decoration. Results are cached per grid cell.
/// With world changes attached, mined rocks shrink and used-up rocks no longer block; a
/// felled tree keeps blocking with its stump. Main thread only.
/// </summary>
public sealed class ObstacleField
{
    const int CacheLimit = 16384;

    readonly record struct Circle(double X, double Z, float Radius);

    readonly WorldGenerator _gen;
    readonly WorldChanges _changes;
    readonly Dictionary<ResourceId, Circle?> _cache = new();
    readonly float[] _weights = new float[WorldGenerator.MaterialCount];

    public ObstacleField(WorldGenerator gen, WorldChanges changes = null)
    {
        _gen = gen;
        _changes = changes;
        if (_changes != null) _changes.Changed += id => _cache.Remove(id);
    }

    /// <summary>Pushes a circle of <paramref name="radius"/> at (x, z) out of all nearby obstacles.</summary>
    public (double X, double Z) Resolve(double x, double z, float radius)
    {
        for (int pass = 0; pass < 3; pass++)
        {
            bool moved = false;
            moved |= PushOut(ref x, ref z, radius, ResourceKind.Tree);
            moved |= PushOut(ref x, ref z, radius, ResourceKind.Rock);
            if (!moved) break;
        }
        return (x, z);
    }

    /// <summary>Distance from (x, z) to the edge of the nearest obstacle (negative = inside).</summary>
    public double Clearance(double x, double z)
    {
        double best = double.MaxValue;
        foreach (var kind in new[] { ResourceKind.Tree, ResourceKind.Rock })
        {
            int grid = kind == ResourceKind.Tree ? DecorRules.TreeGrid : DecorRules.RockGrid;
            long cx = (long)Math.Floor(x / grid), cz = (long)Math.Floor(z / grid);
            for (long gz = cz - 1; gz <= cz + 1; gz++)
            for (long gx = cx - 1; gx <= cx + 1; gx++)
                if (Get(new ResourceId(kind, gx, gz)) is { } c)
                    best = Math.Min(best, Math.Sqrt((x - c.X) * (x - c.X) + (z - c.Z) * (z - c.Z)) - c.Radius);
        }
        return best;
    }

    bool PushOut(ref double x, ref double z, float radius, ResourceKind kind)
    {
        int grid = kind == ResourceKind.Tree ? DecorRules.TreeGrid : DecorRules.RockGrid;
        bool moved = false;
        long cx = (long)Math.Floor(x / grid), cz = (long)Math.Floor(z / grid);
        for (long gz = cz - 1; gz <= cz + 1; gz++)
        for (long gx = cx - 1; gx <= cx + 1; gx++)
        {
            if (Get(new ResourceId(kind, gx, gz)) is not { } c) continue;
            double dx = x - c.X, dz = z - c.Z;
            double min = radius + c.Radius;
            double d2 = dx * dx + dz * dz;
            if (d2 >= min * min) continue;
            double d = Math.Sqrt(d2);
            if (d < 1e-5)
            {
                dx = 1;
                dz = 0;
                d = 1;
            }
            x = c.X + dx / d * min;
            z = c.Z + dz / d * min;
            moved = true;
        }
        return moved;
    }

    Circle? Get(ResourceId id)
    {
        if (_cache.TryGetValue(id, out var hit)) return hit;
        if (_cache.Count >= CacheLimit) _cache.Clear();

        Circle? result = null;
        if (id.Kind == ResourceKind.Rock)
        {
            if (DecorRules.TryRock(_gen, id.GX, id.GZ, _weights, out var r) && r.Scale >= ResourceField.MinBlockingRockScale)
            {
                float size = 1f;
                if (_changes != null && _changes.TryGet(id, out var state))
                {
                    size = state.Status == NodeStatus.Depleted || state.MaxUnits <= 0
                        ? 0f
                        : 0.45f + 0.55f * (float)Math.Clamp(state.Units / state.MaxUnits, 0.0, 1.0);
                }
                // A mined-down rock below the step-over size no longer blocks.
                if (r.Scale * size >= ResourceField.MinBlockingRockScale) result = new Circle(r.X, r.Z, r.Scale * size * 1.05f);
            }
        }
        else if (DecorRules.TryTree(_gen, id.GX, id.GZ, _weights, out var t))
        {
            // Standing tree or stump: the trunk circle stays.
            result = new Circle(t.X, t.Z, t.TrunkRadius + 0.04f);
        }
        _cache[id] = result;
        return result;
    }
}
