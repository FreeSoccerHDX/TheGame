using Gnomeworks.Game;

namespace Gnomeworks.Net;

// Workers employed at a woodcutter hut. They use the gatherers' steps (fell, carry away what the tree dropped, deliver to
// the nearest store, fetch a missing axe), but choose their trees only inside the hut's own area and never lose the job:
// a worker the player placed waits at the hut while no tree is ready, an automatic one goes back to the job board. The
// order stays Work on every intelligence level, so no level ends it after a load.
public sealed partial class GameAuthority
{
    /// <summary>Play seconds between two looks for a tree while the area has none.</summary>
    const double HutLookSeconds = 2.0;
    /// <summary>Trees without a way are tried again after this many play seconds.</summary>
    const double HutRetrySeconds = 30;

    void RegisterWoodcutters() => RegisterWorkplace(ForestryRules.WoodcutterHut, (a, u, b, dt) => a.WoodcutterWork(u, b, dt));

    /// <summary>The hut this unit is employed at, or null.</summary>
    Building HutOf(Unit u) => u.Order == UnitOrder.Work && Buildings.Get(u.Target) is { Def: ForestryRules.WoodcutterHut } hut ? hut : null;

    /// <summary>Gatherers and the workers of a woodcutter hut: both fell, carry the felling bag and swap their axe at the store.</summary>
    bool Gathers(Unit u) => u.Order == UnitOrder.Gather || HutOf(u) != null;

    void WoodcutterWork(Unit u, Building hut, double dt)
    {
        var b = Brain(u);
        var st = JobOf(u);
        if (u.GatherKind != ResourceKind.Tree) { u.GatherKind = ResourceKind.Tree; Mark(u); }
        bool busy = u.Node != null || u.CarryCount > 0 || u.Fetching || u.Delivering || b.HaulPile != 0;
        if (!busy && JobTime < st.HutLook)
        {
            WaitAtHut(u, b, hut, dt);
            return;
        }
        GatherStep(u, b, dt);
        if (u.Node != null && u.WaitReason is WaitReasons.NoTree or WaitReasons.NoWayToTree) SetWaitReason(u, null);
    }

    /// <summary>GatherStep found no tree for a hut worker.</summary>
    void HutWithoutTree(Unit u, UnitBrain b, Building hut, double dt)
    {
        if (u.Auto)
        {
            if (b.HasSkip && b.Skip.Count > 0) BlockTarget(u.Id, hut.Id, JobTime + JobRules.UnreachableCooldown, noWay: true); // trees, but no way: others may try
            SetIdle(u);
            return;
        }
        u.Node = null;
        var st = JobOf(u);
        st.HutLook = JobTime + HutLookSeconds;
        if (b.HasSkip && b.Skip.Count > 0)
        {
            if (st.HutRetry <= 0) st.HutRetry = JobTime + HutRetrySeconds;
            else if (JobTime >= st.HutRetry)
            {
                b.Skip.Clear();
                st.HutRetry = 0;
            }
        }
        WaitAtHut(u, b, hut, dt);
    }

    void WaitAtHut(Unit u, UnitBrain b, Building hut, double dt)
    {
        SetWaitReason(u, b.HasSkip && b.Skip.Count > 0 ? WaitReasons.NoWayToTree : WaitReasons.NoTree);
        if (WalkToDoor(u, b, hut, hut.GetFootprint(), dt) == WalkResult.Walking) return;
        StopWalking(b);
        u.Activity = UnitActivity.Idle;
    }

    /// <summary>The next tree inside the hut's area: near, and not one others already fell.</summary>
    ResourceId? NextHutTree(Unit u, UnitBrain b, Building hut, out NodeFacts facts)
    {
        facts = default;
        var (cx, cz) = ForestryRules.AreaCentre(hut);
        double r = ForestryRules.AreaRadius(hut), best = double.MaxValue;
        ResourceId? found = null;
        foreach (var (id, f) in NodesAround(cx, cz, r))
        {
            if (Dist(f.X, f.Z, cx, cz) > r || !NodeCandidate(u, b, id, f)) continue;
            double d = Dist(u.X, u.Z, f.X, f.Z) + NodeClaims(id, u) * 6.0 + RiseTo(u, f.X, f.Z) * TargetLevelPenalty;
            if (d >= best) continue;
            best = d;
            found = id;
            facts = f;
        }
        return found;
    }

    /// <summary>Job board: the hut has a tree its workers may fell.</summary>
    bool HutHasTree(Building hut)
    {
        var (cx, cz) = ForestryRules.AreaCentre(hut);
        double r = ForestryRules.AreaRadius(hut);
        int team = VillageRules.TeamOf(hut);
        foreach (var (id, f) in NodesAround(cx, cz, r))
            if (id.Kind == ResourceKind.Tree && f.Def != null && Dist(f.X, f.Z, cx, cz) <= r && !NodeGone(id) && TreeAllowed(team, f.X, f.Z, auto: true) && !DangerAt(team, f.X, f.Z)) return true;
        return false;
    }
}
