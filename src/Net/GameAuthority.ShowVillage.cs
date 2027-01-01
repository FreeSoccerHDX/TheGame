using System;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// The village behind the update window (MainUpdateWindow.cs): an ordinary AI village of the hardest level, so that it thinks often.
public sealed partial class GameAuthority
{
    /// <summary>Founds it near (x, z) with its town centre, the start stock and the first gnomes; the absent player's own town centre goes.</summary>
    public (int Team, double X, double Z) FoundShowVillage(string name, double x, double z)
    {
        foreach (var b in Buildings.All.ToList()) Buildings.Remove(b.Id);
        if (DebugAbandonedClan47(name, x, z) is not { } team) throw new InvalidOperationException("no room for the village");
        VillageAi.Difficulty = AiVillageRules.Hard;
        VillageAi.Takeover(team);
        var (cx, cz) = VillageAi.CentreXZ(VillageAi.CentreOf(team.Id));
        EnsureJobPriorities(team.Id, JobRules.DefaultPriorities);
        for (int i = 0; i < 4; i++) SpawnWorker(team.Id, cx - 3 + i * 2, cz + 5);
        SyncPopulation(team.Id, force: true);
        return (team.Id, cx, cz);
    }

    /// <summary>The village follows the age of the players: the (absent) player's clan is at least in <paramref name="age"/>.</summary>
    public void GuideShowVillage(int team, int age)
    {
        if (Tech?.Team(VillageRules.DefaultTeam) is { } t && Math.Min(age, TechDatabase.Ages.Count - 1) is var i && i > TechRules.AgeIndex(t)) t.Age = TechDatabase.Ages[i].Id;
    }
}
