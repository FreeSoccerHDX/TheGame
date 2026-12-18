using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.40 fisher with boats (agent F; rules and numbers: src/Game/Fishing40.cs, boats: GameAuthority.Boats.cs).
// - A finished fisher's hut with navigable water on one side (FishingSite) has one boat per worker place, moored at its
//   jetty. Without such water the workers fish from the bank as before (TripWork).
// - Ashore the worker is an ordinary worker of the hut (FisherWork, the workplace tick: carry the catch in, wait while the
//   store is full, walk to the jetty). From the jetty on he belongs to his boat (Boat.Worker, Boat.Task): TickFishing moves
//   both, StepUnits leaves him alone. On the water he is hidden (UnitActivity.Inside) and his position stays at the foot of
//   the jetty, so he is never anywhere but on land, whatever happens to the boat.
// - New orders, "Rausholen", dismissal, flight, sleep or the end of the hut do not take him out of the boat: the order is
//   kept, he rows home, lands and then follows it (AtSea guards in Reset, SetIdle and DoorOnReset).
// - Everything is in Boat.Worker/Task/Load (boats.json) and FoodState.Fished (buildings.json); the rest is rebuilt. The
//   tick looks at boats only: a hundred boats cost a few microseconds besides their own motion.
public sealed partial class GameAuthority
{
    sealed class FishRun
    {
        public double Timer, Clock;
        public int Tries;
        public int CellX, CellZ;
        public bool HasCell;
        public double X, Z;
        public double Hunger;
    }

    readonly Dictionary<long, long> _seaUnits = new();
    readonly Dictionary<long, FishRun> _fishRuns = new();
    readonly Dictionary<long, (int X, int Z, int Rotation, int W, int Version, double Until, FishingSite Site)> _fishSites = new();
    readonly Dictionary<(int, int), (double Used, double At)> _fished = new();
    readonly List<Boat> _fishBuf = new();
    BoatStore _seaFor;
    BuildingStore _fishedFor;
    double _fishScan = 1;

    /// <summary>A fisher's boat started a new part of its trip (tests, logs).</summary>
    public event Action<Boat> FishingChanged;
    /// <summary>A boat pulled in a catch: boat, fish, depth of the spot (tests, logs).</summary>
    public event Action<Boat, int, float> FishCaught;

    /// <summary>The unit is on a fisher's boat or on the jetty (its orders wait until it is ashore).</summary>
    public bool AtSea(Unit u)
    {
        if (u == null) return false;
        if (!ReferenceEquals(_seaFor, Boats)) RebuildSea();
        return _seaUnits.Count > 0 && _seaUnits.ContainsKey(u.Id);
    }

    void RebuildSea()
    {
        _seaFor = Boats;
        _seaUnits.Clear();
        _fishRuns.Clear();
        foreach (var b in Boats.All)
            if (b.Kind == BoatRules.Fishing && b.Worker != 0 && b.Task != FishingTask.Moored) _seaUnits[b.Worker] = b.Id;
    }

    FishRun FishRunOf(Boat b)
    {
        if (!_fishRuns.TryGetValue(b.Id, out var r)) _fishRuns[b.Id] = r = new FishRun();
        return r;
    }

    /// <summary>Jetty and fishing spots of a hut (kept; looked up again when the hut or the piers change), null = fishes from the bank.</summary>
    public FishingSite FishingSiteOf(Building b)
    {
        if (b?.Def != FoodRules.Fisher || GroundAt == null) return null;
        var f = b.GetFootprint();
        int version = Water.ObstacleVersion;
        if (_fishSites.TryGetValue(b.Id, out var s) && s.X == b.X && s.Z == b.Z && s.Rotation == b.Rotation && s.W == f.W && s.Version == version && JobTime < s.Until) return s.Site;
        var site = FishingRules.SiteOf(f, b.Rotation, Water, GroundAt, out _, WaterLevel);
        _fishSites[b.Id] = (b.X, b.Z, b.Rotation, f.W, version, JobTime + 600, site);
        return site;
    }

    /// <summary>Why no fisher's hut can be placed here (no navigable water in reach), null = fine or another building.</summary>
    string FisherPlacementProblem(BuildingDef def, Footprint f, int rotation) =>
        def?.Id != FoodRules.Fisher || GroundAt == null ? null : FishingRules.SiteOf(f, rotation, Water, GroundAt, out string problem, WaterLevel) == null ? problem : null;

