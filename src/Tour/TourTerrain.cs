using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks;

// Terrain shape for building (0.13): single-player tour step "terrain".
public partial class Main
{
    /// <summary>
    /// Single-player tour step (--shots): wide shots of the lowland, the hills and the terraced
    /// mountains ("terrain_tiefland", "terrain_huegel", "terrain_terrassen", "terrain_gebirge"), the
    /// buildable share of each, a workbench on a high plateau (foundation as on flat land), the hero
    /// and a worker walking up a cliff band through a passage, and the hero stopped by a cliff without
    /// one. Prints "[auto] terrain: … ok=…".
    /// </summary>
    async Task TourTerrain(string dir)
    {
        var p = _world?.Player;
        var gen = _world?.Generator;
        var inv = _authority?.InventoryOf(NetConst.HostNetId);
        if (p == null || gen == null || inv == null)
        {
            GD.Print("[auto] terrain: setup ok=False (no player, generator or authority)");
            return;
        }
        try
        {
            // Everything is searched around the town centre, not around the hero: where the step before left him must not
            // choose another mountain.
            var home = _session.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && VillageRules.TeamOf(b) == VillageRules.DefaultTeam);
            double hx = home?.GetFootprint().CenterX ?? p.WorldX, hz = home?.GetFootprint().CenterZ ?? p.WorldZ;

            // Lowland around the start.
            double low = BuildableShare(gen, hx, hz, 150, 0f, 60f, out int lowN); // 0.35: the start flat may sit on a higher level
            await TerrainShot(dir, "terrain_tiefland", hx, hz, 140f, 38f, 0.7f);
            GD.Print(Inv($"[auto] terrain: lowland around ({hx:0}, {hz:0}): {low:P0} of {lowN} spots take a 4×4 building ok={low >= 0.75}")); // 0.37: 75 % (the sample follows the hero's start, which moved with the bigger town centre; full runs saw 80–86 %, so 80 % was borderline)

            // Hills: 30–60 m, away from cliffs.
            var hill = FindPlace(h => h > 32f && h < 55f) ?? (hx, hz);
            double hills = BuildableShare(gen, hill.X, hill.Z, 120, 25f, 65f, out int hillN);
            await TerrainShot(dir, "terrain_huegel", hill.X, hill.Z, 150f, 34f, 2.2f);
            GD.Print(Inv($"[auto] terrain: hills at ({hill.X:0}, {hill.Z:0}), h={gen.Height(hill.X, hill.Z):0}: {hills:P0} of {hillN} spots buildable ok={hillN == 0 || hills >= 0.6}"));

            // A plateau high up with a cliff next to it.
            var plat = FindPlateau(gen, hx, hz);
            if (plat is not { } pl)
            {
                GD.Print("[auto] terrain: no terraced mountain found ok=False");
                return;
            }
            double mountains = BuildableShare(gen, pl.X, pl.Z, 200, 60f, 400f, out int mtnN);
            int cliffs = 0;
            for (int i = -20; i <= 20; i++)
            for (int j = -20; j <= 20; j++)
                if (Grade(gen, pl.X + i * 5, pl.Z + j * 5) > PlayerCharacter.MaxGrade) cliffs++;
            float yaw = Mathf.Atan2((float)(pl.CX - pl.X), (float)(pl.CZ - pl.Z));
            await TerrainShot(dir, "terrain_terrassen", pl.X, pl.Z, 70f, 26f, yaw + Mathf.Pi);
            await TerrainShot(dir, "terrain_gebirge", pl.X, pl.Z, 230f, 40f, yaw + Mathf.Pi);
            GD.Print(Inv($"[auto] terrain: plateau at ({pl.X:0}, {pl.Z:0}) h={gen.Height(pl.X, pl.Z):0.0}, cliff {pl.Drop:0} m high {Dist(pl.X, pl.Z, pl.CX, pl.CZ):0} m away; mountains around: {mountains:P0} of {mtnN} spots buildable, {cliffs} of 1681 too steep to walk ok={mountains >= 0.3 && cliffs > 0}"));

            // A workbench on the plateau stands like on flat land.
            await BuildOnPlateau(dir, pl.X, pl.Z, inv);

            // The hero through a passage up a cliff band, a worker too; a cliff without passage stops the hero.
            await CliffWalks(dir, gen, pl.X, pl.Z);

            // High mountains: terraces up to the snow.
            var high = FindPlace(h => h > 125f, near: (pl.X, pl.Z));
            if (high is { } hi)
            {
                double highShare = BuildableShare(gen, hi.X, hi.Z, 150, 90f, 400f, out int highN);
                await TerrainShot(dir, "terrain_hochgebirge", hi.X, hi.Z, 220f, 32f, 0.4f);
                GD.Print(Inv($"[auto] terrain: high mountains at ({hi.X:0}, {hi.Z:0}) h={gen.Height(hi.X, hi.Z):0}: {highShare:P0} of {highN} spots above 90 m buildable ok={highN == 0 || highShare >= 0.25}"));
            }
        }
        catch (Exception e)
        {
            GD.Print($"[auto] terrain: exception {e.Message} ok=False");
        }
    }

    async Task TerrainShot(string dir, string name, double x, double z, float distance, float pitch, float yaw)
    {
        _world.TeleportPlayer(x, z);
        _world.Rig.RotateTo(yaw);
        _world.Rig.ZoomTo(distance, pitch);
        _world.Rig.SnapToTarget();
        await Frames(2);
        await Wait(1.0);
        await WaitUntil(() => _world.Terrain.IsSettled, 30);
        await Wait(0.6);
        await Shot(dir, name);
    }

    static float Grade(WorldGenerator gen, double x, double z)
    {
        float gx = (gen.Height(x + 0.5, z) - gen.Height(x - 0.5, z)), gz = (gen.Height(x, z + 0.5) - gen.Height(x, z - 0.5));
        return Mathf.Sqrt(gx * gx + gz * gz);
    }

    static float Span(WorldGenerator gen, double x, double z, int n)
    {
        float lo = float.MaxValue, hi = float.MinValue;
        for (int a = 0; a <= n; a++)
        for (int b = 0; b <= n; b++)
        {
            float h = gen.Height(x + a, z + b);
            lo = Math.Min(lo, h);
            hi = Math.Max(hi, h);
        }
        return hi - lo;
    }

    /// <summary>Share of grid spots (every 6 m within <paramref name="radius"/>, height in [lo, hi)) where a 4×4 footprint passes BuildRules.MaxSlope.</summary>
    static double BuildableShare(WorldGenerator gen, double cx, double cz, double radius, float lo, float hi, out int count)
    {
        int n = 0, ok = 0;
        for (double x = -radius; x <= radius; x += 6)
        for (double z = -radius; z <= radius; z += 6)
        {
            if (x * x + z * z > radius * radius) continue;
            double px = Math.Floor(cx + x), pz = Math.Floor(cz + z);
            float h = gen.Height(px, pz);
            if (h < Math.Max(lo, 0.5f) || h >= hi) continue;
            n++;
            if (Span(gen, px, pz, 4) <= BuildRules.MaxSlope) ok++;
        }
        count = n;
        return n == 0 ? 0 : (double)ok / n;
    }

    /// <summary>A flat 8×8 spot above 60 m with a cliff (at least 6 m drop, steeper than walkable) within 30 m.</summary>
    static (double X, double Z, double CX, double CZ, float Drop)? FindPlateau(WorldGenerator gen, double cx, double cz)
    {
        for (double r = 0; r < 9000; r += 24)
        {
            int samples = Math.Max(1, (int)(Math.PI * 2 * r / 24));
            for (int i = 0; i < samples; i++)
            {
                double a = i * Math.PI * 2 / samples;
                double x = Math.Floor(cx + Math.Cos(a) * r), z = Math.Floor(cz + Math.Sin(a) * r);
                if (!gen.InBounds(x, z)) continue;
                float h = gen.Height(x, z);
                if (h < 60f || h > 140f || Span(gen, x - 4, z - 4, 8) > 0.5f) continue;
                for (int k = 0; k < 16; k++)
                {
                    double b = k * Math.PI / 8;
                    for (double d = 10; d <= 30; d += 2)
                    {
                        double qx = x + Math.Cos(b) * d, qz = z + Math.Sin(b) * d;
                        float drop = h - gen.Height(qx, qz);
                        if (drop > 6f && Grade(gen, qx, qz) > PlayerCharacter.MaxGrade) return (x, z, qx, qz, drop);
                    }
                }
            }
        }
        return null;
    }

    async Task BuildOnPlateau(string dir, double x, double z, Inventory inv)
    {
        var p = _world.Player;
        var def = BuildingDatabase.Get("building.workbench");
        var menu = _hud.Build;
        var store = _session.Buildings;
        var view = _world.Buildings;
        _world.TeleportPlayer(x, z + 4);
        await Frames(3);
        foreach (var c in def.Cost) inv.Add(c.Item, c.Amount);
        menu.Open();
        menu.Select(def.Id);
        menu.RotateTo(0); // 0.44: bounded
        (int X, int Z)? spot = null;
        for (int r = 0; r <= 4 && spot == null; r++)
        for (int dx = -r; dx <= r && spot == null; dx++)
        for (int dz = -r; dz <= r && spot == null; dz++)
        {
            int sx = (int)x + dx - 1, sz = (int)z + dz - 1;
            if (Footprint.Of(def, sx, sz, 0).Contains(p.WorldX, p.WorldZ)) continue;
            if (menu.CheckPlacement(def, sx, sz, 0) == null) spot = (sx, sz);
        }
        if (spot is not { } sp)
        {
            menu.Close();
            GD.Print(Inv($"[auto] terrain: no free spot for a workbench on the plateau at ({x:0}, {z:0}) ok=False"));
            return;
        }
        string problem = menu.PlaceAt(sp.X, sp.Z);
        await WaitFor(() => store.All.Any(b => b.Def == def.Id && b.X == sp.X && b.Z == sp.Z), 3);
        menu.SetMode(Gnomeworks.UI.BuildMenu.Mode.None);
        menu.Close();
        await Frames(3);
        var built = store.All.FirstOrDefault(b => b.Def == def.Id && b.X == sp.X && b.Z == sp.Z);
        if (built == null)
        {
            GD.Print(Inv($"[auto] terrain: workbench on the plateau at ({sp.X}, {sp.Z}) failed '{problem}' ok=False"));
            return;
        }
        var (lo, hi) = Foundations.GroundSpan(built.GetFootprint(def), p.GroundAt);
        float floor = view.FloorShown(built.Id), depth = view.FoundationDepth(built.Id);
        // 0.35: plateaus are flat to a few cm, where no foundation is drawn at all.
        bool ok = Mathf.Abs(floor - hi) < 0.01f && hi - lo <= BuildRules.MaxSlope && floor - depth <= lo + 0.05f;
        _world.Rig.ZoomTo(14f, 35f);
        await Wait(1.0);
        await Shot(dir, "terrain_plateau_bau");
        GD.Print(Inv($"[auto] terrain: workbench #{built.Id} on the plateau at ({sp.X}, {sp.Z}): ground {lo:0.00}..{hi:0.00}, floor {floor:0.00}, foundation {depth:0.00} m ok={ok}"));
    }

    /// <summary>Cliffs near (x, z) (steeper than walkable over 3 m) with the way from 10 m below to 10 m above.</summary>
    IEnumerable<(double SX, double SZ, double TX, double TZ, NavSearch Nav)> Cliffs(WorldGenerator gen, double x, double z)
    {
        var p = _world.Player;
        var nav = new NavWorld { Ground = p.GroundAt, MaxGrade = PlayerCharacter.MaxGrade };
        var rnd = new Random(13);
        for (int i = 0; i < 20000; i++)
        {
            double r = 20 + rnd.NextDouble() * (i < 6000 ? 400 : 1200), a = rnd.NextDouble() * Math.PI * 2;
            double cx = Math.Floor(x + Math.Cos(a) * r), cz = Math.Floor(z + Math.Sin(a) * r);
            if (!gen.InBounds(cx, cz) || gen.Height(cx, cz) < 30f) continue;
            float gx = (gen.Height(cx + 1.5, cz) - gen.Height(cx - 1.5, cz)) / 3f, gz = (gen.Height(cx, cz + 1.5) - gen.Height(cx, cz - 1.5)) / 3f;
            float grade = Mathf.Sqrt(gx * gx + gz * gz);
            if (grade < 1.6f) continue;
            double ux = gx / grade, uz = gz / grade;
            double sx = cx - ux * 10, sz = cz - uz * 10, tx = cx + ux * 10, tz = cz + uz * 10;
            if (gen.Height(tx, tz) - gen.Height(sx, sz) < 6f) continue;
            if (_world.Resources.Near(sx, sz, 3).Count > 0 || _world.Resources.Near(tx, tz, 3).Count > 0) continue;
            var s = NavSearch.Run(nav, sx, sz, p.GroundAt(sx, sz), 0, false, tx, tz, budget: 60000);
            yield return (sx, sz, tx, tz, s);
        }
    }

    async Task CliffWalks(string dir, WorldGenerator gen, double x, double z)
    {
        var p = _world.Player;
        (double SX, double SZ, double TX, double TZ, NavSearch Nav)? open = null, closed = null;
        var heroNav = new NavWorld { Ground = p.GroundAt, MaxGrade = PlayerCharacter.MaxGrade };
        int tried = 0, full = 0;
        // The search above knows only the ground. With the trees and rocks there (loaded around the hero) the passage must still
        // be open, or he and the worker go a long way round the mountain.
        async Task<bool> PassageFree(double sx, double sz, double tx, double tz, double length)
        {
            _world.TeleportPlayer(sx, sz);
            await Frames(3);
            await WaitUntil(() => _world.Terrain.IsSettled, 20);
            p.WalkTo(tx, tz);
            await WaitFor(() => p.PathPoints.Count > 0 || !p.HasTarget, 5);
            double way = 0, ax = sx, az = sz;
            foreach (var q in p.PathPoints)
            {
                way += Dist(ax, az, q.X, q.Z);
                (ax, az) = (q.X, q.Z);
            }
            p.ClearTarget();
            bool free = way > 0 && way < length + 15 && Dist(ax, az, tx, tz) < 2;
            if (!free) full++;
            return free;
        }
        foreach (var c in Cliffs(gen, x, z))
        {
            if (open == null && c.Nav.Status == NavStatus.Found && c.Nav.Length < 90 && full < 12 && await PassageFree(c.SX, c.SZ, c.TX, c.TZ, c.Nav.Length)) open = c;
            // 0.40: the hero searches much farther than units: only a cliff he finds no way round either.
            if (closed == null && c.Nav.Status == NavStatus.Partial && tried++ < 8 && NavSearch.RunHero(heroNav, c.SX, c.SZ, p.GroundAt(c.SX, c.SZ), 0, false, c.TX, c.TZ).Status == NavStatus.Partial) closed = c;
            if (open != null && closed != null) break;
        }
        if (open is not { } o)
        {
            GD.Print($"[auto] terrain: no cliff with a passage found nearby ({full} passages full of trees or rocks) ok=False");
            return;
        }
        // The hero walks up through the passage.
        _world.TeleportPlayer(o.SX, o.SZ);
        _world.Rig.ZoomTo(40f, 40f);
        await Frames(3);
        await WaitUntil(() => _world.Terrain.IsSettled, 20);
        float h0 = p.Elevation, top = p.GroundAt(o.TX, o.TZ);
        int searches0 = p.PathSearches, repaths0 = p.Repaths;
        p.WalkTo(o.TX, o.TZ);
        await WaitUntil(() => !p.HasTarget, 60);
        double left = Dist(p.WorldX, p.WorldZ, o.TX, o.TZ);
        GD.Print(Inv($"[auto] terrain: hero up the cliff band at ({o.SX:0}, {o.SZ:0}) through a passage (path {o.Nav.Length:0} m for 20 m straight): rose {p.Elevation - h0:0.0} of {top - h0:0.0} m, {left:0.0} m from the target (hero search {p.LastPathStatus}, {p.PathSearches - searches0} searches, {p.Repaths - repaths0} repaths) ok={left < 1.0 && p.Elevation - h0 > (top - h0) - 0.5f}"));

        // A worker the same way (sent from the bottom with a move order).
        int team = _authority.TeamOf(NetConst.HostNetId);
        long id = _authority.SpawnWorker(team, o.SX, o.SZ);
        var u = _session.Units.Get(id);
        bool ordered = u != null && _authority.OrderUnits(NetConst.HostNetId, new UnitOrderCommand(new List<long> { id }, UnitOrder.Move, o.TX, o.TZ)) > 0;
        await WaitFor(() => u != null && u.Order == UnitOrder.Idle, 60);
        double uLeft = u == null ? 999 : Dist(u.X, u.Z, o.TX, o.TZ);
        await Shot(dir, "terrain_durchgang");
        GD.Print(Inv($"[auto] terrain: worker #{id} up the same passage: ordered {ordered}, {uLeft:0.0} m from the target, idle {u?.Order == UnitOrder.Idle} ok={ordered && uLeft < 3.0}"));

        if (closed is not { } c2)
        {
            GD.Print("[auto] terrain: every cliff nearby has a passage (none to test blocking)");
            return;
        }
        _world.TeleportPlayer(c2.SX, c2.SZ);
        await Frames(3);
        await WaitUntil(() => _world.Terrain.IsSettled, 20);
        float b0 = p.Elevation, btop = p.GroundAt(c2.TX, c2.TZ);
        p.WalkTo(c2.TX, c2.TZ);
        await WaitUntil(() => !p.HasTarget, 30);
        GD.Print(Inv($"[auto] terrain: cliff without passage at ({c2.SX:0}, {c2.SZ:0}): hero rose {p.Elevation - b0:0.0} of {btop - b0:0.0} m, stopped {Dist(p.WorldX, p.WorldZ, c2.TX, c2.TZ):0.0} m away ok={p.Elevation < btop - 3f}"));
    }
}
