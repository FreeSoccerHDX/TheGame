using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.CoreTests;

/// <summary>0.19 seasons and weather level 2 (roadmap stage 50): calendar, day length, modifiers, regional weather, forecast, sync, migration.</summary>
public static class SeasonTests
{
    public static void Register(Action<string, Action> add)
    {
        add("seasons: calendar (3 days each, spring first, the year repeats), day in season, jump to a season", Calendar);
        add("seasons: day length 12/15/12/9 h, sun time maps sunrise to 06:00 and sunset to 18:00, short winter days", DayLength);
        add("seasons: growth, births, apples, hunger and weather modifiers", Modifiers);
        add("seasons: crops do not grow in winter, faster in summer (authority tick)", CropsByAuthority);
        add("seasons: herds have no young in winter", HerdsInWinter);
        add("seasons: weather by season and climate zone (spring temperate = the 0.18 plan, winter snow, dry without fog)", RegionalWeather);
        add("seasons: forecast is deterministic and follows the schedule of tomorrow's daytime", ForecastDeterminism);
        add("seasons: clock sync carries season length, season and forecast; older peers default to 3 days", Sync);
        add("seasons: 0.18 saves start in the season of their day count; events see the real season", Migration);
        add("seasons: lightning damages a tree near the place, broadcasts the flash", Lightning);
    }

    static void Calendar()
    {
        int[] want = { 0, 0, 0, 1, 1, 1, 2, 2, 2, 3, 3, 3, 0 };
        for (int day = 1; day <= 13; day++) Assert.Equal(want[day - 1], SeasonRules.SeasonOf(day, 3), $"day {day}");
        Assert.Equal(3, SeasonRules.DayInSeason(6, 3), "day 6 = last day of summer");
        Assert.Equal(1, SeasonRules.DayInSeason(7, 3), "day 7 = first of autumn");
        Assert.Equal(10, SeasonRules.NextStartOf(SeasonRules.Winter, 2, 3), "next winter from day 2");
        Assert.Equal(13, SeasonRules.NextStartOf(SeasonRules.Spring, 2, 3), "next spring from day 2 = next year");
        Assert.Equal(3, SeasonRules.Parse("Winter"), "German name");
        Assert.Equal(2, SeasonRules.Parse("autumn"), "key");
        Assert.Equal(-1, SeasonRules.Parse("monsoon"), "unknown");
        var c = new WorldClock(1, 24 + 14.5);
        Assert.Equal(SeasonRules.Spring, c.Season, "day 2 = spring");
        c.JumpToSeason(SeasonRules.Winter);
        Assert.Equal(10, c.Day, "winter starts on day 10");
        Assert.Equal("14:30", c.ClockText, "time of day kept");
        c.SeasonDays = 2;
        Assert.Equal(SeasonRules.Spring, c.Season, "2-day seasons: day 10 = spring of the second year");
        c.SeasonDays = 0;
        Assert.Equal(SeasonRules.DefaultSeasonDays, c.SeasonDays, "0 = default");
        string tip = SeasonRules.Tooltip(SeasonRules.Winter, 10, 3);
        Assert.True(tip.StartsWith("Winter: ") && tip.Contains("Noch 2 Tage bis Frühling"), tip);
        Assert.True(SeasonRules.Tooltip(SeasonRules.Summer, 6, 3).Contains("Morgen beginnt der Herbst"), "last day");
    }

    static void DayLength()
    {
        Assert.Near(12.5, SeasonRules.DaylightHours(0, 3), 1e-9, "start of spring");
        Assert.Near(15, SeasonRules.DaylightHours(3 * 24, 3), 1e-9, "start of summer");
        Assert.Near(15, SeasonRules.DaylightHours(4 * 24 + 12, 3), 1e-9, "mid summer");
        Assert.Near(11.5, SeasonRules.DaylightHours(7 * 24 + 12, 3), 1e-9, "mid autumn");
        Assert.Near(9, SeasonRules.DaylightHours(10 * 24 + 12, 3), 1e-9, "mid winter");
        double prev = SeasonRules.DaylightHours(0, 3);
        for (double h = 0.5; h < 12 * 24; h += 0.5)
        {
            double l = SeasonRules.DaylightHours(h, 3);
            Assert.True(Math.Abs(l - prev) < 0.2, $"no jump at {h} h ({prev} -> {l})");
            prev = l;
        }
        Assert.Near(6, SeasonRules.SolarHour(7.5, 9), 1e-9, "winter sunrise 07:30 -> 06:00");
        Assert.Near(18, SeasonRules.SolarHour(16.5, 9), 1e-9, "winter sunset 16:30 -> 18:00");
        Assert.Near(12, SeasonRules.SolarHour(12, 15), 1e-9, "noon stays noon");
        Assert.Near(0, SeasonRules.SolarHour(0, 9), 1e-9, "midnight stays midnight");
        for (double h = 0; h < 24; h += 0.25)
        {
            double a = SeasonRules.SolarHour(h, 9.7), b = SeasonRules.SolarHour(h + 0.25, 9.7);
            double step = WorldClock.Mod24(b - a);
            Assert.True(step > 0 && step < 1, $"monotonic at {h}: {a} -> {b}");
        }
        var winter = new WorldClock(1, 9 * 24 + 17.0);
        var summer = new WorldClock(1, 3 * 24 + 17.0 + 24);
        Assert.True(winter.Night > 0.5, $"winter 17:00 is night ({winter.Night:0.00})");
        Assert.True(summer.Night < 0.01, $"summer 17:00 is day ({summer.Night:0.00})");
        var spring = new WorldClock(1, 12);
        Assert.Near(0, spring.Night, 1e-9, "spring noon");
    }

