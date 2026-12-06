using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.CoreTests;

/// <summary>Day/night cycle and weather stage 1 (roadmap stage 29). Owner: day/night agent.</summary>
public static class WorldTimeTests
{
    public static void Register(Action<string, Action> add)
    {
        add("time: new clock starts at 08:00 of day 1, advances at dayMinutes per day", Advance);
        add("time: wraps at midnight, day counter, SetHourOfDay keeps the day, frozen clock stands still", WrapAndDay);
        add("time: clock text, parsing of --time and weather names", Texts);
        add("time: sun elevation and night factor (day bright, night dark, dawn/dusk between)", SunAndNight);
        add("time: weather schedule is deterministic per seed and time, differs between seeds, has all states", Schedule);
        add("time: weather transition blends smoothly from the previous slot", Transition);
        add("time: save round trip (WorldHours JSON) and balancing dayMinutes", SaveRoundTrip);
        add("time: authority ticks the clock, sends TimeEvent every 10 s, snapshot carries it, mirror follows", AuthoritySync);
    }

    static void Advance()
    {
        var c = new WorldClock(5);
        Assert.Near(8.0, c.TotalHours, 1e-9, "start hour");
        Assert.Equal(1, c.Day, "day 1");
        Assert.Equal("08:00", c.ClockText, "clock text");
        c.Advance(60.0); // one real minute = one in-game hour at 24 min/day
        Assert.Near(9.0, c.TotalHours, 1e-9, "one hour later");
        c.DayMinutes = 48;
        c.Advance(120.0);
        Assert.Near(10.0, c.TotalHours, 1e-9, "half as fast with a 48-minute day");
        c.Advance(-5);
        c.Advance(double.NaN);
        Assert.Near(10.0, c.TotalHours, 1e-9, "negative and NaN steps ignored");
        c.DayMinutes = 0;
        Assert.Near(WorldClock.DefaultDayMinutes, c.DayMinutes, 1e-9, "invalid day length falls back");
    }

    static void WrapAndDay()
    {
        var c = new WorldClock(1, 23.5);
        c.Advance(60.0);
        Assert.Equal(2, c.Day, "day 2 after midnight");
        Assert.Near(0.5, c.HourOfDay, 1e-9, "00:30");
        Assert.Equal("00:30", c.ClockText, "text after wrap");
        c.SetHourOfDay(14.5);
        Assert.Equal(2, c.Day, "SetHourOfDay keeps the day");
        Assert.Near(24 + 14.5, c.TotalHours, 1e-9, "14:30 of day 2");
        c.SetHourOfDay(-1);
        Assert.Near(23.0, c.HourOfDay, 1e-9, "negative hours wrap");
        c.Frozen = true;
        c.Advance(600);
        Assert.Near(24 + 23.0, c.TotalHours, 1e-9, "frozen clock does not move");
        c.TotalHours = -5;
        Assert.Near(0, c.TotalHours, 1e-9, "never negative");
    }

    static void Texts()
    {
        var c = new WorldClock(1, 24 + 14.5) { WeatherOverride = WeatherKind.Rain };
        Assert.Equal("Tag 2 · 14:30 · Regen", c.Text, "HUD text");
        Assert.Near(6.5, WorldClock.ParseClock("06:30").Value, 1e-9, "06:30");
        Assert.Near(22.0, WorldClock.ParseClock("22").Value, 1e-9, "22");
        Assert.Near(0.0, WorldClock.ParseClock("24:00").Value, 1e-9, "24:00 = midnight");
        Assert.True(WorldClock.ParseClock("25:00") == null && WorldClock.ParseClock("aa") == null && WorldClock.ParseClock("10:61") == null && WorldClock.ParseClock(null) == null, "invalid times");
        Assert.Equal(WeatherKind.Fog, WeatherSchedule.Parse("Nebel"), "German name");
        Assert.Equal(WeatherKind.Storm, WeatherSchedule.Parse("storm"), "English name");
        Assert.Equal(WeatherKind.Cloudy, WeatherSchedule.Parse("Bewölkt"), "umlaut");
        Assert.True(WeatherSchedule.Parse("hail") == null, "unknown");
        Assert.Equal("Gewitter", WeatherSchedule.Name(WeatherKind.Storm), "name");
    }

