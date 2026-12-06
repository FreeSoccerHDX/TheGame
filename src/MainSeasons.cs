using System;
using System.Globalization;
using Godot;
using ModularSandbox.Core;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.World;

namespace ModularSandbox;

// 0.19 seasons and weather level 2 in the game flow (roadmap stage 50): the authority side gets the world's
// season length (world_config.json "seasonDays", 3 for older worlds; --season-days=N overrides) and the climate
// zones of the generator; every game shows the season look (SeasonLook: tints, snow, snowfall, thunder), the
// regional weather where the camera looks, the season and the forecast at the clock, and the lightning flashes.
// Command line: --season=spring|summer|autumn|winter jumps to that season when the world starts.
// The weather's gameplay effects are off in the scripted test runs (like the worker hunger).
public partial class Main
{
    SeasonLook _seasonLook;
    IGameActions _seasonActions;

    /// <summary>Authority side (single player, host, dedicated server; from InitVillage).</summary>
    void InitSeasons(GameAuthority authority, WorldSession session, SaveInfo save, WorldGenerator gen)
    {
        var clock = authority.Clock ?? session.Clock;
        if (clock == null) return;
        int days = save.Config.SeasonDays ?? SeasonRules.DefaultSeasonDays;
        if (int.TryParse(_args.Get("season-days"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int d) && d > 0)
        {
            days = d;
            save.Config.SeasonDays = d;
        }
        clock.SeasonDays = days;
        clock.Zones = WeatherZoneMap.FromGenerator(gen);
        if (SeasonRules.Parse(_args.Get("season")) is var s and >= 0) clock.JumpToSeason(s);
        authority.WeatherGameplay = !authority.AllowDebugCommands; // scripted runs: steps switch it on (DebugSeasonCommand "gameplay")
        authority.LightningStruck += (x, z, tree, felled) =>
            GD.Print(Inv($"[seasons] lightning at ({x:0.0}, {z:0.0}) tree={(tree?.ToString() ?? "-")} felled={felled}"));
        authority.SeasonDebugged += (op, c) => GD.Print(SeasonLine("[seasons] debug " + op + ":", c));
        var (sx, sz) = gen.FindSpawn();
        GD.Print(Inv($"[game] season: {SeasonRules.Name(clock.Season)} (day {SeasonRules.DayInSeason(clock.Day, days)} of {days}), daylight {clock.DaylightHours:0.0} h, climate at the spawn {SeasonRules.ZoneName(clock.ZoneAt(sx, sz))}, weather gameplay {(authority.WeatherGameplay ? "on" : "off (test)")}, tomorrow {WeatherSchedule.Name(clock.Forecast)}"));
    }

    /// <summary>"[mp] season= spring day=1 days=3 weather=clear forecast=rain h=8.0000" (logs and tools/mp_test.ps1).</summary>
    static string SeasonLine(string head, WorldClock c) => c == null ? head + " none"
        : Inv($"{head} {SeasonRules.Key(c.Season)} day={c.Day} days={c.SeasonDays} weather={Forecasts.Line(c.Weather.To)} forecast={Forecasts.Line(c.Forecast)} h={c.TotalHours:0.0000}");

    /// <summary>A game started (BindVillage): season look, regional weather at the camera, lightning flashes.</summary>
    void BindSeasons()
    {
        if (_seasonActions != null) _seasonActions.EventReceived -= OnSeasonEvent;
        _seasonActions = null;
        var clock = _session?.Clock;
        if (clock != null && clock.Zones == null && _world?.Generator != null) clock.Zones = WeatherZoneMap.FromGenerator(_world.Generator); // clients
        if (_seasonLook == null || !IsInstanceValid(_seasonLook))
        {
            _seasonLook = new SeasonLook { Name = "SeasonLook" };
            AddChild(_seasonLook);
            _seasonLook.WeatherEnabled = GameSettings.Current.WeatherEffects;
            GameSettings.Changed += () => { if (IsInstanceValid(_seasonLook)) _seasonLook.WeatherEnabled = GameSettings.Current.WeatherEffects; };
        }
        Func<(double X, double Z)?> place = () => _world?.Rig != null ? (_world.FocusWorldX, _world.FocusWorldZ) : null;
        _seasonLook.Source = () => _session?.Clock ?? _demoClock;
        _seasonLook.Place = place;
        _seasonLook.Focus = () => _world?.Rig != null ? (Vector3?)_world.Rig.Focus : null;
        _seasonLook.Buildings = () => _world?.Buildings;
        _seasonLook.Camera = () => GetViewport().GetCamera3D(); // 0.32: snowfall in front of the camera
        _seasonLook.CameraDistance = () => _world?.Rig?.Distance ?? 30f;
        _seasonLook.Sheltered = () => HeroUnderground || (_dayNight?.CaveDim ?? 0f) > 0.5f; // 0.32: no snowfall in caves
        _seasonLook.Refresh();
        if (_dayNight != null) _dayNight.Place = place;
        _hud.Clock.Place = place;
        _seasonActions = _session?.Actions;
        if (_seasonActions != null) _seasonActions.EventReceived += OnSeasonEvent;
    }

    void OnSeasonEvent(GameEvent e)
    {
        if (e is not LightningEvent l) return;
        if (_dayNight != null) _dayNight.Flash = 1f;
        float dist = _world == null ? 0f : (float)Math.Sqrt(Math.Pow(l.X - _world.FocusWorldX, 2) + Math.Pow(l.Z - _world.FocusWorldZ, 2));
        _seasonLook?.Thunder(dist);
        LightningSeen?.Invoke(l);
    }

    /// <summary>Tests: a lightning event reached this game.</summary>
    event Action<LightningEvent> LightningSeen;
}