    static void Modifiers()
    {
        Assert.Near(1, SeasonRules.CropGrowth(SeasonRules.Spring), 1e-9, "spring crops");
        Assert.True(SeasonRules.CropGrowth(SeasonRules.Summer) > 1, "summer faster");
        Assert.True(SeasonRules.CropGrowth(SeasonRules.Autumn) < 1, "autumn slower");
        Assert.Near(0, SeasonRules.CropGrowth(SeasonRules.Winter), 1e-9, "no growth in winter");
        Assert.Near(1, SeasonRules.HerdBirth(SeasonRules.Spring), 1e-9, "spring births");
        Assert.Near(0, SeasonRules.HerdBirth(SeasonRules.Winter), 1e-9, "no young in winter");
        Assert.Equal(1, SeasonRules.Apples(SeasonRules.Winter, FoodRules.ApplesPerTree), "few apples in winter");
        Assert.Equal(FoodRules.ApplesPerTree, SeasonRules.Apples(SeasonRules.Spring, FoodRules.ApplesPerTree), "spring apples");
        Assert.True(SeasonRules.Hunger(SeasonRules.Winter) > 1 && SeasonRules.Hunger(SeasonRules.Summer) == 1, "hunger");
        Assert.Near(1, WeatherEffects.Move(WeatherKind.Clear, 0), 1e-9, "clear");
        Assert.True(WeatherEffects.Move(WeatherKind.Rain, 0) < 1, "mud");
        Assert.True(WeatherEffects.Move(WeatherKind.Clear, 1) < WeatherEffects.Move(WeatherKind.Rain, 0), "snow on the ground slows more than mud");
        Assert.True(WeatherEffects.FieldWorkStops(WeatherKind.Storm) && !WeatherEffects.FieldWorkStops(WeatherKind.Rain), "storm stops field work");
        Assert.True(WeatherEffects.FieldWorkTime(WeatherKind.Rain) > 1, "rain slows field work");
        Assert.Near(0.7, WeatherEffects.Sight(WeatherKind.Fog), 1e-9, "fog -30 %");
        Assert.Near(0, SeasonRules.SnowCover(12, 3), 1e-9, "first spring: green");
        Assert.Near(1, SeasonRules.SnowCover(10 * 24 + 12, 3), 1e-9, "mid winter: white");
        Assert.True(SeasonRules.SnowCover(12 * 24 + 1, 3) > 0.5, "early second spring: still snow");
        Assert.Near(0, SeasonRules.SnowCover(13 * 24 + 12, 3), 1e-9, "melted");
    }

    sealed class Sink : IEventSink
    {
        public readonly List<GameEvent> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add(e);
        public void Broadcast(GameEvent e) => Events.Add(e);
    }

    sealed class FakeNodes : INodeLookup
    {
        public readonly Dictionary<ResourceId, NodeFacts> Map = new();
        public bool TryGet(ResourceId id, out NodeFacts facts) => Map.TryGetValue(id, out facts);
        public IEnumerable<(ResourceId Id, NodeFacts Facts)> Near(double x, double z, double radius) =>
            Map.Where(kv => Math.Sqrt((kv.Value.X - x) * (kv.Value.X - x) + (kv.Value.Z - z) * (kv.Value.Z - z)) <= radius + kv.Value.ReachRadius)
               .Select(kv => (kv.Key, kv.Value)).ToList();
    }

