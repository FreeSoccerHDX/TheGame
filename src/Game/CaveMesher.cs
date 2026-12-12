using System;
using System.Collections.Generic;

namespace ModularSandbox.Game;

/// <summary>0.38: one piece of a cave's rock mesh (a 16 m chunk, walls or ceiling); local coordinates (CaveShape), y above the floor level.</summary>
public sealed class CaveMeshPart
{
    public int ChunkX { get; init; }
    public int ChunkZ { get; init; }
    /// <summary>True for the faces looking down (hidden for the strategy camera, CaveView.Ceiling).</summary>
    public bool Ceiling { get; init; }
    public List<float> Positions { get; } = new();
    public List<float> Normals { get; } = new();
    public List<float> Colors { get; } = new();
    /// <summary>Triangles, counter-clockwise seen from the open side (the front).</summary>
    public List<int> Indices { get; } = new();
    public int Triangles => Indices.Count / 3;
}

/// <summary>0.38: the rock mesh of a cave (walls and ceiling) and its hash (same in every process: MP check).</summary>
public sealed class CaveMeshData
{
    public List<CaveMeshPart> Parts { get; } = new();
    public uint Hash { get; set; }
    public int Triangles { get; set; }
    public int Vertices { get; set; }
}

/// <summary>
/// 0.38: builds the rock of a cave from <see cref="CaveShape.Density"/> with surface nets on the CaveShape.Res grid
/// (one vertex per grid cube the surface passes, a quad per crossed grid edge; smooth normals from the density gradient,
/// colours with rock variation, damp floor edges and an occlusion term from the density). Built once per cave (CaveView
/// runs it on a worker thread); deterministic. Columns deep in the rock are skipped.
/// </summary>
public static class CaveMesher
{
    public const float ChunkSize = 16f;

