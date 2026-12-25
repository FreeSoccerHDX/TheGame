using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// The fishers' boats (0.40; a class of its own since 0.50). Rules and numbers: src/Game/Fishing40.cs. The boats themselves move in BoatFleet; what
// else it needs from the game goes through IFishingHost and nothing else.
// - A finished fisher's hut with navigable water on one side (FishingSite) has one boat per worker place, moored at its
//   jetty. Without such water the workers fish from the bank (GameAuthority.TripWork).
// - Ashore the worker is an ordinary worker of the hut (GameAuthority.FisherWork). From the jetty on (Board) he belongs to
//   his boat (Boat.Worker, Boat.Task): Tick moves both, StepUnits leaves him alone. On the water he is hidden
//   (UnitActivity.Inside) and his position stays at the foot of the jetty, so he is never anywhere but on land, whatever
//   happens to the boat.
// - New orders, "Rausholen", dismissal, flight, sleep or the end of the hut do not take him out of the boat: the order is
//   kept, he rows home, lands and then follows it (AtSea guards in Reset, SetIdle and DoorOnReset).
// - Everything is in Boat.Worker/Task/Load (boats.json) and FoodState.Fished (buildings.json); the rest is rebuilt. The
//   tick looks at boats only: a hundred boats cost a few microseconds besides their own motion.
public sealed class FishingFleet
{
    sealed class Run
    {
        public double Timer, Clock;
        public int Tries;
        public int CellX, CellZ;
        public bool HasCell;
        public double X, Z;
        public double Hunger;
    }

    readonly Dictionary<long, long> _seaUnits = new();
    readonly Dictionary<long, Run> _runs = new();
    readonly Dictionary<long, (int X, int Z, int Rotation, int W, int Version, double Until, FishingSite Site)> _sites = new();
    readonly Dictionary<(int, int), (double Used, double At)> _fished = new();
    readonly List<Boat> _buf = new();
    BoatStore _seaFor;
    BuildingStore _fishedFor;
    double _scan = 1;
    readonly IFishingHost _host;
    readonly BoatFleet _fleet;

    internal FishingFleet(IFishingHost host, BoatFleet fleet) => (_host, _fleet) = (host, fleet);

    BoatStore Boats => _fleet.Boats;
    WaterMap Water => _fleet.Water;
    BuildingStore Buildings => _host.Buildings;
    UnitStore Units => _host.Units;
    Func<double, double, float> GroundAt => _host.GroundAt;
    const float WaterLevel = GameAuthority.WaterLevel;

    /// <summary>A fisher's boat started a new part of its trip (tests, logs).</summary>
    public event Action<Boat> TaskChanged;
    /// <summary>A boat pulled in a catch: boat, fish, depth of the spot (tests, logs).</summary>
    public event Action<Boat, int, float> Caught;

    /// <summary>The unit is on a fisher's boat or on the jetty (its orders wait until it is ashore).</summary>
    public bool AtSea(Unit u)
    {
        if (u == null) return false;
        if (!ReferenceEquals(_seaFor, Boats)) RebuildSea();
        return _seaUnits.Count > 0 && _seaUnits.ContainsKey(u.Id);
    }

    /// <summary>Anybody at sea, as last known (asked for every unit in every tick, before AtSea).</summary>
    internal bool AnyAtSea => _seaUnits.Count > 0;

    void RebuildSea()
    {
        _seaFor = Boats;
        _seaUnits.Clear();
        _runs.Clear();
        foreach (var b in Boats.All)
            if (b.Kind == BoatRules.Fishing && b.Worker != 0 && b.Task != FishingTask.Moored) _seaUnits[b.Worker] = b.Id;
    }

    Run RunOf(Boat b)
    {
        if (!_runs.TryGetValue(b.Id, out var r)) _runs[b.Id] = r = new Run();
        return r;
    }

