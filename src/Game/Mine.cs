using System;
using System.Collections.Generic;
using System.Linq;

namespace Gnomeworks.Game;

// Mine (0.13): a tunnel in a rock face. Workers employed there (job board, "workerSlots", job category
// "stone") walk to the portal and go inside: hidden (UnitActivity.Inside, not drawn, not selectable,
// no path, no separation, no sync), they slowly mine the items of the "mine" table of buildings.json.
// When a worker's load is full (carry capacity incl. research) he comes out, carries it to the nearest
// drop-off (town centre, storehouse), deposits (rests when the store is full, 0.12 rules), walks back
// and goes in again. Godot-free (also compiled into CoreTests); the authority side lives in
// src/Net/GameAuthority.Mine.cs, the counter above the mine in src/World/MineView.cs.

/// <summary>One product of a mine: item and how many one worker mines per game minute.</summary>
public sealed class MineYield
{
    public string Item { get; set; }
    public double PerMinute { get; set; }
}

/// <summary>The "mine" block of a building definition (buildings.json).</summary>
public sealed class MineDef
{
    /// <summary>What the workers mine; one item per trip, picked by the weights (PerMinute) of the table.</summary>
    public List<MineYield> Produces { get; set; }
    /// <summary>0.34: the mine taps the ore vein under it (VeinRules.At at the mine: iron ore or coal); that share of the loads is ore.</summary>
    public bool Veins { get; set; }
    /// <summary>0.46: a Bohrturm (Drill46.cs): no tunnel and no wall behind it, brings up only what lies under it; "produces" = its rate per kind.</summary>
    public bool Drill { get; set; }
}

/// <summary>Ids, numbers and texts of the mine.</summary>
public static class MineRules
{
    public const string Mine = "building.mine";
    public const string Stone = "item.stone";
    public const string TextNeedsRock = "Die Mine muss mit der Rückseite direkt an einer Felswand stehen";
    /// <summary>The portal: workers stand this far in front of the footprint when they go in or come out.</summary>
    public const double PortalGap = 0.45;

    public static bool IsMine(BuildingDef def) => def?.Mine != null;
    /// <summary>0.46: a mine with a tunnel in a rock wall (not a drill).</summary>
    public static bool IsWallMine(BuildingDef def) => def?.Mine is { Drill: false };

    /// <summary>0.42: "3/3" above a building with workers inside (a worker symbol beside it, MineView; null for none).</summary>
    public static string InsideText(int n, int places) => n <= 0 ? null : $"{n}/{Math.Max(n, places)}";

    /// <summary>Direction of the front (the portal) of a building turned by <paramref name="rotation"/> quarter turns (model front = −Z).</summary>
    public static (double X, double Z) Front(int rotation) => (((rotation % 4) + 4) % 4) switch
    {
        1 => (1, 0),
        2 => (0, 1),
        3 => (-1, 0),
        _ => (0, -1),
    };

    /// <summary>Where workers enter and leave the mine: in front of the portal.</summary>
    public static (double X, double Z) Portal(Building b, BuildingDef def)
    {
        var f = b.GetFootprint(def);
        var (dx, dz) = Front(b.Rotation);
        double half = dx != 0 ? f.W * 0.5 : f.D * 0.5;
        return (f.CenterX + dx * (half + PortalGap), f.CenterZ + dz * (half + PortalGap));
    }

    /// <summary>
    /// The item a worker mines on trip <paramref name="trip"/> (weighted by PerMinute, deterministic per
    /// worker and trip) and its rate per second; (null, 0) for an empty table.
    /// </summary>
    public static (string Item, double PerSecond) Pick(MineDef mine, long unitId, int trip)
    {
        var list = mine?.Produces;
        if (list == null || list.Count == 0) return (null, 0);
        double sum = 0;
        foreach (var y in list)
            if (y != null && !string.IsNullOrEmpty(y.Item) && y.PerMinute > 0) sum += y.PerMinute;
        if (sum <= 0) return (null, 0);
        ulong h = (ulong)unitId * 0x9E3779B97F4A7C15UL ^ (ulong)(trip + 1) * 0xBF58476D1CE4E5B9UL;
        h ^= h >> 29;
        double r = (h >> 11) / (double)(1UL << 53) * sum;
        foreach (var y in list)
        {
            if (y == null || string.IsNullOrEmpty(y.Item) || y.PerMinute <= 0) continue;
            if (r < y.PerMinute) return (y.Item, y.PerMinute / 60.0);
            r -= y.PerMinute;
        }
        var last = list.FindLast(y => y != null && !string.IsNullOrEmpty(y.Item) && y.PerMinute > 0);
        return (last.Item, last.PerMinute / 60.0);
    }