    // ---------------------------------------------------------------- fished places

    double FishedAt(int cellX, int cellZ)
    {
        if (!ReferenceEquals(_fishedFor, Buildings))
        {
            _fishedFor = Buildings;
            _fished.Clear();
            double now = Changes.Now;
            foreach (var b in Buildings.All)
                foreach (var f in b.Food?.Fished ?? Enumerable.Empty<FishedSpot>())
                    if (f != null) AddFished(f.X, f.Z, FishingRules.UsedAt(f.Used, now - f.At));
        }
        return _fished.TryGetValue((cellX, cellZ), out var u) ? FishingRules.UsedAt(u.Used, Changes.Now - u.At) : 0;
    }

    void AddFished(int cellX, int cellZ, double take) =>
        _fished[(cellX, cellZ)] = ((_fished.TryGetValue((cellX, cellZ), out var u) ? FishingRules.UsedAt(u.Used, Changes.Now - u.At) : 0) + take, Changes.Now);

    // ---------------------------------------------------------------- ashore: the workplace tick

    void FisherWork(Unit u, Building b, double dt)
    {
        if (FishingSiteOf(b) is not { } site)
        {
            TripWork(u, b, dt); // a pond or an old hut inland: from the bank
            return;
        }
        if (!FoodCanWork(b)) return;
        var j = FoodJobOf(u, b);
        var f = b.GetFootprint();
        if (u.CarryCount > 0 && u.Carry == FoodRules.Fish)
        {
            if (!GoHomeDoor(u, j, f)) return;
            int put = InsertInto(b, FoodRules.Fish, u.CarryCount);
            if (put > 0)
            {
                FoodProduced?.Invoke(b, FoodRules.Fish, put);
                MarkBuildingDirty(b);
            }
            u.CarryCount -= put;
            if (u.CarryCount <= 0) u.Carry = null;
            if (put > 0) _unitsDirty.Add(u.Id);
            if (u.CarryCount <= 0) return;
            u.Activity = UnitActivity.Idle; // the storage is full: wait for the carriers
            SetWaitReason(u, WaitReasons.StoreFull);
            return;
        }
        if (Room(b, FoodRules.Fish) < FishingRules.RoomForTrip)
        {
            SetWaitReason(u, WaitReasons.StoreFull);
            Rest(u, j, f);
            return;
        }
        var boat = FreeFishingBoat(b);
        if (boat == null)
        {
            SetWaitReason(u, FishingRules.TextNoBoat);
            Rest(u, j, f);
            return;
        }
        if (!GoTo(u, j, site.FootX, site.FootZ)) return;
        // Onto the jetty.
        JobOf(u).HasMove = false;
        StopWalking(Brain(u));
        boat.Worker = u.Id;
        _seaUnits[u.Id] = boat.Id;
        var run = FishRunOf(boat);
        (run.Timer, run.Clock, run.Tries, run.HasCell, run.Hunger) = (0, 0, 0, false, 0);
        SetTask(boat, FishingTask.Boarding);
    }

    Boat FreeFishingBoat(Building b)
    {
        foreach (var o in Boats.OfHome(b.Id))
            if (o.Kind == BoatRules.Fishing && o.Task == FishingTask.Moored && o.Worker == 0) return o;
        return null;
    }

    void SetTask(Boat b, FishingTask task)
    {
        b.Task = task;
        var r = FishRunOf(b);
        r.Clock = 0;
        BoatChanged(b);
        FishingChanged?.Invoke(b);
    }

    // ---------------------------------------------------------------- tick

    void TickFishing(double dt)
    {
        if (Buildings == null || Units == null) return;
        if (!ReferenceEquals(_seaFor, Boats)) RebuildSea();
        _fishScan += dt;
        if (_fishScan >= 1)
        {
            _fishScan = 0;
            ScanFisherHuts();
        }
        if (Boats.Count == 0 && _seaUnits.Count == 0) return;
        _fishBuf.Clear();
        foreach (var b in Boats.All)
            if (b.Kind == BoatRules.Fishing && b.Task != FishingTask.Moored) _fishBuf.Add(b);
        foreach (var b in _fishBuf) StepFishing(b, dt);
    }

