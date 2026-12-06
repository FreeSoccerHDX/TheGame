using System;
using System.Collections.Generic;
using System.Linq;
using ModularSandbox.Game;

namespace ModularSandbox.Net;

// 0.13: workers sent to a finished workplace by the player (UnitOrderCommand Build on a field, mill, mine …)
// are employed there at once. Before, the order only walked them next to the building, where they stood idle
// through the board's grace after a player's order (JobRules.IdleGrace) until the job board employed them —
// or gave them some other job. Now they get UnitOrder.Work with the building as target (pinned: Auto = false,
// the board leaves them alone) up to the free worker slots; the rest walks next to it as before.
public sealed partial class GameAuthority
{
    /// <summary>Workers employed directly by a player's order so far (tests, logs).</summary>
    public int OrderEmployCount { get; private set; }

    /// <summary>Employs the ordered units (nearest first) at a finished workplace of their team; returns those that work there now.</summary>
    List<Unit> EmployOrdered(Building b, List<Unit> units)
    {
        var hired = new List<Unit>();
        var def = BuildingDatabase.Get(b?.Def);
        if (def == null || def.WorkerSlots <= 0 || b.Construction != null || units.Count == 0) return hired;
        if (DefenseRules.IsTower(def)) return hired; // 0.34: only Bogenschützen garrison towers (TroopsWalkInstead)
        if (VillageRules.TeamOf(b) != units[0].Team) return hired;
        if (!ReferenceEquals(_jobsPrimedFor, Units)) PrimeJobs();
        int taken = _employed.TryGetValue(b.Id, out var set) ? set.Count : 0;
        var f = b.GetFootprint(def);
        foreach (var u in units.OrderBy(u => f.DistanceTo(u.X, u.Z)))
        {
            if (u.Order == UnitOrder.Work && u.Target == b.Id)
            {
                if (u.Auto) Mark(u, () => u.Auto = false); // stays, now pinned by the player
                hired.Add(u);
                continue;
            }
            if (taken >= UpgradeRules.WorkerSlots(b, def)) continue; // 0.15: upgraded buildings employ more
            Reset(u, UnitOrder.Work);
            u.Target = b.Id;
            Employ(u, b.Id);
            taken++;
            hired.Add(u);
            OrderEmployCount++;
        }
        return hired;
    }
}
