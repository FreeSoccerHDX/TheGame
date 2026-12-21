using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;
using Gnomeworks.World;
using static System.FormattableString;

namespace Gnomeworks;

// 0.38 (agent F): single-player tour steps "hut38" (clickable Holzfällerhütte with a door, work area radius, picks over
// every building body, save/load), "smith38" (the smith works inside the Waffenschmiede) and "sapling38" (saplings only
// on even ground), and the multiplayer steps (groups "hut38", "smith38", tools/mp_test.ps1).
public partial class Main
{
    /// <summary>A finished building of <paramref name="defId"/> at (x, z) through the build menu (the hero builds it at once).</summary>
    async Task<Building> Place38(string defId, int x, int z, List<Building> placed)
    {
        var def = BuildingDatabase.Get(defId);
        var f = Footprint.Of(def, x, z, 0);
        _world.TeleportPlayer(f.X1 + 1.5, f.Z0 - 2.0);
        await Frames(2);
        var menu = _hud.Build;
        menu.Open();
        menu.Select(def.Id);
        await Frames(2);
        menu.PlaceAt(x, z);
        await Frames(3);
        menu.Close();
        var b = _session.Buildings.All.FirstOrDefault(o => o.Def == def.Id && o.X == x && o.Z == z);
        if (b != null && b.Construction != null) _authority.AddBuildWork(b.Id, 1000);
        if (b != null) placed.Add(b);
        await WaitFor(() => b == null || _session.Buildings.Get(b.Id)?.Construction == null, 3);
        CancelAutoBuild();
        StopHeroBuild();
        return b == null ? null : _session.Buildings.Get(b.Id);
    }

    /// <summary>Screen point of a world point on the building (view space = world − origin).</summary>
    Vector2 Screen38(double x, float y, double z) => _world.Rig.Camera.UnprojectPosition(new Vector3((float)(x - _world.OriginX), y, (float)(z - _world.OriginZ)));

    /// <summary>Looks at a building from the front (−Z side, the door), the hero beside the door.</summary>
    async Task LookAtFront38(Building b, float distance = 14f, float pitch = 30f)
    {
        var f = b.GetFootprint();
        double tx = f.X1 + 1.2, tz = f.Z0 - 2.5;
        var p = _world.Player;
        if (_client != null && p != null)
        {
            // 0.38 fix (M4 hut38): in multiplayer the server checks every move (NetRules.MovePlausible); a teleport of
            // more than a few metres is corrected back, and the camera then looked at the hut from where the hero stood
            // (over the neighbouring Werkzeugmacher). The client's hero walks there like a player.
            p.WalkTo(tx, tz);
            await WaitFor(() => !InGame || Math.Abs(p.WorldX - tx) + Math.Abs(p.WorldZ - tz) < 0.6 || !p.HasTarget, 30);
            await Wait(0.3);
            _world.Rig.RotateTo(Mathf.Pi);
            _world.Rig.ZoomTo(distance, pitch);
            _world.Rig.SnapToTarget();
            await Wait(0.6);
            return;
        }
        _world.TeleportPlayer(tx, tz);
        _world.Rig.RotateTo(Mathf.Pi);
        _world.Rig.ZoomTo(distance, pitch);
        _world.Rig.SnapToTarget();
        await Wait(0.6);
    }

    /// <summary>
    /// Clicks a building like the player: the screen point of its body centre must pick it, the hover must name it, and
    /// a left click next to it opens its window (OpenByClick). True when the storage window shows it.
    /// </summary>
    async Task<(bool Picked, bool Hover, bool Opened, string Title)> Click38(Building b)
    {
        var p = _world.Player;
        var view = _world.Buildings;
        if (!view.PickBoxOf(b.Id, out var lo, out var hi)) return (false, false, false, "");
        // 0.38 fix: the centre of the building itself (footprint centre, half its body height), not of the joined pick
        // box, whose centre can lie beside the body (an eave, a step, a chimney make it lopsided).
        var fp = b.GetFootprint();
        float bodyH = Math.Min(hi.Y - lo.Y, (BuildingDatabase.Get(b.Def)?.Height ?? 1f) + 0.35f);
        var c = new Vector3((float)(fp.CenterX - _world.OriginX), lo.Y + bodyH * 0.5f, (float)(fp.CenterZ - _world.OriginZ));
        var screen = _world.Rig.Camera.UnprojectPosition(c);
        bool picked = p.PickBuilding(screen)?.Id == b.Id;
        p.AimOverride = screen;
        await WaitFor(() => p.HoverBuilding?.Id == b.Id, 2);
        string title = p.HoverTitle;
        bool hover = p.HoverBuilding?.Id == b.Id;
        p.AimOverride = null;
        if (_hud.Storage.IsOpen) _hud.Storage.Close();
        _hud.Inventory.Close();
        bool started = await OpenByClick(b);
        bool opened = started && await WaitFor(() => _hud.Storage.IsOpen && _hud.Storage.BuildingId == b.Id, 15);
        return (picked, hover, opened, title);
    }

