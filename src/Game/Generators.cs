using System;

namespace Gnomeworks.Game;

// 0.32 (playtest feedback): fuel generators (Holzgenerator, Dampfmaschine) burn one fuel item at a time. When a
// generator is on and has fuel it lights the next item at once: the item leaves the storage and becomes
// Building.BurnItem with Building.BurnLeft seconds of running (it can not be taken back, so taking fuel out and
// putting it back in gives no free power). The burning item runs down only while the generator's network draws
// power. Building.Off ("Deaktiviert", SetGeneratorCommand) stops a generator for good: it keeps its fuel and the
// burning item, burns nothing and delivers nothing. The Holzgenerator delivers 16 kW (0.49, was 10); its upgrades
// (UpgradeRules, levels 2 and 3) raise the output and the burn time per item (more power per log).
// 0.33 (agent U): the Dampfmaschine's upgrades do the same instead of adding a second stoker: 50 → 70 → 90 kW and
// ×1 → ×1,25 → ×1,5 burn time per log (one stoker at every level). Energy per log: 1500 → 2625 → 4050 kJ, i.e.
// a level-3 engine powers six sawmills/mills (15 kW each) instead of three.
// 0.46: the Kraftwerk upgrades in the same steps: 250 → 350 → 450 kW, two stokers at every level.
// Godot-free (also compiled into CoreTests); the authority side is src/Net/GameAuthority.Power.cs.

/// <summary>Numbers and texts of fuel generators (0.32).</summary>
public static class GeneratorRules
{
    /// <summary>Extra output per upgrade level of the Holzgenerator (share of the base output): 16 → 24 → 32 kW.</summary>
    public const double OutputPerLevel = 0.5;
    /// <summary>Extra burn time per upgrade level of the Holzgenerator (share of the base time): ×1 → ×1.5 → ×2.</summary>
    public const double BurnPerLevel = 0.5;
    /// <summary>0.33: extra output per upgrade level of the Dampfmaschine (share of the base output): 50 → 70 → 90 kW.</summary>
    public const double SteamOutputPerLevel = 0.4;
    /// <summary>0.33: extra burn time per log per upgrade level of the Dampfmaschine: ×1 → ×1.25 → ×1.5 (30 → 37,5 → 45 s).</summary>
    public const double SteamBurnPerLevel = 0.25;

    public const string TextOn = "Aktiviert";
    public const string TextOff = "Deaktiviert";
    public const string TextNotOwn = "Das ist nicht dein Stromerzeuger";
    public const string TextNoGenerator = "Das ist kein Stromerzeuger";

    /// <summary>A generator that burns fuel from its storage (Holzgenerator, Dampfmaschine).</summary>
    public static bool IsFuelGenerator(BuildingDef def) => def != null && def.PowerOutput > 0 && def.StorageSlots > 0;

    /// <summary>A fuel generator whose upgrades raise output and burn time (Holzgenerator; 0.33 also the Dampfmaschine, which keeps one stoker).</summary>
    public static bool UpgradesEfficiency(BuildingDef def) => IsFuelGenerator(def) && def.Role == null;

    /// <summary>0.33: a fuel generator with a stoker (Dampfmaschine): its own upgrade steps.</summary>
    static bool Stoked(BuildingDef def) => def.WorkerSlots > 0;

    /// <summary>Output in kW while running, by upgrade level (base output for other generators).</summary>
    public static float Output(Building b, BuildingDef def)
    {
        if (def == null || def.PowerOutput <= 0) return 0f;
        if (!UpgradesEfficiency(def)) return def.PowerOutput;
        return (float)(def.PowerOutput * (1 + (Stoked(def) ? SteamOutputPerLevel : OutputPerLevel) * UpgradeRules.Tier(b)));
    }

    /// <summary>Burn time multiplier by upgrade level (1 for other generators).</summary>
    public static double BurnFactor(Building b, BuildingDef def) => UpgradesEfficiency(def) ? 1 + (Stoked(def) ? SteamBurnPerLevel : BurnPerLevel) * UpgradeRules.Tier(b) : 1;

    /// <summary>"Leistung 16 → 24 kW · Brennstoff hält 100 → 150 %" for the upgrade window ("" for other buildings).</summary>
    public static string EffectText(Building b, BuildingDef def, Building next)
    {
        if (!UpgradesEfficiency(def)) return "";
        return $"Leistung {Output(b, def):0} → {Output(next, def):0} kW · Brennstoff hält {Percent(BurnFactor(b, def))} → {Percent(BurnFactor(next, def))} %";
    }

    static string Percent(double f) => (f * 100).ToString("0", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>"1:05" / "45 s" for the window.</summary>
    public static string Duration(double seconds)
    {
        int s = (int)Math.Ceiling(Math.Max(0, seconds));
        return s >= 60 ? $"{s / 60}:{s % 60:00} min" : $"{s} s";
    }
}
