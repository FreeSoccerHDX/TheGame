using System;
using System.Collections.Generic;

namespace Gnomeworks.Game;

/// <summary>0.38: kinds of cave decoration (CaveDecor).</summary>
public enum CaveDecoKind : byte
{
    Stalactite, Stalagmite, Pillar, Mushroom, GlowMushroom, Stone, Bone, Skull, Vine, Root, Web, Puddle, Moss, Crystal,
}

/// <summary>
/// 0.38: one piece of cave decoration (local metres of the cave region; Y = metres above the floor level: the floor point
/// for things on the floor, the ceiling point for things hanging down, the centre for webs). Size = radius or width,
/// Length = height or hanging length, Yaw/Tilt in radians.
/// </summary>
public readonly record struct CaveDeco(CaveDecoKind Kind, float X, float Y, float Z, float Size, float Yaw, float Tilt, float Length, byte Variant)
{
    /// <summary>Lowest point above the floor level (m).</summary>
    public float Bottom => Kind is CaveDecoKind.Stalactite or CaveDecoKind.Vine or CaveDecoKind.Root ? Y - Length
        : Kind == CaveDecoKind.Web ? Y - Size * 0.5f : Y;

    /// <summary>Stands or lies on the floor (the walking line stays free of these).</summary>
    public bool OnFloor => Bottom < CaveShape.BodyTop - 0.1f;
}

/// <summary>
/// 0.38: the decoration of a cave, purely visual and deterministic from the shape (CaveShape.cs): stalactites and
/// stalagmites, hanging vines and roots, spider webs in the room corners and where wall and ceiling meet, mushrooms (some
/// glowing), rubble and loose stones along the walls, a few bones and skulls, puddles in hollows, moss patches and glowing
/// crystals in the deep rooms. Spread by noise, denser near the walls; nothing low on the walking line (CaveShape.Path).
/// The big stalagmites (CaveShape.Pillars) are the only ones that block.
/// </summary>
public sealed class CaveDecor
{
    /// <summary>Things on the floor keep at least this far from the walking line (m).</summary>
    public const float PathClear = 1.25f;

    public List<CaveDeco> Items { get; } = new();
    public uint Hash { get; }

    public int Count(CaveDecoKind kind)
    {
        int n = 0;
        foreach (var d in Items)
            if (d.Kind == kind) n++;
        return n;
    }

