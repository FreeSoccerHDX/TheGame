using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.UI;
using ModularSandbox.World;

namespace ModularSandbox;

// 0.15 controls: worker orders in the hero mode (not only in the free camera), the orange "too far" placement,
// the clickable compass and the age advance below the resource bar. Tour step "controls", multiplayer step "controls".
public partial class Main
{
    /// <summary>Screen position of a unit's body (what a player clicks).</summary>
    Vector2 UnitScreen(Unit u)
    {
        float ground = Mathf.Max(TileBuilder.SurfaceHeight(_world.Generator, u.X, u.Z), 0f);
        return _world.Rig.Camera.UnprojectPosition(new Vector3((float)(u.X - _world.OriginX), ground + 0.55f, (float)(u.Z - _world.OriginZ)));
    }

    /// <summary>Screen position of the ground at a world point.</summary>
    Vector2 GroundScreen(double x, double z)
    {
        float ground = Mathf.Max(TileBuilder.SurfaceHeight(_world.Generator, x, z), 0f);
        return _world.Rig.Camera.UnprojectPosition(new Vector3((float)(x - _world.OriginX), ground, (float)(z - _world.OriginZ)));
    }

    /// <summary>A real mouse click with modifiers (UI units), like <see cref="Click"/>.</summary>
    void ClickMod(Vector2 position, MouseButton button, bool shift = false, bool alt = false)
    {
        var vp = GetViewport();
        position = UiScale.ToWindow(position);
        vp.PushInput(new InputEventMouseButton { ButtonIndex = button, Pressed = true, Position = position, GlobalPosition = position, ShiftPressed = shift, AltPressed = alt });
        vp.PushInput(new InputEventMouseButton { ButtonIndex = button, Pressed = false, Position = position, GlobalPosition = position, ShiftPressed = shift, AltPressed = alt });
    }

    /// <summary>
    /// A world click straight into the worker input (the path the hero's unhandled input takes first): the multiplayer
    /// clients run headless, where pushed mouse events do not reach the world. Positions in viewport pixels.
    /// </summary>
    static void WorldClick(UnitView units, Vector2 at, MouseButton button, bool shift = false)
    {
        foreach (bool pressed in new[] { true, false })
        {
            var e = new InputEventMouseButton { ButtonIndex = button, Pressed = pressed, Position = at, GlobalPosition = at, ShiftPressed = shift };
            if (pressed) units.HandleInput(e);
            else units._Input(e); // ends a press on the ground
        }
    }

