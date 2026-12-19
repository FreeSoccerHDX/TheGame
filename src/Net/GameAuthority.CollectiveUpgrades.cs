using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.40 collective upgrades (rules and the idea: src/Game/CollectiveUpgrades.cs). CollectiveUpgradeCommand checks the research,
// the buildings and the stockpile and pays the whole order, or refuses it. Each building then has a normal running upgrade
// (GameAuthority.Upgrades.cs: material reserved, carriers, "Bauen"), only with a place in the line (Building.UpgradeQueue,
// saved and synced). While it waits the job board offers nothing for it and builders do not go there by themselves
// (NextSite); once a second the first ones are released, as many as CollectiveRules.Parallel allows next to the
// upgrades already running. Work on a waiting one (the hero, a worker sent there) releases it at once.
public sealed partial class GameAuthority
{
    /// <summary>A collective order was paid: team, number of upgrades (tests, logs).</summary>
    public event Action<int, int> CollectiveOrdered;
    /// <summary>A waiting upgrade may start now (tests, logs).</summary>
    public event Action<Building> UpgradeReleased;

    /// <summary>Running upgrades: what they looked like and since when nothing changed (not saved).</summary>
    readonly Dictionary<long, (double State, double Since)> _upgradeWatch = new();

    void HandleCollective(int netId, CollectiveUpgradeCommand c)
    {
        int team = TeamOf(netId);
        if (!CollectiveRules.Unlocked(Tech?.Of(team)))
        {
            Sink?.Send(netId, new NoticeEvent(CollectiveRules.TextLocked, true));
            return;
        }
        if (c.CancelQueued)
        {
            foreach (var b in Buildings.All.Where(b => CollectiveRules.Queued(b) && VillageRules.TeamOf(b) == team).ToList()) CancelUpgrade(netId, b.Id);
            return;
        }
        if (OrderUpgrades(team, c.Orders, out string problem) is var n and > 0) Sink?.Send(netId, new NoticeEvent(n == 1 ? "1 Ausbau geplant" : $"{n} Ausbauten geplant", false));
        else Sink?.Send(netId, new NoticeEvent(problem, true));
    }

    /// <summary>Pays and queues a whole order for a team; 0 and the reason when it cannot be done as ordered (nothing changed then).</summary>
    public int OrderUpgrades(int team, IReadOnlyCollection<UpgradeOrder> orders, out string problem)
    {
        problem = CollectiveRules.TextNothing;
        if (Buildings == null || Village == null || orders == null || !orders.Any(o => o?.Count > 0)) return 0;
        var centre = Buildings.All.FirstOrDefault(b => VillageRules.TeamOf(b) == team && b.Construction == null && VillageRules.Trains(BuildingDatabase.Get(b.Def)));
        var f = centre?.GetFootprint();
        problem = CollectiveRules.TextChanged;
        var groups = CollectiveRules.Groups(Buildings.All, team, StoreMaxLevel(team), Changes?.Seed ?? 0, TechRules.AgeIndex(Tech?.Of(team)));
        var picked = CollectiveRules.Pick(groups, orders, f?.CenterX ?? 0, f?.CenterZ ?? 0);
        if (picked == null) return 0;
        var total = CollectiveRules.Total(groups, orders);
        problem = CollectiveRules.Missing(total, item => Village.Count(team, item));
        if (problem != null) return 0;
        foreach (var c in total) Village.Take(team, c.Item, c.Amount);
        SyncVillage(team, total.Select(c => c.Item).ToArray());
        long ticket = Buildings.All.Max(b => b.UpgradeQueue);
        foreach (var (b, kind) in picked)
        {
            // Reserved like for a single upgrade (StartUpgrade): all of it has to be carried, but not to a store.
            var need = new Dictionary<string, int>(StringComparer.Ordinal);
            if (!HoldsStock(b))
                foreach (var c in UpgradeCost(b, BuildingDatabase.Get(b.Def), kind)) need[c.Item] = need.GetValueOrDefault(c.Item) + c.Amount;
            b.UpgradeMissing = UpgradeSupplyRules.Clean(need);
            b.UpgradeWait = UpgradeSupplyRules.Clean(new Dictionary<string, int>(need, StringComparer.Ordinal));
            b.UpgradeKind = kind;
            b.Upgrade = 0f;
            b.UpgradeQueue = ++ticket;
            MarkBuildingDirty(b);
            UpgradeStarted?.Invoke(b, UpgradeLines.ShownLevel(kind, UpgradeLines.Done(b, kind) + 1));
        }
        TickCollective();
        CollectiveOrdered?.Invoke(team, picked.Count);
        return picked.Count;
    }

    /// <summary>The upgrade waits for its turn: no jobs for it.</summary>
    static bool UpgradeWaits(Building b) => CollectiveRules.Queued(b);

    /// <summary>A waiting upgrade goes on now.</summary>
    void ReleaseUpgrade(Building b)
    {
        if (b == null || b.UpgradeQueue == 0) return;
        b.UpgradeQueue = 0;
        MarkBuildingDirty(b);
        UpgradeReleased?.Invoke(b);
    }

    /// <summary>Once a second (TickEconomy36): releases waiting upgrades while there are workers for more.</summary>
    void TickCollective()
    {
        List<Building> waiting = null;
        foreach (var b in Buildings.All)
            if (UpgradeWaits(b)) (waiting ??= new List<Building>()).Add(b);
        if (waiting == null)
        {
            _upgradeWatch.Clear();
            return;
        }
        var running = new Dictionary<int, int>();
        foreach (var b in Buildings.All)
        {
            if (!UpgradeRunning(b) || b.UpgradeQueue != 0) continue;
            double state = b.Upgrade.Value - (b.UpgradeMissing?.Values.Sum() ?? 0) * 1000.0 - (b.UpgradeWait?.Values.Sum() ?? 0);
            if (!_upgradeWatch.TryGetValue(b.Id, out var w) || Math.Abs(w.State - state) > 1e-6) _upgradeWatch[b.Id] = w = (state, Changes.Now);
            if (Changes.Now - w.Since > CollectiveRules.StallSeconds) continue; // nobody comes: the next ones get their turn
            int team = VillageRules.TeamOf(b);
            running[team] = running.GetValueOrDefault(team) + 1;
        }
        foreach (var line in waiting.GroupBy(VillageRules.TeamOf))
        {
            int workers = 0, idle = 0;
            foreach (var u in Units?.All ?? Enumerable.Empty<Unit>())
            {
                if (u.Team != line.Key || MilitaryRules.IsSoldier(u)) continue;
                workers++;
                if (UnitRules.CountsAsIdle(u)) idle++;
            }
            int free = CollectiveRules.Parallel(workers, idle) - running.GetValueOrDefault(line.Key);
            foreach (var b in line.OrderBy(b => b.UpgradeQueue).Take(Math.Max(0, free))) ReleaseUpgrade(b);
        }
    }
}
