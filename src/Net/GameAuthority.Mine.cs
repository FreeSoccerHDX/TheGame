using System;
using System.Collections.Generic;
using ModularSandbox.Game;

namespace ModularSandbox.Net;

// Mine (0.13; rules and texts in src/Game/Mine.cs). Every building def with a "mine" block registers a
// WorkplaceTick (GameAuthority.Jobs.cs): an employed worker walks to the portal (MoveUnitTo) and goes
// inside (UnitActivity.Inside, synced with UnitUpsertEvent and the poses). Inside workers skip the whole
// unit step (StepUnits calls MineInsideStep before anything else): no path, no separation, nothing sent,
// only a progress counter. When the load (WorkerCarryCapacity, research included) is mined the worker
// comes out with it in his hands (Unit.Carry, saved), walks to the nearest drop-off, deposits and goes
// back in. A full store lets him rest there (RestUnit, 0.12 rules; StillBlocked checks the load).
// The fraction of the current load is not saved (a loaded world starts the load again).
public sealed partial class GameAuthority
{
    /// <summary>A worker came out of a mine with a load: mine, item, count (tests, logs).</summary>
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
        public int Tries;
    }

    readonly Dictionary<long, MineJob> _mineJobs = new();
    /// <summary>0.34: loads started per mine (building id; not saved): the ore loads are spread evenly over them (VeinRules.IsVeinLoad).</summary>
    readonly Dictionary<long, long> _mineLoads = new();

    /// <summary>0.34: the vein of a mine (VeinRules.At at its footprint centre, world seed: iron or coal and its share); (None, 0) for other buildings.</summary>
    public (VeinKind Kind, double Share) MineVein(Building b)
    {
        var def = BuildingDatabase.Get(b?.Def);
        return def?.Mine == null ? (VeinKind.None, 0) : MineRules.Vein(def.Mine, Changes?.Seed ?? 0, b, def); // 0.36: the vein fixed at placement
    }

    /// <summary>0.36: fixes the vein of a mine being placed now (VeinRules.At, the noise patches); kept for its whole life.</summary>
    void FixMineVein(Building b, BuildingDef def)
    {
        if (def?.Mine?.Veins != true || b == null) return;
        var (kind, share) = MineRules.Vein(def.Mine, Changes?.Seed ?? 0, b.GetFootprint(def));
        b.Ore = kind;
        b.OreShare = share;
    }

    /// <summary>
    /// 0.36: mines of a save from before 0.36 (no fixed vein) keep the share they were built on: the 0.34 dots
    /// (VeinRules.Legacy034) are stored once when the world is loaded (authority side, MainVillage.InitVillage). Returns how many.
    /// </summary>
    public int KeepOldMineVeins()
    {
        if (Buildings == null) return 0;
        int seed = Changes?.Seed ?? 0, n = 0;
        foreach (var b in Buildings.All)
        {
            var def = BuildingDatabase.Get(b.Def);
            if (b.Ore != null || def?.Mine?.Veins != true) continue;
            var f = b.GetFootprint(def);
            var (kind, share) = VeinRules.Legacy034(seed, f.CenterX, f.CenterZ);
            b.Ore = kind;
            b.OreShare = share;
            n++;
        }
        return n;
    }

    /// <summary>0.34: the ore share of a mine's vein (0..VeinRules.MaxShare).</summary>
    public double MineVeinShare(Building b) => MineVein(b).Share;

    /// <summary>0.34: the item and rate of the next load at a mine (table pick per worker and trip; the vein's share of loads is iron ore).</summary>
    (string Item, double Rate) MinePick(Building b, BuildingDef def, long unitId, int trip, bool vein = true)
    {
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
        return Math.Clamp(j.Progress / Math.Max(1, WorkerCarryCapacity(u.Team)), 0, 1);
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
        if (b == null || b.Construction != null || !MineRules.IsMine(def))
        {
            PlaceAtDoor(u, b); // 0.39
            Mark(u, () => u.Activity = UnitActivity.Idle); // visible again where he went in
            if (b != null) MineEntered?.Invoke(u, b, false);
            return false;
        }
        var j = MineJobOf(u, b);
        JobOf(u).AtWork = true; // also after loading a world with workers inside
        if (j.Item == null)
        {
            (j.Item, j.Rate) = MinePick(b, def, u.Id, j.Trip); // 0.34: iron veins
            if (j.Item == null)
            {
                Mark(u, () => u.Activity = UnitActivity.Idle);
                return false;
            }
            MineLoadStarted(b);
        }
        j.Progress += dt * j.Rate * GatherSpeedOf(u, ResourceKind.Rock);
        int cap = WorkerCarryCapacity(u.Team);
        if (j.Progress + 1e-9 < cap) return true;
        string item = j.Item;
        j.Item = null;
        j.Progress = 0;
        j.Moving = false;
        PlaceAtDoor(u, b); // 0.39
        Mark(u, () =>
        {
            u.Activity = UnitActivity.Idle;
            u.Carry = item;
            u.CarryCount = cap;
            u.Delivering = true;
        });
        MineProduced?.Invoke(b, item, cap);
        MineEntered?.Invoke(u, b, false);
        return false;
    }

    /// <summary>The WorkplaceTick of a mine: deliver a load, else walk to the portal and go in.</summary>
    void MineWork(Unit u, Building b, double dt)
    {
        var def = BuildingDatabase.Get(b.Def);
        if (def?.Mine == null || b.Construction != null) return;
        var j = MineJobOf(u, b);
        if (u.CarryCount > 0 && u.Carry != null)
        {
            MineDeliver(u, j);
            return;
        }
        if (u.Delivering || u.NoDropOff || u.Carry != null)
            Mark(u, () =>
            {
                u.Delivering = false;
                u.NoDropOff = false;
                u.Carry = null;
                u.CarryCount = 0;
            });
        if (u.Auto && JobPriority(u.Team, JobRules.CategoryOf(def)) <= 0)
        {
            SetIdle(u); // the priority went off while he carried a load: done after the trip
            return;
        }
        var (px, pz) = MineRules.Portal(b, def);
        if (!MineGoTo(u, j, px, pz)) return;
        var (item, rate) = MinePick(b, def, u.Id, j.Trip); // 0.34: the vein's share of loads is iron ore
        if (item == null)
        {
            u.Activity = UnitActivity.Idle;
            return;
        }
        // 0.15: a full yield is skipped for one with room (the next trips' picks; 0.34: without the vein then).
        for (int k = 0; k < 8 && FreeOf(u.Team, item, fresh: false) <= 0; k++)
        {
            j.Trip++;
            (item, rate) = MinePick(b, def, u.Id, j.Trip, vein: false);
            if (item == null) break;
        }
        // 0.40: the stone is full, the ore is not: only the ore is kept, as much of it as they always find (no more per minute).
        if (item != null && FreeOf(u.Team, item, fresh: false) <= 0 && MineVein(b) is { Share: > 0 } vein && VeinRules.ItemOf(vein.Kind) is { } ore
            && FreeOf(u.Team, ore, fresh: false) > 0) (item, rate) = (ore, rate * vein.Share);
        if (item == null || FreeOf(u.Team, item, fresh: false) <= 0)
        {
            StoreBlocked(u); // the store is full: no use mining (0.15: automatic miners look for other work)
            return;
        }
        j.Item = item;
        j.Rate = rate;
        j.Progress = 0;
        j.Trip++;
        MineLoadStarted(b); // 0.34
        j.Moving = false;
        j.Tries = 0;
        var (fx, fz) = MineRules.Front(b.Rotation);
        Face(u, -fx, -fz);
        Mark(u, () => u.Activity = UnitActivity.Inside);
        MineEntered?.Invoke(u, b, true);
    }

    /// <summary>Carries the load to the nearest drop-off and deposits it (rests there when the store is full).</summary>
    void MineDeliver(Unit u, MineJob j)
    {
        if (!u.Delivering) Mark(u, () => u.Delivering = true);
        var drop = NearestDropOff(u, out var f);
        if (drop == null)
        {
            if (!u.NoDropOff) Mark(u, () => u.NoDropOff = true);
            u.Activity = UnitActivity.Idle;
            return;
        }
        if (u.NoDropOff) Mark(u, () => u.NoDropOff = false);
        if (!AtDoor(u, drop, f)) // 0.39: at the entrance side (GameAuthority.Entrances.cs)
        {
            var (sx, sz) = DoorFor(u, drop, f);
            if (!MineGoTo(u, j, sx, sz)) return;
            if (!AtDoor(u, drop, f) && !DoorFailed(u, drop, f)) return; // the nearest side next
            if (f.DistanceTo(u.X, u.Z) > UnitRules.BuildingReach + 1.2)
            {
                if (++j.Tries > 3)
                {
                    j.Tries = 0;
                    RestUnit(u); // cannot get there: try again later
                }
                return;
            }
        }
        NoteSideDoor(u, drop);
        j.Moving = false;
        j.Tries = 0;
        u.Activity = UnitActivity.Idle;
        Face(u, f.CenterX - u.X, f.CenterZ - u.Z);
        string item = u.Carry;
        int offered = u.CarryCount;
        int accepted = Math.Clamp(Deposit(u.Team, item, offered), 0, offered);
        UnitDeposited?.Invoke(u, item, offered, accepted);
        Mark(u, () =>
        {
            u.CarryCount -= accepted;
            if (u.CarryCount <= 0)
            {
                u.Carry = null;
                u.CarryCount = 0;
                u.Delivering = false;
            }
        });
        if (u.CarryCount > 0) StoreBlocked(u); // the store is full: rest (0.12), StillBlocked looks at the load; 0.15: automatic miners find other work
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
