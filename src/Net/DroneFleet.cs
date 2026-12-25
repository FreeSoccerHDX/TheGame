using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// The drones of all clans (0.46; a class of its own since 0.50). Rules and the record of a drone: src/Game/Drones46.cs.
// What it needs from the game goes through IDroneHost and nothing else; the game asks it for: Tick, WantsPower, TakeOn, Serve, Bringing, Counts.
//
// Every tick only adds to the seconds of the flights; something happens when one ends (Arrive). Once a second each port
// with drones at home looks at the job board of its clan (BoardOf, the one of the workers): what a drone takes is entered
// there (JobBoard.Take; TakeOn for a fresh board), so carriers leave it alone and the other way round (DroneFleet.Jobs.cs).
// No load is ever lost: goods are either in a building, the village stock, a pile, the hands of a drone (Drone.Count) or
// a parcel in a port (Building.Parcels); both are saved with the port. Without power drones fly home and keep their load;
// a port that is gone leaves everything as a pile. A port far from every player is stepped once a second.
public sealed partial class DroneFleet
{
    sealed class Port
    {
        public long Id;
        public double X, Z;
        /// <summary>Seconds collected for the next step of a far port.</summary>
        public double Acc;
        public bool Far;
        /// <summary>JobTime when it last had something to do (power wish).</summary>
        public double BusyAt = double.NegativeInfinity;
        /// <summary>Drones changed since the last DronesEvent (bit per pad), and parcels.</summary>
        public uint Dirty;
        public bool ParcelsDirty;
        /// <summary>Seconds until it looks for jobs again; the ports take turns, so many do not do it in the same tick.</summary>
        public double ScanIn;
    }

    readonly Dictionary<long, Port> _ports = new();
    readonly List<Port> _portList = new();
    readonly Dictionary<int, List<(long Id, Footprint Foot)>> _stores = new();
    readonly Dictionary<long, int> _sites = new();
    BuildingStore _store;
    bool _portsDirty = true;
    double _listsIn, _sendIn, _nearIn;

    /// <summary>A drone took goods somewhere (true) or brought them (false): port, building id (0 = village stock, negative = pile), item, count (tests, logs).</summary>
    public event Action<Building, long, string, int, bool> Carried;
    /// <summary>A drone worked on a site or damaged building: port, building, finished (tests, logs).</summary>
    public event Action<Building, Building, bool> Built;

    readonly IDroneHost _host;

    internal DroneFleet(IDroneHost host) => _host = host;

    /// <summary>The port wants power: it had something to do lately or a drone is out.</summary>
    internal bool WantsPower(Building b) =>
        _ports.TryGetValue(b.Id, out var p) && _host.JobTime - p.BusyAt <= DroneRules.WishSeconds || b.Drones?.Exists(d => d.Phase != DronePhase.Docked) == true;

    /// <summary>The port works as a building (finished, not wrecked, not being torn down); power is asked separately.</summary>
    static bool PortStands(Building b) => b != null && b.Construction == null && !DefenseRules.Wrecked(b) && !DemolishRules.Running(b);

    // ---------------------------------------------------------------- tick

    internal void Tick(double dt)
    {
        RefreshPorts();
        if (_portList.Count == 0) return;
        _host.KeepJobTime(dt);
        _nearIn -= dt;
        bool classify = _nearIn <= 0;
        if (classify) _nearIn = BuildingLod.ClassifyInterval;
        foreach (var p in _portList)
        {
            if (classify) p.Far = _host.FarFromPlayers(p.X, p.Z, p.Far ? BuildingLod.ActiveRadius : BuildingLod.CoarseRadius);
            p.Acc += dt;
            if (p.Far && p.Acc < DroneRules.FarSeconds) continue;
            double step = p.Acc;
            p.Acc = 0;
            if (_host.Buildings.Get(p.Id) is { } b) StepPort(p, b, step);
        }
        Scan(dt);
        _sendIn += dt;
        if (_sendIn >= DroneRules.SendSeconds)
        {
            _sendIn = 0;
            Send();
        }
    }

    void OnPortAdded(Building b)
    {
        if (DroneRules.IsPort(b)) _portsDirty = true;
    }

