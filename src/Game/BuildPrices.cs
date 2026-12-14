using System.Collections.Generic;

namespace Gnomeworks.Game;

/// <summary>What a placed building gives back when it is torn down, cancelled or replaced.</summary>
public static class BuildPriceRules
{
    /// <summary><see cref="Building.Owner"/> of the town centre every team starts with.</summary>
    public const string Given = "village";

    /// <summary>The material that was paid; half for a rebuilt ruin and for the town centre the village got for free.</summary>
    public static List<BuildCost> Refund(Building b, BuildingDef def) =>
        b?.Rebuilt == true || b?.Owner == Given && b.Def == VillageRules.TownCenter ? RuinRules.Cost(def) : def?.Cost ?? new List<BuildCost>();
}
