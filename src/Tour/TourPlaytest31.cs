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

// 0.31 playtest feedback (agent G): cave mouths in the cliff, no map underground, first person in caves, gradual
// storms, drinking at the well. Tour steps "cavemouth", "cavefp", "stormramp", "welldrink".
public partial class Main
{
    CaveSite NearestMouth(out double homeX, out double homeZ)
    {
        var p = _world.Player;
        (homeX, homeZ) = (p.WorldX, p.WorldZ);
        var tc = _session.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Construction == null);
        if (tc != null)
        {
            var tf = tc.GetFootprint();
            (homeX, homeZ) = (tf.CenterX, tf.Z1 + 5);
        }
        double hx = homeX, hz = homeZ;
        return _world.Generator?.Caves?.Open.OrderBy(s => Dist(s.EntranceX, s.EntranceZ, hx, hz)).FirstOrDefault();
    }

    /// <summary>
    /// Tour step "cavemouth": the nearest cave mouth sits at the foot of a cliff (rock face behind, flat path in front,
    /// no tree or rock on it); the hero walks from 12 m out into the mouth; a building on the path is refused.
    /// Screenshots from the front and from the side.
    /// </summary>
    async Task TourCaveMouth(string dir)
    {
        var p = _world.Player;
        var rig = _world.Rig;
        var gen = _world.Generator;
        var site = NearestMouth(out double homeX, out double homeZ);
        if (site == null)
        {
            GD.Print("[auto] cavemouth: no cave ok=False");
            return;
        }
        var notices = new System.Collections.Generic.List<string>();
        void OnNotice(GameEvent e)
        {
            if (e is NoticeEvent n) notices.Add(n.Text);
        }
        _session.Actions.EventReceived += OnNotice;
        try
        {
            var (fx, fz) = site.FrontDir;
            double ex = site.EntranceX, ez = site.EntranceZ;
            float h = gen.Height(ex, ez);
            float back = gen.Height(ex - fx * 3, ez - fz * 3) - h, back8 = gen.BaseHeight(ex - fx * 8, ez - fz * 8) - h;
            float worst = 0f;
            for (double d = 1; d <= 10; d += 1) worst = Math.Max(worst, Math.Abs(gen.Height(ex + fx * d, ez + fz * d) - h));
            // Trees and rocks on the pad and the path (the decoration rules, as rendered and collided).
            var w = new float[WorldGenerator.MaterialCount];
            int blocking = 0;
            for (long gz = (long)Math.Floor((ez - 16) / DecorRules.TreeGrid); gz <= (long)Math.Floor((ez + 16) / DecorRules.TreeGrid); gz++)
            for (long gx = (long)Math.Floor((ex - 16) / DecorRules.TreeGrid); gx <= (long)Math.Floor((ex + 16) / DecorRules.TreeGrid); gx++)
            {
                if (!DecorRules.TryTree(gen, gx, gz, w, out var t)) continue;
                double v = (t.X - ex) * fx + (t.Z - ez) * fz, u = Math.Abs((t.X - ex) * fz - (t.Z - ez) * fx);
                if (v > -1 && v < 10 && u < 3) blocking++;
            }
            GD.Print(Inv($"[auto] cavemouth: #{site.Id} '{site.Name}' at ({ex:0}, {ez:0}) facing {site.EntranceFacing:0.00}: rock face +{back:0.0} m at 3 m and +{back8:0.0} m at 8 m behind, path in front flat within {worst:0.00} m, trees on the path {blocking} ok={back >= 3f && back8 >= 5f && worst < 0.6f && blocking == 0}"));

            // The hero walks from 12 m out along the path into the mouth.
            _session.Actions.Send(new DebugCaveCommand(site.Id, "reset"));
            _world.TeleportPlayer(ex + fx * 12, ez + fz * 12);
            rig.RotateTo(site.EntranceFacing + Mathf.Pi);
            rig.ZoomTo(22f, 38f);
            rig.SnapToTarget();
            await Wait(0.8);
            await WaitUntil(() => _world.Terrain.IsSettled, 20);
            await Shot(dir, "cavemouth_front");
            p.WalkTo(ex + fx * 1.2, ez + fz * 1.2);
            bool reached = await WaitFor(() => Dist(p.WorldX, p.WorldZ, ex, ez) < CaveDatabase.Data.UseReach - 0.5, 15);
            var hud = CaveHud.Ensure(_hud);
            bool prompt = await WaitFor(() => hud.PromptShown == CaveRules.TextEnter, 3);
            rig.RotateTo(site.EntranceFacing + Mathf.Pi * 0.62f);
            rig.ZoomTo(16f, 45f);
            await Wait(0.9);
            await Shot(dir, "cavemouth_side");
            GD.Print(Inv($"[auto] cavemouth: walked the path into the mouth {reached} ({Dist(p.WorldX, p.WorldZ, ex, ez):0.0} m), prompt '{hud.PromptShown}' ok={reached && prompt}"));

            // A building on the path is refused.
            var def = BuildingDatabase.Get("building.chest") ?? BuildingDatabase.Get(VillageRules.Well);
            notices.Clear();
            int before = _session.Buildings.All.Count();
            _session.Actions.Send(new PlaceBuildingCommand(def.Id, (int)Math.Floor(ex + fx * 5), (int)Math.Floor(ez + fz * 5), 0));
            await Frames(3);
            bool refused = notices.Contains(CaveRules.TextMouthBlocked) && _session.Buildings.All.Count() == before;
            GD.Print($"[auto] cavemouth: building on the path refused {refused} ('{notices.LastOrDefault()}') ok={refused}");
        }
        catch (Exception e)
        {
            GD.Print($"[auto] cavemouth: failed {e.Message} ok=False");
        }
        finally
        {
            _session.Actions.EventReceived -= OnNotice;
            _world.TeleportPlayer(homeX, homeZ);
            rig.SnapToTarget();
        }
        GD.Print("[auto] cavemouth: done");
    }

    /// <summary>
    /// Tour step "cavefp": in a cave the map refuses ("Unter Tage gibt es keine Karte") and the compass is hidden;
    /// X switches to first person (camera at the eyes, crosshair, ceiling, figure hidden); a click on the crosshair over
    /// a monster attacks it; X again returns. The mouse is not captured in the test (NoCapture).
    /// </summary>
    async Task TourCaveFirstPerson(string dir)
    {
        var p = _world.Player;
        var rig = _world.Rig;
        var site = NearestMouth(out double homeX, out double homeZ);
        var hud = CaveHud.Ensure(_hud);
        var map = MapWindow.Find(_hud);
        if (site == null || _caveFirstPerson == null || map == null)
        {
            GD.Print("[auto] cavefp: setup ok=False");
            return;
        }
        var mode0 = _authority.EnemyMode;
        _authority.EnemyMode = EnemyMode.Normal;
        _caveFirstPerson.NoCapture = true;
        int id = site.Id;
        try
        {
            _session.Actions.Send(new DebugCaveCommand(id, "reset"));
            _session.Actions.Send(new DebugCaveCommand(id, "teleport"));
            await WaitFor(() => Dist(p.WorldX, p.WorldZ, site.OutsidePos.X, site.OutsidePos.Z) < 1.5, 5);
            await WaitFor(() => hud.PromptShown == CaveRules.TextEnter, 3);
            // Outside the map opens.
            PressKey(Key.M);
            await Frames(3);
            bool outsideMap = map.IsOpen;
            PressKey(Key.M);
            await Frames(3);
            hud.Press();
            bool inside = await WaitFor(() => site.Contains(p.WorldX, p.WorldZ) && _caveView.HeroCave == id, 5);
            rig.SnapToTarget();
            await Wait(0.5);
            await WaitUntil(() => _world.Terrain.IsSettled, 20);
            int refused0 = map.RefusedCount;
            PressKey(Key.M);
            await Frames(4);
            bool mapRefused = !map.IsOpen && map.RefusedCount == refused0 + 1;
            await Shot(dir, "cave_map_refused");
            GD.Print($"[auto] cavefp: map outside opens {outsideMap}, inside refused {mapRefused} ('{CaveRules.TextNoMap}'), compass hidden {hud.CompassHidden} ok={outsideMap && inside && mapRefused && hud.CompassHidden}");

            // First person with X.
            bool awake = await WaitFor(() => _authority.CaveActive(id) && _authority.CaveUnits(id).Any(), 5);
            var boss = _authority.CaveBoss(id);
            var (ex, ez) = site.ExitPos;
            var foe = _authority.CaveUnits(id).Where(u => u.Id != boss?.Id).OrderBy(u => Dist(u.X, u.Z, ex, ez)).FirstOrDefault();
            if (foe != null)
            {
                foreach (var (dx, dz) in new[] { (3.0, 0.0), (-3.0, 0.0), (0.0, 3.0), (0.0, -3.0), (2.0, 2.0), (-2.0, -2.0) })
                    if (site.FloorAt(foe.X + dx, foe.Z + dz) && !_world.Generator.Caves.WallAt(foe.X + dx, foe.Z + dz, 0.5))
                    {
                        _world.TeleportPlayer(foe.X + dx, foe.Z + dz);
                        break;
                    }
                rig.SnapToTarget();
            }
            PressKey(Key.X);
            bool on = await WaitFor(() => _caveFirstPerson.Active && rig.FirstPerson, 3);
            // Look at the monster's body (forward = (-sin yaw, -cos yaw), pitch in degrees) until the crosshair is on it.
            for (int i = 0; foe != null && i < 25 && _world.Units.HoverEnemy?.Id != foe.Id; i++)
            {
                if (_session.Units.Get(foe.Id) is not { } f) break;
                double fx = f.X - p.WorldX, fz = f.Z - p.WorldZ, d = Math.Max(0.5, Math.Sqrt(fx * fx + fz * fz));
                float yaw = Mathf.Atan2((float)-fx, (float)-fz);
                float pitch = Mathf.RadToDeg(Mathf.Atan2(0.5f - CameraRig.EyeHeight, (float)d));
                rig.Look(Mathf.Wrap(yaw - rig.Yaw, -Mathf.Pi, Mathf.Pi), pitch - rig.LookPitch);
                await Wait(0.1);
            }
            await Frames(3);
            var model = p.GetNodeOrNull<Node3D>("Model");
            bool hidden = model != null && !model.Visible;
            bool cross = hud.CrosshairShown, ceiling = _caveView.Ceiling;
            float eye = rig.Camera.Position.Y - p.Elevation;
            await Shot(dir, "cave_first_person");
            GD.Print(Inv($"[auto] cavefp: first person {on}, eye height {eye:0.00} m, crosshair {cross}, ceiling {ceiling}, figure hidden {hidden} ok={on && Math.Abs(eye - CameraRig.EyeHeight) < 0.3f && cross && ceiling && hidden}"));

            // Combat through the crosshair.
            bool attacked = false, killed = false;
            if (foe != null)
            {
                if (_session.Inventory.Count("item.wood_club") == 0) _session.Inventory.Add("item.wood_club", 1);
                int hits0 = p.HitsSent;
                GD.Print($"[auto] cavefp: crosshair on the monster {_world.Units.HoverEnemy?.Id == foe.Id}");
                Click(GetViewport().GetVisibleRect().Size * 0.5f);
                attacked = await WaitFor(() => p.HitsSent > hits0 || p.AttackTargetId == foe.Id, 4);
                killed = await WaitFor(() =>
                {
                    var v = _authority.VitalsOf(NetConst.HostNetId);
                    v?.Set(Math.Max(v.Food, 80), Math.Max(v.Water, 80), 100);
                    return _session.Units.Get(foe.Id) == null;
                }, 25);
                await Shot(dir, "cave_first_person_fight");
            }
            GD.Print($"[auto] cavefp: click on the crosshair attacks the monster {attacked}, it fell {killed} (monsters awake {awake}) ok={foe != null && attacked && killed}");

            PressKey(Key.X);
            bool off = await WaitFor(() => !_caveFirstPerson.Active && !rig.FirstPerson, 3);
            await Frames(3);
            bool shown = model == null || model.Visible;
            GD.Print($"[auto] cavefp: X back to the normal camera {off}, figure shown {shown}, crosshair {hud.CrosshairShown} ok={off && shown && !hud.CrosshairShown}");
        }
        catch (Exception e)
        {
            GD.Print($"[auto] cavefp: failed {e.Message} ok=False");
        }
        finally
        {
            p.StopAttack();
            if (_world.Generator.Caves.InCave(p.WorldX, p.WorldZ)) _session.Actions.Send(new DebugCaveCommand(id, "teleport"));
            await Wait(0.4);
            _world.TeleportPlayer(homeX, homeZ);
            rig.SnapToTarget();
            await Frames(3);
            _caveFirstPerson.NoCapture = false;
            _authority.EnemyMode = mode0;
            bool back = !rig.FirstPerson && !hud.CompassHidden;
            GD.Print($"[auto] cavefp: outside again: normal camera, compass back ok={back}");
        }
        GD.Print("[auto] cavefp: done");
    }

    /// <summary>
    /// Tour step "stormramp": a thunderstorm (like an event) comes over 90 s: clouds first, then rain, the storm last;
    /// distant thunder rolls while it comes; it goes the same way. The ramp runs in real time; the step moves it on
    /// in 30-s steps (WorldClock.Advance on the frozen clock) and takes a screenshot at each.
    /// </summary>
    async Task TourStormRamp(string dir)
    {
        var clock = _session?.Clock;
        var rig = _world.Rig;
        if (clock == null || _dayNight == null)
        {
            GD.Print("[auto] stormramp: no clock ok=False");
            return;
        }
        try
        {
            SetTourTime(14.0, WeatherKind.Clear);
            rig.ZoomTo(40f, 42f);
            rig.SnapToTarget();
            await Wait(0.5);
            _session.Actions.Send(new DebugSeasonCommand("weather-ramp", Weather: WeatherKind.Storm));
            await Frames(2);
            var mixes = new System.Collections.Generic.List<WeatherMix>();
            var huds = new System.Collections.Generic.List<string>(); // 0.33: the clock text at each step
            for (int s = 0; s <= 90; s += 30)
            {
                if (s > 0) clock.Advance(30);
                _authority.BroadcastClock();
                _dayNight.Refresh();
                await Wait(0.7);
                var m = clock.Weather.Mix;
                mixes.Add(m);
                await Shot(dir, $"storm_ramp_{s:000}s");
                huds.Add(_hud.Clock.Text);
                GD.Print(Inv($"[auto] stormramp: {s,2} s clouds {m.Clouds:0.00} rain {m.Rain:0.00} storm {m.Storm:0.00} weather {WeatherSchedule.Name(clock.Weather.Current)} hud '{_hud.Clock.Text}'"));
            }
            // 0.33: the clock shows what is seen and the coming storm ("Bewölkt – Gewitter zieht auf"), "Gewitter" only at the end.
            bool hudOk = huds.Count == 4 && huds[0].Contains("Gewitter zieht auf") && huds[1].Contains("Bewölkt – Gewitter zieht auf")
                         && huds[2].Contains("– Gewitter zieht auf") && !huds[2].Contains("· Gewitter") && huds[3].EndsWith("· Gewitter");
            GD.Print($"[auto] stormramp: clock shows the weather as it looks: '{string.Join("' → '", huds)}' ok={hudOk}");
            bool staged = mixes[0].Storm == 0f && mixes[0].Clouds < 0.05f
                          && mixes[1].Clouds > 0.2f && mixes[1].Rain < 0.05f && mixes[1].Storm == 0f
                          && mixes[2].Rain > 0.3f && mixes[2].Storm < 0.35f
                          && mixes[3].Storm > 0.99f;
            GD.Print($"[auto] stormramp: comes gradually (clouds, rain, then storm) ok={staged}");

            // Distant thunder while the storm builds (no lightning yet).
            SetTourTime(14.0, WeatherKind.Clear);
            _session.Actions.Send(new DebugSeasonCommand("weather-ramp", Weather: WeatherKind.Storm));
            await Frames(2);
            clock.Advance(68);
            int rumbles0 = _seasonLook?.Rumbles ?? 0;
            float mid = clock.Weather.Mix.Storm;
            bool rumbled = await WaitFor(() => (_seasonLook?.Rumbles ?? 0) > rumbles0, 25);
            GD.Print(Inv($"[auto] stormramp: storm {mid:0.00} on its way: distant thunder {rumbled}, lightning from {GameAuthority.LightningFromStorm:0.0} ok={rumbled && mid > 0.04f && mid < GameAuthority.LightningFromStorm}"));

            // And it goes: the storm calms first, the clouds clear last.
            clock.Advance(30);
            _session.Actions.Send(new DebugSeasonCommand("weather-ramp", Weather: WeatherKind.Clear));
            await Frames(2);
            clock.Advance(45);
            var gone = clock.Weather.Mix;
            _dayNight.Refresh();
            await Wait(0.5);
            await Shot(dir, "storm_ramp_going_45s");
            GD.Print(Inv($"[auto] stormramp: 45 s after the end: storm {gone.Storm:0.00}, clouds {gone.Clouds:0.00} ok={gone.Storm < 0.2f && gone.Clouds > 0.5f}"));
            string goingHud = _hud.Clock.Text;
            GD.Print($"[auto] stormramp: clock while it goes: '{goingHud}' ok={goingHud.Contains("klart auf") && !goingHud.Contains("· Gewitter")}");
        }
        catch (Exception e)
        {
            GD.Print($"[auto] stormramp: failed {e.Message} ok=False");
        }
        finally
        {
            SetTourTime(10.0, WeatherKind.Clear);
        }
        GD.Print("[auto] stormramp: done");
    }

    /// <summary>
    /// Tour step "welldrink": a finished well near the hero; thirsty, a left click on it walks him there and he drinks
    /// (water rises over a few seconds, free: the water stock stays); the town centre refers to the well; without
    /// thirst the click opens the well's window without "Mitarbeiten".
    /// </summary>
    async Task TourWellDrink(string dir)
    {
        var p = _world.Player;
        var rig = _world.Rig;
        var def = BuildingDatabase.Get(VillageRules.Well);
        const int team = VillageRules.DefaultTeam;
        var me = NetConst.HostNetId;
        var tc = _session.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Construction == null);
        bool needs0 = _authority.NeedsEnabled;
        var notices = new System.Collections.Generic.List<string>();
        void OnNotice(GameEvent e)
        {
            if (e is NoticeEvent n) notices.Add(n.Text);
        }
        _session.Actions.EventReceived += OnNotice;
        try
        {
            if (def == null || tc == null)
            {
                GD.Print("[auto] welldrink: no well data or town centre ok=False");
                return;
            }
            _authority.NeedsEnabled = _session.NeedsEnabled = true;
            // The costs first: the placement check also asks whether the stock can pay.
            foreach (var c in def.Cost) _session.Actions.Send(new DebugGrantCommand(c.Item, c.Amount));
            await WaitFor(() => def.Cost.All(c => _session.Village.Count(team, c.Item) >= c.Amount), 3);
            var tf = tc.GetFootprint();
            var spot = OpenGround(def, tf.CenterX + 10, tf.Z1 + 10, 4, 120, noUnits: true)
                       ?? OpenGround(def, p.WorldX + 8, p.WorldZ + 8, 3, 150);
            if (spot == null) GD.Print($"[auto] welldrink: placement near the town centre: {_hud.Build.CheckPlacement(def, (int)tf.CenterX + 10, (int)tf.Z1 + 10, 0, true, 0) ?? "fine"}");
            if (spot == null)
            {
                GD.Print("[auto] welldrink: no free ground ok=False");
                return;
            }
            var (sx, sz) = spot.Value;
            _world.TeleportPlayer(sx, sz + 4);
            rig.SnapToTarget();
            await Frames(3);
            int cx = (int)Math.Floor(sx), cz = (int)Math.Floor(sz);
            _session.Actions.Send(new PlaceBuildingCommand(def.Id, cx, cz, 0));
            bool placed = await WaitFor(() => _session.Buildings.All.Any(b => b.Def == def.Id && b.X == cx && b.Z == cz), 4);
            var well = _session.Buildings.All.FirstOrDefault(b => b.Def == def.Id && b.X == cx && b.Z == cz);
            if (well == null)
            {
                GD.Print($"[auto] welldrink: well not placed ({string.Join("; ", notices)}) ok=False");
                return;
            }
            if (well.Construction != null) _authority.AddBuildWork(well.Id, 999);
            await WaitFor(() => _session.Buildings.Get(well.Id)?.Construction == null, 4);
            var wf = well.GetFootprint();
            _world.TeleportPlayer(wf.CenterX + 6, wf.CenterZ + 5);
            rig.ZoomTo(14f, 45f);
            rig.SnapToTarget();
            await Wait(0.6);
            int stock0 = _session.Village.Count(team, VillageRules.Water);
            _session.Actions.Send(new DebugVitalsCommand(_session.Vitals.Food, 25f));
            await WaitFor(() => _session.Vitals.Water < 30f, 3);
            await Frames(3);
            // A left click on the well.
            float ground = Mathf.Max(p.GroundAt(wf.CenterX, wf.CenterZ), 0f);
            var screen = rig.Camera.UnprojectPosition(new Vector3((float)(wf.CenterX - _world.OriginX), ground + 1.0f, (float)(wf.CenterZ - _world.OriginZ)));
            p.AimOverride = screen;
            await WaitFor(() => (p.HoverTitle ?? "").Contains("Brunnen"), 2); // the hover refreshes every 66 ms
            string hover = p.HoverTitle ?? "";
            Click(screen);
            p.AimOverride = null;
            bool drinking = await WaitFor(() => _authority.DrinkingAt(me) == well.Id, 10);
            await Wait(1.2);
            float mid = _session.Vitals.Water;
            bool gesture = p.WellDrinkId == well.Id && p.IsWorking && p.WorkLabel == PlayerCharacter.TextWellDrinking;
            await Shot(dir, "well_drink");
            bool full = await WaitFor(() => _authority.DrinkingAt(me) == 0, 12);
            await Frames(3);
            float end = _session.Vitals.Water;
            int stock1 = _session.Village.Count(team, VillageRules.Water);
            GD.Print(Inv($"[auto] welldrink: hover '{hover}', click -> drinking at the well {drinking}, gesture {gesture}, water 25 -> {mid:0} -> {end:0}, stock {stock0} -> {stock1} (free) ok={placed && hover.Contains("trinken") && drinking && gesture && mid > 26 && mid < 95 && full && end >= PlayerVitals.Max - 0.5f && stock1 >= stock0}"));

            // The town centre refers to the well now.
            notices.Clear();
            _world.TeleportPlayer(tf.CenterX, tf.Z1 + 1.2);
            await Wait(0.3);
            _session.Actions.Send(new DebugVitalsCommand(_session.Vitals.Food, 30f));
            await Frames(3);
            _session.Actions.Send(new TownDrinkCommand(tc.Id));
            await Frames(3);
            bool tcRefused = !_authority.IsDrinkingAtTownCentre(me) && notices.Contains(VillageRules.TextUseWell);
            GD.Print($"[auto] welldrink: town centre refers to the well {tcRefused} ok={tcRefused}");

            // Not thirsty: the click opens the well's window, without "Mitarbeiten".
            _session.Actions.Send(new DebugVitalsCommand(_session.Vitals.Food, PlayerVitals.Max));
            _world.TeleportPlayer(wf.CenterX + 4, wf.CenterZ + 3);
            rig.SnapToTarget();
            await Wait(0.4);
            p.StartUsing(_session.Buildings.Get(well.Id));
            bool window = await WaitFor(() => _hud.Storage.IsOpen, 8);
            await Frames(3);
            bool noWork = !_hud.Storage.Workplace.PressWork();
            await Shot(dir, "well_window");
            GD.Print($"[auto] welldrink: not thirsty: window opens {window}, no 'Mitarbeiten' {noWork} ok={window && noWork}");
            _hud.Storage.Close();
            _hud.Inventory.Close();
        }
        catch (Exception e)
        {
            GD.Print($"[auto] welldrink: failed {e.Message} ok=False");
        }
        finally
        {
            _session.Actions.EventReceived -= OnNotice;
            _authority.NeedsEnabled = _session.NeedsEnabled = needs0;
        }
        GD.Print("[auto] welldrink: done");
    }
}
