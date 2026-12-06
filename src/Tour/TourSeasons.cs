using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox;

// 0.19 seasons and weather level 2 (roadmap stage 50): tour step "seasons", multiplayer step "seasons".
public partial class Main
{
    /// <summary>
    /// Single-player tour step (--shots): jumps through the four seasons with DebugSeasonCommand (the middle day
    /// of each season at 11:00, winter with snowfall) and takes "season_spring", "season_summer", "season_autumn",
    /// "season_winter". Checks per season the HUD (season and tooltip, forecast line), the look (tint, snow on the
    /// ground, roof snow in winter), the day length and the growth of a field over a few seconds (none in winter).
    /// Then a debug lightning strike damages a tree. Prints "[auto] seasons: …" lines and restores time and weather.
    /// </summary>
    async Task TourSeasons(string dir)
    {
        var clock = _session?.Clock;
        if (clock == null || _authority == null || _seasonLook == null)
        {
            GD.Print("[auto] seasons: no clock ok=False");
            return;
        }
        double h0 = clock.TotalHours;
        bool frozen0 = clock.Frozen;
        var weather0 = clock.WeatherOverride;
        Building field = null;
        var a = _session.Actions;
        bool lore0 = LocalKnowsForecast; // 0.34: the forecast line needs "Wetterkunde" (TourResearchPerks.cs)
        try
        {
            await SetPerkForTest(ResearchPerks.WeatherLore, true);
            var p = _world.Player;
            // A field without a worker next to the hero: it grows by time only (sown 10 s ago).
            var fieldDef = BuildingDatabase.Get(FoodRules.Field);
            if (FieldSpot(fieldDef, p.WorldX + 6, p.WorldZ + 6) is { } spot)
            {
                field = _authority.Buildings.Add(new Building
                {
                    Def = FoodRules.Field, X = (int)Math.Floor(spot.X), Z = (int)Math.Floor(spot.Z), Team = VillageRules.DefaultTeam,
                    Food = new FoodState { Sown = _session.Changes.Now - 10 },
                });
                var ff = field.GetFootprint();
                _world.TeleportPlayer(ff.X0 - 3, ff.CenterZ + 3);
            }
            _world.Rig.ZoomTo(34f, 42f);
            await Wait(1.0);

            int days = clock.SeasonDays;
            bool allOk = true;
            for (int s = 0; s < 4; s++)
            {
                // Middle day of the season in the first year, 11:00; winter with snowfall.
                int day = s * days + (days + 1) / 2;
                var w = s == SeasonRules.Winter ? WeatherKind.Snow : WeatherKind.Clear;
                a.Send(new DebugSeasonCommand("hours", Hours: (day - 1) * 24.0 + 11.0));
                a.Send(new DebugSeasonCommand("weather", Weather: w));
                clock.Frozen = true;
                _dayNight?.Refresh();
                _seasonLook.Refresh();
                await Wait(0.6);
                _seasonLook.Refresh(); // the clock display and the snow settle at once
                await Wait(0.6);
                string key = SeasonRules.Key(s);
                await Shot(dir, "season_" + key);

                // Field growth over ~3 s (the growth seconds = now - Sown).
                double g0 = field?.Food != null ? _session.Changes.Now - field.Food.Sown : 0;
                double t0 = _session.Changes.Now;
                await Wait(3.2);
                double grew = field?.Food != null ? _session.Changes.Now - field.Food.Sown - g0 : 0;
                double elapsed = _session.Changes.Now - t0;
                double rate = elapsed > 0 ? grew / elapsed : 0;
                double want = SeasonRules.CropGrowth(s);
                // The authority moves the growth once a second: allow one tick of rounding.
                bool growthOk = field != null && Math.Abs(grew - want * elapsed) < 1.1 && (s != SeasonRules.Winter || FoodRules.FieldStage(field.Food, _session.Changes.Now) == 1);

                var g = _seasonLook.Ground;
                var l = _seasonLook.Leaf;
                bool lookOk = s switch
                {
                    SeasonRules.Winter => g.W > 0.8f && _seasonLook.Snowing && (_world.Buildings.GetChildCount() == 0 || _seasonLook.RoofOverlays > 0),
                    SeasonRules.Autumn => g.W < 0.01f && l.X > 1.6f,
                    _ => g.W < 0.01f,
                };
                bool hudOk = _hud.Clock.SeasonText.Contains(SeasonRules.Name(s)) && _hud.Clock.SeasonTooltip.StartsWith(SeasonRules.Name(s))
                             && _hud.Clock.ForecastText.StartsWith("Vorhersage: morgen ") && clock.Season == s;
                double light = clock.DaylightHours;
                bool lightOk = s switch { SeasonRules.Summer => light > 14, SeasonRules.Winter => light < 10, _ => light > 10.5 && light < 13.5 };
                bool ok = growthOk && lookOk && hudOk && lightOk;
                allOk &= ok;
                GD.Print(Inv($"[auto] seasons: {key} day={clock.Day} hud='{_hud.Clock.Text} {_hud.Clock.SeasonText}' '{_hud.Clock.ForecastText}' daylight={light:0.0}h ground=({g.X:0.00},{g.Y:0.00},{g.Z:0.00}) snow={g.W:0.00} leaf=({l.X:0.00},{l.Y:0.00},{l.Z:0.00})x{_seasonLook.LeafShiftNow:0.00} snowing={_seasonLook.Snowing} roofs={_seasonLook.RoofOverlays} field grew {grew:0.00} s in {elapsed:0.00} s (x{rate:0.00}, want x{want:0.00}) ok={ok}"));
            }

            // Winter: no growth at all, the field's stage stays (the check above), the event conditions see the real season.
            var ctx = _authority.EventContextFor(VillageRules.DefaultTeam);
            GD.Print(Inv($"[auto] seasons: events see season {SeasonRules.Key(ctx.Season)} weather {ctx.Weather} ok={ctx.Season == SeasonRules.Winter && ctx.Weather == WeatherKind.Snow}"));

            // Thunderstorm: a debug lightning strike near the hero damages a tree (and every game sees the flash).
            a.Send(new DebugSeasonCommand("weather", Weather: WeatherKind.Storm));
            _dayNight?.Refresh();
            LightningEvent seen = null;
            void OnSeen(LightningEvent e) => seen = e;
            LightningSeen += OnSeen;
            ResourceId? hit = null;
            bool felled = false;
            Action<double, double, ResourceId?, bool> onStrike = (x, z, tree, f) => { hit = tree; felled = f; };
            _authority.LightningStruck += onStrike;
            double before = -1, after = -1;
            a.Send(new DebugSeasonCommand("lightning", Value: 150)); // wide: earlier tour steps clear the trees around the village
            await WaitFor(() => seen != null, 3);
            if (hit is { } id && _authority.Nodes.TryGet(id, out var facts))
            {
                before = facts.MaxUnits;
                after = _session.Changes.UnitsLeft(id, facts.MaxUnits, facts.RegenPerHour);
            }
            await Wait(0.3);
            await Shot(dir, "season_storm");
            _authority.LightningStruck -= onStrike;
            LightningSeen -= OnSeen;
            GD.Print(Inv($"[auto] seasons: lightning tree={(hit?.ToString() ?? "-")} units {before:0.#}->{after:0.#} felled={felled} flash={seen != null} ok={hit != null && after < before && seen != null}"));
            GD.Print($"[auto] seasons: all four seasons ok={allOk}");
        }
        catch (Exception e)
        {
            GD.PushError($"[auto] seasons failed: {e}");
            GD.Print($"[auto] seasons: exception ok=False {e.Message}");
        }
        finally
        {
            if (field != null) _authority.Handle(NetConst.HostNetId, new RemoveBuildingCommand(field.Id));
            if (field != null && _session.Buildings.Get(field.Id) != null) _session.Buildings.Remove(field.Id);
            if (!lore0) a.Send(new DebugTechCommand(ResearchPerks.WeatherLore, false)); // 0.34
            a.Send(new DebugSeasonCommand("hours", Hours: h0));
            a.Send(new DebugSeasonCommand("weather", Weather: weather0));
            clock.Frozen = frozen0;
            _authority.BroadcastClock();
            _dayNight?.Refresh();
            _seasonLook.Refresh();
        }
    }