    public CaveDecor(CaveShape shape)
    {
        var site = shape.Site;
        var lay = site.Layout;
        int seed = shape.Seed;
        var rng = new Random(unchecked(seed * 7 + 4711));
        var free = shape.KeepFree();
        Items.AddRange(shape.PillarDeco);
        // Depth of every cell (0 = exit .. 1 = deepest): crystals and bones in the deep parts.
        var dist = lay.Distances(lay.Exit.X, lay.Exit.Z);
        int maxD = 1;
        foreach (int d in dist) maxD = Math.Max(maxD, d);
        float Depth(float lx, float lz)
        {
            int cx = (int)MathF.Floor(lx / site.Cell) - site.Margin, cz = (int)MathF.Floor(lz / site.Cell) - site.Margin;
            if (!lay.IsFloor(cx, cz)) return 0.5f;
            return dist[cz * lay.Width + cx] / (float)maxD;
        }
        bool NearThing(float lx, float lz, float r)
        {
            foreach (var (fx, fz) in free)
                if ((fx - lx) * (fx - lx) + (fz - lz) * (fz - lz) < r * r) return true;
            return false;
        }
        bool NearPillar(float lx, float lz, float r)
        {
            foreach (var (px, pz, pr) in shape.Pillars)
            {
                double m = pr + r;
                if ((px - lx) * (px - lx) + (pz - lz) * (pz - lz) < m * m) return true;
            }
            return false;
        }
        float F(CaveDecoKind kind) => site.Theme?.DecorOf(kind) ?? 1f; // 0.49: a cave's theme has more or less of some things
        float fVine = F(CaveDecoKind.Vine), fMush = F(CaveDecoKind.Mushroom), fMoss = F(CaveDecoKind.Moss), fCrystal = F(CaveDecoKind.Crystal),
            fBone = F(CaveDecoKind.Bone), fPuddle = F(CaveDecoKind.Puddle), fWeb = F(CaveDecoKind.Web), fStal = F(CaveDecoKind.Stalactite);
        float Rnd() => (float)rng.NextDouble();

        // 1) A jittered grid over the floor and the rock just behind the edge.
        const float step = 0.7f;
        int gx = (int)(site.SizeX / step), gz = (int)(site.SizeZ / step);
        for (int k = 0; k < gz; k++)
        for (int i = 0; i < gx; i++)
        {
            float lx = (i + 0.15f + 0.7f * CaveNoise.Unit(i, k, seed + 101)) * step;
            float lz = (k + 0.15f + 0.7f * CaveNoise.Unit(i, k, seed + 102)) * step;
            float s = shape.S(lx, lz);
            if (s < -0.5f || s > 9f) continue;
            float roll = CaveNoise.Unit(i, k, seed + 103);
            float clump = CaveNoise.Noise2(lx * 0.16f, lz * 0.16f, seed + 104) * 0.5f + 0.5f; // 0..1, patches
            float near = 1f - CaveShape.Smooth(0.1f, 2.4f, s); // 1 at the wall
            float pathD = shape.PathDistance(lx, lz);
            bool floorFree = pathD >= PathClear && !NearThing(lx, lz, 1.1f) && !NearPillar(lx, lz, 0.4f);
            float ground = shape.Bump(lx, lz);
            float yaw = Rnd() * MathF.PI * 2f;
            float r2 = Rnd(), r3 = Rnd();

            // Ceiling things (above the floor cells and near the walls).
            if (s > 0.2f && roll < (0.05f + 0.1f * clump * (0.4f + near)) * fStal)
            {
                float c = shape.CeilingAt(lx, lz);
                if (c < CaveShape.Top - 0.5f)
                {
                    bool vine = r2 < (0.35f + 0.25f * near) * fVine;
                    if (vine)
                    {
                        // Vines and roots: long near the walls, high above the middle of the way.
                        float minTip = pathD < PathClear || s > 0.7f ? CaveShape.BodyTop + 0.1f : 2.3f;
                        float len = MathF.Min(0.6f + r3 * 2.2f, c - minTip);
                        if (len >= 0.4f)
                            Items.Add(new CaveDeco(r3 < 0.4f ? CaveDecoKind.Root : CaveDecoKind.Vine, lx, c + 0.15f, lz, 0.35f + 0.3f * Rnd(), yaw, 0f, len + 0.15f, (byte)rng.Next(4)));
                    }
                    else
                    {
                        float minTip = CaveShape.BodyTop + 0.1f;
                        float len = MathF.Min(0.25f + r3 * r3 * (c > 5f ? 1.9f : 0.9f), c - minTip);
                        if (len >= 0.2f)
                            Items.Add(new CaveDeco(CaveDecoKind.Stalactite, lx, c + 0.25f, lz, 0.06f + 0.06f * len + 0.05f * Rnd(), yaw, (Rnd() - 0.5f) * 0.12f, len + 0.25f, (byte)rng.Next(4)));
                    }
                }
            }
            if (!floorFree) continue;
            float roll2 = CaveNoise.Unit(i, k, seed + 105);

            // Rubble and loose stones: along the wall foot (they also fill the gap to the rock).
            if (s < 0.9f && roll2 < 0.55f * near + 0.05f)
            {
                int n = 1 + rng.Next(3);
                for (int q = 0; q < n; q++)
                {
                    float ox = (Rnd() - 0.5f) * 0.6f, oz = (Rnd() - 0.5f) * 0.6f;
                    float sz = (0.08f + 0.22f * Rnd() * Rnd()) * (s < 0.3f ? 1.5f : 1f);
                    Items.Add(new CaveDeco(CaveDecoKind.Stone, lx + ox, shape.Bump(lx + ox, lz + oz), lz + oz, sz, Rnd() * 6.283f, Rnd() * 0.8f, sz * (0.5f + 0.4f * Rnd()), (byte)rng.Next(4)));
                }
                continue;
            }
            if (s < 0f) continue;
            // Small stalagmites near the walls.
            if (s < 1.3f && roll2 < 0.62f && roll2 >= 0.55f * near + 0.05f && clump > 0.45f)
            {
                float h = 0.25f + 0.9f * Rnd() * Rnd();
                Items.Add(new CaveDeco(CaveDecoKind.Stalagmite, lx, ground - 0.05f, lz, 0.08f + 0.08f * h + 0.04f * Rnd(), yaw, (Rnd() - 0.5f) * 0.1f, h, (byte)rng.Next(4)));
                continue;
            }
            float roll3 = CaveNoise.Unit(i, k, seed + 106);
            // Mushrooms in clumps near the walls; about a third glow faintly.
            if (s < 1.6f && clump > 0.55f && roll3 < 0.22f * fMush)
            {
                bool glow = CaveNoise.Noise2(lx * 0.09f, lz * 0.09f, seed + 107) > 0.15f;
                int n = 2 + rng.Next(4);
                for (int q = 0; q < n; q++)
                {
                    float ox = (Rnd() - 0.5f) * 0.5f, oz = (Rnd() - 0.5f) * 0.5f;
                    float h = 0.06f + 0.16f * Rnd();
                    Items.Add(new CaveDeco(glow ? CaveDecoKind.GlowMushroom : CaveDecoKind.Mushroom, lx + ox, shape.Bump(lx + ox, lz + oz), lz + oz, h * (0.5f + 0.4f * Rnd()), Rnd() * 6.283f, (Rnd() - 0.5f) * 0.4f, h, (byte)rng.Next(4)));
                }
                continue;
            }
            // Moss patches.
            if (s < 2.2f && roll3 >= 0.22f && roll3 < 0.22f + 0.2f * clump * near * fMoss)
            {
                Items.Add(new CaveDeco(CaveDecoKind.Moss, lx, ground + 0.012f, lz, 0.35f + 0.5f * Rnd(), yaw, 0f, 0.02f, (byte)rng.Next(4)));
                continue;
            }
            float depth = Depth(lx, lz);
            // Crystals near the walls of the deep rooms.
            if (s < (fCrystal > 1f ? 1.5f : 0.7f) && depth > (fCrystal > 1f ? 0f : 0.45f) && roll3 > 1f - (0.07f + 0.08f * clump) * fCrystal)
            {
                int n = 3 + rng.Next(4);
                float hue = Rnd();
                for (int q = 0; q < n; q++)
                {
                    float ox = (Rnd() - 0.5f) * 0.45f, oz = (Rnd() - 0.5f) * 0.45f;
                    float h = 0.2f + 0.55f * Rnd();
                    Items.Add(new CaveDeco(CaveDecoKind.Crystal, lx + ox, shape.Bump(lx + ox, lz + oz) - 0.05f, lz + oz, 0.05f + 0.05f * Rnd(), Rnd() * 6.283f, (Rnd() - 0.5f) * 0.9f, h, (byte)(hue < 0.5f ? 0 : 1)));
                }
                continue;
            }
            // Bones and skulls (rare, more in the deep parts).
            if (s > 0.4f && roll3 > 1f - (0.015f + 0.02f * depth) * fBone)
            {
                int n = 1 + rng.Next(3);
                for (int q = 0; q < n; q++)
                {
                    float ox = (Rnd() - 0.5f) * 0.7f, oz = (Rnd() - 0.5f) * 0.7f;
                    Items.Add(new CaveDeco(CaveDecoKind.Bone, lx + ox, shape.Bump(lx + ox, lz + oz) + 0.03f, lz + oz, 0.025f + 0.01f * Rnd(), Rnd() * 6.283f, 0f, 0.3f + 0.25f * Rnd(), (byte)rng.Next(4)));
                }
                if (Rnd() < 0.6f) Items.Add(new CaveDeco(CaveDecoKind.Skull, lx, ground + 0.08f, lz, 0.1f, Rnd() * 6.283f, (Rnd() - 0.5f) * 0.6f, 0.12f, 0));
                continue;
            }
            // Puddles in the hollows of the floor.
            if (s > 0.6f && ground < -0.04f && roll3 > 0.6f && roll3 < 0.6f + 0.04f * fPuddle)
            {
                Items.Add(new CaveDeco(CaveDecoKind.Puddle, lx, ground + 0.015f, lz, 0.4f + 0.6f * Rnd(), yaw, 0f, 0.01f, (byte)rng.Next(4)));
            }
        }

        // 2) Spider webs: in the inner corners of the rooms (between two walls and the ceiling) and along low ceilings.
        for (int cz = 0; cz < lay.Depth; cz++)
        for (int cx = 0; cx < lay.Width; cx++)
        {
            if (!lay.IsFloor(cx, cz)) continue;
            foreach (var (dx, dz) in Corners)
            {
                if (lay.IsFloor(cx + dx, cz) || lay.IsFloor(cx, cz + dz)) continue;
                if (CaveNoise.Unit(cx * 2 + dx, cz * 2 + dz, seed + 120) > 0.55f * fWeb) continue;
                // The corner point and 0.5 m diagonally into the floor.
                float px = (cx + site.Margin + (dx > 0 ? 1 : 0)) * site.Cell, pz = (cz + site.Margin + (dz > 0 ? 1 : 0)) * site.Cell;
                float lx = px - dx * 0.55f, lz = pz - dz * 0.55f;
                if (shape.PathDistance(lx, lz) < 1.0f) continue;
                float c = shape.CeilingAt(lx, lz);
                float y = MathF.Min(c - 0.4f, 3.3f + 0.4f * Rnd());
                if (y < 2.4f) continue;
                float size = 1.3f + 0.6f * Rnd();
                // Facing diagonally out of the corner, leaning a little.
                float yaw = MathF.Atan2(-dx, -dz);
                Items.Add(new CaveDeco(CaveDecoKind.Web, lx, y, lz, size, yaw, 0.35f + 0.25f * Rnd(), 0f, (byte)rng.Next(4)));
            }
            // Along a wall under a low ceiling: a web spanning from the wall to the ceiling.
            foreach (var (dx, dz) in Sides)
            {
                if (lay.IsFloor(cx + dx, cz + dz)) continue;
                if (CaveNoise.Unit(cx * 4 + dx + 1, cz * 4 + dz + 1, seed + 121) > 0.1f * fWeb) continue;
                float t = 0.2f + 0.6f * Rnd();
                float ex = (cx + site.Margin + (dx > 0 ? 1 : dx < 0 ? 0 : t)) * site.Cell, ez = (cz + site.Margin + (dz > 0 ? 1 : dz < 0 ? 0 : t)) * site.Cell;
                float lx = ex - dx * 0.4f, lz = ez - dz * 0.4f;
                float c = shape.CeilingAt(lx, lz);
                if (c > 5f || c - 0.45f < 2.6f) continue;
                if (shape.PathDistance(lx, lz) < 0.9f && c - 0.9f < CaveShape.BodyTop) continue;
                float yaw = MathF.Atan2(-dx, -dz);
                Items.Add(new CaveDeco(CaveDecoKind.Web, lx, c - 0.45f, lz, 0.9f + 0.5f * Rnd(), yaw, 0.9f, 0f, (byte)rng.Next(4)));
            }
        }

        // The jitter of clumps may bring a piece closer to the walking line than its spot was: drop those.
        Items.RemoveAll(d => d.OnFloor && d.Kind != CaveDecoKind.Pillar && shape.PathDistance(d.X, d.Z) < PathClear - 0.3f);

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
        foreach (var d in Items)
        {
            Mix((int)d.Kind);
            Mix((int)MathF.Round(d.X * 100f));
            Mix((int)MathF.Round(d.Y * 100f));
            Mix((int)MathF.Round(d.Z * 100f));
            Mix((int)MathF.Round(d.Length * 100f));
        }
        Hash = hash;
    }

    static readonly (int X, int Z)[] Corners = { (-1, -1), (1, -1), (-1, 1), (1, 1) };
    static readonly (int X, int Z)[] Sides = { (-1, 0), (1, 0), (0, -1), (0, 1) };
}
