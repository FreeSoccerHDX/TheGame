using System;
using System.Collections.Generic;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// Mine (rules and texts in src/Game/Mine.cs). Every building def with a "mine" block registers a WorkplaceTick
// (GameAuthority.Jobs.cs): an employed worker walks to the portal (MoveUnitTo) and goes inside (UnitActivity.Inside, synced
// with UnitUpsertEvent and the poses). Inside workers skip the whole unit step (StepUnits calls MineInsideStep before
// anything else): no path, no separation, nothing sent, only a progress counter. Every mined load (WorkerCarryCapacity,
// research included) goes into the mine's storage, from where carriers take it to the store (GameAuthority.Transport.cs);
// without room for it the miner comes out and waits. The fraction of the current load is not saved.
public sealed partial class GameAuthority
{
    /// <summary>A load was mined and lies in the mine's storage: mine, item, count (tests, logs).</summary>
    public event Action<Building, string, int> MineProduced;
    /// <summary>A worker went into (true) or came out of (false) a mine (tests, logs).</summary>
    public event Action<Unit, Building, bool> MineEntered;

    sealed class MineJob
    {
        public long Building;
        public string Item;
        public double Rate;
        public double Progress;
        public int Trip;
        public bool Moving;
        public double MX, MZ;
    }

    readonly Dictionary<long, MineJob> _mineJobs = new();
    /// <summary>0.34: loads started per mine (building id; not saved): the ore loads are spread evenly over them (VeinRules.IsVeinLoad).</summary>
    readonly Dictionary<long, long> _mineLoads = new();

    /// <summary>0.34: the vein of a mine (VeinRules.At at its footprint centre, world seed: iron or coal and its share); (None, 0) for other buildings.</summary>
    public (VeinKind Kind, double Share) MineVein(Building b)
    {
        var def = BuildingDatabase.Get(b?.Def);
        if (def?.Mine == null) return (VeinKind.None, 0);
        var vein = MineRules.Vein(def.Mine, Changes?.Seed ?? 0, b, def); // 0.36: the vein fixed at placement
        return OreEmpty(b, def, vein.Kind) ? (VeinKind.None, 0) : vein; // 0.46: dug out (GameAuthority.Drill46.cs)
    }

    /// <summary>0.36: fixes the vein of a mine being placed now (VeinRules.At, the noise patches); kept for its whole life.</summary>
    void FixMineVein(Building b, BuildingDef def)
    {
        if (DrillRules.IsDrill(def) && b != null) // 0.46: what the drill will bring up, for good
        {
            var site = DrillSiteAt(VillageRules.TeamOf(b), b.GetFootprint(def));
            (b.Ore, b.OreShare) = (site.Kind, site.Richness);
            ShowOreLeft(b, def);
            return;
        }
        if (def?.Mine?.Veins != true || b == null) return;
        var (kind, share) = MineRules.Vein(def.Mine, Changes?.Seed ?? 0, b.GetFootprint(def));
        b.Ore = kind;
        b.OreShare = share;
        ShowOreLeft(b, def); // 0.46
    }

    /// <summary>0.34: the ore share of a mine's vein (0..VeinRules.MaxShare).</summary>
    public double MineVeinShare(Building b) => MineVein(b).Share;

    /// <summary>0.34: the item and rate of the next load at a mine (table pick per worker and trip; the vein's share of loads is iron ore).</summary>
    (string Item, double Rate) MinePick(Building b, BuildingDef def, long unitId, int trip, bool vein = true)
    {
        if (DrillRules.IsDrill(def)) // 0.46: always the one thing under it
            return MineVein(b) is { Share: > 0 } site ? (VeinRules.ItemOf(site.Kind), DrillRules.PerMinute(def.Mine, site.Kind, site.Share) / 60) : (null, 0);
        var (item, rate) = MineRules.Pick(def?.Mine, unitId, trip);
        if (!vein || item == null || !def.Mine.Veins) return (item, rate);
        return (MineRules.WithVein(def.Mine, MineVein(b), _mineLoads.GetValueOrDefault(b.Id), item), rate);
    }