    /// <summary>Once a second: every finished hut at the water has its boats; boats without a hut and workers without a boat are sorted out.</summary>
    void ScanFisherHuts()
    {
        foreach (var b in Buildings.All)
        {
            if (b.Def != FoodRules.Fisher || b.Construction != null) continue;
            if (FishingSiteOf(b) is not { } site) continue;
            int have = Boats.OfHome(b.Id).Count(o => o.Kind == BoatRules.Fishing), want = UpgradeRules.WorkerSlots(b, BuildingDatabase.Get(b.Def));
            for (; have < want; have++)
            {
                var (x, z, h) = site.Berth(have, Water);
                SpawnBoat(BoatRules.Fishing, VillageRules.TeamOf(b), x, z, h, b.Id);
            }
        }
        if (Boats.Count == 0 && _seaUnits.Count == 0) return;
        _fishBuf.Clear();
        foreach (var b in Boats.All)
            if (b.Kind == BoatRules.Fishing && b.Home != 0 && b.Task == FishingTask.Moored && Buildings.Get(b.Home) == null) _fishBuf.Add(b);
        foreach (var b in _fishBuf) DropFishingBoat(b);
        foreach (var (unit, boat) in _seaUnits.ToList()) // the boat was sunk or taken away: he stands at the jetty
            if (Boats.Get(boat) is not { } b || b.Worker != unit)
            {
                _seaUnits.Remove(unit);
                _fishRuns.Remove(boat);
                if (Units.Get(unit) is not { } u) continue;
                if (GroundAt != null && !(GroundAt(u.X, u.Z) > WaterLevel + 0.05f) && WaterRules.NearestLand(GroundAt, u.X, u.Z, 200, waterLevel: WaterLevel) is { } land) (u.X, u.Z) = land; // he was on the jetty
                Mark(u, () => u.Activity = UnitActivity.Idle);
            }
    }

    void DropFishingBoat(Boat b)
    {
        _fishRuns.Remove(b.Id);
        RemoveBoat(b.Id);
    }

