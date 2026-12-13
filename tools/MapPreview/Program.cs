using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ModularSandbox.Game;
using ModularSandbox.World;

// Usage: MapPreview <outDir> [seed] [width] [height] [map]
//   writes overview_<map>_<seed>.bmp (whole world) and start_<map>_<seed>.bmp (4 km around the start).
//   map: continent (default), inland_sea, islands (src/Game/MapTypes.cs)
// Usage: MapPreview --check <map> [seeds=200] [size=10000]
//   0.40: many seeds: start, start land, land share, settlements, caves, times; one line per bad seed and a summary.
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
string data = FindData();
if (data != null)
{
    ItemDatabase.LoadFromJson(File.ReadAllText(Path.Combine(data, "items.json")));
    BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(data, "buildings.json")));
    CaveDatabase.LoadFromJson(File.ReadAllText(Path.Combine(data, "caves.json")));
    FactionDatabase.LoadFromJson(File.ReadAllText(Path.Combine(data, "factions.json")));
}
if (args.Length > 1 && args[0] == "--check")
{
    MapCheck.Run(MapTypes.Parse(args[1]), args.Length > 2 ? int.Parse(args[2]) : 200, args.Length > 3 ? int.Parse(args[3]) : 10000);
    return;
}

string outDir = args.Length > 0 ? args[0] : ".";
int seed = args.Length > 1 ? int.Parse(args[1]) : 4242;
int width = args.Length > 2 ? int.Parse(args[2]) : 25000;
int height = args.Length > 3 ? int.Parse(args[3]) : width;
var map = MapTypes.Parse(args.Length > 4 ? args[4] : null);
Directory.CreateDirectory(outDir);

var gen = new WorldGenerator(seed, width, height, map);
var sw = Stopwatch.StartNew();
var spawn = gen.FindSpawn();
Console.WriteLine($"{MapTypes.Key(map)} seed {seed}, {width}x{height}: spawn ({spawn.X}, {spawn.Z}) h={gen.TerrainHeight(spawn.X, spawn.Z):F1} in {sw.ElapsedMilliseconds} ms, {gen.Look(spawn.X, spawn.Z)}");
sw.Restart();
gen.Height(0, 0);
Console.WriteLine($"caves {gen.Caves.Open.Count()}, settlements {gen.Factions.Sites.Count} in {sw.ElapsedMilliseconds} ms; '{gen.BiomeName(spawn.X, spawn.Z)}'");
sw.Restart();
WorldPreview.Render(gen, 160);
Console.WriteLine($"preview 160 px: {sw.ElapsedMilliseconds} ms");

const int size = 1024;
double all = WorldPreview.MetresPerPixel(gen, size);
Save("overview", WorldPreview.Render(gen, size), (gen.MinX + gen.MaxX) / 2, (gen.MinZ + gen.MaxZ) / 2, all);
Save("start", WorldPreview.Render(gen, size, spawn.X, spawn.Z, 4.0), spawn.X, spawn.Z, 4.0);

void Save(string name, byte[] rgb, double cx, double cz, double mpp)
{
    void Mark(double x, double z, int r, byte cr, byte cg, byte cb)
    {
        int i = (int)((x - cx) / mpp + size / 2.0), j = (int)((z - cz) / mpp + size / 2.0);
        for (int dj = -r; dj <= r; dj++)
            for (int di = -r; di <= r; di++)
            {
                if (i + di < 0 || j + dj < 0 || i + di >= size || j + dj >= size) continue;
                int o = ((j + dj) * size + i + di) * 3;
                (rgb[o], rgb[o + 1], rgb[o + 2]) = (cr, cg, cb);
            }
    }
    foreach (var c in gen.Caves.Sites)
    {
        if (c.HasEntrance) Mark(c.EntranceX, c.EntranceZ, 3, 40, 20, 60);
        Mark(c.OriginX + c.SizeX / 2, c.OriginZ + c.SizeZ / 2, 3, 120, 120, 120);
    }
    foreach (var s in gen.Factions.Sites) Mark(s.X, s.Z, 4, 255, 200, 30);
    Mark(spawn.X, spawn.Z, 5, 255, 255, 255);
    Mark(spawn.X, spawn.Z, 3, 220, 20, 20);
    WriteBmp(Path.Combine(outDir, $"{name}_{MapTypes.Key(map)}_{seed}_{width}.bmp"), rgb);
}

static string FindData()
{
    for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        if (File.Exists(Path.Combine(dir.FullName, "data", "factions.json"))) return Path.Combine(dir.FullName, "data");
    return null;
}

static void WriteBmp(string path, byte[] rgb)
{
    const int row = size * 3; // 1024 px: no padding
    using var f = new BinaryWriter(File.Create(path));
    f.Write((byte)'B');
    f.Write((byte)'M');
    f.Write(54 + row * size);
    f.Write(0);
    f.Write(54);
    f.Write(40);
    f.Write(size);
    f.Write(size);
    f.Write((short)1);
    f.Write((short)24);
    f.Write(0);
    f.Write(row * size);
    f.Write(2835);
    f.Write(2835);
    f.Write(0);
    f.Write(0);
    var line = new byte[row];
    for (int y = size - 1; y >= 0; y--) // bottom-up
    {
        for (int x = 0; x < size; x++)
        {
            int o = (y * size + x) * 3;
            (line[x * 3], line[x * 3 + 1], line[x * 3 + 2]) = (rgb[o + 2], rgb[o + 1], rgb[o]);
        }
        f.Write(line);
    }
}

/// <summary>0.40: numbers over many seeds of one map type.</summary>
static class MapCheck
{
    sealed record Row(int Seed, double Land, double StartKm2, bool StartGood, WorldGenerator.StartLook Look, int Settlements, int SettlementsHome,
        int Caves, int CavesHome, int CaveRegions, double CaveShore, double SpawnMs, double RestMs, double SampleUs);