    /// <summary>0.34: a worker load was started at the mine (the hero does not hew there since 0.34): the next one is the next in the vein's spread.</summary>
    void MineLoadStarted(Building b) => _mineLoads[b.Id] = _mineLoads.GetValueOrDefault(b.Id) + 1;

    /// <summary>Registers the worker behaviour of every mine def (called from the constructor; data loaded before).</summary>
    void RegisterMineWorkplaces()
    {
        RegisterWorkplace(MineRules.Mine, (a, u, b, dt) => a.MineWork(u, b, dt));
        foreach (var def in BuildingDatabase.All)
            if (MineRules.IsMine(def)) RegisterWorkplace(def.Id, (a, u, b, dt) => a.MineWork(u, b, dt));
    }

    /// <summary>Workers inside a mine right now.</summary>
    public int InsideCount(long mineId)
    {
        int n = 0;
        if (Units == null) return 0;
        foreach (var u in Units.All)
            if (u.Activity == UnitActivity.Inside && u.Order == UnitOrder.Work && u.Target == mineId && u.Home == 0) n++; // 0.34: not the sleepers
        return n;
    }

    /// <summary>Share (0..1) of the current load a worker inside a mine has mined (tests, panels); 0 outside.</summary>
    public double MineProgress(Unit u)
    {
        if (u == null || u.Activity != UnitActivity.Inside || !_mineJobs.TryGetValue(u.Id, out var j)) return 0;
        return Math.Clamp(j.Progress / Math.Max(1, MineLoad(BuildingDatabase.Get(Buildings?.Get(j.Building)?.Def), u.Team)), 0, 1);
    }

    /// <summary>Tests: the workers inside a mine have mined <paramref name="seconds"/> more (they come out on their next step when the load is full).</summary>
    public void DebugMineAdvance(long mineId, double seconds)
    {
        var b = Buildings?.Get(mineId);
        if (b == null || !(seconds > 0) || !double.IsFinite(seconds) || Units == null) return;
        foreach (var u in Units.All)
        {
            if (u.Activity != UnitActivity.Inside || u.Order != UnitOrder.Work || u.Target != mineId) continue;
            var j = MineJobOf(u, b);
            if (j.Item != null) j.Progress += seconds * j.Rate;
        }
    }

    MineJob MineJobOf(Unit u, Building b)
    {
        if (!_mineJobs.TryGetValue(u.Id, out var j) || j.Building != b.Id)
        {
            if (_mineJobs.Count > 64 + Units.Count) PruneMineJobs();
            _mineJobs[u.Id] = j = new MineJob { Building = b.Id };
        }
        return j;
    }

    void PruneMineJobs()
    {
        var gone = new List<long>();
        foreach (long id in _mineJobs.Keys)
            if (Units.Get(id) == null) gone.Add(id);
        foreach (long id in gone) _mineJobs.Remove(id);
        var goneMines = new List<long>();
        foreach (long id in _mineLoads.Keys)
            if (Buildings.Get(id) == null) goneMines.Add(id);
        foreach (long id in goneMines) _mineLoads.Remove(id);
    }

    /// <summary>
    /// A worker inside a mine (called by StepUnits before the normal step): mines on; false when he comes
    /// out (load full, no longer employed there, the mine is gone) — then the normal step runs this tick.
    /// </summary>
    bool MineInsideStep(Unit u, double dt)
    {
        var b = u.Order == UnitOrder.Work ? Buildings.Get(u.Target) : null;
        var def = BuildingDatabase.Get(b?.Def);
        if (b == null || b.Construction != null || !MineRules.IsMine(def) || !HasRequiredPower(b)) // 0.46
        {
            PlaceAtDoor(u, b); // 0.39
            Mark(u, () => u.Activity = UnitActivity.Idle); // visible again where he went in
            if (b != null) MineEntered?.Invoke(u, b, false);
            return false;
        }
        var j = MineJobOf(u, b);
        JobOf(u).AtWork = true; // also after loading a world with workers inside
        if (MineNext(u, b, def, j) == null) return MineComeOut(u, b);
        j.Progress += dt * j.Rate * GatherSpeedOf(u, ResourceKind.Rock) * DrillSpeed(b, def);
        int load = MineLoad(def, u.Team);
        if (j.Progress + 1e-9 < load) return true;
        string item = j.Item;
        int put = TakeOre(b, def, item, Math.Min(load, Room(b, item))); // 0.46: out of the area's deposit
        if (put > 0) InsertInto(b, item, put);
        (j.Item, j.Progress) = (null, 0);
        MineProduced?.Invoke(b, item, put);
        if (u.Auto && JobPriority(u.Team, JobRules.CategoryOf(def)) <= 0) return MineComeOut(u, b);
        return true;
    }

