using System;
using System.Collections.Generic;
using System.Linq;

namespace Gnomeworks.Game;

// 0.16 room generator of the caves (roadmap stage 40). Deterministic for a seed: the same layout on the server
// and every client (nothing of it is sent). A grid of Width × Depth cells (CaveData.Cell metres each); floor
// cells are walkable, everything else is rock. The start room (with the exit) lies at the south edge, the
// boss room (big) at the north edge, the other rooms in between; rooms are joined by 2-cell corridors along a
// spanning tree of the room centres plus one extra loop, so every room is reachable.

/// <summary>A rectangular room of a cave layout (cells).</summary>
public readonly record struct CaveRoom(int X, int Z, int W, int D)
{
    public double CenterX => X + W * 0.5;
    public double CenterZ => Z + D * 0.5;
    public bool Overlaps(CaveRoom o, int gap) =>
        X - gap < o.X + o.W && o.X - gap < X + W && Z - gap < o.Z + o.D && o.Z - gap < Z + D;
}

/// <summary>A monster of a cave: index (saved in CaveState.Killed), kind, place (cells), room, boss or not.</summary>
public readonly record struct CaveSpawn(int Index, string Kind, double X, double Z, int Room, bool Boss);

/// <summary>A generated cave (cells). Coordinates: cell (cx, cz) covers [cx, cx+1) × [cz, cz+1).</summary>
public sealed class CaveLayout
{
    public int Width { get; init; }
    public int Depth { get; init; }
    public bool[] Floor { get; init; }
    public List<CaveRoom> Rooms { get; } = new();
    /// <summary>Room index of the entrance room (exit) and of the boss room.</summary>
    public int StartRoom { get; set; }
    public int BossRoom { get; set; }
    public List<CaveSpawn> Spawns { get; } = new();
    /// <summary>Exit, chest and torch positions (cells, fractional).</summary>
    public (double X, double Z) Exit { get; set; }
    public (double X, double Z) Chest { get; set; }
    public List<(double X, double Z)> Torches { get; } = new();

    public bool IsFloor(int cx, int cz) => cx >= 0 && cz >= 0 && cx < Width && cz < Depth && Floor[cz * Width + cx];

    public int FloorCount => Floor.Count(f => f);

    /// <summary>Steps (4-neighbour) from the cell of (x, z) to every floor cell; -1 = unreachable.</summary>
    public int[] Distances(double x, double z)
    {
        var dist = new int[Width * Depth];
        Array.Fill(dist, -1);
        int sx = (int)Math.Floor(x), sz = (int)Math.Floor(z);
        if (!IsFloor(sx, sz)) return dist;
        var q = new Queue<int>();
        dist[sz * Width + sx] = 0;
        q.Enqueue(sz * Width + sx);
        while (q.Count > 0)
        {
            int c = q.Dequeue(), cx = c % Width, cz = c / Width;
            void Try(int nx, int nz)
            {
                if (!IsFloor(nx, nz) || dist[nz * Width + nx] >= 0) return;
                dist[nz * Width + nx] = dist[c] + 1;
                q.Enqueue(nz * Width + nx);
            }
            Try(cx + 1, cz);
            Try(cx - 1, cz);
            Try(cx, cz + 1);
            Try(cx, cz - 1);
        }
        return dist;
    }

    /// <summary>True if every floor cell can be reached from the exit.</summary>
    public bool Connected()
    {
        var d = Distances(Exit.X, Exit.Z);
        for (int i = 0; i < Floor.Length; i++)
            if (Floor[i] && d[i] < 0) return false;
        return true;
    }
}