    /// <summary>
    /// Tour step "hut38" (list workers,village before it). A Holzfällerhütte on open ground: its door ("hut38_door"); a
    /// click on it opens its window with the work area (hover "– ansehen"); radius 8 by the slider (the circle follows, no
    /// tree outside counts); the centre moved so the hut lies outside (allowed up to the max, clamped beyond); level 2
    /// raises the max to 25 m; every grown building type is hit by pick rays at all its drawn parts (also turned); save
    /// and load keep the radius and the click still opens the window. Prints "[auto] hut38: … ok=…".
    /// </summary>
    async Task TourHut38(string dir)
    {
        var p = _world?.Player;
        if (p == null || _session?.Village == null || _authority == null)
        {
            GD.Print("[auto] hut38: setup ok=False");
            return;
        }
        const int team = VillageRules.DefaultTeam;
        var placed = new List<Building>();
        var hutDef = BuildingDatabase.Get(ForestryRules.WoodcutterHut);
        if (_hud.Storage.IsOpen) _hud.Storage.Close();
        if (_hud.Build.IsOpen) _hud.Build.Close();
        _authority.SetJobPriorities(team, JobRules.OffPriorities);
        _authority.ClearEnemies();
        long hutId = 0;
        int hx = 0, hz = 0;
        try
        {
            _authority.VillageDeposit(team, "item.wood", 200);
            _authority.VillageDeposit(team, "item.stone", 100);
            var open = OpenGround(BuildingDatabase.Get(VillageRules.Storehouse), p.WorldX + 22, p.WorldZ - 10, 9, 220, noUnits: true)
                       ?? OpenGround(hutDef, p.WorldX + 22, p.WorldZ - 10, 6, 240);
            if (open is not { } o)
            {
                GD.Print("[auto] hut38: no open ground ok=False");
                return;
            }
            hx = (int)Math.Floor(o.X) - 1;
            hz = (int)Math.Floor(o.Z) - 1;
            var hut = await Place38(hutDef.Id, hx, hz, placed);
            if (hut == null)
            {
                GD.Print("[auto] hut38: hut not placed ok=False");
                return;
            }
            hutId = hut.Id;
            Building Hut() => _session.Buildings.Get(hutId);

            // 1) The door (front, −Z) and the click.
            await LookAtFront38(hut, 9f, 22f);
            await Shot(dir, "hut38_door");
            bool door = EntranceRules.HasEntrance(hutDef) && _world.Buildings.NodeOf(hutId)?.FindChild("Door", true, false) != null;
            await LookAtFront38(hut, 16f, 40f);
            var (picked, hover, opened, title) = await Click38(Hut());
            bool section = WorkAreaSection.Last is { } ws && ws.BuildingId == hutId && ws.Visible;
            GD.Print($"[auto] hut38: door model {door}; click picks the hut {picked}, hover '{title}' {hover}, window opens {opened} with the work area {section} ok={door && picked && hover && title.Contains("ansehen") && opened && section}");
            await Wait(0.4);
            await Shot(dir, "hut38_window");

            // 2) Radius 8 by the slider: the circle follows, trees outside no longer count.
            var sec = WorkAreaSection.Last;
            sec.RadiusSlider.Value = 8;
            bool set = await WaitFor(() => Hut() is { } h && Math.Abs(ForestryRules.AreaRadius(h) - 8) < 0.01, 5);
            await Frames(3);
            double ring = AreaOverlay.Current?.SelectedRadius ?? 0;
            var (cx, cz) = ForestryRules.AreaCentre(Hut());
            bool inside = _authority.TreeAllowed(team, cx + 6, cz, auto: true), outside = !_authority.TreeAllowed(team, cx + 12, cz, auto: true);
            GD.Print(Invariant($"[auto] hut38: radius by the slider {ForestryRules.AreaRadius(Hut()):0} m (set {set}), circle {ring:0.0} m, tree 6 m inside {inside}, 12 m outside {outside} ok={set && Math.Abs(ring - 8) < 0.01 && inside && outside}"));
            _world.Rig.ZoomTo(30f, 60f);
            await Wait(0.5);
            await Shot(dir, "hut38_radius");

            // 3) The centre away from the hut (allowed up to the max radius), clamped beyond.
            var f = Hut().GetFootprint();
            AreaOverlay.Current.BeginMove(hutId);
            await Frames(2);
            AreaOverlay.Current.CommitMove(f.CenterX + 17, f.CenterZ);
            bool moved = await WaitFor(() => Hut()?.Food?.AreaSet == true && Math.Abs(ForestryRules.AreaCentre(Hut()).X - (f.CenterX + 17)) < 0.05, 5);
            (cx, cz) = ForestryRules.AreaCentre(Hut());
            bool hutOutside = f.DistanceTo(cx, cz) > ForestryRules.AreaRadius(Hut());
            AreaOverlay.Current.BeginMove(hutId);
            await Frames(2);
            AreaOverlay.Current.CommitMove(f.CenterX, f.CenterZ - 80);
            bool clamped = await WaitFor(() => Hut() is { } h && Math.Abs(Dist(ForestryRules.AreaCentre(h).X, ForestryRules.AreaCentre(h).Z, f.CenterX, f.CenterZ) - ForestryRules.MaxAreaRadius(h)) < 0.05, 5);
            await Wait(0.5);
            GD.Print(Invariant($"[auto] hut38: centre 17 m away {moved} (the hut outside the 8 m circle {hutOutside}), 80 m clamped to the max {ForestryRules.MaxAreaRadius(Hut()):0} m {clamped} ok={moved && hutOutside && clamped}"));

            // 4) Level 2: the max radius grows by 25 % (window and slider).
            Hut().Tier = 1; // the upgrade itself is the 0.15 mechanism (CoreTests); here its effect in the window
            _hud.Storage.Close();
            _hud.Storage.Open(hutId);
            await Wait(0.4);
            double max2 = ForestryRules.MaxAreaRadius(Hut());
            bool grew = Math.Abs(max2 - ForestryRules.WoodcutterRange * 1.25) < 1e-6 && Math.Abs(WorkAreaSection.Last.RadiusSlider.MaxValue - max2) < 1e-6
                        && WorkAreaSection.Last.InfoText.Contains("höchstens 25 m");
            GD.Print(Invariant($"[auto] hut38: level 2 max {max2:0} m, slider max {WorkAreaSection.Last.RadiusSlider.MaxValue:0}, info '{WorkAreaSection.Last.InfoText}' ok={grew}"));
            await Shot(dir, "hut38_level2");
            _hud.Storage.Close();

            // 5) Pick rays at every drawn part of every grown building type (and turned by 90°).
            int parts = 0, missed = 0, outsideOld = 0;
            var missedTypes = new List<string>();
            var types = ModelSizes.Small.Keys.Concat(new[] { WarAcademyRules.WarAcademy }).Where(id => BuildingDatabase.Get(id) != null).ToList();
            int px0 = hx + 12, pz0 = hz;
            foreach (var id in types)
            foreach (int rot in new[] { 0, 1 })
            {
                var b = _session.Buildings.Add(new Building { Def = id, X = px0, Z = pz0, Rotation = rot, Team = team, Owner = GameSettings.Current.PlayerId });
                await Frames(3);
                var node = _world.Buildings.NodeOf(b.Id);
                var def = BuildingDatabase.Get(id);
                var fb = b.GetFootprint(def);
                bool typeMissed = false;
                if (node?.GetNodeOrNull<Node3D>("Model") is { } model)
                    foreach (var mi in model.FindChildren("*", "MeshInstance3D", true, false).OfType<MeshInstance3D>())
                    {
                        if (!mi.IsVisibleInTree() || mi.Mesh == null) continue;
                        var box = mi.GlobalTransform * mi.GetAabb();
                        var c = box.GetCenter();
                        parts++;
                        bool oldIn = c.X >= fb.X0 - _world.OriginX && c.X <= fb.X1 - _world.OriginX && c.Z >= fb.Z0 - _world.OriginZ && c.Z <= fb.Z1 - _world.OriginZ
                                     && c.Y <= node.Position.Y + def.Height + 0.15f;
                        if (!oldIn) outsideOld++;
                        var from = c + new Vector3(0f, 40f, -8f);
                        if (_world.Buildings.PickRay(from, (c - from).Normalized())?.Id != b.Id)
                        {
                            missed++;
                            typeMissed = true;
                        }
                    }
                if (typeMissed) missedTypes.Add($"{id}/r{rot}");
                _session.Buildings.Remove(b.Id);
                await Frames(1);
            }
            GD.Print($"[auto] hut38: pick rays at {parts} drawn parts of {types.Count} building types (turned too): {missed} missed{(missedTypes.Count > 0 ? " (" + string.Join(", ", missedTypes) + ")" : "")}; {outsideOld} parts lay outside the old footprint box ok={parts >= types.Count * 2 && missed == 0}");

            // 6) Save and load: radius and centre stay, the click still opens the window.
            Hut().Tier = 0;
            string folder = _save?.FolderPath;
            if (folder == null)
            {
                GD.Print("[auto] hut38: no save folder ok=False");
                return;
            }
            SaveNow(quiet: true);
            SaveSystem.WaitForWrites("tour");
            EnterMenu();
            await Wait(0.3);
            LoadWorld(SaveSystem.ListWorlds().First(sv => sv.FolderPath == folder));
            await WaitUntil(() => _state == State.Playing, 60);
            await Wait(1.0);
            p = _world.Player;
            placed.Clear();
            var loaded = _session.Buildings.All.FirstOrDefault(b => b.Def == hutDef.Id && b.X == hx && b.Z == hz);
            if (loaded != null)
            {
                hutId = loaded.Id;
                placed.Add(loaded);
            }
            bool kept = loaded != null && Math.Abs(ForestryRules.AreaRadius(loaded) - 8) < 0.01 && loaded.Food?.AreaSet == true;
            bool again = false;
            double slider = 0;
            if (loaded != null)
            {
                await LookAtFront38(loaded, 16f, 40f);
                var r = await Click38(loaded);
                again = r.Picked && r.Opened;
                slider = WorkAreaSection.Last?.RadiusSlider.Value ?? 0;
                _hud.Storage.Close();
            }
            GD.Print(Invariant($"[auto] hut38: after save/load hut #{loaded?.Id} radius {(loaded == null ? 0 : ForestryRules.AreaRadius(loaded)):0} m kept {kept}, slider {slider:0}, click opens the window {again} ok={kept && again && Math.Abs(slider - 8) < 0.01}"));
        }
        catch (Exception e)
        {
            GD.PushError($"[auto] hut38 failed: {e}");
            GD.Print("[auto] hut38: exception ok=False");
        }
        finally
        {
            if (_world?.Player != null) _world.Player.AimOverride = null;
            AreaOverlay.Current?.CancelMove();
            if (_hud.Storage.IsOpen) _hud.Storage.Close();
            foreach (var b in placed)
                if (_session.Buildings.Get(b.Id) is { } live) _hud.Build.RemoveBuilding(live);
            _authority?.SetJobPriorities(team, JobRules.OffPriorities);
            await Frames(3);
        }
    }

