using System;
using Gnomeworks.Game;

namespace Gnomeworks.CoreTests;

/// <summary>0.19 situation audio (stage 49 part 2): music state selector, ambience layer weights, loop bundling.</summary>
public static class AudioTests
{
    public static void Register(Action<string, Action> add)
    {
        add("audio: music state calm / danger with hysteresis / cave first", Music);
        add("audio: ambience birds by day, crickets at night, rain silences them, cave only cave", Ambience);
        add("audio: a bundle of same-type loops is +3 dB per doubling, at most +6 dB", Bundle);
    }

    static void Music()
    {
        double inf = double.PositiveInfinity;
        Assert.Equal(MusicMood.Calm, AudioRules.SelectMusic(MusicMood.Calm, false, inf, 100), "nothing near");
        Assert.Equal(MusicMood.Danger, AudioRules.SelectMusic(MusicMood.Calm, false, 10, 0), "wolf at 10 m");
        Assert.Equal(MusicMood.Calm, AudioRules.SelectMusic(MusicMood.Calm, false, 35, 0), "35 m does not start danger");
        Assert.Equal(MusicMood.Danger, AudioRules.SelectMusic(MusicMood.Danger, false, 35, 0), "35 m keeps danger");
        Assert.Equal(MusicMood.Danger, AudioRules.SelectMusic(MusicMood.Danger, false, inf, 2), "held a few seconds after");
        Assert.Equal(MusicMood.Calm, AudioRules.SelectMusic(MusicMood.Danger, false, inf, AudioRules.DangerHold + 0.1), "calm after the hold");
        Assert.Equal(MusicMood.Cave, AudioRules.SelectMusic(MusicMood.Danger, true, 5, 0), "cave wins");
        // 0.49: a fight at the village or with the boss is danger wherever the hero is; a wolf that only roams is none.
        Assert.Equal(MusicMood.Danger, AudioRules.SelectMusic(MusicMood.Calm, false, inf, 100, 1), "the village is attacked, the hero far away");
        Assert.Equal(MusicMood.Danger, AudioRules.SelectMusic(MusicMood.Cave, true, 5, 0, 1), "boss fight in a cave");
        Assert.Equal(MusicMood.Cave, AudioRules.SelectMusic(MusicMood.Danger, true, 5, 0, AudioRules.FightHold + 0.1), "back to the cave after it");
        Assert.True(!AudioRules.Threatens(CombatRules.Wolf, false) && AudioRules.Threatens(CombatRules.Wolf, true) && AudioRules.Threatens(CombatRules.Bandit, false), "a roaming wolf is no danger");
        Assert.Equal("danger", AudioRules.Name(MusicMood.Danger), "log name");
    }

    static void Ambience()
    {
        var day = AudioRules.Ambience(0, 0, 0, "Wald", false);
        var night = AudioRules.Ambience(1, 0, 0, "Wald", false);
        Assert.True(day.Birds > 0.8f && day.Crickets < 0.01f, "forest day: birds, no crickets");
        Assert.True(night.Crickets > 0.8f && night.Birds < 0.01f, "forest night: crickets, no birds");
        var rain = AudioRules.Ambience(0, 0.75, 0, "Wald", false);
        Assert.True(rain.Birds < day.Birds * 0.5f && rain.Wind > day.Wind, "rain: fewer birds, more wind");
        var snow = AudioRules.Ambience(0, 0, 0, "Schneeland", false);
        Assert.True(snow.Wind > day.Wind && snow.Birds < day.Birds, "snow field: windy, few birds");
        var cave = AudioRules.Ambience(0, 1, 1, "Wald", true);
        Assert.True(cave.Cave == 1f && cave.Birds == 0f && cave.Wind == 0f && cave.Crickets == 0f, "cave: only the cave layer");
    }

    static void Bundle()
    {
        Assert.Near(0, AudioRules.BundleGainDb(1), 1e-6, "one");
        Assert.Near(3, AudioRules.BundleGainDb(2), 1e-4, "two");
        Assert.Near(6, AudioRules.BundleGainDb(4), 1e-4, "four");
        Assert.Near(6, AudioRules.BundleGainDb(40), 1e-4, "capped");
    }
}
