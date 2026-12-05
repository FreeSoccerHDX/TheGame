using System;
using System.Collections.Generic;
using System.Linq;
using ModularSandbox.Game;

namespace ModularSandbox.Net;

// Food chain and forestry (0.12, roadmap stage 32; rules and numbers in src/Game/Food.cs).
// Every food building registers a WorkplaceTick (contract in GameAuthority.Jobs.cs): the job system
// calls it for each worker employed there; the tick decides walk / work / return and puts the produce
// into the building's storage (InsertInto) — never into the stockpile, carriers haul it from there.
// Production only runs while WorkersAt(building) > 0. Time-driven parts (field growth stages, saplings
// growing into trees, the mill's sail) run in TickFood once a second. All state lives in
// Building.Food (saved in buildings.json, synced with BuildingUpsertEvent); grown trees go through
// WorldChanges (the felled node becomes untouched again: NodeChangedEvent with a null state).
public sealed partial class GameAuthority
{
    /// <summary>A food building put produce into its storage: building, item, count (tests, logs).</summary>
    public event Action<Building, string, int> FoodProduced;
    /// <summary>A forester planted a sapling (building, node) or a sapling became a tree (0, node).</summary>
    public event Action<long, ResourceId> SaplingPlanted, TreeGrown;

    enum FoodPhase { Out, Work, Back }

    sealed class FoodJob
    {
        public long Building;
        public FoodPhase Phase;
        public double Timer;
        public int Spot;
        public bool Moving;
        public double TX, TZ, GoX, GoZ, MX, MZ;
        public bool HasTarget;
        public string Node;
        public int Load;
        public string Item;
        /// <summary>JobTime of the last tick; a worker that was away (other job, rest) starts over.</summary>
        public double Seen;
    }

    readonly Dictionary<long, FoodJob> _foodJobs = new();
    readonly Dictionary<long, double> _millWorked = new();
    double _foodTimer;

    /// <summary>Registers the worker behaviour of every food building (called once from the constructor).</summary>
    void RegisterFoodWorkplaces()
    {
        void Reg(string def, WorkplaceTick tick) => RegisterWorkplace(def, tick);
        Reg(FoodRules.Field, (a, u, b, dt) => a.FieldWork(u, b, dt));
        Reg(FoodRules.Mill, (a, u, b, dt) => a.MillWork(u, b, dt));
        Reg(FoodRules.Fisher, (a, u, b, dt) => a.TripWork(u, b, dt));
        Reg(FoodRules.Hunter, (a, u, b, dt) => a.TripWork(u, b, dt));
        Reg(FoodRules.Gatherer, (a, u, b, dt) => a.TripWork(u, b, dt));
        Reg(FoodRules.Forester, (a, u, b, dt) => a.ForesterWork(u, b, dt));
    }

    /// <summary>German status line of a food building ("Getreide wächst (40 %)", …).</summary>
    public string FoodStatus(Building b) => FoodRules.StatusText(b, Changes.Now);

    bool FoodCanWork(Building b) => b != null && b.Construction == null && WorkersAt(b.Id) > 0;

    // ---------------------------------------------------------------- test helpers

    void DebugFood(DebugFoodCommand c)
    {
        if (!AllowDebugCommands) return;
        if (c.Advance > 0) DebugFoodAdvance(c.BuildingId, c.Advance);
    }

    /// <summary>Tests: moves the growth timers of a building (field, saplings) <paramref name="seconds"/> into the past.</summary>
    public void DebugFoodAdvance(long buildingId, double seconds)
    {
        var s = Buildings?.Get(buildingId)?.Food;
        if (s == null || !(seconds > 0) || !double.IsFinite(seconds)) return;
        if (s.Sown != 0) s.Sown -= seconds;
        foreach (var sp in s.Saplings ?? new List<Sapling>()) sp.Planted -= seconds;
        _foodTimer = 1.0; // stages follow on the next tick
    }

    // ---------------------------------------------------------------- tick