    /// <summary>
    /// Tour step "smith38" (list workers,village before it). A Waffenschmiede with material: the smith goes in through
    /// the door and is hidden while he forges ("smith38_inside"); a carrier brings each weapon to the store ("smith38_carry")
    /// while the smith stays inside. Prints
    /// "[auto] smith38: … ok=…".
    /// </summary>
    async Task TourSmith38(string dir)
    {
        var p = _world?.Player;
        if (p == null || _session?.Village == null || _authority == null)
        {
            GD.Print("[auto] smith38: setup ok=False");
            return;
        }
        const int team = VillageRules.DefaultTeam;
        var placed = new List<Building>();
        var spawned = new List<long>();
        var def = BuildingDatabase.Get(WeaponRules.Smith);
        var entered = new List<long>();
        var carried = new List<(long Unit, string Item, int N, bool Out)>();
        int forged = 0;
        void OnEnter(Unit u, Building b, bool inside) { if (inside && b.Def == WeaponRules.Smith) entered.Add(u.Id); }
        void OnCarry(Unit u, Building b, string item, int n, bool o) => carried.Add((u.Id, item, n, o));
        void OnForge(Building b, string item) => forged++;
        _authority.WorkplaceEntered += OnEnter;
        _authority.GoodsCarried += OnCarry;
        _authority.WeaponForged += OnForge;
        if (_hud.Storage.IsOpen) _hud.Storage.Close();
        _authority.ClearEnemies();
        try
        {
            _authority.VillageDeposit(team, "item.wood", 200);
            _authority.VillageDeposit(team, "item.stone", 100);
            var prio = JobRules.OffPriorities.ToDictionary(kv => kv.Key, kv => kv.Value);
            prio["build"] = prio["craft"] = JobRules.MaxPriority; // the smith's job ("Handwerk" since 0.43); carriers come later
            _authority.SetJobPriorities(team, prio);
            var open = OpenGround(def, p.WorldX - 20, p.WorldZ + 14, 7, 220, noUnits: true) ?? OpenGround(def, p.WorldX - 20, p.WorldZ + 14, 5, 240);
            if (open is not { } o)
            {
                GD.Print("[auto] smith38: no open ground ok=False");
                return;
            }
            var smith = await Place38(def.Id, (int)Math.Floor(o.X) - 2, (int)Math.Floor(o.Z) - 2, placed);
            if (smith == null)
            {
                GD.Print("[auto] smith38: smithy not placed ok=False");
                return;
            }
            long sid = smith.Id;
            Building Smith() => _session.Buildings.Get(sid);
            _authority.InsertInto(Smith(), "item.wood", 10);
            _authority.InsertInto(Smith(), "item.stone", 4);
            _authority.InsertInto(Smith(), GearRules.IronBar, 4);
            var f = smith.GetFootprint();
            long wid = _authority.SpawnWorker(team, f.CenterX + 1.5, f.Z0 - 3.0);
            spawned.Add(wid);
            // Somebody may take the job first (full tour), even from 150 m away: the smithy's worker is whoever went in.
            bool inside = await WaitFor(() => entered.Count > 0 && _session.Units.Get(entered[0])?.Activity == UnitActivity.Inside, 90);
            long smithUnit = entered.Count > 0 ? entered[0] : wid;
            Unit S() => _session.Units.Get(smithUnit);
            bool listed = inside && OccupantRules.IsInside(S(), sid);
            bool atDoor = inside && Math.Abs(S().X - f.CenterX) < 1.5 && S().Z < f.Z0;
            bool working = await WaitFor(() => Smith()?.Food?.Working == true, 10) && S()?.Activity == UnitActivity.Inside;
            await LookAtFront38(Smith(), 16f, 30f);
            await Shot(dir, "smith38_inside");
            GD.Print($"[auto] smith38: smith #{smithUnit} went in at the door {atDoor}, hidden inside {inside}, listed (Rausholen) {listed}, forging with the fire on {working} ok={inside && atDoor && listed && working}");

            // A carrier fetches each weapon, the smith stays inside.
            bool alone = await WaitFor(() => forged >= 1, 150) && !carried.Any(c => c.Out);
            prio["transport"] = JobRules.MaxPriority;
            _authority.SetJobPriorities(team, prio);
            spawned.Add(_authority.SpawnWorker(team, f.CenterX + 4, f.Z0 - 4));
            bool left = false;
            bool fetched = await WaitFor(() =>
            {
                left |= S()?.CarryCount > 0;
                return carried.Any(c => c.Out && c.Unit != smithUnit && WeaponRules.Products.Any(w => w.Item == c.Item));
            }, 60);
            await Wait(0.5);
            await Shot(dir, "smith38_carry");
            var trip = carried.FirstOrDefault(c => c.Out);
            bool delivered = fetched && await WaitFor(() => _session.Units.Get(trip.Unit)?.CarryCount is null or 0, 60);
            GD.Print($"[auto] smith38: {forged} weapons forged, nobody carries while transport is off {alone}; carrier #{trip.Unit} took {trip.N} {trip.Item} {fetched}, brought it to the store {delivered}, the smith carried something {left} ok={alone && fetched && delivered && !left}");
        }
        catch (Exception e)
        {
            GD.PushError($"[auto] smith38 failed: {e}");
            GD.Print("[auto] smith38: exception ok=False");
        }
        finally
        {
            _authority.WorkplaceEntered -= OnEnter;
            _authority.GoodsCarried -= OnCarry;
            _authority.WeaponForged -= OnForge;
            foreach (var id in spawned) _authority.RemoveUnit(id);
            foreach (var b in placed)
                if (_session.Buildings.Get(b.Id) is { } live) _hud.Build.RemoveBuilding(live);
            _authority.SetJobPriorities(team, JobRules.OffPriorities);
            await Frames(3);
        }
    }

