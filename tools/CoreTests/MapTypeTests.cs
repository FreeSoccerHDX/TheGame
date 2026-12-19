using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks.CoreTests;

/// <summary>
/// Map types: every type has a good start, land, water, rivers, mountains in the right places, settlements, caves and a sea at the world edge; the type travels to clients and servers; enemies only
/// start where they can walk to their target.
/// </summary>
public static class MapTypeTests
{
    public static void Register(Action<string, Action> add)
    {
        add("map types: keys, German names, missing and unknown = continent", Keys);
        add("map types: deterministic, each with its own terrain", Deterministic);
        add("map types: Mittelmeer: start at the coast, sea without islands in the middle, land all around", InlandSea);
        add("map types: every type has a good start and valid places for settlements and caves over several seeds", Starts);
        add("map types: Große Inseln are few and roomy, Kleine Inseln many, the start island takes a village", Islands);
        add("map types: Flussland: the land is connected on foot, fords at sensible distances, a pier crosses every river", Rivers);
        add("map types: Gebirgstäler: high plateaus to build on, reached on foot from the valleys", Plateaus);
        add("map types: Zwei and Vier Kontinente: separate without, joined with land bridges, direction by seed", Continents);
        add("map types: a harbour and a fisher's hut can stand at the shore near the start", Shores);
        add("map types: every size and shape: start on land, sea at the edge, caves far from every shore", Sizes);
        add("map types: plateaus and cliffs as on the continent", Levels);
        add("map types: client and server config get the type, missing fields = continent", Transport);
        add("map types: the preview shows land and sea and can be cancelled", Preview);
        add("land reach: channels, bays, islands, the nearest spot on the own land", Reach);
        add("land reach: a camp on another island sends a warband that lands on the village's island", WarbandOverSea);
        add("land reach: event enemies appear on the village's land, nobody on a tiny island", EventEnemies);
    }