    public static CaveMeshData Build(CaveShape shape)
    {
        const float res = CaveShape.Res;
        var site = shape.Site;
        // Grid over the floor cells and 3 m around them.
        var lay = site.Layout;
        int minCx = lay.Width, minCz = lay.Depth, maxCx = -1, maxCz = -1;
        for (int cz = 0; cz < lay.Depth; cz++)
        for (int cx = 0; cx < lay.Width; cx++)
            if (lay.IsFloor(cx, cz))
            {
                minCx = Math.Min(minCx, cx);
                maxCx = Math.Max(maxCx, cx);
                minCz = Math.Min(minCz, cz);
                maxCz = Math.Max(maxCz, cz);
            }
        var data = new CaveMeshData();
        if (maxCx < 0) return data;
        float x0 = MathF.Max(0f, (minCx + site.Margin) * site.Cell - 3f), z0 = MathF.Max(0f, (minCz + site.Margin) * site.Cell - 3f);
        float x1 = MathF.Min((float)site.SizeX, (maxCx + 1 + site.Margin) * site.Cell + 3f), z1 = MathF.Min((float)site.SizeZ, (maxCz + 1 + site.Margin) * site.Cell + 3f);
        int nx = (int)MathF.Ceiling((x1 - x0) / res) + 1, nz = (int)MathF.Ceiling((z1 - z0) / res) + 1;
        int ny = (int)MathF.Ceiling((CaveShape.Top - CaveShape.Bottom) / res) + 1;
        float Px(int i) => x0 + i * res;
        float Py(int j) => CaveShape.Bottom + j * res;
        float Pz(int k) => z0 + k * res;
        // Density at the nodes (index: (k * nx + i) * ny + j).
        var f = new float[nx * ny * nz];
        for (int k = 0; k < nz; k++)
        for (int i = 0; i < nx; i++)
        {
            int col = (k * nx + i) * ny;
            float lx = Px(i), lz = Pz(k);
            float s = shape.S(lx, lz);
            float ddx = lx - shape.ExitX, ddz = lz - shape.ExitZ;
            if (s < -3.2f && ddx * ddx + ddz * ddz > 16f)
            {
                for (int j = 0; j < ny; j++) f[col + j] = -1f;
                continue;
            }
            for (int j = 0; j < ny; j++) f[col + j] = shape.Density(lx, Py(j), lz);
        }
        int N(int i, int j, int k) => (k * nx + i) * ny + j;
        // One vertex per cube with a sign change.
        var vert = new int[(nx - 1) * (ny - 1) * (nz - 1)];
        Array.Fill(vert, -1);
        var vx = new List<float>();
        int C(int i, int j, int k) => (k * (nx - 1) + i) * (ny - 1) + j;
        Span<float> corner = stackalloc float[8];
        for (int k = 0; k < nz - 1; k++)
        for (int i = 0; i < nx - 1; i++)
        for (int j = 0; j < ny - 1; j++)
        {
            int mask = 0;
            for (int c = 0; c < 8; c++)
            {
                corner[c] = f[N(i + (c & 1), j + ((c >> 1) & 1), k + ((c >> 2) & 1))];
                if (corner[c] > 0f) mask |= 1 << c;
            }
            if (mask == 0 || mask == 255) continue;
            float sx = 0f, sy = 0f, sz = 0f;
            int n = 0;
            foreach (var (a, b) in Edges)
            {
                float fa = corner[a], fb = corner[b];
                if ((fa > 0f) == (fb > 0f)) continue;
                float t = fa / (fa - fb);
                sx += (a & 1) + (((b & 1) - (a & 1)) * t);
                sy += ((a >> 1) & 1) + ((((b >> 1) & 1) - ((a >> 1) & 1)) * t);
                sz += ((a >> 2) & 1) + ((((b >> 2) & 1) - ((a >> 2) & 1)) * t);
                n++;
            }
            vert[C(i, j, k)] = vx.Count / 3;
            vx.Add(Px(i) + sx / n * res);
            vx.Add(Py(j) + sy / n * res);
            vx.Add(Pz(k) + sz / n * res);
        }
        int count = vx.Count / 3;
        // Normals and colours per vertex.
        var nrm = new float[count * 3];
        var col3 = new float[count * 3];
        for (int v = 0; v < count; v++)
        {
            float px = vx[v * 3], py = vx[v * 3 + 1], pz = vx[v * 3 + 2];
            var (gx, gy, gz) = shape.Normal(px, py, pz);
            nrm[v * 3] = gx;
            nrm[v * 3 + 1] = gy;
            nrm[v * 3 + 2] = gz;
            var (r, g, b) = RockColor(shape, px, py, pz, gx, gy, gz);
            col3[v * 3] = r;
            col3[v * 3 + 1] = g;
            col3[v * 3 + 2] = b;
        }
        // Quads around every crossed grid edge, sorted into chunk parts.
        var parts = new Dictionary<(int, int, bool), (CaveMeshPart Part, Dictionary<int, int> Map)>();
        var ordered = new List<(int, int, bool)>();
        void Quad(int a, int b, int c, int d, int axis, bool airLow)
        {
            if (a < 0 || b < 0 || c < 0 || d < 0) return;
            // Facing: towards the open side (the side of the grid edge with positive density).
            float ex = axis == 0 ? 1f : 0f, ey = axis == 1 ? 1f : 0f, ez = axis == 2 ? 1f : 0f;
            if (airLow)
            {
                ex = -ex;
                ey = -ey;
                ez = -ez;
            }
            float ax = vx[b * 3] - vx[a * 3], ay = vx[b * 3 + 1] - vx[a * 3 + 1], az = vx[b * 3 + 2] - vx[a * 3 + 2];
            float bx = vx[c * 3] - vx[a * 3], by = vx[c * 3 + 1] - vx[a * 3 + 1], bz = vx[c * 3 + 2] - vx[a * 3 + 2];
            float cxp = ay * bz - az * by, cyp = az * bx - ax * bz, czp = ax * by - ay * bx;
            if (cxp * ex + cyp * ey + czp * ez < 0f)
            {
                (b, d) = (d, b);
            }
            float avgNy = (nrm[a * 3 + 1] + nrm[b * 3 + 1] + nrm[c * 3 + 1] + nrm[d * 3 + 1]) * 0.25f;
            bool ceiling = avgNy < -0.45f;
            float mx = (vx[a * 3] + vx[c * 3]) * 0.5f, mz = (vx[a * 3 + 2] + vx[c * 3 + 2]) * 0.5f;
            var key = ((int)MathF.Floor(mx / ChunkSize), (int)MathF.Floor(mz / ChunkSize), ceiling);
            if (!parts.TryGetValue(key, out var entry))
            {
                entry = (new CaveMeshPart { ChunkX = key.Item1, ChunkZ = key.Item2, Ceiling = ceiling }, new Dictionary<int, int>());
                parts[key] = entry;
                ordered.Add(key);
            }
            int Local(int v)
            {
                if (entry.Map.TryGetValue(v, out int li)) return li;
                li = entry.Part.Positions.Count / 3;
                entry.Map[v] = li;
                for (int q = 0; q < 3; q++)
                {
                    entry.Part.Positions.Add(vx[v * 3 + q]);
                    entry.Part.Normals.Add(nrm[v * 3 + q]);
                    entry.Part.Colors.Add(col3[v * 3 + q]);
                }
                return li;
            }
            int la = Local(a), lb = Local(b), lc = Local(c), ld = Local(d);
            // Each triangle faces the side its vertex normals point to (folded quads at thin rock would show holes).
            void Tri(int ga, int gb, int gc, int ia, int ib, int ic)
            {
                float ux = vx[gb * 3] - vx[ga * 3], uy = vx[gb * 3 + 1] - vx[ga * 3 + 1], uz = vx[gb * 3 + 2] - vx[ga * 3 + 2];
                float wx = vx[gc * 3] - vx[ga * 3], wy = vx[gc * 3 + 1] - vx[ga * 3 + 1], wz = vx[gc * 3 + 2] - vx[ga * 3 + 2];
                float tx = uy * wz - uz * wy, ty = uz * wx - ux * wz, tz = ux * wy - uy * wx;
                float sx = nrm[ga * 3] + nrm[gb * 3] + nrm[gc * 3], sy = nrm[ga * 3 + 1] + nrm[gb * 3 + 1] + nrm[gc * 3 + 1], sz = nrm[ga * 3 + 2] + nrm[gb * 3 + 2] + nrm[gc * 3 + 2];
                entry.Part.Indices.Add(ia);
                if (tx * sx + ty * sy + tz * sz < 0f)
                {
                    entry.Part.Indices.Add(ic);
                    entry.Part.Indices.Add(ib);
                }
                else
                {
                    entry.Part.Indices.Add(ib);
                    entry.Part.Indices.Add(ic);
                }
            }
            Tri(a, b, c, la, lb, lc);
            Tri(a, c, d, la, lc, ld);
        }
        for (int k = 0; k < nz; k++)
        for (int i = 0; i < nx; i++)
        for (int j = 0; j < ny; j++)
        {
            float f0 = f[N(i, j, k)];
            bool air0 = f0 > 0f;
            // x edge (i, j, k) - (i + 1, j, k): cubes (i, j-1..j, k-1..k)
            if (i < nx - 1 && j >= 1 && j < ny - 1 && k >= 1 && k < nz - 1 && air0 != f[N(i + 1, j, k)] > 0f)
                Quad(vert[C(i, j - 1, k - 1)], vert[C(i, j, k - 1)], vert[C(i, j, k)], vert[C(i, j - 1, k)], 0, air0);
            // y edge: cubes (i-1..i, j, k-1..k)
            if (j < ny - 1 && i >= 1 && i < nx - 1 && k >= 1 && k < nz - 1 && air0 != f[N(i, j + 1, k)] > 0f)
                Quad(vert[C(i - 1, j, k - 1)], vert[C(i, j, k - 1)], vert[C(i, j, k)], vert[C(i - 1, j, k)], 1, air0);
            // z edge: cubes (i-1..i, j-1..j, k)
            if (k < nz - 1 && i >= 1 && i < nx - 1 && j >= 1 && j < ny - 1 && air0 != f[N(i, j, k + 1)] > 0f)
                Quad(vert[C(i - 1, j - 1, k)], vert[C(i, j - 1, k)], vert[C(i, j, k)], vert[C(i - 1, j, k)], 2, air0);
        }
        ordered.Sort();
        uint hash = 2166136261u;
        void Mix(int value)
        {
            unchecked
            {
                for (int q = 0; q < 4; q++)
                {
                    hash ^= (uint)(value >> (q * 8)) & 0xFF;
                    hash *= 16777619u;
                }
            }
        }
        foreach (var key in ordered)
        {
            var part = parts[key].Part;
            data.Parts.Add(part);
            data.Triangles += part.Triangles;
            data.Vertices += part.Positions.Count / 3;
            Mix(part.ChunkX);
            Mix(part.ChunkZ);
            Mix(part.Ceiling ? 1 : 0);
            foreach (float p in part.Positions) Mix((int)MathF.Round(p * 100f));
            foreach (int ix in part.Indices) Mix(ix);
        }
        data.Hash = hash;
        return data;
    }

