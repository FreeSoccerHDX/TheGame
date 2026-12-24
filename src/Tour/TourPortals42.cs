using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;
using static System.FormattableString;

namespace Gnomeworks;

// 0.42 portals: names, the placement preview's distances, the range raised by the building's level. Single-player tour
// step "portals42" and multiplayer step "portals42" (role a, tools/mp_test.ps1). Rules in src/Game/Portals.cs, server
// src/Net/GameAuthority.Portals42.cs, client src/Main/MainPortals42.cs, src/UI/PortalWindow.cs, src/UI/PortalLinkOverlay.cs.
public partial class Main
{
    /// <summary>
    /// Tour step "portals42" (list workers,village before it). Portal A near the hero and C 480–600 m away (beyond 400 m,
    /// within 650 m). 1) The build preview of a third portal lists A and C with distance and range state and draws lines
    /// ("portals42_preview"). 2) A's window: a name typed into the field (the hero's keys stop meanwhile) and "Umbenennen"
    /// – the lists, the map layer "Portale" and the preview show it ("portals42_map"). 3) "Ausbauen" in the window: level 2,
    /// range 650 m, C is reachable now and the trip goes there ("portals42_window"). Prints "[auto] portals42: … ok=…".
    /// </summary>
    async Task TourPortals42(string dir)
    {
        var p = _world?.Player;
        var menu = _hud?.Build;
        var window = PortalWindow.Find(_hud);
        var overlay = PortalLinkOverlay.Find(_hud);
        if (p == null || menu == null || window == null || overlay == null || _authority == null || _session?.Village == null)
        {
            GD.Print("[auto] portals42: setup ok=False");
            return;
        }
        const int team = VillageRules.DefaultTeam;
        const int me = NetConst.HostNetId;
        bool debug0 = _authority.AllowDebugCommands;
        _authority.AllowDebugCommands = true;
        var placed = new List<long>();
        var def = BuildingDatabase.Get(PortalRules.Portal);
        double startX = p.WorldX, startZ = p.WorldZ;
        if (_hud.Storage.IsOpen) _hud.Storage.Close();
        if (menu.IsOpen) menu.Close();
        var map = MapWindow.Find(_hud);
        try
        {
            await CloseEventCard();
            await WaitFor(() => !_authority.HeroIsDown(me), GameAuthority.HeroDownSeconds + 20);
            _authority.ClearEnemies(p.WorldX, p.WorldZ, 300);
            _session.Actions.Send(new DebugTroopsCommand("age", "age.craft"));
            _authority.VillageDeposit(team, "item.wood", 300);
            _authority.VillageDeposit(team, "item.stone", 300);
            await Wait(2);
            if (_hud.GetNodeOrNull<AgeAnnouncement>("AgeAnnouncement") is { } banner) banner.Dismiss(); // the "Neues Zeitalter" banner (screenshots)

            // A near the hero, D (the preview) beside it, C 480–600 m away.
            (double X, double Z)? Spot(double x, double z, double r = 120) => OpenGround(def, x, z, 4, r, noUnits: true);
            var a = Spot(startX + 12, startZ + 6);
            (double X, double Z)? c = null, d = null;
            if (a != null) d = Spot(a.Value.X + 24, a.Value.Z, 40);
            for (int k = 0; k < 32 && a != null && d != null && c == null; k++)
            {
                double ang = k * Math.PI / 8, dist = 540 + (k / 16) * 40;
                c = Spot(a.Value.X + Math.Cos(ang) * dist, a.Value.Z + Math.Sin(ang) * dist, 30);
                if (c != null && Dist(c.Value.X, c.Value.Z, a.Value.X, a.Value.Z) is < 470 or > 610) c = null;
            }
            if (a == null || c == null || d == null)
            {
                GD.Print($"[auto] portals42: no open ground A {a != null} C {c != null} D {d != null} ok=False");
                return;
            }
            Building Put((double X, double Z) s)
            {
                int x = (int)Math.Floor(s.X) - 1, z = (int)Math.Floor(s.Z) - 1;
                _session.Actions.Send(new PortalCommand("debug-place", 0, X: x, Z: z));
                var nb = _session.Buildings.All.FirstOrDefault(b => b.Def == PortalRules.Portal && b.X == x && b.Z == z);
                if (nb != null) placed.Add(nb.Id);
                return nb;
            }
            var pa = Put(a.Value);
            var pc = Put(c.Value);
            if (pa == null || pc == null)
            {
                GD.Print($"[auto] portals42: portals not placed A {pa != null} C {pc != null} ok=False");
                return;
            }
            double ac = PortalRules.Distance(pa, pc);
            var paf = pa.GetFootprint();

            // 1) The preview of a third portal: A in range, C too far, with lines.
            var (dx0, dz0) = ((int)Math.Floor(d.Value.X) - 1, (int)Math.Floor(d.Value.Z) - 1);
            _world.TeleportPlayer(paf.CenterX + 0.5, paf.Z1 + 3.5);
            _world.Rig.RotateTo(0f);
            _world.Rig.ZoomTo(48f, 60f);
            _world.Rig.SnapToTarget();
            menu.Open();
            menu.Select(PortalRules.Portal);
            menu.PointerOverride = CellScreen(def, dx0, dz0, 0);
            await Frames(6);
            string hint = menu.CursorHintText;
            var links = overlay.Links.ToList();
            int lines = overlay.LineCount;
            await Shot(dir, "portals42_preview");
            menu.PointerOverride = null;
            menu.Close();
            bool hintOk = hint.Contains($"{PortalRules.Label(pa)}: ") && hint.Contains(PortalRules.TextLinkBoth) && hint.Contains(PortalRules.TextLinkFar)
                && links.Any(l => l.Portal.Id == pa.Id && l.State == PortalRules.LinkState.Both) && links.Any(l => l.Portal.Id == pc.Id && l.State == PortalRules.LinkState.TooFar);
            GD.Print(Invariant($"[auto] portals42: preview of a portal: '{hint.Replace('\n', '|')}', {lines} lines, A–C {ac:0} m ok={hintOk && lines >= 2}"));

            // 2) A name for A: typed into the field (the hero's keys stop meanwhile), "Umbenennen".
            p.WalkToAndOpen(pa);
            bool opened = await WaitFor(() => window.IsOpen && window.PortalId == pa.Id, 8);
            window.NameEdit.GrabFocus();
            await Frames(2);
            bool keysOff = !_world.InputEnabled;
            window.NameEdit.Text = "  Waldsee  ";
            var rename = FindNamed<Button>(window, "Rename");
            rename?.EmitSignal(BaseButton.SignalName.Pressed);
            bool named = await WaitFor(() => pa.PortalName == "Waldsee", 3);
            await Frames(2);
            bool keysBack = _world.InputEnabled && !window.NameEdit.HasFocus();
            bool shownName = await WaitFor(() => window.ShownText.StartsWith("Waldsee |"), 2);
            _session.Actions.Send(new PortalCommand("name", pc.Id, Name: "Nordtor"));
            await WaitFor(() => pc.PortalName == "Nordtor", 3);
            bool listed = await WaitFor(() => window.ShownText.Contains("Nordtor"), 2);
            bool onMap = PortalMapLayer.Shown(_session, team).Any(s => s.Label == "Waldsee") && MapLayers.Get(PortalMapLayer.Id) != null;
            window.Close();
            if (map != null)
            {
                map.Open();
                map.View.ZoomTo(1.5f);
                map.View.CenterOn(paf.CenterX, paf.CenterZ);
                await WaitUntil(() => map.Terrain == null || !map.Terrain.Busy, 10);
                await Frames(4);
                await Shot(dir, "portals42_map");
                map.Close();
            }
            menu.Open();
            menu.Select(PortalRules.Portal);
            menu.PointerOverride = CellScreen(def, dx0, dz0, 0);
            await Frames(4);
            bool previewName = menu.CursorHintText.Contains("Waldsee: ");
            menu.PointerOverride = null;
            menu.Close();
            GD.Print($"[auto] portals42: name typed (keys off {keysOff}, back {keysBack}) and set {named}, window '{window.ShownText.Split(" | ")[0]}' {shownName}, other portal listed {listed}, map {onMap}, preview {previewName} ok={opened && keysOff && keysBack && named && shownName && listed && onMap && previewName}");

            // 3) "Ausbauen": level 2, 650 m; C is reachable now and the trip goes there.
            _authority.VillageDeposit(team, "item.planks", 80);
            _authority.VillageDeposit(team, "item.stone", 100);
            _session.Actions.Send(new DebugGrantCommand(VillageRules.Food, 300));
            _authority.VillageDeposit(team, "item.wood", 100);
            p.WalkToAndOpen(pa);
            await WaitFor(() => window.IsOpen && window.PortalId == pa.Id, 8);
            await Frames(3);
            bool farBefore = window.ShownText.Contains("Nordtor") && window.ShownText.Contains("zu weit");
            string button = window.Upgrade.UpgradeButton.Visible ? window.Upgrade.UpgradeButton.Text : "-";
            string effects = window.Upgrade.EffectsText;
            window.Upgrade.UpgradeButton.EmitSignal(BaseButton.SignalName.Pressed);
            bool started = await WaitFor(() => pa.Upgrade != null || UpgradeRules.Level(pa) == 2, 3);
            _session.Actions.Send(new DebugUpgradeCommand(pa.Id, 1e6));
            bool level2 = await WaitFor(() => UpgradeRules.Level(pa) == 2 && pa.Upgrade == null, 3);
            if (!window.IsOpen)
            {
                p.WalkToAndOpen(pa);
                await WaitFor(() => window.IsOpen && window.PortalId == pa.Id, 8);
            }
            bool reach = await WaitFor(() => window.ShownText.Contains("Stufe 2 / 3 · Reichweite 650 m") && window.ShownText.Contains("Nordtor") && window.ShownText.Contains("[Reisen]"), 3);
            await Frames(3);
            string shown = window.ShownText;
            await Shot(dir, "portals42_window");
            window.Travel(pc.Id);
            var pcf = pc.GetFootprint();
            bool there = await WaitFor(() => pcf.DistanceTo(p.WorldX, p.WorldZ) < 6, 10);
            GD.Print(Invariant($"[auto] portals42: '{button}' ({effects.Replace('\n', '|')}), far before {farBefore}, started {started}, level 2 {level2}, range {_authority.PortalRange(pa):0} m, window ({shown}), trip over {ac:0} m {there} ok={button == "Auf Stufe 2 ausbauen" && effects.Contains("+250 m") && farBefore && started && level2 && reach && there}"));
        }
        catch (Exception e)
        {
            GD.Print($"[auto] portals42: failed {e.Message} ok=False");
        }
        finally
        {
            window.Close();
            menu.PointerOverride = null;
            if (menu.IsOpen) menu.Close();
            if (map?.IsOpen == true) map.Close();
            foreach (long id in placed)
                _session.Buildings.Remove(id);
            _world.TeleportPlayer(startX, startZ);
            _world.Rig.SnapToTarget();
            _authority.AllowDebugCommands = debug0;
            await Frames(3);
        }
    }

