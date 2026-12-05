namespace ModularSandbox.Game;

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
    /// <summary>Research window (school).</summary>
    Research,
}

/// <summary>Rules of using buildings by hand (0.13; shared by the hover hint, Main.OnBuildingUsed and the authority).</summary>
public static class BuildingUseRules
{
    public const string TextNoPutIn = "In dieses Gebäude kannst du nichts hineinlegen – das machen die Arbeiter";

    /// <summary>A workplace or production building: its storage is filled by workers and carriers only.</summary>
    public static bool IsWorkplace(BuildingDef def) => def != null && (def.WorkerSlots > 0 || def.Inputs != null);

    /// <summary>True if the player may put items into the building's storage by hand (chests, fuel slots), false for workplaces.</summary>
    public static bool AcceptsPlayerItems(BuildingDef def) => def != null && def.StorageSlots > 0 && !IsWorkplace(def);

    /// <summary>What a click on the finished building opens.</summary>
    public static BuildingUse UseOf(BuildingDef def)
    {
        if (def == null) return BuildingUse.None;
        if (VillageRules.IsDropOff(def) || VillageRules.Trains(def)) return BuildingUse.Village;
        if (def.StorageSlots > 0) return IsWorkplace(def) ? BuildingUse.Produce : BuildingUse.Storage;
        if (MachineRules.IsMachine(def)) return BuildingUse.Machine;
        if (StationCraftRules.IsCraftStation(def)) return BuildingUse.Station;
        if (def.Id == "building.school") return BuildingUse.Research;
        return BuildingUse.None;
    }

    /// <summary>Verb of the hover title ("Kiste – öffnen"), null = nothing to use.</summary>
    public static string Verb(BuildingDef def) => HeroWorkRules.CanWork(def) ? "mitarbeiten" : UseOf(def) switch // 0.13: the hero works there (HeroWork.cs)
    {
        BuildingUse.Village => "verwalten",
        BuildingUse.Storage => "öffnen",
        BuildingUse.Produce => "Vorrat ansehen",
        BuildingUse.Machine => "bedienen",
        BuildingUse.Station => def.Station == "campfire" ? "kochen" : "herstellen",
        BuildingUse.Research => "forschen",
        _ => null,
    };

    /// <summary>Noun for "Linksklick zum …" ("Öffnen", "Herstellen" …), null = nothing to use.</summary>
    public static string Noun(BuildingDef def) => HeroWorkRules.CanWork(def) ? "Mitarbeiten" : UseOf(def) switch // 0.13
    {
        BuildingUse.Village => "Verwalten",
        BuildingUse.Storage => "Öffnen",
        BuildingUse.Produce => "Ansehen",
        BuildingUse.Machine => "Bedienen",
        BuildingUse.Station => def.Station == "campfire" ? "Kochen" : "Herstellen",
        BuildingUse.Research => "Forschen",
        _ => null,
    };
}