    /// <summary>Dry, flat ground near (x, z) at least 4 m away from every building (no placement rules: the field is a test prop).</summary>
    (double X, double Z)? FieldSpot(BuildingDef def, double x, double z)
    {
        var gen = _world.Generator;
        for (double r = 0; r <= 60; r += 3)
        {
            int n = r == 0 ? 1 : Math.Max(6, (int)(2 * Math.PI * r / 3));
            for (int i = 0; i < n; i++)
            {
                double a = 2 * Math.PI * i / n;
                int cx = (int)Math.Floor(x + r * Math.Cos(a)), cz = (int)Math.Floor(z + r * Math.Sin(a));
                var f = Footprint.Of(def, cx, cz, 0);
                if (_session.Buildings.All.Any(b => b.GetFootprint().DistanceTo(f.CenterX, f.CenterZ) < 4 + Math.Max(f.W, f.D))) continue;
                float h0 = gen.Height(f.X0, f.Z0), h1 = gen.Height(f.X0 + f.W, f.Z0 + f.D);
                if (h0 < 1f || h1 < 1f || Math.Abs(h0 - h1) > 1f) continue;
                return (cx, cz);
            }
        }
        return null;
    }

    // ---------------------------------------------------------------- multiplayer

    /// <summary>
    /// Multiplayer step "seasons" (roles a/walk): jumps to winter with snowfall (debug), waits until the own clock shows
    /// it, lets lightning strike near the hero, then restores the time. Prints "[mp] seasons: …" lines; the authority
    /// logs "[seasons] debug …", every other game "[mp] season~ …" (MpWatchSeasons).
    /// </summary>
    async Task MpSeasons()
    {
        var clock = _session.Clock;
        var a = _session.Actions;
        double h0 = clock.TotalHours, rate = clock.HoursPerSecond;
        int season0 = clock.Season;
        ulong t0 = Time.GetTicksMsec();
        GD.Print(SeasonLine("[mp] seasons: before", clock));
        bool lore0 = LocalKnowsForecast; // 0.34: the forecast line needs "Wetterkunde" (TourResearchPerks.cs)
        await SetPerkForTest(ResearchPerks.WeatherLore, true);
        if (!InGame) return;
        a.Send(new DebugSeasonCommand("season", Season: SeasonRules.Winter));
        a.Send(new DebugSeasonCommand("weather", Weather: WeatherKind.Snow));
        bool winter = await WaitFor(() => !InGame || (clock.Season == SeasonRules.Winter && clock.WeatherOverride == WeatherKind.Snow), 10);
        if (!InGame) return;
        await Wait(1.0); // the HUD follows a few times a second
        bool hud = _hud.Clock.SeasonText.Contains("Winter") && _hud.Clock.ForecastText.StartsWith("Vorhersage: morgen ");
        GD.Print($"{SeasonLine("[mp] seasons: winter", clock)} hud='{_hud.Clock.SeasonText}' '{_hud.Clock.ForecastText}' ok={winter && hud}");
        if (!lore0) a.Send(new DebugTechCommand(ResearchPerks.WeatherLore, false)); // 0.34

        LightningEvent seen = null;
        void OnSeen(LightningEvent e) => seen = e;
        LightningSeen += OnSeen;
        a.Send(new DebugSeasonCommand("lightning", Value: 150)); // wide: earlier tour steps clear the trees around the village
        bool flash = await WaitFor(() => !InGame || seen != null, 6);
        LightningSeen -= OnSeen;
        if (!InGame) return;
        GD.Print(Inv($"[mp] seasons: lightning at ({seen?.X ?? 0:0.0}, {seen?.Z ?? 0:0.0}) ok={flash && seen != null}"));

        double back = h0 + (Time.GetTicksMsec() - t0) / 1000.0 * rate;
        a.Send(new DebugSeasonCommand("weather", Weather: null));
        a.Send(new DebugSeasonCommand("hours", Hours: back));
        bool restored = await WaitFor(() => !InGame || (clock.Season == season0 && clock.WeatherOverride == null && Math.Abs(clock.TotalHours - back) < 1), 10);
        if (!InGame) return;
        GD.Print($"{SeasonLine("[mp] seasons: restored", clock)} ok={restored}");
        await MpStormRamp();
    }

