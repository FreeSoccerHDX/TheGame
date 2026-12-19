using System;

namespace Gnomeworks.Game;

// 0.45 economy of the age Handwerk (agent F).
// Ziegelei (building.brickworks, tech.masonry): 3 stone -> 2 Steinziegel (item.stone_brick, the item of the hero's furnace) with
// fuel like the Schmelze. Weberei (building.weaving_mill): 2 wool -> 1 cloth, no fuel. Both run the code of the Schmelze
// (SmeltProcess in Smelting.cs, GameAuthority.Smelting.cs); the models are in src/World/CraftModels45.cs.
//
// Tools in workshops ("Hammer"): a worker employed in a closed workshop takes a hammer of the village stock (tool slot 3) and
// works faster; it wears by one per SecondsPerWear of work and breaks like every tool. Without one the work goes on at the
// normal speed. The Werkzeugmacher makes hammers on demand: of stone (tech.shop_tools), of iron while the village has bars
// (tech.iron_tools). The authority's side is GameAuthority.ShopTools45.cs.

/// <summary>Ids of the brickworks and the weaving mill.</summary>
public static class CraftRules45
{
    public const string Brickworks = "building.brickworks", Weaving = "building.weaving_mill";
    public const string Stone = "item.stone", Brick = "item.stone_brick", Wool = HerdRules.Wool, Cloth = "item.cloth", ClothVest = "item.cloth_vest";
}

/// <summary>Numbers and texts of the tools in workshops.</summary>
public static class ShopToolRules
{
    /// <summary>Tool class of the workshops' tool and its slot (UnitRules.ToolSlotClass).</summary>
    public const string Class = "hammer";
    public const int Slot = 3;
    public const string StoneHammer = "item.stone_hammer", IronHammer = "item.iron_hammer";
    /// <summary>The tech that teaches the workshops to use tools.</summary>
    public const string Tech = "tech.shop_tools", IronTech = "tech.iron_tools";
    /// <summary>Faster work per point of tool power (stone 1 = +20 %, iron 2 = +40 %).</summary>
    public const double SpeedPerPower = 0.2;
    /// <summary>Seconds of work that wear the tool by one.</summary>
    public const double SecondsPerWear = 4;

    /// <summary>Workshops whose workers use a tool (the Werkzeugmacher has his own).</summary>
    public static bool UsesTool(string defId) => defId is FoodRules.Mill or SawmillRules.Sawmill or WeaponRules.Smith || SmeltRules.Is(defId);

    public static bool IsShopTool(string item) => item != null && ItemDatabase.Get(item)?.ToolClass == Class;

    /// <summary>The team may make the tool: every tech that lists it in "unlocks" is researched.</summary>
    public static bool Known(TechTeamData t, string item)
    {
        foreach (var tech in TechDatabase.UnlockedBy(item))
            if (t?.Has(tech) != true) return false;
        return true;
    }

    /// <summary>The tech still missing for a tool, null = none.</summary>
    public static string MissingTech(TechTeamData t, string item)
    {
        foreach (var tech in TechDatabase.UnlockedBy(item))
            if (t?.Has(tech) != true) return tech;
        return null;
    }

    /// <summary>Times the normal speed with this tool in the hand (null = none: normal).</summary>
    public static double Speed(ItemDef tool) => tool == null ? 1 : 1 + SpeedPerPower * Math.Max(0, tool.ToolPower);

    static string Percent(ItemDef tool) => $"+{Math.Round((Speed(tool) - 1) * 100):0} %";

    /// <summary>Tooltip line of a hammer ("" for other items).</summary>
    public static string TooltipText(ItemDef def) => def?.ToolClass == Class ? $"Arbeiter in Betrieben: {Percent(def)} Tempo" : "";

    /// <summary>"Werkzeug: 1 von 2 (+20 %)" for the window of a workshop.</summary>
    public static string WindowText(int with, int employed, ItemDef best) =>
        employed <= 0 ? "" : with <= 0 ? "Werkzeug: keins (normales Tempo)" : with == 1 && employed == 1 ? $"Werkzeug: {best.Name} ({Percent(best)} Tempo)" : $"Werkzeug: {with} von {employed} ({Percent(best)} Tempo)";
}