    public static void Run(MapType map, int seeds, int size)
    {
        var rows = new Row[seeds];
        Parallel.For(0, seeds, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i => rows[i] = One(map, 1000 + i * 7919, size));
        foreach (var r in rows.Where(r => !r.StartGood || r.Settlements == 0 || r.CavesHome == 0 || r.CaveRegions < 8).Take(40))
            Console.WriteLine($"  seed {r.Seed}: land {r.Land:P0}, start land {r.StartKm2:F2} km², good {r.StartGood}, {r.Look}, settlements {r.SettlementsHome}/{r.Settlements}, caves {r.CavesHome}/{r.Caves} of {r.CaveRegions}");
        string S(Func<Row, double> f, string fmt) => $"min {rows.Min(f).ToString(fmt)} median {rows.Select(f).OrderBy(v => v).ElementAt(seeds / 2).ToString(fmt)} max {rows.Max(f).ToString(fmt)}";
        Console.WriteLine($"{MapTypes.Key(map)} {size} m, {seeds} seeds: start good {rows.Count(r => r.StartGood)}");
        Console.WriteLine($"  land share {S(r => r.Land * 100, "F0")} %");
        Console.WriteLine($"  start land (within 3 km) {S(r => r.StartKm2, "F2")} km²; flat ground at the start {S(r => r.Look.Flat * 100, "F0")} %");
        Console.WriteLine($"  shore {S(r => Math.Min(r.Look.Shore, 999), "F0")} m, cliff {S(r => Math.Min(r.Look.Cliff, 999), "F0")} m, trees within 200 m {S(r => r.Look.Trees, "F0")}");
        Console.WriteLine($"  settlements {S(r => r.Settlements, "F0")} (none: {rows.Count(r => r.Settlements == 0)}), on foot reachable {S(r => r.SettlementsHome, "F0")} (none: {rows.Count(r => r.SettlementsHome == 0)})");
        Console.WriteLine($"  caves {S(r => r.Caves, "F0")}, within 600 m on foot {S(r => r.CavesHome, "F0")} (none: {rows.Count(r => r.CavesHome == 0)}), regions {S(r => r.CaveRegions, "F0")}; shore to a cave region {S(r => r.CaveShore, "F0")} m");
        Console.WriteLine($"  start search {S(r => r.SpawnMs, "F0")} ms, caves + settlements {S(r => r.RestMs, "F0")} ms, height sample {S(r => r.SampleUs, "F2")} us");
    }

    static Row One(MapType map, int seed, int size)
    {
        var gen = new WorldGenerator(seed, size, size, map);
        var sw = Stopwatch.StartNew();
        var (sx, sz) = gen.FindSpawn();
        double spawnMs = sw.Elapsed.TotalMilliseconds;
        sw.Restart();
        int caves = gen.Caves.Open.Count(), sites = gen.Factions.Sites.Count;
        double restMs = sw.Elapsed.TotalMilliseconds;
        // Land share of the world.
        int land = 0, all = 0;
        double step = size / 160.0;
        sw.Restart();
        for (double z = gen.MinZ + step / 2; z < gen.MaxZ; z += step)
            for (double x = gen.MinX + step / 2; x < gen.MaxX; x += step)
            {
                all++;
                if (gen.TerrainHeight(x, z) > 0f) land++;
            }
        double us = sw.Elapsed.TotalMilliseconds * 1000 / all;
        // The start's land mass within 3 km.
        const double cell = 40;
        var seen = new HashSet<(int, int)> { (0, 0) };
        var queue = new Queue<(int X, int Z)>();
        queue.Enqueue((0, 0));
        while (queue.Count > 0)
        {
            var c = queue.Dequeue();
            foreach (var (dx, dz) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
            {
                var n = (c.X + dx, c.Z + dz);
                if (Math.Abs(n.Item1) > 75 || Math.Abs(n.Item2) > 75 || seen.Contains(n)) continue;
                if (gen.TerrainHeight(sx + n.Item1 * cell, sz + n.Item2 * cell) <= LandReach.WadeHeight) continue;
                seen.Add(n);
                queue.Enqueue(n);
            }
        }
        var reach = new LandReach(gen.TerrainHeight);
        int homeSites = gen.Factions.Sites.Count(s => reach.Connected(sx, sz, s.X, s.Z));
        int homeCaves = gen.Caves.Open.Count(c => Math.Sqrt((c.EntranceX - sx) * (c.EntranceX - sx) + (c.EntranceZ - sz) * (c.EntranceZ - sz)) < 600
                                                  && reach.Connected(sx, sz, c.EntranceX, c.EntranceZ));
        // How far the cave instances lie from the next shore (they must not be seen from land).
        double shore = 9999;
        foreach (var c in gen.Caves.Sites)
            for (double r = 60; r < shore; r += 60)
            {
                int n = (int)(r * Math.Tau / 80) + 8;
                for (int k = 0; k < n; k++)
                {
                    double a = k * Math.Tau / n, x = c.OriginX + c.SizeX / 2 + Math.Cos(a) * r, z = c.OriginZ + c.SizeZ / 2 + Math.Sin(a) * r;
                    if (gen.InBounds(x, z) && gen.TerrainHeight(x, z) > 0.5f)
                    {
                        shore = r;
                        break;
                    }
                }
            }
        var look = gen.Look(sx, sz);
        return new Row(seed, (double)land / all, seen.Count * cell * cell / 1e6, look.Good, look, sites, homeSites, caves, homeCaves, gen.Caves.Sites.Count, shore, spawnMs, restMs, us);
    }
}
