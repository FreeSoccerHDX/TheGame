using System;
using System.IO;
using System.Linq;
using ModularSandbox.Game;
using ModularSandbox.World;

namespace ModularSandbox.CoreTests;

/// <summary>0.38 real caves: the 3D shape (walls, ceiling, floor), its mesh and decoration (CaveShape, CaveMesher, CaveDecor).</summary>
public static class Cave38Tests
{
    const int Seed = 1234;

    public static void Register(Action<string, Action> add)
    {
        add("caves 0.38: the cave mesh and decoration are deterministic for a world seed (same hash in two generators) and differ between caves", Deterministic);
        add("caves 0.38: the floor stays flat along the walking line (gentle bumps under the climb limit), the ground under the walls", Floor);
        add("caves 0.38: no rock over the floor cells below body height, a ceiling above every floor point, walls right behind the cell edges", Rock);
        add("caves 0.38: decoration exists in many kinds, nothing low on the walking line; big stalagmites block, walls push out", Decor);
    }

    static void LoadData()
    {
        EnemyDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "enemies.json")));
        CaveDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "caves.json")));
    }

    static WorldGenerator _gen;
    static WorldGenerator Gen() => _gen ??= new WorldGenerator(Seed, 4096, 4096);

    static void Deterministic()
    {
        LoadData();
        var a = Gen().Caves.Sites;
        var b = new WorldGenerator(Seed, 4096, 4096).Caves.Sites;
        Assert.True(a.Count >= 2, "two caves at least");
        uint first = 0;
        for (int i = 0; i < 2; i++)
        {
            var ma = CaveMesher.Build(a[i].Shape);
            var mb = CaveMesher.Build(b[i].Shape);
            Assert.Equal(ma.Hash, mb.Hash, $"cave {i}: same mesh hash");
            Assert.Equal(ma.Triangles, mb.Triangles, $"cave {i}: same triangles");
            Assert.Equal(a[i].Shape.Decor.Hash, b[i].Shape.Decor.Hash, $"cave {i}: same decoration");
            Assert.True(ma.Triangles > 5000 && ma.Triangles < 250000, $"cave {i}: reasonable triangle count ({ma.Triangles})");
            Assert.True(ma.Parts.Any(p => p.Ceiling) && ma.Parts.Any(p => !p.Ceiling), $"cave {i}: walls and ceiling parts");
            // Every triangle faces the open air (its normal agrees with the density gradient).
            int wrong = 0, all = 0;
            foreach (var p in ma.Parts)
                for (int t = 0; t < p.Indices.Count; t += 3)
                {
                    int i0 = p.Indices[t] * 3, i1 = p.Indices[t + 1] * 3, i2 = p.Indices[t + 2] * 3;
                    float ux = p.Positions[i1] - p.Positions[i0], uy = p.Positions[i1 + 1] - p.Positions[i0 + 1], uz = p.Positions[i1 + 2] - p.Positions[i0 + 2];
                    float vx = p.Positions[i2] - p.Positions[i0], vy = p.Positions[i2 + 1] - p.Positions[i0 + 1], vz = p.Positions[i2 + 2] - p.Positions[i0 + 2];
                    float nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx;
                    float dot = nx * (p.Normals[i0] + p.Normals[i1] + p.Normals[i2]) + ny * (p.Normals[i0 + 1] + p.Normals[i1 + 1] + p.Normals[i2 + 1]) + nz * (p.Normals[i0 + 2] + p.Normals[i1 + 2] + p.Normals[i2 + 2]);
                    all++;
                    if (dot < 0f) wrong++;
                }
            Assert.True(wrong < all / 50, $"cave {i}: triangles face the open side ({wrong}/{all} against the normal)");
            if (i == 0) first = ma.Hash;
            else Assert.True(ma.Hash != first, "caves differ");
        }
    }

    static void Floor()
    {
        LoadData();
        var gen = Gen();
        foreach (var site in gen.Caves.Sites.Take(4))
        {
            var shape = site.Shape;
            Assert.True(shape.Path.Count > 10, $"cave {site.Id}: a walking line ({shape.Path.Count} segments)");
            double maxDev = 0, maxGrade = 0;
            foreach (var (x0, z0, x1, z1) in shape.Path)
            {
                float prev = float.NaN;
                for (int k = 0; k <= 8; k++)
                {
                    double x = site.OriginX + x0 + (x1 - x0) * k / 8.0, z = site.OriginZ + z0 + (z1 - z0) * k / 8.0;
                    float h = TileHeight(gen, x, z);
                    maxDev = Math.Max(maxDev, Math.Abs(h - site.Floor));
                    if (!float.IsNaN(prev)) maxGrade = Math.Max(maxGrade, Math.Abs(h - prev) / (Math.Sqrt((x1 - x0) * (x1 - x0) + (z1 - z0) * (z1 - z0)) / 8.0 + 1e-9));
                    prev = h;
                }
            }
            Assert.True(maxDev <= CaveShape.BumpHeight + 0.01, $"cave {site.Id}: floor within the bumps along the line ({maxDev:0.000} m)");
            Assert.True(maxGrade < 0.3 && maxGrade < WalkRules.MaxGrade, $"cave {site.Id}: gentle floor ({maxGrade:0.00} per m)");
            Assert.True(maxDev > 0.005, $"cave {site.Id}: the floor is not perfectly flat ({maxDev:0.000})");
            // Under the walls the ground stays at floor height up to 1 m into the rock, the rock top 2 m in.
            var (ex, ez) = site.ExitPos;
            Assert.Near(site.Floor, gen.Height(ex, ez), CaveShape.BumpHeight + 0.01, "exit on the floor");
            Assert.Near(site.WallTop, gen.Height(site.OriginX + 1, site.OriginZ + 1), 1e-4, "rock at the margin");
        }
    }

    /// <summary>The ground as the hero samples it (TileBuilder.SurfaceHeight: triangles between whole metres).</summary>
    static float TileHeight(WorldGenerator gen, double x, double z)
    {
        double x0 = Math.Floor(x), z0 = Math.Floor(z);
        float fx = (float)(x - x0), fz = (float)(z - z0);
        float ha = gen.Height(x0, z0), hb = gen.Height(x0 + 1, z0), hc = gen.Height(x0, z0 + 1), hd = gen.Height(x0 + 1, z0 + 1);
        if (fx + fz <= 1f) return ha + (hb - ha) * fx + (hc - ha) * fz;
        return hd + (hc - hd) * (1f - fx) + (hb - hd) * (1f - fz);
    }

    static void Rock()
    {
        LoadData();
        foreach (var site in Gen().Caves.Sites.Take(3))
        {
            var shape = site.Shape;
            var lay = site.Layout;
            int blocked = 0, lowCeiling = 0, checkedPts = 0, wallsOk = 0, wallsAll = 0;
            float minCeil = float.MaxValue;
            for (int cz = 0; cz < lay.Depth; cz++)
            for (int cx = 0; cx < lay.Width; cx++)
            {
                if (!lay.IsFloor(cx, cz)) continue;
                for (int sz = 0; sz < 4; sz++)
                for (int sx = 0; sx < 4; sx++)
                {
                    float lx = (cx + site.Margin + (sx + 0.5f) / 4f) * site.Cell, lz = (cz + site.Margin + (sz + 0.5f) / 4f) * site.Cell;
                    for (float y = 0.05f; y <= CaveShape.BodyTop; y += 0.35f)
                    {
                        checkedPts++;
                        if (shape.Density(lx, y, lz) <= 0f) blocked++;
                    }
                    float ex = lx - shape.ExitX, ez = lz - shape.ExitZ;
                    if (sx % 2 == 0 && sz % 2 == 0 && ex * ex + ez * ez > (CaveShape.ShaftRadius + 0.6f) * (CaveShape.ShaftRadius + 0.6f))
                    {
                        float c = shape.CeilingAt(lx, lz);
                        minCeil = Math.Min(minCeil, c);
                        if (c < CaveShape.BodyTop + 0.2f || c >= CaveShape.Top) lowCeiling++;
                    }
                }
                // Walls: 0.65 m behind a cell edge to the rock there is rock at body height.
                foreach (var (dx, dz) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                {
                    if (lay.IsFloor(cx + dx, cz + dz)) continue;
                    float mx = (cx + site.Margin + 0.5f + dx * 0.5f) * site.Cell + dx * 0.65f, mz = (cz + site.Margin + 0.5f + dz * 0.5f) * site.Cell + dz * 0.65f;
                    for (float y = 0.2f; y < 2.8f; y += 0.5f)
                    {
                        wallsAll++;
                        if (shape.Density(mx, y, mz) < 0f) wallsOk++;
                    }
                }
            }
            Assert.Equal(0, blocked, $"cave {site.Id}: no rock below body height over {checkedPts} floor points");
            Assert.Equal(0, lowCeiling, $"cave {site.Id}: a ceiling above every floor point, high enough (lowest {minCeil:0.00} m)");
            Assert.True(wallsOk >= wallsAll * 0.98, $"cave {site.Id}: rock 0.65 m behind the edges ({wallsOk}/{wallsAll})");
            // Varying height: low corridors and higher halls.
            var room = lay.Rooms.OrderByDescending(r => r.W * r.D).First();
            var (rx, rz) = site.World(room.CenterX, room.CenterZ);
            float hall = shape.CeilingAt((float)(rx - site.OriginX), (float)(rz - site.OriginZ));
            Assert.True(hall > minCeil + 1.2f, $"cave {site.Id}: the biggest hall ({hall:0.0} m) is higher than the lowest passage ({minCeil:0.0} m)");
            // The exit shaft is open to the sky.
            Assert.True(shape.Density(shape.ExitX, CaveShape.Top - 0.3f, shape.ExitZ) > 0f, $"cave {site.Id}: exit shaft open");
        }
    }

    static void Decor()
    {
        LoadData();
        var caves = Gen().Caves;
        foreach (var site in caves.Sites.Take(3))
        {
            var shape = site.Shape;
            var decor = shape.Decor;
            int kinds = Enum.GetValues<CaveDecoKind>().Count(k => decor.Count(k) > 0);
            Assert.True(decor.Items.Count > 300, $"cave {site.Id}: decoration ({decor.Items.Count})");
            Assert.True(kinds >= 9, $"cave {site.Id}: many kinds ({kinds}: {string.Join(", ", Enum.GetValues<CaveDecoKind>().Select(k => $"{k} {decor.Count(k)}"))})");
            foreach (var k in new[] { CaveDecoKind.Web, CaveDecoKind.Vine, CaveDecoKind.Stalactite, CaveDecoKind.Stone, CaveDecoKind.Mushroom })
                Assert.True(decor.Count(k) > 0, $"cave {site.Id}: {k}");
            int onPath = decor.Items.Count(d => d.OnFloor && shape.PathDistance(d.X, d.Z) < 0.85f);
            Assert.Equal(0, onPath, $"cave {site.Id}: nothing low on the walking line");
            int lowOverFloor = decor.Items.Count(d => !d.OnFloor && d.Bottom < CaveShape.BodyTop && site.FloorAt(site.OriginX + d.X, site.OriginZ + d.Z) && shape.S(d.X, d.Z) > 0.8f);
            Assert.Equal(0, lowOverFloor, $"cave {site.Id}: nothing hangs into head height away from the walls");
            foreach (var (px, pz, pr) in shape.Pillars)
            {
                Assert.True(shape.PathDistance((float)px, (float)pz) >= 2.4f, $"cave {site.Id}: pillar off the line");
                Assert.True(caves.WallAt(site.OriginX + px, site.OriginZ + pz, 0.1), "pillars block");
            }
        }
        // Walls push the hero out (round the corners too).
        var s0 = caves.Sites[0];
        var lay = s0.Layout;
        for (int cz = 1; cz < lay.Depth - 1; cz++)
        for (int cx = 1; cx < lay.Width - 1; cx++)
        {
            if (!lay.IsFloor(cx, cz) || lay.IsFloor(cx + 1, cz)) continue;
            var (wx, wz) = s0.World(cx + 1.05, cz + 0.5);
            double x = wx, z = wz;
            Assert.True(caves.PushOut(ref x, ref z, 0.3), "pushed");
            Assert.False(caves.WallAt(x, z, 0.29), $"out of the rock ({x - wx:0.00}, {z - wz:0.00})");
            return;
        }
    }
}
