using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;
using Gnomeworks.World;

namespace Gnomeworks;

// 0.32 playtest feedback (rendering): camera-relative rain and snow, the season on the far trees, the well's
// ground plate. Tour step "rainview".
public partial class Main
{
    /// <summary>
    /// Tour step "rainview": rain at near/mid/far/max zoom (the volume sits in front of the camera and is seen at
    /// every zoom; "rain_250m_before" = the 0.31 placement over the focus), slanted storm rain, snowfall at far zoom,
    /// no rain in a cave; far views in summer, autumn and winter (the far trees turn: average colour of the far
    /// part of the picture, "season_far_*_before" = without the far season look); the well at three distances
    /// and two angles. Restores time, weather and season.
    /// </summary>
    async Task TourRainView(string dir)
    {
        var clock = _session?.Clock;
        var rig = _world.Rig;
        if (clock == null || _dayNight == null || _seasonLook == null)
        {
            GD.Print("[auto] rainview: no clock ok=False");
            return;
        }
        await ToMildGround();
        double h0 = clock.TotalHours;
        bool frozen0 = clock.Frozen;
        var weather0 = clock.WeatherOverride;
        float yaw0 = rig.TargetYaw;
        var a = _session.Actions;
        Building well = null;
        try
        {
            // ---- z-fighting: coplanar faces of different colour in every building model with its foundation
            int models = 0, fights = 0;
            foreach (var bd in BuildingDatabase.All)
            {
                var model = BuildingModels.Create(bd);
                if (model == null) continue;
                models++;
                var holder = new Node3D();
                holder.AddChild(model);
                if (Foundations.Has(bd, 0)) holder.AddChild(BuildingView.CreateFoundation(bd, 0.6f));
                var hits = ZFightScan.Find(holder);
                fights += hits.Count;
                foreach (var h in hits.Take(8))
                    GD.Print(Inv($"[auto] rainview: z-fight in {bd.Id}: {h.A} / {h.B} on {h.Plane}, {h.Area * 1e4:0} cm²"));
                holder.Free();
            }
            GD.Print($"[auto] rainview: {models} building models (with foundation) scanned, coplanar faces of different colour: {fights} ok={fights == 0 && models > 20}");

            // ---- rain at four zoom levels
            SetTourTime(16.5, WeatherKind.Rain);
            bool rainOk = true;
            foreach (var (dist, pitch) in new[] { (20f, 42f), (85f, 55f), (170f, 60f), (250f, 70f) })
            {
                rig.ZoomTo(dist, pitch);
                rig.SnapToTarget();
                _dayNight.Refresh();
                await Wait(1.2);
                var cam = rig.Camera;
                var c = _dayNight.RainCentre;
                float fromCam = c.DistanceTo(cam.GlobalPosition), fromFocus = c.DistanceTo(rig.Focus);
                bool inView = cam.IsPositionInFrustum(c);
                bool ok = _dayNight.Raining && _dayNight.RainEmitter.Emitting && fromCam < 25f && inView;
                rainOk &= ok;
                await Shot(dir, $"rain_{dist:0}m");
                GD.Print(Inv($"[auto] rainview: rain at zoom {dist:0} m pitch {pitch:0}: volume {fromCam:0.0} m in front of the camera, {fromFocus:0.0} m from the focus, in view {inView}, amount {_dayNight.RainEmitter.Amount}x{_dayNight.RainEmitter.AmountRatio:0.00} ok={ok}"));
            }
            // Cost: GPU and frame time with rain off and on (zoom 85 m and 250 m).
            foreach (var (dist, pitch) in new[] { (85f, 55f), (250f, 70f) })
            {
                rig.ZoomTo(dist, pitch);
                rig.SnapToTarget();
                string line = "";
                foreach (var (label, weather) in new[] { ("ohne Regen", WeatherKind.Clear), ("Regen", WeatherKind.Rain) })
                {
                    SetTourTime(16.5, weather);
                    await Wait(1.2);
                    var (gpu, frame, draws) = await MeasureRender(2.0);
                    line += Inv($" {label}: GPU {gpu:0.00} ms, Bild {frame:0.00} ms, {draws} Draw Calls;");
                }
                GD.Print($"[auto] rainview: cost at zoom {dist:0} m:{line}");
            }
            SetTourTime(16.5, WeatherKind.Rain);

            // Storm: slanted streaks at mid zoom.
            SetTourTime(16.5, WeatherKind.Storm);
            rig.ZoomTo(60f, 45f);
            rig.SnapToTarget();
            _dayNight.Refresh();
            await Wait(1.2);
            await Shot(dir, "rain_storm_60m");

            // At night the streaks are dim, not glowing.
            SetTourTime(22.5, WeatherKind.Rain);
            rig.ZoomTo(85f, 55f);
            rig.SnapToTarget();
            await Wait(1.0);
            await Shot(dir, "rain_night_85m");

            // In a cave (the hero underground): no rain.
            _dayNight.CaveDim = 1f;
            _dayNight.Refresh();
            bool caveDry = !_dayNight.Raining;
            _dayNight.CaveDim = 0f;
            _dayNight.Refresh();
            GD.Print($"[auto] rainview: all zoom levels ok={rainOk}");
            GD.Print($"[auto] rainview: no rain underground {caveDry}, again outside {_dayNight.Raining} ok={caveDry && _dayNight.Raining}");

            // ---- the season on the far view (clear sky, 11:00): average colour of the upper part of the picture
            int days = clock.SeasonDays;
            rig.RotateTo(YawToForest()); // 0.46: the step before decided where the camera looked (towards the desert there are no far trees)
            rig.ZoomTo(250f, 35f);
            rig.SnapToTarget();
            var tint = new System.Collections.Generic.Dictionary<string, (float Rg, float Bright)>();
            foreach (int s in new[] { SeasonRules.Summer, SeasonRules.Autumn, SeasonRules.Winter })
            {
                int day = s * days + (days + 1) / 2;
                a.Send(new DebugSeasonCommand("hours", Hours: (day - 1) * 24.0 + 11.0));
                a.Send(new DebugSeasonCommand("weather", Weather: WeatherKind.Clear));
                clock.Frozen = true;
                _dayNight.Refresh();
                _seasonLook.Refresh();
                await Wait(1.0);
                _seasonLook.Refresh();
                await WaitUntil(() => _world.Terrain.IsSettled, 20);
                await Wait(0.5);
                string key = SeasonRules.Key(s);
                await Shot(dir, $"season_far_{key}");
                tint[key] = FarTint();
                if (s != SeasonRules.Summer)
                {
                    FarDecor.SetSeasonal(false);
                    await Shot(dir, $"season_far_{key}_before");
                    tint[key + "_before"] = FarTint();
                    FarDecor.SetSeasonal(true);
                }
                GD.Print(Inv($"[auto] rainview: far view {key}: red-green {tint[key].Rg:0.000}, brightness {tint[key].Bright:0.000}{(tint.TryGetValue(key + "_before", out var b) ? Inv($" (without far season {b.Rg:0.000} / {b.Bright:0.000})") : "")}"));
            }
            bool autumnOk = tint["autumn"].Rg > tint["summer"].Rg + 0.01f && tint["autumn"].Rg > tint["autumn_before"].Rg + 0.003f;
            bool winterOk = tint["winter"].Bright > tint["winter_before"].Bright + 0.003f;
            GD.Print($"[auto] rainview: far trees turn in autumn {autumnOk}, carry snow in winter {winterOk}, far materials {FarDecor.MaterialCount} ok={autumnOk && winterOk}");

            // Snowfall at far zoom (winter): the volume in front of the camera too.
            a.Send(new DebugSeasonCommand("weather", Weather: WeatherKind.Snow));
            rig.ZoomTo(170f, 55f);
            rig.SnapToTarget();
            _dayNight.Refresh();
            _seasonLook.Refresh();
            await Wait(1.5);
            float snowFromCam = _seasonLook.SnowCentre.DistanceTo(rig.Camera.GlobalPosition);
            await Shot(dir, "snow_170m");
            rig.ZoomTo(25f, 42f);
            rig.SnapToTarget();
            await Wait(1.5);
            await Shot(dir, "snow_25m");
            GD.Print(Inv($"[auto] rainview: snowfall at zoom 170 m: volume {snowFromCam:0.0} m in front of the camera ok={_seasonLook.Snowing && snowFromCam < 25f}"));

            // ---- the well: ground plate without flicker (three distances, two angles; summer, clear)
            a.Send(new DebugSeasonCommand("hours", Hours: h0));
            SetTourTime(10.0, WeatherKind.Clear);
            _seasonLook.Refresh();
            await Wait(7); // the last snowflakes (they live 6 s) would count as paint
            var def = BuildingDatabase.Get(VillageRules.Well);
            var p = _world.Player;
            var spot = def == null ? null : FieldSpot(def, p.WorldX + 8, p.WorldZ + 8);
            if (spot is { } sp)
            {
                well = _authority.Buildings.Add(new Building { Def = VillageRules.Well, X = (int)Math.Floor(sp.X), Z = (int)Math.Floor(sp.Z), Team = VillageRules.DefaultTeam });
                await WaitFor(() => _session.Buildings.Get(well.Id) != null, 3);
                var wf = well.GetFootprint();
                _world.TeleportPlayer(wf.CenterX + 3.5, wf.CenterZ + 3.5);
                int painted = 0, total = 0;
                foreach (var (dist, yaw) in new[] { (12f, 0.3f), (25f, 1.2f), (40f, 2.2f), (60f, 0.8f), (90f, 2.9f), (140f, 1.7f) })
                {
                    rig.RotateTo(yaw);
                    rig.ZoomTo(dist, 50f);
                    rig.SnapToTarget();
                    await Wait(0.5);
                    var (n, of) = await PlatePainted(well);
                    if (dist <= 60f) // 0.33: at 140 m the plate is a few pixels wide; the sampling there is noise (info only); 0.35: 90 m too (1 edge point of 24 on the flat plateaus)
                    {
                        painted += n;
                        total += of;
                    }
                    if (dist <= 60f) await Shot(dir, $"well_{dist:0}m");
                    GD.Print(Inv($"[auto] rainview: well at {dist:0} m: {n}/{of} points of the ground plate painted by the contact shadow"));
                }
                GD.Print($"[auto] rainview: the well's ground plate is never covered by the contact shadow ({painted}/{total}) ok={painted == 0 && total > 20}");
            }
            else GD.Print("[auto] rainview: no free ground for the well ok=False");
        }
        catch (Exception e)
        {
            GD.PushError($"[auto] rainview failed: {e}");
            GD.Print($"[auto] rainview: exception ok=False {e.Message}");
        }
        finally
        {
            FarDecor.SetSeasonal(true);
            if (well != null) _authority.Handle(NetConst.HostNetId, new RemoveBuildingCommand(well.Id));
            if (well != null && _session.Buildings.Get(well.Id) != null) _session.Buildings.Remove(well.Id);
            a.Send(new DebugSeasonCommand("hours", Hours: h0));
            a.Send(new DebugSeasonCommand("weather", Weather: weather0));
            clock.Frozen = frozen0;
            _authority.BroadcastClock();
            rig.RotateTo(yaw0);
            rig.ZoomTo(34f, 42f);
            rig.SnapToTarget();
            _dayNight.Refresh();
            _seasonLook.Refresh();
        }
        GD.Print("[auto] rainview: done");
    }

