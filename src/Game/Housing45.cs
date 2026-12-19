using System;
using System.Collections.Generic;
using System.Linq;

namespace Gnomeworks.Game;

// 0.45 housing (plan43, package E). "housing" of a building type (data/buildings.json):
//   levels  the house can be upgraded in place: one entry per level (the first = as built) with name, places, the age
//           it needs, materials and seconds of work. Hütte 5 -> Haus 7 -> Großes Haus 9. State: Building.Tier, the 0.15
//           upgrade does the rest (UpgradeRules/UpgradeLines ask here).
//   foods   the residents want so many kinds of food in the stockpile (0 = do not care),
//   well    and a finished well of their team within Balancing.HouseWellRadius,
//   power   0.46: and electricity: the house draws "powerUse" from the net and wants at least PowerShare of it (Building.Power,
//           the share the authority sends for every consumer). Without it only the bonus goes, the beds stay.
// House bonus: who slept the night in a house works Balancing.HouseWorkBonus faster that day (Unit.Rested, SleptDay;
// authority: GameAuthority.Housing45.cs). Unmet needs only take the bonus away. Client and authority use the same
// rules on the same data (stockpile, buildings), so nothing about the needs goes over the network. Godot-free.

/// <summary>"housing" of a building type: levels and needs of a house.</summary>
public sealed class HousingDef
{
    public List<HouseLevelDef> Levels { get; set; }
    /// <summary>Kinds of food that have to lie in the stockpile for the house bonus (0 = no need).</summary>
    public int Foods { get; set; }
    /// <summary>The house bonus needs a well nearby.</summary>
    public bool Well { get; set; }
    /// <summary>0.46: the house bonus needs electricity (the building's "powerUse").</summary>
    public bool Power { get; set; }
}

/// <summary>One level of a house that can be upgraded.</summary>
public sealed class HouseLevelDef
{
    public string Name { get; set; }
    public int Places { get; set; }
    /// <summary>Age the team has to reach for this level (none = the first).</summary>
    public string Age { get; set; }
    public List<BuildCost> Cost { get; set; } = new();
    public float Seconds { get; set; } = 20f;
}

/// <summary>One need of a house: text, met or not, what is missing.</summary>
public readonly record struct HouseNeed(string Text, bool Met, string Missing);

public static class HousingRules
{
    public const string Longhouse = "building.longhouse", StoneHouse = "building.stone_house";
    public const string Tenement = "building.tenement", ApartmentBlock = "building.apartment_block"; // 0.46
    /// <summary>0.46: share of the wanted power from which the need counts as met (a short dip of the net costs nobody the bonus).</summary>
    public const float PowerShare = 0.5f;

    public static double WorkBonus => Math.Clamp(Balancing.Current.HouseWorkBonus, 0f, 1f);
    public static double WellRadius => Math.Max(0f, Balancing.Current.HouseWellRadius);

    /// <summary>A house that is upgraded level by level.</summary>
    public static bool HasLevels(BuildingDef def) => def?.Housing?.Levels is { Count: > 1 };

    /// <summary>The house levels (at most those the upgrade system knows).</summary>
    public static int MaxLevel(BuildingDef def) => HasLevels(def) ? Math.Min(UpgradeRules.MaxLevel, def.Housing.Levels.Count) : 1;

    /// <summary>The definition of a level (1 = as built), null = the type has no such level.</summary>
    public static HouseLevelDef LevelOf(BuildingDef def, int level) =>
        HasLevels(def) && level >= 1 && level <= MaxLevel(def) ? def.Housing.Levels[level - 1] : null;

    static HouseLevelDef Now(Building b, BuildingDef def) => HasLevels(def) ? LevelOf(def, Math.Min(UpgradeRules.Level(b), MaxLevel(def))) : null;

    /// <summary>Population the building gives at its level (also the town centre's; a house: its sleeping places).</summary>
    public static int Places(Building b, BuildingDef def) => Math.Max(0, Now(b, def)?.Places ?? def?.Population ?? 0);

    /// <summary>The building's name at its level ("Haus"), for other buildings the type's name.</summary>
    public static string NameOf(Building b, BuildingDef def) => Now(b, def)?.Name is { Length: > 0 } name ? name : def?.Name ?? b?.Def ?? "";

    /// <summary>Why the team's age does not allow the level yet (null = it does).</summary>
    public static string AgeProblem(BuildingDef def, int toLevel, int teamAge)
    {
        string age = LevelOf(def, toLevel)?.Age;
        return string.IsNullOrEmpty(age) || TechDatabase.AgeIndex(age) <= teamAge ? null : $"Benötigt: Zeitalter {TechRules.AgeName(age)}";
    }