    void RefreshPorts()
    {
        if (!ReferenceEquals(_store, _host.Buildings))
        {
            if (_store != null)
            {
                _store.Added -= OnPortAdded;
                _store.Removed -= OnPortRemoved;
            }
            _store = _host.Buildings;
            _host.Buildings.Added += OnPortAdded;
            _host.Buildings.Removed += OnPortRemoved;
            _ports.Clear();
            _portsDirty = true;
        }
        if (!_portsDirty) return;
        _portsDirty = false;
        _portList.Clear();
        foreach (var b in _host.Buildings.All)
        {
            if (!DroneRules.IsPort(b)) continue;
            if (!_ports.TryGetValue(b.Id, out var p))
            {
                var f = b.GetFootprint();
                _ports[b.Id] = p = new Port { Id = b.Id, X = f.CenterX, Z = f.CenterZ, ScanIn = _ports.Count % 10 * 0.1 * DroneRules.ScanSeconds };
            }
            _portList.Add(p);
        }
        _portList.Sort((a, b) => a.Id.CompareTo(b.Id));
    }

    /// <summary>The port is gone (torn down, destroyed): what its drones and it held lies there as a pile.</summary>
    void OnPortRemoved(Building b)
    {
        if (!DroneRules.IsPort(b)) return;
        _portsDirty = true;
        _ports.Remove(b.Id);
        var goods = new List<ItemStack>();
        foreach (var d in b.Drones ?? new List<Drone>())
            if (d.Loaded) goods.Add(new ItemStack(d.Item, d.Count));
        foreach (var parcel in b.Parcels ?? new List<DroneParcel>())
            if (parcel.Count > 0) goods.Add(new ItemStack(parcel.Item, parcel.Count));
        b.Drones = null;
        b.Parcels = null;
        if (goods.Count == 0) return;
        var f = b.GetFootprint();
        _host.DropPile(f.CenterX, f.Z1 + 1, goods);
    }

    void StepPort(Port p, Building b, double dt)
    {
        if (b.Construction != null) return;
        int want = DroneRules.Drones(b);
        b.Drones ??= new List<Drone>();
        while (b.Drones.Count < want)
        {
            var (x, z) = DroneRules.Pad(b, b.GetFootprint(), b.Drones.Count);
            b.Drones.Add(new Drone { X1 = x, Z1 = z, H1 = DroneRules.PadHeight });
            p.Dirty |= 1u << (b.Drones.Count - 1);
        }
        bool works = PortStands(b) && _host.HasPower(b);
        for (int i = 0; i < b.Drones.Count; i++)
        {
            var d = b.Drones[i];
            if (d.Phase == DronePhase.Docked) continue;
            if (!works && d.Phase != DronePhase.Home) GoHome(p, b, i); // no power: they land with what they have
            d.T += (float)dt;
            for (int guard = 0; guard < 4 && d.Flying && d.T >= d.Time; guard++)
            {
                float rest = d.T - d.Time;
                d.T = d.Time;
                Arrive(p, b, i);
                d.T = d.Phase == DronePhase.Docked ? 0 : d.T + rest;
            }
            if (d.Phase == DronePhase.Build) BuildStep(p, b, i);
        }
    }

    // ---------------------------------------------------------------- flights

    /// <summary>Starts a flight from where the drone is to (x, z).</summary>
    static void Fly(Drone d, DronePhase phase, double x, double z, float height)
    {
        var (way, up) = DroneRules.Place(d, d.T);
        (d.X0, d.Z0, d.H0) = (d.X0 + (d.X1 - d.X0) * way, d.Z0 + (d.Z1 - d.Z0) * way, DroneRules.HeightAt(d, way, up));
        (d.X1, d.Z1, d.H1) = (x, z, height);
        (d.Phase, d.T) = (phase, 0);
        d.Time = DroneRules.FlightSeconds(Dist(d.X0, d.Z0, x, z), phase is DronePhase.Fetch or DronePhase.Bring);
    }

    void FlyTo(Port p, Drone d, int slot, DronePhase phase, Building b)
    {
        var def = BuildingDatabase.Get(b.Def);
        var f = b.GetFootprint(def);
        Fly(d, phase, f.CenterX, f.CenterZ, HoverHeight(b, def));
        p.Dirty |= 1u << slot;
    }

    static float HoverHeight(Building b, BuildingDef def) =>
        DroneRules.IsPort(def) ? 2.4f : (float)Math.Clamp((def?.Height ?? 2) * (b.Construction != null ? 0.7 : 1) + 0.8, 1.2, 14);

