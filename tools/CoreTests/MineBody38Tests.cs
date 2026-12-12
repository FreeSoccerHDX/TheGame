using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.CoreTests;

/// <summary>
/// 0.38 (agent D) mine body: the rock fill between a mine's back edge and the wall behind it (MineBodyRules) is solid.
/// Synthetic walls per rotation: the fill depth follows the wall, columns without a wall within FaceDepth stay open, a wall
/// right at the edge needs no fill, other buildings / upper levels have none, and a path search never crosses the fill.
/// </summary>
public static class MineBody38Tests
{
    public static void Register(Action<string, Action> add)
    {
        add("mine38: fill boxes behind a mine follow the wall for all 4 rotations (depth, shoulders, merged into one box)", Rotations);
        add("mine38: no fill on open ground, with the wall right at the back edge, for other buildings, upper levels; columns without a wall stay open", Open);
        add("mine38: a path search from one side of the fill to the other goes around the mine, never through the rock fill", PathAround);
        add("mine38: building placement refuses the rock fill behind a mine, and a new mine whose fill would cover a building", Placement);
        add("mine38: a terrain edit (levelling, ramp) drops the cached fill boxes; the new ground gives the new fill", CacheFollowsEdits);
        add("mine38: nobody is left in the rock fill: the terrain conversion's safe spot skips it, a finished mine steps workers out of it", NobodyInFill);
    }

