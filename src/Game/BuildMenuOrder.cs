using System;
using System.Collections.Generic;
using System.Linq;

namespace Gnomeworks.Game;

/// <summary>
/// 0.40: the explicit order of the build menu cards inside their tab (playtest: "the order is odd"), by use and by age:
/// what a village needs first stands left, buildings that belong together stand side by side. The order in
/// data/buildings.json no longer matters. Buildings without an entry (mods, new ones) follow the listed ones of their
/// tab as before 0.40: player buildings, village buildings, the rest, each in data order.
/// </summary>
public static class BuildMenuOrder
{
    /// <summary>Category key → building ids in card order. An id that does not exist (any more) is skipped.</summary>
    public static readonly IReadOnlyDictionary<string, string[]> Lists = new Dictionary<string, string[]>
    {
        // Player: store, then the stations by age; the two benches side by side.
        ["Lager"] = new[] { "building.chest", "building.workbench", "building.campfire", "building.weapon_bench", "building.furnace", "building.saw" },
        // Ways on the ground, then up: platform and its stairs, earth ramp, stone stairs and ramp; tools last.
        ["Wege"] = new[] { "building.path", "building.level_site", "building.platform", "building.stairs", "building.ramp", "building.stone_stairs", "building.stone_ramp", "building.waypoint" },
        ["Dorf"] = new[] { "building.town_center", "building.house", "building.longhouse", "building.stone_house", "building.tenement", "building.apartment_block", "building.storehouse", "building.drone_port", "building.school", "building.laboratory", "building.portal", "building.wonder" },
        // Water and collected food (no chain), then grain → bread, then the animals.
        ["Nahrung"] = new[] { "building.well", "building.gatherer", "building.hunter", "building.field", "building.mill", "building.coop", "building.pasture", "building.greenhouse" },
        ["Wasser"] = new[] { "building.fisher", "building.pier", "building.harbour" },
        // Wood chain, tools, stone and ore, weapons, then charcoal → iron.
        ["Produktion"] = new[] { "building.woodcutter_hut", "building.forester", "building.toolmaker", "building.weapon_smith", "building.weaving_mill", "building.mechanics_workshop", "building.factory", "building.sawmill", "building.mine", "building.drill", "building.charcoal_kiln", "building.smelter", "building.brickworks", "building.blast_furnace" },
        // The player's own list (playtest 0.39).
        ["Verteidigung"] = new[]
        {
            "building.wattle_fence", "building.palisade", "building.watchtower", "building.gate", "building.stone_wall", "building.stone_tower", "building.cannon_tower", "building.tesla_tower", "building.stone_gate",
            "building.archery_range", "building.barracks", "building.stable", "building.castle", "building.war_academy",
        },
        // Generators by size, the net, then what uses it.
        ["Energie"] = new[] { "building.burner_generator", "building.water_wheel", "building.steam_engine", "building.power_plant", "building.power_pole", "building.power_pylon", "building.lamp" },
    };

    static readonly Dictionary<string, int> Index = Lists.SelectMany(l => l.Value.Select((id, i) => (id, i))).ToDictionary(x => x.id, x => x.i);

    /// <summary>The place of a building in its tab; int.MaxValue = not listed (after the listed ones).</summary>
    public static int Place(BuildingDef def) =>
        def != null && Index.TryGetValue(def.Id, out int i) && Lists.TryGetValue((def.Category ?? "").Trim(), out var list) && i < list.Length && list[i] == def.Id ? i : int.MaxValue;

    /// <summary>All buildings in card order (per tab; tabs are mixed, the menu shows one at a time).</summary>
    public static IEnumerable<BuildingDef> Sort(IEnumerable<BuildingDef> defs) => defs.OrderBy(Place).ThenBy(BuildingRoleRules.Order);
}