    /// <summary>The first descendant of <paramref name="root"/> named <paramref name="name"/> (tests).</summary>
    static T FindNamed<T>(Node root, string name) where T : Node => root?.FindChild(name, true, false) as T;

    /// <summary>
    /// Multiplayer step "portals42" (role a, a guest): portal A near her (debug-place) and B 470–620 m away. Her name for A
    /// comes back from the server (lists, map, the build preview of a third portal shows "name: x m"); "Ausbauen" in A's
    /// window and the server's work: level 2, 650 m, B in range and the trip goes there. Both portals are removed after.
    /// </summary>
    async Task MpPortals42()
    {
        var placed = new List<long>();
        double homeX = _world.Player?.WorldX ?? double.NaN, homeZ = _world.Player?.WorldZ ?? 0;
        try
        {
            var p = _world.Player;
            var def = BuildingDatabase.Get(PortalRules.Portal);
            var window = PortalWindow.Find(_hud);
            var menu = _hud.Build;
            int myTeam = VillageRules.LocalTeam;
            _session.Actions.Send(new DebugTroopsCommand("age", "age.craft"));
            foreach (var (item, n) in new[] { (VillageRules.Food, 300), ("item.stone", 300), ("item.wood", 300), ("item.planks", 80) })
                _session.Actions.Send(new DebugGrantCommand(item, n));
            await WaitFor(() => !InGame || _session.Village.Count(myTeam, "item.planks") >= 80 && TechRules.BuildingLock(def, _session.Tech.Of(myTeam)) == null, 8);
            if (!InGame) return;

            async Task<Building> PlaceNear(double cx, double cz, double maxR)
            {
                for (int r = 0; r <= maxR; r += 6)
                for (int k = 0; k < (r == 0 ? 1 : 12); k++)
                {
                    int x = (int)Math.Floor(cx + Math.Cos(k * Math.PI / 6) * r), z = (int)Math.Floor(cz + Math.Sin(k * Math.PI / 6) * r);
                    if (_hud.Build.CheckPlacement(def, x, z, 0, true, 0) != null || _hud.Build.CheckPlacement(def, x, z + 5, 0, true, 0) != null) continue;
                    _session.Actions.Send(new PortalCommand("debug-place", 0, X: x, Z: z));
                    Building b = null;
                    await WaitFor(() => !InGame || (b = _session.Buildings.All.FirstOrDefault(o => o.Def == PortalRules.Portal && o.X == x && o.Z == z)) != null, 2);
                    if (b != null) return b;
                    if (!InGame) return null;
                }
                return null;
            }
            var a = await PlaceNear(p.WorldX + 10, p.WorldZ + 4, 40);
            if (a != null) placed.Add(a.Id);
            Building b = null;
            for (int k = 0; k < 16 && a != null && b == null && InGame; k++)
            {
                var af0 = a.GetFootprint();
                double ang = k * Math.PI / 8;
                b = await PlaceNear(af0.CenterX + Math.Cos(ang) * 540, af0.CenterZ + Math.Sin(ang) * 540, 18);
                if (b != null && PortalRules.Distance(a, b) is < 470 or > 620)
                {
                    _session.Actions.Send(new RemoveBuildingCommand(b.Id));
                    b = null;
                }
            }
            if (!InGame) return;
            if (b != null) placed.Add(b.Id);
            if (a == null || b == null)
            {
                GD.Print($"[mp] portals42: portals not placed A {a != null} B {b != null} ok=False");
                return;
            }
            double ab = PortalRules.Distance(a, b);
            var af = a.GetFootprint();

            // Her name for A comes back from the server.
            p.WalkToAndOpen(_session.Buildings.Get(a.Id));
            bool opened = await WaitFor(() => !InGame || window.IsOpen && window.PortalId == a.Id, 10);
            window.NameEdit.Text = "Annas Tor";
            FindNamed<Button>(window, "Rename")?.EmitSignal(BaseButton.SignalName.Pressed);
            bool named = await WaitFor(() => !InGame || _session.Buildings.Get(a.Id)?.PortalName == "Annas Tor", 5);
            bool title = await WaitFor(() => !InGame || window.ShownText.StartsWith("Annas Tor |"), 3);
            bool onMap = PortalMapLayer.Shown(_session, myTeam).Any(s => s.Label == "Annas Tor");
            bool farBefore = window.ShownText.Contains("zu weit");
            window.Close();
            int cx = (int)Math.Floor(af.CenterX) + 6, cz = af.Z1 + 8;
            menu.Open();
            menu.Select(PortalRules.Portal);
            menu.PointerOverride = CellScreen(def, cx, cz, 0);
            await Frames(6);
            string hint = menu.CursorHintText;
            menu.PointerOverride = null;
            menu.Close();
            if (!InGame) return;
            bool hintOk = hint.Contains("Annas Tor: ") && hint.Contains(PortalRules.TextLinkBoth);
            GD.Print($"[mp] portals42: name from the server {named}, window {title}, map {onMap}, preview '{hint.Replace('\n', '|')}' ok={opened && named && title && onMap && hintOk}");

            // "Ausbauen": the server raises the level; B in range and the trip goes there.
            p.WalkToAndOpen(_session.Buildings.Get(a.Id));
            await WaitFor(() => !InGame || window.IsOpen && window.PortalId == a.Id, 10);
            await Frames(3);
            string button = window.Upgrade.UpgradeButton.Visible ? window.Upgrade.UpgradeButton.Text : "-";
            window.Upgrade.UpgradeButton.EmitSignal(BaseButton.SignalName.Pressed);
            bool started = await WaitFor(() => !InGame || _session.Buildings.Get(a.Id) is { } x && (x.Upgrade != null || UpgradeRules.Level(x) == 2), 5);
            _session.Actions.Send(new DebugUpgradeCommand(a.Id, 1e6));
            bool level2 = await WaitFor(() => !InGame || _session.Buildings.Get(a.Id) is { Upgrade: null } x && UpgradeRules.Level(x) == 2, 5);
            if (!window.IsOpen)
            {
                p.WalkToAndOpen(_session.Buildings.Get(a.Id));
                await WaitFor(() => !InGame || window.IsOpen && window.PortalId == a.Id, 10);
            }
            bool reach = await WaitFor(() => !InGame || window.ShownText.Contains("Reichweite 650 m") && window.ShownText.Contains("[Reisen]"), 4);
            string shown = window.ShownText;
            window.Travel(b.Id);
            var bf = b.GetFootprint();
            bool there = await WaitFor(() => !InGame || bf.DistanceTo(p.WorldX, p.WorldZ) < 6, 14);
            if (!InGame) return;
            GD.Print(Invariant($"[mp] portals42: upgrade '{button}', started {started}, level 2 {level2}, window ({shown}), trip over {ab:0} m {there} ok={button == "Auf Stufe 2 ausbauen" && farBefore && started && level2 && reach && there}"));
        }
        catch (Exception e)
        {
            GD.Print($"[mp] portals42: failed {MpWhy(e)} ok=False");
        }
        finally
        {
            if (InGame) PortalWindow.Find(_hud)?.Close();
            if (InGame && _hud.Build.IsOpen) _hud.Build.Close();
            foreach (long id in placed)
                if (InGame && _session.Buildings.Get(id) != null) _session.Actions.Send(new RemoveBuildingCommand(id));
            await Wait(1);
            foreach (long id in placed) // too far for her to tear down: destroyed instead
                if (InGame && _session.Buildings.Get(id) != null) _session.Actions.Send(new DebugDamageBuildingCommand(id, 1e6f));
            // 0.46: the trip ends at portal B 470–620 m away, often at a coast; the later steps (power46, entrances39, doors)
            // found no room there (the shard r46d: B at 1010/-335, 90 m east is sea).
            await MpTeleportBack46(homeX, homeZ);
        }
    }
}