    /// <summary>
    /// Tour step "controls" (0.15): (1) hero mode (no free camera): a click selects a worker, a box selects two, a
    /// right click orders them (the hero stays), Alt+right click lets the hero walk, Esc deselects without the pause
    /// menu, a right click without a selection walks the hero, a click on empty ground deselects (screenshot
    /// "controls_orders"); (2) compass clicks: 90°, Shift 45°, right click north, smoothly (screenshot
    /// "controls_compass"); (3) a free storehouse spot beyond the reach is orange with "Zu weit weg – der Held läuft hin"
    /// (screenshot "controls_far_orange"), a far and blocked spot is red with both lines (screenshot
    /// "controls_far_blocked"); (4) a running age advance shows big below the resource bar with name, bar and time
    /// left (screenshot "controls_age"). Prints "[auto] controls: … ok=…".
    /// </summary>
    async Task TourControls(string dir)
    {
        var p = _world?.Player;
        var units = _world?.Units;
        var lagerDef = BuildingDatabase.Get(VillageRules.Storehouse);
        if (p == null || units == null || lagerDef == null || _authority == null)
        {
            GD.Print("[auto] controls: setup ok=False");
            return;
        }
        const int team = VillageRules.DefaultTeam;
        var rig = _world.Rig;
        var menu = _hud.Build;
        var store = _session.Village;
        var prios0 = JobRules.Keys.ToDictionary(k => k, k => JobRules.Priority(store.JobsOf(team), JobRules.Parse(k).Value));
        var spawned = new List<long>();
        TechTeamData techSaved = null;
        try
        {
            _authority.SetJobPriorities(team, JobRules.OffPriorities); // the spawned workers stay where they are
            rig.SetFreeMode(false);
            var open = OpenGround(lagerDef, p.WorldX + 30, p.WorldZ - 20, 8, 150, noUnits: true);
            _world.TeleportPlayer(open?.X ?? p.WorldX, open?.Z ?? p.WorldZ);
            rig.RotateTo(0f);
            rig.ZoomTo(24f, 55f);
            rig.SnapToTarget();
            await Wait(0.5);

            // 1) Orders in the hero mode.
            double hx = p.WorldX, hz = p.WorldZ;
            spawned.Add(_authority.SpawnWorker(team, hx + 2.5, hz - 3.0));
            spawned.Add(_authority.SpawnWorker(team, hx + 4.0, hz - 2.0));
            await Wait(1.0);
            var u1 = _session.Units.Get(spawned[0]);
            var u2 = _session.Units.Get(spawned[1]);
            bool heroMode = !rig.FreeMode;
            units.Select(Array.Empty<long>());
            Click(UnitScreen(u1));
            await Frames(3);
            bool clickSel = units.Selected.Count == 1 && units.Selected.Contains(u1.Id);
            // A box around both.
            var s1 = UnitScreen(u1);
            var s2 = UnitScreen(u2);
            var lo = new Vector2(Mathf.Min(s1.X, s2.X), Mathf.Min(s1.Y, s2.Y)) - new Vector2(40, 50);
            var hi = new Vector2(Mathf.Max(s1.X, s2.X), Mathf.Max(s1.Y, s2.Y)) + new Vector2(40, 30);
            Drag(lo, hi, true);
            await Frames(3);
            bool boxSel = units.Selected.Count == 2 && units.Selected.Contains(u1.Id) && units.Selected.Contains(u2.Id);
            string hint = units.Panel.Hint;
            // Right click on the ground: the workers go, the hero stays.
            double gx = hx - 5, gz = hz + 3;
            Click(GroundScreen(gx, gz), MouseButton.Right);
            await Frames(3);
            var order = units.LastOrder;
            bool ordered = units.LastRoute == RightClickRoute.OrderWorkers && order is { Order: UnitOrder.Move } && order.Units.Count == 2
                           && Math.Abs(order.X - gx) < 1.5 && Math.Abs(order.Z - gz) < 1.5;
            bool heroStayed = !p.HasTarget;
            await Wait(0.8);
            await Shot(dir, "controls_orders");
            bool workersWalk = await WaitFor(() => _session.Units.Get(u1.Id) is { } w && Math.Abs(w.X - gx) + Math.Abs(w.Z - gz) < 3.5, 8);
            GD.Print(Inv($"[auto] controls: hero mode {heroMode}: click selects {clickSel}, box selects 2 {boxSel}, right click orders them {ordered} ({order?.Order}), hero stays {heroStayed}, workers arrive {workersWalk}, hint '{hint}' ok={heroMode && clickSel && boxSel && ordered && heroStayed && workersWalk && hint == UnitPanel.HintText}"));

            // Alt+right click: the hero walks despite the selection.
            ClickMod(GroundScreen(hx + 3, hz + 4), MouseButton.Right, alt: true);
            await Frames(3);
            bool altWalk = units.LastRoute == RightClickRoute.HeroWalk && p.HasTarget && units.Selected.Count == 2;
            p.ClearTarget();
            // Esc deselects (no pause menu).
            PressKey(Key.Escape);
            await Frames(3);
            bool escDesel = units.Selected.Count == 0 && _state == State.Playing;
            // Without a selection a right click walks the hero.
            Click(GroundScreen(hx - 2, hz + 5), MouseButton.Right);
            await Frames(3);
            bool heroWalks = units.LastRoute == RightClickRoute.HeroWalk && p.HasTarget;
            p.ClearTarget();
            await Wait(0.3);
            // A click on empty ground deselects.
            units.Select(spawned);
            await Frames(2);
            var emptyAt = GroundScreen(p.WorldX - 4, p.WorldZ - 5);
            bool emptyFree = units.PickUnit(emptyAt) == null && !UnitView.HeroTarget(p, emptyAt);
            Click(emptyAt);
            await Frames(3);
            bool emptyDesel = units.Selected.Count == 0;
            GD.Print($"[auto] controls: Alt+right click walks the hero {altWalk}, Esc deselects without the menu {escDesel}, right click without a selection walks the hero {heroWalks}, click on empty ground deselects {emptyDesel} (free {emptyFree}) ok={altWalk && escDesel && heroWalks && (emptyDesel || !emptyFree)}");
            if (_state == State.Paused) Resume();

            // 2) Compass.
            var compass = _hud.GetChildren().OfType<Compass>().FirstOrDefault();
            rig.RotateTo(0f);
            await Wait(0.8);
            var cAt = compass?.GetGlobalRect().GetCenter() ?? Vector2.Zero;
            Click(cAt);
            await Frames(2);
            float mid = ControlRules.YawDegrees(rig.Yaw);
            bool smooth = mid > 1f && mid < 89f; // still turning
            await Wait(1.0);
            float a90 = ControlRules.YawDegrees(rig.Yaw);
            ClickMod(cAt, MouseButton.Left, shift: true);
            await Wait(1.0);
            float a135 = ControlRules.YawDegrees(rig.Yaw);
            await Shot(dir, "controls_compass");
            ClickMod(cAt, MouseButton.Right);
            await Wait(1.2);
            float north = ControlRules.YawDegrees(rig.Yaw);
            bool northOk = north < 1f || north > 359f;
            GD.Print(Inv($"[auto] controls: compass click {a90:0.0}° (smooth {smooth}, {mid:0.0}° after 2 frames), Shift {a135:0.0}°, right click north {north:0.0}°, tooltip set {compass?.TooltipText == Compass.Tooltip} ok={compass != null && Math.Abs(a90 - 90) < 1 && Math.Abs(a135 - 135) < 1 && northOk && smooth}"));

            // 3) Placement beyond the reach.
            rig.ZoomTo(30f, 58f);
            await Wait(0.6);
            store.Add(team, "item.wood", 100);
            store.Add(team, "item.stone", 40);
            store.Add(team, "item.planks", 20);
            menu.Open();
            menu.Select(lagerDef.Id);
            while (menu.BuildRotation != 0) menu.Rotate();
            await Frames(2);
            int px = (int)Math.Floor(p.WorldX), pz = (int)Math.Floor(p.WorldZ);
            (int X, int Z)? far = null;
            foreach (var (dx, dz) in new[] { (-14, 0), (14, 0), (0, -14), (0, 12), (-12, -10), (12, -10) })
            {
                far = FarFreeCell(lagerDef, px + dx, pz + dz);
                if (far != null && menu.CheckPlacement(lagerDef, far.Value.X, far.Value.Z, 0) == BuildRules.TextTooFar) break;
                far = null;
            }
            string farText = "", farHint = "";
            bool orange = false;
            if (far is { } fw)
            {
                menu.PointerOverride = CellScreen(lagerDef, fw.X, fw.Z, 0);
                await Wait(0.2);
                await Frames(2);
                farHint = menu.CursorHintText;
                orange = menu.PreviewLook == PlacementLook.Far && _world.Buildings.GhostFarShown && _world.Buildings.GhostOkShown && menu.CursorHintFar && !menu.CursorHintBlocked;
                farText = farHint;
                await Shot(dir, "controls_far_orange");
            }
            GD.Print($"[auto] controls: far free spot {far} orange {orange}, hint '{farHint.Replace("\n", " / ")}' ok={orange && farText == ControlRules.TextFarWalk}");

            // Far and blocked (steep or occupied): red with "Zu weit weg" and the blocker below.
            (int X, int Z)? bad = null;
            string other = null;
            var badCandidates = new List<((int X, int Z) Cell, string Why)>();
            for (int r = 12; r <= 30 && badCandidates.Count < 6; r += 2)
            for (int k = 0; k < 24 && badCandidates.Count < 6; k++)
            {
                double a = k * Math.PI / 12;
                int cx = px + (int)Math.Round(Math.Cos(a) * r), cz = pz + (int)Math.Round(Math.Sin(a) * r);
                if (badCandidates.Any(c => c.Cell == (cx, cz))) continue;
                if (menu.CheckPlacement(lagerDef, cx, cz, 0) != BuildRules.TextTooFar) continue;
                var o = menu.CheckPlacement(lagerDef, cx, cz, 0, true, 0);
                if (o == null || o == BuildRules.TextTooFar) continue;
                var sp = CellScreen(lagerDef, cx, cz, 0);
                var vr = GetViewport().GetVisibleRect();
                if (sp.X < 80 || sp.Y < 120 || sp.X > vr.Size.X - 300 || sp.Y > vr.Size.Y - 120) continue;
                badCandidates.Add(((cx, cz), o));
            }
            // The pointer must really land on the cell (steep ground: the projected spot can hit the slope or a building
            // in front, e.g. in the full tour); else the next candidate, at last our own site below.
            foreach (var (cell, why) in badCandidates)
            {
                menu.PointerOverride = CellScreen(lagerDef, cell.X, cell.Z, 0);
                await Wait(0.2);
                await Frames(2);
                if (menu.Cell != cell || menu.CursorHintText.Length == 0) continue;
                bad = cell;
                other = why;
                break;
            }
            long blocker = 0;
            if (bad == null && FreeCell(lagerDef, px - 6, pz) is { } bc && menu.PlaceAt(bc.X, bc.Z) == null)
            {
                // No steep ground in view: a storehouse site of ours is the blocker; the hero steps away so it is far.
                await WaitFor(() => _session.Buildings.All.Any(x => x.Def == lagerDef.Id && x.X == bc.X && x.Z == bc.Z), 3);
                blocker = _session.Buildings.All.FirstOrDefault(x => x.Def == lagerDef.Id && x.X == bc.X && x.Z == bc.Z)?.Id ?? 0;
                _world.TeleportPlayer(p.WorldX + 10, p.WorldZ);
                await Wait(0.5);
                if (menu.CheckPlacement(lagerDef, bc.X, bc.Z, 0) == BuildRules.TextTooFar)
                {
                    bad = bc;
                    other = menu.CheckPlacement(lagerDef, bc.X, bc.Z, 0, true, 0);
                }
            }
            string badHint = "";
            bool red = false;
            if (bad is { } b)
            {
                menu.PointerOverride = CellScreen(lagerDef, b.X, b.Z, 0);
                await Wait(0.2);
                await Frames(2);
                badHint = menu.CursorHintText;
                red = menu.PreviewLook == PlacementLook.Blocked && !_world.Buildings.GhostOkShown && !_world.Buildings.GhostFarShown && menu.CursorHintBlocked;
                await Shot(dir, "controls_far_blocked");
            }
            if (blocker != 0) _authority.AddBuildWork(blocker, 10000); // finish it (a plain storehouse stays in the village)
            GD.Print($"[auto] controls: far blocked spot {bad} ('{other}'{(blocker != 0 ? ", own site" : "")}) red {red}, hint '{badHint.Replace("\n", " / ")}' ok={red && badHint == $"{BuildRules.TextTooFar}\n{other}"}");
            menu.PointerOverride = null;
            menu.Close();
            await Frames(2);

            // 4) Age advance below the resource bar.
            var tech = _authority.Tech;
            var t = tech.Team(team);
            techSaved = t.Clone();
            var job = ControlRules.AgeJob(t);
            string ageId = job?.Id;
            if (job == null)
            {
                var next = TechRules.NextAge(t) ?? TechDatabase.Ages.LastOrDefault();
                ageId = next?.Id;
                var host = _session.Buildings.All.Where(x => x.Def == TechRules.BuildingOf(ageId) && x.Construction == null && VillageRules.TeamOf(x) == team)
                    .OrderBy(x => x.Id).FirstOrDefault();
                if (host != null)
                {
                    // Display test: the advance is put straight into the queue (the authority's tick runs it; restored afterwards).
                    t.Queue.RemoveAll(j => j.BuildingId == host.Id);
                    t.Queue.Add(new ResearchJob { Id = ageId, BuildingId = host.Id, Progress = TechRules.SecondsOf(ageId) * 0.25 });
                    tech.Raise(team);
                }
            }
            await Wait(1.5);
            var banner = AgeProgressBanner.Find(_hud);
            double f0 = banner?.Fraction ?? 0;
            await Wait(1.2);
            double f1 = banner?.Fraction ?? 0;
            string title = banner?.Title ?? "";
            string info = banner?.Info ?? "";
            var barRect = _hud.Resources.PanelRect;
            var rect = banner != null && banner.Visible ? banner.GetGlobalRect() : new Rect2();
            bool below = rect.Size.X > 300 && rect.Position.Y >= barRect.End.Y && rect.Position.Y - barRect.End.Y < 20
                         && Math.Abs(rect.GetCenter().X - barRect.GetCenter().X) < 40;
            double total = TechRules.SecondsOf(ageId ?? "");
            // Real seconds: research speed (techs of earlier steps) and the tests' AgeTimeScale (0.15) shorten the advance.
            double speed = TechRules.Factor(tech.Modifier(team, TechRules.KeyResearch)) * (TechRules.IsAge(ageId ?? "") ? _authority.AgeTimeScale : 1.0);
            double expectLeft = total * (1 - f1) / Math.Max(1e-6, speed);
            bool timeOk = banner?.Remaining is { } left && Math.Abs(left - expectLeft) < Math.Max(3, expectLeft * 0.1);
            _hud.Toast("Test: Meldung unter dem Zeitalter-Balken");
            await Wait(0.3);
            await Shot(dir, "controls_age");
            bool advancing = f1 > f0 && f0 > 0;
            GD.Print(Inv($"[auto] controls: age banner '{title}', info '{info}', {f0:0.000} -> {f1:0.000}, below the bar {below} ({rect}), time left {banner?.Remaining:0} s (expected {expectLeft:0}) ok={title == $"Aufstieg ins Zeitalter {TechRules.AgeName(ageId)}" && advancing && below && timeOk && info.StartsWith("noch ")}"));
        }
        finally
        {
            menu.PointerOverride = null;
            if (menu.IsOpen) menu.Close();
            if (techSaved != null)
            {
                _authority.Tech.Set(techSaved);
                _authority.Tech.Raise(team);
            }
            _authority.SetJobPriorities(team, prios0);
            units.Select(Array.Empty<long>());
            foreach (long id in spawned)
                if (_session.Units.Get(id) != null) _session.Actions.Send(new UnitOrderCommand(new List<long> { id }, UnitOrder.Idle, 0, 0));
            rig.RotateTo(0f);
        }
        await Wait(0.5);
        bool hidden = AgeProgressBanner.Find(_hud) is not { Visible: true };
        GD.Print($"[auto] controls: banner hidden after the advance was taken back {hidden} ok={hidden}");
    }

