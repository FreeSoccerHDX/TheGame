using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks.CoreTests;

/// <summary>Biomes: where they lie, what stands in them, what they do to growth, wells, water, weather and wolves.</summary>
public static class BiomeTests
{
    const int Team = VillageRules.DefaultTeam;
    const int Host = NetConst.HostNetId;
    static readonly int[] Seeds = { 1, 7, 42, 777, 4242, -99, 123456, 2026, 31337, 5 };

    public static void Register(Action<string, Action> add)
    {
        add("biomes: deterministic, thread-safe, shares sum to 1 and agree with the biome", Deterministic);
        add("biomes: every start lies in grassland with a forest near and nothing harsh within 700 m", Start);
        add("biomes: every normal world has nearly all biomes on land within reach of the start", Reach);
        add("biomes: every map type: mild start, forest near, all kinds of land, frozen rivers, seas open between continents", MapKinds);
        add("biomes: large regions; deserts touch only savanna, snow land only grassland and forest", Neighbours);
        add("biomes: jungle and forest are dense but always walkable: the trails connect the whole area", Walkable);
        add("biomes: rocks: about three times as many in the grassland, most of them in groups", Rocks);
        add("biomes: plants fit their biome, every kind has its resource, bushes are no trees", Plants);
        add("biomes: the water of the snow land is ice: walkable, no boats, no building", Ice);
        add("biomes: the edge of the ice dips under the water without a step", IceEdge);
        add("biomes: growth factors, texts of forester, field and well", Growth);
        add("biomes: the hero cannot plant in the desert; saplings grow at the speed of the ground and become its trees", Planting);
        add("biomes: a forester in the desert says why he waits", DesertForester);
        add("biomes: a well in the desert gives a tenth", Well);
        add("biomes: crops follow the ground; none in the snow land", Crops);
        add("biomes: weather and snow of the regions", Weather);
    }

    static WorldGenerator World(int seed, int size = 10000) => new(seed, size, size);

    /// <summary>The nearest spot of a biome to the start whose surroundings (± half) are the same biome on gentle land.</summary>
    static (double X, double Z)? Find(WorldGenerator g, Biome b, double half, double reach = 6000)
    {
        var (sx, sz) = g.FindSpawn();
        for (double r = 0; r <= reach; r += 100)
            for (int k = 0; k < Math.Max(1, r / 20); k++)
            {
                double a = k * Math.Tau / Math.Max(1, r / 20), x = sx + Math.Cos(a) * r, z = sz + Math.Sin(a) * r;
                if (!g.InBounds(x - half, z - half) || !g.InBounds(x + half, z + half) || g.Biomes.At(x, z) != b) continue;
                bool ok = true;
                for (int i = 0; i < 49 && ok; i++)
                {
                    double px = x + (i % 7 - 3) / 3.0 * half, pz = z + (i / 7 - 3) / 3.0 * half;
                    float h = g.Height(px, pz);
                    ok = g.Biomes.At(px, pz) == b && h > 3.5f && h < 60f && g.SlopeAt(px, pz, 2) < 0.05f && !g.InCave(px, pz) && !g.InSettlement(px, pz);
                }
                if (ok) return (x, z);
            }
        return null;
    }

    // ---------------------------------------------------------------- map

    static void Deterministic()
    {
        var a = World(777);
        var b = World(777);
        System.Threading.Tasks.Parallel.For(0, 300, i => b.Biomes.At(i * 31 - 4000, i * 17 - 2000));
        Span<float> w = stackalloc float[BiomeRules.Count];
        var rng = new Random(3);
        for (int i = 0; i < 20000; i++)
        {
            double x = (rng.NextDouble() - 0.5) * 9900, z = (rng.NextDouble() - 0.5) * 9900;
            var at = a.Biomes.At(x, z);
            Assert.Equal(at, b.Biomes.At(x, z), "the same biome twice");
            Assert.Equal(at, a.Biomes.Weights(x, z, w), "weights return the biome");
            float sum = 0, best = 0;
            foreach (float s in w)
            {
                sum += s;
                best = Math.Max(best, s);
            }
            Assert.Near(1, sum, 1e-3, "sum of the shares");
            Assert.True(w[(int)at] >= best - 0.35f && w[(int)at] > 0.2f, "its own share is a large one");
            Assert.True(a.Biomes.MayBe(at, x, z), "the mask knows it");
        }
    }