    static void SunAndNight()
    {
        Assert.True(WorldClock.SunElevation(12) > 0.7, "high at noon");
        Assert.True(WorldClock.SunElevation(0) < -0.7, "low at midnight");
        Assert.True(Math.Abs(WorldClock.SunElevation(6.1)) < 0.05 && Math.Abs(WorldClock.SunElevation(17.9)) < 0.05, "horizon about 06:00 and 18:00");
        var c = new WorldClock(1, 12);
        Assert.Near(0, c.Night, 1e-9, "no night at noon");
        c.SetHourOfDay(23);
        Assert.Near(1, c.Night, 1e-9, "night at 23:00");
        c.SetHourOfDay(6.5);
        Assert.True(c.Night > 0 && c.Night < 1 || c.Night == 0, "dawn is between");
        c.SetHourOfDay(5.5);
        Assert.True(c.Night > 0.2 && c.Night < 1, $"twilight before sunrise ({c.Night:0.00})");
    }

    static void Schedule()
    {
        var a = Enumerable.Range(0, 400).Select(i => WeatherSchedule.StateOf(42, i)).ToList();
        var a2 = Enumerable.Range(0, 400).Select(i => WeatherSchedule.StateOf(42, i)).ToList();
        var b = Enumerable.Range(0, 400).Select(i => WeatherSchedule.StateOf(43, i)).ToList();
        Assert.True(a.SequenceEqual(a2), "same seed, same plan");
        Assert.False(a.SequenceEqual(b), "other seed, other plan");
        foreach (WeatherKind k in Enum.GetValues(typeof(WeatherKind)))
            if (k != WeatherKind.Snow) Assert.True(a.Contains(k), $"{k} occurs"); // 0.19: the stage 29 plan (= spring, temperate) has no snow
        int clear = a.Count(k => k == WeatherKind.Clear);
        Assert.True(clear > 120 && clear < 220, $"clear is the most common state ({clear}/400)");
        for (int i = 0; i < 400; i++)
        {
            if (a[i] != WeatherKind.Fog) continue;
            double start = WorldClock.Mod24(i * WeatherSchedule.SlotHours);
            Assert.True(start >= 3 && start < 10, $"fog only in the morning (slot {i} at {start})");
        }
        // Two clocks with the same seed and time agree; the sample inside a slot after the transition is the slot state.
        var c1 = new WorldClock(99, 100.3);
        var c2 = new WorldClock(99, 100.3);
        Assert.Equal(c1.Weather, c2.Weather, "two processes agree");
        double mid = WeatherSchedule.SlotAt(100.3) * WeatherSchedule.SlotHours + 2.0;
        var s = WeatherSchedule.Sample(99, mid, c1.TransitionHours);
        Assert.Equal(WeatherSchedule.StateOf(99, WeatherSchedule.SlotAt(mid)), s.To, "target = slot state");
        Assert.Near(1.0, s.Blend, 1e-6, "transition over");
        var forced = new WorldClock(99, 100.3) { WeatherOverride = WeatherKind.Fog };
        Assert.Equal(new WeatherSample(WeatherKind.Fog, WeatherKind.Fog, 1f), forced.Weather, "override");
    }

    static void Transition()
    {
        // Find a slot boundary where the weather changes.
        int seed = 7;
        long slot = Enumerable.Range(1, 500).First(i => WeatherSchedule.StateOf(seed, i) != WeatherSchedule.StateOf(seed, i - 1));
        var clock = new WorldClock(seed);
        double tr = clock.TransitionHours;
        Assert.Near(1.5, tr, 1e-9, "0.31: 90 s at 24 min/day = 1.5 in-game hours");
        double start = slot * WeatherSchedule.SlotHours;
        var from = WeatherSchedule.StateOf(seed, slot - 1);
        var to = WeatherSchedule.StateOf(seed, slot);
        var s0 = WeatherSchedule.Sample(seed, start, tr);
        var sHalf = WeatherSchedule.Sample(seed, start + tr / 2, tr);
        var sEnd = WeatherSchedule.Sample(seed, start + tr, tr);
        var before = WeatherSchedule.Sample(seed, start - 0.01, tr);
        Assert.Equal(from, s0.From, "from = previous slot");
        Assert.Equal(to, s0.To, "to = this slot");
        Assert.Near(0, s0.Blend, 1e-6, "blend starts at 0");
        Assert.Near(0.5, sHalf.Blend, 1e-6, "half way (smoothstep is symmetric)");
        Assert.Near(1, sEnd.Blend, 1e-6, "done after the transition");
        Assert.True(s0.InTransition && !sEnd.InTransition, "in transition flag");
        Assert.Equal(from, before.Current, "before the boundary the old state shows");
        // The mix is continuous across the boundary and monotonic inside it.
        var m0 = before.Mix;
        var m1 = s0.Mix;
        Assert.Near(m0.Clouds, m1.Clouds, 1e-3, "no jump in clouds at the boundary");
        Assert.Near(m0.Rain, m1.Rain, 1e-3, "no jump in rain at the boundary");
        float last = s0.Blend;
        for (int i = 1; i <= 20; i++)
        {
            var s = WeatherSchedule.Sample(seed, start + tr * i / 20.0, tr);
            Assert.True(s.Blend >= last, "blend never goes back");
            last = s.Blend;
        }
        var mid = WeatherMix.Lerp(WeatherMix.Of(WeatherKind.Clear), WeatherMix.Of(WeatherKind.Rain), 0.5f);
        Assert.Near(0.375, mid.Rain, 1e-6, "lerp of rain");
    }

