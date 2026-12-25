using System;
using System.Collections.Generic;
using System.Linq;

namespace Gnomeworks.Game;

// 0.46 economy of the ages Mechanik to Elektrozeit (package A).
// Mechanikwerkstatt (building.mechanics_workshop): iron bars + planks -> Zahnräder (item.gear). Hochofen (building.blast_furnace):
// iron bars + coal -> Stahl (item.steel). Fabrik (building.factory): gears, steel or (from the Elektrozeit) Leuchtspulen
// (item.coil) in big batches; the player picks one in the window (Building.Product, BuildingSettingsCommand.Product).
// All three run the code of the Schmelze (SmeltProcess in Smelting.cs, GameAuthority.Smelting.cs) with two materials.
// The authority's side of the choice is GameAuthority.Factory46.cs, the models are in src/World/IndustryModels46.cs.

/// <summary>Ids of the late workshops and their goods.</summary>
public static class IndustryRules46
{
    public const string Mechanics = "building.mechanics_workshop", BlastFurnace = "building.blast_furnace", Factory = "building.factory";
    public const string Gear = "item.gear", Steel = "item.steel", Coil = "item.coil";
}

/// <summary>What the Fabrik makes and the player's choice.</summary>
public static class FactoryRules
{
    /// <summary>The age from which the Fabrik makes Leuchtspulen.</summary>
    public const string CoilAge = "age.electric";
    const string Bar = IronRules.Bar, Planks = SawmillRules.Planks;

    /// <summary>The series of the Fabrik; the first is the default. No product is a material of another one (leftovers go back to the store).</summary>
    public static readonly IReadOnlyList<SmeltProcess> Series = new[]
    {
        new SmeltProcess(IndustryRules46.Factory, Bar, 3, IndustryRules46.Gear, 8, 24, false, Planks, 6),
        new SmeltProcess(IndustryRules46.Factory, Bar, 6, IndustryRules46.Steel, 5, 24, false, SmeltRules.Coal, 4),
        new SmeltProcess(IndustryRules46.Factory, Bar, 4, IndustryRules46.Coil, 3, 24, false, CraftRules45.Brick, 2, OreMapRules.Gold, 1), // 0.51: gold for the wire
    };

    public static bool Is(string defId) => defId == IndustryRules46.Factory;

    /// <summary>The series a Fabrik runs now.</summary>
    public static SmeltProcess Current(Building b) => Series.FirstOrDefault(p => p.Output == b?.Product) ?? Series[0];

    /// <summary>Why this product cannot be chosen yet (German); null = it can.</summary>
    public static string Lock(string item, int teamAge) =>
        item == IndustryRules46.Coil && teamAge < TechDatabase.AgeIndex(CoilAge) ? $"ab {TechDatabase.GetAge(CoilAge)?.Name ?? CoilAge}" : null;

    /// <summary>Something in the Fabrik that the chosen series does not use (the product was changed): it goes back to the store.</summary>
    public static bool Leftover(Building b, string item) => Is(b?.Def) && item != null && item != Current(b).Output && Current(b).Need(item) == 0;

    /// <summary>Chooses a product; the unfinished batch starts anew (its material still lies there). True = changed.</summary>
    public static bool Choose(Building b, string item, int teamAge)
    {
        if (!Is(b?.Def) || Series.All(p => p.Output != item) || Current(b).Output == item || Lock(item, teamAge) != null) return false;
        b.Product = item;
        if (b.Food != null) b.Food.Progress = 0;
        return true;
    }
}
