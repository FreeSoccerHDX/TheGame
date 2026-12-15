using System;
using System.Collections.Generic;
using System.Globalization;

namespace Gnomeworks.Game;

/// <summary>
/// 0.40 (playtest): eating lets the hero's health recover faster for a short time. The authority starts the buff when
/// the hero eats (GameAuthority.Vitals.cs) and PlayerVitals.UpdateHealth applies it; it is saved with the player's
/// vitals. Better meals work a little stronger and longer. It never stacks: the same or a better meal starts the time
/// anew, a weaker snack leaves a better running meal alone. Godot-free.
/// </summary>
public static class MealRules
{
    /// <summary>Shortest and longest time of the buff (s).</summary>
    public const float MinSeconds = 20f, MaxSeconds = 30f;
    /// <summary>Health per second of the weakest food and how much each point of "Sättigung" adds.</summary>
    public const float BaseRegen = 0.2f, RegenPerFood = 0.01f;
    /// <summary>Upper limit of the extra health per second (also for mod items and damaged saves).</summary>
    public const float MaxRegen = 0.6f;

    static readonly CultureInfo German = global::Gnomeworks.Game.GermanFormat.Culture;

    /// <summary>Seconds and extra health per second of a food item; (0, 0) when it is no meal (drinks).</summary>
    public static (float Seconds, float Regen) Of(ItemDef def)
    {
        if (def == null || !(def.Food > 0f)) return (0f, 0f);
        float food = Math.Min(def.Food, PlayerVitals.Max);
        return (Math.Clamp(18f + food * 0.4f, MinSeconds, MaxSeconds), Math.Min(MaxRegen, BaseRegen + food * RegenPerFood));
    }

    /// <summary>The hero ate <paramref name="def"/>: starts or refreshes the buff (no stacking). True when it changed.</summary>
    public static bool Eat(PlayerVitals v, ItemDef def)
    {
        var (seconds, regen) = Of(def);
        if (v == null || seconds <= 0f || seconds * regen < v.MealSeconds * v.MealRegen) return false;
        v.SetMeal(seconds, regen);
        return true;
    }

    /// <summary>"+0,3/s".</summary>
    public static string RegenText(float regen) => "+" + regen.ToString("0.##", German) + "/s";

    /// <summary>Tooltip rows of a food item ("Heilung" | "+0,32 Leben/s, 23 s lang"); none for drinks.</summary>
    public static IEnumerable<TableRow> Rows(ItemDef def)
    {
        var (seconds, regen) = Of(def);
        if (seconds > 0f) yield return new TableRow("Heilung", $"+{regen.ToString("0.##", German)} Leben/s, {seconds.ToString("0", German)} s lang", RowTone.Good);
    }
}