    /// <summary>Jetty and fishing spots of a hut (kept; looked up again when the hut or the piers change), null = fishes from the bank.</summary>
    public FishingSite SiteOf(Building b)
    {
        if (b?.Def != FoodRules.Fisher || GroundAt == null) return null;
        var f = b.GetFootprint();
        int version = Water.ObstacleVersion;
        if (_sites.TryGetValue(b.Id, out var s) && s.X == b.X && s.Z == b.Z && s.Rotation == b.Rotation && s.W == f.W && s.Version == version && _host.JobTime < s.Until) return s.Site;
        var site = FishingRules.SiteOf(f, b.Rotation, Water, GroundAt, out _, WaterLevel);
        _sites[b.Id] = (b.X, b.Z, b.Rotation, f.W, version, _host.JobTime + 600, site);
        return site;
    }

    /// <summary>Why no fisher's hut can be placed here (no navigable water in reach), null = fine or another building.</summary>
    internal string PlacementProblem(BuildingDef def, Footprint f, int rotation) =>
        def?.Id != FoodRules.Fisher || GroundAt == null ? null : FishingRules.SiteOf(f, rotation, Water, GroundAt, out string problem, WaterLevel) == null ? problem : null;

    // ---------------------------------------------------------------- fished places

    double FishedAt(int cellX, int cellZ)
    {
        if (!ReferenceEquals(_fishedFor, Buildings))
        {
            _fishedFor = Buildings;
            _fished.Clear();
            double now = _host.Now;
            foreach (var b in Buildings.All)
                foreach (var f in b.Food?.Fished ?? Enumerable.Empty<FishedSpot>())
                    if (f != null) AddFished(f.X, f.Z, FishingRules.UsedAt(f.Used, now - f.At));
        }
        return _fished.TryGetValue((cellX, cellZ), out var u) ? FishingRules.UsedAt(u.Used, _host.Now - u.At) : 0;
    }

    void AddFished(int cellX, int cellZ, double take) =>
        _fished[(cellX, cellZ)] = ((_fished.TryGetValue((cellX, cellZ), out var u) ? FishingRules.UsedAt(u.Used, _host.Now - u.At) : 0) + take, _host.Now);

    // ---------------------------------------------------------------- the boats of a hut

    /// <summary>A boat at the jetty nobody has, or null.</summary>
    internal Boat FreeBoat(Building b)
    {
        foreach (var o in Boats.OfHome(b.Id))
            if (o.Kind == BoatRules.Fishing && o.Task == FishingTask.Moored && o.Worker == 0) return o;
        return null;
    }

    /// <summary>The worker stands at the foot of the jetty and takes the boat: from now on he belongs to it.</summary>
    internal void Board(Unit u, Boat boat)
    {
        boat.Worker = u.Id;
        _seaUnits[u.Id] = boat.Id;
        var run = RunOf(boat);
        (run.Timer, run.Clock, run.Tries, run.HasCell, run.Hunger) = (0, 0, 0, false, 0);
        SetTask(boat, FishingTask.Boarding);
    }

    void SetTask(Boat b, FishingTask task)
    {
        b.Task = task;
        var r = RunOf(b);
        r.Clock = 0;
        _fleet.Changed(b);
        TaskChanged?.Invoke(b);
    }

    // ---------------------------------------------------------------- tick

    internal void Tick(double dt)
    {
        if (Buildings == null || Units == null) return;
        if (!ReferenceEquals(_seaFor, Boats)) RebuildSea();
        _scan += dt;
        if (_scan >= 1)
        {
            _scan = 0;
            ScanHuts();
        }
        if (Boats.Count == 0 && _seaUnits.Count == 0) return;
        _buf.Clear();
        foreach (var b in Boats.All)
            if (b.Kind == BoatRules.Fishing && b.Task != FishingTask.Moored) _buf.Add(b);
        foreach (var b in _buf) Step(b, dt);
    }