    /// <summary>
    /// Tour step "sapling38": on a slope the hero cannot plant (orange notice "Boden zu uneben"), on flat ground he can; the
    /// forester's spot test refuses the slope. Prints "[auto] sapling38: … ok=…".
    /// </summary>
    async Task TourSapling38(string dir)
    {
        var p = _world?.Player;
        if (p == null || _authority == null)
        {
            GD.Print("[auto] sapling38: setup ok=False");
            return;
        }
        double hx = p.WorldX, hz = p.WorldZ;
        var notices = new List<string>();
        void OnEvent(GameEvent e) { if (e is NoticeEvent n) notices.Add(n.Text); }
        _session.Actions.EventReceived += OnEvent;
        try
        {
            // Find a slope (every point within the planting reach uneven) and a flat spot near the hero.
            Func<double, double, float> ground = (x, z) => p.GroundAt(x, z);
            (double X, double Z)? slope = null, flat = null;
            for (int r = 6; r <= 900 && (slope == null || flat == null); r += 3) // cliffs may lie some hundred metres away
            for (int k = 0, n = Math.Max(24, r); k < n && (slope == null || flat == null); k++)
            {
                double a = k * Math.PI * 2 / n, x = hx + Math.Cos(a) * r, z = hz + Math.Sin(a) * r;
                if (p.GroundAt(x, z) < 1f) continue;
                if (flat == null && ForestryRules.EvenGround(ground, x, z) && _authority.PlantSpotOk(ForestryRules.CellOf(x, z), x, z, null)) flat = (x, z);
                // a slope he can stand on (he slides down a cliff)
                if (slope == null && Grade(_world.Generator, x, z) is > 0.2f and < 0.7f && !ForestryRules.EvenGround(ground, x, z))
                {
                    // 0.45.1 fix (r45b, shard T2): a 0.5 m grid missed a small even spot that the server's search (rings around
                    // the hero) found, so the sapling was planted. Finer, and 0.5 m farther than he reaches.
                    bool allSteep = true;
                    for (double dx = -4.5; dx <= 4.5 && allSteep; dx += 0.2)
                    for (double dz = -4.5; dz <= 4.5 && allSteep; dz += 0.2)
                        if (dx * dx + dz * dz <= 20.25 && ForestryRules.EvenGround(ground, x + dx, z + dz)) allSteep = false;
                    if (allSteep) slope = (x, z);
                }
            }
            bool slopeOk = false, flatOk = false, forester = false;
            string notice = "";
            if (slope is { } s)
            {
                forester = !_authority.PlantSpotOk(ForestryRules.CellOf(s.X, s.Z), s.X, s.Z, null);
                _world.TeleportPlayer(s.X, s.Z);
                await Wait(0.5);
                _session.Actions.Send(new DebugHeroItemsCommand(ForestryRules.SaplingBroadleaf, 2));
                await WaitFor(() => _session.Inventory.Count(ForestryRules.SaplingBroadleaf) >= 2, 3);
                int n0 = _session.Inventory.Count(ForestryRules.SaplingBroadleaf);
                int slot = Enumerable.Range(0, _session.Inventory.SlotCount).First(i => _session.Inventory[i].Item == ForestryRules.SaplingBroadleaf);
                notices.Clear();
                _session.Actions.Send(new PlantSaplingCommand(slot, double.NaN, double.NaN));
                await WaitFor(() => notices.Count > 0, 3);
                notice = notices.LastOrDefault() ?? "";
                slopeOk = notice == ForestryRules.TextUneven && _session.Inventory.Count(ForestryRules.SaplingBroadleaf) == n0;
                await Shot(dir, "sapling38_uneven");
            }
            if (flat is { } fl)
            {
                _world.TeleportPlayer(fl.X, fl.Z);
                await Wait(0.5);
                if (_session.Inventory.Count(ForestryRules.SaplingBroadleaf) == 0)
                {
                    _session.Actions.Send(new DebugHeroItemsCommand(ForestryRules.SaplingBroadleaf, 1));
                    await WaitFor(() => _session.Inventory.Count(ForestryRules.SaplingBroadleaf) >= 1, 3);
                }
                int n0 = _session.Inventory.Count(ForestryRules.SaplingBroadleaf);
                int slot = Enumerable.Range(0, _session.Inventory.SlotCount).FirstOrDefault(i => _session.Inventory[i].Item == ForestryRules.SaplingBroadleaf, -1);
                if (slot >= 0) _session.Actions.Send(new PlantSaplingCommand(slot, fl.X, fl.Z));
                flatOk = slot >= 0 && await WaitFor(() => _session.Inventory.Count(ForestryRules.SaplingBroadleaf) == n0 - 1, 3);
            }
            GD.Print(Invariant($"[auto] sapling38: slope at {(slope is { } sl ? $"{sl.X:0},{sl.Z:0}" : "-")}: hand planting refused '{notice}' {slopeOk}, forester refuses {forester}; flat ground planted {flatOk} ok={slope != null && slopeOk && forester && flatOk}"));
        }
        catch (Exception e)
        {
            GD.PushError($"[auto] sapling38 failed: {e}");
            GD.Print("[auto] sapling38: exception ok=False");
        }
        finally
        {
            _session.Actions.EventReceived -= OnEvent;
            _world.TeleportPlayer(hx, hz);
            await Frames(3);
        }
    }

