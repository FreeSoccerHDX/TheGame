using System;
using System.Collections.Generic;
using System.Linq;
using ModularSandbox.Game;

namespace ModularSandbox.Net;

// 0.40 harbour (agent W; rules: src/Game/Ships.cs). A shore building with two workplaces ("Bauen"). BoatCommand "build"
// puts a ship into its queue (paid at once like troops), the workers build inside (the ship's BuildSeconds are shared by
// both), the finished ship is launched at the water in front (ShoreSpot). With nothing to build they repair ships of the
// clan that lie near the harbour (planks from the stockpile); with nothing to do at all no worker is kept there.
public sealed partial class GameAuthority
{
    /// <summary>A harbour launched a ship (tests, logs).</summary>
    public event Action<Building, Boat> ShipLaunched;

    readonly Dictionary<long, (int Version, ShoreSpot? Spot)> _harbourSpots = new();
    readonly Dictionary<long, double> _shipRepairPaid = new();
    double _harbourTick;

    void RegisterHarbour()
    {
        RegisterWorkplace(HarbourRules.Harbour, (a, u, b, dt) => a.HarbourWork(u, b));
        RegisterInsideWork(HarbourRules.Harbour, (a, u, b, dt) => a.HarbourInside(u, b, dt), (u, b) => HarbourEventIn(b));
    }

    /// <summary>The water in front of a harbour (null = none any more).</summary>
    public ShoreSpot? HarbourSpot(Building b)
    {
        if (b == null) return null;
        var water = Water;
        if (_harbourSpots.TryGetValue(b.Id, out var known) && known.Version == water.ObstacleVersion) return known.Spot;
        ShoreSpot? spot = WaterRules.ShoreProblem(b.GetFootprint(), b.Rotation, water, ShoreNeeds.Harbour, out var s, out _) == null ? s : null;
        _harbourSpots[b.Id] = (water.ObstacleVersion, spot);
        return spot;
    }

    /// <summary>Why a shore building cannot stand here (null = it can, or it is no shore building).</summary>
    string ShoreBuildingProblem(BuildingDef def, Footprint f, int rotation) =>
        HarbourRules.IsHarbour(def) ? WaterRules.ShoreProblem(f, rotation, Water, ShoreNeeds.Harbour, out _, out _) : null;

    bool ShipToBuild(Building b) => HarbourRules.Current(b) is { } s && b.Ships.Work < s.BuildSeconds;

    /// <summary>A damaged ship of the clan that lies still near the harbour, or null.</summary>
    Boat ShipToRepair(Building b)
    {
        if (Boats.Count == 0) return null;
        int team = VillageRules.TeamOf(b);
        Boat best = null;
        foreach (var s in Boats.All)
        {
            if (s.Team != team || !s.Spec.Orderable || s.Damage <= 0.01f || s.Moving) continue;
            if (HarbourSpot(b) is not { } at || Dist(s.X, s.Z, at.LaunchX, at.LaunchZ) > HarbourRules.RepairRange) continue;
            if (best == null || s.Damage > best.Damage) best = s;
        }
        return best;
    }

    bool PlanksFor(Boat s, int team) => _shipRepairPaid.GetValueOrDefault(s.Id) > 0 || Village == null || Village.Count(team, HarbourRules.PlankItem) > 0;

    /// <summary>The harbour has work for its people (job board, sleeping workers).</summary>
    bool HarbourNeeded(Building b) => ShipToBuild(b) || (ShipToRepair(b) is { } s && PlanksFor(s, VillageRules.TeamOf(b)));

    void HarbourWork(Unit u, Building b)
    {
        if (b == null || b.Construction != null) return;
        if (!HarbourNeeded(b))
        {
            if (u.Auto)
            {
                SetIdle(u); // other work
                return;
            }
            u.Activity = UnitActivity.Idle;
            SetWaitReason(u, ShipToRepair(b) != null ? HarbourRules.TextNoPlanks : HarbourRules.TextIdle);
            return;
        }
        if (!GoToDoor(u, FoodJobOf(u, b), b, b.GetFootprint())) return;
        EnterWorkplace(u, b);
    }

    bool HarbourInside(Unit u, Building b, double dt)
    {
        double work = dt * ProductionFactor(b);
        if (ShipToBuild(b))
        {
            b.Ships.Work += work;
            MarkBuildingDirty(b);
            if (ShipToBuild(b)) return true;
            LaunchShip(b);
            return HarbourNeeded(b);
        }
        int team = VillageRules.TeamOf(b);
        if (ShipToRepair(b) is not { } s || !PlanksFor(s, team)) return false;
        double mend = Math.Min(s.Damage, work * HarbourRules.RepairPerSecond), paid = _shipRepairPaid.GetValueOrDefault(s.Id);
        while (paid < mend && (Village == null || Village.Count(team, HarbourRules.PlankItem) > 0))
        {
            Village?.Take(team, HarbourRules.PlankItem, 1);
            SyncVillage(team, HarbourRules.PlankItem);
            paid += HarbourRules.PlankHealth;
        }
        mend = Math.Min(mend, paid);
        _shipRepairPaid[s.Id] = paid - mend;
        float before = s.Damage;
        s.Damage = Math.Max(0f, s.Damage - (float)mend);
        if (s.Damage <= 0.01f) s.Damage = 0f;
        if ((int)before != (int)s.Damage || s.Damage == 0f) BoatChanged(s);
        return HarbourNeeded(b);
    }

