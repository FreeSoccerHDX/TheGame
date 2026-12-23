using System;

namespace Gnomeworks.Game;

/// <summary>Music states of stage 49 (concept 15.4 "Situationen"): calm, danger (enemies near the hero), cave.</summary>
public enum MusicMood { Calm, Danger, Cave }

/// <summary>Volumes 0..1 of the ambience layers (birds by day, crickets at night, wind, cave room).</summary>
public readonly record struct AmbienceMix(float Birds, float Crickets, float Wind, float Cave);

/// <summary>
/// Pure rules of the situation audio (roadmap stage 49 part 2, Godot-free, tested in tools/CoreTests):
/// which music state plays, how loud each ambience layer is, and how a bundle of same-type loops
/// (several working mills near the listener) is mixed into one emitter. The Godot side is
/// src/Core/AudioManager.Situation.cs.
/// </summary>
public static class AudioRules
{
    /// <summary>A hostile unit closer than this (m) to the hero starts the danger music.</summary>
    public const double DangerEnter = 28.0;
    /// <summary>The danger music stays while a hostile is within this distance (m)...</summary>
    public const double DangerLeave = 40.0;
    /// <summary>...and for this many seconds after the last one left (no flapping at the edge).</summary>
    public const double DangerHold = 6.0;
    /// <summary>0.49: seconds the danger music goes on after the last sign of a fight.</summary>
    public const double FightHold = 9.0;

    /// <summary>0.49: a hostile near the hero means danger by itself; a wolf that only roams there does not.</summary>
    public static bool Threatens(string kind, bool attacking) => attacking || kind != CombatRules.Wolf;

    /// <summary>Building loops farther than this (m, horizontal) from the listener focus are not played.</summary>
    public const double LoopRange = 55.0;

    /// <summary>
    /// The music state: in a cave = Cave; a hostile within <see cref="DangerEnter"/> (or, while already in
    /// danger, within <see cref="DangerLeave"/> or for <see cref="DangerHold"/> s after) = Danger; else Calm.
    /// <paramref name="nearestHostile"/> is the distance to the nearest hostile (infinity = none);
    /// <paramref name="secondsSinceThreat"/> the time since a hostile was last within <see cref="DangerLeave"/>.
    /// </summary>
    /// <paramref name="secondsSinceFight"/>: 0.49, since a fight that concerns the player (his village, units, hero, the boss of a cave); it
    /// is danger wherever the hero is, also in a cave.
    public static MusicMood SelectMusic(MusicMood current, bool inCave, double nearestHostile, double secondsSinceThreat, double secondsSinceFight = double.PositiveInfinity)
    {
        if (secondsSinceFight < FightHold) return MusicMood.Danger;
        if (inCave) return MusicMood.Cave;
        if (nearestHostile <= DangerEnter) return MusicMood.Danger;
        if (current == MusicMood.Danger && (nearestHostile <= DangerLeave || secondsSinceThreat < DangerHold)) return MusicMood.Danger;
        return MusicMood.Calm;
    }

    public static string Name(MusicMood m) => m switch
    {
        MusicMood.Danger => "danger",
        MusicMood.Cave => "cave",
        _ => "calm",
    };

    /// <summary>Bird and cricket share and the base wind of a biome (names of WorldGenerator.BiomeName).</summary>
    public static (float Birds, float Crickets, float Wind) Biome(string biome) => biome switch
    {
        "Wald" => (1f, 0.9f, 0.25f),
        "Grasland" => (0.7f, 1f, 0.35f),
        "Dschungel" => (1f, 1f, 0.12f),
        "Savanne" => (0.45f, 1f, 0.5f),
        "Strand" => (0.3f, 0.4f, 0.6f),
        "Wüste" => (0.1f, 0.3f, 0.75f),
        "Gebirge" => (0.15f, 0.2f, 0.85f),
        "Schneeland" => (0.05f, 0f, 1f),
        "Eis" => (0f, 0f, 1f),
        "Küstengewässer" or "Tiefer Ozean" => (0.1f, 0f, 0.7f),
        _ => (0.7f, 0.8f, 0.4f),
    };

    /// <summary>
    /// Ambience layer volumes: birds by day, crickets at night (both after the biome), wind after the biome
    /// and the weather; rain and storm silence birds and crickets; in a cave only the cave layer.
    /// <paramref name="night"/> 0 day .. 1 night (WorldClock.Night), <paramref name="rain"/> and
    /// <paramref name="storm"/> 0..1 (WeatherMix).
    /// </summary>
    public static AmbienceMix Ambience(double night, double rain, double storm, string biome, bool inCave)
    {
        if (inCave) return new AmbienceMix(0f, 0f, 0f, 1f);
        float n = Clamp01((float)night), r = Clamp01((float)rain), s = Clamp01((float)storm);
        var b = Biome(biome);
        float dry = 1f - 0.9f * Math.Max(r, s);
        float birds = b.Birds * (1f - n) * dry;
        float crickets = b.Crickets * n * (1f - 0.95f * Math.Max(r, s));
        float wind = Math.Min(1f, b.Wind * (1f - 0.3f * n) + 0.25f * r + 0.6f * s);
        return new AmbienceMix(birds, crickets, wind, 0f);
    }

    /// <summary>Extra level (dB) of a loop emitter that stands for <paramref name="count"/> working buildings: +3 dB per doubling, at most +6 dB.</summary>
    public static float BundleGainDb(int count) => count <= 1 ? 0f : Math.Min(6f, 3f * MathF.Log2(count));

    static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;
}
