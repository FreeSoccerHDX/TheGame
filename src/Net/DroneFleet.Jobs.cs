using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.46 (package E) what the drones do: they take jobs of the workers' board (GameAuthority.Jobs.cs) within the range of their
// port – goods ("Transport", after drone.carry), sites, upgrades and repairs ("Bauen", after drone.build) – with the
// priorities of the player. With the net (drone.net) the goal may lie in the range of another port of the clan.
public sealed partial class DroneFleet
{
    bool MayCarry(int team) => _host.Modifier(team, DroneRules.KeyCarry) > 0;
    bool MayBuild(int team) => _host.Modifier(team, DroneRules.KeyBuild) > 0;
    bool HasNet(int team) => _host.Modifier(team, DroneRules.KeyNet) > 0;

    // ---------------------------------------------------------------- ways

    static double Dist(double ax, double az, double bx, double bz) => Math.Sqrt((ax - bx) * (ax - bx) + (az - bz) * (az - bz));

    static bool InRange(Building port, Footprint f)
    {
        var own = port.GetFootprint();
        return f.DistanceTo(own.CenterX, own.CenterZ) <= DroneRules.Range(port);
    }

    /// <summary>A store of the clan within the range of the port, nearest to (x, z).</summary>
    Building StoreInRange(int team, Building port, double x, double z, out double distance)
    {
        distance = double.MaxValue;
        Building best = null;
        if (!_stores.TryGetValue(team, out var list)) return null;
        foreach (var (id, foot) in list)
        {
            if (!InRange(port, foot)) continue;
            double d = foot.DistanceTo(x, z);
            if (d < distance && _host.Buildings.Get(id) is { } s) (best, distance) = (s, d);
        }
        return best;
    }

    /// <summary>
    /// The way of a load from (x, z) to its receiver (null = a store): straight there within the range of the port, or, with
    /// the net, to the port of the clan that can take it on. False = it cannot get there.
    /// </summary>
    bool WayFor(Building port, int team, bool net, Building receiver, double x, double z, out Building goal, out Building relay, out double distance)
    {
        (goal, relay, distance) = (null, null, double.MaxValue);
        var foot = receiver?.GetFootprint() ?? default;
        if (receiver == null) goal = StoreInRange(team, port, x, z, out distance);
        else if (InRange(port, foot)) (goal, distance) = (receiver, foot.DistanceTo(x, z));
        if (goal != null) return true;
        if (!net) return false;
        distance = double.MaxValue;
        foreach (var p in _portList)
        {
            if (p.Id == port.Id || _host.Buildings.Get(p.Id) is not { } other || VillageRules.TeamOf(other) != team || !PortStands(other) || !_host.HasPower(other)) continue;
            double on;
            if (receiver != null)
            {
                if (!InRange(other, foot)) continue;
                on = foot.DistanceTo(p.X, p.Z);
            }
            else if (StoreInRange(team, other, p.X, p.Z, out on) == null) continue;
            on += Dist(x, z, p.X, p.Z);
            if (on < distance) (relay, distance) = (other, on);
        }
        return relay != null;
    }

    // ---------------------------------------------------------------- what others must know of them

    /// <summary>BuildBoard: what the drones of the team do already (as Take does for the workers).</summary>
    internal void TakeOn(JobBoard board)
    {
        foreach (var p in _portList)
        {
            if (_host.Buildings.Get(p.Id) is not { } b || VillageRules.TeamOf(b) != board.Team) continue;
            foreach (var d in b.Drones ?? new List<Drone>())
            {
                if (d.Phase is DronePhase.ToSite or DronePhase.Build) board.Take(d.Target, "build");
                else if (d.Item == null) continue;
                else if (d.Receiver != 0) board.Take(d.Receiver, d.Item, Math.Max(d.Plan, d.Count));
                else if (d.Phase == DronePhase.Fetch) board.Take(d.Source, d.Pile ? "pile" : "out:" + d.Item, d.Plan);
            }
            foreach (var parcel in b.Parcels ?? new List<DroneParcel>())
                if (parcel.Target != 0) board.Take(parcel.Target, parcel.Item, parcel.Count);
        }
    }

    /// <summary>TickTransport: buildings a drone is on its way to are served.</summary>
    internal void Serve(HashSet<long> served)
    {
        foreach (var p in _portList)
            foreach (var d in _host.Buildings.Get(p.Id)?.Drones ?? new List<Drone>())
            {
                if (d.Item == null || d.Phase == DronePhase.Docked) continue;
                if (d.Source != 0 && !d.Pile) served.Add(d.Source);
                if (d.Receiver != 0) served.Add(d.Receiver);
            }
    }