    static BuildingDef LoadMine()
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        return BuildingDatabase.Get(MineRules.Mine);
    }

    /// <summary>Distance behind the back edge (negative = in front of it) and offset along it, for a mine footprint.</summary>
    static (double Behind, double Along) Local(Footprint f, int rotation, double x, double z)
    {
        var (bx, bz) = MineBodyRules.Back(rotation);
        if (bz > 0) return (z - f.Z1, x - f.X0);
        if (bz < 0) return (f.Z0 - z, x - f.X0);
        if (bx > 0) return (x - f.X1, z - f.Z0);
        return (f.X0 - x, z - f.Z0);
    }

    /// <summary>Flat ground (2 m) with a wall (10 m) starting <paramref name="gap"/> m behind the back edge where <paramref name="where"/> holds.</summary>
    static Func<double, double, float> Wall(Footprint f, int rotation, double gap, Func<double, bool> where = null, double farGap = 99) =>
        (x, z) =>
        {
            var (behind, along) = Local(f, rotation, x, z);
            double g = where == null || where(along) ? gap : farGap;
            return behind >= g ? 10f : 2f; // above the water level
        };

    static void Rotations()
    {
        var def = LoadMine();
        for (int r = 0; r < 4; r++)
        {
            var b = new Building { Def = MineRules.Mine, X = 10, Z = 20, Rotation = r };
            var f = b.GetFootprint(def);
            var ground = Wall(f, r, 2);
            var boxes = MineBodyRules.BoxesOf(b, def, ground);
            int along = MineBodyRules.Back(r).Z != 0 ? f.W : f.D;
            Assert.Equal(1, boxes.Count, $"rotation {r}: one merged box");
            var box = boxes[0];
            Assert.Equal((along + 2) * 2, box.W * box.D, $"rotation {r}: (edge + 2 shoulders) × 2 cells");
            Assert.True(!box.Overlaps(f), $"rotation {r}: the fill lies outside the footprint");
            // Every cell centre of the box is 0..2 m behind the edge and up to one cell beside it.
            for (int x = box.X0; x < box.X1; x++)
                for (int z = box.Z0; z < box.Z1; z++)
                {
                    var (behind, al) = Local(f, r, x + 0.5, z + 0.5);
                    Assert.True(behind > 0 && behind < 2 && al > -1 && al < along + 1, $"rotation {r}: cell {x},{z} behind {behind} along {al}");
                }
            Assert.True(MineBodyRules.InBody(b, def, ground, box.CenterX, box.CenterZ), $"rotation {r}: InBody in the fill");
            var (fx, fz) = MineRules.Front(r);
            Assert.True(!MineBodyRules.InBody(b, def, ground, f.CenterX + fx * 3, f.CenterZ + fz * 3), $"rotation {r}: the yard in front is free");
            // Deeper gap: deeper fill, capped by MaxFill.
            Assert.Equal((along + 2) * 3, MineBodyRules.Boxes(f, r, Wall(f, r, 3)).Sum(x => x.W * x.D), $"rotation {r}: gap 3 m, depth 3");
            Assert.Equal((along + 2) * 3, MineBodyRules.Boxes(f, r, Wall(f, r, MineBodyRules.MaxFill - 1)).Sum(x => x.W * x.D), $"rotation {r}: gap FaceDepth − 1");
        }
    }

    static void Open()
    {
        var def = LoadMine();
        var b = new Building { Def = MineRules.Mine, X = 0, Z = 0, Rotation = 0 };
        var f = b.GetFootprint(def);
        Assert.Equal(0, MineBodyRules.Boxes(f, 0, (_, _) => 2f).Count, "flat ground: no wall, no fill");
        Assert.Equal(0, MineBodyRules.Boxes(f, 0, Wall(f, 0, 0)).Count, "wall right at the back edge: nothing to fill");
        Assert.Equal(0, MineBodyRules.Boxes(f, 0, Wall(f, 0, MineBodyRules.MaxFill + 2)).Count, "wall beyond FaceDepth: open");
        // Wall 2 m behind only for the first 3 m along the edge, far behind elsewhere: those columns stay open.
        var part = MineBodyRules.Boxes(f, 0, Wall(f, 0, 2, al => al < 3));
        Assert.Equal(1, part.Count, "partial wall: one box");
        Assert.Equal((f.X0 - 1, 4, 2), (part[0].X0, part[0].W, part[0].D), "partial wall: shoulder + 3 columns, depth 2");
        var ground = Wall(f, 0, 2);
        Assert.Equal(0, MineBodyRules.BoxesOf(new Building { Def = MineRules.Mine, X = 0, Z = 0, Level = 1 }, def, ground).Count, "upper level: none");
        var other = BuildingDatabase.Get("building.furnace");
        Assert.Equal(0, MineBodyRules.BoxesOf(new Building { Def = "building.furnace", X = 0, Z = 0 }, other, ground).Count, "not a mine: none");
        Assert.Equal(0, MineBodyRules.BoxesOf(null, def, ground).Count, "no building: none");
    }

    static void PathAround()
    {
        var def = LoadMine();
        var store = new BuildingStore();
        var b = store.Add(new Building { Def = MineRules.Mine, X = 0, Z = 0, Rotation = 0, Team = 1 });
        var f = b.GetFootprint(def);
        var ground = Wall(f, 0, 2);
        var boxes = MineBodyRules.BoxesOf(b, def, ground);
        Assert.True(boxes.Count == 1, "the fill exists");
        var box = boxes[0];
        double sx = box.X0 - 2, gx = box.X1 + 2, z = box.CenterZ;
        var world = new NavWorld { Ground = ground, Buildings = store };
        var s = NavSearch.Run(world, sx, z, 2f, 0, false, gx, z);
        Assert.Equal(NavStatus.Found, s.Status, "a way around exists");
        double px = sx, pz = z;
        foreach (var p in s.Path)
        {
            double len = Math.Sqrt((p.X - px) * (p.X - px) + (p.Z - pz) * (p.Z - pz));
            for (double t = 0; t <= len; t += 0.1)
            {
                double x = px + (p.X - px) * t / Math.Max(len, 1e-9), zz = pz + (p.Z - pz) * t / Math.Max(len, 1e-9);
                Assert.True(!MineBodyRules.InBody(b, def, ground, x, zz), $"path point {x:0.0},{zz:0.0} lies in the mine body");
            }
            px = p.X;
            pz = p.Z;
        }
        Assert.True(s.Path.Min(p => p.Z) < f.Z0, "the path goes round the front of the mine");
    }

    static void Placement()
    {
        var def = LoadMine();
        var store = new BuildingStore();
        var mine = store.Add(new Building { Def = MineRules.Mine, X = 0, Z = 0, Rotation = 0, Team = 1 });
        var f = mine.GetFootprint(def);
        var ground = Wall(f, 0, 3); // 3 cells of fill: a 2×2 building fits on it below the wall
        var box = MineBodyRules.BoxesOf(mine, def, ground)[0];
        var hut = BuildingDatabase.Get("building.furnace"); // 2×2
        Assert.Equal(null, GameAuthority.PlacementProblem(hut, 20, -20, 0, ground, null, null, new BuildingStore()), "the furnace fits on open flat ground");
        Assert.Equal(BuildRules.TextNoRoom, GameAuthority.PlacementProblem(hut, box.X0 + 1, box.Z0, 0, ground, null, null, store), $"{hut.Id} on the rock fill");
        Assert.Equal(BuildRules.TextNoRoom, GameAuthority.PlacementProblem(hut, box.X0 - 1, box.Z0, 0, ground, null, null, store), $"{hut.Id} half on the shoulder fill");
        Assert.Equal(null, GameAuthority.PlacementProblem(hut, box.X0 + 1, f.Z0 - 5, 0, ground, null, null, store), $"{hut.Id} in front of the mine is fine");
        // A new mine whose fill would cover an existing building at the wall foot.
        var store2 = new BuildingStore();
        var g2 = Wall(f, 0, 3);
        var other = store2.Add(new Building { Def = hut.Id, X = f.X0 + 1, Z = f.Z1, Rotation = 0, Team = 1 });
        Assert.True(MineBodyRules.BlocksPlacement(other, hut, def, f, 0, g2), "the new mine's fill covers the building");
        Assert.Equal(BuildRules.TextNoRoom, GameAuthority.PlacementProblem(def, 0, 0, 0, g2, null, null, store2), "mine refused");
    }

    static void CacheFollowsEdits()
    {
        var def = LoadMine();
        var b = new Building { Def = MineRules.Mine, X = 0, Z = 0, Rotation = 0 };
        var f = b.GetFootprint(def);
        double gap = 2;
        Func<double, double, float> ground = (x, z) => z - f.Z1 >= gap ? 10f : 2f;
        Assert.Equal(2, MineBodyRules.BoxesOf(b, def, ground)[0].D, "fill 2 deep");
        gap = 3; // the ground changed (as by an edit), the cache still holds the old fill
        Assert.Equal(2, MineBodyRules.BoxesOf(b, def, ground)[0].D, "cached until an edit is announced");
        var edits = new TerrainEditStore();
        int rev = TerrainEditStore.AnyRevision;
        edits.Upsert(new TerrainEdit { Id = 1, X0 = 0, Z0 = 6, X1 = 5, Z1 = 6, H0 = 0, H1 = 0, Done = true });
        Assert.True(TerrainEditStore.AnyRevision != rev, "the edit bumps the revision");
        Assert.Equal(3, MineBodyRules.BoxesOf(b, def, ground)[0].D, "fill 3 deep after the edit");
    }
    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            facts = default;
            return false;
        }
    }

    static void NobodyInFill()
    {
        var def = LoadMine();
        var probe = new Building { Def = MineRules.Mine, X = 0, Z = 0, Rotation = 0 };
        var f = probe.GetFootprint(def);
        var ground = Wall(f, 0, 3); // 3 m of flat fill between the back edge and the wall
        var box = MineBodyRules.BoxesOf(probe, def, ground)[0];
        double cx = (box.X0 + box.X1) * 0.5, cz = (box.Z0 + box.Z1) * 0.5;
        Func<double, double, bool> solid = (x, z) => box.Contains(x, z);
        Assert.True(TerrainMigrationRules.Standable(ground, cx, cz), "flat fill ground passes the height/slope check alone");
        Assert.True(!TerrainMigrationRules.Standable(ground, cx, cz, 0f, solid), "but not with the rock fill");
        var spot = TerrainMigrationRules.SafeSpot(ground, cx, cz, null, 30, 0f, solid);
        Assert.True(spot is { } s0 && !box.Contains(s0.X, s0.Z) && TerrainMigrationRules.Standable(ground, s0.X, s0.Z),
            $"the conversion moves a figure out of the fill ({spot?.X:0.0}, {spot?.Z:0.0})");

        // The authority: a mine finished over a worker standing in its fill (and one in its footprint) puts both outside.
        var a = new GameAuthority(new WorldChanges(9) { Now = 100 }, new PileStore(), new NoNodes()) { GroundAt = ground, Events = new EventBus() };
        var mine = a.Buildings.Add(new Building { Def = MineRules.Mine, X = 0, Z = 0, Rotation = 0, Team = 1, Owner = "village", Construction = 0f });
        Assert.True(a.InMineFill(cx, cz, UnitRules.Radius), "InMineFill sees the fill");
        long inFill = a.SpawnWorker(1, cx, cz), inFoot = a.SpawnWorker(1, f.CenterX, f.CenterZ);
        (a.Units.Get(inFill).X, a.Units.Get(inFill).Z) = (cx, cz);
        (a.Units.Get(inFoot).X, a.Units.Get(inFoot).Z) = (f.CenterX, f.Z1 - 0.4); // near the back edge: its nearest side is the fill
        a.AddBuildWork(mine.Id, 1e6);
        Assert.True(a.Buildings.Get(mine.Id).Construction == null, "mine finished");
        foreach (long id in new[] { inFill, inFoot })
        {
            var u = a.Units.Get(id);
            Assert.True(!a.InMineFill(u.X, u.Z, UnitRules.Radius) && f.DistanceTo(u.X, u.Z) >= UnitRules.Radius,
                $"worker #{id} stands outside the mine and its fill ({u.X:0.00}, {u.Z:0.00}; fill {box.X0},{box.Z0}..{box.X1},{box.Z1})");
        }
    }
}
