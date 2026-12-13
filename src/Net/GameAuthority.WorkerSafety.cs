using System;
using System.Collections.Generic;
using ModularSandbox.Game;

namespace ModularSandbox.Net;

// 0.36 worker AI (agent F, playtest 0.35):
// - Fleeing: "Wenn Arbeiter Schaden bekommen sollten sie immer so weit wie möglich aus der Gefahr herauslaufen …". A worker
//   hurt by an enemy no longer fights back: it runs to a shelter (a store of its team – town centre or storehouse – or a
//   house) that lies at least SafeDistance from the danger, else to the one farthest from it, and waits there until the
//   danger spot was quiet for DangerQuietSeconds (30 s: no enemy within DangerRadius) and – if it fled badly hurt – it is
//   healed. The board sends nobody to jobs or trees near an active danger spot, so nobody walks straight back in.
//   Player orders win: a worker on a manual Move or Attack order never flees by itself, other manual orders only when
//   badly hurt (below CombatRules.WorkerFleeBelow). "Alarm" works as before (town centre).
// - Felling bags: what a felled tree drops (sticks, sapling, apples, resin) is carried to the store by the woodcutter
//   before he looks for the next tree (one kind per trip; items the store has no room for stay and the sapling may take
//   root as before). A full load still goes to the store before the tree is down.
// - Slopes: the path search of workers charges steep but walkable ground (NavWorld.SlopeCost, see Navigation.cs);
//   an automatic gatherer whose found path is a long detour (PathDetourFactor) drops that tree or rock and takes another.
public sealed partial class GameAuthority
{
    /// <summary>Seconds without an enemy near a danger spot before fled workers go back (tests may shorten it).</summary>
    public double DangerQuietSeconds { get; set; } = 30;
    /// <summary>An enemy within this distance of a danger spot keeps it active; jobs within it are not given out.</summary>
    public const double DangerRadius = 20;
    /// <summary>A shelter at least this far from the danger is preferred.</summary>
    public const double SafeDistance = 28;
    /// <summary>Path length over straight distance above which an automatic gatherer skips its target (plus PathDetourSlack m).</summary>
    public const double PathDetourFactor = 2.2, PathDetourSlack = 10;

    sealed class DangerSpot
    {
        public int Team;
        public double X, Z, Until;
    }

    sealed class FleeInfo
    {
        public double FromX, FromZ;
        public bool Hurt;
        public long Shelter;
    }

    readonly List<DangerSpot> _danger = new();
    readonly Dictionary<long, FleeInfo> _fleeInfo = new();
    double _dangerScan;

    /// <summary>Fled workers that went back to work after the danger was over (tests, logs).</summary>
    public int FleesEnded { get; private set; }

    /// <summary>True while a danger spot of the team is active within DangerRadius of (x, z).</summary>
    public bool DangerAt(int team, double x, double z)
    {
        if (_danger.Count == 0) return false;
        foreach (var d in _danger)
            if (d.Team == team && d.Until > _combatClock && Dist(d.X, d.Z, x, z) <= DangerRadius) return true;
        return false;
    }

    void NoteDanger(int team, double x, double z)
    {
        foreach (var d in _danger)
            if (d.Team == team && Dist(d.X, d.Z, x, z) <= DangerRadius * 0.5)
            {
                d.Until = _combatClock + DangerQuietSeconds;
                return;
            }
        _danger.Add(new DangerSpot { Team = team, X = x, Z = z, Until = _combatClock + DangerQuietSeconds });
    }

    /// <summary>Once a second (StepUnits): an enemy near a spot keeps it active; expired spots go.</summary>
    void TickDanger(double dt)
    {
        if (_danger.Count == 0) return;
        _dangerScan += dt;
        if (_dangerScan < 1.0) return;
        _dangerScan = 0;
        _danger.RemoveAll(d => d.Until <= _combatClock);
        if (_danger.Count == 0 || EnemyMode == EnemyMode.Peaceful) return; // shy wolves are no danger
        foreach (var e in Units.All)
        {
            if (!CombatRules.IsHostile(e)) continue;
            foreach (var d in _danger)
                if (Dist(d.X, d.Z, e.X, e.Z) <= DangerRadius) d.Until = Math.Max(d.Until, _combatClock + DangerQuietSeconds);
        }
    }

