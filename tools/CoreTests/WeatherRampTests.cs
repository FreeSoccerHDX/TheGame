using System;
using System.Linq;
using System.Text.Json;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.CoreTests;

/// <summary>0.31: gradual weather: staged ramps (clouds first, storm last), event weather ramps in and out, clients follow.</summary>
public static class WeatherRampTests
{
    public static void Register(Action<string, Action> add)
    {
        add("weather 0.31: a change takes 90 s; clouds gather before the rain, the storm comes last and calms first", Staged);
        add("weather 0.31: event weather ramps in and out over 90 s (also with the clock frozen); debug setting stays instant", EventRamp);
        add("weather 0.31: a client clock synced mid-ramp shows the same mix; lightning waits for the full storm", ClientRamp);
    }

    static void Staged()
    {
        Assert.Near(90, WeatherSchedule.TransitionSeconds, 1e-9, "90 s per change");
        var clear = WeatherMix.Of(WeatherKind.Clear);
        var storm = WeatherMix.Of(WeatherKind.Storm);
        var q = WeatherMix.Ramp(clear, storm, 0.25f);
        Assert.True(q.Clouds > 0.3f && q.Rain < 0.01f && q.Storm == 0f, $"a quarter in: clouds gather, no rain, no storm ({q})");
        var h = WeatherMix.Ramp(clear, storm, 0.5f);
        Assert.True(h.Clouds > 0.85f && h.Rain > 0.05f && h.Rain < 0.6f && h.Storm < 0.01f, $"half way: overcast, rain starts, no storm yet ({h})");
        var l = WeatherMix.Ramp(clear, storm, 0.8f);
        Assert.True(l.Rain > 0.75f && l.Storm > 0.2f && l.Storm < 0.8f, $"late: rain, the storm builds ({l})");
        var end = WeatherMix.Ramp(clear, storm, 1f);
        Assert.Near(1, end.Storm, 1e-6, "full storm at the end");
        var back = WeatherMix.Ramp(storm, clear, 0.5f);
        Assert.True(back.Storm < 0.01f && back.Clouds > 0.9f, $"going: the storm calms first, the clouds stay longest ({back})");
        float last = -1f;
        for (int i = 0; i <= 20; i++)
        {
            var m = WeatherMix.Ramp(clear, storm, i / 20f);
            Assert.True(m.Storm >= last - 1e-6, "monotonic storm");
            last = m.Storm;
        }
        // A scheduled change uses the staged ramp too and is continuous.
        var s = new WeatherSample(WeatherKind.Clear, WeatherKind.Storm, 0.5f);
        Assert.Near(0.5, s.Raw, 1e-4, "raw progress of the smoothed blend");
        Assert.True(s.Mix.Storm < 0.05f && s.Mix.Clouds > 0.8f, "the sample's mix is staged");
    }

    static void EventRamp()
    {
        var c = new WorldClock(7, 10.0) { Frozen = true, WeatherOverride = WeatherKind.Clear };
        c.ChangeWeather(WeatherKind.Storm);
        Assert.Equal(WeatherKind.Clear, c.Weather.Current, "a storm event does not start at once");
        Assert.Near(0, c.Weather.Mix.Storm, 1e-6, "no storm at the start");
        c.Advance(30);
        var m30 = c.Weather.Mix;
        Assert.True(m30.Clouds > 0.2f && m30.Storm < 0.01f, $"after 30 s: clouds, no storm ({m30})");
        c.Advance(30);
        var m60 = c.Weather.Mix;
        Assert.True(m60.Rain > 0.3f && m60.Storm < 0.35f, $"after 60 s: rain, the storm only begins ({m60})");
        c.Advance(31);
        Assert.Equal(WeatherKind.Storm, c.Weather.Current, "after 90 s the storm is there");
        Assert.Near(1, c.Weather.Mix.Storm, 1e-6, "full storm");
        Assert.True(c.RampFrom == null, "ramp over");
        // The end of the event: back to the schedule gradually.
        c.ChangeWeather(null);
        Assert.Near(1, c.Weather.Mix.Storm, 1e-6, "the storm does not stop at once");
        c.Advance(45);
        Assert.True(c.Weather.Mix.Storm < 0.2f, "the storm calms first");
        c.Advance(46);
        Assert.True(c.RampFrom == null && c.WeatherOverride == null, "back on the schedule");
        // Debug and tests: setting the override switches at once.
        c.WeatherOverride = WeatherKind.Rain;
        Assert.Equal(WeatherKind.Rain, c.Weather.Current, "debug weather instant");
    }

    static void ClientRamp()
    {
        var host = new WorldClock(11, 10.0) { WeatherOverride = WeatherKind.Clear };
        host.ChangeWeather(WeatherKind.Storm);
        host.Advance(40);
        // TimeEvent round trip (JSON like the network).
        var json = JsonSerializer.Serialize(host.ToSync());
        var sync = JsonSerializer.Deserialize<WorldClockSync>(json);
        var client = new WorldClock(11);
        client.Apply(sync);
        Assert.True(client.RampFrom == WeatherKind.Clear && Math.Abs(client.RampSeconds - 40) < 1e-6, "ramp state arrives");
        for (int i = 0; i < 6; i++)
        {
            host.Advance(10);
            client.Advance(10);
            var a = host.Weather.Mix;
            var b = client.Weather.Mix;
            Assert.True(Math.Abs(a.Storm - b.Storm) < 1e-5 && Math.Abs(a.Rain - b.Rain) < 1e-5 && Math.Abs(a.Clouds - b.Clouds) < 1e-5, $"client follows the ramp ({a} / {b})");
        }
        // An older peer sends no ramp: none.
        var old = JsonSerializer.Deserialize<WorldClockSync>("{\"Hours\":10,\"DayMinutes\":24,\"Frozen\":false,\"Override\":4,\"Weather\":4}");
        var c2 = new WorldClock(11);
        c2.Apply(old);
        Assert.True(c2.RampFrom == null && c2.Weather.Current == WeatherKind.Storm, "old sync: no ramp");
        Assert.True(GameAuthority.LightningFromStorm >= 0.6f && GameAuthority.LightningFromStorm < 1f, "lightning only in the full storm");
    }
}