    /// <summary>Field stages, saplings and the mill sail (see the header). The workers' ticks run in the job system (WorkStep).</summary>
    void TickFood(double dt)
    {
        if (Buildings == null) return;
        _foodTimer += dt;
        if (_foodTimer < 1.0) return;
        _foodTimer = 0;
        double now = Changes.Now;
        foreach (var b in Buildings.All.ToList())
        {
            var s = b.Food;
            if (s == null) continue;
            switch (b.Def)
            {
                case FoodRules.Field:
                    int stage = FoodRules.FieldStage(s, now);
                    if (stage != s.Stage)
                    {
                        s.Stage = stage;
                        MarkBuildingDirty(b);
                    }
                    break;
                case FoodRules.Mill:
                    if (s.Working && (!FoodCanWork(b) || !_millWorked.TryGetValue(b.Id, out double t) || now - t > 1.5))
                    {
                        s.Working = false;
                        MarkBuildingDirty(b);
                    }
                    break;
                case FoodRules.Forester:
                    GrowSaplings(b, s, now);
                    break;
            }
        }
        if (Units != null)
            foreach (long id in _foodJobs.Keys.Where(id => Units.Get(id) == null).ToList()) _foodJobs.Remove(id);
    }

    void GrowSaplings(Building b, FoodState s, double now)
    {
        if (s.Saplings == null || s.Saplings.Count == 0) return;
        bool changed = false;
        foreach (var sp in s.Saplings.ToList())
        {
            if (!ResourceId.TryParse(sp.Node, out var id) || !Changes.IsDepleted(id))
            {
                s.Saplings.Remove(sp); // gone or standing again (e.g. another forester)
                changed = true;
                continue;
            }
            if (FoodRules.SaplingGrown(sp, now))
            {
                if (!Nodes.TryGet(id, out var facts) || TreeSpotBlocked(facts.X, facts.Z, facts.ReachRadius)) continue; // try again later
                s.Saplings.Remove(sp);
                changed = true;
                Changes.ApplyState(id, null); // untouched again: the full tree stands there (saved with the region)
                Sink?.Broadcast(new NodeChangedEvent(id, null, 0, NodeFx.None, facts.X, facts.Z));
                TreeGrown?.Invoke(b.Id, id);
                continue;
            }
            int stage = FoodRules.SaplingStage(sp, now);
            if (stage != sp.Stage)
            {
                sp.Stage = stage;
                changed = true;
            }
        }
        if (changed) MarkBuildingDirty(b);
    }

    /// <summary>A building, player or unit stands where a tree would grow.</summary>
    bool TreeSpotBlocked(double x, double z, double reach)
    {
        if (Buildings.All.Any(o => o.GetFootprint().DistanceTo(x, z) < reach + BuildRules.Clearance)) return true;
        if (_players.Values.Any(p => FoodDist(p.X, p.Z, x, z) < reach + PlayerRadius)) return true;
        return Units != null && Units.All.Any(u => FoodDist(u.X, u.Z, x, z) < reach + UnitRules.Radius);
    }

    // ---------------------------------------------------------------- field

    void FieldWork(Unit u, Building b, double dt)
    {
        if (!FoodCanWork(b)) return;
        var j = FoodJobOf(u, b);
        var s = b.Food ??= new FoodState();
        double now = Changes.Now;
        int stage = FoodRules.FieldStage(s, now);
        bool sow = stage == 0, harvest = stage == FoodRules.RipeStage;
        var f = b.GetFootprint();
        if ((!sow && !harvest) || (harvest && Room(b, FoodRules.Grain) < FoodRules.GrainPerHarvest))
        {
            Rest(u, j, f); // the grain grows, or the storage is full
            return;
        }
        int n = FoodRules.FieldSpots.Length;
        var (su, sv) = FoodRules.FieldSpots[j.Spot % n];
        double x = f.X0 + su * f.W, z = f.Z0 + sv * f.D;
        if (!GoTo(u, j, x, z)) return;
        double seconds = (sow ? FoodRules.SowSeconds : FoodRules.HarvestSeconds) / n;
        if (!WorkFor(u, j, seconds, dt, f.CenterX, f.CenterZ)) return;
        j.Spot++;
        if (j.Spot < n) return;
        j.Spot = 0;
        if (sow) s.Sown = Math.Max(now, 1e-3);
        else
        {
            int put = InsertInto(b, FoodRules.Grain, FoodRules.GrainPerHarvest);
            if (put > 0) FoodProduced?.Invoke(b, FoodRules.Grain, put);
            s.Sown = 0;
        }
        s.Stage = FoodRules.FieldStage(s, now);
        MarkBuildingDirty(b);
    }

