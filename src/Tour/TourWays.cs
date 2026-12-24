using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks;

// 0.37 "Wege und Ebenen": single-player tour step "ways".
public partial class Main
{
    /// <summary>
    /// Tour step (--shots): the tab "Wege und Ebenen" with its help text, a walkable stone wall ("Steinmauer mit
    /// Wehrgang") with wooden stairs, the hero and a worker walk up onto it, a gravel path (speed), the levelling tool
    /// (preview with heights, then a levelled area) and the stone ramp preview with its height labels. Everything
    /// placed is torn down again at the end. Screenshots wege_menue, wege_wehrgang, wege_planieren, wege_steinrampe.
    /// Prints "[auto] ways: … ok=…".
    /// </summary>
    async Task TourWays(string dir)
    {
        var p = _world?.Player;
        var gen = _world?.Generator;
        var menu = _hud?.Build;
        if (p == null || gen == null || _authority == null || menu == null)
        {
            GD.Print("[auto] ways: setup ok=False");
            return;
        }
        const int team = VillageRules.DefaultTeam;
        bool debug0 = _authority.AllowDebugCommands;
        _authority.AllowDebugCommands = true;
        var jobs0 = _session.Village.JobsOf(team) is { } j0 ? new Dictionary<string, int>(j0) : null;
        var placed = new List<long>();
        var workers = new List<long>();
        double hx0 = p.WorldX, hz0 = p.WorldZ;
        (double X, double Z) area0 = (hx0, hz0);
        try
        {
            var jobs = new Dictionary<string, int>(jobs0 ?? new Dictionary<string, int>()) { ["build"] = 0 };
            _authority.SetJobPriorities(team, jobs);
            var area = OpenGround(BuildingDatabase.Get(VillageRules.Storehouse), p.WorldX, p.WorldZ, 9, 160, noUnits: true);
            if (area == null)
            {
                GD.Print("[auto] ways: no open ground ok=False");
                return;
            }
            int ox = (int)Math.Floor(area.Value.X), oz = (int)Math.Floor(area.Value.Z);
            area0 = (ox + 0.5, oz + 0.5);
            var clear = new List<(int, int)>();
            for (int z = oz - 12; z <= oz + 17; z++)
            for (int x = ox - 13; x <= ox + 13; x++)
                clear.Add((x, z));
            _authority.DebugClearNodes(clear);
            _authority.VillageDeposit(team, "item.wood", 200);
            _authority.VillageDeposit(team, "item.stone", 400);
            _authority.VillageDeposit(team, "item.planks", 120);
            _world.TeleportPlayer(ox + 0.5, oz + 6.5);
            await Frames(3);

            // 1) The tab with its help text.
            menu.Open();
            menu.ShowCategory(WayRules.Category);
            menu.Select(WayRules.StoneStairs);
            await Frames(4);
            string help = menu.WayHelpText;
            bool tabOk = menu.Category == WayRules.Category && help.Contains("Steintreppe") && UI.BuildMenu.TabLabel(WayRules.Category) == WayRules.TabLabel;
            await Shot(dir, "wege_menue");
            GD.Print($"[auto] ways: tab '{UI.BuildMenu.TabLabel(menu.Category)}', help '{help.Split('\n')[0]}' ok={tabOk}");

            // 2) A wall walk line and wooden stairs up to it; finished at once.
            Building At(string def, int x, int z) => _session.Buildings.All.FirstOrDefault(b => b.Def == def && b.X == x && b.Z == z && b.Level == 0);
            menu.SetMode(UI.BuildMenu.Mode.None);
            menu.Close();
            _session.Actions.Send(new PlaceWallCommand(DefenseRules.StoneWall, ox - 6, oz, ox + 5, oz));
            await WaitFor(() => At(DefenseRules.StoneWall, ox + 5, oz) != null, 3);
            var wall = _session.Buildings.All.Where(b => b.Def == DefenseRules.StoneWall && b.Z == oz && b.X >= ox - 6 && b.X <= ox + 5).ToList();
            foreach (var b in wall)
            {
                placed.Add(b.Id);
                _authority.AddBuildWork(b.Id, 999);
            }
            await Frames(3);
            _session.Actions.Send(new PlaceBuildingCommand("building.stairs", ox, oz + 1, 0));
            await WaitFor(() => At("building.stairs", ox, oz + 1) != null, 3);
            var stairs = At("building.stairs", ox, oz + 1);
            if (stairs != null)
            {
                placed.Add(stairs.Id);
                _authority.AddBuildWork(stairs.Id, 999);
            }
            // A gravel path across in front of the stairs.
            _session.Actions.Send(new PlaceWallCommand(WayRules.Path, ox - 6, oz + 6, ox + 6, oz + 6));
            await WaitFor(() => At(WayRules.Path, ox + 6, oz + 6) != null, 3);
            foreach (var b in _session.Buildings.All.Where(b => b.Def == WayRules.Path && b.Z == oz + 6).ToList())
            {
                placed.Add(b.Id);
                _authority.AddBuildWork(b.Id, 999);
            }
            await Wait(1.2);
            var ways = _world.Ways;
            float deck = ways.Deck(ox + 2.5, oz + 0.5) ?? -1f;
            float ground = gen.Height(ox + 2.5, oz + 2.5);
            float pathFactor = ways.PathFactor(ox + 2.5, oz + 6.5);
            GD.Print(Inv($"[auto] ways: wall walk {wall.Count} segments, stairs #{stairs?.Id ?? 0}, deck at {deck:0.0} m (ground {ground:0.0}), path cells {ways.PathCells}, speed ×{pathFactor:0.00} ok={wall.Count >= 10 && stairs != null && deck > ground + 2f && pathFactor > 1.1f}"));

            // 3) The hero walks up the stairs onto the wall walk; a worker follows.
            p.WalkTo(ox + 3.5, oz + 0.5, 1);
            await WaitUntil(() => !p.HasTarget, 25);
            bool heroUp = p.Elevation > ground + 2f && Dist(p.WorldX, p.WorldZ, ox + 3.5, oz + 0.5) < 1.5;
            GD.Print(Inv($"[auto] ways: hero on the wall walk at ({p.WorldX - ox:0.0}, {p.WorldZ - oz:0.0}) height {p.Elevation:0.0} (level {p.Level}) ok={heroUp}"));
            long w = _authority.SpawnWorker(team, ox - 3.5, oz + 7.5);
            workers.Add(w);
            await Wait(0.3);
            int ordered = _authority.OrderUnits(NetConst.HostNetId, new UnitOrderCommand(new List<long> { w }, UnitOrder.Move, ox - 2.5, oz + 0.5));
            var wu = _session.Units.Get(w);
            await WaitFor(() => wu != null && wu.Order == UnitOrder.Idle && _authority.Ways.OnWalkway(wu.X, wu.Z), 30);
            bool workerUp = wu != null && _authority.Ways.OnWalkway(wu.X, wu.Z);
            _world.Rig.RotateTo(0.6f);
            _world.Rig.ZoomTo(22f, 40f);
            _world.Rig.SnapToTarget();
            await Wait(1.0);
            await Shot(dir, "wege_wehrgang");
            GD.Print(Inv($"[auto] ways: worker #{w} ordered {ordered} walked up onto the wall walk: {workerUp} at ({(wu?.X ?? 0) - ox:0.0}, {(wu?.Z ?? 0) - oz:0.0}) ok={ordered > 0 && workerUp}"));

            // 4) The levelling tool: preview with the target height, then a levelled area behind the path.
            // (The hero stands at the second corner: the camera looks at it, the pointer is in the middle of the screen.)
            double ex = ox + 2.5, ez = oz + 12.5; // (with its soft edge clear of the path at oz + 6)
            _world.TeleportPlayer(ex, ez);
            _world.Rig.ZoomTo(26f, 45f);
            _world.Rig.SnapToTarget();
            await Frames(3);
            menu.Open();
            menu.Select(WayRules.LevelSite);
            menu.SetLevelMode(LevelToolRules.Mode.Flatten);
            menu.SetLevelStart(ox - 4.5, oz + 10.5);
            var cam = _world.Rig.Camera;
            menu.PointerOverride = cam.UnprojectPosition(new Vector3((float)(ex - _world.OriginX), gen.Height(ex, ez), (float)(ez - _world.OriginZ)));
            await Frames(4);
            var preview = menu.LevelPreview;
            string status = menu.StatusText;
            var labels = menu.WayLabelTexts;
            await Shot(dir, "wege_planieren");
            bool previewOk = preview != null && menu.LevelProblem == null && status.Contains("Einebnen") && labels.Any(l => l.Contains("Ziel"));
            GD.Print(Inv($"[auto] ways: levelling preview '{status}', labels [{string.Join(" | ", labels)}], problem '{menu.LevelProblem}' ok={previewOk}"));
            menu.PointerOverride = null;
            string problem = preview == null ? "keine Vorschau" : menu.PlaceLevel(ox - 4.5, oz + 10.5, ex, ez);
            menu.SetMode(UI.BuildMenu.Mode.None);
            menu.Close();
            TerrainEdit pad = null;
            await WaitFor(() => (pad = gen.Edits.All.FirstOrDefault(e => !e.Done && PadRules.IsPad(e) && Math.Abs(e.X0 - (ox - 5)) < 0.5)) != null, 3);
            if (pad != null)
            {
                placed.Add(pad.Site);
                _authority.AddBuildWork(pad.Site, 999);
            }
            bool levelled = pad != null && await WaitFor(() => gen.Edits.Get(pad.Id)?.Done == true, 5);
            await WaitUntil(() => _world.Terrain.RebuildsPending == 0, 10);
            float l0 = gen.Height(ox - 3.5, oz + 11.5), l1 = gen.Height(ox + 1.5, oz + 12.5);
            GD.Print(Inv($"[auto] ways: levelled {levelled} ({problem ?? "ok"}), ground {l0:0.00} / {l1:0.00} m, target {pad?.H0:0.0} ok={levelled && Math.Abs(l0 - l1) < 0.05f}"));

            // 5) The stone ramp preview with heights at both ends.
            double rx = ox + 9.5, rz = oz - 6.5;
            _world.TeleportPlayer(rx - 2, rz + 4);
            _world.Rig.SnapToTarget();
            await Frames(3);
            menu.Open();
            menu.Select(WayRules.StoneRamp);
            menu.SetRampStart(ox + 9.5, oz + 7.5);
            menu.PointerOverride = cam.UnprojectPosition(new Vector3((float)(rx - _world.OriginX), gen.Height(rx, rz), (float)(rz - _world.OriginZ)));
            await Frames(4);
            var rampLabels = menu.WayLabelTexts;
            string rampStatus = menu.StatusText;
            await Shot(dir, "wege_steinrampe");
            bool rampOk = rampLabels.Any(l => l.StartsWith("unten")) && rampLabels.Any(l => l.StartsWith("oben")) && rampStatus.Contains("Steinrampe");
            GD.Print($"[auto] ways: stone ramp preview '{rampStatus}', labels [{string.Join(" | ", rampLabels)}] ok={rampOk}");
            menu.PointerOverride = null;
            menu.SetMode(UI.BuildMenu.Mode.None);
            menu.Close();
            await TourWays38(dir, ox, oz, placed); // 0.38: stone stairs climbed, path width, corners, soft edges (TourWays38.cs)
        }
        finally
        {
            menu.PointerOverride = null;
            foreach (var id in workers) _authority.RemoveUnit(id);
            _world.TeleportPlayer(area0.X - 2, area0.Z + 7.5);
            await Frames(2);
            for (int i = placed.Count - 1; i >= 0; i--) // paths and stairs before the wall; the hero next to each (reach)
            {
                if (_session.Buildings.Get(placed[i]) is not { } b) continue;
                var bf = b.GetFootprint();
                _world.TeleportPlayer(bf.CenterX, bf.Z1 + 3.5);
                _authority.UpdatePosition(NetConst.HostNetId, bf.CenterX, bf.Z1 + 3.5, false);
                _authority.Handle(NetConst.HostNetId, new RemoveBuildingCommand(b.Id, false, false));
            }
            _world.TeleportPlayer(hx0, hz0);
            if (jobs0 != null) _authority.SetJobPriorities(team, jobs0);
            _authority.AllowDebugCommands = debug0;
            await Frames(3);
            var left = placed.Select(id => _session.Buildings.Get(id)).Where(b => b != null).ToList();
            GD.Print($"[auto] ways: cleaned up, {left.Count} of {placed.Count} placed buildings left [{string.Join(", ", left.Select(b => $"{b.Def} ({b.X}, {b.Z}) {(b.Construction == null ? "fertig" : "Baustelle")}"))}] ok={left.Count == 0}");
        }
    }

