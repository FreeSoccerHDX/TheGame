using System;
using System.Linq;

namespace Gnomeworks.Game;

// 0.31 (agent U): the watchtower window (TowerSection) and its rules. A watchtower can be upgraded twice like a
// work building (UpgradeRules): each level adds an archer place (more arrows), 4 m range, a quarter more damage
// per arrow and a quarter more hit points. "Besatzung" (Building.Crew, null = every place) limits how many
// places the job board fills; "Hinauswerfen" (0.33) swaps that archer for another worker and keeps the limit
// (SetCrewCommand with Release, GameAuthority.Towers.cs). Godot-free (CoreTests).

/// <summary>Watchtower levels and the crew limit of work buildings.</summary>
public static class TowerRules
{
    /// <summary>0.51: what else changes a tower's numbers; the building is the one of the first research for towers (techs.json).</summary>
    public static string ResearchHint
    {
        get
        {
            var tech = TechDatabase.All.FirstOrDefault(t => t.Effects.Any(e => e.Modifier is TechRules.KeyTowerRange or TechRules.KeyTowerDamage));
            return $"Forschung am Gebäude „{BuildingDatabase.Get(TechRules.BuildingOf(tech?.Id))?.Name ?? "Kriegsakademie"}“ und Nebel ändern Reichweite und Schaden noch.";
        }
    }

    /// <summary>Extra range per upgrade step (m).</summary>
    public const float RangePerLevel = 4f;
    /// <summary>Extra damage per arrow per upgrade step (share of the base damage).</summary>
    public const float DamagePerLevel = 0.25f;
    /// <summary>Extra hit points per upgrade step (share of the base health).</summary>
    public const float HealthPerLevel = 0.25f;

    public const string TextNotOwnTower = "Das ist nicht dein Wachturm";

    /// <summary>0.33: seconds a kicked archer may not climb the same tower again ("Hinauswerfen" swaps him).</summary>
    public const double KickCooldownSeconds = 60;
    /// <summary>0.33: how far (m) an idle worker may be to take a kicked archer's place at once.</summary>
    public const double SubstituteRange = 80;

    /// <summary>Shooting range of a tower at its level (before research and fog).</summary>
    public static double Range(Building b, DefenseDef d) => (d?.Range ?? 0) + RangePerLevel * UpgradeRules.Tier(b);

    /// <summary>Damage of one arrow at its level (before research).</summary>
    public static float Damage(Building b, DefenseDef d) => (d?.Damage ?? 0) * (1f + DamagePerLevel * UpgradeRules.Tier(b));

    /// <summary>Health factor of a tower at its level (1 for other buildings).</summary>
    public static float HealthFactor(Building b, BuildingDef def) => DefenseRules.IsTower(def) ? 1f + HealthPerLevel * UpgradeRules.Tier(b) : 1f;

    /// <summary>"Reichweite 20 → 24 m · Schaden 10 → 12,5 · Leben 350 → 437" for the next level ("" at the top).</summary>
    public static string EffectText(Building b, BuildingDef def)
    {
        if (b == null || def?.Defense == null || !DefenseRules.IsTower(def) || UpgradeRules.Level(b) >= UpgradeRules.MaxLevel) return "";
        var next = new Building { Def = b.Def, Tier = UpgradeRules.Tier(b) + 1 };
        return $"Reichweite {Range(b, def.Defense):0} → {Range(next, def.Defense):0} m · Schaden {Damage(b, def.Defense):0.#} → {Damage(next, def.Defense):0.#}"
               + $" · Leben {DefenseRules.MaxHealth(b):0} → {DefenseRules.MaxHealth(next):0}";
    }

    /// <summary>Places the job board fills: the building's worker places, at most its crew limit.</summary>
    public static int CrewSlots(Building b, BuildingDef def)
    {
        int slots = UpgradeRules.WorkerSlots(b, def);
        return b?.Crew is int crew ? Math.Clamp(crew, 0, slots) : slots;
    }

    /// <summary>The crew value to store: null when it equals every place (so nothing is saved for the default).</summary>
    public static int? Normalize(int crew, Building b, BuildingDef def)
    {
        int slots = UpgradeRules.WorkerSlots(b, def);
        crew = Math.Clamp(crew, 0, slots);
        return crew >= slots ? null : crew;
    }

    /// <summary>"Besetzt 1 / 2" line of the window.</summary>
    public static string GarrisonText(int inside, int employed, Building b, BuildingDef def)
    {
        int slots = UpgradeRules.WorkerSlots(b, def), crew = CrewSlots(b, def);
        string text = $"Besatzung: {inside} / {slots} oben";
        if (employed > inside) text += $" · {employed - inside} unterwegs";
        if (crew < slots) text += $" · höchstens {crew} erlaubt";
        return text;
    }
}