    // ---------------------------------------------------------------- mill

    void MillWork(Unit u, Building b, double dt)
    {
        if (!FoodCanWork(b)) return;
        var j = FoodJobOf(u, b);
        var s = b.Food ??= new FoodState();
        var f = b.GetFootprint();
        var (dx, dz) = FoodStandAt(u, f);
        if (!GoTo(u, j, dx, dz)) return;
        bool can = Count(b, FoodRules.Grain) >= FoodRules.GrainPerBread && Room(b, FoodRules.Bread) >= 1;
        if (!can)
        {
            u.Activity = UnitActivity.Idle;
            return;
        }
        _millWorked[b.Id] = Changes.Now;
        if (!s.Working)
        {
            s.Working = true;
            MarkBuildingDirty(b);
        }
        u.Activity = UnitActivity.Work;
        FoodFace(u, f.CenterX - u.X, f.CenterZ - u.Z);
        s.Progress += dt;
        if (s.Progress < FoodRules.MillSeconds) return;
        s.Progress = 0;
        int taken = 0;
        for (int i = 0; i < 4 && taken < FoodRules.GrainPerBread; i++)
        {
            var (item, c) = ExtractFrom(b, it => it == FoodRules.Grain, FoodRules.GrainPerBread - taken);
            if (item == null) break;
            taken += c;
        }
        if (taken < FoodRules.GrainPerBread)
        {
            if (taken > 0) InsertInto(b, FoodRules.Grain, taken);
            return;
        }
        int put = InsertInto(b, FoodRules.Bread, 1);
        if (put > 0) FoodProduced?.Invoke(b, FoodRules.Bread, put);
    }

    // ---------------------------------------------------------------- fisher, hunter, gatherer

