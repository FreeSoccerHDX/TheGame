using System;
using System.Collections.Generic;
using System.Linq;

namespace Gnomeworks.Game;

// 0.49 (exploring 5): caves look and live like their name. A theme (data/caves.json "themes") names its caves and gives them a
// tint of the rock, other amounts of decoration, other monsters and an own guardian. Everything is worked out from the
// cave's id, in every process the same; the shape and the number of monsters stay as they were (CaveState.Killed counts on it).

/// <summary>Look and dwellers of some caves.</summary>
public sealed class CaveThemeDef
{
    public string Id { get; set; } = "";
    /// <summary>The names (CaveData.Names) of its caves.</summary>
    public List<string> Caves { get; set; } = new();
    /// <summary>Factors on red, green and blue of rock, stones and dripstones.</summary>
    public List<float> Tint { get; set; } = new();
    /// <summary>Colour of the soft light at the hero (red, green, blue).</summary>
    public List<float> Lantern { get; set; } = new();
    /// <summary>Factors on the amount of decoration by kind ("stalactite", "crystal" …; CaveDecoKind).</summary>
    public Dictionary<string, float> Decor { get; set; } = new();
    /// <summary>Colour of the torches' light; empty = a warm fire. A cold one burns with a blue flame.</summary>
    public List<float> Torch { get; set; } = new();
    /// <summary>Monsters instead of CaveData.Enemies (empty = those).</summary>
    public List<CaveEnemyDef> Enemies { get; set; } = new();
    /// <summary>The guardian instead of CaveBossDef.Kind (empty = that one); he fights with the same special attacks.</summary>
    public string Boss { get; set; } = "";
    /// <summary>His guards instead of CaveBossDef.Guards (null = those).</summary>
    public List<string> Guards { get; set; }
    /// <summary>More loot in the chest (its amounts grow with the level like the usual loot).</summary>
    public List<EnemyLoot> Bonus { get; set; } = new();

    readonly Dictionary<CaveDecoKind, float> _decor = new();

    public float DecorOf(CaveDecoKind kind) => _decor.TryGetValue(kind, out float f) ? f : 1f;

    static (float R, float G, float B) Rgb(List<float> c) => c is { Count: 3 } ? (c[0], c[1], c[2]) : (1f, 1f, 1f);
    public (float R, float G, float B) TintRgb => Rgb(Tint);
    public (float R, float G, float B)? LanternRgb => Lantern is { Count: 3 } ? Rgb(Lantern) : null;
    public (float R, float G, float B)? TorchRgb => Torch is { Count: 3 } ? Rgb(Torch) : null;

    /// <summary>After reading: no nulls, the decoration kinds parsed.</summary>
    public void Clean()
    {
        Caves ??= new();
        Enemies ??= new();
        Bonus ??= new();
        _decor.Clear();
        foreach (var (key, f) in Decor ?? new())
            if (Enum.TryParse<CaveDecoKind>(key, true, out var kind)) _decor[kind] = Math.Clamp(f, 0f, 20f);
    }
}

public static class CaveThemes
{
    /// <summary>The theme of a cave by its name, or null.</summary>
    public static CaveThemeDef Of(CaveData data, int id)
    {
        data ??= CaveDatabase.Data;
        if (data.Names is not { Count: > 0 } names || data.Themes is not { Count: > 0 } themes || id < 0) return null;
        string name = names[id % names.Count];
        return themes.FirstOrDefault(t => t.Caves.Contains(name));
    }

    /// <summary>The guardian's kind in caves of a theme (null = the plain ones).</summary>
    public static string BossKind(CaveData data, CaveThemeDef theme) =>
        !string.IsNullOrEmpty(theme?.Boss) && EnemyDatabase.Get(theme.Boss) != null ? theme.Boss : ((data ?? CaveDatabase.Data).Boss ?? new CaveBossDef()).Kind;

    /// <summary>The kind guards some cave.</summary>
    public static bool IsBoss(string kind) =>
        kind != null && (kind == CaveDatabase.Data.Boss?.Kind || CaveDatabase.Data.Themes.Any(t => t.Boss == kind));
}
