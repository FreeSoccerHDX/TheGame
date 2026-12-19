using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.39 (agent C, playtest "Arbeiter und Soldaten sollen immer die Eingangsseite benutzen"): the ONE place that says where
// units go into a building, hand something in, wait, shelter and come out: in front of the model front (EntranceRules,
// turned with the building), where the build preview shows the arrow.
//   - DoorOf(b): the free spots in front of the entrance, cached per building (no tree, rock, water or other building on
//     them). Stores (drop-offs) use their whole front side in two rows, so many workers at once do not jam; other
//     buildings two lanes at the door. Every unit has its own spot (by id).
//   - The front is completely covered: the next side with free spots is the entrance; none at all: any side,
//     the old rule (StandAt).
//   - The front is free but a unit finds no way to it (fenced in): that unit tries the other sides, last the old rule
//     (DoorFailed); when two units got in at another side, everybody uses that one for a while. So nobody gets stuck.
//   - Towers have a ladder or door at the front too (DoorRules turns it to the village's side of a wall); one in a wall
//     whose door still faces the enemy is entered at the nearest side.
// Fields, pastures, walls and construction sites are worked at from any side as before. Only moving units ask here, the
// answer is a dictionary lookup and a few multiplications.
public sealed partial class GameAuthority
{
    /// <summary>Seconds the spots of a building are kept, a unit uses another side, and a whole building does.</summary>
    const double DoorCacheSeconds = 12, SideDoorSeconds = 60, AnySideSeconds = 120;

    sealed class DoorInfo
    {
        public (double X, double Z)[] Spots;
        public int Rotation;
        public bool Wide;
        public double Until;
        public int SideUses;
        /// <summary>Free spots of the other sides (index = order of SideOrder), looked up when a unit needs them.</summary>
        public readonly (double X, double Z)[][] Other = new (double, double)[4][];
    }

    /// <summary>Quarter turns from the front: front, right, left, back.</summary>
    static readonly int[] SideOrder = { 0, 1, 3, 2 };

    readonly Dictionary<long, DoorInfo> _doors = new();
    readonly List<Building> _doorNear = new();
    BuildingStore _doorsFor;
    int _doorsCount = -1;

    /// <summary>Units that used another side because they found no way to the entrance (tests).</summary>
    public int SideDoorUses { get; private set; }

    /// <summary>The entrance of a building as units use it now; null = any side (no entrance, or nothing free).</summary>
    DoorInfo DoorOf(Building b)
    {
        if (b == null || Buildings == null) return null;
        if (!ReferenceEquals(_doorsFor, Buildings) || _doorsCount != Buildings.All.Count)
        {
            (_doorsFor, _doorsCount) = (Buildings, Buildings.All.Count);
            _doors.Clear();
        }
        if (_doors.TryGetValue(b.Id, out var d) && JobTime < d.Until && JobTime >= d.Until - AnySideSeconds) return d.Spots.Length > 0 ? d : null;
        _doors[b.Id] = d = FindDoor(b);
        return d.Spots.Length > 0 ? d : null;
    }

    DoorInfo FindDoor(Building b)
    {
        var def = BuildingDatabase.Get(b.Def);
        var info = new DoorInfo { Spots = Array.Empty<(double, double)>(), Until = JobTime + DoorCacheSeconds + b.Id % 8 * 0.5 };
        if (!EntranceRules.HasDoor(def)) return info;
        var f = b.GetFootprint(def);
        double reach = Math.Max(f.W, f.D) * 0.5 + 2.5;
        Buildings.Near(f.CenterX, f.CenterZ, reach, _doorNear);
        if (DefenseRules.IsTower(def))
            foreach (var o in _doorNear)
                if (o.Id != b.Id && BuildingDatabase.Get(o.Def) is { Defense: not null } od && !DefenseRules.IsTower(od) && Touches(f, o.GetFootprint(od)))
                {
                    // Part of a wall: the door counts if it is on the inner side (DoorRules turns it there), else any side does.
                    int team = VillageRules.TeamOf(b);
                    if (DoorRules.Home(Buildings, f, team) == null || DoorRules.TowerSide(def, f, b.Rotation, team, Buildings, GroundAt, b.Id) != b.Rotation) return info;
                    break;
                }
        info.Wide = DropOffCheck(b);
        for (int i = 0; i < SideOrder.Length; i++)
        {
            if (SideSpots(b, info, i) is not { Length: > 0 } free) continue;
            info.Rotation = SideRotation(b, i);
            info.Spots = free;
            break;
        }
        return info;
    }