    /// <summary>Walk out to the water, the hunting grounds or an apple tree, work there, carry the yield home.</summary>
    void TripWork(Unit u, Building b, double dt)
    {
        if (!FoodCanWork(b)) return;
        var j = FoodJobOf(u, b);
        var s = b.Food ??= new FoodState();
        var f = b.GetFootprint();
        double now = Changes.Now;
        string item = b.Def switch { FoodRules.Fisher => FoodRules.Fish, FoodRules.Hunter => FoodRules.Venison, _ => FoodRules.Apple };
        switch (j.Phase)
        {
            case FoodPhase.Out:
            {
                if (!j.HasTarget && !FindTripTarget(u, b, s, f, j, now))
                {
                    Rest(u, j, f); // nothing left out there (fish, game, ripe trees): wait at home
                    return;
                }
                if (!GoTo(u, j, j.GoX, j.GoZ)) return;
                j.Phase = FoodPhase.Work;
                j.Timer = 0;
                return;
            }
            case FoodPhase.Work:
            {
                double seconds = b.Def switch { FoodRules.Fisher => FoodRules.FishSeconds, FoodRules.Hunter => FoodRules.HuntSeconds, _ => FoodRules.PickSeconds };
                if (!WorkFor(u, j, seconds, dt, j.TX, j.TZ)) return;
                int load;
                if (b.Def == FoodRules.Gatherer)
                {
                    bool standing = ResourceId.TryParse(j.Node, out var id) && !Changes.IsDepleted(id);
                    load = standing ? FoodRules.ApplesPerTree : 0;
                    s.Picked ??= new List<PickedTree>();
                    s.Picked.RemoveAll(p => now - p.At >= FoodRules.TreeRegrowSeconds || p.Node == j.Node);
                    s.Picked.Add(new PickedTree { Node = j.Node, At = now });
                }
                else
                {
                    var (max, regen) = FoodRules.StockOf(b.Def);
                    load = FoodRules.TakeStock(s, max, regen, now, b.Def == FoodRules.Fisher ? FoodRules.FishPerTrip : FoodRules.VenisonPerTrip);
                }
                MarkBuildingDirty(b);
                j.Load = load;
                j.Item = item;
                if (load > 0)
                {
                    u.Carry = item;
                    u.CarryCount = Math.Min(load, UnitRules.CarryCapacity);
                    _unitsDirty.Add(u.Id);
                }
                j.Phase = FoodPhase.Back;
                j.HasTarget = false;
                j.Moving = false;
                return;
            }
            default:
            {
                var (hx, hz) = FoodStandAt(u, f);
                if (!GoTo(u, j, hx, hz)) return;
                if (j.Load > 0)
                {
                    int put = InsertInto(b, j.Item, j.Load);
                    if (put > 0) FoodProduced?.Invoke(b, j.Item, put);
                    j.Load -= put;
                    if (j.Load > 0)
                    {
                        u.Activity = UnitActivity.Idle; // the storage is full: wait for the carriers
                        return;
                    }
                }
                if (u.Carry == item)
                {
                    u.Carry = null;
                    u.CarryCount = 0;
                    _unitsDirty.Add(u.Id);
                }
                j.Phase = FoodPhase.Out;
                j.HasTarget = false;
                j.Moving = false;
                return;
            }
        }
    }

    bool FindTripTarget(Unit u, Building b, FoodState s, Footprint f, FoodJob j, double now)
    {
        switch (b.Def)
        {
            case FoodRules.Fisher:
            {
                var (max, regen) = FoodRules.StockOf(b.Def);
                if (FoodRules.StockLeft(s, max, regen, now) < 1) return false;
                if (FoodRules.ShoreNear(f, GroundAt, WaterLevel) is not { } shore) return false;
                // Look out over the water: away from the hut.
                double ox = shore.X - f.CenterX, oz = shore.Z - f.CenterZ, len = Math.Max(1e-3, Math.Sqrt(ox * ox + oz * oz));
                SetTarget(j, shore.X, shore.Z, shore.X + ox / len * 3, shore.Z + oz / len * 3);
                return true;
            }
            case FoodRules.Hunter:
            {
                var (max, regen) = FoodRules.StockOf(b.Def);
                if (FoodRules.StockLeft(s, max, regen, now) < 1) return false;
                var rng = new Random(unchecked((int)(u.Id * 7919 + (long)(now * 10))));
                for (int i = 0; i < 12; i++)
                {
                    double a = rng.NextDouble() * Math.PI * 2, r = FoodRules.HuntMin + rng.NextDouble() * (FoodRules.HuntMax - FoodRules.HuntMin);
                    double x = f.CenterX + Math.Cos(a) * r, z = f.CenterZ + Math.Sin(a) * r;
                    if (GroundAt != null && !(GroundAt(x, z) > WaterLevel + 0.2f)) continue;
                    if (Buildings.All.Any(o => o.GetFootprint().DistanceTo(x, z) < 1.0)) continue;
                    SetTarget(j, x, z, x + Math.Cos(a) * 4, z + Math.Sin(a) * 4);
                    return true;
                }
                return false;
            }
            default: // gatherer: the nearest broadleaf tree that bears apples
            {
                var picked = new HashSet<string>((s.Picked ?? new List<PickedTree>()).Where(p => now - p.At < FoodRules.TreeRegrowSeconds).Select(p => p.Node));
                var busy = new HashSet<string>(_foodJobs.Where(kv => kv.Key != u.Id && kv.Value.Node != null).Select(kv => kv.Value.Node));
                var tree = Nodes.Near(f.CenterX, f.CenterZ, FoodRules.GatherRange)
                    .Where(n => n.Id.Kind == ResourceKind.Tree && n.Facts.Def?.Id == ResourceDatabase.BroadleafTree && !Changes.IsDepleted(n.Id)
                                && !picked.Contains(n.Id.ToString()) && !busy.Contains(n.Id.ToString()))
                    .OrderBy(n => FoodDist(n.Facts.X, n.Facts.Z, f.CenterX, f.CenterZ))
                    .Select(n => ((ResourceId, NodeFacts)?)n).FirstOrDefault();
                if (tree is not { } t) return false;
                var (sx, sz) = FoodStandNear(u, t.Item2.X, t.Item2.Z, t.Item2.ReachRadius + UnitRules.Radius + 0.3);
                SetTarget(j, sx, sz, t.Item2.X, t.Item2.Z);
                j.Node = t.Item1.ToString();
                return true;
            }
        }
    }

