using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.World;

namespace ModularSandbox;

// 0.38 "Wege und Ebenen": the hero climbs stone stairs onto the Wehrgang every time (by a path and by walking straight,
// as with WASD), in single player, on a client and on the host.
public partial class Main
{
    /// <summary>
    /// Climbs from the foot of stone stairs (rising towards +Z onto the wall walk row <paramref name="wz"/>, x
    /// <paramref name="sx"/>..sx+2) onto the deck: by a path (WalkTo with goal level 1) or straight (SetMoveTarget,
    /// the walking of WASD), then down again. Returns whether he arrived up there and where he ended.
    /// </summary>
    async Task<(bool Up, bool Down, string Info)> ClimbStoneStairs(PlayerCharacter p, double fx, double fz, double tx, double tz, bool straight, double timeout = 30)
    {
        float deck = _world.Ways.Deck(tx, tz) ?? -1f;
        p.WalkTo(fx, fz, 0);
        await WaitFor(() => !InGame || !p.HasTarget, timeout);
        if (!InGame) return (false, false, "left");
        if (straight) p.SetMoveTarget(tx, tz);
        else p.WalkTo(tx, tz, 1);
        float top = -999f;
        bool up = await WaitFor(() =>
        {
            if (!InGame) return true;
            top = Math.Max(top, p.Elevation);
            // On the deck at the target (not just high up the stairs below it).
            return p.Level == 1 && _world.Ways.OnWalkway(p.WorldX, p.WorldZ) && Math.Abs(p.Elevation - deck) < 0.25f && Dist(p.WorldX, p.WorldZ, tx, tz) < 0.6;
        }, timeout);
        string at = Inv($"({p.WorldX - tx:0.0},{p.WorldZ - tz:0.0}) y={p.Elevation:0.00}/{deck:0.00} L{p.Level} top={top:0.00} {p.LastPathStatus}");
        p.WalkTo(fx, fz, 0);
        bool down = await WaitFor(() => !InGame || (!p.HasTarget && p.Level == 0 && !p.OnStructure), timeout);
        return (up, down, at);
    }

    /// <summary>
    /// MP step "ways" (client), 0.38: stone stairs on the far side of the client's wall walk (x hx−1..hx, z wz−6..wz−1,
    /// rotation 2), built by the hero; then up twice by a path and once straight. Prints "[mp] ways-stone: … ok=…".
    /// </summary>
    async Task MpWaysStoneStairs(PlayerCharacter p, int hx, int wz)
    {
        var def = BuildingDatabase.Get(WayRules.StoneStairs);
        int sx = hx - 1, sz = wz - 6;
        string why = _hud.Build.CheckPlacement(def, sx, sz, 2, true, 0);
        _session.Actions.Send(new PlaceBuildingCommand(WayRules.StoneStairs, sx, sz, 2));
        Building stairs = null;
        await WaitFor(() => !InGame || (stairs = _session.Buildings.All.FirstOrDefault(b => b.Def == WayRules.StoneStairs && b.X == sx && b.Z == sz)) != null, 5);
        if (!InGame) return;
        bool built = false, siteWalkable = false, heroInside = false;
        double nearest = double.MaxValue;
        if (stairs != null)
        {
            // 0.38: the site is not walked on; the hero builds it from beside it.
            var sf = stairs.GetFootprint();
            siteWalkable = LevelRules.InWalkable(_session.Buildings, sf.CenterX, sf.CenterZ);
            p.StartUsing(stairs);
            built = await WaitFor(() =>
            {
                if (!InGame) return true;
                if (_session.Buildings.Get(stairs.Id)?.Construction == null) return true;
                // Beside it on the ground or on the wall walk it leads to is fine; inside its footprint is not.
                double d = sf.DistanceTo(p.WorldX, p.WorldZ);
                nearest = Math.Min(nearest, d);
                if (d <= 0) heroInside = true;
                return false;
            }, 120);
            if (!InGame) return;
        }
        double fx = hx, fz = wz - 8.5, tx = hx + 0.5, tz = wz + 0.5;
        var r1 = built ? await ClimbStoneStairs(p, fx, fz, tx, tz, false) : (Up: false, Down: false, Info: "-");
        if (!InGame) return;
        var r2 = built ? await ClimbStoneStairs(p, fx, fz, tx - 1, tz, false) : (Up: false, Down: false, Info: "-");
        if (!InGame) return;
        // Straight up the middle of the stairs (as WASD would walk), from right in front of their foot.
        var r3 = built ? await ClimbStoneStairs(p, hx, wz - 7.4, hx, tz, true) : (Up: false, Down: false, Info: "-");
        if (!InGame) return;
        string ends = "-";
        if (stairs != null && _session.Buildings.Get(stairs.Id) is { } sb)
        {
            var (eb, et) = LevelRules.StairEnds(_session.Buildings, sb, def, p.GroundAt);
            ends = Inv($"{eb:0.00}->{et:0.00}");
        }
        bool ok = stairs != null && built && !siteWalkable && !heroInside && r1.Up && r1.Down && r2.Up && r2.Down && r3.Up && r3.Down;
        GD.Print($"[mp] ways-stone: stairs=#{stairs?.Id ?? 0} built={built} site-walkable={siteWalkable} hero-inside={heroInside} nearest={(nearest == double.MaxValue ? "-" : Inv($"{nearest:0.00}m"))} why='{why}' ends={ends} path1={r1.Up}/{r1.Down} {r1.Info} path2={r2.Up}/{r2.Down} {r2.Info} walk={r3.Up}/{r3.Down} {r3.Info} ok={ok}");
    }

