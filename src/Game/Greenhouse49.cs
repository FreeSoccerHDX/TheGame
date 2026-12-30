namespace Gnomeworks.Game;

/// <summary>
/// 0.49: the Gewächshaus (building.greenhouse, age.gnometech, research "Gewächshausbau"): the food of a big town in the last
/// age. Runs like the workshops (Smelting.cs): the gardeners work inside, a batch turns grain (seed and compost) into apples,
/// the same in summer and winter, and only with power (BuildingDef.RequiresPower).
/// One gardener makes 6 apples a minute (72 Nahrung) before "production.speed"; a hunter with an area of his own 30.
/// </summary>
public static class GreenhouseRules
{
    public const string Id = "building.greenhouse", Tech = "tech.greenhouse";
    public const int GrainPerBatch = 2, ApplesPerBatch = 10; // 0.52.1: 6 before, an apple feeds less
    public const double BatchSeconds = 60;
    public const string TextNoGrain = "Wartet auf Getreide", TextWork = "Pflegt und pflückt unter Glas";
    public const string TextDetail = "Hier wächst es im Winter so schnell wie im Sommer. Getreide liefert ein Feld.";

    public static readonly SmeltProcess Process = new(Id, FoodRules.Grain, GrainPerBatch, FoodRules.Apple, ApplesPerBatch, BatchSeconds, false);
}
