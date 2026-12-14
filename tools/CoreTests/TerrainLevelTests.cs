using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks.CoreTests;

/// <summary>
/// 0.35 terrain levels: flat plateaus with short, steep rock cliffs, passages between the levels, the 40° walking
/// limit, rock where it is too steep, spawn and NPC settlements on flats,
/// generation cost, pads under buildings, new ground for a world of another generator version and mines snapping to cliffs.
/// </summary>
public static class TerrainLevelTests
{
    public static void Register(Action<string, Action> add)
    {
        add("levels 0.35: plateaus are nearly flat, rises are short and steep (few long slopes)", FlatLevels);
        add("levels 0.35: every lowland cliff has a walkable passage up within 120 m", Passages);
        add("levels 0.35: rock exactly where the ground is too steep to walk (40°), none on walkable ground", RockWhereSteep);
        add("levels 0.35: walking limit 40° for heroes, workers and enemies (path search)", WalkLimit);
        add("levels 0.35: spawn and NPC settlements stand on flat ground", Flats);
        add("levels 0.35: a terrain sample stays cheap", Cost);
        add("levels 0.35: pads flatten the ground under a footprint with a soft edge, survive the save", Pads);
        add("levels 0.35: a world of another generator version gets the new ground (edits and node states dropped, pads, units, piles and boats moved)", Conversion);
        add("levels 0.35: a mine snaps to a cliff face, portal away from it; richness hook prefers richer spots", MineSnap);
    }

    static readonly int[] Seeds = { 777, 4242, 123456 };

    static IEnumerable<(double X, double Z, float H)> Land(WorldGenerator g, int seed, int count, float lo, float hi)
    {
        var r = new Random(seed);
        double span = g.MaxX - g.MinX;
        for (int i = 0; i < count; i++)
        {
            double x = Math.Floor(g.MinX + span * (0.15 + 0.7 * r.NextDouble()));
            double z = Math.Floor(g.MinZ + span * (0.15 + 0.7 * r.NextDouble()));
            float h = g.Height(x, z);
            if (h >= lo && h < hi) yield return (x, z, h);
        }
    }

    static void FlatLevels()
    {
        foreach (int seed in Seeds)
        {
            var g = new WorldGenerator(seed, 10000, 10000);
            int n = 0, flat = 0, longSlope = 0;
            foreach (var (x, z, h) in Land(g, seed, 30000, 3.5f, 100f))
            {
                n++;
                if (Math.Abs(g.Height(x + 1, z) - h) < 0.05f && Math.Abs(g.Height(x, z + 1) - h) < 0.05f) flat++;
                // A long walkable slope: 2 m or more over 10 m without a single unwalkable metre.
                float prev = h, maxStep = 0f;
                for (int i = 1; i <= 10; i++)
                {
                    float q = g.Height(x + i, z);
                    maxStep = Math.Max(maxStep, Math.Abs(q - prev));
                    prev = q;
                }
                if (Math.Abs(prev - h) >= 2f && maxStep <= WalkRules.MaxGrade) longSlope++;
            }
            double flatShare = (double)flat / n, slopeShare = (double)longSlope / n;
            Console.WriteLine($"  seed {seed}: {n} land samples, {flatShare:P1} flat (< 5 % grade), {slopeShare:P1} on a long walkable slope");
            Assert.True(flatShare >= 0.8, $"seed {seed}: flat share {flatShare:P1} (want ≥ 80 %)");
            Assert.True(slopeShare <= 0.08, $"seed {seed}: long slopes {slopeShare:P1} (want ≤ 8 %: passages, coasts and bowl edges only)");
        }
    }

    /// <summary>
    /// Lowland cliffs (rise ≥ 5 m within 4 m): a flood fill on the 1 m grid (uphill steps only up to the walking
    /// limit, downhill any) from the foot must reach the top within a 240 m window.
    /// </summary>
    static void Passages()
    {
        int tried = 0, ok = 0;
        foreach (int seed in Seeds)
        {
            var g = new WorldGenerator(seed, 10000, 10000);
            var r = new Random(seed + 7);
            int found = 0;
            for (int i = 0; i < 300000 && found < 8; i++)
            {
                double x = Math.Floor(g.MinX + 10000 * (0.2 + 0.6 * r.NextDouble()));
                double z = Math.Floor(g.MinZ + 10000 * (0.2 + 0.6 * r.NextDouble()));
                float h = g.Height(x, z);
                if (h < 4f || h > 40f) continue;
                float up = g.Height(x + 4, z);
                if (up - h < 5f) continue;
                found++;
                tried++;
                if (Reach(g, x - 1, z, x + 6, z, 120)) ok++;
                else Console.WriteLine($"  seed {seed}: no passage within 120 m around the cliff at ({x}, {z})");
            }
        }
        Console.WriteLine($"  passages: {ok} of {tried} lowland cliffs have a way up within 120 m");
        Assert.True(tried >= 12, $"cliffs found ({tried})");
        Assert.True(ok >= tried * 0.9, $"{ok} of {tried} cliffs have a passage (want ≥ 90 %)");
    }