    void StepFishing(Boat b, double dt)
    {
        var r = FishRunOf(b);
        r.Clock += dt;
        var hut = Buildings.Get(b.Home);
        var u = Units.Get(b.Worker);
        var site = FishingSiteOf(hut);
        if (u == null)
        {
            // The worker is gone (dismissed, test): the boat lies at its berth again.
            if (b.Worker != 0) _seaUnits.Remove(b.Worker);
            MoorNow(b, site);
            return;
        }
        bool employed = hut != null && hut.Construction == null && site != null && u.Order == UnitOrder.Work && u.Target == b.Home && u.Home == 0 && !DefenseRules.Wrecked(hut);
        if (employed) JobOf(u).AtWork = true;
        bool hidden = b.Task is FishingTask.Out or FishingTask.Fishing or FishingTask.Back or FishingTask.Docking;
        if (hidden && u.Activity != UnitActivity.Inside) Mark(u, () => u.Activity = UnitActivity.Inside);
        if (hidden) SeaHunger(u, r, dt);
        switch (b.Task)
        {
            case FishingTask.Boarding:
            {
                if (!employed)
                {
                    SetTask(b, FishingTask.Landing);
                    return;
                }
                double along = Math.Max(0, site.Length - 1.4);
                if (!JettyStep(u, site.FootX + site.DirX * along, site.FootZ + site.DirZ * along, dt) && r.Clock < 30) return;
                (u.VX, u.VZ) = (0, 0);
                (u.X, u.Z) = (site.FootX, site.FootZ); // hidden from now on; his place stays on land
                u.Activity = UnitActivity.Inside;
                Units.Touch(u);
                _unitsDirty.Add(u.Id);
                b.Rowers = 1;
                SetTask(b, FishingTask.Out);
                SailToSpot(b, r, site, hut);
                return;
            }
            case FishingTask.Out:
            {
                if (!employed)
                {
                    RowHome(b, site, u);
                    return;
                }
                if (b.Order != BoatOrder.Idle)
                {
                    if (r.Clock > 240) RowHome(b, site, u); // no way out there
                    return;
                }
                if (Dist(b.X, b.Z, site.LaunchX, site.LaunchZ) > 6 || r.Tries > 2)
                {
                    r.Timer = 0;
                    SetTask(b, FishingTask.Fishing);
                }
                else SailToSpot(b, r, site, hut); // did not get away: another spot (the third time he fishes right here)
                return;
            }
            case FishingTask.Fishing:
            {
                if (!employed)
                {
                    RowHome(b, site, u);
                    return;
                }
                if (NeedsEnabled && WorkerFoodRules.IsHungry(u)) dt *= WorkerFoodRules.HungrySpeed;
                r.Timer += dt;
                if (r.Timer < FishingRules.FishSeconds) return;
                int n = TakeCatch(b, r, hut);
                b.Load = n > 0 ? n.ToString(System.Globalization.CultureInfo.InvariantCulture) : null;
                RowHome(b, site, u);
                return;
            }
            case FishingTask.Back:
            {
                if (b.Order != BoatOrder.Idle && r.Clock < 300) return;
                double near = site != null ? Dist(b.X, b.Z, site.LaunchX, site.LaunchZ) : 0;
                if (near > 18 && r.Tries < 3 && r.Clock < 300)
                {
                    r.Tries++;
                    var (bx, bz, _) = site.Berth(BerthOf(b), Water);
                    SailTo(b.Id, bx, bz);
                    return;
                }
                if (b.Order != BoatOrder.Idle) StopBoat(b.Id);
                if (site == null)
                {
                    // The hut is gone: he steps ashore where the jetty was, the boat goes too.
                    PutCatch(b, u, null);
                    (u.X, u.Z) = LandSpot(b, u, null);
                    LeaveBoat(b, u);
                    DropFishingBoat(b);
                    return;
                }
                if (near > 18) MoorNow(b, site, keep: true); // no way back on the water: never leaves him out there
                SetTask(b, FishingTask.Docking);
                return;
            }
            case FishingTask.Docking:
            {
                if (site != null)
                {
                    var (bx, bz, bh) = site.Berth(BerthOf(b), Water);
                    double d = Dist(b.X, b.Z, bx, bz), step = FishingRules.DockSpeed * dt;
                    if (d > 0.1 && r.Clock < 25)
                    {
                        double go = Math.Min(step, d);
                        b.X += (bx - b.X) / d * go;
                        b.Z += (bz - b.Z) / d * go;
                    }
                    float turn = BoatMotion.Angle(bh - b.Heading), most = 1.2f * (float)dt;
                    b.Heading = BoatMotion.Angle(b.Heading + Math.Clamp(turn, -most, most));
                    if ((d > 0.1 || Math.Abs(turn) > 0.05f) && r.Clock < 25) return;
                    (b.GoalX, b.GoalZ) = (b.X, b.Z);
                    double along = Math.Max(0, site.Length - 1.4);
                    (u.X, u.Z) = (site.FootX + site.DirX * along, site.FootZ + site.DirZ * along);
                    Units.Touch(u);
                }
                PutCatch(b, u, hut);
                b.Rowers = 0;
                Mark(u, () => u.Activity = UnitActivity.Walk);
                SetTask(b, FishingTask.Landing);
                return;
            }
            default: // Landing
            {
                if (site != null && !JettyStep(u, site.FootX, site.FootZ, dt) && r.Clock < 30) return;
                (u.X, u.Z) = LandSpot(b, u, site);
                LeaveBoat(b, u);
                SetTask(b, FishingTask.Moored);
                return;
            }
        }
    }

    /// <summary>Where he steps ashore: the foot of the jetty, also of one that is gone; otherwise the nearest land.</summary>
    (double X, double Z) LandSpot(Boat b, Unit u, FishingSite site)
    {
        site ??= _fishSites.TryGetValue(b.Home, out var last) ? last.Site : null;
        if (site != null) return DryBeside(site.FootX, site.FootZ, Buildings.Get(b.Home));
        if (GroundAt == null || GroundAt(u.X, u.Z) > WaterLevel + 0.05f) return (u.X, u.Z);
        return WaterRules.NearestLand(GroundAt, u.X, u.Z, 200, waterLevel: WaterLevel) ?? (u.X, u.Z);
    }

