using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.45 (agent P) population limit per age (rules in src/Game/Population45.cs). The authority checks training against
// the effective limit (housing, age cap, world option) and sends it as the population limit (VillageEvent capacity),
// so clients need nothing new. Main turns it on from the world option; the test modes keep housing only (popcap45 turns it on).
public sealed partial class GameAuthority
{
    /// <summary>Age cap and world limit apply (Main: on, except the test modes). Off = housing only, as in 0.44.</summary>
    public bool PopulationCapEnabled { get; set; }

    /// <summary>World option "Bevölkerung" (WorldConfig.PopulationLimit, default 2000).</summary>
    public int PopulationLimit { get; set; } = PopulationRules.DefaultWorldLimit;

    /// <summary>Population limit of a team: housing, with the age cap and the world option when they apply.</summary>
    int PopulationCap(int team)
    {
        int housing = VillageRules.Capacity(Buildings?.All, team);
        return PopulationCapEnabled ? PopulationRules.Effective(housing, TechRules.AgeIndex(Tech?.Of(team)), PopulationLimit) : housing;
    }

    /// <summary>
    /// Room for arrivals that ignore housing (event workers, people of an annexed settlement): the age cap and the world
    /// option still stop them (off: no limit).
    /// </summary>
    int ArrivalRoom45(int team)
    {
        if (!PopulationCapEnabled) return int.MaxValue;
        int limit = System.Math.Min(AgeRules.PopulationCap(TechRules.AgeIndex(Tech?.Of(team))), PopulationRules.WorldLimit(PopulationLimit));
        return System.Math.Max(0, limit - WorkerCount(team));
    }

    /// <summary>Tests (popcap45): sets the limit options and sends the new limits of all teams.</summary>
    public void SetPopulationCap45(bool enabled, int limit)
    {
        PopulationCapEnabled = enabled;
        PopulationLimit = PopulationRules.WorldLimit(limit);
        if (Village == null || Buildings == null) return;
        foreach (int team in Buildings.All.Select(VillageRules.TeamOf).Distinct().ToList()) SyncPopulation(team, force: true);
    }
}