    static void Start()
    {
        foreach (int size in new[] { 10000, 25000 })
            foreach (int seed in Seeds)
            {
                var g = World(seed, size);
                var (sx, sz) = g.FindSpawn();
                Assert.Equal(Biome.Grassland, g.Biomes.At(sx, sz), $"seed {seed}, {size}: start");
                double forest = double.MaxValue;
                for (double r = 20; r <= 700; r += 20)
                    for (int k = 0; k < 48; k++)
                    {
                        double x = sx + Math.Cos(k * Math.Tau / 48) * r, z = sz + Math.Sin(k * Math.Tau / 48) * r;
                        var b = g.Biomes.At(x, z);
                        Assert.True(b is Biome.Grassland or Biome.Forest, $"seed {seed}, {size}: {b} {r} m from the start");
                        if (b == Biome.Forest && g.Height(x, z) > 2f) forest = Math.Min(forest, r);
                    }
                Assert.True(forest <= 600, $"seed {seed}, {size}: forest {forest} m away");
            }
    }

    static void Reach()
    {
        int complete = 0, n = 0;
        foreach (int size in new[] { 10000, 25000 })
            foreach (int seed in Seeds)
            {
                var g = World(seed, size);
                var (sx, sz) = g.FindSpawn();
                var near = new double[BiomeRules.Count];
                var count = new int[BiomeRules.Count];
                Array.Fill(near, double.MaxValue);
                for (double x = -size * 0.48; x < size * 0.48; x += 100)
                    for (double z = -size * 0.48; z < size * 0.48; z += 100)
                    {
                        double d = Math.Sqrt((x - sx) * (x - sx) + (z - sz) * (z - sz));
                        if (d > 6000 || g.TerrainHeight(x, z) < 2f) continue;
                        int b = (int)g.Biomes.At(x, z);
                        near[b] = Math.Min(near[b], d);
                        count[b]++;
                    }
                int have = count.Count(c => c >= 20); // at least 0.2 km²
                Console.WriteLine($"  seed {seed}, {size}: " + string.Join(", ", BiomeRules.All.Select(b => count[(int)b] == 0 ? $"{b} -" : $"{b} {near[(int)b]:0} m {count[(int)b] / 100.0:0.0} km²")));
                Assert.True(have >= 4, $"seed {seed}, {size}: only {have} biomes");
                if (have == BiomeRules.Count) complete++;
                n++;
            }
        Assert.True(complete >= n * 0.7, $"{complete} of {n} worlds have every biome within 6 km");
    }

    static void MapKinds()
    {
        foreach (var t in MapTypes.All)
        {
            int rich = 0, iced = 0;
            foreach (int seed in Seeds.Take(5))
            {
                bool seas = t is MapType.TwoContinents or MapType.FourContinents;
                var g = new WorldGenerator(seed, 10000, 10000, t, !seas);
                string name = $"{t}, seed {seed}";
                var (sx, sz) = g.FindSpawn();
                Assert.Equal(Biome.Grassland, g.Biomes.At(sx, sz), name + ": start");
                double forest = double.MaxValue;
                for (double r = 20; r <= 700; r += 20)
                    for (int k = 0; k < 48; k++)
                    {
                        double x = sx + Math.Cos(k * Math.Tau / 48) * r, z = sz + Math.Sin(k * Math.Tau / 48) * r;
                        var b = g.Biomes.At(x, z);
                        Assert.True(b is Biome.Grassland or Biome.Forest, $"{name}: {b} {r} m from the start");
                        if (b == Biome.Forest && g.Height(x, z) > 2f) forest = Math.Min(forest, r);
                    }
                // Land by biome, water of the snow land, and lands that can be reached on foot with and without the ice.
                const int n = 400;
                double cell = 10000.0 / n;
                float[] raw = new float[n * n], real = new float[n * n];
                var count = new int[BiomeRules.Count];
                int land = 0, river = 0;
                System.Threading.Tasks.Parallel.For(0, n, j =>
                {
                    for (int i = 0; i < n; i++)
                    {
                        double x = -5000 + (i + 0.5) * cell, z = -5000 + (j + 0.5) * cell;
                        raw[j * n + i] = g.TerrainHeight(x, z);
                        real[j * n + i] = g.InCave(x, z) ? -50f : g.Height(x, z);
                    }
                });
                for (int c = 0; c < n * n; c++)
                {
                    double x = -5000 + (c % n + 0.5) * cell, z = -5000 + (c / n + 0.5) * cell;
                    if (raw[c] > 1f)
                    {
                        land++;
                        count[(int)g.Biomes.At(x, z)]++;
                    }
                    else if (raw[c] < -0.3f && raw[c] > -4f && real[c] > -50f && g.Biomes.At(x, z) == Biome.Snow)
                    {
                        river++;
                        Assert.Near(BiomeRules.IceLevel, real[c], 1.5, $"{name}: frozen at {x:0}, {z:0}");
                        if (WorldGenerator.IsIce(real[c])) iced++;
                    }
                }
                int have = count.Count(c => c * cell * cell >= 2e5);
                if (have == BiomeRules.Count) rich++;
                int lands = Lands(raw, n, 4800), withIce = Lands(real, n, 4800);
                string shares = string.Join(", ", BiomeRules.All.Select(b => $"{b} {count[(int)b] * 100.0 / land:0}"));
                Console.WriteLine($"  {name}: forest {forest:0} m, {shares} %, shallow snow water {river}, large lands {lands}, over the ice {withIce}");
                Assert.True(forest <= 700, $"{name}: forest {forest} m away");
                Assert.True(have >= 4, $"{name}: only {have} biomes");
                Assert.True(count.Max() < land * 0.6, $"{name}: no biome covers more than 60 % of the land");
                if (seas) Assert.True(withIce == (t == MapType.TwoContinents ? 2 : 4), $"{name}: the ice joins continents ({withIce} lands)");
            }
            Assert.True(rich >= 3, $"{t}: every biome in {rich} of 5 worlds");
            Assert.True(iced > 50, $"{t}: {iced} cells of ice");
        }
    }