    /// <summary>
    /// MP step "ways" on the host (0.38): waits for a guest's finished stone stairs at a finished wall walk, stands in
    /// front of their foot and climbs onto the deck by a path and straight. Prints "[mp] ways-host: … ok=…".
    /// </summary>
    async Task MpWaysHost(double timeout)
    {
        var p = _world.Player;
        Building stairs = null;
        bool Ready(Building b)
        {
            if (b.Def != WayRules.StoneStairs || b.Construction != null) return false;
            var landing = StairsRules.LandingOf(_session.Buildings, b, BuildingDatabase.Get(b.Def), p.GroundAt, StairsRules.BottomOf(b, BuildingDatabase.Get(b.Def), p.GroundAt));
            return landing.Kind == StairsRules.LandingKind.Walkway;
        }
        await WaitFor(() => !InGame || (stairs = _session.Buildings.All.FirstOrDefault(Ready)) != null, Math.Max(1, timeout));
        if (!InGame) return;
        if (stairs == null)
        {
            GD.Print("[mp] ways-host: no finished stone stairs at a wall walk seen ok=False");
            return;
        }
        await Wait(1.0);
        var f = stairs.GetFootprint();
        var (dx, dz) = LevelRules.Front(stairs.Rotation);
        // Foot: two metres behind the back edge; top: half a metre onto the deck beyond the front edge.
        double bx = f.CenterX - dx * (f.W * 0.5 + 2), bz = f.CenterZ - dz * (f.D * 0.5 + 2);
        double tx = f.CenterX + dx * (f.W * 0.5 + 0.5), tz = f.CenterZ + dz * (f.D * 0.5 + 0.5);
        _world.TeleportPlayer(bx, bz);
        await Frames(3);
        var r1 = await ClimbStoneStairs(p, bx, bz, tx + 0.5, tz, false);
        if (!InGame) return;
        var r2 = await ClimbStoneStairs(p, bx, bz, tx, tz, true);
        if (!InGame) return;
        GD.Print($"[mp] ways-host: stairs=#{stairs.Id} path={r1.Up}/{r1.Down} {r1.Info} walk={r2.Up}/{r2.Down} {r2.Info} ok={r1.Up && r1.Down && r2.Up && r2.Down}");
    }

    // ---------------------------------------------------------------- single player (tour step "ways")