    /// <summary>
    /// A worker took damage (HurtUnit). Replaces the 0.14 "defend itself": it notes the danger and flees unless a player's
    /// order holds it (Move/Attack always, other manual orders while it is not badly hurt).
    /// </summary>
    void WorkerHurt36(Unit w, Unit attacker)
    {
        bool enemy = attacker != null && CombatRules.IsHostile(attacker);
        double ax = enemy ? attacker.X : w.X, az = enemy ? attacker.Z : w.Z;
        if (enemy) NoteDanger(w.Team, ax, az);
        bool critical = CombatRules.Fraction(w) < CombatRules.WorkerFleeBelow;
        if (w.Order == UnitOrder.Flee)
        {
            if (_fleeInfo.TryGetValue(w.Id, out var fi) && enemy) (fi.FromX, fi.FromZ, fi.Hurt) = (ax, az, fi.Hurt || critical);
            return;
        }
        if (!enemy && !critical) return;
        if (!w.Auto && w.Order is UnitOrder.Move or UnitOrder.Attack) return; // the player's order wins until it is done
        if (!w.Auto && w.Order != UnitOrder.Idle && !critical) return;
        if (w.Activity == UnitActivity.Inside && !critical) return; // inside a mine or a tower: safe
        StartFlee(w, alarm: false);
        SetWaitReason(w, WaitReasons.Fleeing); // 0.36: at once, so the same update never shows the flight with the old reason ("Keine Arbeit")
        _fleeInfo[w.Id] = new FleeInfo { FromX = ax, FromZ = az, Hurt = critical };
        ChooseShelter(w, _fleeInfo[w.Id]);
    }

    /// <summary>Stores and houses of the team: the nearest one at least SafeDistance from the danger, else the farthest from it.</summary>
    void ChooseShelter(Unit u, FleeInfo fi)
    {
        Building best = null, far = null;
        double bestD = double.MaxValue, farD = -1;
        foreach (var b in Buildings.All)
        {
            if (VillageRules.TeamOf(b) != u.Team || b.Construction != null) continue;
            var def = BuildingDatabase.Get(b.Def);
            if (!(DropOffCheck(b) || def?.Id == VillageRules.House)) continue;
            var f = b.GetFootprint(def);
            double danger = f.DistanceTo(fi.FromX, fi.FromZ), d = f.DistanceTo(u.X, u.Z);
            if (danger >= SafeDistance && d < bestD) (best, bestD) = (b, d);
            if (danger > farD) (far, farD) = (b, danger);
        }
        fi.Shelter = (best ?? far)?.Id ?? 0;
        Mark(u, () => u.Target = fi.Shelter);
    }

    /// <summary>A worker fleeing on its own (not the alarm): to its shelter, wait there until the danger is over.</summary>
    void SafeFleeStep(Unit u, UnitBrain b, CombatState c, double dt)
    {
        if (!_fleeInfo.TryGetValue(u.Id, out var fi))
        {
            fi = _fleeInfo[u.Id] = new FleeInfo { FromX = u.X, FromZ = u.Z, Hurt = CombatRules.Fraction(u) < CombatRules.WorkerHealed };
            ChooseShelter(u, fi);
        }
        var shelter = fi.Shelter != 0 ? Buildings.Get(fi.Shelter) : null;
        if (fi.Shelter != 0 && shelter == null) ChooseShelter(u, fi);
        bool safe;
        if (shelter != null)
        {
            var f = shelter.GetFootprint();
            // 0.39: in front of the entrance (a unit that finds no way there: any side).
            var (sx, sz) = EntranceRules.ShelterSpot(f, DoorOf(shelter)?.Rotation ?? shelter.Rotation, u.Id);
            safe = f.DistanceTo(u.X, u.Z) <= CombatRules.ShelterRadius && (UsesSide(u, shelter) || Dist(u.X, u.Z, sx, sz) <= 0.8);
            if (!safe)
            {
                c.Running = true;
                SetWaitReason(u, WaitReasons.Fleeing);
                if (Walk(u, b, sx, sz, 0.6, dt) == WalkResult.Failed)
                {
                    if (f.DistanceTo(u.X, u.Z) <= CombatRules.ShelterRadius) UseAnySide(b, shelter);
                    else fi.Shelter = 0;
                }
                return;
            }
        }
        else
        {
            // No shelter: away from the danger until SafeDistance lies between.
            double dx = u.X - fi.FromX, dz = u.Z - fi.FromZ, d = Math.Sqrt(dx * dx + dz * dz);
            safe = d >= SafeDistance;
            if (!safe)
            {
                if (d < 0.1) (dx, dz, d) = (1, 0, 1);
                c.Running = true;
                SetWaitReason(u, WaitReasons.Fleeing);
                if (Walk(u, b, fi.FromX + dx / d * (SafeDistance + 2), fi.FromZ + dz / d * (SafeDistance + 2), 1.0, dt) == WalkResult.Failed)
                    (fi.FromX, fi.FromZ) = (u.X - dx / d * SafeDistance, u.Z - dz / d * SafeDistance); // cannot go on: stay here
                return;
            }
        }
        StopWalking(b);
        u.Activity = UnitActivity.Idle;
        c.Running = false;
        SetWaitReason(u, WaitReasons.Sheltering);
        if (DangerAt(u.Team, fi.FromX, fi.FromZ)) return;
        if (fi.Hurt && CombatRules.Fraction(u) < CombatRules.WorkerHealed) return;
        _fleeInfo.Remove(u.Id);
        FleesEnded++;
        SetIdle(u);
    }