    /// <summary>Number of land masses (or land and ice) of at least <paramref name="least"/> cells.</summary>
    static int Lands(float[] h, int n, int least)
    {
        var seen = new bool[h.Length];
        var todo = new Stack<int>();
        int lands = 0;
        for (int s = 0; s < h.Length; s++)
        {
            if (seen[s] || h[s] <= 0f) continue;
            int size = 0;
            seen[s] = true;
            todo.Push(s);
            while (todo.Count > 0)
            {
                int c = todo.Pop();
                size++;
                foreach (int o in new[] { c - 1, c + 1, c - n, c + n })
                    if (o >= 0 && o < h.Length && !seen[o] && h[o] > 0f) { seen[o] = true; todo.Push(o); }
            }
            if (size >= least) lands++;
        }
        return lands;
    }

    static void Neighbours()
    {
        foreach (int seed in Seeds.Take(6))
        {
            var g = World(seed);
            const int n = 480;
            double step = 9900.0 / n;
            var map = new Biome[n * n];
            for (int j = 0; j < n; j++)
                for (int i = 0; i < n; i++) map[j * n + i] = g.Biomes.At(-4950 + i * step, -4950 + j * step);
            int wrong = 0, borders = 0, lonely = 0;
            for (int j = 1; j + 1 < n; j++)
                for (int i = 1; i + 1 < n; i++)
                {
                    var b = map[j * n + i];
                    foreach (int o in new[] { map[j * n + i + 1], map[(j + 1) * n + i] }.Select(k => (int)k))
                    {
                        if ((int)b == o) continue;
                        borders++;
                        var pair = (Min: (Biome)Math.Min((int)b, o), Max: (Biome)Math.Max((int)b, o));
                        if (pair.Max == Biome.Desert && pair.Min != Biome.Savanna || pair.Max == Biome.Snow && pair.Min is not (Biome.Grassland or Biome.Forest)) wrong++;
                    }
                    if (map[j * n + i - 1] != b && map[j * n + i + 1] != b && map[(j - 1) * n + i] != b && map[(j + 1) * n + i] != b) lonely++;
                }
            Console.WriteLine($"  seed {seed}: borders {borders}, unfitting {wrong}, single spots {lonely}");
            Assert.True(wrong <= borders * 0.01, $"seed {seed}: {wrong} of {borders} border samples between biomes that do not belong together");
            Assert.True(borders < n * n * 0.10, $"seed {seed}: coherent regions ({borders})");
            Assert.True(lonely < 20, $"seed {seed}: no speckles ({lonely})");
        }
    }

    // ---------------------------------------------------------------- plants and rocks