    static int SideRotation(Building b, int side) => ((b.Rotation + SideOrder[side]) % 4 + 4) % 4;

    /// <summary>The free spots of a side (index into SideOrder).</summary>
    (double X, double Z)[] SideSpots(Building b, DoorInfo info, int side)
    {
        if (info.Other[side] is { } known) return known;
        var def = BuildingDatabase.Get(b.Def);
        bool mine = MineRules.IsWallMine(def);
        if (side > 0 && mine) return info.Other[side] = Array.Empty<(double, double)>(); // rock on the other sides
        var f = b.GetFootprint(def);
        Buildings.Near(f.CenterX, f.CenterZ, Math.Max(f.W, f.D) * 0.5 + 2.5, _doorNear);
        var free = EntranceRules.Spots(f, SideRotation(b, side), info.Wide);
        free.RemoveAll(p => !DoorSpotFree(b, p.X, p.Z, mine));
        return info.Other[side] = free.ToArray();
    }

    /// <summary>A building was placed: the towers next to it turn their door to a free side, in a wall to the village's side.</summary>
    void TurnTowersAt(Building placed)
    {
        var pd = BuildingDatabase.Get(placed.Def);
        if (!DoorRules.Blocks(pd) && !DefenseRules.IsGate(pd)) return;
        var pf = placed.GetFootprint(pd);
        foreach (var t in Buildings.Near(pf.CenterX, pf.CenterZ, Math.Max(pf.W, pf.D) + 3))
        {
            var td = BuildingDatabase.Get(t.Def);
            if (t.Id == placed.Id || t.Level != 0 || !DefenseRules.IsTower(td)) continue;
            var f = t.GetFootprint(td);
            if (!Touches(pf, f) && !EntranceRules.Cells(f, t.Rotation).Any(c => pf.Contains(c.X + 0.5, c.Z + 0.5))) continue;
            int side = DoorRules.TowerSide(td, f, t.Rotation, VillageRules.TeamOf(t), Buildings, GroundAt, t.Id);
            if (side < 0 || side == t.Rotation) continue;
            Buildings.Turn(t, side);
            _doors.Remove(t.Id);
            BroadcastBuilding(t, 0);
        }
    }

    static bool Touches(Footprint a, Footprint b) => a.X0 <= b.X1 && b.X0 <= a.X1 && a.Z0 <= b.Z1 && b.Z0 <= a.Z1;

    bool DoorSpotFree(Building b, double x, double z, bool mine)
    {
        if (GroundAt != null && !(GroundAt(x, z) > WaterLevel)) return false;
        if (ObstacleAt(x, z, UnitRules.Radius)) return false;
        foreach (var o in _doorNear)
        {
            if (o.Id == b.Id) continue;
            var od = BuildingDatabase.Get(o.Def);
            if (o.GetFootprint(od).DistanceTo(x, z) < UnitRules.Radius && !LevelRules.IsWalkable(o, od) && !FriendlyPasses(o)) return false;
        }
        return mine || !InMineFill(x, z, UnitRules.Radius);
    }

    bool UsesSide(Unit u, Building b) => _brains.TryGetValue(u.Id, out var br) && br.SideDoor == b.Id && JobTime < br.SideUntil && JobTime >= br.SideUntil - SideDoorSeconds;

    /// <summary>The spots this unit uses and their side; null = any side (StandAt).</summary>
    (double X, double Z)[] SpotsFor(Unit u, Building b, out int rotation, out bool wide)
    {
        (rotation, wide) = (0, false);
        if (DoorOf(b) is not { } d) return null;
        (rotation, wide) = (d.Rotation, d.Wide);
        if (!UsesSide(u, b)) return d.Spots;
        int side = Brain(u).SideTurn;
        if (side >= SideOrder.Length) return null;
        rotation = SideRotation(b, side);
        return SideSpots(b, d, side) is { Length: > 0 } s ? s : null;
    }