    /// <summary>TickEconomy36: upgrade material in the hands of drones and in ports is not lost.</summary>
    internal void Bringing(Dictionary<(long, string), int> carried)
    {
        void Add(long to, string item, int count)
        {
            if (to != 0 && count > 0) carried[(to, item)] = carried.GetValueOrDefault((to, item)) + count;
        }
        foreach (var p in _portList)
        {
            if (_host.Buildings.Get(p.Id) is not { } b) continue;
            foreach (var d in b.Drones ?? new List<Drone>())
                if (d.Loaded) Add(d.Receiver, d.Item, d.Count);
            foreach (var parcel in b.Parcels ?? new List<DroneParcel>()) Add(parcel.Target, parcel.Item, parcel.Count);
        }
    }

    // ---------------------------------------------------------------- new tasks

    /// <summary>Once a second: the stores of the clans, then every port sends its free drones out.</summary>
    readonly List<(OpenJob Job, double Way, long Source)> _offers = new();

    /// <summary>Every port looks for jobs once a second, the ports one after the other.</summary>
    void Scan(double dt)
    {
        if ((_listsIn -= dt) <= 0)
        {
            _listsIn = DroneRules.ScanSeconds;
            RefreshLists();
        }
        foreach (var p in _portList)
        {
            if ((p.ScanIn -= dt) > 0) continue;
            p.ScanIn = Math.Max(0, p.ScanIn + DroneRules.ScanSeconds);
            if (_host.Buildings.Get(p.Id) is { Drones: not null } b && PortStands(b)) ScanPort(p, b);
        }
    }

    /// <summary>The stores of every clan and the drones per site.</summary>
    void RefreshLists()
    {
        _stores.Clear();
        _sites.Clear();
        foreach (var b in _host.Buildings.All)
        {
            if (b.Construction != null || !_host.IsStore(b) || DefenseRules.Wrecked(b)) continue;
            int team = VillageRules.TeamOf(b);
            if (!_stores.TryGetValue(team, out var list)) _stores[team] = list = new List<(long, Footprint)>();
            list.Add((b.Id, b.GetFootprint()));
        }
        foreach (var p in _portList)
            foreach (var d in _host.Buildings.Get(p.Id)?.Drones ?? new List<Drone>())
                if (d.Phase is DronePhase.ToSite or DronePhase.Build) _sites[d.Target] = _sites.GetValueOrDefault(d.Target) + 1;
    }

    void ScanPort(Port p, Building b)
    {
        int team = VillageRules.TeamOf(b);
        bool powered = _host.HasPower(b);
        bool free = false;
        // Loads that came home (store full, no power) and parcels of other ports first.
        for (int i = 0; i < b.Drones.Count; i++)
        {
            var d = b.Drones[i];
            if (d.Phase != DronePhase.Docked) continue;
            if (!d.Loaded && powered) UnpackParcel(p, b, i, team);
            if (!d.Loaded)
            {
                free = true;
                continue;
            }
            p.BusyAt = _host.JobTime;
            if (powered) SetOff(p, b, i);
        }
        if (b.Parcels is { Count: > 0 }) p.BusyAt = _host.JobTime;
        bool carry = MayCarry(team), build = MayBuild(team), net = HasNet(team);
        if (!free || !carry && !build) return;
        var board = _host.BoardOf(team);
        if (!board.AnyPriority) return;
        OfferJobs(p, b, board, carry, build, net);
        if (_offers.Count == 0) return;
        for (int i = 0; i < b.Drones.Count; i++)
        {
            var d = b.Drones[i];
            if (d.Phase != DronePhase.Docked || d.Loaded) continue;
            if (!BestJob(board, out var job, out long source)) return; // all drones at home are alike
            p.BusyAt = _host.JobTime;
            if (!powered) return;
            Launch(p, b, i, board, job, source);
        }
    }

    /// <summary>A free drone takes goods another port handed over.</summary>
    void UnpackParcel(Port p, Building b, int slot, int team)
    {
        var parcel = b.Parcels?.Find(x => x.Target != 0 || _host.Free(team, x.Item, fresh: false) > 0);
        if (parcel == null) return;
        var d = b.Drones[slot];
        int n = Math.Min(DroneRules.Load, parcel.Count);
        (d.Item, d.Count, d.Target) = (parcel.Item, n, parcel.Target);
        parcel.Count -= n;
        if (parcel.Count <= 0) b.Parcels.Remove(parcel);
        if (b.Parcels.Count == 0) b.Parcels = null;
        p.ParcelsDirty = true;
        p.Dirty |= 1u << slot;
    }

    /// <summary>The open jobs within the range of the port with their ways, once for all its drones.</summary>
    void OfferJobs(Port p, Building b, JobBoard board, bool carry, bool build, bool net)
    {
        _offers.Clear();
        double reach = DroneRules.Range(b) + 30;
        foreach (var job in board.Jobs)
        {
            if (job.Cat == JobCategory.Build ? !build : job.Cat != JobCategory.Transport || !carry) continue;
            int pr = Math.Max(board.Priority[(int)job.Cat], job.MinPriority);
            if (pr <= 0 || job.Blocked || !net && Dist(p.X, p.Z, job.X, job.Z) > reach) continue;
            long source = 0;
            double d = job.Cat == JobCategory.Build ? SiteWay(p, b, job) : job.Full(job.Slots) ? -1
                : job.Order == UnitOrder.Haul || job.Source != 0 ? ClearWay(p, b, board.Team, net, job) : SupplyWay(p, b, board, net, job, out source);
            if (d >= 0) _offers.Add((job, d, source));
        }
    }

