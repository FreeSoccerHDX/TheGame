using System;
using System.Threading;

namespace ModularSandbox.World;

/// <summary>
/// 0.40: a small picture of a whole world for the "Neue Welt" dialog (and tools/MapPreview): the generated ground without
/// caves and settlements (their search would cost seconds), so it needs one height sample per pixel. Godot-free, runs on
/// a worker thread.
/// </summary>
public static class WorldPreview
{
    /// <summary>
    /// RGB8 pixels, row by row from north to south, of the whole world fitted into <paramref name="size"/> × size (worlds
    /// that are not square leave bars of open sea). Null when cancelled.
    /// </summary>
    public static byte[] Render(WorldGenerator gen, int size, CancellationToken token = default) =>
        Render(gen, size, (gen.MinX + gen.MaxX) * 0.5, (gen.MinZ + gen.MaxZ) * 0.5, MetresPerPixel(gen, size), token);

    /// <summary>Metres per pixel of the whole-world picture.</summary>
    public static double MetresPerPixel(WorldGenerator gen, int size) => Math.Max(gen.Width, gen.Depth) / (double)size;

    /// <summary>The same for a window of the world around (cx, cz).</summary>
    public static byte[] Render(WorldGenerator gen, int size, double cx, double cz, double mpp, CancellationToken token = default)
    {
        var px = new byte[size * size * 3];
        var above = new float[size]; // heights of the row north of the current one (hill shading)
        var row = new float[size];
        Span<float> w = stackalloc float[WorldGenerator.MaterialCount];
        for (int j = -1; j < size; j++)
        {
            if (token.IsCancellationRequested) return null;
            double z = cz + (j + 0.5 - size * 0.5) * mpp;
            for (int i = 0; i < size; i++)
            {
                double x = cx + (i + 0.5 - size * 0.5) * mpp;
                row[i] = gen.InBounds(x, z) ? gen.TerrainHeight(x, z) : -60f;
            }
            if (j >= 0)
                for (int i = 0; i < size; i++)
                {
                    double x = cx + (i + 0.5 - size * 0.5) * mpp;
                    float h = row[i], west = row[Math.Max(i - 1, 0)], north = above[i];
                    double r, g, b;
                    if (h < 0f)
                    {
                        double t = Math.Clamp(-h / 45.0, 0, 1);
                        (r, g, b) = (0.24 - 0.17 * t, 0.47 - 0.30 * t, 0.62 - 0.29 * t);
                    }
                    else
                    {
                        gen.Climate(x, z, h, out float temp, out float moist);
                        gen.Materials(x, z, h, 0f, temp, moist, w);
                        (r, g, b) = (0, 0, 0);
                        for (int k = 0; k < w.Length; k++)
                        {
                            var c = Palette(k);
                            r += c.R * w[k];
                            g += c.G * w[k];
                            b += c.B * w[k];
                        }
                        // Light from the north-west; the relief is scaled with the pixel so that large worlds show it too.
                        double rise = (h - Math.Max(west, 0f) + (h - Math.Max(north, 0f))) / Math.Max(12.0, Math.Sqrt(mpp) * 6.0);
                        double shade = Math.Clamp(1.0 + rise * 0.45, 0.62, 1.3);
                        (r, g, b) = (r * shade, g * shade, b * shade);
                    }
                    int o = (j * size + i) * 3;
                    px[o] = Byte(r);
                    px[o + 1] = Byte(g);
                    px[o + 2] = Byte(b);
                }
            (above, row) = (row, above);
        }
        return px;
    }

    /// <summary>A red dot with a white ring at a world position of the whole-world picture (the start).</summary>
    public static void Mark(byte[] rgb, int size, WorldGenerator gen, double x, double z)
    {
        double mpp = MetresPerPixel(gen, size);
        int ci = (int)((x - (gen.MinX + gen.MaxX) * 0.5) / mpp + size * 0.5), cj = (int)((z - (gen.MinZ + gen.MaxZ) * 0.5) / mpp + size * 0.5);
        for (int dj = -5; dj <= 5; dj++)
            for (int di = -5; di <= 5; di++)
            {
                int i = ci + di, j = cj + dj, d2 = di * di + dj * dj;
                if (i < 0 || j < 0 || i >= size || j >= size || d2 > 22) continue;
                int o = (j * size + i) * 3;
                (rgb[o], rgb[o + 1], rgb[o + 2]) = d2 <= 9 ? ((byte)214, (byte)38, (byte)30) : ((byte)255, (byte)255, (byte)255);
            }
    }

    static byte Byte(double v) => (byte)Math.Clamp((int)(v * 255 + 0.5), 0, 255);

    // The colours of the in-game map (src/UI/MapTerrain.cs).
    static (double R, double G, double B) Palette(int k) => k switch
    {
        WorldGenerator.Grass => (0.45, 0.60, 0.28),
        WorldGenerator.Forest => (0.24, 0.42, 0.19),
        WorldGenerator.DryGrass => (0.72, 0.66, 0.38),
        WorldGenerator.Sand => (0.87, 0.80, 0.57),
        WorldGenerator.Rock => (0.52, 0.50, 0.48),
        WorldGenerator.Snow => (0.94, 0.95, 0.97),
        WorldGenerator.Dirt => (0.54, 0.42, 0.28),
        _ => (0.56, 0.59, 0.48),
    };
}