    static void SetTarget(FoodJob j, double goX, double goZ, double faceX, double faceZ)
    {
        j.GoX = goX;
        j.GoZ = goZ;
        j.TX = faceX;
        j.TZ = faceZ;
        j.HasTarget = true;
        j.Moving = false;
    }

    // ---------------------------------------------------------------- forester

    void ForesterWork(Unit u, Building b, double dt)
    {
        if (!FoodCanWork(b)) return;
        var j = FoodJobOf(u, b);
        var s = b.Food ??= new FoodState();
        var f = b.GetFootprint();
        double now = Changes.Now;
        if (j.Phase == FoodPhase.Out)
        {
            if (!j.HasTarget)
            {
                if ((s.Saplings?.Count ?? 0) >= FoodRules.MaxSaplings || !FindPlantSpot(u, f, s, j))
                {
                    Rest(u, j, f);
                    return;
                }
            }
            if (!GoTo(u, j, j.GoX, j.GoZ)) return;
            j.Phase = FoodPhase.Work;
            j.Timer = 0;
            return;
        }
        if (!WorkFor(u, j, FoodRules.PlantSeconds, dt, j.TX, j.TZ)) return;
        j.Phase = FoodPhase.Out;
        j.HasTarget = false;
        j.Moving = false;
        if (!ResourceId.TryParse(j.Node, out var id) || !Changes.IsDepleted(id) || PlantedAnywhere(j.Node)) return;
        s.Saplings ??= new List<Sapling>();
        s.Saplings.Add(new Sapling { Node = j.Node, X = j.TX + 0.45, Z = j.TZ, Planted = now, Stage = 0 });
        j.Node = null;
        MarkBuildingDirty(b);
        SaplingPlanted?.Invoke(b.Id, id);
    }

    bool PlantedAnywhere(string node) =>
        Buildings.All.Any(o => o.Food?.Saplings?.Any(sp => sp.Node == node) == true);

    bool FindPlantSpot(Unit u, Footprint f, FoodState s, FoodJob j)
    {
        var busy = new HashSet<string>(_foodJobs.Where(kv => kv.Key != u.Id && kv.Value.Node != null).Select(kv => kv.Value.Node));
        foreach (var (id, facts) in Nodes.Near(f.CenterX, f.CenterZ, FoodRules.ForestRange)
                     .Where(n => n.Id.Kind == ResourceKind.Tree && n.Facts.Def != null && Changes.IsDepleted(n.Id))
                     .OrderBy(n => FoodDist(n.Facts.X, n.Facts.Z, f.CenterX, f.CenterZ)))
        {
            string key = id.ToString();
            if (busy.Contains(key) || PlantedAnywhere(key)) continue;
            if (Buildings.All.Any(o => o.GetFootprint().DistanceTo(facts.X, facts.Z) < facts.ReachRadius + BuildRules.Clearance)) continue;
            if (GroundAt != null && !(GroundAt(facts.X, facts.Z) > WaterLevel)) continue;
            var (sx, sz) = FoodStandNear(u, facts.X, facts.Z, facts.ReachRadius + UnitRules.Radius + 0.5);
            SetTarget(j, sx, sz, facts.X, facts.Z);
            j.Node = key;
            return true;
        }
        return false;
    }

