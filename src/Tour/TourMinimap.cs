using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;

namespace Gnomeworks;

// 0.33 corner minimap and waypoint list: tour steps "minimap" and "wplist" (single player) and the multiplayer group
// "minimap" (roles "mma" and "mmb" on their own dedicated server, tools/mp_test.ps1).
public partial class Main
{
    bool _mmDone;

    /// <summary>
    /// Tour step "minimap": shown below the compass with terrain, hero, own buildings, an enemy and waypoints (screenshot
    /// north up), turned with the camera (screenshot), + zooms and is saved, a click opens the big map there (the minimap
    /// hides meanwhile), N hides it and the HUD column moves up, the target line, no minimap in a cave, cost per redraw.
    /// </summary>
    async Task TourMinimap(string dir)
    {
        var p = _world?.Player;
        var mm = Minimap.Find(_hud);
        var map = MapWindow.Find(_hud);
        if (p == null || mm == null || map == null || _authority == null)
        {
            GD.Print("[auto] minimap: setup ok=False");
            return;
        }
        var s = GameSettings.Current;
        var (show0, north0, mpp0, wps0) = (s.ShowMinimap, s.MinimapNorthUp, s.MinimapMetresPerPixel, s.ShowMapWaypoints);
        var mode0 = _authority.EnemyMode;
        var rig = _world.Rig;
        var me = NetConst.HostNetId;
        var added = new List<long>();
        var wolves = new List<long>();
        var spawnedWorkers = new List<long>();
        double homeX = p.WorldX, homeZ = p.WorldZ;
        try
        {
            s.ShowMinimap = true;
            s.MinimapNorthUp = true;
            s.MinimapMetresPerPixel = 2f;
            s.ShowMapWaypoints = true;
            mm.SyncSettings();
            map.SetLayer(WaypointLayer, true);
            map.Close();
            SetWaypointTarget(0);
            var tc = _session.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Construction == null && b.Team == VillageRules.LocalTeam);
            if (tc != null)
            {
                var tf = tc.GetFootprint();
                (homeX, homeZ) = (tf.CenterX, tf.Z1 + 8);
            }
            _world.TeleportPlayer(homeX, homeZ);
            rig.RotateTo(0f);
            rig.ZoomTo(16f, 45f);
            rig.SnapToTarget();
            // Two waypoints (one private, one public) and a wolf nearby.
            _session.Actions.Send(new WaypointCommand("add", X: homeX + 45, Z: homeZ - 30, Name: "Minikarte Nord", Icon: "star", Share: (int)WaypointShare.All, Color: 2));
            _session.Actions.Send(new WaypointCommand("add", X: homeX - 50, Z: homeZ + 25, Name: "Minikarte Privat", Icon: "treasure", Share: (int)WaypointShare.Me, Color: 1));
            _authority.EnemyMode = EnemyMode.Normal;
            int hostile0 = _session.Units.All.Count(CombatRules.IsHostile);
            _authority.Handle(me, new DebugSpawnEnemyCommand(CombatRules.Wolf, homeX + 60, homeZ + 50, 1));
            await Frames(4);
            wolves.AddRange(_session.Units.All.Where(CombatRules.IsHostile).Select(u => u.Id));
            added.AddRange(_wpView.All.Where(w => w.Name.StartsWith("Minikarte")).Select(w => w.Id));
            bool chunks = await WaitFor(() => mm.MapShown && mm.DrawnChunksReady > 0, 15);
            await Wait(0.6);
            await WaitUntil(() => _world.Terrain.IsSettled, 15);
            mm.RedrawNow();
            await Frames(3);
            var rect = mm.MapRect;
            var compass = _hud.CompassView.GetGlobalRect();
            // 0.49: the compass left of the map, both below the clock row; the map ends at the common right edge.
            bool below = compass.End.X <= rect.Position.X && Mathf.Abs(rect.Position.Y - compass.Position.Y) < 12f
                         && Mathf.Abs(rect.End.X - (_hud.GetGlobalRect().End.X - HudLayoutRules.RightEdge)) < 8f;
            int wps = mm.DrawnWaypoints.Count(added.Contains);
            await Shot(dir, "minimap_north");
            GD.Print($"[auto] minimap: shown {mm.MapShown} {mm.Side:0} px beside the compass at the right edge {below}, terrain chunks {mm.DrawnChunksReady}, own buildings {mm.DrawnBuildings}, waypoints {wps}/2, enemies {mm.DrawnEnemies} (wolf spawned {wolves.Count > hostile0}) ok={mm.MapShown && below && chunks && mm.DrawnBuildings > 0 && wps == 2 && mm.DrawnEnemies >= 1}");

            await TourMinimapContent(dir, mm, homeX, homeZ); // 0.33 (N2): forest, rocks, foreign buildings, NPC settlements (TourMinimapContent.cs)

            // 0.38: the inventory now stands at its fixed place at the right edge (InventoryAnchor) and covers the
            // right column down to the feed (the feed then shows no rows by design); a window left open by an earlier step
            // is closed before the column check.
            CloseWindows49();
            await Frames(2);
            // HUD column: the idle button and the events start below the minimap.
            float column = HudColumn.ColumnTop;
            GD.Print($"[auto] minimap: HUD column starts at {column:0} below the minimap end {rect.End.Y - _hud.GetGlobalRect().Position.Y:0} ok={column >= mm.OffsetBottom}");
            // An idle worker, an event and the profiler: nothing overlaps the minimap (or each other) at 1280, 1600 and 2560 px.
            var known = _session.Units.All.Select(u => u.Id).ToHashSet();
            _authority.SpawnWorker(VillageRules.LocalTeam, homeX + 3, homeZ + 3);
            spawnedWorkers.AddRange(_authority.Units.All.Where(u => !known.Contains(u.Id) && !CombatRules.IsHostile(u)).Select(u => u.Id));
            _session.Actions.Send(new DebugEventCommand("event.wolf_tracks"));
            var events = EventPanel.Find(_hud);
            await WaitFor(() => events != null && (events.BadgeShown || events.CardRect.Size.X > 0), 5);
            events?.Expand();
            await WaitFor(() => _world.Units.Panel.IdleButton.Visible, 5);
            _hud.Profiling.SetFrame(true);
            string col = "";
            bool colOk = true, cardSeen = false;
            var window = GetWindow();
            var size0 = window.Size;
            int scale0 = s.UiScale;
            // 0.33 (N2): also the UI at 125 % in a 1280×720 window (the HUD is really 720 high) and the pickup feed
            // (bottom right) with a few rows: nothing in the right column overlaps, the minimap stays on.
            foreach (var (size, scale, shot) in new[] { (new Vector2I(1280, 720), 0, "minimap_column_1280"), (new Vector2I(1280, 720), 3, "minimap_column_1280_ui125"),
                                                         (new Vector2I(1600, 900), 0, "minimap_column_1600"), (new Vector2I(2560, 1440), 0, "") })
            {
                s.UiScale = scale;
                window.Size = size;
                UiScale.Refresh();
                for (int i = 0; i < 4; i++) _hud.Feed.Message($"Minikarte Testmeldung {i + 1}", i == 3);
                await Wait(0.8);
                var mr0 = mm.MapRect;
                var idleRect = _world.Units.Panel.IdleButton.Visible ? _world.Units.Panel.IdleButton.GetGlobalRect() : new Rect2();
                var evRect = events?.BadgeShown == true ? events.BadgeRect : events?.CardRect ?? new Rect2();
                cardSeen |= events?.CardRect.Size.X > 0;
                var profRect = _hud.Profiling.GetGlobalRect();
                var feedRect = _hud.Feed.ShownRect;
                var view = _hud.GetGlobalRect();
                static bool Hit(Rect2 a, Rect2 b) => a.Size.X > 0 && b.Size.X > 0 && a.Intersects(b);
                bool clean = mr0.Size.X > 0 && !Hit(mr0, idleRect) && !Hit(mr0, evRect) && !Hit(mr0, profRect) && !Hit(mr0, feedRect)
                             && !Hit(idleRect, evRect) && !Hit(evRect, profRect) && !Hit(evRect, feedRect) && !Hit(profRect, feedRect) && !Hit(idleRect, profRect)
                             && !mr0.Intersects(_hud.CompassView.GetGlobalRect())
                             && (evRect.Size.X == 0 || evRect.End.Y <= view.End.Y + 0.5f) && (profRect.Size.X == 0 || profRect.End.Y <= view.End.Y + 0.5f);
                colOk &= clean && _hud.Feed.VisibleRowCount >= 1;
                col += $" {size.X}x{size.Y}{(scale == 3 ? " UI 125 %" : "")} (HUD {view.Size.Y:0} high): minimap {mr0.Position.Y:0}-{mr0.End.Y:0} idle {idleRect.Position.Y:0} events {evRect.Position.Y:0}-{evRect.End.Y:0} profiler {profRect.Position.Y:0}-{profRect.End.Y:0} at x {profRect.Position.X:0}-{profRect.End.X:0} feed rows {_hud.Feed.VisibleRowCount} {feedRect.Position.Y:0}-{feedRect.End.Y:0} clean {clean};";
                if (shot != "") await Shot(dir, shot);
            }
            s.UiScale = scale0;
            window.Size = size0;
            UiScale.Refresh();
            _hud.Profiling.SetFrame(false);
            await Wait(0.5);
            GD.Print($"[auto] minimap: right HUD column{col} event card shown {cardSeen} ok={colOk && cardSeen}");

            // Turned with the camera.
            mm.SetNorthUp(false);
            rig.RotateTo(1.1f);
            rig.SnapToTarget();
            await Wait(0.4);
            mm.RedrawNow();
            await Frames(3);
            bool turned = Mathf.Abs(Mathf.AngleDifference(mm.Turn, rig.Yaw)) < 0.01f && !s.MinimapNorthUp;
            await Shot(dir, "minimap_turned");
            mm.SetNorthUp(true);
            rig.RotateTo(0f);
            rig.SnapToTarget();
            await Frames(3);
            GD.Print($"[auto] minimap: turned with the camera {turned} (turn {mm.Turn:0.00}), N button back to north {s.MinimapNorthUp} ok={turned && s.MinimapNorthUp && mm.Turn == 0f}");

            // Zoom: the + button (a real click) and saved.
            CloseWindows49(); // 0.33: a window left open by an earlier step covers the buttons
            await Frames(2);
            float before = mm.MetresPerPixel;
            Click(mm.ZoomInRect.GetCenter());
            await Frames(3);
            bool zoomed = mm.MetresPerPixel < before && Mathf.IsEqualApprox(s.MinimapMetresPerPixel, mm.MetresPerPixel);
            mm.ZoomStep(false);
            GD.Print($"[auto] minimap: + zooms {before} -> {s.MinimapMetresPerPixel} m/px (saved), − back {mm.MetresPerPixel} ok={zoomed && Mathf.IsEqualApprox(mm.MetresPerPixel, before)}");

            // A click opens the big map there; the minimap hides while it is open.
            var mr = mm.MapRect;
            var clickAt = mr.Position + new Vector2(mr.Size.X * 0.8f, mr.Size.Y * 0.3f);
            var (wx, wz) = mm.WorldAt(clickAt - mr.Position);
            Click(clickAt);
            await Frames(4);
            var cc = map.View.Context;
            bool opened = map.IsOpen && Math.Abs(cc.CenterX - wx) < 2 && Math.Abs(cc.CenterZ - wz) < 2;
            bool hiddenWithMap = !mm.MapShown;
            map.Close();
            await Frames(3);
            GD.Print($"[auto] minimap: click opens the map at ({wx:0}, {wz:0}) {opened}, minimap hidden meanwhile {hiddenWithMap}, back {mm.MapShown} ok={opened && hiddenWithMap && mm.MapShown}");

            // Key N: off (the column moves up) and on again.
            PressKey(Key.N);
            await Frames(3);
            bool off = !mm.MapShown && !s.ShowMinimap && HudColumn.ColumnTop <= HudColumn.CompassBottom + HudColumn.Gap + 0.5f;
            PressKey(Key.N);
            await Frames(3);
            GD.Print($"[auto] minimap: N hides it {off} (column {HudColumn.ColumnTop:0} when hidden), N shows it {mm.MapShown} ok={off && mm.MapShown && s.ShowMinimap}");

            // The target line below the minimap.
            var nord = _wpView.All.FirstOrDefault(w => w.Name == "Minikarte Nord");
            SetWaypointTarget(nord?.Id ?? 0);
            mm.RedrawNow();
            await Frames(3);
            bool line = mm.TargetLineShown && mm.TargetLine.StartsWith("Ziel: Minikarte Nord");
            await Shot(dir, "minimap_target");
            SetWaypointTarget(0);
            GD.Print($"[auto] minimap: target line '{mm.TargetLine}' ok={line}");

            // Cost: about 8 redraws a second, each cheap.
            int r0 = mm.Redraws;
            // Against the frame time that passed: long frames redraw once each, slow ticks make the second longer.
            double end = TestClock + 1.0, passed = 0, drawMs = double.MaxValue;
            int drawFrames = 0;
            while (TestClock < end && drawFrames < 5000)
            {
                await Frames(1);
                passed += GetProcessDeltaTime();
                drawFrames++;
                drawMs = Math.Min(drawMs, mm.LastDrawMs);
            }
            int redraws = mm.Redraws - r0;
            double due = passed * Gnomeworks.Game.MinimapRules.RedrawHz;
            bool rateOk = redraws >= Math.Min(due, drawFrames) * 0.5 - 1 && redraws <= due * 1.5 + 1;
            GD.Print($"[auto] minimap: {redraws} redraws in {passed:0.00} s of frame time ({drawFrames} frames), cheapest {drawMs:0.00} ms ok={redraws > 0 && rateOk && drawMs < 4}");

            // Underground: no minimap (like no map).
            var site = NearestMouth(out _, out _);
            var hud = CaveHud.Ensure(_hud);
            if (site != null && hud != null)
            {
                _session.Actions.Send(new DebugCaveCommand(site.Id, "reset"));
                _session.Actions.Send(new DebugCaveCommand(site.Id, "teleport"));
                await WaitFor(() => Dist(p.WorldX, p.WorldZ, site.OutsidePos.X, site.OutsidePos.Z) < 1.5, 5);
                await WaitFor(() => hud.PromptShown == CaveRules.TextEnter, 3);
                bool outside = mm.MapShown;
                hud.Press();
                bool inside = await WaitFor(() => HeroUnderground, 5);
                await Frames(3);
                bool none = !mm.MapShown;
                _session.Actions.Send(new DebugCaveCommand(site.Id, "teleport"));
                await WaitFor(() => !HeroUnderground, 5);
                await Frames(3);
                GD.Print($"[auto] minimap: outside the cave shown {outside}, inside {inside} hidden {none}, outside again {mm.MapShown} ok={outside && inside && none && mm.MapShown}");
            }
            else GD.Print($"[auto] minimap: underground not checked, cave {site != null}, cave display {hud != null} ok=False");
        }
        catch (Exception e)
        {
            GD.Print($"[auto] minimap: failed ok=False ({e.GetType().Name}: {e.Message})");
        }
        finally
        {
            foreach (long id in added) _session.Actions.Send(new WaypointCommand("remove", id));
            foreach (long id in wolves) if (_authority.Units.Get(id) != null) _authority.RemoveUnit(id);
            foreach (long id in spawnedWorkers) if (_authority.Units.Get(id) != null) _authority.RemoveUnit(id);
            _authority.EnemyMode = mode0;
            map.Close();
            SetWaypointTarget(0);
            (s.ShowMinimap, s.MinimapNorthUp, s.MinimapMetresPerPixel, s.ShowMapWaypoints) = (show0, north0, mpp0, wps0);
            mm.SyncSettings();
            _world.TeleportPlayer(homeX, homeZ);
            rig.SnapToTarget();
            await Frames(2);
        }
    }

    /// <summary>
    /// Tour step "wplist": the waypoint list by key L, by "/wegpunkt" and from the map; nearest first, another player's
    /// public waypoint only to look at, his private one absent; "Ziel" (compass + minimap), editing from the list, deleting
    /// an own one, arriving clears the target; the switch "Wegpunkte" is saved; a built post's pennant takes the colour.
    /// </summary>
    async Task TourWaypointList(string dir)
    {
        var p = _world?.Player;
        var list = WaypointListWindow.Find(_hud);
        var window = WaypointWindow.Find(_hud);
        var map = MapWindow.Find(_hud);
        var mm = Minimap.Find(_hud);
        var def = BuildingDatabase.Get(WaypointRules.Marker);
        if (p == null || list == null || window == null || map == null || mm == null || def == null || _authority == null)
        {
            GD.Print("[auto] wplist: setup ok=False");
            return;
        }
        const int Bot = 78;
        var s = GameSettings.Current;
        bool wps0 = s.ShowMapWaypoints;
        var rig = _world.Rig;
        double hx = p.WorldX, hz = p.WorldZ;
        Building post = null;
        try
        {
            s.ShowMinimap = true;
            map.SetLayer(WaypointLayer, true);
            SetWaypointTarget(0);
            var spot = OpenGround(def, hx + 6, hz + 6, half: 3, maxR: 120, noUnits: true);
            if (spot is { } sp) (hx, hz) = (Math.Floor(sp.X) + 0.5, Math.Floor(sp.Z) + 3.5);
            _world.TeleportPlayer(hx, hz);
            rig.RotateTo(0.4f);
            rig.ZoomTo(11f, 38f);
            rig.SnapToTarget();
            _authority.AddPlayer(Bot, null, hx + 400, hz + 400);
            _authority.SetPlayerId(Bot, "tour-list-bot");
            _session.Actions.Send(new WaypointCommand("add", X: hx + 20, Z: hz - 15, Name: "Liste Nah", Icon: "camp", Share: (int)WaypointShare.All, Color: 3));
            _session.Actions.Send(new WaypointCommand("add", X: hx - 260, Z: hz + 140, Name: "Liste Fern", Icon: "ore", Share: (int)WaypointShare.Me, Color: 4));
            _authority.Handle(Bot, new WaypointCommand("add", X: hx + 90, Z: hz + 60, Name: "Fremder Ort", Icon: "gate", Share: (int)WaypointShare.All, Color: 6));
            _authority.Handle(Bot, new WaypointCommand("add", X: hx + 40, Z: hz + 40, Name: "Fremd Geheim", Icon: "danger", Share: (int)WaypointShare.Me));
            await Frames(4);
            Waypoint W(string name) => _wpView.All.FirstOrDefault(w => w.Name == name);
            var nah = W("Liste Nah");
            var fern = W("Liste Fern");
            var fremd = W("Fremder Ort");

            // Key L opens it: nearest first, the other player's private one is not there.
            PressKey(Key.L);
            await Frames(3);
            var names = list.Entries.Select(e => e.Waypoint.Name).Where(n => n.StartsWith("Liste") || n.StartsWith("Fremd")).ToList();
            var fe = list.Entries.FirstOrDefault(e => e.Waypoint.Name == "Fremder Ort");
            var ne = list.Entries.FirstOrDefault(e => e.Waypoint.Name == "Liste Fern");
            bool order = string.Join(",", names) == "Liste Nah,Fremder Ort,Liste Fern";
            // Co-op (same Siedlergemeinschaft): a shared waypoint of the other player may be changed (0.32 rule); not his own.
            bool rights = fe != null && !fe.Own && fe.CanEdit == CanEditWaypoint(fe.Waypoint) && ne != null && ne.Own && ne.CanDelete;
            await Shot(dir, "wplist_window");
            GD.Print($"[auto] wplist: L opens {list.IsOpen}: '{list.ShownText}' order {order}, rights as the server's rule (other's shared: co-op may change it, own deletable) {rights}, other's private absent {W("Fremd Geheim") == null} ok={list.IsOpen && order && rights && W("Fremd Geheim") == null}");

            // L closes; "/wegpunkt" in the chat opens; the map button opens.
            PressKey(Key.L);
            await Frames(2);
            bool closed = !list.IsOpen;
            _chat.Send("/wegpunkt");
            await Frames(3);
            bool byChat = list.IsOpen;
            list.Close();
            map.Open();
            await Frames(3);
            var listButton = map.FindChild("WaypointList", true, false) as Button;
            if (listButton != null) Click(listButton.GetGlobalRect().GetCenter());
            await Frames(3);
            bool byMap = list.IsOpen && map.IsOpen;
            await Shot(dir, "wplist_from_map");
            list.Close();
            map.Close();
            await Frames(2);
            GD.Print($"[auto] wplist: L closes {closed}, '/wegpunkt' opens {byChat}, map button opens {byMap} ok={closed && byChat && byMap}");

            // "Ziel": compass and minimap point there.
            list.Open();
            await Frames(3);
            Click(list.ButtonRect(nah?.Id ?? 0, "Ziel").GetCenter());
            await Frames(3);
            bool target = WaypointTarget == nah?.Id && CompassTargetSet() && list.ShownText.Contains("Liste Nah (Lager, Alle)") && list.ShownText.Contains("[Ziel]");
            // Edit from the list: the window opens above it, read-only for the other player's one.
            Click(list.ButtonRect(fremd?.Id ?? 0, "Bearbeiten").GetCenter());
            await Frames(3);
            bool view = window.IsOpen && window.WaypointId == fremd?.Id && window.Editable == CanEditWaypoint(fremd) && window.GetIndex() > list.GetIndex();
            window.Close();
            // Delete an own one from the list.
            Click(list.ButtonRect(fern?.Id ?? 0, "Löschen").GetCenter());
            await Confirm49(); // 0.49: it asks first
            await Frames(4);
            bool deleted = W("Liste Fern") == null && !list.ShownText.Contains("Liste Fern");
            list.Close();
            mm.RedrawNow();
            await Frames(3);
            await Shot(dir, "wplist_target");
            GD.Print($"[auto] wplist: Ziel set {target} (line '{mm.TargetLine}'), other's opens above the list (read-only unless the rule allows) {view}, own deleted from the list {deleted} ok={target && view && deleted && mm.TargetLine.StartsWith("Ziel: Liste Nah")}");

            // Walking there clears the target.
            _world.TeleportPlayer(nah.X + 2, nah.Z + 1);
            bool reached = await WaitFor(() => WaypointTarget == 0, 3);
            GD.Print($"[auto] wplist: arriving clears the target {reached} ok={reached}");
            _world.TeleportPlayer(hx, hz);
            await Frames(2);

            // The switch "Wegpunkte" is saved; the options menu sets it back.
            map.SetLayer(WaypointLayer, false);
            bool saved = !s.ShowMapWaypoints && System.IO.File.ReadAllText(GameSettings.FilePath).Contains("\"showMapWaypoints\": false");
            s.ShowMapWaypoints = true;
            s.Apply();
            await Frames(2);
            GD.Print($"[auto] wplist: switch off saved {saved}, options on again -> layer {MapWindow.IsLayerOn(WaypointLayer)} ok={saved && MapWindow.IsLayerOn(WaypointLayer)}");

            // A built post: its pennant takes the waypoint colour.
            foreach (var c in def.Cost) _session.Inventory.Add(c.Item, c.Amount);
            var spot2 = OpenGround(def, p.WorldX + 4, p.WorldZ - 4, half: 3, maxR: 120, noUnits: true);
            if (spot2 is { } sp2)
            {
                int cx = (int)Math.Floor(sp2.X), cz = (int)Math.Floor(sp2.Z);
                _world.TeleportPlayer(cx + 0.5, cz + 3.5);
                _authority.UpdatePosition(NetConst.HostNetId, cx + 0.5, cz + 3.5, false);
                await Frames(3);
                _hud.Build.Open();
                _hud.Build.Select(def.Id);
                string problem = _hud.Build.PlaceAt(cx, cz);
                await Frames(3);
                _hud.Build.Close();
                post = _session.Buildings.All.FirstOrDefault(b => b.Def == def.Id && b.X == cx && b.Z == cz);
                if (post == null) GD.Print($"[auto] wplist: post at ({cx}, {cz}) not placed: {problem ?? "refused by the authority"}");
                if (post?.Construction != null) _authority.AddBuildWork(post.Id, 1000);
            }
            await Frames(4);
            var labels = _world.GetNodeOrNull<World.WaypointLabels>("WaypointLabels");
            var pw = _wpView.OfBuilding(post?.Id ?? 0);
            if (pw != null) _session.Actions.Send(new WaypointCommand("edit", pw.Id, Name: "Bunte Fahne", Icon: "flag", Share: (int)WaypointShare.Me, Color: 7));
            bool tinted = await WaitFor(() => labels?.FlagColorOf(post?.Id ?? 0) == 7, 3);
            rig.RotateTo(Mathf.Pi + 0.4f);
            rig.ZoomTo(7f, 30f);
            rig.SnapToTarget();
            await Wait(0.5);
            await Shot(dir, "wplist_pennant");
            GD.Print($"[auto] wplist: post #{post?.Id} pennant colour {labels?.FlagColorOf(post?.Id ?? 0)} (Türkis = 7) ok={tinted}");
        }
        catch (Exception e)
        {
            GD.Print($"[auto] wplist: failed ok=False ({e.GetType().Name}: {e.Message})");
        }
        finally
        {
            list.Close();
            window.Close();
            map.Close();
            SetWaypointTarget(0);
            foreach (var w in _authority.Waypoints?.All.Where(w => w.Name.StartsWith("Liste") || w.Name.StartsWith("Fremd")).ToList() ?? new List<Waypoint>())
                _authority.Handle(w.Owner == "tour-list-bot" ? Bot : NetConst.HostNetId, new WaypointCommand("remove", w.Id));
            _authority.RemovePlayer(Bot);
            if (post != null)
            {
                var f = post.GetFootprint();
                _world.TeleportPlayer(f.CenterX + 0.5, f.CenterZ + 2.5);
                _authority.UpdatePosition(NetConst.HostNetId, f.CenterX + 0.5, f.CenterZ + 2.5, false);
                _session.Actions.Send(new RemoveBuildingCommand(post.Id));
                await Frames(3);
            }
            s.ShowMapWaypoints = wps0;
            s.Save();
            map.SetLayer(WaypointLayer, wps0);
        }
    }

    bool CompassTargetSet() => CompassTarget() != null && _hud.CompassView?.Target != null;

    /// <summary>
    /// MP group "minimap" (dedicated server): Mira (mma) builds two posts – "Turm Offen" (Alle, Blau) and "Geheimposten" (Nur
    /// ich, Rot) – and sets "Ferne Quelle" (Alle, far) and "Mein Versteck" (Nur ich). Bodo (mmb) joins later next to her:
    /// the public pennant shows blue, the private one neutral; his minimap shows Mira and only the shared waypoints;
    /// "/wegpunkt" opens his list with exactly the shared ones (nearest first, nothing to delete), "Ziel" works; when Mira
    /// jumps 900 m away she is no longer on his minimap.
    /// </summary>
    async Task MpMinimap(string role, IPlayerDirectory dir)
    {
        bool a = role == "mma";
        try
        {
            var p = _world.Player;
            var mm = Minimap.Find(_hud);
            var labels = _world.GetNodeOrNull<World.WaypointLabels>("WaypointLabels");
            Waypoint Named(string name) => _wpView.All.FirstOrDefault(w => w.Name == name);
            if (a)
            {
                // Her own clan: Bodo (Siedlergemeinschaft) may see her public waypoints but not change them.
                _session.Actions.Send(new DiplomacyCommand("found", Name: "Kartenbund"));
                await WaitFor(() => !InGame || VillageRules.LocalTeam != VillageRules.DefaultTeam, 15);
                var def = BuildingDatabase.Get(WaypointRules.Marker);
                foreach (var c in def.Cost) _session.Actions.Send(new DebugHeroItemsCommand(c.Item, c.Amount * 2));
                await WaitFor(() => !InGame || def.Cost.All(c => _session.Inventory.Count(c.Item) >= c.Amount * 2), 10);
                async Task<Building> Post()
                {
                    var b = await MpPlace(def);
                    if (b == null) return null;
                    await WaitFor(() =>
                    {
                        if (_session.Buildings.Get(b.Id)?.Construction != null) _session.Actions.Send(new HeroBuildCommand(b.Id));
                        return !InGame || _session.Buildings.Get(b.Id)?.Construction == null;
                    }, 25);
                    await WaitFor(() => !InGame || _wpView.OfBuilding(b.Id) != null, 10);
                    return b;
                }
                var open = await Post();
                var w1 = _wpView.OfBuilding(open?.Id ?? 0);
                if (w1 != null) _session.Actions.Send(new WaypointCommand("edit", w1.Id, Name: "Turm Offen", Icon: "gate", Share: (int)WaypointShare.All, Color: 2));
                var secret = await Post();
                var w2 = _wpView.OfBuilding(secret?.Id ?? 0);
                if (w2 != null) _session.Actions.Send(new WaypointCommand("edit", w2.Id, Name: "Geheimposten", Icon: "treasure", Share: (int)WaypointShare.Me, Color: 1));
                _session.Actions.Send(new WaypointCommand("add", X: p.WorldX + 700, Z: p.WorldZ - 300, Name: "Ferne Quelle", Icon: "water", Share: (int)WaypointShare.All));
                _session.Actions.Send(new WaypointCommand("add", X: p.WorldX - 30, Z: p.WorldZ + 20, Name: "Mein Versteck", Icon: "star", Share: (int)WaypointShare.Me));
                bool all = await WaitFor(() => !InGame || (Named("Turm Offen") != null && Named("Geheimposten") != null && Named("Ferne Quelle") != null && Named("Mein Versteck") != null), 10);
                bool own = await WaitFor(() => !InGame || (labels?.FlagColorOf(open?.Id ?? 0) == 2 && labels.FlagColorOf(secret?.Id ?? 0) == 1), 5);
                GD.Print($"[mp] mm: placed posts #{open?.Id} #{secret?.Id} and waypoints, own pennants {labels?.FlagColorOf(open?.Id ?? 0)}/{labels?.FlagColorOf(secret?.Id ?? 0)} ok={open != null && secret != null && all && own}");

                // Bodo joins next to Mira; after his checks she jumps far away.
                if (!await MpMeet49("minimap", dir)) return; // 0.49: listed is not enough, he may still load
                await Wait(30);
                if (!InGame) return;
                _session.Actions.Send(new DebugInterestCommand("teleport", p.WorldX + 900, p.WorldZ + 400));
                bool moved = await WaitFor(() => !InGame || Dist(p.WorldX, p.WorldZ, open?.X ?? 0, open?.Z ?? 0) > 800, 10);
                GD.Print($"[mp] mm: Mira jumped far away {moved} ok={moved}");
                await WaitFor(() => !InGame || dir.Players.Count < 2, 40);
            }
            else
            {
                if (!await MpMeet49("minimap", dir)) return;
                bool seen = await WaitFor(() => !InGame || Named("Turm Offen") != null, 20);
                var turm = Named("Turm Offen");
                if (!InGame || turm == null)
                {
                    GD.Print($"[mp] mm: public post seen={seen} ok=False");
                    return;
                }
                _session.Actions.Send(new DebugInterestCommand("teleport", turm.X + 3, turm.Z + 5));
                await WaitFor(() => !InGame || Dist(p.WorldX, p.WorldZ, turm.X + 3, turm.Z + 5) < 3, 10);
                // Pennants: the public one blue, the private one neutral (its waypoint never reached Bodo).
                Building other = null;
                bool flags = await WaitFor(() =>
                {
                    other = _session.Buildings.All.FirstOrDefault(b => WaypointRules.IsMarker(b.Def) && b.Id != turm.Building);
                    return !InGame || (other != null && labels?.FlagColorOf(turm.Building) == 2 && labels.FlagColorOf(other.Id) == WaypointListRules.NeutralFlag);
                }, 15);
                GD.Print($"[mp] mm: pennants public {labels?.FlagColorOf(turm.Building)} (Blau = 2), private post #{other?.Id} {labels?.FlagColorOf(other?.Id ?? 0)} (neutral = -1), its waypoint known {_wpView.OfBuilding(other?.Id ?? 0) != null} ok={flags && _wpView.OfBuilding(other?.Id ?? 0) == null}");

                // The minimap: Mira and exactly the shared waypoints.
                bool drawn = await WaitFor(() =>
                {
                    mm?.RedrawNow();
                    return !InGame || (mm != null && mm.MapShown && mm.DrawnPlayerNames.Contains("Mira") && mm.DrawnWaypoints.Contains(turm.Id));
                }, 10);
                var drawnNames = mm?.DrawnWaypoints.Select(id => _wpView.Get(id)?.Name ?? $"#{id}").ToList() ?? new List<string>();
                bool onlyShared = _wpView.All.All(w => w.Share != WaypointShare.Me) && Named("Geheimposten") == null && Named("Mein Versteck") == null;
                GD.Print($"[mp] mm: minimap shows players [{string.Join(", ", mm?.DrawnPlayerNames ?? new List<string>())}] waypoints [{string.Join(", ", drawnNames)}], only shared ones known {onlyShared} ok={drawn && onlyShared}");

                await MpMinimapContent(mm, p); // 0.33 (N2): Mira's clan buildings, forest and rocks (TourMinimapContent.cs)

                // The list by "/wegpunkt": the shared ones, nearest first, nothing to delete; "Ziel".
                var list = WaypointListWindow.Find(_hud);
                _chat.Send("/wegpunkt");
                await WaitFor(() => !InGame || list?.IsOpen == true, 5);
                list?.Refresh();
                string names = string.Join(",", list?.Entries.Select(e => e.Waypoint.Name) ?? Array.Empty<string>());
                bool noDelete = list?.Entries.All(e => !e.CanDelete && !e.CanEdit) == true;
                var quelle = Named("Ferne Quelle");
                list?.PressTarget(quelle?.Id ?? 0);
                await Frames(3);
                mm?.RedrawNow();
                await Frames(3);
                bool target = WaypointTarget == quelle?.Id && mm?.TargetLine.Contains("Ferne Quelle") == true;
                list?.Close();
                GD.Print($"[mp] mm: list '{names}' (nearest first) nothing to delete or change {noDelete}, Ziel '{mm?.TargetLine}' ok={names == "Turm Offen,Ferne Quelle" && noDelete && target}");

                // Mira jumps away: no longer on the minimap.
                bool gone = await WaitFor(() =>
                {
                    mm?.RedrawNow();
                    return !InGame || (mm != null && !mm.DrawnPlayerNames.Contains("Mira") && mm.Redraws > 0);
                }, 45);
                await Wait(0.5);
                GD.Print($"[mp] mm: after Mira's jump the minimap shows players [{string.Join(", ", mm?.DrawnPlayerNames ?? new List<string>())}] ok={gone && mm?.DrawnPlayerNames.Contains("Mira") == false}");
                SetWaypointTarget(0);
            }
        }
        finally
        {
            _mmDone = true;
        }
    }
}
