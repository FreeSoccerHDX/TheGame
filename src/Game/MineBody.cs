using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

namespace Gnomeworks.Game;

// 0.38 (agent D): the solid body of a mine beyond its footprint. A mine stands with its back against a rock wall
// (MineRules.CliffFit), but the wall may start up to MineRules.FaceDepth m behind the back edge. The view fills that strip
// with rock (MineModels / MineExterior: the mountain reaches forward over the portal), and before 0.38 the hero, workers and
// enemies walked straight through it ("man kann durch den Teil einfach laufen"). Now the strip is solid: per one-cell column
// along the back edge (plus one shoulder column on each side) the cells behind the edge whose ground stays below the mine's
// base + FillClear are part of the body, up to where the wall rises. Columns that never reach a wall within FaceDepth stay
// open (no rock drawn there either). The same boxes block the hero (ObstacleField), every path search (NavSearch: workers,
// soldiers, enemies, the hero's click-to-move) and are what the view fills with rock, so the hitbox and the model agree.
// Godot-free; pure function of the footprint, the rotation and the ground (cached per ground function).

/// <summary>Rock fill between a mine's back edge and the wall behind it: extra blocking boxes (cells) of the mine body.</summary>
public static class MineBodyRules
{
    /// <summary>Ground behind the back edge lower than the mine's base + this (m) is filled with rock (blocked).</summary>
    public const float FillClear = 1.4f;
    /// <summary>Columns beside the footprint (each side) that are filled too when the wall is there.</summary>
    public const int Shoulder = 1;
    /// <summary>At most this many cells behind the back edge are filled (the wall must rise within it).</summary>
    public const int MaxFill = MineRules.FaceDepth;

    /// <summary>Base height of a mine footprint (the view places the model at the centre's ground).</summary>
    public static float BaseOf(Footprint f, Func<double, double, float> ground) => Math.Max(ground(f.CenterX, f.CenterZ), 0f);

    /// <summary>Behind direction (towards the wall) of a mine turned by <paramref name="rotation"/>: the opposite of MineRules.Front.</summary>
    public static (int X, int Z) Back(int rotation)
    {
        var (fx, fz) = MineRules.Front(rotation);
        return (-(int)fx, -(int)fz);
    }

    /// <summary>
    /// Fill depth (cells) per column along the back edge, from the left shoulder (index 0) to the right one; the column
    /// k lies at edge offset k − <see cref="Shoulder"/> from the footprint's lower corner along the edge.
    /// </summary>
    public static int[] Depths(Footprint f, int rotation, Func<double, double, float> ground)
    {
        var (bx, bz) = Back(rotation);
        int n = (bx != 0 ? f.D : f.W) + 2 * Shoulder;
        var depths = new int[n];
        float top = BaseOf(f, ground) + FillClear;
        for (int k = 0; k < n; k++)
        {
            var (cx, cz) = ColumnCell(f, rotation, k, 1);
            int d = 0;
            for (int s = 1; s <= MaxFill; s++)
            {
                var (sx, sz) = (cx + bx * (s - 1), cz + bz * (s - 1));
                float h = ground(sx + 0.5, sz + 0.5);
                if (!float.IsFinite(h)) break;
                if (h >= top)
                {
                    d = s - 1; // the wall: everything before it is filled
                    break;
                }
                if (s == MaxFill) d = -1; // no wall within MaxFill: open
            }
            depths[k] = Math.Max(0, d);
        }
        return depths;
    }

    /// <summary>The cell (lower corner) of column <paramref name="k"/> at <paramref name="step"/> cells behind the back edge (step 1 = right behind it).</summary>
    public static (int X, int Z) ColumnCell(Footprint f, int rotation, int k, int step)
    {
        var (bx, bz) = Back(rotation);
        int along = k - Shoulder;
        if (bz < 0) return (f.X0 + along, f.Z0 - step);
        if (bz > 0) return (f.X0 + along, f.Z1 - 1 + step);
        if (bx < 0) return (f.X0 - step, f.Z0 + along);
        return (f.X1 - 1 + step, f.Z0 + along);
    }