    /// <summary>Once a second: every finished hut at the water has its boats; boats without a hut and workers without a boat are sorted out.</summary>
    void ScanHuts()
    {
        foreach (var b in Buildings.All)
        {
            if (b.Def != FoodRules.Fisher || b.Construction != null) continue;
            if (SiteOf(b) is not { } site) continue;
            int have = Boats.OfHome(b.Id).Count(o => o.Kind == BoatRules.Fishing), want = UpgradeRules.WorkerSlots(b, BuildingDatabase.Get(b.Def));
            for (; have < want; have++)
            {
                var (x, z, h) = site.Berth(have, Water);
                _fleet.Spawn(BoatRules.Fishing, VillageRules.TeamOf(b), x, z, h, b.Id);
            }
        }
        if (Boats.Count == 0 && _seaUnits.Count == 0) return;
        _buf.Clear();
        foreach (var b in Boats.All)
            if (b.Kind == BoatRules.Fishing && b.Home != 0 && b.Task == FishingTask.Moored && Buildings.Get(b.Home) == null) _buf.Add(b);
        foreach (var b in _buf) DropBoat(b);
        foreach (var (unit, boat) in _seaUnits.ToList()) // the boat was sunk or taken away: he stands at the jetty
            if (Boats.Get(boat) is not { } b || b.Worker != unit)
            {
                _seaUnits.Remove(unit);
                _runs.Remove(boat);
                if (Units.Get(unit) is not { } u) continue;
                if (GroundAt != null && !(GroundAt(u.X, u.Z) > WaterLevel + 0.05f) && WaterRules.NearestLand(GroundAt, u.X, u.Z, 200, waterLevel: WaterLevel) is { } land) (u.X, u.Z) = land; // he was on the jetty
                { u.Activity = UnitActivity.Idle; _host.Changed(u); }
            }
    }

    void DropBoat(Boat b)
    {
        _runs.Remove(b.Id);
        _fleet.Remove(b.Id);
    }

    void Step(Boat b, double dt)
    {
        var r = RunOf(b);
        r.Clock += dt;
        var hut = Buildings.Get(b.Home);
        var u = Units.Get(b.Worker);
        var site = SiteOf(hut);
        if (u == null)
        {
            // The worker is gone (dismissed, test): the boat lies at its berth again.
            if (b.Worker != 0) _seaUnits.Remove(b.Worker);
            MoorNow(b, site);
            return;
        }
        bool employed = hut != null && hut.Construction == null && site != null && u.Order == UnitOrder.Work && u.Target == b.Home && u.Home == 0 && !DefenseRules.Wrecked(hut);
        if (employed) _host.AtWork(u);
        bool hidden = b.Task is FishingTask.Out or FishingTask.Fishing or FishingTask.Back or FishingTask.Docking;
        if (hidden && u.Activity != UnitActivity.Inside) { u.Activity = UnitActivity.Inside; _host.Changed(u); }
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
                _host.Changed(u);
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
                if (_host.IsHungry(u)) dt *= WorkerFoodRules.HungrySpeed;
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
                    _fleet.SailTo(b.Id, bx, bz);
                    return;
                }
                if (b.Order != BoatOrder.Idle) _fleet.Stop(b.Id);
                if (site == null)
                {
                    // The hut is gone: he steps ashore where the jetty was, the boat goes too.
                    PutCatch(b, u, null);
                    (u.X, u.Z) = LandSpot(b, u, null);
                    LeaveBoat(b, u);
                    DropBoat(b);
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
                { u.Activity = UnitActivity.Walk; _host.Changed(u); }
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
        site ??= _sites.TryGetValue(b.Home, out var last) ? last.Site : null;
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
        Face(u, dx, dz);
        u.Activity = UnitActivity.Walk;
        Units.Touch(u);
        return false;
    }