    /// <summary>0.34: the vein (kind, share 0..VeinRules.MaxShare) of a mine def placed with this footprint in a world of <paramref name="seed"/>; (None, 0) for mines without veins.</summary>
    public static (VeinKind Kind, double Share) Vein(MineDef mine, int seed, Footprint f) =>
        mine?.Veins == true ? VeinRules.At(seed, f.CenterX, f.CenterZ) : (VeinKind.None, 0);

    /// <summary>
    /// 0.36: the vein of a placed mine: the one fixed when it was placed (<see cref="Building.Ore"/>), else VeinRules.At at its
    /// footprint (mines added without a placement, tests); (None, 0) for mines without veins.
    /// </summary>
    public static (VeinKind Kind, double Share) Vein(MineDef mine, int seed, Building b, BuildingDef def = null)
    {
        var (kind, share) = BaseVein(mine, seed, b, def);
        return (kind, FocusRules.Share(share, FocusRules.Level(b)));
    }

    /// <summary>0.40: the vein under a placed mine without its "Fokus" levels (<see cref="FocusRules"/>; <see cref="Vein(MineDef, int, Building, BuildingDef)"/> = what it mines).</summary>
    public static (VeinKind Kind, double Share) BaseVein(MineDef mine, int seed, Building b, BuildingDef def = null)
    {
        if (mine?.Drill == true && b != null) return (b.Ore ?? VeinKind.Stone, b.Ore == null ? DrillRules.FlatStone : b.OreShare); // 0.46: kind and richness
        if (mine?.Veins != true || b == null) return (VeinKind.None, 0);
        return b.Ore is { } k ? (k, k == VeinKind.None ? 0 : b.OreShare) : Vein(mine, seed, b.GetFootprint(def));
    }

    /// <summary>
    /// 0.34: the item of a mine's load number <paramref name="load"/>: the vein's ore (iron ore or coal) for the evenly
    /// spread share of loads (<see cref="VeinRules.IsVeinLoad"/>), else <paramref name="picked"/> (the table's pick).
    /// </summary>
    public static string WithVein(MineDef mine, (VeinKind Kind, double Share) vein, long load, string picked) =>
        picked != null && mine?.Veins == true && VeinRules.ItemOf(vein.Kind) is { } ore && VeinRules.IsVeinLoad(vein.Share, load) ? ore : picked;

    /// <summary>
    /// 0.36 placement rule (playtest: a mine could be placed on flat ground beside the town centre): the mine's back must
    /// lean directly against a rock wall (<see cref="CliffFit"/> for its rotation: the ground right behind the back edge
    /// rises steeply). Rock nodes and gentle hills no longer count. <paramref name="groundAt"/> null = no terrain (tests): nothing checked.
    /// </summary>
    public static string PlacementProblem(BuildingDef def, Footprint f, int rotation, Func<double, double, float> groundAt)
    {
        if (!IsWallMine(def) || groundAt == null) return null;
        return CliffFit(def, f, rotation, (x, z) => groundAt(x, z), out _, out _) ? null : TextNeedsRock;
    }

    /// <summary>A mine snapped to a cliff: origin cell, rotation (portal away from the face) and the rise of the face behind it.</summary>
    public readonly record struct CliffSpot(int X, int Z, int Rotation, float Rise);

    /// <summary>Cells around the pointer searched for a cliff (0.35; 0.36: 4 instead of 5 and only spots right at the wall: the pointer must be near it).</summary>
    public const int SnapRadius = 4;
    /// <summary>The face must rise at least this much (m) within <see cref="FaceDepth"/> behind the back edge.</summary>
    public const float MinFaceRise = 2.5f;
    /// <summary>How far behind the back edge the rise is looked for (m; 0.36: 4 instead of 5, and it must be steep: <see cref="MinStep"/>).</summary>
    public const int FaceDepth = 4;
    /// <summary>0.36: a wall, not a hill: somewhere behind the edge the ground climbs at least this much (m) within one metre (~50°).</summary>
    public const float MinStep = 1.2f;
    /// <summary>0.36: how far (m) the model reaches into the wall behind its back edge (0.36 MineModels.SetIntoCliff; 0.38: MineExterior fills up to MineBodyRules.MaxFill instead).</summary>
    public const float IntoWall = 2.2f;