    static (GameAuthority A, WorldChanges C, Sink S, FakeNodes N) Setup(double hours)
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        var changes = new WorldChanges(7) { Now = 1000 };
        var sink = new Sink();
        var nodes = new FakeNodes();
        var a = new GameAuthority(changes, new PileStore(), nodes) { Sink = sink, GroundAt = (x, z) => 2f, AllowDebugCommands = true };
        a.Clock = new WorldClock(7, hours) { Frozen = true, WeatherOverride = WeatherKind.Clear };
        a.AddPlayer(NetConst.HostNetId, new Inventory(24), 0, 0);
        return (a, changes, sink, nodes);
    }

    static double Grown(GameAuthority a, WorldChanges c, double hours, double seconds)
    {
        a.Clock.TotalHours = hours;
        var field = a.Buildings.Add(new Building { Def = FoodRules.Field, X = 20, Z = 20, Team = VillageRules.DefaultTeam, Food = new FoodState { Sown = c.Now - 5 } });
        double g0 = c.Now - field.Food.Sown;
        for (double t = 0; t < seconds; t += 0.1)
        {
            c.Now += 0.1;
            a.Tick(0.1);
        }
        double grown = c.Now - field.Food.Sown - g0;
        a.Buildings.Remove(field.Id);
        return grown;
    }

    static void CropsByAuthority()
    {
        var (a, c, s, _) = Setup(12);
        double spring = Grown(a, c, 24 + 12, 60);
        double summer = Grown(a, c, 4 * 24 + 12, 60);
        double winter = Grown(a, c, 10 * 24 + 12, 60);
        Assert.Near(60, spring, 1.5, "spring: normal growth");
        Assert.Near(75, summer, 2.5, "summer: 1.25x");
        Assert.Near(0, winter, 1.5, "winter: no growth");
        var field = a.Buildings.Add(new Building { Def = FoodRules.Field, X = 20, Z = 20, Team = VillageRules.DefaultTeam, Food = new FoodState { Sown = c.Now - 5 } });
        int stage = FoodRules.FieldStage(field.Food, c.Now);
        for (int i = 0; i < 3000; i++)
        {
            c.Now += 0.1;
            a.Tick(0.1);
        }
        Assert.Equal(stage, FoodRules.FieldStage(field.Food, c.Now), "the stage stays in winter (300 s)");
        Assert.True(s.Events.OfType<BuildingUpsertEvent>().Any(e => e.Building.Id == field.Id), "the moved growth reaches the clients");
    }

    static void HerdsInWinter()
    {
        var k = HerdRules.KindOf(HerdRules.Coop);
        var h = new HerdState { Count = 2, Grass = k.GrassMax };
        HerdRules.Step(h, k, k.BirthSeconds * 3, true, SeasonRules.HerdBirth(SeasonRules.Winter));
        Assert.Equal(2, h.Count, "no young in winter");
        var h2 = new HerdState { Count = 2, Grass = k.GrassMax };
        HerdRules.Step(h2, k, k.BirthSeconds * 1.5, true, SeasonRules.HerdBirth(SeasonRules.Spring));
        Assert.Equal(3, h2.Count, "young in spring");
    }

    static void RegionalWeather()
    {
        for (long slot = 0; slot < 600; slot++)
            Assert.Equal(WeatherSchedule.StateOf(42, slot), WeatherSchedule.StateOf(42, slot, SeasonRules.Spring, WeatherZone.Temperate), $"spring temperate = 0.18 plan (slot {slot})");
        var winter = Enumerable.Range(0, 600).Select(i => WeatherSchedule.StateOf(42, i, SeasonRules.Winter, WeatherZone.Temperate)).ToList();
        Assert.True(winter.Contains(WeatherKind.Snow), "snow in winter");
        Assert.False(winter.Contains(WeatherKind.Rain) || winter.Contains(WeatherKind.Storm), "no rain or thunder in winter");
        var summer = Enumerable.Range(0, 600).Select(i => WeatherSchedule.StateOf(42, i, SeasonRules.Summer, WeatherZone.Temperate)).ToList();
        Assert.False(summer.Contains(WeatherKind.Snow), "no snow in a temperate summer");
        Assert.True(summer.Count(k => k == WeatherKind.Storm) > winter.Count(k => k == WeatherKind.Storm), "storms in summer");
        var cold = Enumerable.Range(0, 600).Select(i => WeatherSchedule.StateOf(42, i, SeasonRules.Spring, WeatherZone.Cold)).ToList();
        Assert.True(cold.Contains(WeatherKind.Snow) && !cold.Contains(WeatherKind.Rain), "cold zone: snow in spring");
        var dry = Enumerable.Range(0, 600).Select(i => WeatherSchedule.StateOf(42, i, SeasonRules.Autumn, WeatherZone.Dry)).ToList();
        Assert.False(dry.Contains(WeatherKind.Fog), "dry zone: no fog");
        Assert.True(dry.Count(k => k == WeatherKind.Rain) < Enumerable.Range(0, 600).Count(i => WeatherSchedule.StateOf(42, i, SeasonRules.Autumn, WeatherZone.Temperate) == WeatherKind.Rain), "dry zone: less rain");
        var wet = Enumerable.Range(0, 600).Count(i => WeatherSchedule.StateOf(42, i, SeasonRules.Autumn, WeatherZone.Wet) == WeatherKind.Rain);
        Assert.True(wet > Enumerable.Range(0, 600).Count(i => WeatherSchedule.StateOf(42, i, SeasonRules.Autumn, WeatherZone.Temperate) == WeatherKind.Rain), "wet zone: more rain");
        // A clock with zones: the weather differs by place, the home weather stays temperate.
        var c = new WorldClock(42, 10 * 24 + 12) { Zones = new WeatherZoneMap((x, z) => x < 0 ? WeatherZone.Cold : WeatherZone.Dry) };
        Assert.Equal(WeatherZone.Cold, c.ZoneAt(-1000, 0), "zone west");
        Assert.Equal(WeatherZone.Dry, c.ZoneAt(1000, 0), "zone east");
        Assert.Equal(c.WeatherIn(WeatherZone.Cold), c.WeatherAt(-500, 7), "weather at a place = its zone");
        Assert.Equal(c.WeatherIn(WeatherZone.Temperate), c.Weather, "home weather");
        Assert.Equal(WeatherKind.Snow, WeatherSchedule.Parse("Schnee"), "parse German");
        Assert.Equal("Schnee", WeatherSchedule.Name(WeatherKind.Snow), "name");
    }

    static void ForecastDeterminism()
    {
        for (int day = 1; day < 40; day++)
        {
            var f1 = WeatherSchedule.Forecast(99, day, 3, WeatherZone.Temperate);
            var f2 = WeatherSchedule.Forecast(99, day, 3, WeatherZone.Temperate);
            Assert.Equal(f1, f2, $"same forecast (day {day})");
            long first = WeatherSchedule.SlotAt((day - 1) * 24.0 + 6.0);
            var slots = Enumerable.Range(0, 4).Select(i => WeatherSchedule.StateAt(99, first + i, 3, WeatherZone.Temperate)).ToList();
            if (slots.Contains(WeatherKind.Storm)) Assert.Equal(WeatherKind.Storm, f1, $"storm wins (day {day})");
            else if (slots.Contains(WeatherKind.Snow)) Assert.Equal(WeatherKind.Snow, f1, $"snow (day {day})");
            else if (slots.Contains(WeatherKind.Rain)) Assert.Equal(WeatherKind.Rain, f1, $"rain (day {day})");
            else Assert.True(slots.Contains(f1) || f1 == WeatherKind.Clear, $"forecast {f1} comes from the slots (day {day})");
        }
        var c = new WorldClock(99, 5 * 24 + 20);
        Assert.Equal(WeatherSchedule.Forecast(99, 7, 3, WeatherZone.Temperate), c.Forecast, "clock forecast = tomorrow");
        var fs = Enumerable.Range(1, 60).Select(d => WeatherSchedule.Forecast(5, d, 3, WeatherZone.Temperate)).Distinct().Count();
        Assert.True(fs >= 3, $"the forecast varies ({fs} kinds)");
        Assert.Equal("Vorhersage: morgen Regen", Forecasts.Text(WeatherKind.Rain), "text");
        Assert.Equal("Vorhersage: morgen klar", Forecasts.Text(WeatherKind.Clear), "text clear");
    }

    static void Sync()
    {
        var a = new WorldClock(3, 9 * 24 + 10) { SeasonDays = 2 };
        var sync = a.ToSync();
        Assert.Equal(2, sync.SeasonDays, "season length in the sync");
        Assert.Equal(a.Season, sync.Season, "season in the sync");
        Assert.Equal(a.Forecast, sync.Forecast, "forecast in the sync");
        var msg = new EventMsg(new TimeEvent(sync));
        Assert.True(NetCodec.TryDecode(NetCodec.Encode(msg), out var decoded, out string err), $"decodes ({err})");
        var b = new WorldClock(3);
        b.Apply(((decoded as EventMsg)?.Event as TimeEvent)?.Clock);
        Assert.Equal(2, b.SeasonDays, "client takes the season length");
        Assert.Equal(a.Season, b.Season, "same season");
        Assert.Equal(a.Weather, b.Weather, "same weather");
        Assert.Equal(a.Forecast, b.Forecast, "same forecast");
        // A 0.18 peer's clock (no season fields): 3 days.
        var old = JsonSerializer.Deserialize<WorldClockSync>("{\"Hours\":200,\"DayMinutes\":24,\"Frozen\":false,\"Override\":null,\"Weather\":0}");
        Assert.Equal(SeasonRules.DefaultSeasonDays, old.SeasonDays, "older sync = 3 days");
        // The debug command and the lightning event survive the wire.
        Assert.True(NetCodec.TryDecode(NetCodec.Encode(new CommandMsg(new DebugSeasonCommand("weather", Weather: WeatherKind.Snow))), out var dc, out err)
                    && (dc as CommandMsg)?.Command is DebugSeasonCommand { Weather: WeatherKind.Snow }, $"DebugSeasonCommand round trip ({err})");
        Assert.True(NetCodec.TryDecode(NetCodec.Encode(new EventMsg(new LightningEvent(1.5, -2))), out var le, out err)
                    && (le as EventMsg)?.Event is LightningEvent { X: 1.5 }, $"LightningEvent round trip ({err})");
    }

    static void Migration()
    {
        // A 0.18 save: metadata.json has WorldHours, world_config.json no "seasonDays" (null = 3 days).
        int? seasonDays = null;
        double hours = 7 * 24 + 15.5; // day 8
        var c = new WorldClock(11, hours) { SeasonDays = seasonDays ?? SeasonRules.DefaultSeasonDays };
        Assert.Equal(SeasonRules.Autumn, c.Season, "day 8 of a 0.18 save = autumn");
        // Events: the real season (no longer events.json "seasonDays" = 2, which would say winter for day 8).
        var (a, _, _, _) = Setup(hours);
        Assert.Equal(SeasonRules.Autumn, a.EventContextFor(VillageRules.DefaultTeam).Season, "events see autumn");
        Assert.True(EventRules.Holds(new EventConditionDef { Seasons = new() { "autumn" } }, a.EventContextFor(VillageRules.DefaultTeam)), "autumn event holds");
        a.Clock.JumpToSeason(SeasonRules.Winter);
        Assert.True(EventRules.Holds(new EventConditionDef { Seasons = new() { "Winter" }, Weather = new() { "clear" } }, a.EventContextFor(VillageRules.DefaultTeam)), "winter event holds");
    }

    static void Lightning()
    {
        var (a, c, s, nodes) = Setup(4 * 24 + 12);
        var id = ForestryRules.CellOf(6, 4);
        nodes.Map[id] = new NodeFacts(ResourceDatabase.Get(ResourceDatabase.BroadleafTree), 6, 4, 2f, 6, 0f, 0.3f);
        ResourceId? struck = null;
        a.LightningStruck += (x, z, tree, felled) => struck = tree;
        a.Handle(NetConst.HostNetId, new DebugSeasonCommand("lightning", Value: 20));
        Assert.Equal(id, struck, "the tree near the player is hit");
        Assert.Near(3, c.UnitsLeft(id, 6, 0f), 1e-9, "half its wood is gone");
        Assert.True(s.Events.OfType<LightningEvent>().Any(e => Math.Abs(e.X - 6) < 1e-9), "flash to everybody");
        Assert.True(s.Events.OfType<NodeChangedEvent>().Any(e => e.Node == id && e.Fx == NodeFx.Strike), "tree change to everybody");
        a.Handle(NetConst.HostNetId, new DebugSeasonCommand("lightning", Value: 20));
        Assert.True(c.IsDepleted(id), "a second strike fells it");
        // Storm by schedule: strikes come by themselves with the weather's gameplay on, never with it off.
        var (b, c2, s2, n2) = Setup(4 * 24 + 12);
        var id2 = ForestryRules.CellOf(3, 3);
        n2.Map[id2] = new NodeFacts(ResourceDatabase.Get(ResourceDatabase.BroadleafTree), 3, 3, 2f, 100, 0f, 0.3f);
        b.Clock.WeatherOverride = WeatherKind.Storm;
        b.WeatherGameplay = false;
        for (int i = 0; i < 1200; i++) { c2.Now += 0.1; b.Tick(0.1); }
        Assert.False(s2.Events.OfType<LightningEvent>().Any(), "no strikes with the gameplay off");
        b.WeatherGameplay = true;
        for (int i = 0; i < 1200; i++) { c2.Now += 0.1; b.Tick(0.1); }
        Assert.True(s2.Events.OfType<LightningEvent>().Any(), "strikes in a thunderstorm");
    }
}
