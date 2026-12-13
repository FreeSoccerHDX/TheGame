using System;
using System.Collections.Generic;
using System.Linq;
using ModularSandbox.Game;

namespace ModularSandbox.Net;

// 0.34 military control (rules and texts in src/Game/Military.cs).
//
// Stances: Angreifen (default; looks for enemies), Verteidigen (only fights who attacks it), Fliehen (runs
// MilitaryRules.FleeDistance away from its attacker: UnitOrder.Flee, afterwards it guards there – or walks its patrol
// on), Standhaft (does nothing). "Stellung halten" (G) is a flag of its own (Unit.Holding): the soldier never leaves
// its spot. The stance 2 of a 0.30–0.33 save reads as Angreifen + Stellung halten (MilitaryRules.Normalize).
//
// Patrol: a loop through Unit.Patrol (flat x,z pairs; TroopCommand "patrol" with Points), Unit.PatrolIndex = the next
// point. A single point patrols between where the soldier stood and there (like before).
//
// Towers: only Bogenschützen garrison a Wachturm or Steinturm (MilitaryRules.CanGarrison) – workers have no bow. An
// archer gets UnitOrder.Work with the tower as target and is employed there like a worker was (so GarrisonOf, the
// tower window's crew list and "Hinauswerfen" stay the same), walks to it (GarrisonStep) and climbs in
// (UnitActivity.Inside; TowerInsideStep keeps it there). Ways in: right click on the own tower with archers selected
// (UnitOrderCommand Build → TroopsWalkInstead), TroopCommand "garrison" (the tower window's "Bogenschützen holen":
// the nearest idle archers fill the free places), the crew "+" and an alarm (idle archers near the tower climb in;
// "Entwarnung" lets them down). The job board offers no tower places any more; workers in towers of old saves are
// released (TowerInsideStep, TowerWork).
public sealed partial class GameAuthority
{
    /// <summary>0.34: archers sent into a tower so far (tests).</summary>
    public int GarrisonOrders { get; private set; }
    /// <summary>0.34: soldiers that fled from an attacker so far (tests).</summary>
    public int TroopFlights { get; private set; }

    // ---------------------------------------------------------------- towers

    /// <summary>TroopCommand "garrison": the given archers (or the nearest idle ones) climb into the tower. Returns how many go there.</summary>
    int GarrisonCommand(int netId, TroopCommand c)
    {
        var t = Buildings?.Get(c.Target);
        var def = BuildingDatabase.Get(t?.Def);
        if (t == null || !DefenseRules.IsTower(def) || t.Construction != null) return 0;
        int team = TeamOf(netId);
        if (!CanControl(netId, VillageRules.TeamOf(t)))
        {
            MilitaryRefuse(netId, TowerRules.TextNotOwnTower, $"garrison #{t.Id} of team {VillageRules.TeamOf(t)}");
            return 0;
        }
        List<Unit> archers;
        if (c.Units is { Count: > 0 })
        {
            if (c.Units.Count > UnitRules.MaxOrderUnits) return 0;
            var own = c.Units.Distinct().Select(Units.Get).Where(u => u != null && MayCommandTroops(team, u.Team)).ToList();
            archers = own.Where(MilitaryRules.CanGarrison).ToList();
            if (archers.Count == 0)
            {
                if (own.Count > 0) MilitaryRefuse(netId, MilitaryRules.TextArchersOnly, $"garrison #{t.Id} without archers");
                return 0;
            }
        }
        else archers = IdleArchersNear(t, def, MilitaryRules.GarrisonCallRange);
        int n = GarrisonUnits(t, def, archers, netId, walkRest: c.Units is { Count: > 0 }).Count;
        if (n == 0 && c.Units is not { Count: > 0 }) MilitaryRefuse(netId, FreeTowerPlaces(t, def) <= 0 ? MilitaryRules.TextTowerFull : MilitaryRules.TextNoArcherNear, $"garrison #{t.Id}");
        FlushUnits();
        return n;
    }