    /// <summary>
    /// 0.31 MP: a storm comes gradually ("weather-ramp", like an event): from clear weather the client's clock ramps over
    /// <see cref="WorldClock.RampDuration"/> s, clouds first, the storm itself hardly after 6 s. Prints "[mp] seasons:
    /// storm ramp …"; every role logs the ramp and its mix after 5 s ("[mp] weather-ramp~/@5", MpWatchSeasons), which
    /// mp_test.ps1 compares. Ends with the instant weather of the schedule again.
    /// </summary>
    async Task MpStormRamp()
    {
        var clock = _session.Clock;
        var a = _session.Actions;
        a.Send(new DebugSeasonCommand("weather", Weather: WeatherKind.Clear));
        await WaitFor(() => !InGame || (clock.WeatherOverride == WeatherKind.Clear && clock.RampFrom == null), 8);
        await Wait(0.5);
        if (!InGame) return;
        a.Send(new DebugSeasonCommand("weather-ramp", Weather: WeatherKind.Storm));
        bool ramp = await WaitFor(() => !InGame || (clock.WeatherOverride == WeatherKind.Storm && clock.RampFrom != null), 8);
        if (!InGame) return;
        var m1 = clock.Weather.Mix;
        double s1 = clock.RampSeconds;
        await Wait(6);
        if (!InGame) return;
        var m2 = clock.Weather.Mix;
        double s2 = clock.RampSeconds;
        bool gradual = ramp && m1.Storm < 0.05f && m2.Storm < 0.2f && m2.Clouds > m1.Clouds && s2 - s1 is > 4 and < 9;
        GD.Print(Inv($"[mp] seasons: storm ramp: from={clock.RampFrom} seconds={s1:0.0}->{s2:0.0}/{WorldClock.RampDuration:0} clouds {m1.Clouds:0.00}->{m2.Clouds:0.00} storm {m1.Storm:0.00}->{m2.Storm:0.00} ok={gradual}"));
        // 0.33: the clock shows what is seen (no thunderstorm yet) and that one is coming.
        string hud = _hud?.Clock?.Text ?? "";
        bool hudOk = hud.Contains("Gewitter zieht auf") && !hud.EndsWith("· Gewitter") && clock.Weather.Shown != WeatherKind.Storm;
        GD.Print(Inv($"[mp] seasons: storm ramp hud: '{hud}' shown={Forecasts.Line(clock.Weather.Shown)} target={Forecasts.Line(clock.Weather.To)} ok={hudOk}"));
        a.Send(new DebugSeasonCommand("weather", Weather: null));
        await WaitFor(() => !InGame || (clock.WeatherOverride == null && clock.RampFrom == null), 8);
    }

