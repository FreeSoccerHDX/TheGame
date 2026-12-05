using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using ModularSandbox.Core;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.UI;
using ModularSandbox.World;

namespace ModularSandbox;

// Worker units (0.11, stage 31): loading, the single-player tour step and the multiplayer step.
public partial class Main
{
    static void LoadUnits(SaveInfo save, WorldSession session)
    {
        session.Units.Load(SaveSystem.EntitiesFolder(save));
        if (session.Units.LastError != null) GD.PushWarning($"[save] {session.Units.LastError}");
        GD.Print($"[save] units: {session.Units.Count}");
    }

    /// <summary>
    /// Single-player tour step (--shots), after TourPath: spawns three workers next to the hero in a
    /// forest (GameAuthority.SpawnWorker), takes the close-up "workers", selects them with a real
    /// mouse drag, right-clicks a tree and checks that they walk, chop, carry and unload at a
    /// drop-off (the village's, or a chest through the test hook while the village is a stub).
    /// Then Esc, "." (idle worker) and a move order. Prints "[auto] workers: … ok=…" lines.
    /// </summary>
    async Task TourWorkers(string dir)
    {
        var p = _world?.Player;
        var units = _world?.Units;
        if (p == null || units == null || _authority == null)
        {
            GD.Print("[auto] workers: setup ok=False (no player, unit view or authority)");
            return;
        }
        var deposits = new List<(long Unit, string Item, int Offered, int Accepted)>();
        void OnDeposit(Unit u, string item, int offered, int accepted) => deposits.Add((u.Id, item, offered, accepted));
        _authority.UnitDeposited += OnDeposit;
        try
        {
            var place = FindPlace(h => h > 2f && h < 12f, biome: "Wald") ?? (p.WorldX, p.WorldZ);
            var tree = FindNode(place.X, place.Z, n => n.IsTree && !_session.Changes.IsDepleted(n.Id), 80);
            if (tree == null)
            {
                GD.Print("[auto] workers: no tree found ok=False");
                return;
            }
            // Stand 7 m south of the tree on free ground.
            _world.TeleportPlayer(tree.X + 1.5, tree.Z + 7);
            _world.Rig.RotateTo(0f);
            _world.Rig.ZoomTo(16f, 55f);
            _world.Rig.SnapToTarget();
            await Wait(0.8);
            await WaitUntil(() => _world.Terrain.IsSettled, 20);

            // A drop-off near the work area: the village's (IsDropOff) or a chest through the test hook.
            int team = _authority.TeamOf(NetConst.HostNetId);
            bool village = _session.Buildings.All.Any(b => _authority.IsDropOff(b) && b.GetFootprint().DistanceTo(p.WorldX, p.WorldZ) < 40);
            long chestId = 0;
            if (!village)
            {
                // A free cell a few metres beside the hero.
                var chestDef = BuildingDatabase.Get("building.chest");
                int sx = (int)Math.Floor(p.WorldX + 4), sz = (int)Math.Floor(p.WorldZ + 1);
                for (int i = 0; i < 60 && _hud.Build.CheckPlacement(chestDef, sx, sz, 0) != null; i++)
                {
                    double ang = i * 2.4, r = 2 + i * 0.25;
                    sx = (int)Math.Floor(p.WorldX + Math.Cos(ang) * r);
                    sz = (int)Math.Floor(p.WorldZ + Math.Sin(ang) * r);
                }
                var chest = _session.Buildings.Add(new Building { Def = "building.chest", X = sx, Z = sz, Owner = GameSettings.Current.PlayerId });
                chestId = chest.Id;
                _authority.DropOffOverride = b => _authority.IsDropOff(b) || b.Id == chestId;
                _authority.DepositOverride = (t, item, count) => _authority.VillageDeposit(t, item, count) is > 0 and var got ? got : count;
            }
            GD.Print(Inv($"[auto] workers: drop-off {(village ? "village" : $"chest #{chestId} (test hook)")} ok=True"));

            // Three workers in front of the hero (towards the camera).
            int before = _authority.WorkerCount(team);
            var ids = new List<long>();
            for (int i = 0; i < 3; i++) ids.Add(_authority.SpawnWorker(team, p.WorldX - 1.2 + i * 1.2, p.WorldZ + 2.0));
            await Frames(3);
            bool shown = ids.All(id => id > 0 && units.ModelOf(id) != null);
            GD.Print(Inv($"[auto] workers: spawned {string.Join(", ", ids.Select(id => "#" + id))}, count {before} -> {_authority.WorkerCount(team)}, drawn {units.Count} ok={shown && _authority.WorkerCount(team) == before + 3}"));

            // Close-up: the gnomes turned towards the camera, one with each tool, one carrying.
            var close = ids.Select(_session.Units.Get).ToList();
            foreach (var u in close) u.Facing = Mathf.Wrap(_world.Rig.Yaw + Mathf.Pi, -Mathf.Pi, Mathf.Pi);
            units.ModelOf(ids[0])?.SetTool("axe");
            units.ModelOf(ids[2])?.SetTool("pickaxe");
            _world.Rig.ZoomTo(5.5f, 22f);
            await Wait(2.0);
            await Shot(dir, "workers");
            GD.Print(Inv($"[auto] workers: close-up taken, worker height {WorkerModel.Height:0.00} m (hero ~1.8 m, {WorkerModel.Height / 1.8f:P0}) ok=True"));

            // Box selection with real mouse events: from empty ground around the three workers.
            _world.Rig.ZoomTo(16f, 55f);
            await Wait(1.2);
            var cam = _world.Rig.Camera;
            var pts = ids.Select(id => cam.UnprojectPosition(units.RenderCenter(id) ?? Vector3.Zero)).ToList();
            var rect = new Rect2(pts[0], Vector2.Zero);
            foreach (var pt in pts) rect = rect.Expand(pt);
            var core = rect;
            Vector2 a = core.Grow(40f).Position, bEnd = core.Grow(40f).End;
            // 0.13: dense forest on flat ground can cover every corner with a crown; grow the box until a corner is free.
            bool found = false;
            for (float grow = 40f; grow <= 220f && !found; grow += 30f)
            {
                rect = core.Grow(grow);
                foreach (var (s, e) in new[] { (rect.Position, rect.End), (rect.End, rect.Position), (new Vector2(rect.End.X, rect.Position.Y), new Vector2(rect.Position.X, rect.End.Y)), (new Vector2(rect.Position.X, rect.End.Y), new Vector2(rect.End.X, rect.Position.Y)) })
                {
                    if (UnitView.HeroTarget(p, s) || units.PickUnit(s) != null) continue;
                    (a, bEnd) = (s, e);
                    found = true;
                    break;
                }
            }
            Drag(a, bEnd, true);
            await Frames(2);
            bool boxOk = ids.All(units.Selected.Contains) && units.Selected.Count == 3;
            await Wait(0.3);
            await Shot(dir, "workers_selected");
            GD.Print(Inv($"[auto] workers: box select from ({a.X:0}, {a.Y:0}) to ({bEnd.X:0}, {bEnd.Y:0}): selected {units.Selected.Count} | panel '{units.Panel.PanelText}' ok={boxOk}"));

            // A short press without dragging on empty ground deselects; a click on a worker selects it.
            Drag(a, a + new Vector2(3, 2), false);
            await Frames(2);
            int afterClick = units.Selected.Count;
            Click(cam.UnprojectPosition(units.RenderCenter(ids[1]) ?? Vector3.Zero), MouseButton.Left);
            await Frames(2);
            bool single = units.Selected.Count == 1 && units.Selected.Contains(ids[1]);
            GD.Print(Inv($"[auto] workers: click on empty ground -> {afterClick} selected, click on a worker -> {units.Selected.Count} ok={afterClick == 0 && single && !p.HasTarget}"));
            units.Select(ids);

            // Right click on the tree: gather.
            var treeScreen = cam.UnprojectPosition(new Vector3((float)(tree.X - _world.OriginX), tree.Ground + 1.0f, (float)(tree.Z - _world.OriginZ)));
            Click(treeScreen, MouseButton.Right);
            await Frames(2);
            var order = units.LastOrder;
            bool gatherOk = order?.Order == UnitOrder.Gather && close.All(u => u.Order == UnitOrder.Gather);
            GD.Print(Inv($"[auto] workers: right click on {tree.Id}: order {order?.Order} node {order?.Node}, hero walking {p.HasTarget} ok={gatherOk && !p.HasTarget}"));

            var start = close.ToDictionary(u => u.Id, u => (u.X, u.Z));
            bool walked = false, chopped = false, carried = false, shotCarry = false;
            var worked = order?.Node is { } on && _world.Resources.Get(on) is { } picked ? picked : tree;
            double units0 = _session.Changes.UnitsLeft(worked.Id, worked.MaxUnits, worked.RegenPerHour);
            bool shotWork = false;
            ulong t0 = Time.GetTicksMsec();
            while (Time.GetTicksMsec() - t0 < 60000 && deposits.Count(d => d.Accepted > 0) == 0)
            {
                await Frames(2);
                walked |= close.Any(u => Dist(u.X, u.Z, start[u.Id].X, start[u.Id].Z) > 2.0);
                chopped |= close.Any(u => u.Activity == UnitActivity.Work);
                if (!shotWork && Time.GetTicksMsec() - t0 > 2500 && close.Any(u => u.Activity == UnitActivity.Work))
                {
                    shotWork = true;
                    _world.Rig.ZoomTo(7f, 30f);
                    await Wait(1.0);
                    await Shot(dir, "workers_work");
                    _world.Rig.ZoomTo(16f, 55f);
                }
                if (close.Any(u => u.CarryCount >= 4)) carried = true;
                if (!shotCarry && close.FirstOrDefault(u => u.CarryCount >= 4 && u.Activity == UnitActivity.Walk) is { } c)
                {
                    shotCarry = true;
                    _world.Rig.ZoomTo(9f, 40f);
                    await Wait(0.4);
                    await Shot(dir, "workers_carry");
                    _world.Rig.ZoomTo(16f, 55f);
                }
            }
            double units1 = _session.Changes.UnitsLeft(worked.Id, worked.MaxUnits, worked.RegenPerHour);
            var dep = deposits.FirstOrDefault(d => d.Accepted > 0);
            GD.Print(Inv($"[auto] workers: walked={walked} chopped={chopped} (tree {worked.Id} {units0:0.0} -> {units1:0.0} units, depleted {_session.Changes.IsDepleted(worked.Id)}) carried={carried} drop-off {Dist(p.WorldX, p.WorldZ, _session.Buildings.Get(chestId)?.X ?? 0, _session.Buildings.Get(chestId)?.Z ?? 0):0.0} m from the hero, deposit {dep.Item}×{dep.Accepted} by #{dep.Unit} after {(Time.GetTicksMsec() - t0) / 1000.0:0.0} s ok={walked && chopped && carried && dep.Accepted > 0}"));
            await Shot(dir, "workers_after");

            // Esc deselects, "." selects an idle worker, a move order makes them walk there.
            Input.ParseInputEvent(new InputEventAction { Action = "ui_cancel", Pressed = true });
            Input.ParseInputEvent(new InputEventAction { Action = "ui_cancel", Pressed = false });
            await Frames(2);
            int afterEsc = units.Selected.Count;
            units.Select(ids);
            double mx = p.WorldX - 4, mz = p.WorldZ + 3;
            // A free ground spot (no tree/rock or building within 3 m), so the right click is a move order.
            foreach (var (ox, oz) in new[] { (-4, 3), (4, 3), (-4, -3), (4, -3), (-6, 0), (6, 0), (0, 6), (0, -6), (-8, 5), (8, -5) })
            {
                double cx = p.WorldX + ox, cz = p.WorldZ + oz;
                bool nodeNear = FindNode(cx, cz, n => !_session.Changes.IsDepleted(n.Id), 7) != null;
                bool buildingNear = _session.Buildings.All.Any(b => Dist(b.X + 0.5, b.Z + 0.5, cx, cz) < 7);
                var sc = cam.UnprojectPosition(new Vector3((float)(cx - _world.OriginX), Mathf.Max(p.GroundAt(cx, cz), 0f), (float)(cz - _world.OriginZ)));
                bool picksSomething = p.PickNode(sc) != null || p.PickBuilding(sc) != null || p.PickPile(sc) != null;
                if (!nodeNear && !buildingNear && !picksSomething && p.GroundAt(cx, cz) > 0.2f) { mx = cx; mz = cz; break; }
            }
            var groundScreen = cam.UnprojectPosition(new Vector3((float)(mx - _world.OriginX), Mathf.Max(p.GroundAt(mx, mz), 0f), (float)(mz - _world.OriginZ)));
            Click(groundScreen, MouseButton.Right);
            await Frames(2);
            var moveCmd = units.LastOrder;
            await WaitFor(() => close.All(u => u.Order == UnitOrder.Idle), 20);
            double spread = close.Max(u => Dist(u.X, u.Z, moveCmd?.X ?? mx, moveCmd?.Z ?? mz));
            Input.ParseInputEvent(new InputEventAction { Action = "select_idle_workers", Pressed = true });
            Input.ParseInputEvent(new InputEventAction { Action = "select_idle_workers", Pressed = false });
            await Frames(2);
            bool idleSel = units.Selected.Count == 1 && _session.Units.Get(units.Selected.First())?.IsIdle == true;
            await Shot(dir, "workers_idle");
            GD.Print(Inv($"[auto] workers: esc -> {afterEsc} selected; move order {moveCmd?.Order}: all idle {close.All(u => u.Order == UnitOrder.Idle)}, farthest {spread:0.0} m from the point; '.' selects idle {idleSel}, button '{units.Panel.IdleButton.Text}' ok={afterEsc == 0 && moveCmd?.Order == UnitOrder.Move && spread < 3.0 && idleSel && units.Panel.IdleButton.Visible}"));
            units.Select(null);
        }
        catch (Exception e)
        {
            GD.Print($"[auto] workers: failed {e.Message} ok=False");
        }
        finally
        {
            _authority.UnitDeposited -= OnDeposit;
        }
    }

    /// <summary>A real mouse drag (press, motions, release) with the "interact" button, in UI units.</summary>
    void Drag(Vector2 from, Vector2 to, bool steps)
    {
        var vp = GetViewport();
        var a = UiScale.ToWindow(from);
        var b = UiScale.ToWindow(to);
        vp.PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = a, GlobalPosition = a, ButtonMask = MouseButtonMask.Left });
        int n = steps ? 6 : 1;
        for (int i = 1; i <= n; i++)
        {
            var m = a.Lerp(b, i / (float)n);
            vp.PushInput(new InputEventMouseMotion { Position = m, GlobalPosition = m, ButtonMask = MouseButtonMask.Left });
        }
        vp.PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = b, GlobalPosition = b });
    }