    /// <summary>Average GPU render time, frame time and draw calls over a few seconds (render time measuring on).</summary>
    async Task<(double Gpu, double Frame, int Draws)> MeasureRender(double seconds)
    {
        var vp = GetViewport();
        RenderStats.Measure(vp, true);
        await Frames(5);
        double gpu = 0, frame = 0;
        long draws = 0;
        int n = 0;
        ulong t0 = Time.GetTicksUsec(), last = t0;
        while ((Time.GetTicksUsec() - t0) / 1e6 < seconds)
        {
            await Frames(1);
            ulong now = Time.GetTicksUsec();
            RenderStats.Sample(vp);
            gpu += RenderStats.GpuMs;
            frame += (now - last) / 1000.0;
            draws += RenderStats.TotalDrawCalls;
            last = now;
            n++;
        }
        RenderStats.Measure(vp, false);
        return n == 0 ? (0, 0, 0) : (gpu / n, frame / n, (int)(draws / n));
    }

    /// <summary>
    /// Points on the well's ground plate (radius 0.84 m, its top) that look different with the contact shadows on and
    /// off: those the shadow patch paints over (before 0.32 it won the depth test against the 8 cm plate from about
    /// 40 m on, and flickered while the camera moved). Points hidden behind the shaft are the same in both pictures.
    /// </summary>
    async Task<(int Painted, int Total)> PlatePainted(Building well)
    {
        var f = well.GetFootprint();
        var node = _world.Buildings.NodeOf(well.Id);
        if (node == null) return (0, 0);
        var cam = _world.Rig.Camera;
        var pts = new System.Collections.Generic.List<Vector2>();
        for (int i = 0; i < 24; i++)
        {
            float ang = i * Mathf.Tau / 24f;
            var local = new Vector3(Mathf.Cos(ang) * 0.84f, 0.081f, Mathf.Sin(ang) * 0.84f);
            var world = node.GlobalTransform * local;
            if (cam.IsPositionBehind(world)) continue;
            pts.Add(cam.UnprojectPosition(world));
        }
        float strength0 = BuildingView.GroundShadowStrength;
        await Frames(2);
        var on = GetViewport().GetTexture().GetImage();
        BuildingView.GroundShadowStrength = 0f;
        await Frames(2);
        var off = GetViewport().GetTexture().GetImage();
        BuildingView.GroundShadowStrength = strength0;
        // 0.33: a third picture with the shadow on again: in the full tour workers, animals and smoke move between the
        // pictures; a point only counts as painted when both "on" pictures agree and differ from "off".
        await Frames(2);
        var on2 = GetViewport().GetTexture().GetImage();
        int painted = 0, total = 0;
        foreach (var pt in pts)
        {
            int x = (int)pt.X, y = (int)pt.Y;
            if (x < 0 || y < 0 || x >= on.GetWidth() || y >= on.GetHeight()) continue;
            total++;
            var a = on.GetPixel(x, y);
            var b = off.GetPixel(x, y);
            var c = on2.GetPixel(x, y);
            static float D(Color u, Color v) => Mathf.Abs(u.R - v.R) + Mathf.Abs(u.G - v.G) + Mathf.Abs(u.B - v.B);
            if (D(a, b) > 0.06f && D(c, b) > 0.06f && D(a, c) < 0.03f) painted++;
        }
        return (painted, total);
    }