    static void Walkable()
    {
        foreach (var (seed, biome, minPlants) in new[] { (4242, Biome.Jungle, 0.60), (777, Biome.Jungle, 0.60), (4242, Biome.Forest, 0.45), (1, Biome.Forest, 0.45) })
        {
            var g = World(seed, 25000);
            const double half = 80, cell = 0.25, hero = 0.34;
            if (Find(g, biome, half, 12000) is not var (cx, cz)) throw new AssertException($"seed {seed}: no {biome} found");
            int n = (int)(2 * half / cell);
            var blocked = new bool[n * n];
            int plants = 0, cells = 0;
            void Block(double x, double z, double r)
            {
                for (int j = Math.Max(0, (int)((z - r - cz + half) / cell)); j <= Math.Min(n - 1, (int)((z + r - cz + half) / cell)); j++)
                    for (int i = Math.Max(0, (int)((x - r - cx + half) / cell)); i <= Math.Min(n - 1, (int)((x + r - cx + half) / cell)); i++)
                    {
                        double dx = cx - half + (i + 0.5) * cell - x, dz = cz - half + (j + 0.5) * cell - z;
                        if (dx * dx + dz * dz < r * r) blocked[j * n + i] = true;
                    }
            }
            for (long gz = (long)Math.Floor((cz - half) / 4) - 1; gz <= (cz + half) / 4 + 1; gz++)
                for (long gx = (long)Math.Floor((cx - half) / 4) - 1; gx <= (cx + half) / 4 + 1; gx++)
                {
                    cells++;
                    if (!Vegetation.TryPlant(g, gx, gz, out var p)) continue;
                    plants++;
                    Block(p.X, p.Z, p.TrunkRadius + hero);
                }
            for (long gz = (long)Math.Floor((cz - half) / 8) - 1; gz <= (cz + half) / 8 + 1; gz++)
                for (long gx = (long)Math.Floor((cx - half) / 8) - 1; gx <= (cx + half) / 8 + 1; gx++)
                    if (Vegetation.TryRock(g, gx, gz, out var r)) Block(r.X, r.Z, r.Scale * 0.9 + hero);
            // Flood fill of the free ground: nearly all of it is one area that reaches all four sides.
            var seen = new bool[n * n];
            int free = blocked.Count(b => !b), best = 0;
            bool sides = false;
            var q = new Queue<int>();
            for (int s = 0; s < n * n; s++)
            {
                if (seen[s] || blocked[s]) continue;
                int size = 0, edge = 0;
                seen[s] = true;
                q.Enqueue(s);
                while (q.Count > 0)
                {
                    int c = q.Dequeue(), i = c % n, j = c / n;
                    size++;
                    edge |= (i == 0 ? 1 : 0) | (i == n - 1 ? 2 : 0) | (j == 0 ? 4 : 0) | (j == n - 1 ? 8 : 0);
                    if (i > 0 && !seen[c - 1] && !blocked[c - 1]) { seen[c - 1] = true; q.Enqueue(c - 1); }
                    if (i < n - 1 && !seen[c + 1] && !blocked[c + 1]) { seen[c + 1] = true; q.Enqueue(c + 1); }
                    if (j > 0 && !seen[c - n] && !blocked[c - n]) { seen[c - n] = true; q.Enqueue(c - n); }
                    if (j < n - 1 && !seen[c + n] && !blocked[c + n]) { seen[c + n] = true; q.Enqueue(c + n); }
                }
                if (size > best) (best, sides) = (size, edge == 15);
            }
            Console.WriteLine($"  {biome} at ({cx:0}, {cz:0}): {plants} plants in {cells} cells, free ground {free * 100 / (n * n)} %, connected {best * 100.0 / free:0.0} %");
            Assert.True(plants >= cells * minPlants, $"seed {seed}: {biome} is dense ({plants} of {cells})");
            Assert.True(best >= free * 0.97 && sides, $"seed {seed}: {biome} is walkable from side to side ({best} of {free})");
        }
    }

