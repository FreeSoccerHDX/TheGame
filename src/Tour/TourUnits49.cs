using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;
using Gnomeworks.World;

namespace Gnomeworks;

// 0.49 unit control (UnitControlOrders49.cs, GameAuthority.OrderQueue49.cs): tour step "units49" and multiplayer group
// "units49" (host "u9a", guest "u9b").
public partial class Main
{
    bool _units49Done;

    /// <summary>
    /// Tour step "units49" (after workers, village): (1) the panel of one worker carries his name and is lower than before,
    /// the hint line becomes a tooltip after the first selections; (2) Shift + right click puts two spots behind the first
    /// one, drawn as a line, and they are walked in turn; (3) the key "unit_stop" ends the order and the plan; (4) a box over
    /// soldiers and workers takes the soldiers, with Ctrl all; (5) Ctrl+3 stores a group in the world's folder and says so,
    /// 3 twice moves the camera; (6) a click on a note that names a gnome selects him; (7) the idle button grows with its
    /// number and sleepers do not count. Prints "[auto] units49: … ok=…".
    /// </summary>
    async Task TourUnits49(string dir)
    {
        var p = _world?.Player;
        var units = _world?.Units;
        var clock = _session?.Clock;
        const int team = VillageRules.DefaultTeam;
        if (p == null || units?.Panel == null || _authority == null || clock == null)
        {
            GD.Print("[auto] units49: setup ok=False");
            return;
        }
        var rig = _world.Rig;
        var s = GameSettings.Current;
        var spawned = new List<long>();
        double hx0 = p.WorldX, hz0 = p.WorldZ, h0 = clock.TotalHours;
        bool frozen0 = clock.Frozen, prefer0 = s.BoxPrefersSoldiers;
        var mode0 = _authority.EnemyMode;
        var jobs0 = _session.Village.JobsOf(team) is { } j0 ? new Dictionary<string, int>(j0) : null;
        var sounds = new List<string>();
        void OnSound(string id, bool positional) => sounds.Add(id);
        AudioManager.Started += OnSound;
        try
        {
            _authority.EnemyMode = EnemyMode.Off;
            _authority.ClearEnemies();
            clock.Frozen = true;
            clock.TotalHours = Math.Floor(h0 / 24) * 24 + 12;
            _authority.SetJobPriorities(team, JobRules.OffPriorities);
            _hud.Storage.Close();
            _hud.Inventory.Close();
            units.Select(Array.Empty<long>());
            if (OpenGround(BuildingDatabase.Get(VillageRules.Storehouse), hx0 + 20, hz0 - 20, 14, 220, noUnits: true) is not { } g)
            {
                GD.Print("[auto] units49: free ground ok=False");
                return;
            }
            double gx = Math.Floor(g.X), gz = Math.Floor(g.Z);
            _world.TeleportPlayer(gx, gz + 7);
            rig.RotateTo(0f);
            rig.ZoomTo(20f, 55f);
            rig.SnapToTarget();
            await Wait(0.8);
            await WaitUntil(() => _world.Terrain.IsSettled, 20);

            // 1) The panel of one worker.
            for (int i = 0; i < 3; i++) spawned.Add(_authority.SpawnWorker(team, gx - 3 + i * 1.5, gz + 1));
            var workers = spawned.ToList();
            var first = _session.Units.Get(workers[0]);
            await Frames(3);
            units.Select(new[] { first.Id });
            await Wait(0.4);
            string text = units.Panel.PanelText;
            var panel = units.Panel.SelectionPanel.GetGlobalRect();
            await Shot(dir, "units49_panel");
            // The "?" keeps the controls open until the next Esc.
            var help = units.Panel.Help;
            Click(help.ButtonRect.GetCenter());
            await Frames(3);
            bool open = help.IsOpen && help.Text == units.Panel.Hint.Replace(" · ", "\n") && help.TextRect.End.Y <= panel.Position.Y + 30;
            await Shot(dir, "units49_help");
            PressKey(Key.Escape);
            await Frames(3);
            bool closed = !help.IsOpen && units.Selected.Count == 1;
            float most = units.Panel.TwoRows ? 140 : 92;
            bool beside = !panel.Intersects(_hud.Vitals.Panel.GetGlobalRect());
            bool panelOk = open && closed && beside && units.Panel.Hint == UnitPanel.HintText && text.StartsWith(GnomeNames.Full(first)) && panel.Size.Y <= most;
            GD.Print(Inv($"[auto] units49: panel '{text}', {panel.Size.X:0}x{panel.Size.Y:0} (two rows {units.Panel.TwoRows}) at x {panel.Position.X:0}, beside the bars {beside}, help opens {open}, Esc closes only it {closed} ok={panelOk}"));

            // 2) Shift + right click: one spot after the other.
            var pair = workers.Take(2).ToList();
            units.Select(pair);
            await Frames(2);
            sounds.Clear();
            var spots = new[] { (X: gx - 7.0, Z: gz - 3.0), (X: gx + 1.0, Z: gz - 7.0), (X: gx + 7.0, Z: gz - 1.0) };
            Click(GroundScreen(spots[0].X, spots[0].Z), MouseButton.Right);
            await Frames(3);
            ClickMod(GroundScreen(spots[1].X, spots[1].Z), MouseButton.Right, shift: true);
            await Frames(3);
            ClickMod(GroundScreen(spots[2].X, spots[2].Z), MouseButton.Right, shift: true);
            await WaitFor(() => pair.All(id => QueueRules.Count(_session.Units.Get(id)) == 2), 3);
            int queued = QueueRules.Count(_session.Units.Get(pair[0]));
            await Wait(0.5);
            var paths = units.QueuePaths();
            string planned = units.Panel.JobsText;
            await Shot(dir, "units49_queue");
            bool Near(long id, (double X, double Z) at) => _session.Units.Get(id) is { } u && Dist(u.X, u.Z, at.X, at.Z) < 2.5;
            var order = new List<int>();
            for (int i = 0; i < spots.Length; i++)
                if (await WaitFor(() => Near(pair[0], spots[i]), 20)) order.Add(i);
            bool there = await WaitFor(() => pair.All(id => Near(id, spots[2]) && _session.Units.Get(id).Order == UnitOrder.Idle), 10);
            bool step = sounds.Contains(Sfx.StepRock);
            GD.Print($"[auto] units49: queue {queued} behind the first spot, paths {paths.Count} of {string.Join("/", paths.Select(w => w.Count))} points, panel '{planned}', walked {string.Join(",", order)}, arrived {there}, order sound {step} "
                     + $"ok={queued == 2 && paths.Count == 1 && paths[0].Count == 3 && planned.Contains("danach 2") && order.Count == 3 && there && step}");

            // 3) Stop.
            Click(GroundScreen(spots[0].X, spots[0].Z), MouseButton.Right);
            await Frames(3);
            ClickMod(GroundScreen(spots[1].X, spots[1].Z), MouseButton.Right, shift: true);
            await WaitFor(() => pair.All(id => _session.Units.Get(id).Order == UnitOrder.Move && QueueRules.Count(_session.Units.Get(id)) == 1), 3);
            await Wait(0.6);
            PressKey(Key.O);
            bool stopped = await WaitFor(() => pair.All(id => _session.Units.Get(id) is { Order: UnitOrder.Idle } u && QueueRules.Count(u) == 0), 3);
            var (sx, sz) = (_session.Units.Get(pair[0]).X, _session.Units.Get(pair[0]).Z);
            await Wait(1.0);
            double drift = Dist(_session.Units.Get(pair[0]).X, _session.Units.Get(pair[0]).Z, sx, sz);
            GD.Print(Inv($"[auto] units49: stop ends order and plan {stopped}, drift {drift:0.00} m, reason '{_session.Units.Get(pair[0]).WaitReason}' ok={stopped && drift < 0.6}"));

            // 4) The box over soldiers and workers.
            var soldiers = new List<long>();
            for (int i = 0; i < 3; i++) soldiers.Add(_authority.SpawnSoldier(team, MilitaryRules.Warrior, gx - 2 + i * 1.4, gz + 3).Id);
            spawned.AddRange(soldiers);
            _authority.OrderUnits(NetConst.HostNetId, new UnitOrderCommand(workers, UnitOrder.Move, gx, gz + 1));
            await WaitFor(() => workers.All(id => Dist(_session.Units.Get(id).X, _session.Units.Get(id).Z, gx, gz + 1) < 3), 15);
            await Wait(0.5);
            async Task<(int Soldiers, int Workers)> Box(bool ctrl)
            {
                units.Select(Array.Empty<long>());
                await Frames(2);
                var at = workers.Concat(soldiers).Select(id => UnitScreen(_session.Units.Get(id))).ToList();
                var lo = UiScale.ToWindow(new Vector2(at.Min(v => v.X) - 40, at.Min(v => v.Y) - 50));
                var hi = UiScale.ToWindow(new Vector2(at.Max(v => v.X) + 40, at.Max(v => v.Y) + 30));
                var vp = GetViewport();
                vp.PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = lo, GlobalPosition = lo, CtrlPressed = ctrl });
                for (int i = 1; i <= 4; i++)
                {
                    var m = lo.Lerp(hi, i / 4f);
                    vp.PushInput(new InputEventMouseMotion { Position = m, GlobalPosition = m, Relative = (hi - lo) / 4f, ButtonMask = MouseButtonMask.Left, CtrlPressed = ctrl });
                    await Frames(1);
                }
                vp.PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = hi, GlobalPosition = hi, CtrlPressed = ctrl });
                await Frames(3);
                return (units.Selected.Count(soldiers.Contains), units.Selected.Count(workers.Contains));
            }
            s.BoxPrefersSoldiers = true;
            var plain = await Box(false);
            await Wait(0.3);
            await Shot(dir, "units49_box");
            var all = await Box(true);
            s.BoxPrefersSoldiers = false;
            var off = await Box(false);
            s.BoxPrefersSoldiers = true;
            GD.Print($"[auto] units49: box takes {plain}, with Ctrl {all}, option off {off} (soldiers, workers) ok={plain == (3, 0) && all == (3, 3) && off == (3, 3)}");

            // 4b) The panel of every kind of selection, also at 125 %: no wider than its content, clear of the hero's bars.
            first.Hunger = WorkerFoodRules.MaxHunger * 0.8f;
            (first.Carry, first.CarryCount) = ("item.wood", 7);
            var kinds = new (string Name, IEnumerable<long> Ids)[]
            {
                ("worker", new[] { first.Id }), ("workers", workers), ("soldiers", soldiers), ("mixed", workers.Concat(soldiers)),
            };
            int scale0 = s.UiScale;
            var bad = new List<string>();
            var sizes = new List<string>();
            var size0 = GetWindow().Size;
            foreach (var (window, scale, suffix) in new[] { (size0, scale0, ""), (size0, 3, "_125"), (new Vector2I(1280, 720), 0, "_720p"), (new Vector2I(1280, 720), 3, "_720p_125") }) // 0.51: small window
            {
                s.UiScale = scale;
                s.Apply();
                await Wait(0.3);
                await SetLayout38((window, scale, suffix));
                foreach (var (kind, chosen) in kinds)
                {
                    units.Select(chosen);
                    await Wait(0.7);
                    var r = units.Panel.SelectionPanel.GetGlobalRect();
                    string tag = kind + suffix;
                    sizes.Add(Inv($"{tag} {r.Size.X:0}x{r.Size.Y:0}"));
                    if (r.Intersects(_hud.Vitals.Panel.GetGlobalRect())) bad.Add($"{tag} covers the bars");
                    if (r.End.X > units.Panel.GetViewportRect().Size.X || r.Position.X < 0) bad.Add($"{tag} off screen");
                    if (r.Size.X > units.Panel.SelectionPanel.GetCombinedMinimumSize().X + 2) bad.Add($"{tag} wider than its content");
                    if (r.Size.Y > (units.Panel.TwoRows ? 140 : 100)) bad.Add($"{tag} too high");
                    await Shot(dir, "units49_" + tag);
                }
            }
            s.UiScale = scale0;
            s.Apply();
            await SetLayout38((size0, scale0, ""));
            (first.Carry, first.CarryCount, first.Hunger) = (null, 0, 0);
            await Wait(0.3);
            GD.Print($"[auto] units49: panels {string.Join(", ", sizes)}, problems '{string.Join("; ", bad)}' ok={bad.Count == 0}");

            // 5) Groups.
            units.Select(soldiers);
            await Frames(2);
            var view = GetViewport();
            view.PushInput(new InputEventKey { Keycode = Key.Key3, PhysicalKeycode = Key.Key3, Pressed = true, CtrlPressed = true });
            view.PushInput(new InputEventKey { Keycode = Key.Key3, PhysicalKeycode = Key.Key3, Pressed = false, CtrlPressed = true });
            await Frames(2);
            string said = _hud.Feed.LastMessage;
            string path = GroupsPath49();
            bool saved = path != null && File.Exists(path);
            units.KeepGroupsIn(path); // as when the world is opened again
            bool kept = units.Groups.TryGetValue(3, out var ids) && ids.ToHashSet().SetEquals(soldiers);
            units.Select(Array.Empty<long>());
            _world.TeleportPlayer(gx + 30, gz + 7);
            rig.SnapToTarget();
            await Wait(0.8);
            PressKey(Key.Key3);
            await Frames(2);
            bool once = units.Selected.Count == 3 && !rig.LookingAway;
            PressKey(Key.Key3);
            await Frames(2);
            bool twice = rig.LookingAway;
            GD.Print($"[auto] units49: Ctrl+3 says '{said}', saved {saved}, read again {kept}; 3 selects {once}, twice shows {twice} ok={said == "Gruppe 3: 3 Einheiten" && saved && kept && once && twice}");
            _world.TeleportPlayer(gx, gz + 7);
            rig.SnapToTarget();
            await Wait(0.8);

            // 6) A note that names a gnome.
            var third = _session.Units.Get(workers[2]);
            units.Select(Array.Empty<long>());
            units.ShowOrderNote(new OrderNoteEvent(gx + 5, gz - 3, $"Platz belegt durch {GnomeNames.Of(third.Id)}", true));
            await Wait(0.4);
            await Shot(dir, "units49_note");
            float up = Mathf.Max(TileBuilder.SurfaceHeight(_world.Generator, gx + 5, gz - 3), -0.5f) + 2.4f;
            Click(rig.Camera.UnprojectPosition(new Vector3((float)(gx + 5 - _world.OriginX), up, (float)(gz - 3 - _world.OriginZ))));
            await Frames(3);
            bool jumped = units.Selected.Count == 1 && units.Selected.First() == third.Id && rig.LookingAway;
            GD.Print($"[auto] units49: click on the note about {GnomeNames.Of(third.Id)} selects him {jumped} ok={jumped}");
            units.Select(Array.Empty<long>());

            // 7) The idle button.
            bool free = UnitRules.IsFree(first);
            var btn = units.Panel.IdleButton;
            // The panel's own refresh (a few times a second) may put the real number back in between: set it again.
            async Task Idle(int n, int waiting = 0)
            {
                for (int tries = 0; tries < 5; tries++)
                {
                    units.Panel.SetIdleCount(n, waiting);
                    await Frames(2);
                    if (btn.Text == n.ToString()) return;
                }
            }
            await Idle(4);
            float w1 = btn.GetCombinedMinimumSize().X;
            await Idle(1284, 37);
            float w2 = btn.GetCombinedMinimumSize().X;
            bool apart = units.Panel.WaitingButton.IsVisibleInTree() && units.Panel.WaitingButton.TooltipText.StartsWith("37 Arbeiter warten") && btn.Text == "1284";
            await Shot(dir, "units49_idle");
            // The symbol keeps its size with every number, and the button stays in the resource bar, also at 125 %.
            var narrow = new List<string>();
            foreach (int scale in new[] { scale0, 3 })
            {
                s.UiScale = scale;
                s.Apply();
                await Wait(0.3);
                foreach (int n in new[] { 0, 9, 10, 100 })
                {
                    await Idle(n);
                    float digits = btn.GetThemeFont("font").GetStringSize(btn.Text, HorizontalAlignment.Left, -1, btn.GetThemeFontSize("font_size")).X;
                    var r = btn.GetGlobalRect();
                    var bar = _hud.Resources.PanelRect;
                    bool fits = btn.Text == n.ToString() && r.Size.X >= digits + btn.GetThemeConstant("icon_max_width") + btn.GetThemeConstant("h_separation")
                                && bar.Encloses(r) && bar.Position.X >= 0 && bar.End.X <= _hud.GetViewportRect().Size.X;
                    if (!fits) narrow.Add(Inv($"{n} at scale {scale}: button {r}, digits {digits:0}, bar {bar}"));
                    if (n is 10 or 100) await Shot(dir, $"units49_idle_{n}{(scale == 3 ? "_125" : "")}");
                }
            }
            s.UiScale = scale0;
            s.Apply();
            await Wait(0.3);
            GD.Print(Inv($"[auto] units49: idle button {w1:0} -> {w2:0} px, waiting apart {apart}, stopped one is free {free}, too narrow '{string.Join("; ", narrow)}' ok={w2 > w1 && !btn.ExpandIcon && apart && free && narrow.Count == 0}"));
        }
        catch (Exception e)
        {
            GD.Print($"[auto] units49: failed {e.Message} ok=False");
        }
        finally
        {
            AudioManager.Started -= OnSound;
            units.Select(Array.Empty<long>());
            foreach (long id in spawned) _authority.RemoveUnit(id);
            s.BoxPrefersSoldiers = prefer0;
            clock.TotalHours = h0;
            clock.Frozen = frozen0;
            _authority.EnemyMode = mode0;
            if (jobs0 != null) _authority.SetJobPriorities(team, jobs0);
            _world.TeleportPlayer(hx0, hz0);
            rig.SnapToTarget();
            await Frames(2);
        }
    }

    // ---------------------------------------------------------------- multiplayer ("units49")

    /// <summary>
    /// MP group "units49": the guest (same clan) orders two of the clan's workers to a spot and puts two more behind it; the
    /// host's authority walks them in turn and both see the plan; the guest's "Stopp" ends order and plan on the host. Both
    /// know the worker by the same name. Prints "[mp] units49: host …" / "[mp] units49: guest …".
    /// </summary>
    async Task MpUnits49(string role, IPlayerDirectory dir)
    {
        const int team = VillageRules.DefaultTeam;
        try
        {
            await WaitFor(() => !InGame || dir.Players.Count >= 2, 100);
            if (!InGame) return;
            await Wait(2);
            if (role == "u9a")
            {
                var a = _authority;
                a.EnemyMode = EnemyMode.Off;
                a.Clock.Frozen = true;
                a.Clock.TotalHours = Math.Floor(a.Clock.TotalHours / 24) * 24 + 36; // noon
                a.SetJobPriorities(team, JobRules.OffPriorities);
                var p = _world.Player;
                var ground = OpenGround(BuildingDatabase.Get(VillageRules.Storehouse), p.WorldX + 14, p.WorldZ, 12, 160, noUnits: true);
                if (ground is not { } g)
                {
                    GD.Print("[mp] units49: host free ground ok=False");
                    return;
                }
                var two = new[] { a.Units.Get(a.SpawnWorker(team, g.X, g.Z)), a.Units.Get(a.SpawnWorker(team, g.X + 1.5, g.Z)) };
                var visited = new List<string>();
                int most = 0;
                void Watch(Unit u)
                {
                    if (u.Id != two[0].Id) return;
                    most = Math.Max(most, QueueRules.Count(u));
                    string goal = Inv($"{u.GoalX - g.X:0}/{u.GoalZ - g.Z:0}");
                    if (u.Order == UnitOrder.Move && (visited.Count == 0 || visited[^1] != goal)) visited.Add(goal);
                }
                _session.Units.Changed += Watch;
                bool walked = await WaitFor(() => !InGame || visited.Count >= 3 && two.All(u => u.Order == UnitOrder.Idle), 90);
                GD.Print($"[mp] units49: host walks the guest's plan {string.Join(" ", visited)}, most waiting {most}, done {walked} ok={walked && most == 2 && InGame}");
                bool again = await WaitFor(() => !InGame || two.All(u => u.Order == UnitOrder.Move && QueueRules.Count(u) == 1), 30);
                bool stopped = await WaitFor(() => !InGame || two.All(u => u.Order == UnitOrder.Idle && QueueRules.Count(u) == 0), 30);
                _session.Units.Changed -= Watch;
                double left = Dist(two[0].X, two[0].Z, g.X - 9, g.Z - 6);
                GD.Print(Inv($"[mp] units49: host second plan {again}, stopped by the guest {stopped}, {left:0.0} m before the spot, name {GnomeNames.Full(two[0])} ok={again && stopped && left > 2 && InGame}"));
                await WaitFor(() => !InGame || dir.Players.Count < 2, 60);
            }
            else
            {
                var units = _world.Units;
                await WaitFor(() => !InGame || _session.Units.All.Count(u => u.Team == team && !MilitaryRules.IsSoldier(u)) >= 2, 60);
                await Wait(1);
                var two = _session.Units.All.Where(u => u.Team == team && !MilitaryRules.IsSoldier(u)).OrderByDescending(u => u.Id).Take(2).ToList();
                var ids = two.Select(u => u.Id).ToList();
                double gx = Math.Min(two[0].X, two[1].X), gz = two[0].Z;
                void Go(double x, double z, bool queue) => _session.Actions.Send(new UnitOrderCommand(ids, UnitOrder.Move, x, z, Queue: queue));
                Unit U(int i) => _session.Units.Get(ids[i]);
                Go(gx - 7, gz - 3, false);
                Go(gx + 1, gz - 7, true);
                Go(gx + 7, gz - 1, true);
                bool plan = await WaitFor(() => !InGame || QueueRules.Count(U(0)) == 2 && QueueRules.Count(U(1)) == 2, 10);
                units.Select(ids);
                int drawn = units.QueuePaths().Count;
                bool walked = await WaitFor(() => !InGame || ids.All(id => _session.Units.Get(id).Order == UnitOrder.Idle), 60) && Dist(U(0).X, U(0).Z, gx + 7, gz - 1) < 3;
                GD.Print($"[mp] units49: guest sees the plan {plan}, drawn {drawn}, walked {walked} ok={plan && drawn >= 1 && walked && InGame}");
                await Wait(1.5); // the host starts its second watch
                Go(gx - 9, gz - 6, false);
                Go(gx + 1, gz - 7, true);
                bool again = await WaitFor(() => !InGame || ids.All(id => QueueRules.Count(_session.Units.Get(id)) == 1), 10);
                await Wait(0.7);
                units.Select(ids);
                units.StopSelected();
                bool stopped = await WaitFor(() => !InGame || ids.All(id => _session.Units.Get(id) is { Order: UnitOrder.Idle } u && QueueRules.Count(u) == 0), 10);
                GD.Print($"[mp] units49: guest stops them {again} {stopped}, name {GnomeNames.Full(two.MinBy(u => u.Id))} ok={again && stopped && InGame}");
                await Wait(1);
            }
        }
        catch (Exception e)
        {
            GD.Print($"[mp] units49: failed {MpWhy(e)} ok=False");
        }
        finally
        {
            _units49Done = true;
        }
    }
}
