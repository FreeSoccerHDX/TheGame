using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using static System.FormattableString;

namespace Gnomeworks;

// 0.36 (agent I): a mine needs a rock wall right behind it (MineRules.CliffFit), so the tour and MP steps that place mines
// (mine, upgrades, iron, terrain35) look for a cliff spot near the hero: rings around him, a quick test for a wall nearby,
// then MineRules.SnapToCliff (optionally only on a vein of one kind with a minimum share) and the caller's placement check.
// Plus the single-player tour step "mine36" (key "mine36"): placement refused on flat ground, the snap only right at the wall,
// the model set ~2 m into it (screenshots from three sides), the stored vein, the ore patches on the map.
public partial class Main
{
    /// <summary>How far (m) from the town centre a mine place may lie.</summary>
    const double WallReach = 300;

    /// <summary>A mine spot at a wall: origin cell, rotation (portal away from the wall) and the vein there.</summary>
    public readonly record struct WallSpot(int X, int Z, int Rotation, VeinKind Kind, double Share);

    /// <summary>
    /// 0.36: the nearest mine spot at a rock wall within <paramref name="maxR"/> m of (x, z) that <paramref name="check"/>
    /// (origin x, z, rotation → problem or null) accepts; with <paramref name="kind"/> only on that vein with
    /// <paramref name="minShare"/> or more. Null = none.
    /// </summary>
    WallSpot? MineWallSpot(double x, double z, double maxR, Func<int, int, int, string> check, VeinKind kind = VeinKind.None, double minShare = 0,
        bool besideTownCentre = false, ISet<(int, int)> skip = null)
    {
        var gen = _world?.Generator;
        var def = BuildingDatabase.Get(MineRules.Mine);
        if (gen == null || def == null) return null;
        int seed = _session?.Changes?.Seed ?? gen.Seed;
        float G(double px, double pz) => gen.Height(px, pz);
        Func<double, double, double> rich = null;
        double min = double.NegativeInfinity;
        if (kind != VeinKind.None)
        {
            rich = (rx, rz) => VeinRules.At(seed, rx, rz) is var v && v.Kind == kind ? v.Share : 0;
            min = minShare;
        }
        // Optional: near the town centre (MapPreview --mines: 98 of 100 starts have iron and coal within this reach).
        var tc = besideTownCentre ? _session.Buildings.All.Where(b => b.Def == VillageRules.TownCenter).OrderBy(b => b.GetFootprint().DistanceTo(x, z)).FirstOrDefault() : null; // the hero's own (the nearest)
        var seen = new HashSet<(int, int)>();
        int snaps = 0;
        for (double r = 0; r <= maxR; r += 4)
        {
            int samples = Math.Max(1, (int)(Math.PI * 2 * r / 4));
            for (int i = 0; i < samples; i++)
            {
                double a = i * Math.PI * 2 / samples;
                double px = Math.Floor(x + Math.Cos(a) * r), pz = Math.Floor(z + Math.Sin(a) * r);
                if (!gen.InBounds(px, pz) || !seen.Add(((int)px, (int)pz))) continue;
                float h = G(px, pz);
                if (h < 1f) continue;
                bool wall = false;
                for (int k = 0; k < 8 && !wall; k++)
                    wall = G(px + Math.Cos(k * Math.PI / 4) * 5, pz + Math.Sin(k * Math.PI / 4) * 5) - h >= MineRules.MinFaceRise;
                if (!wall) continue;
                if (++snaps > 3000) return null; // enough searching
                int ox = (int)px - def.SizeX / 2, oz = (int)pz - def.SizeZ / 2;
                var spot = MineRules.SnapToCliff(def, ox, oz, 0, (gx, gz) => G(gx, gz), (cx, cz, rot) => check(cx, cz, rot) == null, rich, minRichness: min);
                if (spot is not { } s) continue;
                if (skip != null && skip.Any(k => Math.Abs(k.Item1 - s.X) < 10 && Math.Abs(k.Item2 - s.Z) < 10)) continue; // not near a spot tried before
                if (tc != null && MineFront(def, s.X, s.Z, s.Rotation, 3.0) is var (ax, az) && tc.GetFootprint().DistanceTo(ax, az) > WallReach) continue;
                var (vk, vs) = MineRules.Vein(def.Mine, seed, Footprint.Of(def, s.X, s.Z, s.Rotation));
                if (kind != VeinKind.None && (vk != kind || vs < minShare)) continue;
                return new WallSpot(s.X, s.Z, s.Rotation, vk, vs);
            }
        }
        return null;
    }