    // ---------------------------------------------------------------- multiplayer

    /// <summary>
    /// A free spot for a debug-placed building in rings up to 14 cells around (x, z). Unlike FreeCell it skips the build
    /// menu's age/tech lock and reach (the debug op places any building) and searches farther (crowded MP worlds).
    /// </summary>
    /// 0.44: <paramref name="front"/> metres before its front (−Z, where LookAtFront38 looks from) stay free too.
    (int X, int Z)? Spot38(BuildingDef def, int x, int z, int margin = 0, int front = 0)
    {
        var gen = _world.Generator;
        var lookup = _world.Resources != null ? new ResourceFieldLookup(_world.Resources) : null;
        var players = new List<(double X, double Z)>();
        if (_world.Player is { } p) players.Add((p.WorldX, p.WorldZ));
        if (_world.Remotes is { } remotes) players.AddRange(remotes.Positions);
        for (int r = 0; r <= 14; r++)
        for (int dz = -r; dz <= r; dz++)
        for (int dx = -r; dx <= r; dx++)
        {
            if (Math.Max(Math.Abs(dx), Math.Abs(dz)) != r) continue;
            var f = Footprint.Of(def, x + dx, z + dz, 0);
            if (gen?.Caves != null && gen.Caves.BlocksMouth(f.X0, f.Z0, f.X1, f.Z1)) continue;
            if (gen?.Factions?.Touching(f, _ => true) != null) continue;
            if (margin > 0)
            {
                var around = new Footprint(f.X0 - margin, f.Z0 - margin - front, f.W + 2 * margin, f.D + 2 * margin + front);
                if (_session.Buildings.All.Any(o => o.GetFootprint().Overlaps(around))) continue;
            }
            if (GameAuthority.PlacementProblem(def, x + dx, z + dz, 0, (gx, gz) => gen.Height(gx, gz), lookup,
                    _session.Changes, _session.Buildings, players) == null) return (x + dx, z + dz);
        }
        return null;
    }