    static void SaveRoundTrip()
    {
        var c = new WorldClock(3, 24 * 4 + 19.75);
        // WorldMetadata.WorldHours is a plain double? in metadata.json; the clock restores from it.
        string json = JsonSerializer.Serialize(new { WorldHours = (double?)Math.Round(c.TotalHours, 5) });
        double? hours = JsonDocument.Parse(json).RootElement.GetProperty("WorldHours").GetDouble();
        var back = new WorldClock(3, hours ?? WorldClock.StartHour);
        Assert.Equal(c.Day, back.Day, "day survives");
        Assert.Equal(c.ClockText, back.ClockText, "time survives");
        Assert.Equal(c.Weather, back.Weather, "weather follows from seed and time");
        double? missing = null;
        Assert.Near(8.0, new WorldClock(3, missing ?? WorldClock.StartHour).TotalHours, 1e-9, "older save = 08:00");

        var bal = Balancing.FromJson("{ \"dayMinutes\": 30 }");
        Assert.Near(30, bal.DayMinutes, 1e-6, "dayMinutes read");
        Assert.Near(24, Balancing.FromJson("{ \"dayMinutes\": -1 }").DayMinutes, 1e-6, "invalid dayMinutes = default");
        Assert.Near(24, Balancing.FromJson("{}").DayMinutes, 1e-6, "default 24");
    }

    sealed class CaptureSink : IEventSink
    {
        public readonly List<GameEvent> All = new();
        public void Send(int netId, GameEvent e) => All.Add(e);
        public void Broadcast(GameEvent e) => All.Add(e);
    }

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            facts = default;
            return false;
        }
    }

    static void AuthoritySync()
    {
        var sink = new CaptureSink();
        var auth = new GameAuthority(new WorldChanges(11), new PileStore(), new NoNodes()) { Sink = sink };
        auth.Clock = new WorldClock(11, 20.0);
        int synced = 0;
        auth.ClockSynced += _ => synced++;
        for (int i = 0; i < 25; i++) auth.Tick(1.0);
        Assert.Near(20.0 + 25.0 / 60.0, auth.Clock.TotalHours, 1e-9, "Tick advances the clock");
        var times = sink.All.OfType<TimeEvent>().ToList();
        Assert.Equal(2, times.Count, "a TimeEvent every 10 s");
        Assert.Equal(2, synced, "ClockSynced raised with each");

        var snap = auth.Snapshot();
        Assert.True(snap.Clock != null, "snapshot carries the clock");
        var msg = new EventMsg(times[^1]);
        Assert.True(NetCodec.TryDecode(NetCodec.Encode(msg), out var decoded, out string err), $"TimeEvent decodes ({err})");
        var te = (decoded as EventMsg)?.Event as TimeEvent;
        Assert.True(te != null && Math.Abs(te.Clock.Hours - times[^1].Clock.Hours) < 1e-9, "TimeEvent round trip");

        // A client mirror takes over snapshot and events and extrapolates in between.
        var mirror = new ClientMirror(new WorldChanges(11), new PileStore(), new Inventory(4), 2, _ => { }) { Clock = new WorldClock(11) };
        mirror.ApplySnapshot(snap);
        Assert.Near(auth.Clock.TotalHours, mirror.Clock.TotalHours, 1e-9, "snapshot sets the time");
        mirror.Clock.Advance(30);
        auth.Tick(30);
        Assert.Near(auth.Clock.TotalHours, mirror.Clock.TotalHours, 1e-9, "same rate on both sides");
        auth.Clock.WeatherOverride = WeatherKind.Storm;
        auth.Clock.Frozen = true;
        auth.BroadcastClock();
        mirror.Deliver(sink.All[^1]);
        Assert.Equal(WeatherKind.Storm, mirror.Clock.Weather.To, "override reaches the client");
        Assert.True(mirror.Clock.Frozen, "frozen reaches the client");
        Assert.Equal(WeatherKind.Storm, ((TimeEvent)sink.All[^1]).Clock.Weather, "event names the weather");
    }
}
