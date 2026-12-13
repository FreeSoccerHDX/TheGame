using System;
using System.Collections.Generic;
using System.Linq;
using ModularSandbox.Game;

namespace ModularSandbox.Net;

// 0.40 (agent L): piles close together become one (rules: src/Game/ItemPilesMerge.cs). A drop joins at once (PileStore.Drop);
// piles already lying there (older saves, loot of a battle) are looked at a few per tick, so the cost does not grow with
// their number. Network: the usual PileRemovedEvent and PileUpsertEvent.
public sealed partial class GameAuthority
{
    /// <summary>Workers that carry from one big pile at the same time.</summary>
    public const int PileCarriers = 4;
    /// <summary>Piles looked at per tick (5 000 piles: once around in about 35 s).</summary>
    const int MergeBudget = 5;
    /// <summary>Seconds until all piles are looked at again after a round in which nothing was joined and no pile came.</summary>
    const double MergePause = 30;

    /// <summary>The ground of the unit paths: exact on the half-metre grid and remembered until the terrain changes (wall lines and their preview).</summary>
    public Func<double, double, float> GridGround => _gridGround ??= (x, z) => UnitGround()(x, z);
    Func<double, double, float> _gridGround;

    double _mergeWait;
    readonly List<Building> _mergeNear = new();

    /// <summary>A pile was merged into another one: the id that is gone, the pile that grew (tests).</summary>
    public event Action<long, ItemPile> PilesMerged;

    void InitPileMerging()
    {
        if (Piles == null) return;
        Piles.MayJoin = PileWayClear;
        Piles.IsGoods = VillageRules.CanDeposit;
    }

    void TickPileMerging(double dt)
    {
        if (Piles == null) return;
        if (Piles.MergeRoundDone && (_mergeWait += dt) < MergePause) return;
        _mergeWait = 0;
        Piles.MergeStep(MergeBudget, (gone, kept) =>
        {
            Sink?.Broadcast(new PileRemovedEvent(gone));
            Sink?.Broadcast(new PileUpsertEvent(kept.Clone(), 0));
            // Workers on their way to the pile that is gone walk on to the one that has its items now.
            foreach (var u in Units.All)
                if (u.Order == UnitOrder.Haul && u.Target == gone) Mark(u, () => (u.Target, u.GoalX, u.GoalZ) = (kept.Id, kept.X, kept.Z));
            foreach (var b in _brains.Values)
                if (b.HaulPile == gone) b.HaulPile = kept.Id;
            PilesMerged?.Invoke(gone, kept);
        });
    }

    /// <summary>
    /// The straight line between two piles can be walked: no cliff or steep step, no wall or other building, no trunk, rock or
    /// cave wall, both on land or both in the water. Whoever reaches one pile reaches the other.
    /// </summary>
    bool PileWayClear(double ax, double az, double bx, double bz)
    {
        const double Step = 0.25;
        double dx = bx - ax, dz = bz - az, len = Math.Sqrt(dx * dx + dz * dz);
        int n = Math.Max(1, (int)Math.Ceiling(len / Step));
        Buildings?.Near((ax + bx) * 0.5, (az + bz) * 0.5, len * 0.5 + 1, _mergeNear);
        var ground = GroundAt == null ? null : UnitGround();
        float last = 0;
        bool wet = false;
        for (int i = 0; i <= n; i++)
        {
            double x = ax + dx * i / n, z = az + dz * i / n;
            if (ground != null)
            {
                float h = ground(x, z);
                if (i == 0) wet = h <= WaterLevel;
                else if (Math.Abs(h - last) > LevelRules.MaxStep * 0.5f || h <= WaterLevel != wet) return false;
                last = h;
            }
            if (Buildings != null)
                foreach (var b in _mergeNear)
                {
                    var def = BuildingDatabase.Get(b.Def);
                    if (!WalkRules.Passes(WalkRules.TopOf(def), 0f) && b.GetFootprint(def).Contains(x, z)) return false;
                }
            if (ground != null && ObstacleAt(x, z, 0.05f)) return false;
        }
        return true;
    }
}
