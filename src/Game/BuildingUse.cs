using System.Linq;

namespace Gnomeworks.Game;

/// <summary>What a click on a finished building does (0.13): which window opens and whether the player may put items in.</summary>
public enum BuildingUse
{
    /// <summary>Nothing to use (house, forester, platform, pole …): the hover shows only the name.</summary>
    None,
    /// <summary>Village window (town centre, storehouse: deposit, training).</summary>
    Village,
    /// <summary>Storage window of a chest or a fuel slot (items may be put in).</summary>
    Storage,
    /// <summary>Storage of a workplace (field, mill, fisher …): look and take out only, workers fill it.</summary>
    Produce,
    /// <summary>Machine window (furnace, saw).</summary>
    Machine,
    /// <summary>Crafting station window (workbench, campfire).</summary>
    Station,
    /// <summary>Research window (school, barracks, laboratory: every building that researches techs).</summary>
    Research,
    /// <summary>0.16: power building without other use (pole, lamp, water wheel): the building window with its network.</summary>
    Power,
    /// <summary>0.30 military: troop building without research (Schießstand): the troop window. The Kaserne stays Research (it also trains).</summary>
    Troops,
    /// <summary>0.32: the marker "Wegpunkt": the waypoint window (name, icon, sharing).</summary>
    Waypoint,
    /// <summary>0.37: a portal: the portal window (travel, Heimportal).</summary>
    Portal,
}

/// <summary>Rules of using buildings by hand (0.13; shared by the hover hint, Main.OpenBuildingWindow and the authority).</summary>
public static class BuildingUseRules
{
    public const string TextNoPutIn = "In dieses Gebäude kannst du nichts hineinlegen – das machen die Arbeiter";

    /// <summary>A workplace or production building: its storage is filled by workers and carriers only.</summary>
    public static bool IsWorkplace(BuildingDef def) => def != null && (def.WorkerSlots > 0 || def.Inputs != null);

    /// <summary>True if the player may put items into the building's storage by hand (chests, fuel slots), false for workplaces.</summary>
    public static bool AcceptsPlayerItems(BuildingDef def) => def != null && def.StorageSlots > 0 && !IsWorkplace(def);

    /// <summary>0.49: the inventory opens together with the window: the player keeps things or fuel here (elsewhere a button opens it).</summary>
    public static bool OpensInventory(BuildingDef def) => AcceptsPlayerItems(def);

    /// <summary>0.15: the forester takes saplings from the player (and gives them back).</summary>
    public const string TextOnlySaplings = "In den Förster kannst du nur Setzlinge legen";

    /// <summary>0.15: the player may put at least some items in by hand (chests, fuel slots; the forester: saplings).</summary>
    public static bool AcceptsSomePlayerItems(BuildingDef def) => AcceptsPlayerItems(def) || (def?.Id == FoodRules.Forester && def.StorageSlots > 0)
        || TakesInputs(def); // 0.34: production buildings take their inputs (grain into the mill …)

    /// <summary>0.34: a production building with "inputs" and a storage: the player may put those items in by hand.</summary>
    public static bool TakesInputs(BuildingDef def) => def != null && def.StorageSlots > 0 && def.Inputs != null && def.Inputs.Exists(i => i != null && !string.IsNullOrEmpty(i.Item));

    /// <summary>0.34: the refusal of an item that is not one of the building's inputs.</summary>
    public static string TextOnlyInputs(BuildingDef def) =>
        def?.Id == FoodRules.Forester ? TextOnlySaplings
        : $"In {def?.Name ?? "dieses Gebäude"} kannst du nur {string.Join(", ", (def?.Inputs ?? new()).Where(i => i != null && !string.IsNullOrEmpty(i.Item)).Select(i => ItemDatabase.NameOf(i.Item)))} legen";

    /// <summary>0.15: the player may put this item into the building by hand.</summary>
    public static bool AcceptsPlayerItem(BuildingDef def, string item)
    {
        if (AcceptsPlayerItems(def)) return true;
        if (TakesInputs(def) && def.Inputs.Exists(i => i != null && i.Item == item)) return true; // 0.34
        return def?.Id == FoodRules.Forester && def.StorageSlots > 0 && ForestryRules.IsSapling(item);
    }