    static void Rocks()
    {
        int rocks = 0, close = 0;
        double km2 = 0;
        foreach (int seed in new[] { 4242, 777, 1 })
        {
            var g = World(seed);
            var (sx, sz) = g.FindSpawn();
            var list = new List<StoneSpot>();
            for (long gz = (long)(sz - 600) / 8; gz < (sz + 600) / 8; gz++)
                for (long gx = (long)(sx - 600) / 8; gx < (sx + 600) / 8; gx++)
                {
                    double x = (gx + 0.5) * 8, z = (gz + 0.5) * 8;
                    if (g.Biomes.At(x, z) != Biome.Grassland || g.Height(x, z) < 2f || g.SlopeAt(x, z, 2) > 0.1f) continue;
                    km2 += 64e-6;
                    if (Vegetation.TryRock(g, gx, gz, out var r)) list.Add(r);
                }
            rocks += list.Count;
            close += list.Count(a => list.Count(b => Math.Abs(a.X - b.X) < 9 && Math.Abs(a.Z - b.Z) < 9) >= 4); // itself and three more
        }
        Console.WriteLine($"  grassland: {rocks / km2:0} rocks per km², {close * 100 / rocks} % in groups of four and more");
        Assert.True(rocks / km2 is > 600 and < 1200, $"{rocks / km2:0} rocks per km² (the old grassland had about 250)");
        Assert.True(close > rocks * 0.55, $"{close} of {rocks} lie in groups");
    }

    static void Plants()
    {
        foreach (var i in TreeKinds.All)
        {
            var def = ResourceDatabase.Get(i.Resource);
            Assert.True(def != null && def.ToolClass == "axe", $"{i.Kind}: resource {i.Resource}");
            Assert.Equal(i.Bush, TreeKinds.IsBush(def), $"{i.Kind}: bush by its resource");
            Assert.Equal(!i.Bush, def.PerUnit.Any(d => d.Item == "item.wood"), $"{i.Kind}: wood only from trees");
            Assert.Equal(!i.Bush, def.OnDepleted.Any(d => d.Item.StartsWith("item.sapling_")), $"{i.Kind}: saplings only from trees");
        }
        var allowed = new Dictionary<Biome, TreeKind[]>
        {
            [Biome.Grassland] = new[] { TreeKind.Conifer, TreeKind.Broadleaf },
            [Biome.Forest] = new[] { TreeKind.Conifer, TreeKind.Broadleaf },
            [Biome.Jungle] = new[] { TreeKind.Jungle, TreeKind.Palm, TreeKind.JungleBush, TreeKind.Fern },
            [Biome.Savanna] = new[] { TreeKind.Umbrella, TreeKind.DryShrub },
            [Biome.Desert] = new[] { TreeKind.Cactus, TreeKind.DryShrub },
            [Biome.Snow] = new[] { TreeKind.SnowConifer },
        };
        var per = new Dictionary<Biome, double>();
        var g = World(4242, 25000);
        bool warm = false, cold = false;
        foreach (var b in BiomeRules.All)
        {
            if (Find(g, b, 100, 12000) is not var (cx, cz)) throw new AssertException($"no {b} found");
            var kinds = new Dictionary<TreeKind, int>();
            int cells = 0;
            for (long gz = (long)(cz - 100) / 4; gz < (cz + 100) / 4; gz++)
                for (long gx = (long)(cx - 100) / 4; gx < (cx + 100) / 4; gx++, cells++)
                    if (Vegetation.TryPlant(g, gx, gz, out var p) && p.Biome == b) kinds[p.Kind] = kinds.GetValueOrDefault(p.Kind) + 1;
            per[b] = kinds.Values.Sum() / (double)cells;
            Console.WriteLine($"  {b}: {per[b]:0.000} plants per cell: " + string.Join(", ", kinds.Select(k => $"{k.Key} {k.Value}")));
            Assert.True(kinds.Keys.All(allowed[b].Contains), $"{b}: only its own plants");
        }
        Assert.True(per[Biome.Jungle] > per[Biome.Forest] && per[Biome.Forest] > 3 * per[Biome.Grassland] && per[Biome.Savanna] < 0.1 && per[Biome.Desert] < 0.07, "densities");
        // Broadleaf in warm, conifers in cold forests.
        for (int i = 0; i < 60000 && !(warm && cold); i++)
        {
            ulong h = SplitMix64.Hash(9, i, 0, 1);
            long gx = (long)((SplitMix64.Unit(h, 0) - 0.5) * 5000), gz = (long)((SplitMix64.Unit(h, 1) - 0.5) * 5000);
            if (!Vegetation.TryPlant(g, gx, gz, out var p) || p.Biome != Biome.Forest || p.Ground > 70f) continue;
            g.Biomes.Climate(p.X, p.Z, out double t, out _);
            if (t < 0.27) Assert.Equal(TreeKind.Conifer, p.Kind, "cold forest");
            if (t > 0.53) Assert.Equal(TreeKind.Broadleaf, p.Kind, "warm forest");
            cold |= t < 0.27;
            warm |= t > 0.53;
        }
        Assert.True(warm && cold, "both kinds of forest seen");
    }