    // ---------------------------------------------------------------- felling bags

    /// <summary>The item of a felling bag the woodcutter takes next: a sapling first, then what the store has room for (null = nothing).</summary>
    string FellingHaulItem(int team, ItemPile pile)
    {
        string first = null;
        foreach (var e in pile.Items)
        {
            if (e == null || e.Count <= 0 || string.IsNullOrEmpty(e.Item) || !VillageRules.CanDeposit(e.Item) || FreeOf(team, e.Item, fresh: false) <= 0) continue;
            if (ForestryRules.IsSapling(e.Item)) return e.Item;
            first ??= e.Item;
        }
        return first;
    }

    /// <summary>
    /// GatherStep: the bag of the tree this worker felled is carried away (load first, then one kind per trip). False when
    /// there is nothing (more) to carry: the worker goes on with the next tree.
    /// </summary>
    bool HaulFellingStep(Unit u, UnitBrain b, double dt)
    {
        var pile = DepositOverride == null ? Piles.Get(b.HaulPile) : null;
        string item = pile?.Items == null ? null : FellingHaulItem(u.Team, pile);
        if (item == null || NearestBuilding(u, DropOffCheck, double.MaxValue) == null)
        {
            b.HaulPile = 0;
            return false;
        }
        if (u.CarryCount > 0 && u.Carry != null)
        {
            Mark(u, () => u.Delivering = true); // the hands first
            return true;
        }
        double reach = Balancing.Current.PickupRadius;
        if (Dist(u.X, u.Z, pile.X, pile.Z) <= reach)
        {
            StopWalking(b);
            u.Carry = item;
            u.CarryCount = 0;
            TakeFromPile(u, pile);
            if (u.CarryCount <= 0)
            {
                u.Carry = null;
                b.HaulPile = 0;
                _unitsDirty.Add(u.Id);
                return false;
            }
            Mark(u, () => u.Delivering = true);
            return true;
        }
        if (Walk(u, b, pile.X, pile.Z, reach * 0.6, dt) == WalkResult.Failed) b.HaulPile = 0;
        return true;
    }

    // ---------------------------------------------------------------- long detours

    /// <summary>After a path search of a unit: keeps its length and the straight distance (GatherStep compares them).</summary>
    static void NotePath(UnitBrain b, double fromX, double fromZ, double toX, double toZ, List<NavPoint> path)
    {
        double len = 0, x = fromX, z = fromZ;
        if (path != null)
            foreach (var p in path)
            {
                len += Dist(x, z, p.X, p.Z);
                (x, z) = (p.X, p.Z);
            }
        b.PathLength = len;
        b.PathStraight = Dist(fromX, fromZ, toX, toZ);
    }

    /// <summary>True (once per path) when an automatic gatherer's new path to its node is a long detour.</summary>
    static bool LongDetour(UnitBrain b)
    {
        if (b.PathLength < 0) return false;
        bool detour = b.PathLength > b.PathStraight * PathDetourFactor + PathDetourSlack;
        b.PathLength = -1;
        return detour;
    }
}