    /// <summary>
    /// 0.36: does a mine with footprint <paramref name="f"/> and <paramref name="rotation"/> stand with its back against a wall?
    /// The footprint is flat (BuildRules.MaxSlope) above the sea, along half the back edge (oblique faces) the ground rises by
    /// <see cref="MinFaceRise"/> within <see cref="FaceDepth"/> m behind it, steeply (<see cref="MinStep"/> in one metre),
    /// and the ground before the portal stays low.
    /// <paramref name="rise"/> = mean rise along the edge, <paramref name="gap"/> = mean distance (m) where it gets steep.
    /// </summary>
    public static bool CliffFit(BuildingDef def, Footprint f, int rotation, Func<int, int, float> H, out float rise, out float gap)
    {
        rise = 0f;
        gap = 0f;
        var (fx, fz) = Front(rotation);
        int bx = -(int)fx, bz = -(int)fz; // towards the face
        float lo = float.MaxValue, hi = float.MinValue;
        for (int gz = f.Z0; gz <= f.Z1; gz++)
        for (int gx = f.X0; gx <= f.X1; gx++)
        {
            float h = H(gx, gz);
            lo = Math.Min(lo, h);
            hi = Math.Max(hi, h);
        }
        if (hi - lo > BuildRules.MaxSlope || !(lo > 0.3f)) return false;
        // At most samples: an oblique face is reached later at one end of the edge than at the other.
        int edgeN = bx != 0 ? f.D : f.W, good = 0, steep = 0;
        for (int k = 0; k <= edgeN; k++)
        {
            int ex = bx > 0 ? f.X1 : bx < 0 ? f.X0 : f.X0 + k;
            int ez = bz > 0 ? f.Z1 : bz < 0 ? f.Z0 : f.Z0 + k;
            float r = float.MinValue;
            int at = FaceDepth + 1;
            float prev = H(ex, ez), step = 0f;
            for (int d = 1; d <= FaceDepth; d++)
            {
                float h = H(ex + bx * d, ez + bz * d), q = h - hi;
                if (q >= MinFaceRise && at > FaceDepth) at = d;
                r = Math.Max(r, q);
                step = Math.Max(step, h - prev);
                prev = h;
            }
            if (step >= MinStep) steep++;
            rise += r;
            gap += at;
            if (r >= MinFaceRise) good++;
        }
        rise /= edgeN + 1;
        gap /= edgeN + 1;
        if (good * 2 < edgeN + 1 || steep == 0) return false; // half the edge at least (oblique faces), and a real wall
        // Not in a notch: the ground before the portal stays walkable (no second face right there).
        float ahead = H(f.X0 + f.W / 2 + (int)fx * (f.W / 2 + 2), f.Z0 + f.D / 2 + (int)fz * (f.D / 2 + 2)) - lo;
        return ahead <= 1.2f;
    }

    /// <summary>
    /// 0.35 hook for the vein rule (0.34: every spot is an iron OR a coal vein, a pure function of seed and position;
    /// VeinRules/IronRules of agent E). Kind-agnostic on purpose: return the vein strength 0..1 at (x, z) whatever the kind
    /// is (the one place to wire at the merge, e.g. <c>(x, z) =&gt; VeinRules.At(seed, x, z).Share</c>); null = none.
    /// <see cref="SnapToCliff"/> prefers stronger veins when it is set. Must be thread-safe and cheap.
    /// </summary>
    public static Func<double, double, double> SiteRichness { get; set; }

