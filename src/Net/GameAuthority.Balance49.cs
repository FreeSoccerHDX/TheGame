using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.49 (package K) yields: what research and neighbours do to fields and hunting lodges (rules: Food.cs, Hunting49.cs).
public sealed partial class GameAuthority
{
    /// <summary>Factor of the harvest of a field ("field.yield": Dreifelderwirtschaft, mods).</summary>
    double FieldYieldFactor(Building b) => ModifierFactor(VillageRules.TeamOf(b), TechRules.KeyFieldYield);

    /// <summary>Fish or game a hut can take: the game is shared by the lodges of an area.</summary>
    (double Max, double Regen) TripStockOf(Building b) =>
        b.Def == FoodRules.Hunter ? HuntingRules.StockOf(HuntingRules.Crowd(b, Buildings?.All, Changes.Now)) : FoodRules.StockOf(b.Def);
}
