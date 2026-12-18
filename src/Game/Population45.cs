using System;
using System.Collections.Generic;

namespace Gnomeworks.Game;

// 0.45 (plan43, package P): population limit per age. Player decision: "Bevölkerung: Obergrenze steigt mit dem Zeitalter,
// Welt-Einstellung mit Standard 2000." The limit of a team is the smallest of
//   - its housing (VillageRules.Capacity: "population" of its finished buildings),
//   - the "populationCap" of its age in data/ages.json (inherited like the other age values; none = no age limit),
//   - the world option "Bevölkerung" (WorldConfig.PopulationLimit, default 2000).
// The authority uses it for training and sends it as the population limit (GameAuthority.Population45.cs).
// Godot-free (also compiled into tools/CoreTests).

public sealed partial class AgeDef
{
    /// <summary>0.45: most residents a colony may have in this age (null = as the age before).</summary>
    public int? PopulationCap { get; set; }
}

public static partial class AgeRules
{
    /// <summary>Most residents of a colony in this age (no age sets one: <see cref="PopulationRules.MaxWorldLimit"/>).</summary>
    public static int PopulationCap(int age) => Find(age, a => a.PopulationCap != null)?.PopulationCap ?? PopulationRules.MaxWorldLimit;

    /// <summary>Called by <see cref="Normalize"/>: a population cap below 1 is reported and falls back to the age before.</summary>
    static void NormalizePopulation45(AgeDef a, List<string> warnings)
    {
        if (a.PopulationCap is { } p && p < 1)
        {
            warnings.Add($"{a.Id}: populationCap {p} invalid, using the age before");
            a.PopulationCap = null;
        }
    }
}

public static class PopulationRules
{
    public const int DefaultWorldLimit = 2000, MinWorldLimit = 10, MaxWorldLimit = 10000;

    /// <summary>The world option within its bounds (0 or less = the default).</summary>
    public static int WorldLimit(int limit) => limit <= 0 ? DefaultWorldLimit : Math.Clamp(limit, MinWorldLimit, MaxWorldLimit);

    /// <summary>Population limit of a team: housing, at most the cap of its age and the world option.</summary>
    public static int Effective(int housing, int age, int worldLimit) =>
        Math.Max(0, Math.Min(housing, Math.Min(AgeRules.PopulationCap(age), WorldLimit(worldLimit))));

    /// <summary>What holds the limit: "Häuser", "Zeitalter" or "Welt" (the effective limit as sent by the authority).</summary>
    public static string Reason(int housing, int age, int effective)
    {
        if (effective >= housing) return "Häuser";
        return effective >= AgeRules.PopulationCap(age) ? "Zeitalter" : "Welt";
    }

    /// <summary>"Bevölkerung 19 / 40 (Zeitalter)" for the town centre window.</summary>
    public static string Text(int workers, int housing, int age, int effective) =>
        $"Bevölkerung {Math.Max(0, workers)} / {Math.Max(0, effective)} ({Reason(housing, age, effective)})";
}
