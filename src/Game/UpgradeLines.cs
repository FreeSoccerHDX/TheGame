using System;
using System.Collections.Generic;

namespace Gnomeworks.Game;

// 0.40: one door to every line of upgrades a building can have (Building.UpgradeKind):
//   null    "Ausbau"             the 0.15 level (UpgradeRules),
//   "store" "Lagerplatz"         capacity of a store (StoreRules),
//   "speed" "Lade-/Entladezeit"  handling time of a Lager (StoreRules),
//   "focus" "Fokus"              more ore of a mine (FocusRules below).
// The authority (GameAuthority.Upgrades.cs), the windows and the collective upgrades (CollectiveUpgrades.cs) ask here for
// level, cost, seconds, problem and effect instead of testing the kinds themselves. Godot-free.

/// <summary>0.40: the mine's upgrade line "Fokus": every level doubles the share of ore, at most 90 %.</summary>
public static class FocusRules
{
    public const string Kind = "focus";
    public const int MaxLevel = 3;
    /// <summary>The ore share never gets above this: some stone always comes along.</summary>
    public const double Cap = 0.9;

    public const string TextNoOre = "Hier gibt es kein Erz";
    public const string TextCap = "Mehr als 90 % Erz geht nicht";

    public static int Level(Building b) => Math.Clamp(b?.FocusLevel ?? 0, 0, MaxLevel);

    /// <summary>The ore share of a mine with <paramref name="share"/> under it at a focus level.</summary>
    public static double Share(double share, int level) =>
        share <= 0 ? 0 : Math.Max(share, Math.Min(Cap, share * Math.Pow(2, Math.Clamp(level, 0, MaxLevel))));

    /// <summary>Why the next level cannot be built for this mine's vein (share without focus); null = it can.</summary>
    public static string Problem(Building b, (VeinKind Kind, double Share) vein) =>
        vein.Kind == VeinKind.None || vein.Share <= 0 ? TextNoOre
        : Level(b) >= MaxLevel ? UpgradeRules.TextMaxLevel
        : Share(vein.Share, Level(b)) >= Cap - 1e-9 ? TextCap : null;

    public static List<BuildCost> Cost(int toLevel)
    {
        var (planks, stone, bars) = Math.Clamp(toLevel, 1, MaxLevel) switch { 1 => (15, 20, 0), 2 => (25, 35, 5), _ => (40, 50, 12) };
        var list = new List<BuildCost> { new() { Item = "item.planks", Amount = planks }, new() { Item = "item.stone", Amount = stone } };
        if (bars > 0) list.Add(new BuildCost { Item = IronRules.Bar, Amount = bars });
        return list;
    }

    public static float Seconds(int toLevel) => 10f + 10f * Math.Clamp(toLevel, 1, MaxLevel);

    /// <summary>"Eisen 12 % → 24 %" for the next level (the same as before the first one without a next).</summary>
    public static string EffectText(Building b, (VeinKind Kind, double Share) vein)
    {
        int level = Level(b);
        string now = $"{VeinRules.NameOf(vein.Kind)} {Percent(Share(vein.Share, level))} %";
        return Problem(b, vein) != null ? now : $"{now} → {Percent(Share(vein.Share, level + 1))} %";
    }

    public static int Percent(double share) => (int)Math.Round(share * 100);
}

/// <summary>0.40: the upgrade lines of all buildings (see the file header).</summary>
public static class UpgradeLines
{
    /// <summary>Every line in the order of the windows (null = the building's level).</summary>
    public static readonly IReadOnlyList<string> Kinds = new[] { null, StoreRules.KindCapacity, StoreRules.KindSpeed, FocusRules.Kind };

    /// <summary>A known kind as it is, anything else (also "") = null, the building's level.</summary>
    public static string Valid(string kind) => kind is StoreRules.KindCapacity or StoreRules.KindSpeed or FocusRules.Kind ? kind : null;

    static bool IsStoreLine(string kind) => kind is StoreRules.KindCapacity or StoreRules.KindSpeed;