    /// <summary>
    /// 0.35: the best spot for a mine near origin cell (<paramref name="x"/>, <paramref name="z"/>): <see cref="CliffFit"/> (the
    /// footprint flat with a steep face rising right behind its back edge), the portal facing away from it. Searches
    /// <see cref="SnapRadius"/> cells around and all four turns (prefers the given one), scored by how high the face rises
    /// (capped), the distance to the pointer and <paramref name="richness"/> (default <see cref="SiteRichness"/>).
    /// <paramref name="free"/> (optional; origin x, z, rotation) rejects spots taken by buildings or nodes. Null = no cliff near:
    /// place as usual.
    /// </summary>
    public static CliffSpot? SnapToCliff(BuildingDef def, int x, int z, int rotation, Func<double, double, float> groundAt,
        Func<int, int, int, bool> free = null, Func<double, double, double> richness = null, int radius = SnapRadius,
        double minRichness = double.NegativeInfinity)
    {
        if (def == null || groundAt == null) return null;
        richness ??= SiteRichness;
        int size = Math.Max(def.SizeX, def.SizeZ);
        int pad = FaceDepth + 2;
        int ox = x - radius - pad, oz = z - radius - pad, n = 2 * (radius + pad) + size + 1;
        // Heights of the window once (the search reads each many times).
        var hs = new float[n * n];
        for (int j = 0; j < n; j++)
        for (int i = 0; i < n; i++)
            hs[j * n + i] = groundAt(ox + i, oz + j);
        float H(int gx, int gz)
        {
            int i = gx - ox, j = gz - oz;
            return i >= 0 && j >= 0 && i < n && j < n ? hs[j * n + i] : groundAt(gx, gz);
        }
        // 0.40: first every spot that fits the cliff with its score, then the (much dearer) free check from the best one down
        // until one is free. The same spot as before; it asked for every fitting one: up to 30 ms per pointer cell.
        var fits = new List<(double Score, CliffSpot Spot)>();
        for (int rot = 0; rot < 4; rot++)
        {
            for (int dz = -radius; dz <= radius; dz++)
            for (int dx = -radius; dx <= radius; dx++)
            {
                int cx = x + dx, cz = z + dz;
                var f = Footprint.Of(def, cx, cz, rot);
                if (!CliffFit(def, f, rot, H, out float rise, out float gap)) continue;
                double score = Math.Min(rise, 6f) - gap * 1.5 - Math.Sqrt(dx * dx + dz * dz) * 0.35 + (rot == ((rotation % 4) + 4) % 4 ? 0.2 : 0);
                if (richness != null)
                {
                    // 0.35 fix: never snap from a vein onto a weaker one (minRichness = the pointer spot's vein).
                    double rich = richness(f.CenterX, f.CenterZ);
                    if (rich < minRichness) continue;
                    score += Math.Clamp(rich, 0, 1) * 2.0;
                }
                fits.Add((score, new CliffSpot(cx, cz, rot, rise)));
            }
        }
        foreach (var (_, spot) in fits.OrderByDescending(t => t.Score)) // stable: of equal scores the first found, as before
            if (free == null || free(spot.X, spot.Z, spot.Rotation)) return spot;
        return null;
    }

    /// <summary>0.35: how high the ground rises (m) up to <see cref="FaceDepth"/> + 3 m behind the back edge of a mine (0 on open ground; the view sets the model into the face).</summary>
    public static float FaceRise(Building b, BuildingDef def, Func<double, double, float> groundAt)
    {
        if (b == null || groundAt == null) return 0f;
        var f = b.GetFootprint(def);
        var (fx, fz) = Front(b.Rotation);
        double half = fx != 0 ? f.W * 0.5 : f.D * 0.5;
        float centre = groundAt(f.CenterX, f.CenterZ), best = 0f;
        for (int d = 1; d <= FaceDepth + 3; d++) best = Math.Max(best, groundAt(f.CenterX - fx * (half + d), f.CenterZ - fz * (half + d)) - centre); // 0.36: up to the top edge
        return best;
    }

    /// <summary>How far the ground rises above the footprint centre within <paramref name="range"/> m of the footprint (rings of 2 m).</summary>
    public static double Rise(Footprint f, Func<double, double, float> groundAt, double range)
    {
        float baseH = groundAt(f.CenterX, f.CenterZ);
        if (!float.IsFinite(baseH)) return 0;
        double best = 0;
        for (double r = 1; r <= range + 1e-9; r += 2)
        {
            int steps = Math.Max(12, (int)(r * 4));
            for (int i = 0; i < steps; i++)
            {
                double a = i * Math.PI * 2 / steps;
                double x = f.CenterX + Math.Sin(a) * (f.W * 0.5 + r), z = f.CenterZ - Math.Cos(a) * (f.D * 0.5 + r);
                float h = groundAt(x, z);
                if (float.IsFinite(h)) best = Math.Max(best, h - baseH);
            }
        }
        return best;
    }
}
