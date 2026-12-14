using System;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.33 (stage 50 "Stabilisierung", agent T): test support for the long scripted tour. Steps that need trees in reach of a
// drop-off (job logic, worker rules, squads) cannot rely on the trees the ~60 earlier steps left standing; they plant
// their own grown trees here (the same state a forester's sapling reaches when it has grown, broadcast to every client).
public sealed partial class GameAuthority
{
    /// <summary>
    /// Tests only: plants up to <paramref name="count"/> grown trees on free spots (PlantSpotOk, nobody standing there) on
    /// rings <paramref name="minR"/>..<paramref name="maxR"/> m around (cx, cz). Returns how many were planted.
    /// </summary>
    public int DebugPlantGrownTrees(double cx, double cz, double minR, double maxR, int count)
    {
        if (Changes == null || count <= 0 || !double.IsFinite(cx) || !double.IsFinite(cz)) return 0;
        int planted = 0;
        double now = Changes.Now;
        for (double r = Math.Max(2, minR); r <= maxR && planted < count; r += ResourceId.TreeGrid)
        {
            int steps = Math.Max(8, (int)(2 * Math.PI * r / ResourceId.TreeGrid));
            for (int i = 0; i < steps && planted < count; i++)
            {
                double a = (i + 0.5 * (r / ResourceId.TreeGrid % 2)) * 2 * Math.PI / steps;
                double x = cx + Math.Cos(a) * r, z = cz + Math.Sin(a) * r;
                var id = ForestryRules.CellOf(x, z);
                if (!PlantSpotOk(id, x, z, null) || (Buildings != null && TreeSpotBlocked(x, z, 0.35))) continue;
                bool conifer = (id.GX + id.GZ) % 2 == 0;
                var def = ResourceDatabase.Get(conifer ? ResourceDatabase.ConiferTree : ResourceDatabase.BroadleafTree);
                var plant = new TreePlant(Math.Round(x, 3), Math.Round(z, 3), conifer ? TreeKind.Conifer : TreeKind.Broadleaf, ForestryRules.ScaleFor(Changes.Seed, id, now), now, true);
                int max = ResourceRules.MaxUnits(def, plant.Scale);
                var state = new ResourceState(max, max, NodeStatus.Active, now) { Plant = plant };
                Changes.ApplyState(id, state);
                Sink?.Broadcast(new NodeChangedEvent(id, state, 0, NodeFx.None, plant.X, plant.Z));
                TreeGrown?.Invoke(0, id);
                planted++;
            }
        }
        if (planted > 0) _areaNodes.Clear(); // cached work area node lists (GameAuthority.UnitSim.cs) must see the new trees
        return planted;
    }
}
