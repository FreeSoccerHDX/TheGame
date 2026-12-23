using System;
using System.Collections.Generic;
using System.Globalization;

namespace Gnomeworks.Game;

// 0.36 (agent D, playtest feedback): small German display texts shared by several windows. Godot-free (CoreTests).
// - "Nahrung pro Stück: 10" for every food item (inventory, stockpile, herd, gatherer … tooltips).
// - Where a worker is while he is inside a building ("Im Turm", "In der Mühle" instead of always "In der Mine").
// - The hero's health change per second for the "Leben" bar ("+0,1/s"; nothing while it does not change).
// - The population line of the top bar in one colour ("Arbeiter 15 · Soldaten 1 · Plätze 16/20"; 0.42: the bar shows numbers and symbols).
public static class DisplayTexts
{
    static readonly CultureInfo German = global::Gnomeworks.Game.GermanFormat.Culture;

    // ---------------------------------------------------------------- food per piece

    /// <summary>"Nahrung pro Stück: 10" for a food item (its points in the village stockpile), "" for anything else.</summary>
    public static string FoodPerPiece(string item)
    {
        int v = VillageRules.IsFood(item) ? VillageRules.FoodValue(item) : 0;
        return v > 0 ? $"Nahrung pro Stück: {v}" : "";
    }

    /// <summary>Appends <see cref="FoodPerPiece"/> as a new line when the item is food.</summary>
    public static string WithFoodPerPiece(string text, string item)
    {
        string f = FoodPerPiece(item);
        if (f.Length == 0 || (text ?? "").Contains(f)) return text ?? "";
        return string.IsNullOrEmpty(text) ? f : text + "\n" + f;
    }

    // ---------------------------------------------------------------- inside a building

    static readonly Dictionary<string, string> Inside = new()
    {
        ["building.town_center"] = "Im Dorfzentrum",
        ["building.storehouse"] = "Im Lager",
        ["building.house"] = "Im Haus",
        ["building.longhouse"] = "Im Langhaus",
        ["building.stone_house"] = "Im Steinhaus",
        ["building.tenement"] = "Im Mietshaus", // 0.46
        ["building.apartment_block"] = "Im Wohnblock",
        ["building.school"] = "In der Schule",
        ["building.mill"] = "In der Mühle",
        ["building.fisher"] = "Auf dem Wasser",
        ["building.hunter"] = "In der Jagdhütte",
        ["building.gatherer"] = "In der Sammlerhütte",
        ["building.forester"] = "Im Försterhaus",
        ["building.mine"] = "In der Mine",
        ["building.drill"] = "Am Bohrturm", // 0.46
        ["building.well"] = "Am Brunnen",
        ["building.pasture"] = "Auf der Weide",
        ["building.coop"] = "Im Hühnerstall",
        ["building.barracks"] = "In der Kaserne",
        ["building.archery_range"] = "Im Schießstand",
        ["building.stable"] = "Im Stall",
        ["building.castle"] = "In der Burg",
        ["building.laboratory"] = "Im Labor",
        ["building.toolmaker"] = "Beim Werkzeugmacher",
        ["building.sawmill"] = "Im Sägewerk",
        ["building.steam_engine"] = "An der Dampfmaschine",
        ["building.power_plant"] = "Im Kraftwerk",
        ["building.weapon_smith"] = "In der Waffenschmiede",
        ["building.woodcutter_hut"] = "In der Holzfällerhütte",
        ["building.smelter"] = "In der Schmelze", // 0.39
        ["building.charcoal_kiln"] = "In der Köhlerei",
        ["building.brickworks"] = "In der Ziegelei", // 0.45
        ["building.weaving_mill"] = "In der Weberei",
        ["building.mechanics_workshop"] = "In der Mechanikwerkstatt", // 0.46
        ["building.blast_furnace"] = "Am Hochofen",
        ["building.factory"] = "In der Fabrik",
        ["building.greenhouse"] = "Im Gewächshaus", // 0.49
        ["building.harbour"] = "Im Hafen", // 0.40
    };

    /// <summary>
    /// 0.36: the label of a worker inside a building by its type: "Im Turm" (archers in a tower), "In der Mine",
    /// "Im Haus" (asleep is said by SleepRules), "In der Mühle" …; unknown types "Im Gebäude „Name“".
    /// </summary>
    public static string InsideText(BuildingDef def)
    {
        if (def == null) return "Im Gebäude";
        if (DefenseRules.IsTower(def)) return "Im Turm";
        if (MineRules.IsMine(def)) return "In der Mine";
        if (Inside.TryGetValue(def.Id, out var text)) return text;
        return string.IsNullOrWhiteSpace(def.Name) ? "Im Gebäude" : $"Im Gebäude „{def.Name}“";
    }

    // ---------------------------------------------------------------- health per second

    /// <summary>
    /// 0.36: the hero's health change in health units (0..100) per second, as PlayerVitals.UpdateHealth applies it:
    /// loss while food or water is empty, regeneration while both are above HealthRegenAbove and health is not full.
    /// </summary>
    public static float HealthPerSecond(PlayerVitals v, Balancing b)
    {
        if (v == null) return 0f;
        b ??= Balancing.Current;
        int empty = (v.Food <= 0f ? 1 : 0) + (v.Water <= 0f ? 1 : 0);
        if (empty > 0) return v.Health > b.HealthMinimum ? -b.HealthLossPerSecond * 0.5f * empty : 0f;
        if (v.Health <= 0f) return 0f; // down (GameAuthority.HeroDown.cs)
        float meal = v.MealWorks && v.Health < PlayerVitals.Max ? v.MealRegen : 0f; // 0.40: MealBuff.cs
        if (v.Food > b.HealthRegenAbove && v.Water > b.HealthRegenAbove && v.Health < PlayerVitals.Max) return b.HealthRegenPerSecond + meal;
        return meal;
    }

    /// <summary>"+0,1/s", "−0,5/s" (points of the shown bar per second; <paramref name="scale"/> = shown max / 100); "" at 0.</summary>
    public static string RateText(float perSecond, float scale = 1f)
    {
        float r = perSecond * (scale > 0f && float.IsFinite(scale) ? scale : 1f);
        if (!float.IsFinite(r) || Math.Abs(r) < 0.005f) return "";
        string n = Math.Abs(r) >= 10f ? Math.Abs(r).ToString("0", German) : Math.Abs(r) >= 0.1f ? Math.Abs(r).ToString("0.#", German) : Math.Abs(r).ToString("0.##", German);
        return (r > 0 ? "+" : "−") + n + "/s";
    }

    // ---------------------------------------------------------------- population line

    /// <summary>"Arbeiter 15 · Plätze 15/20", with soldiers "Arbeiter 14 · Soldaten 1 · Plätze 15/20" – the places count both (0.42: used/all).</summary>
    public static string Population(int workers, int soldiers, int cap)
    {
        int w = Math.Max(0, workers - Math.Max(0, soldiers));
        return soldiers > 0 ? $"Arbeiter {w} · Soldaten {soldiers} · Plätze {workers}/{cap}" : $"Arbeiter {w} · Plätze {workers}/{cap}";
    }

    // ---------------------------------------------------------------- idle workers

    /// <summary>"Untätige Arbeiter: 0" (always shown so the right column stays still).</summary>
    public static string IdleText(int count) => $"Untätige Arbeiter: {count}";

    /// <summary>0.49: the workers that have work, but the store is full.</summary>
    public static string WaitingText(int count) => count == 1 ? "1 Arbeiter wartet, weil das Lager voll ist." : $"{count} Arbeiter warten, weil das Lager voll ist.";
}