    // ---------------------------------------------------------------- multiplayer

    /// <summary>Logs the units every role sees: "[mp] unit= #id" from the snapshot, "unit+" when one appears, "unit-moved"/"unit-carry" once each.</summary>
    void MpWatchUnits()
    {
        var store = _session.Units;
        var first = new Dictionary<long, (double X, double Z)>();
        var movedLogged = new HashSet<long>();
        var carryLogged = new HashSet<long>();
        foreach (var u in store.All.OrderBy(u => u.Id))
        {
            GD.Print(Inv($"[mp] unit= #{u.Id} team={u.Team} at ({u.X:0.0}, {u.Z:0.0}) order={u.Order}"));
            first[u.Id] = (u.X, u.Z);
        }
        store.Added += u =>
        {
            GD.Print(Inv($"[mp] unit+ #{u.Id} team={u.Team} at ({u.X:0.0}, {u.Z:0.0})"));
            first[u.Id] = (u.X, u.Z);
        };
        async Task Loop()
        {
            while (!_mpDone && InGame)
            {
                foreach (var u in store.All)
                {
                    if (!first.TryGetValue(u.Id, out var f)) first[u.Id] = f = (u.X, u.Z);
                    double d = Dist(u.X, u.Z, f.X, f.Z);
                    if (d > 3 && movedLogged.Add(u.Id)) GD.Print(Inv($"[mp] unit-moved #{u.Id} dist={d:0.0} drawn={_world.Units?.ShownPosition(u.Id) != null}"));
                    if (u.CarryCount > 0 && carryLogged.Add(u.Id)) GD.Print(Inv($"[mp] unit-carry #{u.Id} {u.Carry}×{u.CarryCount}"));
                }
                await Wait(0.5);
            }
        }
        _ = Loop();
    }

