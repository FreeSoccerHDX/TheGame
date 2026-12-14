using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.19 seasons and weather level 2 (roadmap stage 50; rules in src/Game/Seasons.cs). The season and the weather
// follow from the world clock (WorldClock.Season, WeatherAt), which reaches the clients with the snapshot and the
// TimeEvents (SeasonDays included), so nothing extra is synced. Here the authority applies the modifiers:
// - crops grow at SeasonRules.CropGrowth (TickSeasons moves FoodState.Sown; winter = no growth),
// - herds breed at SeasonRules.HerdBirth (TickHerds), gatherers pick SeasonRules.Apples, workers hunger faster in winter,
// - units walk slower in snow and mud, field work stops in a thunderstorm and is slower in rain and snow,
// - fog and snow shorten the sight of towers and enemies,
// - thunderstorms strike trees near players and town centres (LightningEvent + NodeChangedEvent).
// The weather's effects (not the season's) are off in scripted test runs (WeatherGameplay, like the worker hunger);
// DebugSeasonCommand "gameplay" switches them on for a step.
public sealed partial class GameAuthority
{
    /// <summary>Gameplay effects of the current weather (mud, snowfall, storms, fog, lightning). Off in scripted test runs.</summary>
    public bool WeatherGameplay { get; set; } = true;
    /// <summary>Raised when lightning struck (x, z, hit tree or null, tree felled).</summary>
    public event Action<double, double, ResourceId?, bool> LightningStruck;
    /// <summary>Raised after a debug season/weather change (op, clock) for logs.</summary>
    public event Action<string, WorldClock> SeasonDebugged;

    const int ZoneCount = 5; // WeatherZone
    readonly WeatherKind[] _zoneWeather = new WeatherKind[ZoneCount];
    /// <summary>0.31: storm strength 0..1 per climate zone (lightning only once the storm is fully there).</summary>
    readonly float[] _zoneStorm = new float[ZoneCount];
    /// <summary>0.31: lightning strikes only from this storm strength on (first clouds, rain and distant thunder).</summary>
    public const float LightningFromStorm = 0.7f;
    double _seasonTimer = 1.0, _fieldSyncTimer, _lightningTimer = WeatherEffects.LightningMin;
    double _groundSnow;
    readonly HashSet<long> _seasonFields = new();
    Random _lightningRng;

    /// <summary>Season index now (0 spring .. 3 winter).</summary>
    public int Season => Clock?.Season ?? 0;

    /// <summary>Weather now at a place (cached per climate zone, refreshed once a second).</summary>
    public WeatherKind WeatherHere(double x, double z) => Clock == null ? WeatherKind.Clear : _zoneWeather[(int)Clock.ZoneAt(x, z)];

    /// <summary>0.31: storm strength 0..1 at a place (refreshed once a second).</summary>
    public float StormHere(double x, double z) => Clock == null ? 0f : _zoneStorm[(int)Clock.ZoneAt(x, z)];

    /// <summary>Walking speed factor of a unit from snow on the ground (season) and the weather at its place.</summary>
    double WeatherMoveFactor(Unit u) => WeatherEffects.Move(WeatherGameplay ? WeatherHere(u.X, u.Z) : WeatherKind.Clear,
        Clock == null ? 0 : BiomeRules.SnowCover(Clock.ZoneAt(u.X, u.Z), _groundSnow));
    /// <summary>Sight factor at a place (towers, enemies): fog and snowfall.</summary>
    double SightFactor(double x, double z) => WeatherGameplay ? WeatherEffects.Sight(WeatherHere(x, z)) : 1.0;
    /// <summary>Field work waits out a thunderstorm.</summary>
    bool FieldWeatherStops(Building b) => WeatherGameplay && b != null && WeatherEffects.FieldWorkStops(WeatherHere(b.X, b.Z));
    /// <summary>Time factor of field work in rain or snow.</summary>
    double FieldWeatherTime(Unit u) => WeatherGameplay && u != null ? WeatherEffects.FieldWorkTime(WeatherHere(u.X, u.Z)) : 1.0;
    /// <summary>Hunger speed of the season (only with hunger on).</summary>
    double SeasonHunger => SeasonRules.Hunger(Season);

    void TickSeasons(double dt)
    {
        if (Clock == null || !(dt > 0)) return;
        _seasonTimer += dt;
        if (_seasonTimer < 1.0) return;
        double step = Math.Min(_seasonTimer, 5.0);
        _seasonTimer = 0;
        RefreshSeasonState();
        GrowCropsBySeason(step);
        if (WeatherGameplay) TickLightning(step);
    }

    /// <summary>Weather per climate zone and the snow on the ground now.</summary>
    void RefreshSeasonState()
    {
        for (int z = 0; z < ZoneCount; z++)
        {
            var w = Clock.WeatherIn((WeatherZone)z);
            _zoneWeather[z] = w.Current;
            _zoneStorm[z] = w.Mix.Storm; // 0.31
        }
        _groundSnow = SeasonRules.SnowCover(Clock.TotalHours, Clock.SeasonDays);
    }