    /// <summary>
    /// 0.44: the foot of a jetty at a hut whose wall meets the water lies at the waterline (the site only walks it forward
    /// over dry ground): he steps ashore at the nearest dry point beside it (3 m at most, not at the hut's wall), else
    /// at the foot as before.
    /// </summary>
    (double X, double Z) DryBeside(double x, double z, Building hut)
    {
        const float Dry = 0.05f;
        if (GroundAt == null || GroundAt(x, z) > WaterLevel + Dry) return (x, z);
        Footprint? f = hut?.GetFootprint();
        for (double r = 0.25; r <= 3.0; r += 0.25)
            for (int i = 0; i < 16; i++)
            {
                double a = i * Math.Tau / 16, px = x + Math.Cos(a) * r, pz = z + Math.Sin(a) * r;
                if (f is { } fp && fp.DistanceTo(px, pz) < 0.45) continue;
                if (GroundAt(px, pz) > WaterLevel + Dry) return (px, pz);
            }
        return (x, z);
    }

    int BerthOf(Boat b)
    {
        int n = 0;
        foreach (var o in Boats.OfHome(b.Home))
        {
            if (o == b) return n;
            if (o.Kind == BoatRules.Fishing) n++;
        }
        return n;
    }

    /// <summary>Walks straight over the jetty; true = there.</summary>
    bool JettyStep(Unit u, double x, double z, double dt)
    {
        double dx = x - u.X, dz = z - u.Z, d = Math.Sqrt(dx * dx + dz * dz), go = FishingRules.JettyWalk * dt;
        if (d <= Math.Max(0.05, go))
        {
            (u.X, u.Z, u.VX, u.VZ) = (x, z, 0, 0);
            Units.Touch(u);
            return true;
        }
        (u.VX, u.VZ) = ((float)(dx / d * FishingRules.JettyWalk), (float)(dz / d * FishingRules.JettyWalk));
        u.X += dx / d * go;
        u.Z += dz / d * go;
        FoodFace(u, dx, dz);
        u.Activity = UnitActivity.Walk;
        Units.Touch(u);
        return false;
    }

    void SailToSpot(Boat b, FishRun r, FishingSite site, Building hut)
    {
        r.Tries++;
        bool Busy(FishingSpot s)
        {
            foreach (var (id, o) in _fishRuns)
                if (id != b.Id && o.HasCell && (o.CellX == s.CellX && o.CellZ == s.CellZ || Dist(o.X, o.Z, s.X, s.Z) < 12) && Boats.Get(id) is { Task: FishingTask.Out or FishingTask.Fishing }) return true;
            return false;
        }
        int at = r.Tries > 1 && r.HasCell
            ? FishingRules.Choose(site.Spots, s => s.CellX == r.CellX && s.CellZ == r.CellZ ? 1 : FishedAt(s.CellX, s.CellZ), Busy)
            : FishingRules.Choose(site.Spots, s => FishedAt(s.CellX, s.CellZ), Busy);
        if (at < 0) return;
        var spot = site.Spots[at];
        (r.CellX, r.CellZ, r.HasCell) = (spot.CellX, spot.CellZ, true);
        (r.X, r.Z) = (spot.X, spot.Z);
        // Not always the very same point.
        double a = (b.Id * 2.4 + SimTick * 0.37) % Math.Tau, x = spot.X + Math.Cos(a) * 3, z = spot.Z + Math.Sin(a) * 3;
        if (!Water.OpenAt(x, z, b.Spec.MinDepth)) (x, z) = (spot.X, spot.Z);
        SailTo(b.Id, x, z);
    }

    /// <summary>The line comes in: fish by depth and by what is left in the place.</summary>
    int TakeCatch(Boat b, FishRun r, Building hut)
    {
        var (cx, cz) = FishingRules.CellOf(b.X, b.Z);
        float depth = Math.Max(Water.DepthAt(b.X, b.Z), Water.Depth(WaterMap.Index(b.X), WaterMap.Index(b.Z)));
        if (r.HasCell && FishingSiteOf(hut)?.Spots is { } spots) // the spot he was sent to counts, a boat never lies exactly on it
            foreach (var s in spots)
                if (s.CellX == r.CellX && s.CellZ == r.CellZ && Dist(b.X, b.Z, s.X, s.Z) < FishingRules.Cell) (cx, cz, depth) = (s.CellX, s.CellZ, s.Depth);
        var state = hut.Food ??= new FoodState();
        double fish = FishingRules.Catch(depth) * FishingRules.Richness(FishedAt(cx, cz)) + state.CatchRest;
        int n = Math.Clamp((int)Math.Floor(fish), 0, UnitRules.CarryCapacity);
        state.CatchRest = Math.Round(Math.Clamp(fish - n, 0, 1), 3);
        AddFished(cx, cz, FishingRules.TakePerTrip);
        FishingRules.Note(state, cx, cz, FishingRules.TakePerTrip, Changes.Now);
        MarkBuildingDirty(hut);
        FishCaught?.Invoke(b, n, depth);
        return n;
    }

