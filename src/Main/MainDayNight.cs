using System;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks;

// Day/night cycle and weather (roadmap stage 29): wiring in Main.
// Command line: --time=HH:MM sets the time of day when a world is loaded or created,
// --weather=clear|cloudy|fog|rain|storm forces a weather, --log-time prints "[mp] time:" lines
// whenever the authority sends the clock (also with --mp-test).
public partial class Main
{
    /// <summary>Fixed pleasant daytime of the main menu's demo world.</summary>
    readonly WorldClock _demoClock = new(DemoSeed, 10.0) { Frozen = true, WeatherOverride = WeatherKind.Clear };
    DayNightCycle _dayNight;

    /// <summary>Sun, sky, fog and rain follow the clock of the running world (or the menu's fixed clock).</summary>
    void BuildDayNight()
    {
        var env = GetNodeOrNull<WorldEnvironment>("Environment")?.Environment;
        _dayNight = new DayNightCycle { Name = "DayNight" };
        _dayNight.Init(_sun, env);
        _dayNight.Source = () => _session?.Clock ?? _demoClock;
        _dayNight.Focus = () => _world?.Rig != null ? (Vector3?)_world.Rig.Focus : null;
        _dayNight.CameraDistance = () => _world?.Rig?.Distance ?? 85f; // 0.16 grounding: shadow range
        _dayNight.Camera = () => GetViewport().GetCamera3D(); // 0.32: rain in front of the camera (also first person)
        AddChild(_dayNight);
        _dayNight.WeatherEnabled = GameSettings.Current.WeatherEffects;
        GameSettings.Changed += () => _dayNight.WeatherEnabled = GameSettings.Current.WeatherEffects;
    }

    /// <summary>
    /// The world owner's clock: saved time (or 08:00 of day 1), day length from balancing, the
    /// command line overrides. The automated tour runs at a fixed 10:00 with clear sky.
    /// </summary>
    void InitClock(GameAuthority authority, WorldSession session, SaveInfo save)
    {
        var clock = new WorldClock(save.Config.Seed, save.Meta.WorldHours ?? WorldClock.StartHour, Balancing.Current.DayMinutes);
        if (_args.Has("shots"))
        {
            clock.SetHourOfDay(10.0);
            clock.Frozen = true;
            clock.WeatherOverride = WeatherKind.Clear;
        }
        if (WorldClock.ParseClock(_args.Get("time")) is { } hour) clock.SetHourOfDay(hour);
        if (WeatherSchedule.Parse(_args.Get("weather")) is { } weather) clock.WeatherOverride = weather;
        authority.Clock = clock;
        session.Clock = clock;
        if (_args.Has("log-time") || _args.Has("mp-test")) authority.ClockSynced += c => GD.Print(ClockLine(c, session.Changes.Now));
#if !GW_PLAYER
        if (_args.Has("log-time") && !_args.Has("mp-test")) ServerWatchWeatherRamp(authority, clock); // 0.33: the dedicated server logs storm ramps too (TourHealth.cs)
#endif
        GD.Print($"[game] world time: {clock.Text} (day = {clock.DayMinutes:0.#} min)");
    }

    /// <summary>"[mp] time: day=1 08:30 weather=Klar h=8.5000 now=123.4 rate=0.016667" (tools/mp_test.ps1).</summary>
    static string ClockLine(WorldClock c, double now) => c == null ? "[mp] time: none"
        : FormattableString.Invariant($"[mp] time: day={c.Day} {c.ClockText} weather={WeatherSchedule.Name(c.Weather.To)} h={c.TotalHours:0.0000} now={now:0.00} rate={c.HoursPerSecond:0.000000} slot={WeatherSchedule.SlotAt(c.TotalHours)} season={SeasonRules.Key(c.Season)} days={c.SeasonDays} forecast={Forecasts.Line(c.Forecast)} forced={(c.WeatherOverride is { } f ? Forecasts.Line(f) : "-")} shown={Forecasts.Line(c.Weather.Shown)} ramp={c.RampProgress:0.00}"); // 0.19: season, forecast; 0.33: forced weather, what is seen, event ramp

    /// <summary>Tests: sets the time of day and a fixed weather, stops the clock and applies the look at once.</summary>
    void SetTourTime(double hour, WeatherKind weather = WeatherKind.Clear)
    {
        var clock = _session?.Clock;
        if (clock == null) return;
        clock.SetHourOfDay(hour);
        clock.Frozen = true;
        clock.WeatherOverride = weather;
        _authority?.BroadcastClock();
        _dayNight?.Refresh();
    }
}