    /// <summary>
    /// 0.38 part of the tour step "ways" (the wall walk row oz, x ox−6..ox+5, already stands): stone stairs on its far
    /// side climbed by a path and straight; path lines of width 3 (drawn with the build menu), a diagonal and a corner,
    /// the soft edges and chamfers of the view and none next to a palisade. Screenshots wege_breite3_vorschau,
    /// wege_breiten, wege_ecke, wege_diagonale. Prints "[auto] ways38: … ok=…".
    /// </summary>
    async Task TourWays38(string dir, int ox, int oz, System.Collections.Generic.List<long> placed)
    {
        var p = _world.Player;
        var menu = _hud.Build;
        Building At(string def, int x, int z) => _session.Buildings.All.FirstOrDefault(b => b.Def == def && b.X == x && b.Z == z && b.Level == 0);
        void Finish(Building b)
        {
            if (b == null) return;
            placed.Add(b.Id);
            _authority.AddBuildWork(b.Id, 999);
        }

        // 1) Stone stairs north of the wall walk (rising towards +Z onto it); the hero climbs them by a path and straight.
        int sx = ox - 4, sz = oz - 6;
        _world.TeleportPlayer(ox - 3, oz - 9.5);
        await Frames(2);
        string why = menu.CheckPlacement(BuildingDatabase.Get(WayRules.StoneStairs), sx, sz, 2, true, 0);
        _session.Actions.Send(new PlaceBuildingCommand(WayRules.StoneStairs, sx, sz, 2));
        await WaitFor(() => At(WayRules.StoneStairs, sx, sz) != null, 3);
        var stairs = At(WayRules.StoneStairs, sx, sz);
        bool siteWalk = stairs != null && LevelRules.InWalkable(_session.Buildings, stairs.GetFootprint().CenterX, stairs.GetFootprint().CenterZ);
        bool siteStep = stairs != null && LevelRules.StepTo(_session.Buildings, p.GroundAt, p.GroundAt(stairs.GetFootprint().CenterX, stairs.GetFootprint().CenterZ), stairs.GetFootprint().CenterX, stairs.GetFootprint().CenterZ) is { OnStructure: true };
        Finish(stairs);
        await Wait(1.2); // the way index sees the finished stairs
        var r1 = await ClimbStoneStairs(p, ox - 3, oz - 8.5, ox - 2.5, oz + 0.5, false);
        var r2 = await ClimbStoneStairs(p, ox - 3, oz - 7.4, ox - 3, oz + 0.5, true);
        bool climbOk = stairs != null && !siteWalk && !siteStep && r1.Up && r1.Down && r2.Up && r2.Down;
        GD.Print($"[auto] ways38: stone stairs #{stairs?.Id ?? 0} site walkable {siteWalk}/{siteStep} why='{why}' path={r1.Up}/{r1.Down} {r1.Info} walk={r2.Up}/{r2.Down} {r2.Info} ok={climbOk}");

        // 2) Paths: width 3 drawn with the build menu (preview on the ground), a diagonal and a corner of width 1.
        int px = ox + 2, pz = oz - 10;
        _world.TeleportPlayer(ox + 6.5, oz - 5.5);
        _world.Rig.RotateTo(0.5f);
        _world.Rig.ZoomTo(24f, 50f);
        _world.Rig.SnapToTarget();
        await Frames(3);
        menu.Open();
        menu.ShowCategory(WayRules.Category);
        menu.Select(WayRules.Path);
        menu.PathWidth = 3;
        await Frames(2);
        menu.BeginWallLine(px, pz);
        var cam = _world.Rig.Camera;
        var gen = _world.Generator;
        menu.PointerOverride = cam.UnprojectPosition(new Vector3((float)(px + 9.5 - _world.OriginX), gen.Height(px + 9.5, pz + 0.5), (float)(pz + 0.5 - _world.OriginZ)));
        await Frames(4);
        int tiles = menu.PathPreviewTiles;
        string status = menu.StatusText;
        await Shot(dir, "wege_breite3_vorschau");
        menu.PointerOverride = null;
        string sent = menu.EndWallLine(px + 9, pz);
        menu.SetMode(UI.BuildMenu.Mode.None);
        menu.Close();
        var want3 = PathLines.Cells(px, pz, px + 9, pz, 3);
        await WaitFor(() => want3.All(c => At(WayRules.Path, c.X, c.Z) != null), 3);
        int have3 = want3.Count(c => At(WayRules.Path, c.X, c.Z) != null);
        foreach (var c in want3) Finish(At(WayRules.Path, c.X, c.Z));
        GD.Print($"[auto] ways38: width 3 line: preview {tiles} tiles, status '{status}', sent {sent ?? "ok"}, {have3} of {want3.Count} cells ok={tiles == 30 && sent == null && have3 == 30 && status.Contains("Breite 3")}");

        _session.Actions.Send(new PlaceWallCommand(WayRules.Path, px, pz + 3, px + 4, pz + 7, 1)); // diagonal
        _session.Actions.Send(new PlaceWallCommand(WayRules.Path, px + 6, pz + 3, px + 10, pz + 3, 1)); // corner: along X ...
        _session.Actions.Send(new PlaceWallCommand(WayRules.Path, px + 10, pz + 4, px + 10, pz + 7, 1)); // ... then along Z
        var fill = PathLines.FillCells(px, pz + 3, px + 4, pz + 7);
        await WaitFor(() => At(WayRules.Path, px + 10, pz + 7) != null && At(WayRules.Path, px + 4, pz + 7) != null, 3);
        foreach (var b in _session.Buildings.All.Where(b => b.Def == WayRules.Path && b.Construction != null && b.X >= px && b.X <= px + 10 && b.Z >= pz + 3 && b.Z <= pz + 7).ToList()) Finish(b);
        bool fillOk = fill.Count == 4 && fill.All(c => At(WayRules.Path, c.X, c.Z) != null);
        // A palisade north of the corner line: no soft edge into its cell, one into the free cell beside it.
        _session.Actions.Send(new PlaceWallCommand(DefenseRules.Palisade, px + 8, pz + 2, px + 8, pz + 2));
        await WaitFor(() => At(DefenseRules.Palisade, px + 8, pz + 2) != null, 3);
        Finish(At(DefenseRules.Palisade, px + 8, pz + 2));
        await Wait(0.5);
        var view = _world.Buildings;
        await WaitUntil(() => view.PathChunksPending == 0, 5);
        await Frames(2);
        bool edgeBlocked = !view.PathEdgeDrawn(px + 8, pz + 3, 0), edgeFree = view.PathEdgeDrawn(px + 7, pz + 3, 0);
        bool chamfer = view.PathChamferDrawn(px + 9, pz + 4, 1); // inner turn at (10, 3)/(10, 4): free cell (9, 4), corner +X −Z
        bool diagLook = view.PathEdgeDrawn(px, pz + 3, 3);
        GD.Print($"[auto] ways38: corner fill {fill.Count} cells placed {fillOk}, edge next to the palisade {(edgeBlocked ? "skipped" : "drawn")}, beside it {edgeFree}, chamfer at the turn {chamfer}, diagonal edges {diagLook}, edges {view.PathEdgesDrawn}, chunk builds {view.PathChunkBuilds} ok={fillOk && edgeBlocked && edgeFree && chamfer && diagLook}");
        // 0.38: no soft edge into the cell of a tree or rock: a path cell right beside the nearest one.
        string nodeInfo = "no node near";
        bool nodeOk = false;
        if (_world.Resources is { } res)
            foreach (var node in res.Near(ox, oz, 40).OrderBy(n => Dist(n.X, n.Z, ox, oz)))
            {
                int nx = (int)Math.Floor(node.X), nz = (int)Math.Floor(node.Z);
                int cx = -1, cz = 0, side = -1;
                for (int s = 0; s < 4 && side < 0; s++)
                {
                    var (dx, dz) = PathLook.Sides[s];
                    int tx = nx - dx, tz = nz - dz; // the path cell; side s of it points at the node's cell
                    if (Dist(tx + 0.5, tz + 0.5, node.X, node.Z) < Math.Max(node.ReachRadius, node.BlockRadius) + 0.75) continue;
                    if (menu.CheckPlacement(BuildingDatabase.Get(WayRules.Path), tx, tz, 0, true, 0) != null) continue;
                    (cx, cz, side) = (tx, tz, s);
                }
                if (side < 0) continue;
                var (ax, az) = PathLook.Sides[side];
                _world.TeleportPlayer(cx + 0.5 - ax * 2.5, cz + 0.5 - az * 2.5); // in reach, off the cell
                await Frames(2);
                _session.Actions.Send(new PlaceWallCommand(WayRules.Path, cx, cz, cx, cz, 1));
                await WaitFor(() => At(WayRules.Path, cx, cz) != null, 3);
                Finish(At(WayRules.Path, cx, cz));
                await Wait(0.3);
                await WaitUntil(() => view.PathChunksPending == 0, 5);
                await Frames(2);
                bool toNode = view.PathEdgeDrawn(cx, cz, side), away = view.PathEdgeDrawn(cx, cz, (side + 2) % 4);
                nodeOk = At(WayRules.Path, cx, cz) != null && !toNode && away;
                nodeInfo = Inv($"{node.Id.Kind} at ({node.X:0.0}, {node.Z:0.0}), path cell ({cx}, {cz}): edge towards it {(toNode ? "drawn" : "skipped")}, away {away}");
                break;
            }
        GD.Print($"[auto] ways38: blend next to a node: {nodeInfo} ok={nodeOk}");
        await Wait(0.3);
        await Shot(dir, "wege_breiten");
        _world.TeleportPlayer(px + 9.5, pz + 6.5);
        _world.Rig.ZoomTo(12f, 55f);
        _world.Rig.SnapToTarget();
        await Wait(0.4);
        await Shot(dir, "wege_ecke");
        _world.TeleportPlayer(px + 2.5, pz + 6.5);
        _world.Rig.SnapToTarget();
        await Wait(0.4);
        await Shot(dir, "wege_diagonale");
    }
}