    /// <summary>The fill boxes of a footprint (columns of equal depth merged); empty when the wall stands right at the edge.</summary>
    public static List<Footprint> Boxes(Footprint f, int rotation, Func<double, double, float> ground)
    {
        var list = new List<Footprint>();
        if (ground == null) return list;
        var depths = Depths(f, rotation, ground);
        var (bx, bz) = Back(rotation);
        int k = 0;
        while (k < depths.Length)
        {
            int d = depths[k], k1 = k;
            while (k1 + 1 < depths.Length && depths[k1 + 1] == d) k1++;
            if (d > 0)
            {
                var (ax, az) = ColumnCell(f, rotation, k, 1);
                int len = k1 - k + 1;
                list.Add(bz != 0
                    ? new Footprint(ax, bz > 0 ? az : az - d + 1, len, d)
                    : new Footprint(bx > 0 ? ax : ax - d + 1, az, d, len));
            }
            k = k1 + 1;
        }
        return list;
    }

    sealed class Cache
    {
        public readonly Dictionary<(int, int, int, int, int), Footprint[]> Map = new();
        public int Revision = -1;
    }

    static readonly ConditionalWeakTable<object, Cache> Caches = new();

    /// <summary>
    /// The fill boxes of a placed mine (empty for other buildings and mines above level 0), cached per ground delegate and
    /// footprint; any terrain edit (levelling, ramps: TerrainEditStore.AnyRevision) drops the cache.
    /// </summary>
    public static IReadOnlyList<Footprint> BoxesOf(Building b, BuildingDef def, Func<double, double, float> ground)
    {
        if (b == null || ground == null || !MineRules.IsWallMine(def) || b.Level != 0 || BuildAngle.Diagonal(b.Rotation)) return Array.Empty<Footprint>();
        var f = b.GetFootprint(def);
        var cache = Caches.GetValue(ground, _ => new Cache()); // keep the delegate (NavWorld.Ground, ObstacleField) to hit the cache
        var key = (f.X0, f.Z0, f.W, f.D, ((b.Rotation % 4) + 4) % 4);
        lock (cache)
        {
            int rev = TerrainEditStore.AnyRevision;
            if (cache.Revision != rev)
            {
                cache.Map.Clear();
                cache.Revision = rev;
            }
            if (cache.Map.TryGetValue(key, out var hit)) return hit;
            if (cache.Map.Count > 4096) cache.Map.Clear();
            var boxes = Boxes(f, b.Rotation, ground).ToArray();
            cache.Map[key] = boxes;
            return boxes;
        }
    }

    /// <summary>
    /// 0.38: true if footprint <paramref name="f"/> (a new building on the ground) overlaps the rock fill of mine
    /// <paramref name="b"/>, or, when the new building is a mine itself, its own fill overlaps <paramref name="b"/> or b's fill.
    /// Not cached (placement checks pass changing ground delegates).
    /// </summary>
    public static bool BlocksPlacement(Building b, BuildingDef bdef, BuildingDef def, Footprint f, int rotation, Func<double, double, float> ground)
    {
        if (b == null || ground == null || b.Level != 0) return false;
        var bf = b.GetFootprint(bdef);
        var theirs = MineRules.IsWallMine(bdef) && !BuildAngle.Diagonal(b.Rotation) ? Boxes(bf, b.Rotation, ground) : new List<Footprint>();
        if (theirs.Any(x => x.Overlaps(f))) return true;
        if (!MineRules.IsWallMine(def) || BuildAngle.Diagonal(rotation)) return false;
        foreach (var mine in Boxes(f, rotation, ground))
            if (mine.Overlaps(bf) || theirs.Any(x => x.Overlaps(mine))) return true;
        return false;
    }

    /// <summary>True if (x, z) lies within <paramref name="radius"/> of the mine's footprint or its fill (tests, the tour).</summary>
    public static bool InBody(Building b, BuildingDef def, Func<double, double, float> ground, double x, double z, double radius = 0)
    {
        if (b == null) return false;
        if (b.GetFootprint(def).DistanceTo(x, z) < radius || b.GetFootprint(def).Contains(x, z)) return true;
        foreach (var box in BoxesOf(b, def, ground))
            if (box.DistanceTo(x, z) < radius || box.Contains(x, z)) return true;
        return false;
    }
}