    void GoHome(Port p, Building b, int slot)
    {
        var d = b.Drones[slot];
        if (!d.Loaded) ClearTask(d);
        else if (d.Phase == DronePhase.Relay) d.Target = d.Final; // who gets it stays; the way is looked for again
        d.Final = 0;
        var (x, z) = DroneRules.Pad(b, b.GetFootprint(), slot);
        Fly(d, DronePhase.Home, x, z, DroneRules.PadHeight);
        p.Dirty |= 1u << slot;
    }

    static void ClearTask(Drone d) =>
        (d.Item, d.Count, d.Plan, d.Source, d.Pile, d.Up, d.Target, d.Final) = (null, 0, 0, 0, false, false, 0, 0);

    /// <summary>The end of a flight.</summary>
    void Arrive(Port p, Building b, int slot)
    {
        var d = b.Drones[slot];
        int team = VillageRules.TeamOf(b);
        switch (d.Phase)
        {
            case DronePhase.Home:
            case DronePhase.ToSite:
                d.Phase = d.Phase == DronePhase.Home ? DronePhase.Docked : DronePhase.Build;
                (d.T, d.Time) = (0, 0);
                (d.X0, d.Z0, d.H0) = (d.X1, d.Z1, d.H1);
                p.Dirty |= 1u << slot;
                return;
            case DronePhase.Fetch:
                int got = TakeGoods(d, team);
                if (got > 0)
                {
                    Carried?.Invoke(b, d.Pile ? -d.Source : d.Source, d.Item, got, true);
                    (d.Count, d.Plan, d.Source, d.Pile) = (got, 0, 0, false);
                    if (SetOff(p, b, slot)) return;
                }
                break;
            case DronePhase.Bring:
                Deliver(b, d, team);
                if (d.Loaded && SetOff(p, b, slot)) return; // the building was full: the rest goes to a store
                break;
            case DronePhase.Relay:
                var next = _host.Buildings.Get(d.Target);
                if (DroneRules.IsPort(next) && PortStands(next) && VillageRules.TeamOf(next) == team)
                {
                    AddParcel(next, d.Item, d.Count, d.Final);
                    ClearTask(d);
                    break;
                }
                (d.Target, d.Final) = (d.Final, 0);
                d.Phase = DronePhase.Bring;
                if (SetOff(p, b, slot)) return;
                break;
        }
        GoHome(p, b, slot);
    }

    void AddParcel(Building port, string item, int count, long target)
    {
        var same = (port.Parcels ??= new List<DroneParcel>()).FirstOrDefault(x => x.Item == item && x.Target == target);
        if (same != null) same.Count += count;
        else port.Parcels.Add(new DroneParcel { Item = item, Count = count, Target = target });
        if (_ports.TryGetValue(port.Id, out var p)) p.ParcelsDirty = true;
    }

    /// <summary>The goods at the end of a fetch flight; returns how many it got (the rules of CarryStep).</summary>
    int TakeGoods(Drone d, int team)
    {
        int want = d.Plan;
        var dst = d.Target != 0 ? _host.Buildings.Get(d.Target) : null;
        if (d.Target != 0)
        {
            if (dst == null || VillageRules.TeamOf(dst) != team || dst.Construction != null) return 0;
            if (d.Up) return _host.TakeUpgradeMaterial(dst, d.Item, want);
            want = Math.Min(want, _host.InputNeed(dst, d.Item));
        }
        if (want <= 0) return 0;
        if (d.Pile) return _host.TakeFromPile(d.Source, d.Item, want);
        if (d.Source != 0)
        {
            var src = _host.Buildings.Get(d.Source);
            if (src == null || src.Construction != null || VillageRules.TeamOf(src) != team) return 0;
            return _host.TakeFromBuilding(src, d.Item, want);
        }
        return dst == null ? 0 : _host.TakeFromStock(team, dst, d.Item, want);
    }