    // ---------------------------------------------------------------- multiplayer

    /// <summary>
    /// Multiplayer step "controls" (roles "a" and "walk"; 0.15): in the hero mode the client spawns two workers, selects
    /// them with a real click and box, right-clicks the ground: the authority moves them there (the hero stays). Then,
    /// if the next age can be started, it starts the advance (cost granted first): its banner below the resource bar
    /// shows the mirrored progress rising between the half-second updates and the time left; the advance is cancelled
    /// again (refund). Prints "[mp] controls-orders: … ok=…" and "[mp] controls-age: … ok=…".
    /// </summary>
    async Task MpControls()
    {
        var p = _world.Player;
        var units = _world.Units;
        var rig = _world.Rig;
        const int team = VillageRules.DefaultTeam;
        string orders = "not run", age = "not run";
        bool okOrders = false, okAge = false, ageWatched = false;
        try
        {
            rig.SetFreeMode(false);
            rig.RotateTo(0f);
            rig.ZoomTo(24f, 55f);
            await Wait(0.8);
            var before = _session.Units.All.Select(u => u.Id).ToHashSet();
            double hx = p.WorldX, hz = p.WorldZ;
            _session.Actions.Send(new DebugSpawnWorkersCommand(2, hx + 3, hz - 3));
            await WaitFor(() => !InGame || _session.Units.All.Count(u => !before.Contains(u.Id) && u.Team == team) >= 2, 6);
            if (!InGame) return;
            var mine = _session.Units.All.Where(u => !before.Contains(u.Id) && u.Team == team).OrderBy(u => u.Id).Take(2).ToList();
            if (mine.Count < 2)
            {
                orders = "no spawned workers";
                return;
            }
            // Debug workers appear at the village's drop-off: bring them next to the hero first (a plain command).
            _session.Actions.Send(new UnitOrderCommand(mine.Select(u => u.Id).ToList(), UnitOrder.Move, hx + 3, hz - 3));
            await WaitFor(() => !InGame || mine.All(u => _session.Units.Get(u.Id) is { } w && Math.Abs(w.X - (hx + 3)) + Math.Abs(w.Z - (hz - 3)) < 3.5), 40);
            if (!InGame) return;
            await Wait(0.5); // the camera settles
            units.Select(Array.Empty<long>());
            p.ClearTarget();
            var at0 = UnitScreen(_session.Units.Get(mine[0].Id) ?? mine[0]);
            string pick = Inv($"screen ({at0.X:0}, {at0.Y:0}) pick #{units.PickUnit(at0)?.Id ?? 0}");
            // A click selects the first, Shift+click adds the second (a box could start on a tree next to them).
            WorldClick(units, UnitScreen(_session.Units.Get(mine[0].Id) ?? mine[0]), MouseButton.Left);
            await Frames(3);
            WorldClick(units, UnitScreen(_session.Units.Get(mine[1].Id) ?? mine[1]), MouseButton.Left, shift: true);
            await Frames(3);
            bool selected = mine.All(u => units.Selected.Contains(u.Id));
            // Open ground for the order (no tree, rock, pile, building or worker there).
            double gx = hx - 5, gz = hz + 4;
            foreach (var (dx, dz) in new[] { (-5, 4), (5, 4), (-5, -4), (4, 6), (-6, 0), (6, 0), (0, 6), (0, -6) })
            {
                var at = GroundScreen(hx + dx, hz + dz);
                if (UnitView.HeroTarget(p, at) || units.PickUnit(at) != null) continue;
                (gx, gz) = (hx + dx, hz + dz);
                break;
            }
            WorldClick(units, GroundScreen(gx, gz), MouseButton.Right);
            await Frames(3);
            bool routed = units.LastRoute == RightClickRoute.OrderWorkers && units.LastOrder?.Order == UnitOrder.Move;
            bool heroStays = !p.HasTarget;
            bool arrived = await WaitFor(() => !InGame || mine.All(u => _session.Units.Get(u.Id) is { } w && Math.Abs(w.X - gx) + Math.Abs(w.Z - gz) < 4), 12);
            if (!InGame) return;
            units.Select(Array.Empty<long>());
            okOrders = !rig.FreeMode && selected && routed && heroStays && arrived;
            orders = Inv($"hero mode {!rig.FreeMode}, workers #{mine[0].Id} #{mine[1].Id} selected by click and Shift+click {selected}, right click orders {routed}, hero stays {heroStays}, they arrive {arrived}; {pick}");

            // Age banner fed by the mirrored research state.
            var tech = _session.Tech;
            var t = tech.Of(team);
            var next = TechRules.NextAge(t);
            var store = _session.Village;
            async Task<bool> Grant(IEnumerable<BuildCost> cost)
            {
                var list = cost.ToList();
                foreach (var c in list)
                    if (store.Count(team, c.Item) < c.Amount) _session.Actions.Send(new DebugGrantCommand(c.Item, c.Amount - store.Count(team, c.Item)));
                return await WaitFor(() => !InGame || list.All(c => store.Count(team, c.Item) >= c.Amount), 6);
            }
            // Required techs: in the full run the research step researches them and advances right after this step –
            // then the banner is watched during that advance; alone (-Only controls) they are researched here.
            var missing = next?.Requires.Where(r => !t.Has(r)).ToList() ?? new List<string>();
            if (missing.Count > 0 && MpRuns("research"))
            {
                ageWatched = true;
                MpWatchAgeBanner(next.Id);
                return;
            }
            foreach (var id in missing)
            {
                await Grant(TechRules.CostOf(id));
                _session.Actions.Send(new ResearchCommand(id));
                await WaitFor(() => !InGame || tech.Of(team).Has(id), TechRules.SecondsOf(id) + 20);
                if (!InGame) return;
            }
            t = tech.Of(team);
            string problem = next == null ? "no next age" : TechRules.AgeProblem(next, t, _session.Buildings.All, team);
            if (problem == null && !_session.Buildings.All.Any(x => x.Def == TechRules.BuildingOf(next.Id) && x.Construction == null && VillageRules.TeamOf(x) == team))
                problem = $"no {TechRules.BuildingOf(next.Id)}";
            if (problem != null)
            {
                age = $"cannot start the next age: {problem}";
                return;
            }
            await Grant(next.Cost);
            if (!InGame) return;
            _session.Actions.Send(new ResearchCommand(next.Id));
            var (shownOk, text) = await MpSampleAgeBanner(next.Id);
            if (!InGame) return;
            _session.Actions.Send(new CancelResearchCommand(next.Id));
            var banner = AgeProgressBanner.Find(_hud);
            bool gone = await WaitFor(() => !InGame || banner is not { Visible: true }, 5);
            if (!InGame) return;
            okAge = shownOk && gone;
            age = $"{text}, gone after cancel {gone}";
        }
        finally
        {
            if (InGame)
            {
                GD.Print($"[mp] controls-orders: {orders} ok={okOrders}");
                if (!ageWatched) GD.Print($"[mp] controls-age: {age} ok={okAge}");
            }
        }
    }
    /// <summary>
    /// Waits for the banner of <paramref name="ageId"/> and samples it: the progress must rise and keep moving between the
    /// half-second network updates (every frame for 0.6 s), with the time left shown.
    /// </summary>
    async Task<(bool Ok, string Text)> MpSampleAgeBanner(string ageId, double timeout = 8)
    {
        var banner = AgeProgressBanner.Find(_hud);
        bool shown = await WaitFor(() => !InGame || banner is { Visible: true } && banner.AgeId == ageId, timeout);
        if (!InGame) return (false, "left the game");
        await Wait(0.6);
        double f0 = banner?.Fraction ?? 0;
        int moves = 0, backs = 0, ups = 0;
        double last = f0, lastLeft = banner?.Remaining ?? double.MaxValue;
        for (int i = 0; i < 90 && InGame; i++) // 0.36: ~1.5 s = three network updates: never backwards, time only counts down
        {
            await Frames(1);
            double f = banner?.Fraction ?? 0;
            if (f > last + 1e-6) moves++;
            if (f < last - 1e-9) backs++;
            double l = banner?.Remaining ?? double.MaxValue;
            if (l > lastLeft + 0.05) ups++;
            last = f;
            lastLeft = l;
        }
        double f1 = banner?.Fraction ?? 0;
        string info = banner?.Info ?? "";
        double? left = banner?.Remaining;
        bool ok = shown && f1 > f0 && moves >= 25 && backs == 0 && ups == 0 && left > 0 && info.StartsWith("noch ");
        return (ok, Inv($"banner '{banner?.Title}' shown {shown}, {f0:0.0000} -> {f1:0.0000}, moved in {moves}/90 frames, backwards {backs}, time up {ups}, info '{info}', left {left:0} s"));
    }

    /// <summary>Full run: samples the banner during the research step's own advance into <paramref name="ageId"/>; prints "[mp] controls-age: …".</summary>
    async void MpWatchAgeBanner(string ageId)
    {
        bool started = await WaitFor(() => !InGame || ControlRules.AgeJob(_session.Tech.Of(VillageRules.DefaultTeam))?.Id == ageId, 400);
        if (!InGame) return;
        var (ok, text) = started ? await MpSampleAgeBanner(ageId) : (false, "the advance never started");
        if (InGame) GD.Print($"[mp] controls-age: (during the research step's advance) {text} ok={ok}");
    }
}
