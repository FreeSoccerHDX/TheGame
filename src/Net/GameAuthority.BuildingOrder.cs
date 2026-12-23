using System;
using System.Collections.Generic;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// Which site a builder takes: always the one nearest to him, so a fence or path grows from where the workers stand and
// not from where the line was drawn. Others already on the way to a site count as extra metres, which spreads several
// builders over a line. Sites are looked up in the building grid, and the builders per site are counted at most four
// times a second, so long lines stay cheap.
public sealed partial class GameAuthority
{
    /// <summary>Idle workers within this distance (m) of a new site start building it at once.</summary>
    public const double SiteCallRadius = 40;
    /// <summary>Extra metres per builder already going to a site.</summary>
    const double SiteClaimPenalty = 5.0;
    /// <summary>Most segments of one line an order looks at.</summary>
    const int MaxLineSites = 600;

    /// <summary>Workers sent to new sites so far (tests, logs).</summary>
    public int SiteCallCount { get; private set; }

    readonly Dictionary<long, int> _siteClaims = new();
    double _siteClaimsTime = double.NegativeInfinity;
    readonly List<Building> _sitesNear = new();

    /// <summary>Units building (or walking to) a site, without <paramref name="self"/>.</summary>
    int SiteClaims(long site, Unit self)
    {
        double now = JobTime;
        if (now - _siteClaimsTime > 0.25 || now < _siteClaimsTime)
        {
            _siteClaimsTime = now;
            _siteClaims.Clear();
            foreach (var b in SimList())
                if (b.Unit.Order == UnitOrder.Build) ClaimSite(b.Unit.Target);
        }
        int c = _siteClaims.GetValueOrDefault(site);
        if (self is { Order: UnitOrder.Build } && self.Target == site) c--;
        return Math.Max(0, c);
    }

    void ClaimSite(long site) => _siteClaims[site] = _siteClaims.GetValueOrDefault(site) + 1;

    /// <summary>A pier only grows at its end: the builders stay together there.</summary>
    static double ClaimPenalty(Building b) => PierRules.IsPier(b.Def) ? 0 : SiteClaimPenalty;

    /// <summary>One new site: see <see cref="OnSitesPlaced"/>.</summary>
    public void OnSitePlaced(Building site)
    {
        if (site != null) OnSitesPlaced(new[] { site });
    }

    /// <summary>
    /// Construction sites were placed together (one building or a whole line): idle workers of the team within
    /// <see cref="SiteCallRadius"/> start building at once as automatic jobs, each at the site nearest to him, up to the
    /// builder places of every site. Nothing happens when the team's "Bauen" priority is Aus. Workers idle after a
    /// player's order (JobState.PinnedUntil) and busy ones are left alone; resting ones are woken. Only the idle queue is
    /// looked at.
    /// </summary>
    public void OnSitesPlaced(IReadOnlyList<Building> placed)
    {
        if (placed == null || Units == null) return;
        var sites = new List<(Building B, Footprint F, int Slots)>();
        double x0 = double.MaxValue, z0 = double.MaxValue, x1 = double.MinValue, z1 = double.MinValue;
        int places = 0;
        foreach (var b in placed)
        {
            if (b?.Construction == null || !SiteCheck(b)) continue;
            var def = BuildingDatabase.Get(b.Def);
            var f = b.GetFootprint(def);
            int slots = JobRules.SiteWorkers(def);
            sites.Add((b, f, slots));
            places += slots;
            (x0, z0, x1, z1) = (Math.Min(x0, f.X0), Math.Min(z0, f.Z0), Math.Max(x1, f.X1), Math.Max(z1, f.Z1));
        }
        if (sites.Count == 0) return;
        int team = VillageRules.TeamOf(sites[0].B);
        if (JobPriority(team, JobCategory.Build) <= 0) return;
        if (!ReferenceEquals(_jobsPrimedFor, Units)) PrimeJobs();
        var near = new List<(double D, Unit U)>();
        foreach (long id in _jobQueue)
        {
            var u = Units.Get(id);
            if (u == null || u.Team != team || u.Order != UnitOrder.Idle) continue;
            if (_jobStates.TryGetValue(id, out var st) && st.PinnedUntil > JobTime) continue;
            if (!IntelligenceRules.UsesBoard(WorkerLevel(u))) continue; // levels 0-1 are not called (GameAuthority.WorkerMind.cs)
            if (Starves(u) && !sites.TrueForAll(s => MakesFood(s.B.Id))) continue; // 0.49 (GameAuthority.Famine49.cs)
            double bx = Math.Max(0, Math.Max(x0 - u.X, u.X - x1)), bz = Math.Max(0, Math.Max(z0 - u.Z, u.Z - z1));
            if (bx * bx + bz * bz > SiteCallRadius * SiteCallRadius) continue;
            double d = double.MaxValue;
            foreach (var s in sites) d = Math.Min(d, s.F.DistanceTo(u.X, u.Z));
            if (d <= SiteCallRadius) near.Add((d, u));
        }
        if (near.Count == 0) return;
        near.Sort((a, b) => a.D.CompareTo(b.D));
        var taken = new int[sites.Count];
        for (int i = 0; i < near.Count && i < places; i++)
        {
            var u = near[i].U;
            int best = -1;
            double bestD = double.MaxValue;
            for (int s = 0; s < sites.Count; s++)
            {
                if (taken[s] >= sites[s].Slots) continue;
                double d = sites[s].F.DistanceTo(u.X, u.Z) + taken[s] * ClaimPenalty(sites[s].B);
                if (d < bestD) (best, bestD) = (s, d);
            }
            if (best < 0 || sites[best].F.DistanceTo(u.X, u.Z) > SiteCallRadius) continue;
            taken[best]++;
            Reset(u, UnitOrder.Build);
            u.Target = sites[best].B.Id;
            u.Auto = true;
            ClaimSite(u.Target);
            _unitsDirty.Add(u.Id);
            SiteCallCount++;
            JobAssigned?.Invoke(u, JobCategory.Build);
        }
    }