    /// <summary>The placement check of the authority without the reach (any rotation).</summary>
    string MineCheckNoReach(BuildingDef def, int x, int z, int rotation) =>
        GameAuthority.PlacementProblem(def, x, z, rotation, (px, pz) => _world.Generator.Height(px, pz), _authority?.Nodes, _session.Changes, _session.Buildings);

    /// <summary>A point in front of a mine (or a spot of one): <paramref name="ahead"/> m out of the portal, <paramref name="side"/> m to its right.</summary>
    static (double X, double Z) MineFront(BuildingDef def, int x, int z, int rotation, double ahead, double side = 0)
    {
        var f = Footprint.Of(def, x, z, rotation);
        var (fx, fz) = MineRules.Front(rotation);
        double half = fx != 0 ? f.W * 0.5 : f.D * 0.5;
        // Right of a portal looking out along (fx, fz) is (−fz, fx).
        return (f.CenterX + fx * (half + ahead) - fz * side, f.CenterZ + fz * (half + ahead) + fx * side);
    }

    static (double X, double Z) MineFront(Building b, BuildingDef def, double ahead, double side = 0) => MineFront(def, b.X, b.Z, b.Rotation, ahead, side);

    /// <summary>Camera yaw that looks at a mine's portal from the front (TourTerrain35 convention).</summary>
    static float MineYaw(int rotation)
    {
        var (fx, fz) = MineRules.Front(rotation);
        return Mathf.Atan2((float)fx, (float)fz);
    }

    /// <summary>Turns the build menu to <paramref name="rotation"/>.</summary>
    void MenuRotation(int rotation) => _hud.Build.SetRotation(rotation);