    static void Ice()
    {
        int ice = 0, open = 0, deep = 0;
        foreach (int seed in Seeds)
        {
            var g = World(seed);
            for (int i = 0; i < 20000; i++)
            {
                ulong r = SplitMix64.Hash(seed, i, 0, 5);
                double x = (SplitMix64.Unit(r, 0) - 0.5) * 9800, z = (SplitMix64.Unit(r, 1) - 0.5) * 9800;
                float raw = g.TerrainHeight(x, z);
                if (raw >= -0.3f || g.InSettlement(x, z) || g.InCave(x, z)) continue;
                float h = g.Height(x, z);
                // 0.49: the ice runs out over some metres beyond the border of the snow land.
                if (g.Biomes.At(x, z) != Biome.Snow) { Assert.True(h < 0f || g.Biomes.Outside(Biome.Snow, x, z) < 5, "open water stays water"); open++; }
                else if (raw > -BiomeRules.IceMaxDepth)
                {
                    Assert.Near(BiomeRules.IceLevel, h, 1e-4, "frozen");
                    Assert.True(WorldGenerator.IsIce(h), "known as ice");
                    ice++;
                }
                else deep++;
            }
        }
        Console.WriteLine($"  ice {ice}, open water {open}, deep sea of the snow land {deep}");
        Assert.True(ice > 200 && open > 1000, $"samples: ice {ice}, open {open}");
        Assert.True(BiomeRules.IceLevel > 0 && BiomeRules.IceLevel < BuildRules.LandMargin && BiomeRules.IceLevel < ForestryRules.LandMargin, "above the water, below every limit for building and planting");
        var water = new WaterMap((x, z) => x < 100 ? BiomeRules.IceLevel : -5f);
        Assert.True(!water.OpenAt(50, 0, 0.5f) && water.OpenAt(150, 0, 0.5f), "boats: no way through the ice");
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        string problem = GameAuthority.PlacementProblem(BuildingDatabase.Get(VillageRules.House), 0, 0, 0, (x, z) => BiomeRules.IceLevel, null, null, null);
        Assert.Equal(BiomeRules.TextIce, problem, "no house on the ice");
    }

    /// <summary>0.49: at the edge of the ice the ground dips under the water without a step (no saw along the squares).</summary>
    static void IceEdge()
    {
        int edges = 0, steep = 0;
        foreach (int seed in Seeds)
        {
            var g = World(seed);
            for (int i = 0; i < 60000; i++)
            {
                ulong r = SplitMix64.Hash(seed, i, 0, 11);
                double x = Math.Floor((SplitMix64.Unit(r, 0) - 0.5) * 9800), z = Math.Floor((SplitMix64.Unit(r, 1) - 0.5) * 9800);
                if (!WorldGenerator.IsIce(g.Height(x, z)) || g.InSettlement(x, z)) continue;
                // Walk east to the end of the ice; it must be an end towards water.
                float before = BiomeRules.IceLevel, h = before;
                for (int k = 1; k < 400; k++)
                {
                    h = g.Height(x + k, z);
                    if (h > BiomeRules.IceLevel + 1e-4f || h < 0f) break;
                    before = h;
                }
                if (h >= 0f || WorldGenerator.IsIce(before) && h > -0.001f) continue;
                edges++;
                if (h < -0.6f) steep++;
            }
        }
        Console.WriteLine($"  edges of the ice {edges}, with a step {steep}");
        Assert.True(edges > 20 && steep * 5 < edges, $"the ice dips under the water: {edges} edges, {steep} with a step");
    }

    // ---------------------------------------------------------------- rules