    /// <summary>Every multiplayer role: the season with the snapshot ("[mp] season= …"), changes of season or forced weather ("[mp] season~ …") and lightning ("[mp] lightning~ …").</summary>
    async void MpWatchSeasons()
    {
        var clock = _session?.Clock;
        if (clock == null) return;
        GD.Print(SeasonLine("[mp] season=", clock));
        LightningSeen += e => GD.Print(Inv($"[mp] lightning~ at ({e.X:0.0}, {e.Z:0.0})"));
        string last = $"{clock.Season}|{clock.WeatherOverride}";
        bool rampSeen = false, rampMid = false;
        while (InGame && _session?.Clock == clock)
        {
            await Wait(0.25);
            // 0.31: a gradual weather change (event, "weather-ramp"): its start and the mix after 5 s.
            if (clock.RampFrom is { } from)
            {
                if (!rampSeen) GD.Print(Inv($"[mp] weather-ramp~ from={from} to={clock.WeatherOverride?.ToString() ?? "schedule"} seconds={clock.RampSeconds:0.0}"));
                rampSeen = true;
                if (!rampMid && clock.RampSeconds >= 5)
                {
                    var m = clock.Weather.Mix;
                    GD.Print(Inv($"[mp] weather-ramp@5 to={clock.WeatherOverride?.ToString() ?? "schedule"} seconds={clock.RampSeconds:0.00} clouds={m.Clouds:0.000} storm={m.Storm:0.000} shown={Forecasts.Line(clock.Weather.Shown)}"));
                    rampMid = true;
                }
            }
            else rampSeen = rampMid = false;
            string now = $"{clock.Season}|{clock.WeatherOverride}";
            if (now == last) continue;
            last = now;
            GD.Print($"{SeasonLine("[mp] season~", clock)} forced={(clock.WeatherOverride is { } w ? Forecasts.Line(w) : "-")}");
        }
    }
}