    void RowHome(Boat b, FishingSite site, Unit u)
    {
        var r = FishRunOf(b);
        r.Tries = 0;
        r.HasCell = false;
        SetTask(b, FishingTask.Back);
        if (site != null)
        {
            var (x, z, _) = site.Berth(BerthOf(b), Water);
            SailTo(b.Id, x, z);
        }
        else SailTo(b.Id, u.X, u.Z); // the hut is gone: to the place on land he started from
    }

    /// <summary>The catch goes into the worker's hands; a worker with another order leaves it in the hut or the village store.</summary>
    void PutCatch(Boat b, Unit u, Building hut)
    {
        if (b.Load == null) return;
        int n = int.TryParse(b.Load, out int v) ? Math.Clamp(v, 0, UnitRules.CarryCapacity) : 0;
        b.Load = null;
        if (n <= 0) return;
        if (hut != null && u.Order == UnitOrder.Work && u.Target == hut.Id)
        {
            (u.Carry, u.CarryCount) = (FoodRules.Fish, n);
            _unitsDirty.Add(u.Id);
            return;
        }
        if (hut != null && hut.Construction == null)
        {
            int put = InsertInto(hut, FoodRules.Fish, n);
            if (put > 0)
            {
                FoodProduced?.Invoke(hut, FoodRules.Fish, put);
                MarkBuildingDirty(hut);
            }
            n -= put;
        }
        if (n > 0) VillageDeposit(u.Team, FoodRules.Fish, n);
    }

    void LeaveBoat(Boat b, Unit u)
    {
        _seaUnits.Remove(u.Id);
        b.Worker = 0;
        b.Rowers = 0;
        (u.VX, u.VZ) = (0, 0);
        Mark(u, () => u.Activity = UnitActivity.Idle);
        Units.Touch(u);
        _unitsDirty.Add(u.Id);
    }

    /// <summary>Puts a boat straight to its berth (its way back is closed, or its worker no longer exists).</summary>
    void MoorNow(Boat b, FishingSite site, bool keep = false)
    {
        if (b.Order != BoatOrder.Idle) StopBoat(b.Id);
        b.Speed = 0;
        if (site != null) (b.X, b.Z, b.Heading) = site.Berth(BerthOf(b), Water);
        (b.GoalX, b.GoalZ) = (b.X, b.Z);
        if (keep) return;
        (b.Worker, b.Rowers, b.Load) = (0, 0, null);
        SetTask(b, FishingTask.Moored);
    }

    /// <summary>Hunger goes on at sea; he eats what he has with him and fetches food after landing (WorkerFoodStep).</summary>
    void SeaHunger(Unit u, FishRun r, double dt)
    {
        r.Hunger += dt;
        if (r.Hunger < 1) return;
        double span = r.Hunger;
        r.Hunger = 0;
        if (!NeedsEnabled || u.Kind != UnitRules.Worker) return;
        float before = u.Hunger;
        u.Hunger = (float)Math.Min(WorkerFoodRules.MaxHunger, before + span * WorkerFoodRules.HungerPerSecond * WorkerHungerScale * SeasonHunger);
        if (u.Hunger >= WorkerFoodRules.EatAt && u.FoodCount > 0) EatFromSlot(u);
        if (WorkerFoodRules.Band(before) != WorkerFoodRules.Band(u.Hunger)) _unitsDirty.Add(u.Id);
    }

    // ---------------------------------------------------------------- tests

    /// <summary>Boats of a hut that are not at the jetty, and their workers on the water or the jetty.</summary>
    public int BoatsOut(long hutId) => Boats.OfHome(hutId).Count(b => b.Kind == BoatRules.Fishing && b.Task != FishingTask.Moored);
}
