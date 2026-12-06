using System;

namespace ModularSandbox.Game;

// 0.32 (playtest feedback): fuel generators (Holzgenerator, Dampfmaschine) burn one fuel item at a time. When a
// generator is on and has fuel it lights the next item at once: the item leaves the storage and becomes
// Building.BurnItem with Building.BurnLeft seconds of running (it can not be taken back, so taking fuel out and
// putting it back in gives no free power). The burning item runs down only while the generator's network draws
// power. Building.Off ("Deaktiviert", SetGeneratorCommand) stops a generator for good: it keeps its fuel and the
// burning item, burns nothing and delivers nothing. The Holzgenerator delivers 10 kW; its upgrades
// (UpgradeRules, levels 2 and 3) raise the output and the burn time per item (more power per log).
// Godot-free (also compiled into CoreTests); the authority side is src/Net/GameAuthority.Power.cs.

/// <summary>Numbers and texts of fuel generators (0.32).</summary>
public static class GeneratorRules
{
    /// <summary>Extra output per upgrade level of the Holzgenerator (share of the base output): 10 → 15 → 20 kW.</summary>
    public const double OutputPerLevel = 0.5;
    /// <summary>Extra burn time per upgrade level of the Holzgenerator (share of the base time): ×1 → ×1.5 → ×2.</summary>
    public const double BurnPerLevel = 0.5;

    public const string TextOn = "Aktiviert";
    public const string TextOff = "Deaktiviert";
    public const string TextNotOwn = "Das ist nicht euer Generator";
    public const string TextNoGenerator = "Das ist kein Generator";

    /// <summary>A generator that burns fuel from its storage (Holzgenerator, Dampfmaschine).</summary>
    public static bool IsFuelGenerator(BuildingDef def) => def != null && def.PowerOutput > 0 && def.StorageSlots > 0;

    /// <summary>A fuel generator without workers (Holzgenerator): its upgrades raise output and burn time.</summary>
    public static bool UpgradesEfficiency(BuildingDef def) => IsFuelGenerator(def) && def.WorkerSlots <= 0 && def.Role == null;

    /// <summary>Output in kW while running, by upgrade level (base output for other generators).</summary>
    public static float Output(Building b, BuildingDef def)
    {
        if (def == null || def.PowerOutput <= 0) return 0f;
        if (!UpgradesEfficiency(def)) return def.PowerOutput;
        return (float)(def.PowerOutput * (1 + OutputPerLevel * UpgradeRules.Tier(b)));
    }

    /// <summary>Burn time multiplier by upgrade level (1 for other generators).</summary>
    public static double BurnFactor(Building b, BuildingDef def) => UpgradesEfficiency(def) ? 1 + BurnPerLevel * UpgradeRules.Tier(b) : 1;

    /// <summary>"Leistung 10 → 15 kW · Brenndauer ×1 → ×1,5" for the upgrade window ("" for other buildings).</summary>
    public static string EffectText(Building b, BuildingDef def, Building next)
    {
        if (!UpgradesEfficiency(def)) return "";
        return $"Leistung {Output(b, def):0} → {Output(next, def):0} kW · Brenndauer je Holz ×{Factor(BurnFactor(b, def))} → ×{Factor(BurnFactor(next, def))}";
    }

    static string Factor(double f) => f.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture).Replace('.', ',');

    /// <summary>"1:05" / "45 s" for the window.</summary>
    public static string Duration(double seconds)
    {
        int s = (int)Math.Ceiling(Math.Max(0, seconds));
        return s >= 60 ? $"{s / 60}:{s % 60:00} min" : $"{s} s";
    }
}