    double HarbourEventIn(Building b) => HarbourRules.Current(b) is { } s && ShipToBuild(b) ? Math.Max(0, (s.BuildSeconds - b.Ships.Work) / Math.Max(0.01, ProductionFactor(b))) : BuildingLod.Interval;

    /// <summary>Puts the finished ship onto the water; false = no free water (tried again by TickHarbours).</summary>
    bool LaunchShip(Building b)
    {
        if (HarbourRules.Current(b) is not { } spec || ShipToBuild(b)) return false;
        var q = b.Ships;
        (int X, int Z)? at = HarbourSpot(b) is { } spot ? WaterRules.NearestOpen(Water, spot.LaunchX, spot.LaunchZ, spec.MinDepth, WaterRoute.GoalRings) : null;
        if (at is not { } p)
        {
            if (q.Status == HarbourRules.TextNoWater) return false;
            q.Status = HarbourRules.TextNoWater;
            BroadcastBuilding(b, 0);
            NoticeTeam(VillageRules.TeamOf(b), HarbourRules.TextNoWater);
            return false;
        }
        q.Queue.RemoveAt(0);
        (q.Work, q.Status) = (0, "");
        q.Built++;
        var f = b.GetFootprint();
        double x = WaterMap.At(p.X), z = WaterMap.At(p.Z);
        var ship = SpawnBoat(spec.Id, VillageRules.TeamOf(b), x, z, BoatMotion.HeadingTo(x - f.CenterX, z - f.CenterZ), b.Id);
        BroadcastBuilding(b, 0);
        NoticeTeam(ship.Team, string.Format(HarbourRules.TextLaunched, spec.TheName));
        ShipLaunched?.Invoke(b, ship);
        return true;
    }

    void TickHarbours(double dt)
    {
        _harbourTick += dt;
        if (_harbourTick < 2 || Buildings == null) return;
        _harbourTick = 0;
        foreach (var b in Buildings.All.Where(o => HarbourRules.Busy(o) && o.Construction == null).ToList())
        {
            _ = Water; // listens to removed buildings (HarbourRemoved)
            if (BoatRules.Known(b.Ships.Queue[0]))
            {
                if (!ShipToBuild(b)) LaunchShip(b); // it was finished while the water was blocked
                continue;
            }
            b.Ships.Queue.RemoveAt(0); // a kind that is gone
            b.Ships.Work = 0;
            BroadcastBuilding(b, 0);
        }
    }

    void OrderShip(int netId, Player p, BoatCommand c)
    {
        var b = VillageBuildingInReach(netId, p, c.Building, out var def);
        if (b == null || !HarbourRules.IsHarbour(def) || b.Construction != null) return;
        int team = VillageRules.TeamOf(b);
        if (!CanControl(netId, team))
        {
            ShipRefuse(netId, DiplomacyRules.TextNotYours);
            return;
        }
        var q = b.Ships ??= new ShipyardState();
        if (c.Op == "cancel")
        {
            if (c.Index < 0 || c.Index >= q.Queue.Count || (c.Kind != null && q.Queue[c.Index] != c.Kind)) return;
            var keys = new List<string>();
            RefundCost(b, team, BoatRules.Get(q.Queue[c.Index]).Cost, 1, keys);
            q.Queue.RemoveAt(c.Index);
            if (c.Index == 0) (q.Work, q.Status) = (0, "");
            if (keys.Count > 0) SyncVillage(team, keys.ToArray());
            BroadcastBuilding(b, netId);
            return;
        }
        if (!BoatRules.Known(c.Kind) || BoatRules.Get(c.Kind) is not { Orderable: true } spec) return;
        if (q.Queue.Count >= HarbourRules.MaxQueue)
        {
            ShipRefuse(netId, HarbourRules.TextQueueFull);
            return;
        }
        if (!TryPay(netId, p, team, spec.Cost, out _, out string missing))
        {
            ShipRefuse(netId, missing);
            return;
        }
        q.Queue.Add(spec.Id);
        BroadcastBuilding(b, netId);
    }

    /// <summary>A harbour is gone: the material of the ordered ships goes back.</summary>
    void HarbourRemoved(Building b)
    {
        _harbourSpots.Remove(b.Id);
        if (!HarbourRules.Busy(b) || Village == null) return;
        int team = VillageRules.TeamOf(b);
        var keys = new List<string>();
        foreach (var kind in b.Ships.Queue) RefundCost(b, team, BoatRules.Get(kind).Cost, 1, keys);
        b.Ships.Queue.Clear();
        if (keys.Count > 0) SyncVillage(team, keys.ToArray());
    }
}
