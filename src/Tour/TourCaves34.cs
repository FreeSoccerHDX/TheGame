using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using ModularSandbox.Core;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.UI;
using ModularSandbox.World;

namespace ModularSandbox;

public partial class Main
{
    /// <summary>
    /// Tour step "cavefp" (0.31, reworked 0.34): in a cave the view is always first person (no key X, no option), the map
    /// refuses, the compass stays but shows no waypoint target, the cave minimap replaces the corner minimap and shows
    /// only explored cells and the exit; walking explores more (authority and view agree); an open window frees the mouse;
    /// the look speed follows GameSettings.MouseSensitivity; a click on the crosshair attacks; leaving restores the normal
    /// camera, the minimap and the target; entering again keeps what was explored. Scripted: no mouse capture (WantsCapture
    /// is checked instead) and the script aims itself.
    /// </summary>
    async Task TourCaveFirstPerson(string dir)
    {
        var p = _world.Player;
        var rig = _world.Rig;
        var site = NearestMouth(out double homeX, out double homeZ);
        var hud = CaveHud.Ensure(_hud);
        var map = MapWindow.Find(_hud);
        var mm = Minimap.Find(_hud);
        var cmap = CaveMinimap.Find(_hud);
        var compass = _hud.CompassView;
        if (site == null || _caveFirstPerson == null || map == null || mm == null || cmap == null || compass == null)
        {
            GD.Print("[auto] cavefp: setup ok=False");
            return;
        }
        var mode0 = _authority.EnemyMode;
        _authority.EnemyMode = EnemyMode.Normal;
        bool showMinimap0 = GameSettings.Current.ShowMinimap, mapLayer0 = MapWindow.IsLayerOn(WaypointLayer);
        float sens0 = GameSettings.Current.MouseSensitivity;
        GameSettings.Current.ShowMinimap = true;
        map.SetLayer(WaypointLayer, true);
        int id = site.Id;
        long wp = 0;
        void Heal()
        {
            var v = _authority.VitalsOf(NetConst.HostNetId);
            v?.Set(Math.Max(v.Food, 80), Math.Max(v.Water, 80), 100);
        }
        int ViewCells() => CaveMapRules.Count(_caveView.ExploredOf(id));
        int AuthorityCells() => CaveMapRules.Count(_authority.CaveMapOf(NetConst.HostNetId, id));
        try
        {
            // A compass target near home (removed at the end).
            _session.Actions.Send(new WaypointCommand("add", X: homeX + 30, Z: homeZ - 20, Name: "Höhlentest Ziel", Icon: "star", Share: (int)WaypointShare.Me, Color: 2));
            await WaitFor(() => _wpView.All.Any(w => w.Name == "Höhlentest Ziel"), 3);
            wp = _wpView.All.FirstOrDefault(w => w.Name == "Höhlentest Ziel")?.Id ?? 0;
            SetWaypointTarget(wp);

            _session.Actions.Send(new DebugCaveCommand(id, "reset"));
            _session.Actions.Send(new DebugCaveCommand(id, "teleport"));
            await WaitFor(() => Dist(p.WorldX, p.WorldZ, site.OutsidePos.X, site.OutsidePos.Z) < 1.5, 5);
            await WaitFor(() => hud.PromptShown == CaveRules.TextEnter, 3);
            await Frames(3);
            // Outside: the map opens, the compass points to the target, normal camera.
            PressKey(Key.M);
            await Frames(3);
            bool outsideMap = map.IsOpen;
            PressKey(Key.M);
            await Frames(3);
            bool outsideTarget = compass.Target?.Invoke() != null;
            bool outsideNormal = !_caveFirstPerson.Active && !rig.FirstPerson;
            GD.Print($"[auto] cavefp: outside: map opens {outsideMap}, compass target {outsideTarget}, normal camera {outsideNormal}, key X gone {!InputMap.HasAction("cave_view")} ok={outsideMap && wp != 0 && outsideTarget && outsideNormal && !InputMap.HasAction("cave_view")}");

            // Inside: first person by itself.
            int events0 = _caveView.MapEvents;
            hud.Press();
            bool inside = await WaitFor(() => site.Contains(p.WorldX, p.WorldZ) && _caveView.HeroCave == id, 5);
            bool on = await WaitFor(() => _caveFirstPerson.Active && rig.FirstPerson, 3);
            await Wait(0.5);
            await WaitUntil(() => _world.Terrain.IsSettled, 20);
            int refused0 = map.RefusedCount;
            PressKey(Key.M);
            await Frames(4);
            bool mapRefused = !map.IsOpen && map.RefusedCount == refused0 + 1;
            bool compassShown = compass.IsVisibleInTree();
            bool noTarget = compass.Target?.Invoke() == null && !mm.TargetLineShown;
            GD.Print($"[auto] cavefp: inside {inside}: map refused {mapRefused} ('{CaveRules.TextNoMap}'), compass shown {compassShown}, no waypoint target {noTarget} ok={inside && mapRefused && compassShown && noTarget}");

            var model = p.GetNodeOrNull<Node3D>("Model");
            float eye = rig.Camera.Position.Y - p.Elevation;
            bool hidden = model != null && !model.Visible;
            GD.Print(Inv($"[auto] cavefp: first person by itself {on}, eye height {eye:0.00} m, crosshair {hud.CrosshairShown}, ceiling {_caveView.Ceiling}, figure hidden {hidden} ok={on && Math.Abs(eye - CameraRig.EyeHeight) < 0.3f && hud.CrosshairShown && _caveView.Ceiling && hidden}"));

            // Cave minimap: explored cells only, the exit marked, the corner minimap hidden.
            bool got = await WaitFor(() => _caveView.MapEvents > events0 && ViewCells() > 0, 3);
            cmap.RedrawNow();
            await Frames(4);
            int cells0 = ViewCells();
            int all = site.Layout.Width * site.Layout.Depth;
            await Shot(dir, "cave_first_person");
            GD.Print($"[auto] cavefp: cave minimap shown {cmap.Shown} (corner minimap {mm.MapShown}), explored {cells0}/{all} cells (drawn {cmap.DrawnCells}), exit marked {cmap.ExitDrawn} inside {cmap.ExitInside}, events {got} ok={got && cmap.Shown && !mm.MapShown && cells0 > 0 && cells0 < all / 2 && cmap.DrawnCells > 0 && cmap.ExitDrawn && cmap.ExitInside}");

            // Walking explores more; the authority keeps the same cells.
            var (ex, ez) = site.ExitPos;
            var lay = site.Layout;
            var dist = lay.Distances(site.CellOf(ex, ez).X + 0.5, site.CellOf(ex, ez).Z + 0.5);
            var room = lay.Rooms.Select(r => (Room: r, D: (int)r.CenterX >= 0 && (int)r.CenterZ >= 0 ? dist[(int)r.CenterZ * lay.Width + (int)r.CenterX] : -1))
                .Where(r => r.D >= 8).OrderBy(r => r.D).FirstOrDefault();
            bool walked = false;
            if (room.D > 0)
            {
                var (rx, rz) = site.World(room.Room.CenterX, room.Room.CenterZ);
                walked = await WalkCave(site, rx, rz, 3.0, 25, () =>
                {
                    Heal();
                    return false;
                });
            }
            await WaitFor(() => ViewCells() == AuthorityCells() && ViewCells() > cells0, 2);
            cmap.RedrawNow();
            await Frames(4);
            // 0.40: both counts at the same moment; the screenshot takes a while and monsters may push the hero on meanwhile.
            await WaitFor(() => ViewCells() == AuthorityCells(), 2);
            int cells1 = ViewCells(), known = AuthorityCells();
            await Shot(dir, "cave_minimap_explored");
            GD.Print($"[auto] cavefp: walked to a room {walked} ({room.D} cells away): explored {cells0} -> {cells1}, authority {known}, exit on the map {cmap.ExitDrawn} (rim {!cmap.ExitInside}) ok={cells1 > cells0 && cells1 == known && cmap.ExitDrawn}");

            // A window frees the mouse; the look speed follows the setting.
            bool wants = _caveFirstPerson.WantsCapture;
            _hud.Inventory.Open(_session.Inventory);
            await Frames(3);
            bool freed = !_caveFirstPerson.WantsCapture;
            _hud.Inventory.Close();
            await Frames(3);
            bool back = _caveFirstPerson.WantsCapture;
            GameSettings.Current.MouseSensitivity = 2f;
            await Frames(2);
            float fast = rig.LookSensitivity;
            GameSettings.Current.MouseSensitivity = 1f;
            await Frames(2);
            float normal = rig.LookSensitivity;
            GD.Print(Inv($"[auto] cavefp: mouse captured in first person {wants}, freed while the inventory is open {freed}, captured again {back}; look speed {normal:0.00000} x2 = {fast:0.00000} ok={wants && freed && back && Math.Abs(normal - CaveFirstPerson.BaseLookSensitivity) < 1e-6f && Math.Abs(fast - 2 * normal) < 1e-6f}"));

            await TourCaveClicks(p);
            await TourCaveReach(site, p); // 0.39 (TourCaveReach39.cs)

            // Combat through the crosshair (the script aims at the middle of the screen itself).
            bool awake = await WaitFor(() => _authority.CaveActive(id) && _authority.CaveUnits(id).Any(), 5);
            var boss = _authority.CaveBoss(id);
            var foe = _authority.CaveUnits(id).Where(u => u.Id != boss?.Id).OrderBy(u => Dist(u.X, u.Z, p.WorldX, p.WorldZ)).FirstOrDefault();
            bool attacked = false, killed = false;
            if (foe != null)
            {
                foreach (var (dx, dz) in new[] { (3.0, 0.0), (-3.0, 0.0), (0.0, 3.0), (0.0, -3.0), (2.0, 2.0), (-2.0, -2.0) })
                    if (site.FloorAt(foe.X + dx, foe.Z + dz) && !_world.Generator.Caves.WallAt(foe.X + dx, foe.Z + dz, 0.5))
                    {
                        _world.TeleportPlayer(foe.X + dx, foe.Z + dz);
                        break;
                    }
                rig.SnapToTarget();
                var centre = GetViewport().GetVisibleRect().Size * 0.5f;
                p.AimOverride = centre;
                for (int i = 0; i < 25 && _world.Units.HoverEnemy?.Id != foe.Id; i++)
                {
                    if (_session.Units.Get(foe.Id) is not { } f) break;
                    double fx = f.X - p.WorldX, fz = f.Z - p.WorldZ, d = Math.Max(0.5, Math.Sqrt(fx * fx + fz * fz));
                    float yaw = Mathf.Atan2((float)-fx, (float)-fz);
                    float pitch = Mathf.RadToDeg(Mathf.Atan2(0.5f - CameraRig.EyeHeight, (float)d));
                    rig.Look(Mathf.Wrap(yaw - rig.Yaw, -Mathf.Pi, Mathf.Pi), pitch - rig.LookPitch);
                    Heal();
                    await Wait(0.1);
                }
                TourEquipClub(); // 0.34: weapon slot (TourWeapons.cs)
                int hits0 = p.HitsSent;
                GD.Print($"[auto] cavefp: crosshair on the monster {_world.Units.HoverEnemy?.Id == foe.Id}");
                string Aim()
                {
                    if (_session.Units.Get(foe.Id) is not { } f) return "gone";
                    return Inv($"at {Dist(f.X, f.Z, p.WorldX, p.WorldZ):0.0} m, hover {_world.Units.HoverEnemy?.Id}, picked {_world.Units.PickUnit(centre)?.Id}, foe {foe.Id}, target {p.AttackTargetId}, hits {p.HitsSent - hits0}");
                }
                string before = Aim();
                Click(centre);
                await Frames(1);
                string after = Aim();
                attacked = await WaitFor(() => p.HitsSent > hits0 || p.AttackTargetId == foe.Id, 4);
                if (!attacked) GD.Print($"[auto] cavefp: click: before {before}; after {after}; 4 s later {Aim()}");
                killed = await WaitFor(() =>
                {
                    Heal();
                    if (!p.IsAttacking && _session.Units.Get(foe.Id) != null) p.StartAttack(foe.Id);
                    return _session.Units.Get(foe.Id) == null;
                }, 25);
                p.AimOverride = null;
                await Shot(dir, "cave_first_person_fight");
            }
            GD.Print($"[auto] cavefp: click on the crosshair attacks the monster {attacked}, it fell {killed} (monsters awake {awake}) ok={foe != null && attacked && killed}");

            // Leave: normal camera, figure, minimap and target back.
            int cellsBefore = AuthorityCells();
            p.StopAttack();
            _session.Actions.Send(new DebugCaveCommand(id, "teleport"));
            bool left = await WaitFor(() => !HeroUnderground && !_caveFirstPerson.Active && !rig.FirstPerson, 5);
            await Frames(4);
            bool shown = model == null || model.Visible;
            bool restored = mm.MapShown && !cmap.Shown && compass.Target?.Invoke() != null && !hud.CrosshairShown;
            GD.Print($"[auto] cavefp: left {left}: normal camera, figure shown {shown}, minimap {mm.MapShown}, cave minimap {cmap.Shown}, compass target {compass.Target?.Invoke() != null}, crosshair {hud.CrosshairShown} ok={left && shown && restored}");

            // Enter again: the explored part is still there (kept per player and cave, saved in caves.json).
            bool prompt = await WaitFor(() => hud.PromptShown == CaveRules.TextEnter, 4);
            await Wait(0.5);
            int events1 = _caveView.MapEvents;
            _session.Actions.Send(new CaveCommand(id, CaveAction.Enter));
            bool again = await WaitFor(() => _caveView.HeroCave == id, 5);
            bool sentAgain = await WaitFor(() => _caveView.MapEvents > events1, 3);
            int kept = ViewCells();
            bool saved = _session.Caves.Maps.ToData().Any(d => d.Cave == id && d.Cells.Length > 0);
            GD.Print(Inv($"[auto] cavefp: entered again {again} (prompt {prompt}, at {Dist(p.WorldX, p.WorldZ, site.EntranceX, site.EntranceZ):0.0} m), map sent again {sentAgain}: explored {kept} (before {cellsBefore}), in the save {saved} ok={again && sentAgain && kept >= cellsBefore && cellsBefore > 0 && saved}"));
        }
        catch (Exception e)
        {
            GD.Print($"[auto] cavefp: failed {e.Message} ok=False");
        }
        finally
        {
            p.StopAttack();
            p.AimOverride = null;
            if (_world.Generator.Caves.InCave(p.WorldX, p.WorldZ)) _session.Actions.Send(new DebugCaveCommand(id, "teleport"));
            await Wait(0.4);
            _world.TeleportPlayer(homeX, homeZ);
            rig.SnapToTarget();
            await Frames(3);
            if (_hud.Inventory.IsOpen) _hud.Inventory.Close();
            SetWaypointTarget(0);
            if (wp != 0) _session.Actions.Send(new WaypointCommand("remove", wp));
            map.SetLayer(WaypointLayer, mapLayer0);
            GameSettings.Current.ShowMinimap = showMinimap0;
            GameSettings.Current.MouseSensitivity = sens0;
            _authority.EnemyMode = mode0;
            bool back = !rig.FirstPerson && !_caveFirstPerson.Active && compass.IsVisibleInTree();
            GD.Print($"[auto] cavefp: outside again: normal camera, compass shown ok={back}");
        }
        GD.Print("[auto] cavefp: done");
    }
}