    /// <summary>
    /// Client step (roles "a" and "walk", after the others): spawns three workers through the debug
    /// command, orders them to gather the nearest tree and waits until they felled it. Prints
    /// "[mp] workers: … ok=…".
    /// </summary>
    async Task MpWorkers()
    {
        var p = _world.Player;
        var store = _session.Units;
        // 0.13: at least 6 m from where the workers appear, so they must walk (flat forests grow right up to the hero).
        var tree = FindNode(p.WorldX, p.WorldZ, n => n.IsTree && !_session.Changes.IsDepleted(n.Id) && Dist(n.X, n.Z, p.WorldX + 1.5, p.WorldZ + 1.5) >= 6, 60);
        if (tree == null)
        {
            GD.Print("[mp] workers: no tree within 60 m ok=False");
            return;
        }
        var known = store.All.Select(u => u.Id).ToHashSet();
        _session.Actions.Send(new DebugSpawnWorkersCommand(3, p.WorldX + 1.5, p.WorldZ + 1.5));
        await WaitFor(() => !InGame || store.All.Count(u => !known.Contains(u.Id)) >= 3, 10);
        var mine = store.All.Where(u => !known.Contains(u.Id)).OrderBy(u => u.Id).ToList();
        if (!InGame || mine.Count < 3)
        {
            GD.Print($"[mp] workers: spawned {mine.Count} ok=False");
            return;
        }
        var start = mine.ToDictionary(u => u.Id, u => (u.X, u.Z));
        _session.Actions.Send(new UnitOrderCommand(mine.Select(u => u.Id).ToList(), UnitOrder.Gather, tree.X, tree.Z, tree.Id));
        bool moved = false, carried = false, worked = false;
        ulong t0 = Time.GetTicksMsec();
        while (InGame && Time.GetTicksMsec() - t0 < 45000 && !_session.Changes.IsDepleted(tree.Id))
        {
            await Wait(0.2);
            moved |= mine.Any(u => Dist(u.X, u.Z, start[u.Id].X, start[u.Id].Z) > 2);
            carried |= mine.Any(u => u.CarryCount > 0);
            worked |= mine.Any(u => u.Activity == UnitActivity.Work);
        }
        bool depleted = _session.Changes.IsDepleted(tree.Id);
        GD.Print(Inv($"[mp] workers: spawned={string.Join(",", mine.Select(u => "#" + u.Id))} tree={tree.Id} moved={moved} worked={worked} carried={carried} depleted={depleted} after {(Time.GetTicksMsec() - t0) / 1000.0:0.0} s ok={moved && carried && depleted}"));
        // 0.15: workers chop at a quarter of the speed, so the order would run on through the trees around the town centre
        // during the later steps (and fell the forestry step's planted trees): the order ends here.
        if (InGame) _session.Actions.Send(new UnitOrderCommand(mine.Select(u => u.Id).ToList(), UnitOrder.Idle, p.WorldX, p.WorldZ));
    }
}