    /// <summary>Right click on an own tower with soldiers selected: the archers among them climb in (the others walk there).</summary>
    List<Unit> GarrisonOrdered(List<Unit> troops, long target, int netId)
    {
        var t = Buildings?.Get(target);
        var def = BuildingDatabase.Get(t?.Def);
        if (t == null || !DefenseRules.IsTower(def) || t.Construction != null || troops.Count == 0) return new List<Unit>();
        if (!TeamRules.CanControl(troops[0].Team, VillageRules.TeamOf(t))) return new List<Unit>();
        var archers = troops.Where(MilitaryRules.CanGarrison).ToList();
        if (archers.Count == 0)
        {
            if (netId != 0) Sink?.Send(netId, new NoticeEvent(MilitaryRules.TextArchersOnly, true));
            return archers;
        }
        return GarrisonUnits(t, def, archers, netId, walkRest: false);
    }

    /// <summary>Free crew places of a tower (crew limit minus those employed there).</summary>
    int FreeTowerPlaces(Building t, BuildingDef def)
    {
        if (!ReferenceEquals(_jobsPrimedFor, Units)) PrimeJobs();
        int taken = _employed.TryGetValue(t.Id, out var set) ? set.Count : 0;
        return TowerRules.CrewSlots(t, def) - taken;
    }

    /// <summary>Employs archers (nearest first) in the free places of a tower; returns those that go there (also those already in it).</summary>
    List<Unit> GarrisonUnits(Building t, BuildingDef def, List<Unit> archers, int netId, bool walkRest)
    {
        var done = new List<Unit>();
        int free = FreeTowerPlaces(t, def);
        var f = t.GetFootprint(def);
        var rest = new List<Unit>();
        foreach (var u in archers.OrderBy(u => f.DistanceTo(u.X, u.Z)))
        {
            if (u.Order == UnitOrder.Work && u.Target == t.Id)
            {
                done.Add(u);
                continue;
            }
            if (free <= 0)
            {
                rest.Add(u);
                continue;
            }
            Reset(u, UnitOrder.Work);
            u.Target = t.Id;
            u.Activity = UnitActivity.Idle;
            (u.Patrol, u.PatrolIndex) = (null, 0);
            TroopOf(u).Target = 0;
            Employ(u, t.Id);
            free--;
            done.Add(u);
            GarrisonOrders++;
        }
        if (rest.Count > 0 && done.Count == 0 && netId != 0) Sink?.Send(netId, new NoticeEvent(MilitaryRules.TextTowerFull, true));
        if (walkRest)
            for (int i = 0; i < rest.Count; i++)
            {
                var (ox, oz) = UnitRules.FormationOffset(i, rest.Count);
                var (sx, sz) = StandAt(rest[i], f);
                Reset(rest[i], UnitOrder.Move);
                (rest[i].GoalX, rest[i].GoalZ) = (sx + ox * 0.5, sz + oz * 0.5);
            }
        if (done.Count > 0) MilitaryChanged?.Invoke($"#{netId} team {VillageRules.TeamOf(t)} garrison #{t.Id} {t.Def} archers={done.Count} ({string.Join(",", done.Select(u => u.Id))})");
        return done;
    }

    /// <summary>Idle archers of the tower's team within <paramref name="range"/> (not holding their position), nearest first.</summary>
    List<Unit> IdleArchersNear(Building t, BuildingDef def, double range, long except = 0)
    {
        int team = VillageRules.TeamOf(t);
        var f = t.GetFootprint(def);
        RefreshSoldiers();
        return _soldiers.Where(u => u.Id != except && u.Team == team && u.Order == UnitOrder.Idle && !MilitaryRules.Holds(u) && MilitaryRules.CanGarrison(u)
                                    && !KickedFrom(u.Id, t.Id) && f.DistanceTo(u.X, u.Z) <= range)
            .OrderBy(u => f.DistanceTo(u.X, u.Z)).ToList();
    }