/// <summary>The room generator.</summary>
public static class CaveGenerator
{
    /// <summary>A layout for a seed with the numbers of <paramref name="data"/> (CaveDatabase.Data when null).</summary>
    public static CaveLayout Generate(int seed, CaveData data = null, CaveThemeDef theme = null)
    {
        data ??= CaveDatabase.Data;
        int w = Math.Max(16, data.Width), d = Math.Max(16, data.Depth);
        var rng = new Random(unchecked(seed * 7919 + 1013));
        var layout = new CaveLayout { Width = w, Depth = d, Floor = new bool[w * d] };
        int rmin = Math.Max(3, data.RoomMin), rmax = Math.Max(rmin, data.RoomMax);

        // Start room at the south edge, boss room (larger) at the north edge.
        int sw = 5, sd = 5;
        var start = new CaveRoom(w / 2 - sw / 2 + rng.Next(-w / 6, w / 6 + 1), d - sd - 1, sw, sd);
        int bw = Math.Min(w - 2, Math.Max(rmax + 1, 9)), bd = Math.Min(d / 3, Math.Max(rmax, 8));
        var boss = new CaveRoom(Math.Clamp(w / 2 - bw / 2 + rng.Next(-w / 5, w / 5 + 1), 1, w - bw - 1), 1, bw, bd);
        layout.Rooms.Add(start);
        layout.Rooms.Add(boss);
        int want = rng.Next(Math.Max(3, data.RoomsMin), Math.Max(data.RoomsMin, data.RoomsMax) + 1);
        for (int attempt = 0; attempt < 400 && layout.Rooms.Count < want; attempt++)
        {
            int rw = rng.Next(rmin, rmax + 1), rd = rng.Next(rmin, rmax + 1);
            var r = new CaveRoom(rng.Next(1, w - rw - 1), rng.Next(1, d - rd - 1), rw, rd);
            if (layout.Rooms.Any(o => o.Overlaps(r, 2))) continue;
            layout.Rooms.Add(r);
        }
        layout.StartRoom = 0;
        layout.BossRoom = 1;
        foreach (var r in layout.Rooms) Carve(layout, r.X, r.Z, r.W, r.D);

        // Spanning tree of the room centres (Prim), then one extra link for a loop.
        var linked = new HashSet<int> { 0 };
        var links = new List<(int A, int B)>();
        while (linked.Count < layout.Rooms.Count)
        {
            double best = double.MaxValue;
            (int A, int B) pick = (0, 0);
            foreach (int a in linked)
                for (int b = 0; b < layout.Rooms.Count; b++)
                {
                    if (linked.Contains(b)) continue;
                    // The boss room hangs off the tree as a leaf (linked last, below): the way leads through the cave.
                    if ((a == 1 || b == 1) && layout.Rooms.Count > 2) continue;
                    double dd = Dist(layout.Rooms[a], layout.Rooms[b]);
                    if (dd < best)
                    {
                        best = dd;
                        pick = (a, b);
                    }
                }
            if (best == double.MaxValue)
            {
                if (linked.Count == layout.Rooms.Count - 1 && !linked.Contains(1)) pick = (DeepestRoom(layout, links), 1);
                else pick = (linked.First(), Enumerable.Range(0, layout.Rooms.Count).First(i => !linked.Contains(i)));
            }
            linked.Add(pick.B);
            links.Add(pick);
        }
        if (layout.Rooms.Count > 4)
        {
            int a = 2 + rng.Next(layout.Rooms.Count - 2), b = 2 + rng.Next(layout.Rooms.Count - 2);
            if (a != b && !links.Contains((a, b)) && !links.Contains((b, a))) links.Add((a, b));
        }
        foreach (var (a, b) in links) Corridor(layout, layout.Rooms[a], layout.Rooms[b], rng.Next(2) == 0);

        var s0 = layout.Rooms[0];
        layout.Exit = (s0.CenterX, s0.Z + s0.D - 1.0);
        var br = layout.Rooms[1];
        layout.Chest = (br.CenterX, br.Z + 1.0);

        // Monsters: ordinary rooms by depth (steps from the exit), the boss and its guards in the boss room.
        var dist = layout.Distances(layout.Exit.X, layout.Exit.Z);
        int maxD = Math.Max(1, dist.Max());
        int index = 0;
        for (int i = 2; i < layout.Rooms.Count; i++)
        {
            var r = layout.Rooms[i];
            int dc = dist[(int)r.CenterZ * w + (int)r.CenterX];
            float depth = dc < 0 ? 0.5f : (float)dc / maxD;
            int n = rng.Next(Math.Max(0, data.PerRoomMin), Math.Max(data.PerRoomMin, data.PerRoomMax) + 1);
            for (int k = 0; k < n; k++)
            {
                string kind = PickKind(data, theme, depth, rng);
                if (kind == null) continue;
                layout.Spawns.Add(new CaveSpawn(index++, kind, r.X + 1 + rng.NextDouble() * Math.Max(0.5, r.W - 2), r.Z + 1 + rng.NextDouble() * Math.Max(0.5, r.D - 2), i, false));
            }
        }
        var bossDef = data.Boss ?? new CaveBossDef();
        layout.Spawns.Add(new CaveSpawn(index++, CaveThemes.BossKind(data, theme), br.CenterX, br.CenterZ + 0.5, 1, true));
        int g = 0;
        foreach (string guard in theme?.Guards ?? bossDef.Guards ?? new List<string>())
        {
            if (string.IsNullOrEmpty(guard)) continue;
            double gx = br.X + 1.5 + (g % 2 == 0 ? 0 : br.W - 3), gz = br.Z + br.D - 1.5;
            layout.Spawns.Add(new CaveSpawn(index++, guard, gx, gz, 1, false));
            g++;
        }

        // Torches: two opposite inner corners of every room, four in the boss room, one at the exit.
        for (int i = 0; i < layout.Rooms.Count; i++)
        {
            var r = layout.Rooms[i];
            bool flip = rng.Next(2) == 0;
            layout.Torches.Add(flip ? (r.X + 0.5, r.Z + 0.5) : (r.X + r.W - 0.5, r.Z + 0.5));
            layout.Torches.Add(flip ? (r.X + r.W - 0.5, r.Z + r.D - 0.5) : (r.X + 0.5, r.Z + r.D - 0.5));
            if (i == 1)
            {
                layout.Torches.Add(flip ? (r.X + r.W - 0.5, r.Z + 0.5) : (r.X + 0.5, r.Z + 0.5));
                layout.Torches.Add(flip ? (r.X + 0.5, r.Z + r.D - 0.5) : (r.X + r.W - 0.5, r.Z + r.D - 0.5));
            }
        }
        return layout;
    }

