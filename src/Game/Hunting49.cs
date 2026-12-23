using System;
using System.Collections.Generic;

namespace Gnomeworks.Game;

/// <summary>
/// 0.49: the game belongs to the land, not to the hut. Hunting lodges whose areas overlap share the animals there: a lodge has
/// GameStock / GameRegenPerMinute of FoodRules divided by its crowd (1 + the covered shares of its area). Nothing is stored:
/// the crowd follows from the buildings, so old worlds and clients need nothing new. A lodge counts while it hunts
/// (its last kill is younger than the time its game needs to come back); an empty one takes nothing away.
/// </summary>
public static class HuntingRules
{
    /// <summary>Game seconds after the last kill in which a lodge still counts (the time a full stock needs to grow back).</summary>
    public const double ActiveSeconds = FoodRules.GameStock / FoodRules.GameRegenPerMinute * 60;

    /// <summary>The lodge hunted lately.</summary>
    public static bool Hunts(Building b, double now) =>
        b?.Def == FoodRules.Hunter && b.Construction == null && b.Food is { Stock: >= 0 } s && now - s.StockTime < ActiveSeconds;

    /// <summary>Over how many lodges the game of this one is spread (1 = it has the area alone, 2 = another one hunts all of it as well).</summary>
    public static double Crowd(Building b, IEnumerable<Building> all, double now)
    {
        double crowd = 1;
        if (b == null || all == null) return crowd;
        var (x, z) = ForestryRules.AreaCentre(b);
        double r = ForestryRules.AreaRadius(b);
        foreach (var o in all)
        {
            if (o == null || o.Id == b.Id || !Hunts(o, now)) continue;
            var (ox, oz) = ForestryRules.AreaCentre(o);
            crowd += Overlap(r, ForestryRules.AreaRadius(o), Math.Sqrt((x - ox) * (x - ox) + (z - oz) * (z - oz)));
        }
        return crowd;
    }

    /// <summary>Share (0..1) of a circle of radius <paramref name="r"/> that another one of radius <paramref name="other"/> covers, <paramref name="d"/> apart.</summary>
    public static double Overlap(double r, double other, double d)
    {
        if (r <= 0 || other <= 0 || d >= r + other) return 0;
        if (d <= Math.Abs(r - other)) return other >= r ? 1 : other * other / (r * r);
        double a = Math.Acos(Math.Clamp((d * d + r * r - other * other) / (2 * d * r), -1, 1));
        double c = Math.Acos(Math.Clamp((d * d + other * other - r * r) / (2 * d * other), -1, 1));
        double lens = r * r * (a - Math.Sin(2 * a) / 2) + other * other * (c - Math.Sin(2 * c) / 2);
        return Math.Clamp(lens / (Math.PI * r * r), 0, 1);
    }

    /// <summary>Most game in the area of a lodge and what comes back per minute, by its crowd.</summary>
    public static (double Max, double Regen) StockOf(double crowd) => (FoodRules.GameStock / Math.Max(1, crowd), FoodRules.GameRegenPerMinute / Math.Max(1, crowd));

    /// <summary>"Wild in der Umgebung: 12", with other lodges in the area also why it is less.</summary>
    public static string StatusText(Building b, IEnumerable<Building> all, double now)
    {
        double crowd = Crowd(b, all, now);
        var (max, regen) = StockOf(crowd);
        string text = $"Wild in der Umgebung: {(int)Math.Floor(FoodRules.StockLeft(b?.Food, max, regen, now))}";
        return crowd < 1.1 ? text : $"{text}\nAndere Jagdhütten jagen im selben Gebiet und bekommen einen Teil des Wilds. Weiter weg gibt es mehr.";
    }
}