    /// <summary>What a click on the finished building opens.</summary>
    public static BuildingUse UseOf(BuildingDef def)
    {
        if (def == null) return BuildingUse.None;
        if (WaypointRules.IsMarker(def)) return BuildingUse.Waypoint; // 0.32
        if (PortalRules.IsPortal(def)) return BuildingUse.Portal; // 0.37
        if (VillageRules.IsDropOff(def) || VillageRules.Trains(def)) return BuildingUse.Village;
        if (def.StorageSlots > 0) return IsWorkplace(def) ? BuildingUse.Produce : BuildingUse.Storage;
        if (MachineRules.IsMachine(def)) return BuildingUse.Machine;
        if (StationCraftRules.IsCraftStation(def)) return BuildingUse.Station;
        if (TechRules.IsResearchBuilding(def.Id)) return BuildingUse.Research; // 0.15: school, barracks, laboratory
        if (!SleepRules.IsHouse(def) /* 0.46: a house on the net keeps its house window */ && (def.PowerRange > 0 || def.PowerUse > 0 || def.PowerOutput > 0)) return BuildingUse.Power; // 0.16: network window
        if (MilitaryRules.TrainsTroops(def)) return BuildingUse.Troops; // 0.30 military: Schießstand
        return BuildingUse.None;
    }

    /// <summary>
    /// 0.38: a building without another use whose window still shows something (Main.OpenBuildingWindow opens the building
    /// window): the Holzfällerhütte (work area: radius, "Arbeitsbereich verschieben") and houses (who sleeps inside).
    /// Before 0.38 a click on them did nothing (playtest: "Holzfällerhütte nicht anklickbar").
    /// </summary>
    public static bool InfoWindow(BuildingDef def) => def != null && UseOf(def) == BuildingUse.None && !HeroWorkRules.CanWork(def)
        && (ForestryRules.AreaMovable(def.Id) || def.Population > 0 || HarbourRules.IsHarbour(def) /* 0.40: the harbour (HarbourSection) */ || WonderRules.Is(def)); // 0.46: WonderSection

    /// <summary>0.38: a click on the finished building opens a window (any use, a work building, a tower, a house, a work area).</summary>
    public static bool OpensWindow(BuildingDef def) => def != null && (UseOf(def) != BuildingUse.None || HeroWorkRules.CanWork(def)
        || DefenseRules.IsTower(def) || InfoWindow(def));

    /// <summary>Verb of the hover title ("Kiste – öffnen"), null = nothing to use.</summary>
    public static string Verb(BuildingDef def) => InfoWindow(def) ? "ansehen" : HeroWorkRules.CanWork(def) ? "öffnen" : MilitaryRules.TrainsTroops(def) ? "ausbilden" : UseOf(def) switch // 0.30: troop buildings "ausbilden"; 0.15: a work building opens its window ("Mitarbeiten" is a button there)
    {
        BuildingUse.Village => "verwalten",
        BuildingUse.Storage => "öffnen",
        BuildingUse.Produce => "Vorrat ansehen",
        BuildingUse.Machine => "bedienen",
        BuildingUse.Station => def.Station == "campfire" ? "kochen" : "herstellen",
        BuildingUse.Research => "forschen",
        BuildingUse.Power => "ansehen", // 0.16
        BuildingUse.Waypoint => "bearbeiten", // 0.32
        BuildingUse.Portal => "benutzen", // 0.37
        _ => null,
    };

    /// <summary>Noun for "Linksklick zum …" ("Öffnen", "Herstellen" …), null = nothing to use.</summary>
    public static string Noun(BuildingDef def) => InfoWindow(def) ? "Ansehen" : HeroWorkRules.CanWork(def) ? "Öffnen" : MilitaryRules.TrainsTroops(def) ? "Ausbilden" : UseOf(def) switch // 0.30: "Ausbilden"; 0.15: the window of the work building
    {
        BuildingUse.Village => "Verwalten",
        BuildingUse.Storage => "Öffnen",
        BuildingUse.Produce => "Ansehen",
        BuildingUse.Machine => "Bedienen",
        BuildingUse.Station => def.Station == "campfire" ? "Kochen" : "Herstellen",
        BuildingUse.Research => "Forschen",
        BuildingUse.Power => "Ansehen", // 0.16
        BuildingUse.Waypoint => "Bearbeiten", // 0.32
        BuildingUse.Portal => "Reisen", // 0.37
        _ => null,
    };
}
