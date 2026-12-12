using System;
using System.Collections.Generic;

namespace ModularSandbox.Game;

/// <summary>
/// 0.38: walking routes inside a cave (the hero's click walk). The local path search of NavSearch only looks at a box
/// around start and goal, so in a winding cave it often ended short ("Partial"); inside one cave the way is known from
/// the layout: a breadth-first search over the floor cells (cells next to a big stalagmite avoided), then string pulling
/// with a clearance from the walls and stalagmites (corners are passed at a distance, never brushed).
/// </summary>
public static class CaveRoute
{
    /// <summary>Waypoints (world metres, the last one the goal or the nearest floor point to it), or null if start and goal are not in the same cave.</summary>
    public static List<(double X, double Z)> Find(CaveWorld caves, double sx, double sz, double gx, double gz, double clear)
    {
        var site = caves?.SiteAt(sx, sz);
        if (site == null || !site.Contains(gx, gz)) return null;
        var lay = site.Layout;
        int w = lay.Width;
        var (cx0, cz0) = site.CellOf(sx, sz);
        var (cx1, cz1) = site.CellOf(gx, gz);
        if (!lay.IsFloor(cx0, cz0) || !lay.IsFloor(cx1, cz1))
        {
            // The goal in the rock: the nearest floor cell (within 3 cells).
            if (!lay.IsFloor(cx0, cz0)) return null;
            int best = int.MaxValue;
            for (int dz = -3; dz <= 3; dz++)
            for (int dx = -3; dx <= 3; dx++)
                if (lay.IsFloor(cx1 + dx, cz1 + dz) && dx * dx + dz * dz < best)
                {
                    best = dx * dx + dz * dz;
                    (gx, gz) = site.World(cx1 + dx + 0.5, cz1 + dz + 0.5);
                }
            if (best == int.MaxValue) return null;
            (cx1, cz1) = site.CellOf(gx, gz);
        }
        var pillars = site.Shape.Pillars;
        bool NearPillar(int cx, int cz)
        {
            var (x, z) = site.World(cx + 0.5, cz + 0.5);
            foreach (var (px, pz, pr) in pillars)
            {
                double dx = x - (site.OriginX + px), dz = z - (site.OriginZ + pz), m = pr + clear + 0.2;
                if (dx * dx + dz * dz < m * m) return true;
            }
            return false;
        }
        int start = cz0 * w + cx0, goal = cz1 * w + cx1;
        var parent = new int[w * lay.Depth];
        Array.Fill(parent, -2);
        parent[start] = -1;
        var q = new Queue<int>();
        q.Enqueue(start);
        while (q.Count > 0 && parent[goal] == -2)
        {
            int c = q.Dequeue(), cx = c % w, cz = c / w;
            foreach (var (dx, dz) in Steps)
            {
                int nx = cx + dx, nz = cz + dz, n = nz * w + nx;
                if (!lay.IsFloor(nx, nz) || parent[n] != -2) continue;
                if (n != goal && NearPillar(nx, nz)) continue;
                parent[n] = c;
                q.Enqueue(n);
            }
        }
        if (parent[goal] == -2) return null;
        var cells = new List<int>();
        for (int c = goal; c >= 0; c = parent[c]) cells.Add(c);
        cells.Reverse();
        var pts = new List<(double X, double Z)> { (sx, sz) };
        for (int i = 1; i < cells.Count - 1; i++) pts.Add(site.World(cells[i] % w + 0.5, cells[i] / w + 0.5));
        pts.Add((gx, gz));
        // String pulling: from each anchor straight to the farthest point it sees with the clearance.
        var route = new List<(double X, double Z)>();
        int anchor = 0;
        while (anchor < pts.Count - 1)
        {
            int next = anchor + 1;
            for (int j = pts.Count - 1; j > anchor + 1; j--)
                if (Clear(caves, pts[anchor], pts[j], clear, anchor == 0))
                {
                    next = j;
                    break;
                }
            route.Add(pts[next]);
            anchor = next;
        }
        return route;
    }

    static readonly (int X, int Z)[] Steps = { (1, 0), (-1, 0), (0, 1), (0, -1) };

    /// <summary>True if a circle of <paramref name="clear"/> passes from a to b (every 0.2 m) without touching rock; lenient near a start at a wall.</summary>
    static bool Clear(CaveWorld caves, (double X, double Z) a, (double X, double Z) b, double clear, bool lenientStart)
    {
        double len = Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Z - a.Z) * (b.Z - a.Z));
        int n = Math.Max(1, (int)Math.Ceiling(len / 0.2));
        for (int i = 1; i <= n; i++)
        {
            double t = (double)i / n;
            if (lenientStart && len * t < 0.6) continue;
            if (caves.WallAt(a.X + (b.X - a.X) * t, a.Z + (b.Z - a.Z) * t, clear)) return false;
        }
        return true;
    }
}