    static void Growth()
    {
        Assert.Equal(0.0, BiomeRules.TreeGrowth(Biome.Desert, false), "desert");
        Assert.Equal(0.25, BiomeRules.TreeGrowth(Biome.Savanna, true), "savanna");
        Assert.Equal(1.0, BiomeRules.TreeGrowth(Biome.Grassland, false), "grassland");
        Assert.True(BiomeRules.TreeGrowth(Biome.Jungle, false) > BiomeRules.TreeGrowth(Biome.Forest, false), "jungle fastest");
        Assert.Equal(0.0, BiomeRules.CropGrowth(Biome.Snow, SeasonRules.Summer), "no crops in the snow land");
        Assert.Equal("Boden: Savanne – Bäume wachsen sehr langsam (25 %)", BiomeRules.TreeLine(Biome.Savanna), "forester line");
        Assert.Equal("Boden: Wüste – hier wachsen keine Bäume", BiomeRules.BuildingLine(FoodRules.Forester, Biome.Desert, out bool bad), "desert line");
        Assert.True(bad, "with a warning");
        Assert.Equal("Boden: Wüste – der Brunnen gibt nur 10 % Wasser", BiomeRules.BuildingLine(VillageRules.Well, Biome.Desert, out bad), "well line");
        Assert.True(bad, "with a warning");
        Assert.True(BiomeRules.BuildingLine(FoodRules.Field, Biome.Grassland, out bad) != null && !bad, "good ground");
        Assert.Equal(null, BiomeRules.BuildingLine(VillageRules.House, Biome.Desert, out _), "houses do not care");
        foreach (var b in BiomeRules.All) Assert.True(BiomeRules.Name(b).Length > 3 && BiomeRules.Hint(b).Length is > 10 and < 70, $"{b}: name and hint");
    }