    void SailToSpot(Boat b, Run r, FishingSite site, Building hut)
    {
        r.Tries++;
        bool Busy(FishingSpot s)
        {
            foreach (var (id, o) in _runs)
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
        double a = (b.Id * 2.4 + _host.SimTick * 0.37) % Math.Tau, x = spot.X + Math.Cos(a) * 3, z = spot.Z + Math.Sin(a) * 3;
        if (!Water.OpenAt(x, z, b.Spec.MinDepth)) (x, z) = (spot.X, spot.Z);
        _fleet.SailTo(b.Id, x, z);
    }

    /// <summary>The line comes in: fish by depth and by what is left in the place.</summary>
    int TakeCatch(Boat b, Run r, Building hut)
    {
        var (cx, cz) = FishingRules.CellOf(b.X, b.Z);
        float depth = Math.Max(Water.DepthAt(b.X, b.Z), Water.Depth(WaterMap.Index(b.X), WaterMap.Index(b.Z)));
        if (r.HasCell && SiteOf(hut)?.Spots is { } spots) // the spot he was sent to counts, a boat never lies exactly on it
            foreach (var s in spots)
                if (s.CellX == r.CellX && s.CellZ == r.CellZ && Dist(b.X, b.Z, s.X, s.Z) < FishingRules.Cell) (cx, cz, depth) = (s.CellX, s.CellZ, s.Depth);
        var state = hut.Food ??= new FoodState();
        double fish = FishingRules.Catch(depth) * FishingRules.Richness(FishedAt(cx, cz)) + state.CatchRest;
        int n = Math.Clamp((int)Math.Floor(fish), 0, UnitRules.CarryCapacity);
        state.CatchRest = Math.Round(Math.Clamp(fish - n, 0, 1), 3);
        AddFished(cx, cz, FishingRules.TakePerTrip);
        FishingRules.Note(state, cx, cz, FishingRules.TakePerTrip, _host.Now);
        _host.Changed(hut);
        Caught?.Invoke(b, n, depth);
        return n;
    }

    void RowHome(Boat b, FishingSite site, Unit u)
    {
        var r = RunOf(b);
        r.Tries = 0;
        r.HasCell = false;
        SetTask(b, FishingTask.Back);
        if (site != null)
        {
            var (x, z, _) = site.Berth(BerthOf(b), Water);
            _fleet.SailTo(b.Id, x, z);
        }
        else _fleet.SailTo(b.Id, u.X, u.Z); // the hut is gone: to the place on land he started from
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
            _host.Changed(u);
            return;
        }
        if (hut != null && hut.Construction == null)
            n -= _host.StoreCatch(hut, n);
        if (n > 0) _host.StoreInVillage(u.Team, n);
    }

    void LeaveBoat(Boat b, Unit u)
    {
        _seaUnits.Remove(u.Id);
        b.Worker = 0;
        b.Rowers = 0;
        (u.VX, u.VZ) = (0, 0);
        { u.Activity = UnitActivity.Idle; _host.Changed(u); }
        Units.Touch(u);
        _host.Changed(u);
    }

    /// <summary>Puts a boat straight to its berth (its way back is closed, or its worker no longer exists).</summary>
    void MoorNow(Boat b, FishingSite site, bool keep = false)
    {
        if (b.Order != BoatOrder.Idle) _fleet.Stop(b.Id);
        b.Speed = 0;
        if (site != null) (b.X, b.Z, b.Heading) = site.Berth(BerthOf(b), Water);
        (b.GoalX, b.GoalZ) = (b.X, b.Z);
        if (keep) return;
        (b.Worker, b.Rowers, b.Load) = (0, 0, null);
        SetTask(b, FishingTask.Moored);
    }

    /// <summary>Hunger goes on at sea; he eats what he has with him and fetches food after landing (WorkerFoodStep).</summary>
    void SeaHunger(Unit u, Run r, double dt)
    {
        r.Hunger += dt;
        if (r.Hunger < 1) return;
        double span = r.Hunger;
        r.Hunger = 0;
        _host.GetHungrier(u, span);
    }

    // ---------------------------------------------------------------- tests

    /// <summary>Boats of a hut that are not at the jetty, and their workers on the water or the jetty.</summary>
    public int BoatsOut(long hutId) => Boats.OfHome(hutId).Count(b => b.Kind == BoatRules.Fishing && b.Task != FishingTask.Moored);

    static void Face(Unit u, double dx, double dz)
    {
        if (dx * dx + dz * dz > 1e-6) u.Facing = (float)Math.Atan2(-dx, -dz);
    }

    static double Dist(double ax, double az, double bx, double bz) => Math.Sqrt((ax - bx) * (ax - bx) + (az - bz) * (az - bz));
}