    /// <summary>Where this unit goes to enter, hand in or fetch at the building (its own spot in front of the entrance).</summary>
    (double X, double Z) DoorFor(Unit u, Building b, Footprint f) =>
        SpotsFor(u, b, out _, out _) is { } spots ? spots[(int)(u.Id % spots.Length)] : StandAt(u, f);

    /// <summary>
    /// The unit is at the building's entrance: at its own spot; while it hands in at a store (UnitBrain.Handled) anywhere in
    /// front of it (others push it about). Buildings without an entrance: within BuildingReach of any side, as before.
    /// </summary>
    bool AtDoor(Unit u, Building b, Footprint f)
    {
        if (SpotsFor(u, b, out int rotation, out bool wide) is not { } spots) return f.DistanceTo(u.X, u.Z) <= UnitRules.BuildingReach;
        var (x, z) = spots[(int)(u.Id % spots.Length)];
        if (Dist(u.X, u.Z, x, z) <= 0.5) return true;
        return _brains.TryGetValue(u.Id, out var br) && br.Handled && EntranceRules.InFront(f, rotation, u.X, u.Z, 2.4, wide ? double.NaN : 1.8);
    }

    /// <summary>The walk to the entrance ended short of it: true = in front of it anyway (good enough) or no side left, false = the unit tries the next side now.</summary>
    bool DoorFailed(Unit u, Building b, Footprint f)
    {
        if (DoorOf(b) is not { } d || SpotsFor(u, b, out int rotation, out bool wide) is not { } spots) return true;
        // Close to its spot and nothing in between: good enough (a spot pushed full, a path that ended a step short).
        var (x, z) = spots[(int)(u.Id % spots.Length)];
        if (Dist(u.X, u.Z, x, z) <= 1.0 && EntranceRules.InFront(f, rotation, u.X, u.Z, 2.4, wide ? double.NaN : 1.8)) return true;
        var br = Brain(u);
        int side = UsesSide(u, b) ? br.SideTurn + 1 : 0;
        while (side < SideOrder.Length && (SideRotation(b, side) == d.Rotation || SideSpots(b, d, side).Length == 0)) side++;
        (br.SideDoor, br.SideUntil, br.SideTurn) = (b.Id, JobTime + SideDoorSeconds, side);
        br.HasGoal = false;
        SideDoorUses++;
        return false;
    }

    /// <summary>The unit got to the building at another side: the second one makes it the entrance for everybody for a while (the front is fenced in).</summary>
    void NoteSideDoor(Unit u, Building b)
    {
        if (!UsesSide(u, b) || DoorOf(b) is not { } d || ++d.SideUses < 2) return;
        (d.Spots, d.Rotation) = (SpotsFor(u, b, out int rotation, out _) ?? Array.Empty<(double, double)>(), rotation);
        d.Until = JobTime + AnySideSeconds;
    }

    /// <summary>The crowd in front of a store pushed the unit over the wall line: back out in front (else it would search its way from inside the building).</summary>
    void KeepOutside(Unit u, Building b, Footprint f)
    {
        if (!f.Contains(u.X, u.Z) || SpotsFor(u, b, out int rotation, out _) is null) return;
        var (dx, dz) = MineRules.Front(rotation);
        double half = (dx != 0 ? f.W : f.D) * 0.5, o = (u.X - f.CenterX) * dx + (u.Z - f.CenterZ) * dz - half;
        if (o < -1) return; // deep inside: not pushed (a site finished around it, StepUnitsOutOf)
        u.X += dx * (UnitRules.Radius - o);
        u.Z += dz * (UnitRules.Radius - o);
    }

    /// <summary>The fallback for crowds (shelter): any side of the building is good for this unit for a while.</summary>
    void UseAnySide(UnitBrain br, Building b) => (br.SideDoor, br.SideUntil, br.SideTurn) = (b.Id, JobTime + SideDoorSeconds, SideOrder.Length);