    sealed class FakeNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts) { facts = default; return false; }
        public IEnumerable<(ResourceId Id, NodeFacts Facts)> Near(double x, double z, double radius) => Array.Empty<(ResourceId, NodeFacts)>();
    }

    sealed class Sink : IEventSink
    {
        public readonly List<GameEvent> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add(e);
        public void Broadcast(GameEvent e) => Events.Add(e);
    }

    static (GameAuthority A, Sink Sink, Inventory Inv) Authority(Func<double, double, Biome> biome)
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        var sink = new Sink();
        var inv = new Inventory(24);
        var a = new GameAuthority(new WorldChanges(7) { Now = 1000 }, new PileStore(), new FakeNodes()) { Sink = sink, GroundAt = (x, z) => 2f, BiomeAt = biome };
        a.AddPlayer(Host, inv, 0, 0);
        return (a, sink, inv);
    }

    static void Run(GameAuthority a, double seconds)
    {
        for (double t = 0; t < seconds; t += 0.1)
        {
            a.Changes.Now += 0.1;
            a.Tick(0.1);
        }
    }

    static void Planting()
    {
        var (a, sink, inv) = Authority((x, z) => x > 100 ? Biome.Desert : x < -100 ? Biome.Savanna : Biome.Grassland);
        inv.Add(ForestryRules.SaplingBroadleaf, 3);
        int slot = Enumerable.Range(0, inv.SlotCount).First(i => inv[i].Item == ForestryRules.SaplingBroadleaf);
        a.UpdatePosition(Host, 200, 10, false);
        a.Handle(Host, new PlantSaplingCommand(slot, 202, 10));
        Assert.Equal(3, inv.Count(ForestryRules.SaplingBroadleaf), "refused in the desert");
        Assert.True(sink.Events.OfType<NoticeEvent>().Any(n => n.Text == BiomeRules.TextNoTrees), "with the reason");
        a.UpdatePosition(Host, 0, 10, false);
        a.Handle(Host, new PlantSaplingCommand(slot, 2, 10));
        a.UpdatePosition(Host, -200, 10, false);
        a.Handle(Host, new PlantSaplingCommand(slot, -202, 10));
        var list = a.Changes.Find((id, s) => s.Plant != null).Select(kv => kv.Value.Plant).OrderBy(p => p.X).ToList();
        Assert.Equal(2, list.Count, "planted in savanna and grassland");
        Assert.True(list[0].Kind == TreeKind.Umbrella && list[0].Growth == 0.25, "savanna: an umbrella tree at a quarter of the speed");
        Assert.True(list[1].Kind == TreeKind.Broadleaf && list[1].Growth == 1, "grassland: as always");
        double later = 1000 + FoodRules.SaplingGrowSeconds * 1.01;
        Assert.True(ForestryRules.SaplingGrown(list[1], later) && !ForestryRules.SaplingGrown(list[0], later), "the grassland tree is grown first");
        Assert.True(ForestryRules.SaplingGrown(list[0], 1000 + FoodRules.SaplingGrowSeconds * 4.01), "the savanna tree after four times as long");
        a.Changes.Now = later;
        Run(a, 15);
        var done = a.Changes.Find((id, s) => s.Plant != null).Select(kv => kv.Value.Plant).OrderBy(p => p.X).ToList();
        Assert.True(!done[0].Grown && done[1].Grown, "the authority agrees");
    }

    static void DesertForester()
    {
        var (a, _, _) = Authority((x, z) => Biome.Desert);
        var b = a.Buildings.Add(new Building { Def = FoodRules.Forester, X = 10, Z = 10, Team = Team });
        var (cx, cz) = ForestryRules.AreaCentre(b);
        Assert.False(a.PlantSpotOk(ForestryRules.CellOf(cx + 0.5, cz + 0.5), cx + 0.5, cz + 0.5, null), "no spot in the desert");
        string status = a.FoodStatus(b);
        Assert.True(status.Contains("Wüste"), $"status names the desert: '{status}'");
    }

    static void Well()
    {
        double Minute(Biome biome)
        {
            var (a, _, _) = Authority((x, z) => biome);
            a.Village = new VillageStore();
            a.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = 0, Z = 0, Team = Team });
            a.Buildings.Add(new Building { Def = VillageRules.Well, X = 10, Z = 0, Team = Team });
            a.SetJobPriorities(Team, new Dictionary<string, int> { ["wood"] = 0, ["stone"] = 0, ["food"] = JobRules.MaxPriority, ["build"] = 0, ["transport"] = 0 });
            a.SpawnWorker(Team, 9, 2);
            for (double t = 0; t < 120 && a.VillageCount(Team, VillageRules.Water) == 0; t += 0.5) Run(a, 0.5);
            int before = a.VillageCount(Team, VillageRules.Water);
            Run(a, 60);
            return a.VillageCount(Team, VillageRules.Water) - before;
        }
        double wet = Minute(Biome.Grassland), dry = Minute(Biome.Desert);
        Console.WriteLine($"  well in a minute: desert {dry}, grassland {wet}");
        Assert.True(wet > 10 && dry <= wet * 0.1 + 1, $"desert {dry}, grassland {wet}");
    }

    static void Crops()
    {
        var (a, _, _) = Authority((x, z) => x > 100 ? Biome.Snow : x < -100 ? Biome.Savanna : Biome.Grassland);
        a.Clock = new WorldClock(42, 12) { SeasonDays = 3 };
        a.WeatherGameplay = true;
        Building Field(int x) => a.Buildings.Add(new Building { Def = FoodRules.Field, X = x, Z = 0, Team = Team, Food = new FoodState { Sown = 1000 } });
        var snow = Field(200);
        var dry = Field(-200);
        var good = Field(0);
        Run(a, 60);
        double now = a.Changes.Now;
        double S(Building b) => now - b.Food.Sown;
        Console.WriteLine($"  grown seconds after a minute: snow land {S(snow):0.0}, savanna {S(dry):0.0}, grassland {S(good):0.0}");
        Assert.True(S(snow) < 4, $"nothing grows in the snow land ({S(snow):0.0})");
        Assert.True(S(dry) > 20 && S(dry) < S(good) * 0.75, "the savanna is slow");
    }

    static void Weather()
    {
        for (int season = 0; season < 4; season++)
            for (int i = 0; i < 300; i++)
            {
                Assert.True(WeatherSchedule.StateOf(42, i, season, WeatherZone.Desert) is not (WeatherKind.Rain or WeatherKind.Snow), "no rain in the desert");
                Assert.True(WeatherSchedule.StateOf(42, i, season, WeatherZone.Cold) != WeatherKind.Rain, "the snow land has snow, no rain");
                Assert.True(WeatherSchedule.StateOf(42, i, season, WeatherZone.Wet) != WeatherKind.Snow, "no snow in the jungle");
            }
        Assert.Equal(1.0, BiomeRules.SnowCover(WeatherZone.Cold, 0), "snow land: always white");
        Assert.Equal(0.0, BiomeRules.SnowCover(WeatherZone.Dry, 1), "savanna: never");
        Assert.Equal(0.6, BiomeRules.SnowCover(WeatherZone.Temperate, 0.6), "temperate: the season");
        Assert.True(!BiomeRules.Wolves(Biome.Jungle) && BiomeRules.Wolves(Biome.Snow), "wolves");
    }
}