    /// <summary>
    /// 0.45: the additional monsters of a cave of a higher level, in the ordinary rooms (indices after the layout's own).
    /// Deterministic for the seed; apart from CaveLayout.Spawns, so the cave's shape does not depend on its level.
    /// </summary>
    public static List<CaveSpawn> ExtraSpawns(CaveLayout layout, int seed, int count, CaveData data = null, CaveThemeDef theme = null)
    {
        var list = new List<CaveSpawn>();
        data ??= CaveDatabase.Data;
        if (count <= 0 || layout.Rooms.Count <= 2) return list;
        var rng = new Random(unchecked(seed * 6007 + 45));
        for (int k = 0; k < count; k++)
        {
            int i = 2 + rng.Next(layout.Rooms.Count - 2);
            var r = layout.Rooms[i];
            if (PickKind(data, theme, 1f, rng) is { } kind)
                list.Add(new CaveSpawn(layout.Spawns.Count + list.Count, kind, r.X + 1 + rng.NextDouble() * Math.Max(0.5, r.W - 2), r.Z + 1 + rng.NextDouble() * Math.Max(0.5, r.D - 2), i, false));
        }
        return list;
    }

    /// <summary>The room farthest from the start room along the links so far (the boss room hangs off it).</summary>
    static int DeepestRoom(CaveLayout l, List<(int A, int B)> links)
    {
        var depth = new Dictionary<int, double> { [0] = 0 };
        var q = new Queue<int>();
        q.Enqueue(0);
        while (q.Count > 0)
        {
            int r = q.Dequeue();
            foreach (var (a, b) in links)
            {
                int o = a == r ? b : b == r ? a : -1;
                if (o < 0 || depth.ContainsKey(o)) continue;
                depth[o] = depth[r] + Dist(l.Rooms[r], l.Rooms[o]);
                q.Enqueue(o);
            }
        }
        // Deep, but not on the far side of the grid from the boss room: depth minus half the way over.
        return depth.Keys.Where(k => k != 1).OrderByDescending(k => depth[k] - 0.5 * Dist(l.Rooms[k], l.Rooms[1])).First();
    }

    static string PickKind(CaveData data, CaveThemeDef theme, float depth, Random rng)
    {
        var pool = (theme?.Enemies is { Count: > 0 } own ? own : data.Enemies ?? new List<CaveEnemyDef>()).Where(e => e != null && !string.IsNullOrEmpty(e.Kind) && e.Weight > 0 && depth + 1e-4f >= e.MinDepth).ToList();
        if (pool.Count == 0) return null;
        double total = pool.Sum(e => e.Weight), roll = rng.NextDouble() * total;
        foreach (var e in pool)
        {
            roll -= e.Weight;
            if (roll <= 0) return e.Kind;
        }
        return pool[^1].Kind;
    }

    static double Dist(CaveRoom a, CaveRoom b)
    {
        double dx = a.CenterX - b.CenterX, dz = a.CenterZ - b.CenterZ;
        return Math.Sqrt(dx * dx + dz * dz);
    }

    static void Carve(CaveLayout l, int x, int z, int w, int d)
    {
        for (int cz = Math.Max(1, z); cz < Math.Min(l.Depth - 1, z + d); cz++)
        for (int cx = Math.Max(1, x); cx < Math.Min(l.Width - 1, x + w); cx++)
            l.Floor[cz * l.Width + cx] = true;
    }

    /// <summary>An L-shaped corridor two cells wide between the room centres.</summary>
    static void Corridor(CaveLayout l, CaveRoom a, CaveRoom b, bool horizontalFirst)
    {
        int ax = (int)Math.Floor(a.CenterX), az = (int)Math.Floor(a.CenterZ);
        int bx = (int)Math.Floor(b.CenterX), bz = (int)Math.Floor(b.CenterZ);
        if (horizontalFirst)
        {
            Carve(l, Math.Min(ax, bx), az, Math.Abs(bx - ax) + 2, 2);
            Carve(l, bx, Math.Min(az, bz), 2, Math.Abs(bz - az) + 2);
        }
        else
        {
            Carve(l, ax, Math.Min(az, bz), 2, Math.Abs(bz - az) + 2);
            Carve(l, Math.Min(ax, bx), bz, Math.Abs(bx - ax) + 2, 2);
        }
    }
}