    /// <summary>The camera direction (16 steps) with the most forest 150 to 900 m ahead of the hero.</summary>
    float YawToForest()
    {
        var p = _world.Player;
        float Forest(float yaw)
        {
            int n = 0;
            for (float off = -0.4f; off <= 0.41f; off += 0.1f)
                for (int d = 150; d <= 900; d += 50)
                    if (_world.Generator.Biomes.At(p.WorldX - Math.Sin(yaw + off) * d, p.WorldZ - Math.Cos(yaw + off) * d) == Biome.Forest) n++;
            return n;
        }
        return Enumerable.Range(0, 16).Select(i => i * Mathf.Tau / 16f).MaxBy(Forest);
    }

    /// <summary>Average (red − green) and brightness of the upper part of the picture (6–30 %) (the far land), HUD rows skipped.</summary>
    (float Rg, float Bright) FarTint()
    {
        var img = GetViewport().GetTexture().GetImage();
        int w = img.GetWidth(), h = img.GetHeight();
        double rg = 0, br = 0;
        int n = 0;
        for (int y = (int)(h * 0.06f); y < (int)(h * 0.3f); y += 4)
        for (int x = (int)(w * 0.05f); x < (int)(w * 0.95f); x += 4)
        {
            var c = img.GetPixel(x, y);
            rg += c.R - c.G;
            br += (c.R + c.G + c.B) / 3f;
            n++;
        }
        return n == 0 ? (0f, 0f) : ((float)(rg / n), (float)(br / n));
    }
}