    bool MineComeOut(Unit u, Building b)
    {
        PlaceAtDoor(u, b);
        Mark(u, () => u.Activity = UnitActivity.Idle);
        MineEntered?.Invoke(u, b, false);
        return false;
    }

    /// <summary>The item of the miner's load (chosen now unless he has begun one); null = the mine has no room for anything he finds.</summary>
    string MineNext(Unit u, Building b, BuildingDef def, MineJob j)
    {
        if (j.Item != null) return Room(b, j.Item) > 0 ? j.Item : null;
        var (item, rate) = MinePick(b, def, u.Id, j.Trip);
        // A yield without room is skipped for one with room (the next trips' picks, without the vein).
        for (int k = 0; k < 8 && item != null && Room(b, item) <= 0; k++)
        {
            j.Trip++;
            (item, rate) = MinePick(b, def, u.Id, j.Trip, vein: false);
        }
        // The stone is full, the ore is not: only the ore is kept, as much of it as they always find (no more per minute).
        if (item != null && Room(b, item) <= 0 && MineVein(b) is { Share: > 0 } vein && VeinRules.ItemOf(vein.Kind) is { } ore && Room(b, ore) > 0)
            (item, rate) = (ore, rate * vein.Share);
        if (item == null || Room(b, item) <= 0) return null;
        (j.Item, j.Rate, j.Progress) = (item, rate, 0);
        j.Trip++;
        MineLoadStarted(b);
        return item;
    }

    /// <summary>The WorkplaceTick of a mine: walk to the portal and go in.</summary>
    void MineWork(Unit u, Building b, double dt)
    {
        var def = BuildingDatabase.Get(b.Def);
        if (def?.Mine == null || b.Construction != null) return;
        var j = MineJobOf(u, b);
        if (HandsFull(u, FoodJobOf(u, b))) return;
        if (u.Auto && JobPriority(u.Team, JobRules.CategoryOf(def)) <= 0)
        {
            SetIdle(u); // the priority went off
            return;
        }
        var (px, pz) = MineRules.Portal(b, def);
        if (!MineGoTo(u, j, px, pz)) return;
        if (MineNext(u, b, def, j) == null)
        {
            u.Activity = UnitActivity.Idle; // the output is full: waits for a carrier
            if (DrillEmpty(b, def)) SetWaitReason(u, DrillRules.TextEmpty); // 0.46
            return;
        }
        j.Moving = false;
        var (fx, fz) = MineRules.Front(b.Rotation);
        Face(u, -fx, -fz);
        Mark(u, () => u.Activity = UnitActivity.Inside);
        MineEntered?.Invoke(u, b, true);
    }

    /// <summary>Walks to (x, z) with one MoveUnitTo per target; true when there (or the walk ended).</summary>
    bool MineGoTo(Unit u, MineJob j, double x, double z)
    {
        if (Dist(u.X, u.Z, x, z) <= 0.4)
        {
            j.Moving = false;
            return true;
        }
        if (!j.Moving || Dist(j.MX, j.MZ, x, z) > 0.05)
        {
            j.MX = x;
            j.MZ = z;
            j.Moving = true;
            MoveUnitTo(u, x, z);
            return false;
        }
        bool arrived = UnitArrived(u);
        if (arrived) j.Moving = false;
        return arrived;
    }

    /// <summary>The mine's placement rule (0.36: its back against a rock wall, MineRules.CliffFit); null = fine or no mine.</summary>
    static string MinePlacementProblem(BuildingDef def, Footprint f, int rotation, Func<double, double, float> groundAt) =>
        MineRules.PlacementProblem(def, f, rotation, groundAt);
}