    static void LoadData()
    {
        ItemDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "items.json")));
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        EnemyDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "enemies.json")));
        CaveDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "caves.json")));
        FactionDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "factions.json")));
        TechDatabase.LoadAgesFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "ages.json")));
        TechDatabase.LoadTechsFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "techs.json")));
        EventDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "events.json")));
    }

    static readonly int[] Seeds = { 991, 1982, 4242, 31337, 70001 };

    static void Keys()
    {
        Assert.Equal("continent,inland_sea,big_islands,small_islands,rivers,mountain_valleys,two_continents,four_continents", string.Join(",", MapTypes.All.Select(MapTypes.Key)), "keys (saved, never rename)");
        Assert.Equal("Kontinent,Mittelmeer,Große Inseln,Kleine Inseln,Flussland,Gebirgstäler,Zwei Kontinente,Vier Kontinente", string.Join(",", MapTypes.All.Select(MapTypes.Label)), "German names");
        foreach (var t in MapTypes.All)
        {
            Assert.Equal(t, MapTypes.Parse(MapTypes.Key(t)), "key parses");
            Assert.Equal(t, MapTypes.Parse(MapTypes.Label(t).ToUpperInvariant()), "German name parses");
            Assert.True(MapTypes.Description(t).Length is > 30 and < 160, $"{t}: short description");
        }
        Assert.Equal(MapType.Continent, MapTypes.Parse(null), "missing (older saves) = continent");
        Assert.Equal(MapType.Continent, MapTypes.Parse("atlantis"), "unknown = continent");
        Assert.True(MapTypes.TryParse("", out _) && !MapTypes.TryParse("atlantis", out _), "an unknown name is reported");
        Assert.Equal("TwoContinents,FourContinents", string.Join(",", MapTypes.All.Where(MapTypes.HasLandBridges)), "land bridges");
        Assert.Equal(MapType.Continent, new WorldGenerator(5, 4096, 4096).Map, "the generator's default");
    }

    /// <summary>FNV hash over the bits of heights (world and start), climate, spawn, settlements and caves.</summary>
    static ulong Hash(WorldGenerator g, int n = 40)
    {
        ulong a = 14695981039346656037UL;
        void Add(double v) => a = unchecked((a ^ (ulong)BitConverter.DoubleToInt64Bits(v)) * 1099511628211UL);
        var (x0, z0) = g.FindSpawn();
        Add(x0);
        Add(z0);
        foreach (var s in g.Factions.Sites)
        {
            Add(s.X);
            Add(s.Z);
        }
        foreach (var c in g.Caves.Sites)
        {
            Add(c.OriginX);
            Add(c.OriginZ);
            Add(c.EntranceX);
            Add(c.EntranceZ);
            Add(c.EntranceFacing);
        }
        for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++)
            {
                double x = g.MinX + (i + 0.37) * g.Width / n, z = g.MinZ + (j + 0.61) * g.Depth / n;
                float h = g.Height(x, z);
                Add(h);
                Add(g.Height(x0 + (i - n / 2) * 7.3, z0 + (j - n / 2) * 7.3));
                g.Biomes.Climate(x, z, out double t, out double m);
                Add(t);
                Add(m);
            }
        return a;
    }

    static void Deterministic()
    {
        LoadData();
        var all = new HashSet<ulong>();
        foreach (var t in MapTypes.All)
        {
            ulong a = Hash(new WorldGenerator(777, 10000, 10000, t), 24);
            // The second one is asked in another order (as on a client, where workers ask first).
            var other = new WorldGenerator(777, 10000, 10000, t);
            System.Threading.Tasks.Parallel.For(0, 200, i => other.Height(i * 13 - 900, i * 7 - 500));
            Assert.Equal(a, Hash(other, 24), $"{t}: the same world twice");
            Assert.True(all.Add(a), $"{t}: its own terrain");
        }
    }

    static void Shores()
    {
        LoadData();
        // "Gebirgstäler" lie inland: some of their starts have only small lakes near.
        var worlds = MapTypes.All.Where(t => t != MapType.MountainValleys).SelectMany(t => new[] { 4242, 64352, 111866 }.Select(s => (Map: t, Seed: s))).ToArray();
        System.Threading.Tasks.Parallel.ForEach(worlds, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 4 }, w =>
        {
            var r = ShoreCheck.One(w.Map, w.Seed, 25000);
            Assert.True(r.Harbour <= 600 && r.Fisher <= 600 && r.HarbourSpots >= 30 && r.FisherSpots >= 60,
                $"{w.Map} seed {w.Seed}: harbour {r.Harbour:F0} m, fisher {r.Fisher:F0} m, {r.HarbourSpots} and {r.FisherSpots} spots");
        });
    }

    static double LandShare(WorldGenerator g, double half)
    {
        int land = 0, n = 0;
        for (double z = -half; z <= half; z += half / 20)
            for (double x = -half; x <= half; x += half / 20)
            {
                n++;
                if (g.TerrainHeight(x, z) > 0) land++;
            }
        return (double)land / n;
    }

    static void Start(WorldGenerator g, string name)
    {
        var (x, z) = g.FindSpawn();
        var look = g.Look(x, z);
        Assert.True(look.Clear && look.Land >= 0.45 && look.Flat >= 0.45, $"{name}: room for a village ({look})");
        Assert.True(look.Shore < 600, $"{name}: water near ({look.Shore:0} m)");
        Assert.True(look.Cliff < 400, $"{name}: a cliff for a mine near ({look.Cliff:0} m)");
        Assert.True(look.Trees >= 100, $"{name}: forest near ({look.Trees:0} trees)");
        Assert.True(Math.Abs(g.Height(x + 20, z) - g.Height(x, z)) < 0.6f && Math.Abs(g.Height(x, z - 20) - g.Height(x, z)) < 0.6f, $"{name}: flat at the start");
        var reach = new LandReach(g.TerrainHeight);
        var sites = g.Factions.Sites;
        Assert.True(sites.Count >= 2, $"{name}: {sites.Count} settlements");
        Assert.True(sites.Any(s => reach.Connected(x, z, s.X, s.Z)), $"{name}: a settlement can be reached on foot");
        foreach (var s in sites) Assert.True(g.Height(s.X, s.Z) > 2f, $"{name}: settlement on land");
        foreach (var c in g.Caves.Open) Assert.True(g.Height(c.EntranceX, c.EntranceZ) > 1f, $"{name}: cave mouth on land");
        Assert.True(g.Caves.Open.Count() >= 4, $"{name}: {g.Caves.Open.Count()} caves");
        // Room for a bandit camp or the place a raid comes from: dry ground 250 m away on the own land.
        Assert.True(Enumerable.Range(0, 16).Any(k => g.TerrainHeight(x + Math.Cos(k * Math.PI / 8) * 250, z + Math.Sin(k * Math.PI / 8) * 250) > 1.5f
            && reach.Connected(x, z, x + Math.Cos(k * Math.PI / 8) * 250, z + Math.Sin(k * Math.PI / 8) * 250)), $"{name}: land for enemies to come from");
    }

    static void Starts()
    {
        LoadData();
        foreach (var t in MapTypes.All)
            foreach (int seed in Seeds)
                Start(new WorldGenerator(seed, 10000, 10000, t, seed % 2 == 0), $"{t} seed {seed}");
    }

    static void InlandSea()
    {
        LoadData();
        for (int seed = 1; seed <= 12; seed++)
        {
            var g = new WorldGenerator(seed * 991, 10000, 10000, MapType.InlandSea);
            string name = $"seed {g.Seed}";
            double middle = LandShare(g, 1000);
            Assert.True(middle < 0.35, $"{name}: water in the middle (land {middle:P0})");
            Assert.Equal(0, InnerIslands(g), $"{name}: no island in the inner sea");
            // Land in every direction between the sea and the world edge.
            for (int k = 0; k < 24; k++)
            {
                double a = k * Math.PI / 12;
                bool land = false;
                for (double r = 2200; r < 6000 && !land; r += 100)
                {
                    double x = Math.Cos(a) * r, z = Math.Sin(a) * r;
                    land = g.InBounds(x, z) && g.TerrainHeight(x, z) > 3f;
                }
                Assert.True(land, $"{name}: land in direction {k * 15}°");
            }
        }
    }

    /// <summary>The world on a grid of cells with the land mass each cell belongs to (−1 = water) and the cells per mass.</summary>
    static (int[,] Of, List<int> Size, int N) Masses(WorldGenerator g, int n, float level)
    {
        var of = new int[n, n];
        for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++)
                of[i, j] = g.TerrainHeight(g.MinX + (i + 0.5) * g.Width / n, g.MinZ + (j + 0.5) * g.Depth / n) > level ? -2 : -1;
        var size = new List<int>();
        var q = new Queue<(int X, int Z)>();
        for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++)
            {
                if (of[i, j] != -2) continue;
                int id = size.Count, cells = 0;
                of[i, j] = id;
                q.Enqueue((i, j));
                while (q.Count > 0)
                {
                    var (x, z) = q.Dequeue();
                    cells++;
                    foreach (var (dx, dz) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                    {
                        int a = x + dx, b = z + dz;
                        if (a < 0 || b < 0 || a >= n || b >= n || of[a, b] != -2) continue;
                        of[a, b] = id;
                        q.Enqueue((a, b));
                    }
                }
                size.Add(cells);
            }
        return (of, size, n);
    }

    /// <summary>Land masses of a Mittelmeer (50 m grid) that do not belong to the mainland around the sea and lie inside it.</summary>
    static int InnerIslands(WorldGenerator g)
    {
        var (of, size, n) = Masses(g, 200, 0f);
        int main = size.IndexOf(size.Max());
        var inner = new HashSet<int>();
        for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++)
            {
                double x = (i + 0.5) / n * 2 - 1, z = (j + 0.5) / n * 2 - 1;
                if (of[i, j] >= 0 && of[i, j] != main && x * x + z * z < 0.35 * 0.35) inner.Add(of[i, j]);
            }
        return inner.Count;
    }

    static void Islands()
    {
        LoadData();
        foreach (int seed in Seeds)
            foreach (var t in new[] { MapType.BigIslands, MapType.SmallIslands })
            {
                var g = new WorldGenerator(seed, 10000, 10000, t);
                var (of, size, n) = Masses(g, 200, 0f); // cells of 50 × 50 m
                double Km2(int cells) => cells * 0.0025;
                var (sx, sz) = g.FindSpawn();
                double home = Km2(size[of[(int)((sx - g.MinX) / 50), (int)((sz - g.MinZ) / 50)]]);
                int big = size.Count(c => Km2(c) >= 1), some = size.Count(c => Km2(c) >= 0.01);
                string name = $"{t} seed {seed}: start island {home:0.0} km², {big} of 1 km² or more, {some} in all";
                Console.WriteLine("  " + name);
                if (t == MapType.BigIslands) Assert.True(home >= 1.5 && big is >= 4 and <= 16, name);
                else Assert.True(home >= 0.25 && some >= 25 && big <= 8, name);
            }
    }

    /// <summary>Ground on a fine grid around a place, with the walking distance from the middle (metres, −1 = not reached).</summary>
    static (float[] H, double[] Walk, int N) Walked(WorldGenerator g, double cx, double cz, int half, double cell, Func<float, float, bool> step)
    {
        int n = half * 2 + 1;
        var h = new float[n * n];
        System.Threading.Tasks.Parallel.For(0, n, j =>
        {
            for (int i = 0; i < n; i++) h[j * n + i] = g.TerrainHeight(cx + (i - half) * cell, cz + (j - half) * cell);
        });
        var d = new double[n * n];
        Array.Fill(d, -1);
        var q = new Queue<int>();
        d[half * n + half] = 0;
        q.Enqueue(half * n + half);
        while (q.Count > 0)
        {
            int c = q.Dequeue(), x = c % n, z = c / n;
            foreach (var (dx, dz) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
            {
                if (x + dx < 0 || z + dz < 0 || x + dx >= n || z + dz >= n) continue;
                int o = (z + dz) * n + x + dx;
                if (d[o] >= 0 || !step(h[c], h[o])) continue;
                d[o] = d[c] + cell;
                q.Enqueue(o);
            }
        }
        return (h, d, n);
    }

    static void Rivers()
    {
        LoadData();
        var detours = new List<double>();
        foreach (int seed in Seeds)
        {
            var g = new WorldGenerator(seed, 10000, 10000, MapType.Rivers);
            var (sx, sz) = g.FindSpawn();
            const double cell = 5;
            const int half = 400; // 4 × 4 km
            var (h, walk, n) = Walked(g, sx, sz, half, cell, (a, b) => b > LandReach.WadeHeight);
            int land = 0, reached = 0, deep = 0;
            float bottom = 0;
            for (int c = 0; c < h.Length; c++)
            {
                if (h[c] > 1f)
                {
                    land++;
                    if (walk[c] >= 0) reached++;
                }
                // A river that cannot be waded: land on both sides within 60 m.
                int x = c % n, z = c / n;
                if (h[c] > -1.2f || x < 12 || x >= n - 12) continue;
                int west = Enumerable.Range(1, 12).FirstOrDefault(k => h[c - k] > 1f), east = Enumerable.Range(1, 12).FirstOrDefault(k => h[c + k] > 1f);
                if (west == 0 || east == 0) continue;
                deep++;
                bottom = Math.Min(bottom, h[c]);
                if (deep % 40 == 0 && walk[c - west] >= 0 && walk[c + east] >= 0) detours.Add(Detour(h, n, c - west, c + east, cell));
            }
            string name = $"seed {seed}: {reached * 100.0 / land:0.0} % of the land on foot, {deep} cells of river too deep to wade, bottom {bottom:0.0} m";
            Console.WriteLine("  " + name);
            Assert.True(reached >= land * 0.97, name);
            Assert.True(deep > 100, name + ": rivers are there");
            Assert.True(bottom > -PierRules.MaxDepth, name + ": a pier reaches the bottom");
        }
        detours.Sort();
        Console.WriteLine($"  way to the other bank: median {detours[detours.Count / 2]:0} m, 90 % under {detours[detours.Count * 9 / 10]:0} m ({detours.Count} places)");
        Assert.True(detours[detours.Count / 2] < 700 && detours[detours.Count * 9 / 10] < 1600, "fords at sensible distances");
    }

    /// <summary>Walking distance between two cells of a ground grid, wading at most (2500 m if there is no way that short).</summary>
    static double Detour(float[] h, int n, int from, int to, double cell)
    {
        var d = new Dictionary<int, double> { [from] = 0 };
        var q = new Queue<int>();
        q.Enqueue(from);
        while (q.Count > 0)
        {
            int c = q.Dequeue();
            if (c == to) return d[c];
            if (d[c] > 2500) break;
            foreach (int o in new[] { c - 1, c + 1, c - n, c + n })
                if (o >= 0 && o < h.Length && h[o] > LandReach.WadeHeight && d.TryAdd(o, d[c] + cell)) q.Enqueue(o);
        }
        return 2500;
    }

    static void Plateaus()
    {
        LoadData();
        foreach (int seed in Seeds)
        {
            var g = new WorldGenerator(seed, 10000, 10000, MapType.MountainValleys);
            var (sx, sz) = g.FindSpawn();
            const double cell = 1.5;
            const int half = 1000; // 3 × 3 km
            var (h, walk, n) = Walked(g, sx, sz, half, cell, (a, b) => b > LandReach.WadeHeight && Math.Abs(a - b) <= WalkRules.MaxGrade * cell);
            int high = 0, reached = 0, valley = 0;
            float start = h[half * n + half];
            for (int z = 8; z < n - 8; z += 8)
                for (int x = 8; x < n - 8; x += 8)
                {
                    int c = z * n + x;
                    bool flat = Math.Abs(h[c + 6] - h[c]) < 0.8f && Math.Abs(h[c - 6] - h[c]) < 0.8f && Math.Abs(h[c + 6 * n] - h[c]) < 0.8f && Math.Abs(h[c - 6 * n] - h[c]) < 0.8f;
                    if (!flat || h[c] < 1) continue;
                    if (h[c] < 20) valley++;
                    if (h[c] < start + 25) continue;
                    high++;
                    if (walk[c] >= 0) reached++;
                }
            const double hectare = 8 * cell * 8 * cell / 10000;
            string name = $"seed {seed}: start at {start:0} m, {valley * hectare:0} ha of flat valley, {high * hectare:0} ha of plateau 25 m above it, {reached * hectare:0} ha reached on foot";
            Console.WriteLine("  " + name);
            Assert.True(valley * hectare >= 40 && reached * hectare >= 10 && reached >= high * 0.6, name);
        }
    }

    static void Continents()
    {
        LoadData();
        foreach (var (t, want) in new[] { (MapType.TwoContinents, 2), (MapType.FourContinents, 4) })
        {
            var directions = new HashSet<bool>();
            foreach (int seed in Seeds)
                foreach (bool bridges in new[] { false, true })
                {
                    var g = new WorldGenerator(seed, 10000, 10000, t, bridges);
                    var (of, size, n) = Masses(g, 400, 0f); // cells of 25 m
                    var large = size.Where(c => c * 0.000625 >= 3).ToList();
                    string name = $"{t} seed {seed} bridges {bridges}: land masses of {string.Join(", ", large.Select(c => $"{c * 0.000625:0.0}"))} km²";
                    Console.WriteLine("  " + name);
                    Assert.Equal(bridges ? 1 : want, large.Count, name);
                    if (bridges || t != MapType.TwoContinents) continue;
                    // Which way the sea between the two runs: the centres lie further apart east-west or north-south.
                    var ids = Enumerable.Range(0, size.Count).Where(k => size[k] * 0.000625 >= 3).ToList();
                    var mid = ids.Select(id =>
                    {
                        double x = 0, z = 0;
                        for (int j = 0; j < n; j++)
                            for (int i = 0; i < n; i++)
                                if (of[i, j] == id) (x, z) = (x + i, z + j);
                        return (X: x / size[id], Z: z / size[id]);
                    }).ToList();
                    directions.Add(Math.Abs(mid[0].X - mid[1].X) > Math.Abs(mid[0].Z - mid[1].Z));
                }
            if (t == MapType.TwoContinents) Assert.Equal(2, directions.Count, "east-west and north-south, by seed");
        }
    }

    static void Sizes()
    {
        LoadData();
        foreach (var t in MapTypes.All)
            foreach (var (w, d) in new[] { (MapTypes.MinSize(t), MapTypes.MinSize(t)), (8000, 14000), (25000, 25000), (50000, 20000), (100000, 100000), (2048, 2048) })
            {
                var g = new WorldGenerator(31337, w, d, t);
                string name = $"{t} {w} × {d}";
                var (x, z) = g.FindSpawn();
                Assert.True(g.Height(x, z) > 1.5f, $"{name}: start on land ({g.Height(x, z):0.0} m)");
                if (w >= Math.Max(4096, MapTypes.MinSize(t))) Start(g, name);
                // The last 120 m are sea all around.
                for (int i = 0; i <= 200; i++)
                {
                    double u = i / 200.0, ex = g.MinX + u * (g.Width - 1), ez = g.MinZ + u * (g.Depth - 1);
                    foreach (var (px, pz) in new[] { (ex, g.MinZ + 60.0), (ex, g.MaxZ - 60.0), (g.MinX + 60.0, ez), (g.MaxX - 60.0, ez) })
                        Assert.True(g.TerrainHeight(px, pz) < -3f, $"{name}: sea at the edge ({px:0}, {pz:0})");
                }
                if (w < 10000 || d < 10000) continue;
                Assert.Equal(CaveRules.CountFor(CaveDatabase.Data, w, d), g.Caves.Sites.Count, $"{name}: every cave has its place in the corners");
                // Beyond the sight of somebody at the next shore (the fog is dense there; about the continent's smallest distance).
                foreach (var c in g.Caves.Sites)
                    for (double r = 100; r <= 900; r += 100)
                        for (int k = 0; k < 40; k++)
                        {
                            double px = c.OriginX + c.SizeX / 2 + Math.Cos(k * Math.PI / 20) * r, pz = c.OriginZ + c.SizeZ / 2 + Math.Sin(k * Math.PI / 20) * r;
                            Assert.True(!g.InBounds(px, pz) || g.TerrainHeight(px, pz) < 0f, $"{name}: no shore within 900 m of cave {c.Id}");
                        }
            }
    }

    /// <summary>Share of the land with no slope (within 5 cm per metre), over several seeds.</summary>
    static double FlatShare(MapType t)
    {
        int n = 0, flat = 0;
        foreach (int seed in new[] { 4242, 1, 77, 900, 31337 })
        {
            var g = new WorldGenerator(seed, 10000, 10000, t);
            var r = new Random(7);
            for (int k = 0; k < 2000;)
            {
                double x = Math.Floor(-4000 + 8000 * r.NextDouble()), z = Math.Floor(-4000 + 8000 * r.NextDouble());
                float h = g.TerrainHeight(x, z);
                if (h < 3.5f || h > 100f) continue;
                k++;
                n++;
                if (Math.Abs(g.TerrainHeight(x + 1, z) - h) < 0.05f && Math.Abs(g.TerrainHeight(x, z + 1) - h) < 0.05f) flat++;
            }
        }
        return (double)flat / n;
    }

    static void Levels()
    {
        double continent = FlatShare(MapType.Continent);
        foreach (var t in MapTypes.All.Where(t => t != MapType.Continent))
        {
            double share = FlatShare(t);
            Console.WriteLine($"  {t}: {share:P1} of the land flat (continent {continent:P1})");
            Assert.True(share >= (t is MapType.SmallIslands or MapType.MountainValleys ? 0.6 : continent - 0.1), // much coast, many mountainsides
                 $"{t}: flat share {share:P1}, continent {continent:P1}");
        }
    }

    static void Transport()
    {
        var snap = new WorldSnapshot();
        var info = new WorldInfo("W", 5, "5", 8192, 8192, WorldGenerator.Version, MapType: MapTypes.Key(MapType.TwoContinents), LandBridges: false);
        var bytes = NetCodec.Encode(new WelcomeMsg(2, "0.40.0", info, snap, new NetPlayerState(0, 0, 0, null), new List<PlayerInfo>(), 0));
        Assert.True(NetCodec.TryDecode(bytes, out var msg, out string bad), $"welcome round trip ({bad})");
        var back = (WelcomeMsg)msg;
        var client = new WorldGenerator(back.World.Seed, back.World.Width, back.World.Height, MapTypes.Parse(back.World.MapType), back.World.LandBridges);
        var server = new WorldGenerator(5, 8192, 8192, MapType.TwoContinents, false);
        Assert.True(client.Map == MapType.TwoContinents && !client.LandBridges, "the client knows type and option");
        for (int i = 0; i < 400; i++)
            Assert.Equal(server.TerrainHeight(i * 17 - 3400, i * 11 - 2200), client.TerrainHeight(i * 17 - 3400, i * 11 - 2200), "the same ground on the client");
        var old = JsonSerializer.Deserialize<WorldInfo>("{\"Name\":\"W\",\"Seed\":5,\"Width\":4096,\"Height\":4096}");
        Assert.Equal(MapType.Continent, MapTypes.Parse(old.MapType), "a server that sends no type");
        Assert.True(old.LandBridges, "missing = with land bridges");

        string dir = Program.NewTempFolder("maptypes"), path = Path.Combine(dir, ServerConfig.FileName);
        File.WriteAllText(path, "{ \"world\": \"X\", \"mapType\": \"Zwei Kontinente\", \"landBridges\": false }");
        var cfg = ServerConfig.Load(path, out string error);
        Assert.True(error == null && cfg.MapType == "two_continents" && !cfg.LandBridges, $"server.json mapType: '{cfg.MapType}'");
        File.WriteAllText(path, "{ \"world\": \"X\" }");
        Assert.True(ServerConfig.Load(path, out _) is { MapType: "continent", LandBridges: true }, "missing in server.json");
        File.WriteAllText(path, "{ \"mapType\": null }");
        Assert.Equal("continent", ServerConfig.Load(path, out _).MapType, "null in server.json");
    }

    static void Preview()
    {
        foreach (var t in MapTypes.All)
        {
            var g = new WorldGenerator(11, 12000, 8000, t);
            const int size = 96;
            var px = WorldPreview.Render(g, size);
            Assert.Equal(size * size * 3, px.Length, "RGB pixels");
            int blue = 0;
            for (int i = 0; i < size * size; i++)
                if (px[i * 3 + 2] > px[i * 3] + 40) blue++;
            Assert.True(blue > size * size * 0.25 && blue < size * size * 0.95, $"{t}: sea and land ({blue} blue pixels)");
            Assert.True(px[2] > px[0] + 40, $"{t}: the corner is sea");
            var (x, z) = g.FindSpawn();
            WorldPreview.Mark(px, size, g, x, z);
            int red = 0;
            for (int i = 0; i < size * size; i++)
                if (px[i * 3] == 214 && px[i * 3 + 1] == 38) red++;
            Assert.True(red >= 20, $"{t}: the start is marked");
        }
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.True(WorldPreview.Render(new WorldGenerator(1, 4096, 4096), 64, cts.Token) == null, "cancelled = no picture");
    }

    // ---------------------------------------------------------------- walking to the target

    /// <summary>The village's island (radius <paramref name="radius"/>) around (0, 0) and a second one around (300, 0); deep sea between.</summary>
    static Func<double, double, float> TwoIslands(double radius) => (x, z) =>
    {
        double a = Math.Sqrt(x * x + z * z) - radius, b = Math.Sqrt((x - 300) * (x - 300) + z * z) - 60;
        return (float)Math.Clamp(-Math.Min(a, b), -20, 4);
    };

    static void Reach()
    {
        var two = new LandReach(TwoIslands(120));
        Assert.True(two.Connected(0, 0, 90, 50) && !two.Connected(0, 0, 300, 0), "one island yes, the other no");
        Assert.True(two.Connected(-100, 0, 100, 0), "across the island");
        long samples = two.Samples;
        for (int i = 0; i < 1000; i++) two.Connected(0, 0, 300, 0);
        Assert.Equal(samples, two.Samples, "asked again: nothing is sampled");
        // A channel of 10 m, too deep to wade.
        var channel = new LandReach((x, z) => Math.Abs(x - 50) < 5 ? -4f : 3f);
        Assert.False(channel.Connected(0, 0, 100, 0), "a narrow channel separates");
        var ford = new LandReach((x, z) => Math.Abs(x - 50) < 5 ? -0.6f : 3f);
        Assert.True(ford.Connected(0, 0, 100, 0), "a ford does not");
        // A bay: there is a way around it, also from far away (LandRoutes leads the units).
        Func<double, double, float> bay = (x, z) => Math.Abs(x - 50) < 15 && z > -40 ? -6f : 3f;
        Assert.True(new LandReach(bay).Connected(20, 0, 90, 0), "around a small bay");
        Assert.True(new LandReach(bay).Connected(-150, 100, 250, 100), "and from far away");
        // Spots: towards the other island, but on the own one.
        var s = two.Spot(0, 0, 0, 80);
        Assert.True(s is { } p && Math.Abs(p.X - 80) < 0.1 && Math.Abs(p.Z) < 0.1, "dry ground: the wanted place itself");
        var small = new LandReach(TwoIslands(60));
        var q = small.Spot(0, 0, 0, 80);
        Assert.True(q is { } r && r.X > 30 && r.X < 60 && Math.Abs(r.Z) < 1, $"a small island: nearer, same direction ({q})");
        Assert.True(new LandReach((x, z) => x * x + z * z < 100 ? 3f : -8f).Spot(0, 0, 0, 80) == null, "a rock in the sea: none");
    }

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            facts = default;
            return false;
        }
    }

    sealed class Sink : IEventSink
    {
        public readonly List<GameEvent> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add(e);
        public void Broadcast(GameEvent e) => Events.Add(e);
    }

    static (GameAuthority A, Sink S, Building Tc) Village(Func<double, double, float> ground)
    {
        LoadData();
        var s = new Sink();
        var a = new GameAuthority(new WorldChanges(5) { Now = 100 }, new PileStore(), new NoNodes())
        {
            Sink = s, GroundAt = ground, EnemyMode = EnemyMode.Normal, EnemySpawning = false, AllowDebugCommands = true,
        };
        a.AddPlayer(1, new Inventory(24), 9.5, -1);
        a.SetPlayerId(1, "p1");
        var tc = a.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = 0, Z = 0, Team = 1 });
        a.Tech.Team(1).Age = "age.village";
        return (a, s, tc);
    }

    static void Run(GameAuthority a, double seconds, Func<bool> until = null)
    {
        for (double t = 0; t < seconds; t += 0.05)
        {
            a.Changes.Now += 0.05;
            a.Tick(0.05);
            if (until != null && until()) return;
        }
    }

    static void WarbandOverSea()
    {
        foreach (double radius in new[] { 130.0, 60.0 })
        {
            var ground = TwoIslands(radius);
            var (a, s, tc) = Village(ground);
            for (int i = 0; i < 6; i++) a.SpawnWorker(1, -4, -4 - i);
            a.Handle(1, new DebugSpawnEnemyCommand(CombatRules.Bandit, 300, 0, 3));
            var camp = a.Units.All.Where(u => u.Kind == CombatRules.Bandit).Select(u => u.Id).ToList();
            Assert.True(camp.Count == 3, "the camp on the other island");
            a.Handle(1, new DebugTroopsCommand("camp-raid", X: 300, Z: 0));
            Run(a, 2.5, () => a.Units.All.Any(WarbandRules.IsMember));
            var members = a.Units.All.Where(WarbandRules.IsMember).ToList();
            Assert.True(members.Count >= 1, $"island of {radius} m: the warband came ({members.Count})");
            Assert.True(members.All(u => Math.Sqrt(u.X * u.X + u.Z * u.Z) < radius + 1), "on the village's island");
            Assert.True(members.All(u => Math.Abs(u.AnchorX) < radius && u.AnchorX > 0), "their home is where they landed, on the camp's side");
            Assert.True(s.Events.OfType<NoticeEvent>().Any(n => n.Text.Contains("landet mit einem Boot")), "a small village: one scout, German warning: by boat");
            var f = tc.GetFootprint();
            double d0 = members.Average(u => f.DistanceTo(u.X, u.Z));
            Run(a, 12);
            members = members.Where(u => a.Units.Get(u.Id) != null).ToList();
            Assert.True(members.Average(u => f.DistanceTo(u.X, u.Z)) < d0 - 3, "they walk to the village");
            Assert.True(members.All(u => ground(u.X, u.Z) > -1.4f), "nobody in the sea");
            Run(a, 30);
            var bandits = camp.Select(id => a.Units.Get(id)).Where(u => u != null).ToList();
            Assert.True(bandits.Count == 3 && bandits.All(u => Math.Abs(u.X - 300) < 62 && ground(u.X, u.Z) > -1.4f), "the camp's own bandits stay on their island");
            // The raid over: everybody is gone again.
            Run(a, WarbandRules.RaidSeconds + 200, () => !a.Units.All.Any(WarbandRules.IsMember));
            Assert.Equal(0, a.Units.All.Count(WarbandRules.IsMember), "the warband left");
        }
        // The same camp with land between: as before 0.40.
        var (b, sb, _) = Village((x, z) => 2f);
        for (int i = 0; i < 6; i++) b.SpawnWorker(1, -4, -4 - i);
        b.Handle(1, new DebugSpawnEnemyCommand(CombatRules.Bandit, 300, 0, 3));
        b.Handle(1, new DebugTroopsCommand("camp-raid", X: 300, Z: 0));
        Run(b, 2.5, () => b.Units.All.Any(WarbandRules.IsMember));
        var land = b.Units.All.Where(WarbandRules.IsMember).ToList();
        Assert.True(land.Count >= 1 && land.All(u => Math.Abs(u.AnchorX - 300) < 1), "on land: home stays the camp");
        Assert.False(sb.Events.OfType<NoticeEvent>().Any(n => n.Text.Contains("Booten")), "on land: no boats");
    }

    static void EventEnemies()
    {
        string wolves = EventDatabase.All.First(d => d.Effects?.Any(x => x.Type == "spawn" && x.Enemy == "wolf") == true).Id;
        for (int n = 0; n < 8; n++)
        {
            var ground = TwoIslands(42); // the wanted distance of 50 m lies in the sea
            var (a, _, _) = Village(ground);
            a.Changes.Now += n;
            a.FireEvent(wolves);
            var pack = a.Units.All.Where(CombatRules.IsHostile).ToList();
            Assert.True(pack.Count > 0 && pack.All(u => ground(u.X, u.Z) > -1.4f && Math.Abs(u.X) < 45), "wolves on the village's island");
        }
        var (tiny, _, _) = Village((x, z) => (x - 2) * (x - 2) + (z - 2) * (z - 2) < 80 ? 3f : -8f);
        var e = tiny.FireEvent(wolves);
        Assert.True(!tiny.Units.All.Any(CombatRules.IsHostile) && e.Effects.Contains("Niemand taucht auf"), "a rock in the sea: nobody comes");
    }
}
