using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using ModularSandbox.World;

// Usage: MapPreview <outDir> [seed] [width] [height]
// Writes overview.bmp (whole world) and spawn.bmp (4 km around the spawn point).
string outDir = args.Length > 0 ? args[0] : ".";
int seed = args.Length > 1 ? int.Parse(args[1]) : 4242;
int width = args.Length > 2 ? int.Parse(args[2]) : 25000;
int height = args.Length > 3 ? int.Parse(args[3]) : width;
Directory.CreateDirectory(outDir);

var gen = new WorldGenerator(seed, width, height);
var sw = Stopwatch.StartNew();
var spawn = gen.FindSpawn();
Console.WriteLine($"seed {seed}, {width}x{height}: spawn ({spawn.X}, {spawn.Z}) h={gen.Height(spawn.X, spawn.Z):F1} '{gen.BiomeName(spawn.X, spawn.Z)}' in {sw.ElapsedMilliseconds} ms");

sw.Restart();
const int bench = 200_000;
float acc = 0;
for (int i = 0; i < bench; i++) acc += gen.Height(i * 3.7 - 5000, i * 1.3 - 2000);
Console.WriteLine($"Height(): {sw.Elapsed.TotalMilliseconds * 1000 / bench:F2} us/call (checksum {acc:F0})");

int size = 1024;
double scale = Math.Max(width, height) / (double)size;
Render(Path.Combine(outDir, "overview.bmp"), size, gen.MinX, gen.MinZ, scale, gen, spawn);
Render(Path.Combine(outDir, "spawn.bmp"), size, spawn.X - 2048, spawn.Z - 2048, 4.0, gen, spawn);

static void Render(string path, int size, double x0, double z0, double scale, WorldGenerator gen, (double X, double Z) spawn)
{
    var px = new byte[size * size * 3];
    int land = 0;
    Parallel.For(0, size, j =>
    {
        Span<float> w = stackalloc float[WorldGenerator.MaterialCount];
        for (int i = 0; i < size; i++)
        {
            double x = x0 + (i + 0.5) * scale, z = z0 + (j + 0.5) * scale;
            float h = gen.Height(x, z);
            float hx = gen.Height(x + scale, z), hz = gen.Height(x, z + scale);
            double nx = h - hx, ny = scale, nz = h - hz;
            double len = Math.Sqrt(nx * nx + ny * ny + nz * nz);
            double shade = Math.Clamp(0.55 + 0.6 * ((-nx * 0.5 + ny * 0.7 - nz * 0.5) / len), 0.3, 1.25);
            double r, g, b;
            if (!gen.InBounds(x, z)) { r = 0.05; g = 0.05; b = 0.08; shade = 1; }
            else if (h < 0)
            {
                double t = Math.Clamp(-h / 60.0, 0, 1);
                r = 0.25 - 0.2 * t; g = 0.6 - 0.4 * t; b = 0.68 - 0.32 * t; shade = 1;
            }
            else
            {
                System.Threading.Interlocked.Increment(ref land);
                float slope = (float)(1.0 - ny / len);
                gen.Climate(x, z, h, out float temp, out float moist);
                gen.Materials(x, z, h, slope, temp, moist, w);
                r = g = b = 0;
                for (int k = 0; k < WorldGenerator.MaterialCount; k++)
                {
                    var c = Palette(k);
                    r += c.r * w[k]; g += c.g * w[k]; b += c.b * w[k];
                }
                float trees = gen.TreeDensity(x, z, w, h, slope);
                r *= 1 - trees * 0.45; g *= 1 - trees * 0.3; b *= 1 - trees * 0.45;
            }
            int o = ((size - 1 - j) * size + i) * 3; // BMP rows are bottom-up; north (−Z) at the top
            px[o + 0] = ToByte(b * shade); px[o + 1] = ToByte(g * shade); px[o + 2] = ToByte(r * shade);
        }
    });
    // spawn marker
    int si = (int)((spawn.X - x0) / scale), sj = (int)((spawn.Z - z0) / scale);
    for (int d = -6; d <= 6; d++)
    {
        Plot(px, size, si + d, sj); Plot(px, size, si, sj + d);
    }
    WriteBmp(path, size, size, px);
    Console.WriteLine($"{Path.GetFileName(path)}: land {(double)land / (size * size):P0}");
}

static void Plot(byte[] px, int size, int i, int j)
{
    if (i < 0 || j < 0 || i >= size || j >= size) return;
    int o = ((size - 1 - j) * size + i) * 3;
    px[o] = 0; px[o + 1] = 0; px[o + 2] = 255;
}

static (double r, double g, double b) Palette(int k) => k switch
{
    WorldGenerator.Grass => (0.42, 0.62, 0.27),
    WorldGenerator.Forest => (0.25, 0.42, 0.20),
    WorldGenerator.DryGrass => (0.70, 0.66, 0.38),
    WorldGenerator.Sand => (0.86, 0.80, 0.60),
    WorldGenerator.Rock => (0.50, 0.49, 0.47),
    WorldGenerator.Snow => (0.94, 0.96, 0.98),
    WorldGenerator.Dirt => (0.48, 0.38, 0.27),
    _ => (0.55, 0.58, 0.48),
};

static byte ToByte(double v) => (byte)Math.Clamp((int)(v * 255), 0, 255);

static void WriteBmp(string path, int w, int h, byte[] bgr)
{
    int row = (w * 3 + 3) & ~3;
    using var f = new BinaryWriter(File.Create(path));
    f.Write((byte)'B'); f.Write((byte)'M');
    f.Write(54 + row * h); f.Write(0); f.Write(54);
    f.Write(40); f.Write(w); f.Write(h); f.Write((short)1); f.Write((short)24);
    f.Write(0); f.Write(row * h); f.Write(2835); f.Write(2835); f.Write(0); f.Write(0);
    var pad = new byte[row - w * 3];
    for (int y = 0; y < h; y++)
    {
        f.Write(bgr, y * w * 3, w * 3);
        f.Write(pad);
    }
}