    // ---------------------------------------------------------------- multiplayer ("ways")

    /// <summary>
    /// Multiplayer step "ways" (client side): draws a wall walk of three segments with the build menu (the hero builds
    /// it), places wooden stairs to it and a gravel path, the hero walks up onto the deck; then a levelling is ordered
    /// (LevelGroundCommand: the observer sees the planned pad) and cancelled again. Prints "[mp] ways: … ok=…".
    /// </summary>
    async Task MpWays()
    {
        var p = _world.Player;
        var jobs0 = _session.Village?.JobsOf(VillageRules.LocalTeam) is { } j ? new Dictionary<string, int>(j) : null;
        _session.Actions.Send(new JobPriorityCommand("build", 0));
        _session.Actions.Send(new DebugGrantCommand("item.wood", 60));
        _session.Actions.Send(new DebugGrantCommand("item.stone", 120)); // 0.38: stone stairs too
        _session.Actions.Send(new DebugGrantCommand("item.planks", 30));
        _session.Actions.Send(new DebugSpawnEnemyCommand(null, p.WorldX, p.WorldZ, 0));
        await Wait(0.5);
        if (!InGame) return;
        var area = OpenGround(BuildingDatabase.Get(VillageRules.Storehouse), p.WorldX, p.WorldZ, 7, 90, noUnits: true);
        int hx = (int)Math.Floor(area?.X ?? p.WorldX), hz = (int)Math.Floor(area?.Z ?? p.WorldZ);
        if (area != null)
        {
            p.WalkTo(hx - 3.5, hz + 7.5); // clear of the wall, the stairs and the path
            await WaitFor(() => !InGame || Dist(p.WorldX, p.WorldZ, hx - 3.5, hz + 7.5) < 1.5, 20);
        }
        if (!InGame) return;
        Building At(string def, int x, int z) => _session.Buildings.All.FirstOrDefault(b => b.Def == def && b.X == x && b.Z == z && b.Level == 0);
        var walkDef = BuildingDatabase.Get(DefenseRules.StoneWall);
        var stairsDef = BuildingDatabase.Get("building.stairs");
        var pathDef = BuildingDatabase.Get(WayRules.Path);
        // Free cells only: the wall walk replaces stone walls and palisades of earlier steps, which must stay.
        bool Free(int x, int z) => !_session.Buildings.All.Any(b => b.GetFootprint().Contains(x + 0.5, z + 0.5));
        // 0.40: the stone wall stands on steeper ground than the wall walk did, the stairs to it do not.
        bool LevelRow(int z)
        {
            var (lo, hi) = Foundations.GroundSpan(new Footprint(hx - 1, z - 7, 3, 12), p.GroundAt);
            return hi - lo < 0.9f;
        }
        bool RowOk(int z) => LevelRow(z) && Enumerable.Range(hx - 1, 3).All(x => Free(x, z) && _hud.Build.CheckPlacement(walkDef, x, z, 0, true, 0) == null)
            && Enumerable.Range(z + 1, 4).All(sz => Free(hx, sz)) && Enumerable.Range(hx + 2, 3).All(x => Free(x, z + 3) && _hud.Build.CheckPlacement(pathDef, x, z + 3, 0, true, 0) == null)
            // no tree or rock under or beside the stairs or in front of their foot (they block the way up even above the ground;
            // 0.38: the stairs' own cells too - a node there refused the stairs with "Hier ist kein Platz")
            && Enumerable.Range(z + 1, 9).All(cz => Enumerable.Range(hx - 2, 5).All(cx => _hud.Build.CheckPlacement(pathDef, cx, cz, 0, true, 0) == null))
            // 0.38: room for stone stairs on the other side (x hx-1..hx, rising towards +Z onto the wall) and their foot
            && Enumerable.Range(z - 9, 9).All(cz => Enumerable.Range(hx - 2, 4).All(cx => Free(cx, cz) && _hud.Build.CheckPlacement(pathDef, cx, cz, 0, true, 0) == null));
        int wz = hz;
        int baseX = hx;
        bool rowFound = false;
        foreach (int dx in new[] { 0, 6, -6, 12, -12, 18, -18, 24 })
        {
            hx = baseX + dx;
            foreach (int dz in new[] { 0, -2, 2, -4, 4, -6, 6, -8, 8 })
                if (RowOk(hz + dz)) { wz = hz + dz; rowFound = true; break; }
            if (rowFound) break;
        }
        // 0.38: no free row near the open ground (or OpenGround found none, e.g. after many earlier steps of a shard in a
        // forest): search rings around the hero for a row with every cell checked, instead of using an unchecked spot.
        for (int r = 6; r <= 72 && !rowFound; r += 3)
        {
            int n = Math.Max(8, (int)(2 * Math.PI * r / 4));
            for (int i = 0; i < n && !rowFound; i++)
            {
                double a = 2 * Math.PI * i / n;
                hx = (int)Math.Floor(p.WorldX + r * Math.Cos(a));
                int cz = (int)Math.Floor(p.WorldZ + r * Math.Sin(a));
                if (RowOk(cz)) { wz = cz; rowFound = true; }
            }
        }
        if (!rowFound)
        {
            hx = baseX;
            GD.Print(Inv($"[mp] ways: no free level row within 72 m of ({p.WorldX:0}, {p.WorldZ:0}), trying ({hx}, {wz})")); // 0.49: the reason of what fails below
        }
        if (Dist(p.WorldX, p.WorldZ, hx - 3.5, wz + 7.5) > 1.5) // the free row lies elsewhere: the hero walks over first (reach, 0.38: and off the line)
        {
            p.WalkTo(hx - 3.5, wz + 7.5);
            await WaitFor(() => !InGame || !p.HasTarget, 40);
            if (!InGame) return;
        }
        var menu = _hud.Build;
        menu.Open();
        menu.Select(DefenseRules.StoneWall);
        await Frames(2);
        menu.BeginWallLine(hx - 1, wz);
        string sent = menu.EndWallLine(hx + 1, wz);
        menu.Close();
        await WaitFor(() => !InGame || Enumerable.Range(hx - 1, 3).All(x => At(DefenseRules.StoneWall, x, wz) != null), 5);
        if (!InGame) return;
        var walk = Enumerable.Range(hx - 1, 3).Select(x => At(DefenseRules.StoneWall, x, wz)).ToList();
        bool built = await WaitFor(() => !InGame || walk.All(s => s != null && _session.Buildings.Get(s.Id)?.Construction == null), 90);
        if (!InGame) return;
        // Wooden stairs up to the middle segment (rising towards −Z), built by the hero (who first steps aside).
        p.WalkTo(hx - 3.5, wz + 7.5, 0);
        await WaitFor(() => !InGame || !p.HasTarget, 20);
        if (!InGame) return;
        string stairsWhy = _hud.Build.CheckPlacement(stairsDef, hx, wz + 1, 0, true, 0);
        _session.Actions.Send(new PlaceBuildingCommand("building.stairs", hx, wz + 1, 0));
        await WaitFor(() => !InGame || At("building.stairs", hx, wz + 1) != null, 5);
        var stairs = At("building.stairs", hx, wz + 1);
        if (stairs != null) p.StartUsing(stairs);
        bool stairsBuilt = stairs != null && await WaitFor(() => !InGame || _session.Buildings.Get(stairs.Id)?.Construction == null, 60);
        if (!InGame) return;
        // A gravel path of three cells beside the stairs.
        _session.Actions.Send(new PlaceWallCommand(WayRules.Path, hx + 2, wz + 3, hx + 4, wz + 3));
        await WaitFor(() => !InGame || Enumerable.Range(hx + 2, 3).All(x => At(WayRules.Path, x, wz + 3) != null), 5);
        var path = Enumerable.Range(hx + 2, 3).Select(x => At(WayRules.Path, x, wz + 3)).Where(b => b != null).ToList();
        if (path.Count > 0) p.StartUsing(path[0]);
        bool pathBuilt = path.Count == 3 && await WaitFor(() => !InGame || path.All(b => _session.Buildings.Get(b.Id)?.Construction == null), 40);
        if (!InGame) return;
        // Up onto the deck.
        float ground = _world.Generator.Height(hx + 1.5, wz + 3.5);
        p.StopUsing(); // as a click does: a path not reached yet would end the walk when he passes it
        p.WalkTo(hx + 1.5, wz + 0.5, 1);
        float top = -999f;
        bool up = await WaitFor(() =>
        {
            if (!InGame) return true;
            top = Math.Max(top, p.Elevation - ground);
            return p.Elevation > ground + 2f && Dist(p.WorldX, p.WorldZ, hx + 1.5, wz + 0.5) < 1.2;
        }, 25);
        if (!InGame) return;
        string ends = "-";
        if (stairs != null && _session.Buildings.Get(stairs.Id) is { } sb)
        {
            var (eb, et) = LevelRules.StairEnds(_session.Buildings, sb, stairsDef, p.GroundAt);
            ends = Inv($"{eb:0.00}->{et:0.00}");
        }
        float deckH = _world.Ways.Deck(hx + 1.5, wz + 0.5) ?? -1f;
        GD.Print(Inv($"[mp] ways: walk={walk.Count(s => s != null)} ids={string.Join(",", walk.Select(s => s?.Id ?? 0))} built={built} stairs={stairs?.Id ?? 0} built={stairsBuilt} why='{stairsWhy}' path={path.Count} built={pathBuilt} hero-height={top:0.0} up={up} search={p.LastPathStatus} pts={p.PathPoints.Count} ends={ends} deck={deckH:0.00} ground={ground:0.00} ok={sent == null && walk.All(s => s != null) && built && stairsBuilt && pathBuilt && up}"));
        // Down again, then a levelling ordered and cancelled.
        p.WalkTo(hx - 3.5, wz + 8.5, 0);
        await WaitFor(() => !InGame || !p.HasTarget, 25);
        if (!InGame) return;
        await MpWaysStoneStairs(p, hx, wz); // 0.38
        if (!InGame) return;
        p.WalkTo(hx - 3.5, wz + 8.5, 0);
        await WaitFor(() => !InGame || !p.HasTarget, 40);
        if (!InGame) return;
        int lx = hx - 6, lz = wz + 6;
        string levelWhy = null;
        foreach (var (dx, dz) in new[] { (0, 0), (-4, 0), (0, 4), (-4, 4), (4, 6), (-8, -4), (6, 8), (-10, 6), (0, 10), (-10, 0), (8, 12), (-6, 12) })
        {
            levelWhy = _hud.Build.LevelCheck(hx - 6 + dx + 0.5, wz + 6 + dz + 0.5, hx - 6 + dx + 3.5, wz + 6 + dz + 2.5);
            if (levelWhy == null)
            {
                lx = hx - 6 + dx;
                lz = wz + 6 + dz;
                break;
            }
        }
        int wood0 = _session.Village?.Count(VillageRules.LocalTeam, "item.wood") ?? 0;
        _session.Actions.Send(new LevelGroundCommand(lx + 0.5, lz + 0.5, lx + 3.5, lz + 2.5, (int)LevelToolRules.Mode.Flatten));
        TerrainEdit pad = null;
        bool planned = await WaitFor(() => !InGame || (pad = _world.Generator.Edits.All.FirstOrDefault(e => !e.Done && PadRules.IsPad(e) && Math.Abs(e.X0 - lx) < 0.5 && Math.Abs(e.Z0 - lz) < 0.5)) != null, 5);
        if (!InGame) return;
        bool dropped = false, siteGone = false, refunded = false;
        int paid = wood0 - (_session.Village?.Count(VillageRules.LocalTeam, "item.wood") ?? 0);
        string cancelAt = "-";
        if (pad != null)
        {
            // Within reach of the site, then tear it down (a site goes at once; Cancel would only stop a timed tear-down).
            if (_session.Buildings.Get(pad.Site) is { } ps)
            {
                var pf = ps.GetFootprint();
                // 0.49 (r46b: "at=26.9m", so the server refused the cancel): until he is there, from another side if one has no way.
                foreach (var (dx, dz) in new[] { (-3, 0), (3, 0), (0, 3), (0, -3) })
                {
                    p.WalkTo(pf.CenterX + dx, pf.CenterZ + dz, 0);
                    await WaitFor(() => !InGame || !p.HasTarget || pf.DistanceTo(p.WorldX, p.WorldZ) < 2.5, 60);
                    if (!InGame) return;
                    if (pf.DistanceTo(p.WorldX, p.WorldZ) < 4) break;
                }
            }
            if (_session.Buildings.Get(pad.Site) is { } cs) cancelAt = Inv($"{cs.GetFootprint().DistanceTo(p.WorldX, p.WorldZ):0.0}m");
            _session.Actions.Send(new RemoveBuildingCommand(pad.Site)); // cancel the site: gone at once, its plan dropped
            dropped = await WaitFor(() => !InGame || _world.Generator.Edits.Get(pad.Id) == null, 8);
            siteGone = _session.Buildings.Get(pad.Site) == null;
            // 0.38: the cost comes back into the store (other workers may add wood meanwhile: at least as much as before).
            refunded = await WaitFor(() => !InGame || (_session.Village?.Count(VillageRules.LocalTeam, "item.wood") ?? 0) >= wood0, 5);
        }
        GD.Print(Inv($"[mp] ways-level: pad={pad?.Id ?? 0} planned={planned && pad != null} h={pad?.H0 ?? 0:0.0} dropped={dropped} site-gone={siteGone} paid={paid} refunded={refunded} at={cancelAt} why='{levelWhy}' ok={pad != null && dropped && siteGone && refunded}"));
        _session.Actions.Send(new JobPriorityCommand("build", jobs0 != null && jobs0.TryGetValue("build", out int b0) ? b0 : 0));
    }

    readonly HashSet<long> _mpWallWalkDone = new();

    /// <summary>Observer side: finished wall walk segments ("[mp] wallwalk #id done=True") and planned levellings ("[mp] waylevel #id").</summary>
    void MpWatchWays()
    {
        if (!MpRuns("ways")) return;
        void Log(Building b)
        {
            if (b == null || b.Construction != null || !WayRules.IsWalkway(b.Def) || !_mpWallWalkDone.Add(b.Id)) return;
            GD.Print($"[mp] wallwalk #{b.Id} at ({b.X}, {b.Z}) done=True");
        }
        _session.Buildings.Added += Log;
        _session.Buildings.Changed += Log;
        if (_world?.Generator?.Edits is { } edits)
            edits.Changed += (e, _) =>
            {
                if (e == null || e.Done || !PadRules.IsPad(e) || e.Site == 0) return;
                GD.Print(edits.Get(e.Id) == null ? $"[mp] waylevel #{e.Id} dropped" : Inv($"[mp] waylevel #{e.Id} planned h={e.H0:0.0}")); // 0.38: the cancel too
            };
    }
}
