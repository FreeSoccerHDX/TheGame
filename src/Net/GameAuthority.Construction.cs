using System;
using System.Collections.Generic;
using ModularSandbox.Game;

namespace ModularSandbox.Net;

// 0.13 construction flow: a newly placed construction site calls idle workers of its team that stand
// nearby at once (the job board alone would only find them after its next scan and recheck, 0.5–9 s).
public sealed partial class GameAuthority
{
    /// <summary>Idle workers within this distance (m) of a new site start building it at once.</summary>
    public const double SiteCallRadius = 40;

    /// <summary>Workers sent to a site by <see cref="OnSitePlaced"/> so far (tests, logs).</summary>
    public int SiteCallCount { get; private set; }

    /// <summary>
    /// A construction site was placed: up to its builder slots (JobRules.SiteWorkers) of the nearest idle
    /// workers of its team within <see cref="SiteCallRadius"/> get the Build order at once, as automatic
    /// jobs (the job board treats them like its own). Nothing happens when the team's "Bauen" priority is
    /// Aus. Workers that stand idle after a player's order (the board's grace, JobState.PinnedUntil) are left
    /// alone; workers busy with any order (including player-pinned ones, Auto = false) are not touched.
    /// Resting idle workers are woken: building does not depend on the full store they wait for.
    /// Only the idle queue is looked at (no scan of all units), so it stays cheap with 10k units; the
    /// order works the same in the fine and the coarse simulation.
    /// </summary>
    public void OnSitePlaced(Building site)
    {
        if (site?.Construction == null || Units == null) return;
        int team = VillageRules.TeamOf(site);
        if (JobPriority(team, JobCategory.Build) <= 0) return;
        if (!ReferenceEquals(_jobsPrimedFor, Units)) PrimeJobs();
        var def = BuildingDatabase.Get(site.Def);
        int slots = JobRules.SiteWorkers(def);
        var f = site.GetFootprint(def);
        var near = new List<(double D, Unit U)>();
        foreach (long id in _jobQueue)
        {
            var u = Units.Get(id);
            if (u == null || u.Team != team || u.Order != UnitOrder.Idle) continue;
            if (_jobStates.TryGetValue(id, out var st) && st.PinnedUntil > JobTime) continue;
            if (!IntelligenceRules.UsesBoard(WorkerLevel(u))) continue; // 0.30: levels 0-1 are not called (GameAuthority.WorkerMind.cs)
            double d = f.DistanceTo(u.X, u.Z);
            if (d <= SiteCallRadius) near.Add((d, u));
        }
        if (near.Count == 0) return;
        near.Sort((a, b) => a.D.CompareTo(b.D));
        for (int i = 0; i < near.Count && i < slots; i++)
        {
            var u = near[i].U;
            Reset(u, UnitOrder.Build);
            u.Target = site.Id;
            u.Auto = true;
            _unitsDirty.Add(u.Id);
            SiteCallCount++;
            JobAssigned?.Invoke(u, JobCategory.Build);
        }
    }
}