    /// <summary>Does this type of building have the line at all?</summary>
    public static bool Has(BuildingDef def, string kind) => kind switch
    {
        StoreRules.KindCapacity => StoreRules.IsStore(def),
        StoreRules.KindSpeed => StoreRules.IsStore(def) && !StoreRules.IsTownCentre(def),
        FocusRules.Kind => def?.Mine?.Veins == true,
        _ => UpgradeRules.CanUpgrade(def),
    };

    /// <summary>Steps done in a line: 0 = as built (the building's level starts at 1: <see cref="ShownLevel"/>).</summary>
    public static int Done(Building b, string kind) => kind == FocusRules.Kind ? FocusRules.Level(b) : IsStoreLine(kind) ? StoreRules.LevelOf(b, kind) : UpgradeRules.Tier(b);

    /// <summary>The level as the player sees it after <paramref name="done"/> steps.</summary>
    public static int ShownLevel(string kind, int done) => Valid(kind) == null ? done + 1 : done;

    public static string NameOf(string kind) => kind == FocusRules.Kind ? "Fokus" : IsStoreLine(kind) ? StoreRules.KindName(kind) : "Ausbau";

    /// <summary>Materials of the step after <paramref name="done"/> steps.</summary>
    public static List<BuildCost> Cost(BuildingDef def, string kind, int done) =>
        kind == FocusRules.Kind ? FocusRules.Cost(done + 1) : IsStoreLine(kind) ? StoreRules.Cost(kind, done + 1, def) : UpgradeRules.Cost(def, done + 2);

    public static float Seconds(BuildingDef def, string kind, int done) =>
        kind == FocusRules.Kind ? FocusRules.Seconds(done + 1) : IsStoreLine(kind) ? StoreRules.Seconds(kind, done + 1) : UpgradeRules.Seconds(def, done + 2);

    /// <summary>
    /// Why the next step cannot start (null = it can; costs separately). <paramref name="storeMax"/> = capacity levels the
    /// research unlocked, <paramref name="seed"/> = world seed (veins of mines without a fixed one).
    /// </summary>
    public static string Problem(Building b, BuildingDef def, string kind, int storeMax, int seed, int teamAge = int.MaxValue)
    {
        if (IsStoreLine(kind)) return StoreRules.Problem(b, def, kind, storeMax);
        if (kind != FocusRules.Kind) return UpgradeRules.Problem(b, def, teamAge); // 0.45: houses need an age
        if (b == null || !Has(def, kind)) return UpgradeRules.TextCannot;
        if (b.Construction != null) return UpgradeRules.TextNotFinished;
        if (b.Upgrade != null) return UpgradeRules.TextRunning;
        return FocusRules.Problem(b, MineRules.BaseVein(def.Mine, seed, b, def));
    }

    /// <summary>The step of a line is done: the building gets its level.</summary>
    public static void Raise(Building b, BuildingDef def, string kind)
    {
        switch (Valid(kind))
        {
            case StoreRules.KindCapacity:
                b.StoreLevel = Math.Min(StoreRules.MaxCapacityLevel, StoreRules.CapacityLevel(b) + 1);
                break;
            case StoreRules.KindSpeed:
                b.SpeedLevel = Math.Min(StoreRules.MaxSpeedLevel, StoreRules.SpeedLevel(b) + 1);
                break;
            case FocusRules.Kind:
                b.FocusLevel = Math.Min(FocusRules.MaxLevel, FocusRules.Level(b) + 1);
                break;
            default:
                b.Tier = Math.Min(UpgradeRules.MaxLevelOf(def) - 1, UpgradeRules.Tier(b) + 1);
                UpgradeRules.GrowStorage(b, def);
                break;
        }
    }

    /// <summary>"Ausbau Stufe 2", "Lagerplatz Stufe 1", "Fokus Stufe 3": the step a building is being upgraded to.</summary>
    public static string StepText(Building b) => WonderRules.Is(b?.Def) ? WonderRules.SectionText(BuildingDatabase.Get(b.Def), Done(b, null) + 2) /* 0.46 */ : $"{NameOf(b?.UpgradeKind)} Stufe {ShownLevel(b?.UpgradeKind, Done(b, b?.UpgradeKind) + 1)}";
}
