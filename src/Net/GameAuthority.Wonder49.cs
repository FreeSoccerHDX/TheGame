using System;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.49 (balance 6) the big raids a wonder draws (rules: src/Game/Wonder49.cs) and the bigger start stock of worlds with
// "Erbe der Weltenuhr". The raid is an ordinary TeamRaid (source "wonder", SourceId = the building): banner, saving and
// calling off (nobody online) are those of GameAuthority.Raids.cs; one that was called off is announced again.
public sealed partial class GameAuthority
{
    /// <summary>World option "Erbe der Weltenuhr" (WorldConfig.WonderLegacy): clans of players start with more.</summary>
    public bool WonderLegacy { get; set; }

    /// <summary>The start stock of a player's first clan.</summary>
    public void SeedPlayerStock(int team)
    {
        SeedStartStock(team);
        if (!WonderLegacy) return;
        foreach (var (key, n) in WonderRules.LegacyStock) Village.Add(team, key, n);
        SyncVillage(team, WonderRules.LegacyStock.Keys.ToArray());
    }

    void PlanWonderRaids()
    {
        if (!CombatRules.Aggressive(EnemyMode) || FactionStates == null) return;
        foreach (var b in Buildings.All)
        {
            if (!WonderRules.Is(b.Def)) continue;
            var def = BuildingDatabase.Get(b.Def);
            if (WonderRules.RaidDue(b, def) is not (> 0 and var section)) continue;
            int team = VillageRules.TeamOf(b);
            var r = RaidOf(team);
            if (r.Announced || r.Running || !ClanOnline(team)) continue; // it comes afterwards
            (b.Wonder ??= new WonderState()).RaidCalled = section;
            if (ThreatRules.Plan(FactsOf(team, fresh: true), EnemyMode, factor: WonderRules.RaidFactor(section)) is not { } plan
                || WonderRaidFrom(b, section) is not { } from
                || !AnnounceRaid(team, plan, WonderRules.RaidSource, (int)b.Id, from.X, from.Z, WonderRules.RaidWarnSeconds))
                b.Wonder.RaidCame = section; // nowhere to come from
            BroadcastBuilding(b, 0);
            return; // the next clan in a second (Buildings may have changed)
        }
    }

    /// <summary>From the nearest camp, else from the first side of the town centre that can be walked or landed from.</summary>
    (double X, double Z)? WonderRaidFrom(Building b, int section)
    {
        if (NearestTownCentre(VillageRules.TeamOf(b), b.X, b.Z)?.GetFootprint() is not { } f) return null;
        double dist = EnemyDatabase.Raids.SpawnDistance;
        var camp = LivingCamps().OrderBy(c => Dist(c.X, c.Z, f.CenterX, f.CenterZ)).FirstOrDefault();
        if (camp != null && AttackStart(f.CenterX, f.CenterZ, camp.X, camp.Z, dist) != null) return (camp.X, camp.Z);
        for (int i = 0; i < 8; i++)
        {
            double a = (section * 3 + i) * Math.Tau / 8;
            var (x, z) = (f.CenterX + Math.Cos(a) * dist, f.CenterZ + Math.Sin(a) * dist);
            if (AttackStart(f.CenterX, f.CenterZ, x, z, dist) != null) return (x, z);
        }
        return null;
    }

    /// <summary>The announced raid of a wonder is there: this section draws no other one.</summary>
    void WonderRaidCame(TeamRaid r)
    {
        if (r.Source != WonderRules.RaidSource || Buildings.Get(r.SourceId) is not { Wonder: { } w } b) return;
        w.RaidCame = Math.Max(w.RaidCame, w.RaidCalled);
        BroadcastBuilding(b, 0);
    }
}
