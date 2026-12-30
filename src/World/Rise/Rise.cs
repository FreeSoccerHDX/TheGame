using System;
using Godot;

namespace Gnomeworks.World;

// 0.52.1: buildings that visibly grow with every upgrade. Each has a file of its own in this folder: it draws the whole
// building for a Look. The first level stands small on its plot, the last one fills it and is much higher; every line
// of upgrades (Ausbau, Lagerplatz, Laden, Fokus) changes another part of the building.
static partial class Look48
{
    static Func<Look, Node3D> RiseOf(string id) => Plain(id) switch
    {
        "mill" => MillRise,
        "fisher" => FisherRise,
        "hunter" => HunterRise,
        "gatherer" => GathererRise,
        "forester" => ForesterRise,
        "woodcutter_hut" => WoodcutterRise,
        "mine" => MineRise,
        "drill" => DrillRise,
        "well" => WellRise,
        "pasture" => PastureRise,
        "coop" => CoopRise,
        "watchtower" => WatchtowerRise,
        "stone_tower" => StoneTowerRise,
        "cannon_tower" => CannonTowerRise,
        "toolmaker" => ToolmakerRise,
        "sawmill" => SawmillRise,
        "steam_engine" => SteamEngineRise,
        "power_plant" => PowerPlantRise,
        "weapon_smith" => WeaponSmithRise,
        "charcoal_kiln" => CharcoalKilnRise,
        "smelter" => SmelterRise,
        "mechanics_workshop" => MechanicsWorkshopRise,
        "blast_furnace" => BlastFurnaceRise,
        "factory" => FactoryRise,
        "brickworks" => BrickworksRise,
        "weaving_mill" => WeavingMillRise,
        "greenhouse" => GreenhouseRise,
        "harbour" => HarbourRise,
        "house" => HouseRise,
        "longhouse" => LonghouseRise,
        "stone_house" => StoneHouseRise,
        "tenement" => TenementRise,
        "apartment_block" => ApartmentBlockRise,
        "storehouse" => StorehouseRise,
        "town_center" => TownCentreRise,
        "burner_generator" => BurnerGeneratorRise,
        "drone_port" => DronePortRise,
        "portal" => PortalRise,
        "wonder" => WonderRise,
        _ => null,
    };

    /// <summary>Is the building drawn anew for every look?</summary>
    public static bool Rises(string id) => RiseOf(id) != null;

    public static Node3D Rise(string id, Look look) => RiseOf(id)(look);
}