    /// <summary>One step towards the entrance: Arrived = there (or at another side, see DoorFailed), Failed = no way to any side.</summary>
    WalkResult WalkToDoor(Unit u, UnitBrain br, Building b, Footprint f, double dt)
    {
        KeepOutside(u, b, f);
        if (AtDoor(u, b, f))
        {
            StopWalking(br);
            NoteSideDoor(u, b);
            return WalkResult.Arrived;
        }
        var (x, z) = DoorFor(u, b, f);
        var r = Walk(u, br, x, z, 0.2, dt);
        if (r == WalkResult.Failed) return SpotsFor(u, b, out _, out _) == null ? WalkResult.Failed : DoorFailed(u, b, f) ? WalkResult.Arrived : WalkResult.Walking;
        return AtDoor(u, b, f) ? r : WalkResult.Walking;
    }

    /// <summary>GoTo (workplace jobs) to the entrance: true = there.</summary>
    bool GoToDoor(Unit u, FoodJob j, Building b, Footprint f)
    {
        KeepOutside(u, b, f);
        if (AtDoor(u, b, f))
        {
            j.Moving = false;
            NoteSideDoor(u, b);
            return true;
        }
        var (x, z) = DoorFor(u, b, f);
        if (!GoTo(u, j, x, z)) return false;
        if (AtDoor(u, b, f) || DoorFailed(u, b, f)) return true;
        j.Reached = false;
        return false;
    }

    /// <summary>0.38: where workers enter and leave a building: in front of the middle of the model front (−Z at rotation 0, turned with the building); 0.39: or of the side used instead when the front is covered.</summary>
    (double X, double Z) DoorStand(Building b, Footprint f)
    {
        if (DoorOf(b) is { } d) return d.Spots[0];
        var (dx, dz) = MineRules.Front(b.Rotation);
        double half = dx != 0 ? f.W * 0.5 : f.D * 0.5, gap = EntranceRules.SpotGap;
        return (f.CenterX + dx * (half + gap), f.CenterZ + dz * (half + gap));
    }

    /// <summary>Where the <paramref name="n"/>-th new unit of a building appears (trained worker or soldier): a spot in front of its entrance.</summary>
    public (double X, double Z) DoorExit(Building b, long n = 0)
    {
        if (DoorOf(b) is { } d) return d.Spots[(int)(Math.Abs(n) % d.Spots.Length)];
        return DoorStand(b, b.GetFootprint());
    }

    /// <summary>
    /// A hidden unit becomes visible again: at the entrance. Usually it stands there already (it went in there); one that
    /// went in on another side (the entrance side changed meanwhile) is moved, but only where its old spot can be reached from.
    /// </summary>
    void PlaceAtDoor(Unit u, Building b)
    {
        if (u.Activity != UnitActivity.Inside || b == null || UsesSide(u, b) || DoorOf(b) is not { } d) return;
        var f = b.GetFootprint();
        if (EntranceRules.InFront(f, d.Rotation, u.X, u.Z, 2.4)) return;
        var (x, z) = d.Spots[(int)(u.Id % d.Spots.Length)];
        var nav = UnitNav(x, z, u.X, u.Z);
        var (sh, sl, son) = UnitStand(x, z, nav.Ground);
        var search = new NavSearch(nav, x, z, sh, sl, son, u.X, u.Z, UnitGoalLevel(u.X, u.Z), UnitSearchBudget) { HeuristicWeight = UnitSearchWeight };
        while (search.Status == NavStatus.Searching) search.Step(500);
        if (search.Status != NavStatus.Found) return;
        (u.X, u.Z) = (x, z);
        if (_brains.TryGetValue(u.Id, out var br)) StopWalking(br);
        Units.Touch(u);
        _unitsDirty.Add(u.Id);
    }

    /// <summary>Hook of Reset: a new order takes a unit out of the building it is in (a sleeper out of his house).</summary>
    void DoorOnReset(Unit u)
    {
        if (AtSea(u)) return; // 0.40: he is in his boat, not in the hut (GameAuthority.Fishing.cs)
        if (u.Activity == UnitActivity.Inside) PlaceAtDoor(u, Buildings?.Get(u.Home != 0 ? u.Home : u.Target));
    }
}