    // ---------------------------------------------------------------- helpers

    FoodJob FoodJobOf(Unit u, Building b)
    {
        if (!_foodJobs.TryGetValue(u.Id, out var j) || j.Building != b.Id || JobTime - j.Seen > UnitLod.CoarseInterval * 2.5) // far workers tick about once a second
            _foodJobs[u.Id] = j = new FoodJob { Building = b.Id };
        j.Seen = JobTime;
        return j;
    }

    /// <summary>Walks to (x, z) (one move order per target); true when the unit is there.</summary>
    bool GoTo(Unit u, FoodJob j, double x, double z)
    {
        if (FoodDist(u.X, u.Z, x, z) <= 0.4)
        {
            j.Moving = false;
            return true;
        }
        if (!j.Moving || FoodDist(j.MX, j.MZ, x, z) > 0.05)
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

    /// <summary>Works at the spot facing (fx, fz); true when <paramref name="seconds"/> are done.</summary>
    bool WorkFor(Unit u, FoodJob j, double seconds, double dt, double fx, double fz)
    {
        u.Activity = UnitActivity.Work;
        FoodFace(u, fx - u.X, fz - u.Z);
        j.Timer += dt;
        if (j.Timer < seconds) return false;
        j.Timer = 0;
        return true;
    }

    /// <summary>Waits next to the building.</summary>
    void Rest(Unit u, FoodJob j, Footprint f)
    {
        var (x, z) = FoodStandAt(u, f);
        if (FoodDist(u.X, u.Z, x, z) > 1.5 && !GoTo(u, j, x, z)) return;
        j.Moving = false;
        u.Activity = UnitActivity.Idle;
    }

    /// <summary>How many of an item a building's storage still takes.</summary>
    static int Room(Building b, string item)
    {
        var def = BuildingDatabase.Get(b.Def);
        if (def == null || def.StorageSlots <= 0) return 0;
        int stack = Math.Max(1, ItemDatabase.StackSizeOf(item));
        int room = 0, used = 0;
        foreach (var s in b.Storage ?? new List<SlotData>())
        {
            if (s == null || s.Count <= 0 || string.IsNullOrEmpty(s.Item)) continue;
            used++;
            if (s.Item == item) room += Math.Max(0, stack - s.Count);
        }
        return room + Math.Max(0, def.StorageSlots - used) * stack;
    }

    /// <summary>How many of an item a building's storage holds.</summary>
    public static int StoredCount(Building b, string item) =>
        (b?.Storage ?? new List<SlotData>()).Where(s => s != null && s.Item == item).Sum(s => Math.Max(0, s.Count));

    static int Count(Building b, string item) => StoredCount(b, item);

    static (double X, double Z) FoodStandAt(Unit u, Footprint f)
    {
        // The front (−Z side of the footprint) in the middle; workers wait at the door.
        return (f.CenterX, f.Z0 - UnitRules.Radius - 0.45);
    }

    static (double X, double Z) FoodStandNear(Unit u, double x, double z, double distance)
    {
        double dx = u.X - x, dz = u.Z - z, d = Math.Sqrt(dx * dx + dz * dz);
        if (d < 1e-3) (dx, dz, d) = (0, 1, 1);
        return (x + dx / d * distance, z + dz / d * distance);
    }

    static void FoodFace(Unit u, double dx, double dz)
    {
        if (dx * dx + dz * dz > 1e-6) u.Facing = (float)Math.Atan2(-dx, -dz);
    }

    static double FoodDist(double ax, double az, double bx, double bz)
    {
        double dx = ax - bx, dz = az - bz;
        return Math.Sqrt(dx * dx + dz * dz);
    }
}