    /// <summary>
    /// 0.46: a point <paramref name="dist"/> m from (x, z) with dry land 20 m around it (eight directions tried, east first).
    /// Steps that jump away for room of their own must not land in the sea: after portals42 the hero may stand at a coast.
    /// </summary>
    (double X, double Z) DryJump46(double x, double z, double dist)
    {
        var gen = _world.Generator;
        if (gen == null) return (x + dist, z);
        for (int k = 0; k < 8; k++)
        {
            double a = k * Math.PI / 4, tx = x + Math.Cos(a) * dist, tz = z + Math.Sin(a) * dist;
            if (!gen.InBounds(tx - 40, tz - 40) || !gen.InBounds(tx + 40, tz + 40)) continue;
            bool dry = true;
            for (int dz = -20; dz <= 20 && dry; dz += 4)
            for (int dx = -20; dx <= 20 && dry; dx += 4)
                dry = gen.Height(tx + dx, tz + dz) > GameAuthority.WaterLevel + BuildRules.LandMargin;
            if (dry) return (tx, tz);
        }
        return (x + dist, z);
    }

    /// <summary>0.46: MP steps that moved the hero far away send her back (the server teleports) and wait until she is there,
    /// so the next step does not search for room where this one left her (a coast, the sea).</summary>
    async Task MpTeleportBack46(double x, double z)
    {
        if (!InGame || double.IsNaN(x)) return;
        var p = _world.Player;
        _session.Actions.Send(new DebugInterestCommand("teleport", x, z));
        await WaitFor(() => !InGame || Math.Abs(p.WorldX - x) + Math.Abs(p.WorldZ - z) < 4, 10);
        await Wait(1); // terrain and nodes of the home place
    }

