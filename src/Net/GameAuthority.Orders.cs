using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// Workers sent to a finished building by the player (UnitOrderCommand Build). Any building with worker places employs them
// at once, on every intelligence level: UnitOrder.Work with the building as target, pinned (Auto = false, the job board
// leaves them alone). An explicit order takes the place of an automatic worker, but not of one the player placed himself.
// Whoever gets no place walks next to the building and says why (GameAuthority.OrderNotes.cs).
public sealed partial class GameAuthority
{
    /// <summary>Workers employed directly by a player's order so far (tests, logs).</summary>
    public int OrderEmployCount { get; private set; }
    /// <summary>Automatic workers that gave their place to an ordered one so far (tests, logs).</summary>
    public int OrderDisplaceCount { get; private set; }

    void OrderToBuilding(int netId, Building b, List<Unit> units)
    {
        var def = BuildingDatabase.Get(b.Def);
        var f = b.GetFootprint(def);
        string why = NoWorkplace(b, def, units[0].Team, out bool quiet);
        var hired = why == null ? EmployOrdered(b, def, units, netId, out why) : new List<Unit>();
        if (b.Construction == null && DefenseRules.IsTower(def)) Sink?.Send(netId, new NoticeEvent(MilitaryRules.TextArchersOnly, true)); // workers have no bow
        var rest = units.Where(u => !hired.Contains(u)).ToList();
        if (rest.Count > 0 && VillageRules.TeamOf(b) == units[0].Team && b.Construction == null && TransportRules.Applies(def))
        {
            // Every place is taken: the others carry for the building while it has something to carry (GameAuthority.Transport.cs).
            foreach (var u in rest.ToList())
            {
                if (u.Kind != UnitRules.Worker || !CarryTrip(b, null, WorkerCarryCapacity(u.Team), out _, out _)) continue;
                OrderTransport(u, b, once: false);
                rest.Remove(u);
            }
            if (rest.Count == 0) why = null;
        }
        if (why != null && !quiet) OrderNote(netId, f.CenterX, f.CenterZ, why);
        else if (hired.Count > 0 && WorkplaceTrouble(b, def, hired) is { } trouble)
        {
            OrderNote(netId, f.CenterX, f.CenterZ, trouble);
            foreach (var u in hired) JobOf(u).AnnounceUntil = double.NegativeInfinity; // said already
        }
        for (int i = 0; i < rest.Count; i++)
        {
            var (ox, oz) = UnitRules.FormationOffset(i, rest.Count);
            var (sx, sz) = DoorFor(rest[i], b, f); // in front of the entrance
            Reset(rest[i], UnitOrder.Move);
            rest[i].GoalX = sx + ox * 0.5;
            rest[i].GoalZ = sz + oz * 0.5;
            if (why != null && !quiet) KeepOrderReason(rest[i], why);
        }
    }

    /// <summary>Why nobody can work in this building now (null = it has worker places); quiet = nothing to complain about, it is only a place to walk to.</summary>
    string NoWorkplace(Building b, BuildingDef def, int team, out bool quiet)
    {
        quiet = def == null || WayRules.IsLine(def) || WayRules.KindOf(def) != null || LevelRules.IsWalkable(def) || DefenseRules.IsGate(def);
        if (VillageRules.TeamOf(b) != team) return OrderReasons.NotYours;
        if (b.Construction != null) return PierRules.IsPier(def) ? OrderReasons.PierFirst : OrderReasons.Unfinished;
        if (DefenseRules.IsTower(def)) return MilitaryRules.TextArchersOnly;
        if (def == null || def.WorkerSlots <= 0) return OrderReasons.NoPlaces;
        return DefenseRules.Wrecked(b) ? OrderReasons.Broken : null;
    }

    /// <summary>Employs the ordered units, nearest first; returns those that work there now and why the others do not (null = all do).</summary>
    List<Unit> EmployOrdered(Building b, BuildingDef def, List<Unit> units, int netId, out string why)
    {
        why = null;
        var hired = new List<Unit>();
        var f = b.GetFootprint(def);
        int slots = TowerRules.CrewSlots(b, def);
        foreach (var u in units.OrderBy(u => u.Order == UnitOrder.Work && u.Target == b.Id ? -1 : f.DistanceTo(u.X, u.Z)))
        {
            if (u.Order == UnitOrder.Work && u.Target == b.Id)
            {
                if (u.Auto) Mark(u, () => u.Auto = false); // stays, now pinned by the player
                hired.Add(u);
                continue;
            }
            var there = _employed.TryGetValue(b.Id, out var set) ? set.Select(Units.Get).Where(o => o != null).ToList() : new List<Unit>();
            if (there.Count >= slots)
            {
                var out1 = there.Where(o => o.Auto).OrderBy(o => JobOf(o).AtWork).ThenByDescending(o => f.DistanceTo(o.X, o.Z)).FirstOrDefault();
                if (out1 == null)
                {
                    why = OrderReasons.Taken(there.OrderBy(o => o.Id).ToList());
                    continue;
                }
                Displace(out1, b);
            }
            Reset(u, UnitOrder.Work);
            u.Target = b.Id;
            Employ(u, b.Id);
            NoteOrdered(u, netId, f.CenterX, f.CenterZ);
            hired.Add(u);
            OrderEmployCount++;
        }
        return hired;
    }

    /// <summary>An automatic worker gives his place up and looks for other work (not here again for a while).</summary>
    void Displace(Unit u, Building b)
    {
        _mineJobs.Remove(u.Id);
        BlockTarget(u.Id, b.Id, JobTime + OccupantRules.KickOutCooldown);
        SetIdle(u);
        OrderDisplaceCount++;
        if (!IntelligenceRules.UsesBoard(WorkerLevel(u))) KeepOrderReason(u, OrderReasons.Displaced);
    }

    /// <summary>
    /// An upgrade or repair runs at a workplace that can go on working: builders beyond its builder places take free
    /// worker places instead of standing around. Returns the units that are to build.
    /// </summary>
    List<Unit> BuildersOf(int netId, Building b, List<Unit> units)
    {
        var def = BuildingDatabase.Get(b.Def);
        if (b.Construction != null || DemolishRules.Running(b) || NoWorkplace(b, def, units[0].Team, out _) != null) return units;
        var f = b.GetFootprint(def);
        int there = Units.All.Count(o => o.Order == UnitOrder.Build && o.Target == b.Id && !units.Contains(o));
        int open = System.Math.Max(0, UpgradeRules.BuildersOf(def) - there);
        if (units.Count <= open) return units;
        var byWay = units.OrderBy(u => f.DistanceTo(u.X, u.Z)).ToList();
        var hired = EmployOrdered(b, def, byWay.Skip(open).ToList(), netId, out _);
        return units.Where(u => !hired.Contains(u)).ToList();
    }
}