    /// <summary>
    /// The site a builder goes on with after <paramref name="done"/>, around (x, z): the nearest open one of his team. On
    /// the lowest intelligence level an order ends with its site; a line drawn at once counts as one site.
    /// </summary>
    Building NextSiteFor(Unit u, double x, double z, Building done)
    {
        bool lineOnly = done != null && DoesOnce(u);
        if (lineOnly && !WayRules.IsLine(BuildingDatabase.Get(done.Def))) return null;
        Building best = null;
        double bestD = double.MaxValue;
        Buildings.Near(x, z, UnitRules.NextSiteRadius, _sitesNear);
        foreach (var b in _sitesNear)
        {
            if (VillageRules.TeamOf(b) != u.Team || (lineOnly && (b.Def != done.Def || b.Construction == null)) || !(NextSite(b) || (!u.Auto && SiteRules.Waits(b)))) continue; // 0.49: an ordered builder clears a site's ground himself
            double d = b.GetFootprint().DistanceTo(x, z);
            if (d >= UnitRules.NextSiteRadius) continue;
            d += SiteClaims(b.Id, u) * ClaimPenalty(b);
            if (d < bestD) (best, bestD) = (b, d);
        }
        _sitesNear.Clear();
        if (best != null) ClaimSite(best.Id);
        return best;
    }

    /// <summary>A build order on one segment of a line means the whole line: every unit gets the open segment nearest to him.</summary>
    Func<Unit, Building> SitesOfOrder(Building clicked)
    {
        var line = LineSites(clicked);
        if (line.Count < 2) return _ => clicked;
        var taken = new int[line.Count];
        for (int i = 0; i < line.Count; i++) taken[i] = SiteClaims(line[i].Id, null);
        return u =>
        {
            int best = 0;
            double bestD = double.MaxValue;
            for (int i = 0; i < line.Count; i++)
            {
                double d = line[i].GetFootprint().DistanceTo(u.X, u.Z) + taken[i] * ClaimPenalty(line[i]);
                if (d < bestD) (best, bestD) = (i, d);
            }
            taken[best]++;
            return line[best];
        };
    }

    /// <summary>The open sites of the same kind connected to a line segment (the segment itself first).</summary>
    List<Building> LineSites(Building start)
    {
        var line = new List<Building> { start };
        if (start.Construction == null || !WayRules.IsLine(BuildingDatabase.Get(start.Def))) return line;
        var seen = new HashSet<long> { start.Id };
        var near = new List<Building>();
        for (int i = 0; i < line.Count && line.Count < MaxLineSites; i++)
        {
            var f = line[i].GetFootprint();
            Buildings.Near(f.CenterX, f.CenterZ, 2, near);
            foreach (var b in near)
            {
                if (b.Construction == null || b.Def != start.Def || VillageRules.TeamOf(b) != VillageRules.TeamOf(start) || seen.Contains(b.Id)) continue;
                var o = b.GetFootprint();
                if (o.X0 > f.X1 + 0.6 || f.X0 > o.X1 + 0.6 || o.Z0 > f.Z1 + 0.6 || f.Z0 > o.Z1 + 0.6) continue;
                seen.Add(b.Id);
                if (SiteCheck(b) || SiteRules.Waits(b)) line.Add(b);
            }
        }
        return line;
    }
}
