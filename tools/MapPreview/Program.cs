using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Gnomeworks.Game;
using Gnomeworks.World;

// Usage: MapPreview <outDir> [seed] [width] [height] [map] [bridges=1]
//   writes overview_<map>_<seed>.png (whole world) and start_<map>_<seed>.png (4 km around the start).
//   map: a key of src/Game/MapTypes.cs
// Usage: MapPreview --sheet <file.png> <maps, comma separated, or all> <size> <seeds, comma separated> [tile=480] [start]
//   one picture: a row per map type, a column per seed; "start" shows 3 km around the start instead of the whole world.
// Usage: MapPreview --check <map> [seeds=200] [size=10000] [bridges=1]
//   many seeds: start, start land, land share, settlements, caves, times; one line per bad seed and a summary.
// Usage: MapPreview --mines <map> [seeds=40] [size=10000] [share=0.12] [first seed=4242]
//   many seeds: how far the nearest mine places on foot are (any, iron, coal).
// Usage: MapPreview --shore <maps, comma separated, or all> [seeds=12] [size=10000]
//   how far from the start a harbour and a fisher's hut can stand (ShoreCheck.cs).
// --trade <map types or all> [seeds] [size]   how many settlements trading ships reach (TradeCheck.cs).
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
    MapCheck.Run(MapTypes.Parse(args[1]), args.Length > 2 ? int.Parse(args[2]) : 200, args.Length > 3 ? int.Parse(args[3]) : 10000, args.Length <= 4 || args[4] != "0");
    return;
}
if (args.Length > 1 && args[0] == "--mines")
{
    MineCheck.Run(MapTypes.Parse(args[1]), args.Length > 2 ? int.Parse(args[2]) : 40, args.Length > 3 ? int.Parse(args[3]) : 10000, args.Length > 4 ? double.Parse(args[4]) : 0.12, args.Length > 5 ? int.Parse(args[5]) : 4242);
    return;
}
if (args.Length > 1 && args[0] == "--trade")
{
    TradeCheck.Run(args[1] == "all" ? MapTypes.All : args[1].Split(',').Select(MapTypes.Parse).ToArray(), args.Length > 2 ? int.Parse(args[2]) : 12, args.Length > 3 ? int.Parse(args[3]) : 10000);
    return;
}
if (args.Length > 1 && args[0] == "--shore")
{
    ShoreCheck.Run(args[1] == "all" ? MapTypes.All : args[1].Split(',').Select(MapTypes.Parse).ToArray(), args.Length > 2 ? int.Parse(args[2]) : 12, args.Length > 3 ? int.Parse(args[3]) : 10000);
    return;
}
if (args.Length > 4 && args[0] == "--sheet")
{
    Sheet(args[1], args[2] == "all" ? MapTypes.All : args[2].Split(',').Select(MapTypes.Parse).ToArray(), int.Parse(args[3]),
        args[4].Split(',').Select(int.Parse).ToArray(), args.Length > 5 ? int.Parse(args[5]) : 480, args.Contains("start"));
    return;
}

string outDir = args.Length > 0 ? args[0] : ".";
int seed = args.Length > 1 ? int.Parse(args[1]) : 4242;
int width = args.Length > 2 ? int.Parse(args[2]) : 25000;
int height = args.Length > 3 ? int.Parse(args[3]) : width;
var map = MapTypes.Parse(args.Length > 4 ? args[4] : null);
Directory.CreateDirectory(outDir);

var gen = new WorldGenerator(seed, width, height, map, args.Length <= 5 || args[5] != "0");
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
    WritePng(Path.Combine(outDir, $"{name}_{MapTypes.Key(map)}_{seed}_{width}.png"), rgb, size, size);
}

static string FindData()
{
    for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        if (File.Exists(Path.Combine(dir.FullName, "data", "factions.json"))) return Path.Combine(dir.FullName, "data");
    return null;
}

static void Sheet(string file, MapType[] maps, int world, int[] seeds, int tile, bool start)
{
    int w = seeds.Length * tile, h = maps.Length * tile;
    var all = new byte[w * h * 3];
    Parallel.For(0, maps.Length * seeds.Length, new ParallelOptions { MaxDegreeOfParallelism = 6 }, n =>
    {
        int row = n / seeds.Length, col = n % seeds.Length;
        // Odd columns without land bridges, so that a sheet shows both.
        var gen = new WorldGenerator(seeds[col], world, world, maps[row], col % 2 == 0);
        var (x, z) = gen.FindSpawn();
        byte[] px;
        if (start) px = WorldPreview.Render(gen, tile, x, z, 3000.0 / tile);
        else WorldPreview.Mark(px = WorldPreview.Render(gen, tile), tile, gen, x, z);
        for (int j = 0; j < tile - 4; j++) Array.Copy(px, j * tile * 3, all, ((row * tile + j) * w + col * tile) * 3, (tile - 4) * 3);
    });
    WritePng(file, all, w, h);
}

static void WritePng(string path, byte[] rgb, int w, int h)
{
    using var f = File.Create(path);
    f.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
    void Chunk(string type, byte[] data)
    {
        var body = System.Text.Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
        uint crc = 0xFFFFFFFF;
        foreach (byte b in body)
        {
            crc ^= b;
            for (int k = 0; k < 8; k++) crc = (crc & 1) != 0 ? crc >> 1 ^ 0xEDB88320 : crc >> 1;
        }
        f.Write(Big(data.Length));
        f.Write(body);
        f.Write(Big((int)~crc));
    }
    byte[] Big(int v) => new[] { (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v };
    Chunk("IHDR", Big(w).Concat(Big(h)).Concat(new byte[] { 8, 2, 0, 0, 0 }).ToArray());
    using var raw = new MemoryStream();
    using (var z = new System.IO.Compression.ZLibStream(raw, System.IO.Compression.CompressionLevel.Fastest, true))
        for (int y = 0; y < h; y++)
        {
            z.WriteByte(0);
            z.Write(rgb, y * w * 3, w * 3);
        }
    Chunk("IDAT", raw.ToArray());
    Chunk("IEND", Array.Empty<byte>());
}

/// <summary>0.40: numbers over many seeds of one map type.</summary>
static class MapCheck
{
    sealed record Row(int Seed, double Land, double StartKm2, bool StartGood, WorldGenerator.StartLook Look, int Settlements, int SettlementsHome,
        int Caves, int CavesHome, int CaveRegions, double CaveShore, double SpawnMs, double RestMs, double SampleUs);

    public static void Run(MapType map, int seeds, int size, bool bridges)
    {
        var rows = new Row[seeds];
        Parallel.For(0, seeds, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i => rows[i] = One(map, 1000 + i * 7919, size, bridges));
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

    static Row One(MapType map, int seed, int size, bool bridges)
    {
        var gen = new WorldGenerator(seed, size, size, map, bridges);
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