    /// <summary>
    /// MP step "hut38" (role a, tools/mp_test.ps1 group "hut38"): a finished Holzfällerhütte of the client's team; the client
    /// clicks it (pick, hover, the window opens), sets radius 8 by the slider and moves the centre so the hut lies outside
    /// the circle; both come back from the server on the building. Prints "[mp] hut38: … ok=…".
    /// </summary>
    async Task MpHut38()
    {
        try
        {
            var p = _world.Player;
            var def = BuildingDatabase.Get(ForestryRules.WoodcutterHut);
            // 0.38 fix (M4 hut38): 2 m free around it. Squeezed between the storehouse and a Werkzeugmacher (earlier
            // steps of the group), the hero found no way to its side and the window never opened.
            // 0.44 fix (M5 hut38): another Holzfällerhütte 3 m before its front stood between the camera and the hut and
            // took the click – the view from the front stays free now.
            var spot = Spot38(def, (int)Math.Floor(p.WorldX) + 4, (int)Math.Floor(p.WorldZ) - 2, margin: 2, front: 8);
            if (spot is not { } s)
            {
                GD.Print("[mp] hut38: no free spot ok=False");
                return;
            }
            _session.Actions.Send(new DebugTroopsCommand("building", def.Id, s.X, s.Z));
            Building Hut() => _session.Buildings.All.FirstOrDefault(b => b.Def == def.Id && b.X == s.X && b.Z == s.Z);
            await WaitFor(() => !InGame || Hut() != null, 8);
            if (!InGame) return;
            var hut = Hut();
            if (hut == null)
            {
                GD.Print("[mp] hut38: hut missing ok=False");
                return;
            }
            long id = hut.Id;
            await Wait(0.5);
            await LookAtFront38(hut, 16f, 40f);
            var (picked, hover, opened, title) = await Click38(_session.Buildings.Get(id));
            bool section = WorkAreaSection.Last is { } ws && ws.BuildingId == id && ws.Visible;
            bool radius = false, moved = false, outside = false;
            if (section)
            {
                WorkAreaSection.Last.RadiusSlider.Value = 8;
                radius = await WaitFor(() => !InGame || _session.Buildings.Get(id) is { } h && Math.Abs(ForestryRules.AreaRadius(h) - 8) < 0.01, 6);
                var f = hut.GetFootprint();
                _session.Actions.Send(new SetWorkAreaCommand(id, f.CenterX + 15, f.CenterZ));
                moved = await WaitFor(() => !InGame || _session.Buildings.Get(id)?.Food is { AreaSet: true } fs && Math.Abs(fs.AreaX - (f.CenterX + 15)) < 0.05, 6);
                var (cx, cz) = ForestryRules.AreaCentre(_session.Buildings.Get(id));
                outside = f.DistanceTo(cx, cz) > 8;
            }
            if (_hud.Storage.IsOpen) _hud.Storage.Close();
            if (!InGame) return;
            GD.Print($"[mp] hut38: hut #{id} click picked {picked}, hover '{title}' {hover}, window with work area {opened && section}, radius 8 back from the server {radius}, centre 15 m away {moved} (hut outside {outside}) ok={picked && hover && opened && section && radius && moved && outside}");
        }
        catch (Exception e)
        {
            GD.Print($"[mp] hut38: failed {e.Message} ok=False");
        }
    }