    static readonly (int A, int B)[] Edges =
    {
        (0, 1), (2, 3), (4, 5), (6, 7), // x
        (0, 2), (1, 3), (4, 6), (5, 7), // y
        (0, 4), (1, 5), (2, 6), (3, 7), // z
    };

    /// <summary>Rock colour of a mesh vertex: grey-brown variation, layers, damp and mossy near the floor, darker in hollows.</summary>
    static (float R, float G, float B) RockColor(CaveShape shape, float x, float y, float z, float nx, float ny, float nz)
    {
        int seed = shape.Seed;
        float big = CaveNoise.Noise2(x * 0.08f, z * 0.08f, seed + 41) * 0.5f + 0.5f;
        float fine = 0.65f * CaveNoise.Noise3(x * 0.7f, y * 0.7f, z * 0.7f, seed + 42) + 0.35f * CaveNoise.Noise3(x * 1.9f, y * 1.9f, z * 1.9f, seed + 46);
        float band = MathF.Sin(y * 2.2f + CaveNoise.Noise2(x * 0.15f, z * 0.15f, seed + 43) * 3f);
        float r = 0.34f + 0.1f * big + 0.08f * fine + 0.025f * band;
        float g = 0.32f + 0.08f * big + 0.08f * fine + 0.02f * band;
        float b = 0.30f + 0.06f * big + 0.075f * fine + 0.012f * band;
        // Warmer, ochre streaks in some places.
        float ochre = CaveShape.Smooth(0.35f, 0.75f, CaveNoise.Noise3(x * 0.12f + 5f, y * 0.25f, z * 0.12f, seed + 44));
        r += 0.07f * ochre;
        g += 0.03f * ochre;
        // Damp and mossy at the foot of the walls.
        float damp = (1f - CaveShape.Smooth(0.2f, 1.4f, y)) * CaveShape.Smooth(0.1f, 0.6f, CaveNoise.Noise2(x * 0.3f, z * 0.3f, seed + 45));
        r = r * (1f - 0.35f * damp) + 0.2f * 0.35f * damp;
        g = g * (1f - 0.35f * damp) + 0.3f * 0.35f * damp;
        b = b * (1f - 0.35f * damp) + 0.16f * 0.35f * damp;
        // The ceiling a little darker (soot of the torches), hollows darker (occlusion from the density nearby).
        float ceiling = CaveShape.Smooth(-0.2f, -0.8f, ny);
        float open = shape.Density(x + nx * 0.7f, y + ny * 0.7f, z + nz * 0.7f);
        float ao = 0.5f + 0.5f * Math.Clamp(open / 0.6f, 0f, 1f);
        float k = ao * (1f - 0.18f * ceiling);
        return (Math.Clamp(r * k, 0f, 1f), Math.Clamp(g * k, 0f, 1f), Math.Clamp(b * k, 0f, 1f));
    }
}