    /// <summary>
    /// Single-player tour step (key "mine36"; after workers, village): a mine on flat ground beside the town centre is refused
    /// in every turn and the preview does not snap there ("mine36_flach"); at a rock wall near the hero the preview snaps
    /// only from close by, the placed mine stores its vein, its model goes ~2 m into the wall: screenshots from the front,
    /// both sides and above ("mine36_vorne", "mine36_links", "mine36_rechts", "mine36_oben"). Prints "[auto] mine36: … ok=…".
    /// </summary>
    async Task TourMine36(string dir)
    {
        var p = _world?.Player;
        var gen = _world?.Generator;
        var menu = _hud?.Build;
        var rig = _world?.Rig;
        if (p == null || gen == null || _authority == null || menu == null)
        {
            GD.Print("[auto] mine36: setup ok=False (no player, generator, authority or build menu)");
            return;
        }
        const int team = VillageRules.DefaultTeam;
        var def = BuildingDatabase.Get(MineRules.Mine);
        try
        {
            _overlay.Close();
            if (_hud.Storage.IsOpen) _hud.Storage.Close();
            foreach (var c in def.Cost) _authority.VillageDeposit(team, c.Item, c.Amount * 2);
            // 1) Flat ground beside the town centre: refused in all four turns, and the preview stays where the pointer is.
            var tc = _session.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && VillageRules.TeamOf(b) == team);
            double ox = tc?.GetFootprint().CenterX ?? p.WorldX, oz = tc?.GetFootprint().CenterZ ?? p.WorldZ;
            var store = BuildingDatabase.Get(VillageRules.Storehouse);
            var open = OpenGround(store, ox + 10, oz + 4, 6, 120, noUnits: true);
            string flatProblems = "no flat ground";
            bool flatRefused = false, noSnap = false;
            if (open is { } o)
            {
                var (fx, fz) = Footprint.OriginFor(def, 0, o.X, o.Z);
                var problems = Enumerable.Range(0, 4).Select(r => menu.CheckPlacement(def, fx, fz, r, true, 0)).ToList();
                flatRefused = problems.All(pr => pr == MineRules.TextNeedsRock);
                flatProblems = string.Join(" / ", problems.Select(pr => pr ?? "erlaubt"));
                _world.TeleportPlayer(o.X, o.Z + 6);
                rig.RotateTo(0f);
                rig.ZoomTo(20f, 45f);
                rig.SnapToTarget();
                await Frames(3);
                menu.Open();
                menu.Select(def.Id);
                MenuRotation(0);
                menu.PointerOverride = GroundScreen(o.X, o.Z);
                await Frames(4);
                noSnap = menu.MineSnap == null;
                flatProblems += $"; cell {menu.Cell} (pointer cell {fx},{fz}), snap {menu.MineSnap?.ToString() ?? "none"}";
                await Shot(dir, "mine36_flach");
                menu.PointerOverride = null;
                menu.SetMode(Gnomeworks.UI.BuildMenu.Mode.None);
                menu.Close();
            }
            GD.Print($"[auto] mine36: flat ground beside the town centre: '{flatProblems}', preview not snapped {noSnap} ok={flatRefused && noSnap}");

            // 2) A wall spot near the hero; the preview snaps from 2 m before it, not from 12 m on.
            if (MineWallSpot(p.WorldX, p.WorldZ, 400, (x, z, r) => MineCheckNoReach(def, x, z, r)) is not { } ws)
            {
                GD.Print("[auto] mine36: no spot at a rock wall within 400 m ok=False");
                return;
            }
            var (sx, sz) = MineFront(def, ws.X, ws.Z, ws.Rotation, 9.0, 3.0);
            _world.TeleportPlayer(sx, sz);
            rig.RotateTo(MineYaw(ws.Rotation) + 0.3f);
            rig.ZoomTo(24f, 40f);
            rig.SnapToTarget();
            await Frames(3);
            await WaitUntil(() => _world.Terrain.IsSettled, 30);
            menu.Open();
            menu.Select(def.Id);
            var (nx, nz) = MineFront(def, ws.X, ws.Z, ws.Rotation, -def.SizeZ * 0.5 + 2.0); // the footprint 2 m out of place
            menu.PointerOverride = GroundScreen(nx, nz);
            await Frames(4);
            var snapNear = menu.MineSnap;
            await Shot(dir, "mine36_vorschau");
            var (fx2, fz2) = MineFront(def, ws.X, ws.Z, ws.Rotation, -def.SizeZ * 0.5 + 12.0);
            menu.PointerOverride = GroundScreen(fx2, fz2);
            await Frames(4);
            var snapFar = menu.MineSnap;
            menu.PointerOverride = null;
            var (px3, pz3) = MineFront(def, ws.X, ws.Z, ws.Rotation, 3.0, 2.0);
            _world.TeleportPlayer(px3, pz3); // within reach
            await Frames(2);
            MenuRotation(ws.Rotation);
            string problem = menu.PlaceAt(ws.X, ws.Z);
            await Frames(3);
            menu.SetMode(Gnomeworks.UI.BuildMenu.Mode.None);
            menu.Close();
            var mine = _session.Buildings.All.FirstOrDefault(b => b.Def == def.Id && b.X == ws.X && b.Z == ws.Z);
            if (mine?.Construction != null) _authority.AddBuildWork(mine.Id, 1000);
            var mf = Footprint.Of(def, ws.X, ws.Z, ws.Rotation);
            var vein = VeinRules.At(_session.Changes.Seed, mf.CenterX, mf.CenterZ);
            bool stored = mine != null && mine.Ore == vein.Kind && mine.OreShare == vein.Share;
            GD.Print(Invariant($"[auto] mine36: wall spot ({ws.X}, {ws.Z}) turn {ws.Rotation}: snap from 2 m {(snapNear is { } a ? $"({a.X}, {a.Z}) turn {a.Rotation}" : "none")}, from 12 m {(snapFar is { } b ? $"({b.X}, {b.Z})" : "none")}; placed #{mine?.Id.ToString() ?? "-"} ({problem ?? "ok"}), vein {mine?.Ore} {mine?.OreShare:0.00} stored {stored} ok={snapNear != null && snapFar == null && mine != null && stored}"));
            if (mine == null) return;

            // 3) The model goes into the wall: from the front, both sides and above.
            await Wait(0.5);
            float faceRise = MineRules.FaceRise(mine, def, (x, z) => gen.Height(x, z));
            var node = _world.Buildings.NodeOf(mine.Id);
            bool set = node?.GetNodeOrNull<Node3D>("CliffSet") != null;
            var (hx, hz) = MineFront(mine, def, 2.5, 4.5); // the camera follows the hero: beside the portal, the mine in the picture
            _world.TeleportPlayer(hx, hz);
            foreach (var (name, yaw, dist, pitch) in new[] { ("mine36_vorne", 0f, 18f, 24f), ("mine36_links", -1.0f, 16f, 30f), ("mine36_rechts", 1.0f, 16f, 30f), ("mine36_oben", 0.35f, 22f, 62f) })
            {
                rig.RotateTo(MineYaw(mine.Rotation) + yaw);
                rig.ZoomTo(dist, pitch);
                rig.SnapToTarget();
                await Frames(3);
                await Wait(0.4);
                await Shot(dir, name);
            }
            GD.Print(Invariant($"[auto] mine36: face {faceRise:0.0} m behind the mine, model set into the wall {set} ({MineRules.IntoWall:0.0} m) ok={faceRise >= MineRules.MinFaceRise && set}"));
        }
        finally
        {
            menu.PointerOverride = null;
            if (menu.IsOpen) menu.Close();
        }
    }

    /// <summary>
    /// 0.36 MP: a wall spot near the town centre that the hero can walk to (tries up to 4; the workers carry the loads to the
    /// town centre, so the spot must be reachable on foot). Returns the spot with the hero standing before it, or null.
    /// </summary>
    async Task<WallSpot?> MpWalkToWallSpot(Func<int, int, int, string> check, VeinKind kind = VeinKind.None, double minShare = 0)
    {
        var p = _world.Player;
        var def = BuildingDatabase.Get(MineRules.Mine);
        var skip = new HashSet<(int, int)>();
        for (int t = 0; t < 4 && InGame; t++)
        {
            if (MineWallSpot(p.WorldX, p.WorldZ, 300, check, kind, minShare, besideTownCentre: true, skip: skip) is not { } s) return null;
            skip.Add((s.X, s.Z));
            var (wx, wz) = MineFront(def, s.X, s.Z, s.Rotation, 3.0, 2.0);
            p.WalkTo(wx, wz);
            if (await WaitFor(() => !InGame || Dist(p.WorldX, p.WorldZ, wx, wz) < 1.5, 120) && InGame) return s;
            GD.Print(Invariant($"[mp] mine36: spot ({s.X}, {s.Z}) not reached on foot, next one"));
        }
        return null;
    }

    /// <summary>
    /// 0.36 MP: a storehouse in front of a mine (cost granted), so the loads go a short way (a mine at a wall may lie far from
    /// the town centre or behind a cliff for the workers). The hero builds it. "[mp] mine36: storehouse …".
    /// </summary>
    async Task MpStoreBeside(Building mine)
    {
        var def = BuildingDatabase.Get(MineRules.Mine);
        var lager = BuildingDatabase.Get(VillageRules.Storehouse);
        var menu = _hud.Build;
        foreach (var c in lager.Cost) _session.Actions.Send(new DebugGrantCommand(c.Item, c.Amount));
        await Wait(0.5);
        var (lx, lz) = MineFront(mine, def, 5.5, 2.5);
        (int X, int Z)? cell = null;
        for (int r = 0; r <= 6 && cell == null; r++)
        for (int dz = -r; dz <= r && cell == null; dz++)
        for (int dx = -r; dx <= r && cell == null; dx++)
        {
            if (Math.Max(Math.Abs(dx), Math.Abs(dz)) != r) continue;
            int x = (int)Math.Floor(lx - lager.SizeX * 0.5) + dx, z = (int)Math.Floor(lz - lager.SizeZ * 0.5) + dz;
            if (menu.CheckPlacement(lager, x, z, 0) == null) cell = (x, z);
        }
        Building built = null;
        if (cell is { } lc)
        {
            menu.Open();
            menu.Select(lager.Id);
            await Frames(2);
            MenuRotation(0);
            menu.PlaceAt(lc.X, lc.Z);
            Building Found() => _session.Buildings.All.FirstOrDefault(b => b.Def == lager.Id && b.X == lc.X && b.Z == lc.Z);
            await WaitFor(() => !InGame || Found() != null, 5);
            menu.Close();
            built = Found();
            // The hero hammers it up (HeroBuildCommand once a second, like a click on the site).
            ulong until = SimMsec() + 60000;
            while (built != null && InGame && _session.Buildings.Get(built.Id)?.Construction != null && SimMsec() < until)
            {
                _session.Actions.Send(new HeroBuildCommand(built.Id));
                await Wait(1.1);
            }
        }
        GD.Print($"[mp] mine36: storehouse beside mine #{mine.Id}: #{built?.Id.ToString() ?? "-"} built {built != null && _session.Buildings.Get(built.Id)?.Construction == null}");
    }
}