    static bool Reach(WorldGenerator g, double sx, double sz, double tx, double tz, int half)
    {
        int n = 2 * half + 1;
        int ox = (int)sx - half, oz = (int)sz - half;
        var h = new float[n * n];
        for (int j = 0; j < n; j++)
        for (int i = 0; i < n; i++)
            h[j * n + i] = g.Height(ox + i, oz + j);
        var seen = new bool[n * n];
        var q = new Queue<int>();
        int start = (int)(sz - oz) * n + (int)(sx - ox), goal = (int)(tz - oz) * n + (int)(tx - ox);
        seen[start] = true;
        q.Enqueue(start);
        float limit = WalkRules.MaxGrade * 0.92f;
        while (q.Count > 0)
        {
            int c = q.Dequeue();
            if (c == goal) return true;
            int ci = c % n, cj = c / n;
            foreach (var (di, dj) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
            {
                int ni = ci + di, nj = cj + dj;
                if (ni < 0 || nj < 0 || ni >= n || nj >= n) continue;
                int k = nj * n + ni;
                if (seen[k] || h[k] < 0.3f || h[k] - h[c] > limit) continue;
                seen[k] = true;
                q.Enqueue(k);
            }
        }
        return false;
    }

    static void RockWhereSteep()
    {
        var g = new WorldGenerator(4242, 10000, 10000);
        Span<float> w = stackalloc float[WorldGenerator.MaterialCount], biomes = stackalloc float[BiomeRules.Count];
        int steep = 0, steepRock = 0, walk = 0, walkRock = 0;
        foreach (var (x, z, h) in Land(g, 99, 60000, 4f, 90f))
        {
            float slope = g.SlopeAt(x, z, 1.0);
            g.Biomes.Weights(x, z, biomes);
            g.Materials(x, z, h, slope, biomes, w);
            double grade = Math.Tan(Math.Acos(1 - slope));
            if (grade > WalkRules.MaxGrade * 1.05)
            {
                steep++;
                if (w[WorldGenerator.Rock] >= 0.6f) steepRock++;
            }
            else if (grade < WalkRules.MaxGrade * 0.75)
            {
                walk++;
                if (w[WorldGenerator.Rock] >= 0.5f) walkRock++;
            }
        }
        Assert.True(steep > 200, $"steep samples ({steep})");
        Assert.True(steepRock >= steep * 0.97, $"{steepRock} of {steep} unwalkable samples are rock");
        Assert.True(walkRock <= walk * 0.002, $"{walkRock} of {walk} walkable samples look like rock");
    }

    static void WalkLimit()
    {
        Assert.Near(Math.Tan(40 * Math.PI / 180), WalkRules.MaxGrade, 0.01, "walking limit = tan 40°");
        Assert.Near(WalkRules.MaxGrade, new NavWorld().MaxGrade, 1e-6, "path search default (workers, troops, enemies)");
        foreach (var (grade, up) in new[] { (0.7, true), (0.95, false) })
        {
            float Slope(double x, double z) => (float)Math.Clamp((x - 5) * grade, 0, 6) + 5f;
            var s = NavSearch.Run(new NavWorld { Ground = Slope }, 2, 5, Slope(2, 5), 0, false, 16, 5);
            Assert.Equal(up, s.Status == NavStatus.Found, $"slope {grade:0.00}: {(up ? "walked up" : "blocked")} ({s.Status})");
        }
    }

    static void Flats()
    {
        foreach (int seed in Seeds)
        {
            var g = new WorldGenerator(seed, 10000, 10000);
            var (sx, sz) = g.FindSpawn();
            float lo = float.MaxValue, hi = float.MinValue;
            for (double a = 0; a < Math.Tau; a += 0.2)
            for (double rr = 0; rr <= WorldGenerator.SpawnFlatRadius - 4; rr += 4)
            {
                float h = g.Height(sx + Math.Cos(a) * rr, sz + Math.Sin(a) * rr);
                lo = Math.Min(lo, h);
                hi = Math.Max(hi, h);
            }
            Assert.True(hi - lo < 0.6f && lo > 2f, $"seed {seed}: spawn flat {lo:0.0}..{hi:0.0}");
            Assert.True(g.Factions.Sites.Count > 0, $"seed {seed}: settlements found");
            foreach (var site in g.Factions.Sites)
            foreach (var b in site.Buildings)
            {
                float blo = float.MaxValue, bhi = float.MinValue;
                for (int gz = b.Footprint.Z0; gz <= b.Footprint.Z1; gz++)
                for (int gx = b.Footprint.X0; gx <= b.Footprint.X1; gx++)
                {
                    float h = g.Height(gx, gz);
                    blo = Math.Min(blo, h);
                    bhi = Math.Max(bhi, h);
                }
                Assert.True(bhi - blo <= BuildRules.MaxSlope, $"seed {seed}: {site.Name} {b.Kind} on {bhi - blo:0.00} m");
            }
        }
    }

    static void Cost()
    {
        // Noise evaluations per sample (independent of the machine's load); NoiseD counts as 1.5 plain ones (its measured time).
        foreach (var t in MapTypes.All)
        {
            var g = new WorldGenerator(4242, 10000, 10000, t);
            var (sx, sz) = g.FindSpawn();
            g.Height(sx, sz); // caves and flats are placed outside the counted samples
            float acc = 0;
            long n0 = Perlin2D.Evaluations, d0 = Perlin2D.EvaluationsD, t0 = Stopwatch.GetTimestamp();
            const int Side = 300;
            for (int j = 0; j < Side; j++) for (int i = 0; i < Side; i++) acc += g.Height(sx + (i - Side / 2) * 9, sz + (j - Side / 2) * 9);
            double ops = ((Perlin2D.Evaluations - n0) + 1.5 * (Perlin2D.EvaluationsD - d0)) / (Side * Side);
            Console.WriteLine($"  {t}: {ops:0.0} weighted noise evaluations per height sample, {Stopwatch.GetElapsedTime(t0).TotalMicroseconds / (Side * Side):0.00} us (checksum {acc:0})");
            Assert.True(ops is > 5 and < 60, $"{t}: {ops:0.0} noise evaluations per sample");
        }
    }

    static void Pads()
    {
        var f = new Footprint(10, 20, 4, 3);
        var pad = PadRules.Make(-5, f, 8f, 1, 4f);
        float Ground(double x, double z) => 5f + (float)x * 0.3f;
        Assert.Near(8f, RampRules.Apply(pad, 12, 21, Ground(12, 21)), 1e-4, "on the footprint");
        Assert.Near(8f, RampRules.Apply(pad, 14, 23, Ground(14, 23)), 1e-4, "on its far corner");
        Assert.Near(Ground(20, 21), RampRules.Apply(pad, 20, 21, Ground(20, 21)), 1e-4, "beyond the soft edge");
        float mid = RampRules.Apply(pad, 16, 21.5, Ground(16, 21.5));
        Assert.True(mid > Math.Min(8f, Ground(16, 21.5)) && mid < Math.Max(8f, Ground(16, 21.5)), $"inside the edge: blended ({mid:0.00})");
        var (x0, z0, x1, z1) = RampRules.Bounds(pad);
        Assert.True(x0 == 6 && z0 == 16 && x1 == 18 && z1 == 27, $"bounds {x0},{z0},{x1},{z1}");
        var store = new TerrainEditStore();
        store.Upsert(pad);
        Assert.Near(8f, store.Apply(11, 21, 3f), 1e-4, "store applies the pad");
        string dir = Program.NewTempFolder("pads");
        var file = store.CaptureSave(dir);
        file.WriteNow();
        var back = new TerrainEditStore();
        back.Load(dir);
        var e = back.Get(-5);
        Assert.True(e != null && e.Kind == PadRules.Kind && e.Done && Math.Abs(e.H0 - 8f) < 1e-4 && Math.Abs(e.Width - 4f) < 1e-4, "pad saved and loaded");
        Assert.Near(8f, back.Apply(11, 21, 3f), 1e-4, "loaded pad applies");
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
        public void Send(int netId, GameEvent e) { }
        public void Broadcast(GameEvent e) { }
    }

    /// <summary>Flat 5 m below x = 20, a cliff to 12 m over x 20..22, sea below x = −20.</summary>
    static float CliffGround(double x, double z) => x < -20 ? -2f : x < 20 ? 5f : x > 22 ? 12f : 5f + (float)(x - 20) * 3.5f;

    static void Conversion()
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        var terrain = new TerrainEditStore();
        Func<double, double, float> ground = (x, z) => terrain.Apply(x, z, CliffGround(x, z));
        var a = new GameAuthority(new WorldChanges(9), new PileStore(), new NoNodes())
        {
            Sink = new Sink(), GroundAt = ground, FarSimEnabled = false, Terrain = terrain, Village = new VillageStore(),
        };
        var tc = a.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = -10, Z = 0, Team = 1 });
        var house = a.Buildings.Add(new Building { Def = VillageRules.House, X = 19, Z = 10, Team = 1 }); // straddles the cliff foot
        var low = a.Buildings.Add(new Building { Def = VillageRules.House, X = -40, Z = 0, Team = 1 }); // on the sea bed
        var pier = a.Buildings.Add(new Building { Def = PierRules.Pier, X = -26, Z = 5, Team = 1 });
        // A finished ramp and a planned one with its site.
        terrain.Upsert(new TerrainEdit { Id = 900, Kind = RampRules.Kind, X0 = 10, Z0 = 30, H0 = 5, X1 = 30, Z1 = 30, H1 = 12, Done = true, Team = 1 });
        var site = a.Buildings.Add(new Building { Def = RampRules.SiteDef, X = 10, Z = 40, Team = 1, Construction = 0f });
        terrain.Upsert(new TerrainEdit { Id = site.Id, Site = site.Id, Kind = RampRules.Kind, X0 = 10, Z0 = 41, H0 = 5, X1 = 30, Z1 = 41, H1 = 12, Team = 1 });
        var felled = new ResourceId(ResourceKind.Tree, 2, 2);
        a.Changes.ApplyState(felled, new ResourceState(0, 3, NodeStatus.Depleted, 0));
        // A worker on the cliff face, one far out at sea, one who can stay; a pile in the sea; a boat on land.
        var unit = a.Units.Add(new Unit { Team = 1, X = 21, Z = -20 });
        var swimmer = a.Units.Add(new Unit { Team = 1, X = -300, Z = 0 });
        var stays = a.Units.Add(new Unit { Team = 1, X = 5, Z = -20 });
        a.Piles.Drop(-25, 0, new[] { new ItemStack("item.stone", 4) });
        a.Boats = new BoatStore();
        var boat = a.Boats.Add(new Boat { Kind = BoatRules.Small, Team = 1, X = 0, Z = 30 });

        var r = a.AdoptNewGround();
        Console.WriteLine($"  new ground: {r}");

        Assert.True(terrain.All.All(e => e.Kind == PadRules.Kind) && a.Buildings.Get(site.Id) == null, "only pads left in the edits, the ramp's site is gone");
        Assert.False(a.Changes.TryGet(felled, out _), "the felled tree is back (state dropped)");
        Assert.Equal(3, r.Pads, "pads under town centre and houses, none under the pier");
        Assert.True(a.Buildings.Get(pier.Id) != null, "the pier stays");
        foreach (var b in new[] { tc, house, low })
        {
            var f = b.GetFootprint();
            float h0 = a.GroundAt(f.X0 + 0.5, f.Z0 + 0.5), h1 = a.GroundAt(f.X1 - 0.5, f.Z1 - 0.5);
            Assert.True(Math.Abs(h0 - h1) < 0.05f && h0 > 1f, $"#{b.Id} stands flat and dry ({h0:0.00} / {h1:0.00})");
        }
        Assert.True(StandSpots.Standable(a.GroundAt, unit.X, unit.Z) && Math.Abs(unit.X - 21) < 6, $"the worker steps off the cliff ({unit.X:0.0}, {unit.Z:0.0})");
        Assert.True(StandSpots.Standable(a.GroundAt, swimmer.X, swimmer.Z) && tc.GetFootprint().DistanceTo(swimmer.X, swimmer.Z) is > 0.2 and < 40, $"far out at sea: beside the town centre ({swimmer.X:0.0}, {swimmer.Z:0.0})");
        Assert.True(stays.X == 5 && stays.Z == -20, "who stands well stays");
        Assert.True(a.Piles.All.All(p => a.GroundAt(p.X, p.Z) > 0.2f) && a.Piles.All.Sum(p => p.Items.Sum(i => i.Count)) == 4, "the stones lie on land");
        Assert.Equal(1, a.FloatBoatsOnNewGround(), "the boat moves");
        Assert.True(a.GroundAt(boat.X, boat.Z) < -1.2f, "into the water");
        var again = a.AdoptNewGround();
        Assert.True(again.UnitsMoved + again.PilesMoved == 0 && a.FloatBoatsOnNewGround() == 0, $"a second time nothing moves ({again})");
    }

    static void MineSnap()
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        var mine = BuildingDatabase.Get(MineRules.Mine);
        // A face rising to the north (−Z) at z 20..18: the mine must stand south of it, portal to the south (+Z, rotation 2).
        float Ground(double x, double z) => z > 20 ? 5f : z < 18 ? 12f : 5f + (float)(20 - z) * 3.5f;
        var spot = MineRules.SnapToCliff(mine, 10, 23, 0, Ground);
        Assert.True(spot != null, "snapped near the face");
        var s = spot.Value;
        var f = Footprint.Of(mine, s.X, s.Z, s.Rotation);
        Assert.Equal(2, s.Rotation, "portal faces away from the face (south)");
        Assert.True(f.Z0 >= 20 && f.Z0 <= 21, $"back edge at the foot of the face (z0 {f.Z0})");
        Assert.True(s.Rise >= MineRules.MinFaceRise, $"face rises {s.Rise:0.0} m");
        Assert.Equal(null, MineRules.PlacementProblem(mine, f, s.Rotation, Ground), "the authority's mine rule accepts the spot");
        Assert.True(MineRules.FaceRise(new Building { Def = mine.Id, X = s.X, Z = s.Z, Rotation = s.Rotation }, mine, Ground) >= MineRules.MinFaceRise, "the view sets it into the face");
        // Flat ground: no snap.
        Assert.True(MineRules.SnapToCliff(mine, 10, 23, 0, (x, z) => 5f) == null, "no face, no snap");
        // A taken spot is skipped.
        var free = MineRules.SnapToCliff(mine, 10, 23, 0, Ground, (x, z, rot) => x != s.X || z != s.Z || rot != s.Rotation);
        Assert.True(free != null && (free.Value.X != s.X || free.Value.Z != s.Z), "a taken spot is skipped");
        // The richness hook (agent E's ore rule) pulls the choice towards richer ground.
        var rich = MineRules.SnapToCliff(mine, 10, 23, 0, Ground, richness: (x, z) => x > 12 ? 1 : 0);
        Assert.True(rich != null && rich.Value.X + mine.SizeX * 0.5 > 12, $"richer side preferred ({rich?.X})");

        // Real cliffs of the generator (straight and oblique): the pointer 3 m in front of the foot snaps.
        var g = new WorldGenerator(4242, 10000, 10000);
        var r = new Random(5);
        int tried = 0, snapped = 0;
        for (int i = 0; i < 400000 && tried < 40; i++)
        {
            double x = Math.Floor(g.MinX + 10000 * (0.2 + 0.6 * r.NextDouble())), z = Math.Floor(g.MinZ + 10000 * (0.2 + 0.6 * r.NextDouble()));
            float h = g.Height(x, z);
            if (h < 3f || h > 90f) continue;
            double a = r.NextDouble() * Math.Tau, ux = Math.Cos(a), uz = Math.Sin(a);
            if (g.Height(x + ux * 6, z + uz * 6) - h < 5f) continue;
            bool flat = true;
            for (int d = 1; d <= 10 && flat; d++) flat = Math.Abs(g.Height(x - ux * d, z - uz * d) - h) < 0.4f;
            if (!flat) continue;
            tried++;
            if (MineRules.SnapToCliff(mine, (int)Math.Floor(x - ux * 3 - 2), (int)Math.Floor(z - uz * 3 - 2), 0, (px, pz) => g.Height(px, pz)) != null) snapped++;
        }
        Console.WriteLine($"  mine snap on generated cliffs: {snapped} of {tried}");
        Assert.True(tried >= 20 && snapped >= tried * 0.8, $"snapped at {snapped} of {tried} generated cliffs");
    }

}
