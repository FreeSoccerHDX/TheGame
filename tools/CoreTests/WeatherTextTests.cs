using System;
using ModularSandbox.Game;

namespace ModularSandbox.CoreTests;

/// <summary>0.33: the clock shows the weather as it looks during a change ("Bewölkt – Gewitter zieht auf").</summary>
public static class WeatherTextTests
{
    public static void Register(Action<string, Action> add)
    {
        add("weather 0.33: during a storm ramp the texts show what is seen and the coming storm, 'Gewitter' only when it is there", StormRampText);
        add("weather 0.33: pure states describe themselves; going weather 'klart auf'; seen storm = lightning threshold", Describe);
    }

    static void StormRampText()
    {
        var c = new WorldClock(7, 10.0) { Frozen = true, WeatherOverride = WeatherKind.Clear };
        c.ChangeWeather(WeatherKind.Storm);
        Assert.Equal(WeatherKind.Storm, c.Weather.To, "the target is the storm at once");
        Assert.Equal("Klar – Gewitter zieht auf", WeatherSchedule.Describe(c.Weather), "start");
        c.Advance(30);
        Assert.Equal("Bewölkt – Gewitter zieht auf", WeatherSchedule.Describe(c.Weather), "after 30 s");
        Assert.True(c.Text.EndsWith("· Bewölkt – Gewitter zieht auf"), $"/time text: {c.Text}");
        c.Advance(15);
        // Half way the old texts already said "Gewitter" (Current switches at 50 %): the sky has no storm yet.
        Assert.Equal(WeatherKind.Storm, c.Weather.Current, "gameplay state switches half way (unchanged)");
        Assert.True(c.Weather.Shown != WeatherKind.Storm, $"half way the sky is no storm yet ({c.Weather.Shown})");
        c.Advance(15);
        Assert.Equal("Regen – Gewitter zieht auf", WeatherSchedule.Describe(c.Weather), "after 60 s");
        for (int s = 60; s < 90; s++)
        {
            var w = c.Weather;
            Assert.Equal(w.Mix.Storm >= WeatherMix.StormShownFrom, w.Shown == WeatherKind.Storm, $"'Gewitter' exactly from the lightning strength ({s} s, {w.Mix.Storm:0.00})");
            c.Advance(1);
        }
        c.Advance(1);
        Assert.Equal("Gewitter", WeatherSchedule.Describe(c.Weather), "the storm is there");
        // And it goes.
        c.ChangeWeather(WeatherKind.Clear);
        c.Advance(45);
        Assert.Equal("Bewölkt – klart auf", WeatherSchedule.Describe(c.Weather), "45 s after the end");
        c.Advance(46);
        Assert.Equal("Klar", WeatherSchedule.Describe(c.Weather), "clear again");
    }

    static void Describe()
    {
        foreach (WeatherKind k in Enum.GetValues(typeof(WeatherKind)))
        {
            Assert.Equal(k, WeatherMix.Of(k).Visible(), $"pure mix of {k}");
            Assert.Equal(WeatherSchedule.Name(k), WeatherSchedule.Describe(new WeatherSample(k, k, 1f)), $"steady {k}");
        }
        Assert.Equal("Nebel – lichtet sich", WeatherSchedule.Describe(new WeatherSample(WeatherKind.Fog, WeatherKind.Cloudy, 0.05f)), "morning fog lifting");
        Assert.Equal("Klar – Wolken ziehen auf", WeatherSchedule.Describe(new WeatherSample(WeatherKind.Clear, WeatherKind.Cloudy, 0.05f)), "clouds coming");
        Assert.Equal("Regen – Gewitter zieht auf", WeatherSchedule.Describe(new WeatherSample(WeatherKind.Rain, WeatherKind.Storm, 0.3f)), "rain into storm");
        Assert.Equal("Gewitter – lässt nach", WeatherSchedule.Trend(WeatherKind.Storm, WeatherKind.Rain) is var t ? "Gewitter – " + t : "", "storm into rain");
        Assert.Near(ModularSandbox.Net.GameAuthority.LightningFromStorm, WeatherMix.StormShownFrom, 1e-6, "same threshold as the lightning");
        // A finished scheduled change describes its target only.
        Assert.Equal("Regen", WeatherSchedule.Describe(new WeatherSample(WeatherKind.Clear, WeatherKind.Rain, 1f)), "done");
    }
}