    /// <summary>At the goal: into the building or the village stock; a rest stays with the drone and goes to a store.</summary>
    void Deliver(Building port, Drone d, int team)
    {
        int put = 0;
        if (d.Target != 0)
        {
            var dst = _host.Buildings.Get(d.Target);
            if (dst != null && dst.Construction == null && VillageRules.TeamOf(dst) == team)
            {
                put = _host.Give(dst, d.Item, d.Count);
                if (put > 0) Carried?.Invoke(port, dst.Id, d.Item, put, false);
            }
            (d.Target, d.Up) = (0, false);
        }
        else if (_stores.TryGetValue(team, out var stores) && stores.Exists(s => s.Foot.DistanceTo(d.X1, d.Z1) < 0.1 && _host.Buildings.Get(s.Id) is { } at && VillageRules.TeamOf(at) == team))
        {
            put = Math.Clamp(_host.Deposit(team, d.Item, d.Count), 0, d.Count);
            if (put > 0) Carried?.Invoke(port, 0, d.Item, put, false);
        }
        d.Count -= put;
        if (d.Count <= 0) ClearTask(d);
    }

    /// <summary>A loaded drone starts towards the receiver of its load or a store; false = nobody can take it now.</summary>
    bool SetOff(Port p, Building b, int slot)
    {
        var d = b.Drones[slot];
        int team = VillageRules.TeamOf(b);
        if (!d.Loaded) return false;
        var receiver = d.Target != 0 ? _host.Buildings.Get(d.Target) : null;
        if (receiver != null && (VillageRules.TeamOf(receiver) != team || receiver.Construction != null || !_host.Wants(receiver, d.Item))) receiver = null;
        var (x, z) = DroneRules.At(d, d.T);
        bool net = HasNet(team);
        Building goal = null, relay = null;
        if (receiver != null && !WayFor(b, team, net, receiver, x, z, out goal, out relay, out _)) receiver = null;
        if (receiver == null)
        {
            (d.Target, d.Up) = (0, false);
            if (_host.Free(team, d.Item, fresh: true) <= 0 || !WayFor(b, team, net, null, x, z, out goal, out relay, out _)) return false;
        }
        d.Final = relay != null ? receiver?.Id ?? 0 : 0;
        d.Target = relay?.Id ?? receiver?.Id ?? 0;
        FlyTo(p, d, slot, relay != null ? DronePhase.Relay : DronePhase.Bring, relay ?? goal);
        return true;
    }

    // ---------------------------------------------------------------- building

    void BuildStep(Port p, Building b, int slot)
    {
        var d = b.Drones[slot];
        int team = VillageRules.TeamOf(b);
        bool goes = MayBuild(team) && _host.Buildings.Get(d.Target) is { } s && VillageRules.TeamOf(s) == team && _host.CanBuild(s);
        while (goes && d.T >= 1)
        {
            d.T -= 1;
            var site = _host.Buildings.Get(d.Target);
            const double work = UnitRules.BuildWorkPerSecond * DroneRules.BuildShare;
            bool done = _host.Work(site, work);
            Built?.Invoke(b, site, done);
            goes = !done && _host.Buildings.Get(d.Target) is { } now && _host.CanBuild(now);
        }
        if (!goes) GoHome(p, b, slot);
    }

    // ---------------------------------------------------------------- network

    /// <summary>The drones that started something new since the last call go to the players; in between every client counts the seconds itself.</summary>
    void Send()
    {
        foreach (var p in _portList)
        {
            if (p.Dirty == 0 && !p.ParcelsDirty || _host.Buildings.Get(p.Id) is not { Drones: not null } b) continue;
            var changed = new Dictionary<int, Drone>();
            bool far = false;
            for (int i = 0; i < b.Drones.Count; i++)
                if ((p.Dirty & 1u << i) != 0)
                {
                    var d = b.Drones[i].Clone();
                    changed[i] = d;
                    far |= d.Phase == DronePhase.Relay || d.Flying && Dist(d.X0, d.Z0, p.X, p.Z) > NetInterest.RegionSize; // it flies through the areas of other players
                }
            (p.Dirty, p.ParcelsDirty) = (0, false);
            _host.Broadcast(new DronesEvent(b.Id, changed, b.Parcels?.Select(x => x.Clone()).ToList(), far));
        }
    }

    /// <summary>Ports, drones and drones in the air of a team (0 = all; tests, statistics).</summary>
    public (int Ports, int Drones, int Flying) Counts(int team = 0)
    {
        int ports = 0, drones = 0, flying = 0;
        foreach (var p in _portList)
        {
            if (_host.Buildings.Get(p.Id) is not { } b || team != 0 && VillageRules.TeamOf(b) != team) continue;
            ports++;
            foreach (var d in b.Drones ?? new List<Drone>())
            {
                drones++;
                if (d.Phase != DronePhase.Docked) flying++;
            }
        }
        return (ports, drones, flying);
    }
}