    /// <summary>An archer on its way into a tower (UnitOrder.Work): walks there and climbs in.</summary>
    void GarrisonStep(Unit u, UnitBrain b, double dt)
    {
        var t = Buildings?.Get(u.Target);
        var def = BuildingDatabase.Get(t?.Def);
        if (t == null || t.Construction != null || !DefenseRules.IsTower(def) || VillageRules.TeamOf(t) != u.Team || !MilitaryRules.CanGarrison(u))
        {
            TroopIdle(u);
            return;
        }
        if (u.Activity == UnitActivity.Inside) return;
        var f = t.GetFootprint(def);
        var way = WalkToDoor(u, b, t, f, dt); // 0.39: at the ladder or door of a free-standing tower (GameAuthority.Entrances.cs)
        if (way == WalkResult.Arrived)
        {
            StopWalking(b);
            Face(u, f.CenterX - u.X, f.CenterZ - u.Z);
            JobOf(u).AtWork = true;
            Mark(u, () => u.Activity = UnitActivity.Inside);
            return;
        }
        if (way == WalkResult.Failed) TroopIdle(u);
    }

    /// <summary>Crew "+" of a tower: idle archers near it fill the new place (the job board brings no workers any more).</summary>
    void FillTowerWithArchers(Building t, BuildingDef def, long except = 0)
    {
        if (t == null || !DefenseRules.IsTower(def) || t.Construction != null || FreeTowerPlaces(t, def) <= 0) return;
        GarrisonUnits(t, def, IdleArchersNear(t, def, TowerRules.SubstituteRange, except), 0, walkRest: false);
    }

    // ---------------------------------------------------------------- stance Fliehen

    /// <summary>Runs <see cref="MilitaryRules.FleeDistance"/> away from the attacker (UnitOrder.Flee; a patrol goes on afterwards).</summary>
    void TroopFlee(Unit u, TroopState s, Unit attacker)
    {
        double dx = u.X - attacker.X, dz = u.Z - attacker.Z, d = Math.Sqrt(dx * dx + dz * dz);
        if (d < 1e-3) (dx, dz, d) = (Math.Sin(u.Facing), Math.Cos(u.Facing), 1);
        var patrol = (u.Patrol, u.PatrolIndex);
        bool wasPatrol = u.Order == UnitOrder.Patrol || (u.Order == UnitOrder.Flee && u.Patrol != null);
        Reset(u, UnitOrder.Flee);
        (u.Patrol, u.PatrolIndex) = wasPatrol ? patrol : (null, 0);
        (u.GoalX, u.GoalZ) = (u.X + dx / d * MilitaryRules.FleeDistance, u.Z + dz / d * MilitaryRules.FleeDistance);
        u.Activity = UnitActivity.Idle;
        s.Target = 0;
        s.Fleeing = true;
        s.FleeLeft = MilitaryRules.FleeSeconds;
        TroopFlights++;
        MilitaryChanged?.Invoke($"#{u.Id} {u.Kind} flees from #{attacker.Id}");
    }

    void FleeStep(Unit u, UnitBrain b, TroopState s, double dt)
    {
        if (!s.Fleeing) (s.Fleeing, s.FleeLeft) = (true, MilitaryRules.FleeSeconds); // after loading a world
        s.FleeLeft -= dt;
        var r = Walk(u, b, u.GoalX, u.GoalZ, 0.6, dt);
        if (r == WalkResult.Walking && s.FleeLeft > 0) return;
        s.Fleeing = false;
        if (u.Patrol is { Length: >= 2 })
        {
            var patrol = (u.Patrol, u.PatrolIndex);
            Reset(u, UnitOrder.Patrol);
            (u.Patrol, u.PatrolIndex) = patrol;
            (u.AnchorX, u.AnchorZ) = (u.X, u.Z);
        }
        else TroopIdle(u); // guards where it ran to
    }
}