    /// <summary>"Wohnplätze 5 → 7" for the next level.</summary>
    public static string EffectText(Building b, Building next, BuildingDef def) => $"Wohnplätze {Places(b, def)} → {Places(next, def)}";

    // ---------------------------------------------------------------- needs

    public static bool HasNeeds(BuildingDef def) => def?.Housing is { } h && (h.Foods > 0 || h.Well || h.Power);

    /// <summary>Kinds of food in the team's stockpile.</summary>
    public static int FoodKinds(VillageStore store, int team)
    {
        int n = 0;
        if (store != null)
            foreach (var item in VillageRules.FoodItems())
                if (store.RawCount(team, item) > 0) n++;
        return n;
    }

    /// <summary>A finished well of the house's team stands within <see cref="WellRadius"/> of the house (from wall to wall).</summary>
    public static bool WellNear(Building house, BuildingDef def, IEnumerable<Building> buildings)
    {
        if (house == null) return false;
        int team = VillageRules.TeamOf(house);
        var f = house.GetFootprint(def);
        double reach = WellRadius + Math.Min(f.W, f.D) * 0.5;
        foreach (var b in buildings ?? Enumerable.Empty<Building>())
            if (b.Def == VillageRules.Well && b.Construction == null && VillageRules.TeamOf(b) == team
                && b.GetFootprint().DistanceTo(f.CenterX, f.CenterZ) <= reach) return true;
        return false;
    }

    /// <summary>The needs of a house with their state (empty for houses without needs).</summary>
    public static List<HouseNeed> Needs(Building house, BuildingDef def, IEnumerable<Building> buildings, VillageStore store)
    {
        var list = new List<HouseNeed>();
        if (house == null || !HasNeeds(def)) return list;
        if (def.Housing.Foods is > 0 and var want)
        {
            int have = FoodKinds(store, VillageRules.TeamOf(house));
            list.Add(new HouseNeed($"{want} Sorten Nahrung im Lager ({Math.Min(have, want)}/{want})", have >= want,
                want - have == 1 ? "1 Sorte Nahrung" : $"{want - have} Sorten Nahrung"));
        }
        if (def.Housing.Well) list.Add(new HouseNeed($"Brunnen in der Nähe (bis {WellRadius:0} m)", WellNear(house, def, buildings), "Brunnen in der Nähe"));
        if (def.Housing.Power) list.Add(new HouseNeed($"Strom ({Percent(house.Power)} %, nötig {Percent(PowerShare)} %)", HasPower(house), "Strom")); // 0.46
        return list;
    }

    /// <summary>0.46: the house gets at least <see cref="PowerShare"/> of the power it wants.</summary>
    public static bool HasPower(Building house) => house is { Construction: null } && house.Power >= PowerShare - 0.005f;

    static int Percent(float share) => (int)Math.Round(Math.Clamp(share, 0f, 1f) * 100);

    /// <summary>0.46: line of the power section in a house's window.</summary>
    public static string PowerText(Building house, BuildingDef def) => house.Power > 0.01f
        ? $"Bekommt {Percent(house.Power)} % Strom ({def.PowerUse:0} kW)"
        : $"Kein Strom ({def.PowerUse:0} kW nötig). Bewohnbar, aber ohne Hausbonus.";

    /// <summary>The house gives its residents the work bonus.</summary>
    public static bool GivesBonus(Building house, BuildingDef def, IEnumerable<Building> buildings, VillageStore store) =>
        SleepRules.IsHouse(def) && (!HasNeeds(def) || Needs(house, def, buildings, store).All(n => n.Met));

    // ---------------------------------------------------------------- the rested worker

    /// <summary>The worker slept last night in a house with a bonus and it still counts (until midnight of the day he woke).</summary>
    public static bool IsRested(Unit u, int day) => u is { Rested: true } && u.SleptDay == day;

    public static double WorkFactor(Unit u, int day) => IsRested(u, day) ? 1 + WorkBonus : 1.0;

    public static string BonusPercent => $"+{Math.Round(WorkBonus * 100):0} %";

    /// <summary>Line of the worker window (empty = no bonus today).</summary>
    public static string RestedText(Unit u, int day) => IsRested(u, day) ? $"Ausgeruht: {BonusPercent} Arbeit heute" : "";

    /// <summary>The worker lives in the house: he sleeps there (or is on his way), or slept there last night.</summary>
    public static bool LivesIn(Unit u, long houseId, int day) =>
        u != null && (u.Home != 0 ? u.Home == houseId : u.SleptAt == houseId && u.SleptDay == day);

    public static int Residents(IEnumerable<Unit> units, long houseId, int day)
    {
        int n = 0;
        foreach (var u in units ?? Enumerable.Empty<Unit>())
            if (LivesIn(u, houseId, day)) n++;
        return n;
    }
}