    /// <summary>
    /// MP step "smith38" (role a, group "smith38"): a finished Waffenschmiede of the client's team and a carrier; the
    /// client sees wood arrive in the smithy, the smith go in (hidden: UnitActivity.Inside) while the fire burns and stay
    /// there, and the carrier take the weapon. Prints "[mp] smith38: … ok=…".
    /// </summary>
    async Task MpSmith38()
    {
        try
        {
            var p = _world.Player;
            var def = BuildingDatabase.Get(WeaponRules.Smith);
            var spot = Spot38(def, (int)Math.Floor(p.WorldX) - 9, (int)Math.Floor(p.WorldZ) + 4);
            if (spot is not { } s)
            {
                GD.Print("[mp] smith38: no free spot ok=False");
                return;
            }
            _session.Actions.Send(new JobPriorityCommand("transport", JobRules.MaxPriority));
            _session.Actions.Send(new JobPriorityCommand("build", JobRules.MaxPriority));
            _session.Actions.Send(new JobPriorityCommand("craft", JobRules.MaxPriority)); // 0.43: the smithy is "Handwerk"
            _session.Actions.Send(new DebugTroopsCommand("building", def.Id, s.X, s.Z));
            Building Smith() => _session.Buildings.All.FirstOrDefault(b => b.Def == def.Id && b.X == s.X && b.Z == s.Z);
            await WaitFor(() => !InGame || Smith() != null, 8);
            if (!InGame) return;
            var smith = Smith();
            if (smith == null)
            {
                GD.Print("[mp] smith38: smithy missing ok=False");
                return;
            }
            long sid = smith.Id;
            var f = smith.GetFootprint();
            // 0.42: earlier groups can leave the hero 200 m from the village store; the carrier then needs minutes for the wood.
            int team = VillageRules.TeamOf(smith);
            bool storeNear = _session.Buildings.All.Any(b => VillageRules.TeamOf(b) == team && b.Construction == null
                && VillageRules.IsDropOff(BuildingDatabase.Get(b.Def)) && b.GetFootprint().DistanceTo(f.CenterX, f.CenterZ) < 40);
            if (!storeNear && Spot38(BuildingDatabase.Get(VillageRules.Storehouse), s.X + 8, s.Z - 6, 1) is { } ss)
            {
                _session.Actions.Send(new DebugTroopsCommand("building", VillageRules.Storehouse, ss.X, ss.Z));
                await WaitFor(() => !InGame || _session.Buildings.All.Any(b => b.Def == VillageRules.Storehouse && b.X == ss.X && b.Z == ss.Z), 8);
                if (!InGame) return;
            }
            var known = _session.Units.All.Select(u => u.Id).ToHashSet();
            _session.Actions.Send(new DebugSpawnWorkersCommand(2, f.CenterX, f.Z0 - 3));
            _session.Actions.Send(new DebugGrantCommand("item.wood", 30));
            Unit Smithy() => _session.Units.All.FirstOrDefault(u => u.Order == UnitOrder.Work && u.Target == sid);
            bool fetched = await WaitFor(() => !InGame || GameAuthority.StoredCount(_session.Buildings.Get(sid), "item.wood") > 0, 110);
            bool inside = await WaitFor(() => !InGame || Smithy() is { Activity: UnitActivity.Inside } && _session.Buildings.Get(sid)?.Food?.Working == true, 60);
            long uid = Smithy()?.Id ?? 0;
            bool hidden = inside && _session.Units.Get(uid)?.Activity == UnitActivity.Inside;
            Unit Carrier() => _session.Units.All.FirstOrDefault(u => u.Order == UnitOrder.Carry && u.Source == sid && u.Carry != null && GearRules.IsVillageWeapon(u.Carry));
            bool carries = await WaitFor(() => !InGame || Carrier() != null, 160);
            if (!InGame) return;
            var by = Carrier();
            GD.Print($"[mp] smith38: smithy #{sid}: a carrier brought wood {fetched}, the smith #{uid} works inside hidden with the fire on {hidden}, carrier #{by?.Id} takes a weapon ({by?.Carry ?? "-"}) {carries} ok={fetched && hidden && carries && by.Id != uid}");
            _session.Actions.Send(new JobPriorityCommand("transport", 0));
            _session.Actions.Send(new JobPriorityCommand("build", 0));
            _session.Actions.Send(new JobPriorityCommand("craft", 0));
        }
        catch (Exception e)
        {
            GD.Print($"[mp] smith38: failed {e.Message} ok=False");
        }
    }
}
