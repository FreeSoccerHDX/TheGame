using System;
using System.Collections.Generic;
using System.Linq;

namespace Gnomeworks.Game;

// 0.39 (user): every building costs twice as much wood ("item.wood" in "cost", data/buildings.json); planks, sticks and
// stone stay, and upgrades, training and recipes keep their prices. What a tear-down gives back must be what was paid:
// buildings and sites from before 0.39 (and the free first town centre) carry Building.OldPrice and give back the old
// wood amount below. Godot-free (also compiled into CoreTests).

/// <summary>What a placed building gives back when it is torn down, cancelled or replaced.</summary>
public static class BuildPriceRules
{
    const string Wood = "item.wood";

    /// <summary>The wood in the cost of every building type before 0.39 (mod buildings are not listed: their price did not change).</summary>
    public static readonly IReadOnlyDictionary<string, int> OldWood = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["building.campfire"] = 2, ["building.platform"] = 1, ["building.stairs"] = 1, ["building.town_center"] = 60,
        ["building.storehouse"] = 10, ["building.house"] = 15, ["building.school"] = 20, ["building.field"] = 10,
        ["building.mill"] = 15, ["building.fisher"] = 15, ["building.hunter"] = 20, ["building.gatherer"] = 12,
        ["building.forester"] = 15, ["building.woodcutter_hut"] = 12, ["building.mine"] = 40, ["building.well"] = 8,
        ["building.pasture"] = 30, ["building.coop"] = 15, ["building.ramp"] = 10, ["building.stone_ramp"] = 4,
        ["building.level_site"] = 4, ["building.waypoint"] = 2, ["building.palisade"] = 2, ["building.gate"] = 10,
        ["building.watchtower"] = 25, ["building.barracks"] = 40, ["building.archery_range"] = 50, ["building.stable"] = 120,
        ["building.war_academy"] = 50, ["building.laboratory"] = 30, ["building.toolmaker"] = 12, ["building.sawmill"] = 30,
        ["building.steam_engine"] = 40, ["building.deco_flowerbed"] = 1, ["building.deco_bench"] = 3, ["building.deco_lantern"] = 2,
        ["building.deco_barrels"] = 3, ["building.deco_signpost"] = 2, ["building.deco_scarecrow"] = 1, ["building.deco_flagpole"] = 3,
        ["building.weapon_smith"] = 30, ["building.portal"] = 40,
    };

    /// <summary>Material <paramref name="b"/> gives back: its cost, for a building paid before 0.39 with the old wood amount.</summary>
    public static List<BuildCost> Refund(Building b, BuildingDef def) =>
        b?.Rebuilt == true ? RuinRules.Cost(def) : b?.OldPrice == true ? OldCost(def) : def?.Cost ?? new List<BuildCost>();

    /// <summary>The cost of a building type as it was before 0.39 (never more than today, e.g. with a mod's cheaper price).</summary>
    public static List<BuildCost> OldCost(BuildingDef def) =>
        (def?.Cost ?? new List<BuildCost>()).Select(c => new BuildCost
        {
            Item = c.Item,
            Amount = c.Item == Wood && def.Id != null && OldWood.TryGetValue(def.Id, out int old) ? Math.Min(c.Amount, old)
                : def.Id == DefenseRules.StoneWall && StoneWallRules.OldCost.TryGetValue(c.Item ?? "", out int wall) ? Math.Min(c.Amount, wall) : c.Amount, // 0.40
        }).ToList();

    /// <summary>Marks every building of a world saved before 0.39 (called once, with the size conversion). Returns how many.</summary>
    public static int MarkOldPrices(IEnumerable<Building> buildings)
    {
        int n = 0;
        foreach (var b in buildings ?? Enumerable.Empty<Building>())
        {
            if (b.OldPrice || !OldWood.ContainsKey(b.Def ?? "")) continue;
            b.OldPrice = true;
            n++;
        }
        return n;
    }
}