    /// <summary>The best of them now (JobRules.Score, as for a worker).</summary>
    bool BestJob(JobBoard board, out OpenJob best, out long bestSource)
    {
        (best, bestSource) = (null, 0);
        double bestScore = 0;
        foreach (var (job, d, source) in _offers)
        {
            if (job.Cat == JobCategory.Build ? SiteFull(job) : job.Full(job.Slots)) continue;
            double score = JobRules.Score(Math.Max(board.Priority[(int)job.Cat], job.MinPriority), job.Urgency, d, 0) * job.Boost;
            if (score > bestScore) (best, bestScore, bestSource) = (job, score, source);
        }
        return best != null;
    }

    bool SiteFull(OpenJob job) => job.Taken >= JobRules.SiteWorkersWhenIdle(job.Slots) || _sites.GetValueOrDefault(job.Target) >= DroneRules.PerSite;

    /// <summary>Way to a site (m), -1 = nothing for a drone here.</summary>
    double SiteWay(Port p, Building b, OpenJob job) =>
        SiteFull(job) || _host.Buildings.Get(job.Target) is not { } site || !InRange(b, site.GetFootprint()) || !_host.CanBuild(site) ? -1 : Dist(p.X, p.Z, job.X, job.Z);

    /// <summary>Way of a pile or a product into a store (m), -1 = not from here.</summary>
    double ClearWay(Port p, Building b, int team, bool net, OpenJob job)
    {
        double there = Dist(p.X, p.Z, job.X, job.Z);
        if (job.Order == UnitOrder.Haul ? there > DroneRules.Range(b) : _host.Buildings.Get(job.Source) is not { } src || !InRange(b, src.GetFootprint())) return -1;
        return WayFor(b, team, net, null, job.X, job.Z, out _, out _, out double on) ? there + on : -1;
    }

    /// <summary>Way of material to a building (m), from a store or the products of another building (<paramref name="source"/>), whichever is nearer; -1 = not from here.</summary>
    double SupplyWay(Port p, Building b, JobBoard board, bool net, OpenJob job, out long source)
    {
        source = 0;
        if (_host.Buildings.Get(job.Target) is not { } target) return -1;
        double best = -1;
        double Way(Footprint f) => WayFor(b, board.Team, net, target, f.CenterX, f.CenterZ, out _, out _, out double on) ? Dist(p.X, p.Z, f.CenterX, f.CenterZ) + on : -1;
        if (job.StoreDrop != null && StoreInRange(board.Team, b, job.X, job.Z, out _) is { } store) best = Way(store.GetFootprint());
        if (job.Up || !board.Outputs.TryGetValue(job.Item, out var sources)) return best;
        foreach (var (sb, count) in sources)
        {
            if (count <= 0 || sb.Id == job.Target) continue;
            var f = sb.GetFootprint();
            if (!InRange(b, f)) continue;
            double d = Way(f);
            if (d >= 0 && (best < 0 || d < best)) (best, source) = (d, sb.Id);
        }
        return best;
    }

    void Launch(Port p, Building b, int slot, JobBoard board, OpenJob job, long source)
    {
        var d = b.Drones[slot];
        ClearTask(d);
        if (job.Cat == JobCategory.Build)
        {
            d.Target = job.Target;
            board.Take(job.Target, job.Tag);
            job.Taken++;
            _sites[job.Target] = _sites.GetValueOrDefault(job.Target) + 1;
            FlyTo(p, d, slot, DronePhase.ToSite, _host.Buildings.Get(job.Target));
            return;
        }
        (d.Item, d.Up) = (job.Item, job.Up);
        d.Plan = job.Amount > 0 ? Math.Clamp(job.Amount - job.TakenLoad, 1, DroneRules.Load) : DroneRules.Load;
        bool output = job.Order != UnitOrder.Haul && job.Source != 0;
        board.Take(output ? job.Source : job.Target, job.Tag, d.Plan);
        job.Taken++;
        job.TakenLoad += d.Plan;
        if (job.Order == UnitOrder.Haul)
        {
            (d.Pile, d.Source) = (true, job.Target);
            Fly(d, DronePhase.Fetch, job.X, job.Z, 0.9f);
            p.Dirty |= 1u << slot;
            return;
        }
        (d.Source, d.Target) = output ? (job.Source, 0) : (source, job.Target);
        FlyTo(p, d, slot, DronePhase.Fetch, d.Source != 0 ? _host.Buildings.Get(d.Source) : StoreInRange(board.Team, b, job.X, job.Z, out _));
    }
}