    /// <summary>Crops grow at the speed of the season and the ground (BiomeRules.CropGrowth): the sowing time moves (later = slower, earlier = faster).</summary>
    void GrowCropsBySeason(double step)
    {
        if (Buildings == null) return;
        double now = Changes.Now;
        foreach (var b in Buildings.All)
        {
            if (b.Def != FoodRules.Field || b.Construction != null || b.Food is not { } s || s.Sown == 0) continue;
            double factor = BiomeRules.CropGrowth(BiomeHere(b.X, b.Z), Season);
            if (Math.Abs(factor - 1.0) < 1e-9 || FoodRules.FieldStage(s, now) >= FoodRules.RipeStage) continue;
            s.Sown += step * (1.0 - factor);
            if (s.Sown == 0) s.Sown = 1e-3; // 0 means bare
            _seasonFields.Add(b.Id);
        }
        // Clients show the growth share from Sown: send the moved fields every few seconds, not every second.
        _fieldSyncTimer += step;
        if (_fieldSyncTimer < 8.0 || _seasonFields.Count == 0) return;
        _fieldSyncTimer = 0;
        foreach (long id in _seasonFields)
            if (Buildings.Get(id) is { } b) MarkBuildingDirty(b);
        _seasonFields.Clear();
    }

    // ---------------------------------------------------------------- lightning

    void TickLightning(double step)
    {
        if (Array.IndexOf(_zoneWeather, WeatherKind.Storm) < 0) return;
        if (Array.TrueForAll(_zoneStorm, v => v < LightningFromStorm)) return; // 0.31: the storm is still coming
        _lightningTimer -= step;
        if (_lightningTimer > 0) return;
        var rng = _lightningRng ??= new Random(Changes.Seed ^ 0x11647);
        _lightningTimer = WeatherEffects.LightningMin + rng.NextDouble() * (WeatherEffects.LightningMax - WeatherEffects.LightningMin);
        // Somewhere people are: a player or a town centre under the storm.
        var spots = new List<(double X, double Z)>();
        foreach (var p in _players.Values)
            if (WeatherHere(p.X, p.Z) == WeatherKind.Storm && StormHere(p.X, p.Z) >= LightningFromStorm) spots.Add((p.X, p.Z));
        if (Buildings != null)
            foreach (var b in Buildings.All)
                if (b.Def == VillageRules.TownCenter && b.Construction == null && WeatherHere(b.X, b.Z) == WeatherKind.Storm && StormHere(b.X, b.Z) >= LightningFromStorm) spots.Add((b.X, b.Z));
        if (spots.Count == 0) return;
        var (sx, sz) = spots[rng.Next(spots.Count)];
        StrikeLightning(sx, sz, WeatherEffects.LightningRange, rng);
    }

    /// <summary>
    /// Lightning strikes a standing tree within <paramref name="range"/> of (x, z) (a random one of the tallest few):
    /// it loses <see cref="WeatherEffects.LightningDamage"/> of its wood, a weak tree falls. Without a tree the bolt
    /// hits the ground. Returns the hit tree.
    /// </summary>
    public ResourceId? StrikeLightning(double x, double z, double range, Random rng = null)
    {
        rng ??= _lightningRng ??= new Random(Changes.Seed ^ 0x11647);
        ResourceId? hit = null;
        NodeFacts facts = default;
        if (Nodes != null)
        {
            var trees = Nodes.Near(x, z, range)
                .Where(n => n.Id.Kind == ResourceKind.Tree && n.Facts.Def != null && !Changes.IsDepleted(n.Id))
                .ToList();
            if (trees.Count > 0)
            {
                var pick = trees[rng.Next(trees.Count)];
                hit = pick.Id;
                facts = pick.Facts;
            }
        }
        double bx = x, bz = z;
        bool felled = false;
        if (hit is { } id)
        {
            bx = facts.X;
            bz = facts.Z;
            int damage = Math.Max(1, (int)Math.Ceiling(facts.MaxUnits * WeatherEffects.LightningDamage));
            Changes.Harvest(id, facts.MaxUnits, facts.RegenPerHour, damage);
            felled = Changes.IsDepleted(id);
            if (felled) ForgetObstacles(facts.X, facts.Z);
            Changes.TryGet(id, out var state);
            Sink?.Broadcast(new NodeChangedEvent(id, state, 0, felled ? NodeFx.Felled : NodeFx.Strike, x, z));
        }
        Sink?.Broadcast(new LightningEvent(bx, bz));
        LightningStruck?.Invoke(bx, bz, hit, felled);
        return hit;
    }

    // ---------------------------------------------------------------- tests

    bool HandleSeasons(int netId, Player p, GameCommand command)
    {
        if (command is not DebugSeasonCommand d) return false;
        if (!AllowDebugCommands || Clock == null) return true;
        switch (d.Op)
        {
            case "season":
                Clock.JumpToSeason(d.Season);
                break;
            case "weather":
                Clock.WeatherOverride = d.Weather;
                break;
            case "weather-ramp": // 0.31: like an event: the weather comes (or goes, null) gradually
                Clock.ChangeWeather(d.Weather);
                break;
            case "hours":
                if (double.IsFinite(d.Hours) && d.Hours >= 0) Clock.TotalHours = d.Hours;
                break;
            case "lightning":
                StrikeLightning(p.X, p.Z, d.Value > 0 ? d.Value : WeatherEffects.LightningRange);
                return true;
            case "gameplay":
                WeatherGameplay = d.Value > 0;
                break;
            default:
                return true;
        }
        RefreshSeasonState();
        BroadcastClock();
        SeasonDebugged?.Invoke(d.Op, Clock);
        return true;
    }
}
