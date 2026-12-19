using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.46 (package E) drones, authority side (rules and the record of a drone: src/Game/Drones46.cs).
//
// Every tick only adds to the seconds of the flights; something happens when one ends (Arrive). Once a second each port
// with drones at home looks at the job board of its clan (BoardOf, the one of the workers): what a drone takes is entered
// there (Take; TakeDrones for a fresh board), so carriers leave it alone and the other way round (GameAuthority.DroneJobs46.cs).
// No load is ever lost: goods are either in a building, the village stock, a pile, the hands of a drone (Drone.Count) or
// a parcel in a port (Building.Parcels); both are saved with the port. Without power drones fly home and keep their load;
// a port that is gone leaves everything as a pile. A port far from every player is stepped once a second.
public sealed partial class GameAuthority
{
    sealed class DronePort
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

    readonly Dictionary<long, DronePort> _dronePorts = new();
    readonly List<DronePort> _portList = new();
    readonly Dictionary<int, List<(long Id, Footprint Foot)>> _droneStores = new();
    readonly Dictionary<long, int> _droneSites = new();
    BuildingStore _droneStore;
    bool _portsDirty = true;
    double _droneLists, _droneSend, _droneNear;

    /// <summary>A drone took goods somewhere (true) or brought them (false): port, building id (0 = village stock, negative = pile), item, count (tests, logs).</summary>
    public event Action<Building, long, string, int, bool> DroneCarried;
    /// <summary>A drone worked on a site or damaged building: port, building, finished (tests, logs).</summary>
    public event Action<Building, Building, bool> DroneBuilt;

    void RegisterDrones46() => RegisterPowerWish(DroneRules.Port, (a, b) =>
        a._dronePorts.TryGetValue(b.Id, out var p) && a.JobTime - p.BusyAt <= DroneRules.WishSeconds || b.Drones?.Exists(d => d.Phase != DronePhase.Docked) == true);

    /// <summary>The port works as a building (finished, not wrecked, not being torn down); power is asked separately.</summary>
    static bool PortStands(Building b) => b != null && b.Construction == null && !DefenseRules.Wrecked(b) && !DemolishRules.Running(b);

    // ---------------------------------------------------------------- tick

    void TickDrones46(double dt)
    {
        if (Buildings == null || Village == null) return;
        RefreshDronePorts();
        if (_portList.Count == 0) return;
        if (Units.Count == 0) JobTime += dt; // without workers nobody counts it (TickUnits), and the job board would never be renewed
        _droneNear -= dt;
        bool classify = _droneNear <= 0;
        if (classify) _droneNear = BuildingLod.ClassifyInterval;
        foreach (var p in _portList)
        {
            if (classify) p.Far = FarSimEnabled && !NearAnyPlayer(p.X, p.Z, p.Far ? BuildingLod.ActiveRadius : BuildingLod.CoarseRadius);
            p.Acc += dt;
            if (p.Far && p.Acc < DroneRules.FarSeconds) continue;
            double step = p.Acc;
            p.Acc = 0;
            if (Buildings.Get(p.Id) is { } b) StepPort(p, b, step);
        }
        ScanDrones(dt);
        _droneSend += dt;
        if (_droneSend >= DroneRules.SendSeconds)
        {
            _droneSend = 0;
            SendDrones();
        }
    }

    void OnDronePortAdded(Building b)
    {
        if (DroneRules.IsPort(b)) _portsDirty = true;
    }

    void RefreshDronePorts()
    {
        if (!ReferenceEquals(_droneStore, Buildings))
        {
            if (_droneStore != null)
            {
                _droneStore.Added -= OnDronePortAdded;
                _droneStore.Removed -= OnDronePortRemoved;
            }
            _droneStore = Buildings;
            Buildings.Added += OnDronePortAdded;
            Buildings.Removed += OnDronePortRemoved;
            _dronePorts.Clear();
            _portsDirty = true;
        }
        if (!_portsDirty) return;
        _portsDirty = false;
        _portList.Clear();
        foreach (var b in Buildings.All)
        {
            if (!DroneRules.IsPort(b)) continue;
            if (!_dronePorts.TryGetValue(b.Id, out var p))
            {
                var f = b.GetFootprint();
                _dronePorts[b.Id] = p = new DronePort { Id = b.Id, X = f.CenterX, Z = f.CenterZ, ScanIn = _dronePorts.Count % 10 * 0.1 * DroneRules.ScanSeconds };
            }
            _portList.Add(p);
        }
        _portList.Sort((a, b) => a.Id.CompareTo(b.Id));
    }

    /// <summary>The port is gone (torn down, destroyed): what its drones and it held lies there as a pile.</summary>
    void OnDronePortRemoved(Building b)
    {
        if (!DroneRules.IsPort(b)) return;
        _portsDirty = true;
        _dronePorts.Remove(b.Id);
        var goods = new List<ItemStack>();
        foreach (var d in b.Drones ?? new List<Drone>())
            if (d.Loaded) goods.Add(new ItemStack(d.Item, d.Count));
        foreach (var parcel in b.Parcels ?? new List<DroneParcel>())
            if (parcel.Count > 0) goods.Add(new ItemStack(parcel.Item, parcel.Count));
        b.Drones = null;
        b.Parcels = null;
        if (goods.Count == 0 || Piles == null) return;
        var f = b.GetFootprint();
        DropGoods(f.CenterX, f.Z1 + 1, goods);
    }

    void StepPort(DronePort p, Building b, double dt)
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
        bool works = PortStands(b) && HasRequiredPower(b);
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
            if (d.Phase == DronePhase.Build) DroneBuildStep(p, b, i);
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

    void FlyTo(DronePort p, Drone d, int slot, DronePhase phase, Building b)
    {
        var def = BuildingDatabase.Get(b.Def);
        var f = b.GetFootprint(def);
        Fly(d, phase, f.CenterX, f.CenterZ, HoverHeight(b, def));
        p.Dirty |= 1u << slot;
    }

    static float HoverHeight(Building b, BuildingDef def) =>
        DroneRules.IsPort(def) ? 2.4f : (float)Math.Clamp((def?.Height ?? 2) * (b.Construction != null ? 0.7 : 1) + 0.8, 1.2, 14);

    void GoHome(DronePort p, Building b, int slot)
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
    void Arrive(DronePort p, Building b, int slot)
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
                int got = DroneTake(d, team);
                if (got > 0)
                {
                    DroneCarried?.Invoke(b, d.Pile ? -d.Source : d.Source, d.Item, got, true);
                    (d.Count, d.Plan, d.Source, d.Pile) = (got, 0, 0, false);
                    if (SetOff(p, b, slot)) return;
                }
                break;
            case DronePhase.Bring:
                DroneDeliver(b, d, team);
                if (d.Loaded && SetOff(p, b, slot)) return; // the building was full: the rest goes to a store
                break;
            case DronePhase.Relay:
                var next = Buildings.Get(d.Target);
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
        if (_dronePorts.TryGetValue(port.Id, out var p)) p.ParcelsDirty = true;
    }

    /// <summary>The goods at the end of a fetch flight; returns how many it got (the rules of CarryStep).</summary>
    int DroneTake(Drone d, int team)
    {
        int want = d.Plan;
        var dst = d.Target != 0 ? Buildings.Get(d.Target) : null;
        if (d.Target != 0)
        {
            if (dst == null || VillageRules.TeamOf(dst) != team || dst.Construction != null) return 0;
            if (d.Up) return UpgradeFetch(dst, d.Item) ? TakeUpgradeMaterial(dst, d.Item, want) : 0;
            want = Math.Min(want, InputNeed(dst, d.Item));
        }
        if (want <= 0) return 0;
        if (d.Pile) return Piles.Get(d.Source) is { } pile ? RemoveFromPile(pile, d.Item, want) : 0;
        if (d.Source != 0)
        {
            var src = Buildings.Get(d.Source);
            if (src == null || src.Construction != null || VillageRules.TeamOf(src) != team) return 0;
            return ExtractFrom(src, it => it == d.Item, want).Count;
        }
        if (dst == null || StorageKey(d.Item).Key != d.Item) return 0;
        want = Math.Min(want, StockFor(dst, d.Item));
        int got = want > 0 ? Village.Take(team, d.Item, want) : 0;
        if (got > 0) SyncVillage(team, d.Item);
        return got;
    }

    /// <summary>Takes items out of a pile (gone when empty); returns how many (also TakeFromPile of the workers).</summary>
    int RemoveFromPile(ItemPile pile, string item, int max)
    {
        var entry = pile.Items?.FirstOrDefault(e => e != null && e.Count > 0 && e.Item == item);
        int n = entry == null ? 0 : Math.Min(entry.Count, max);
        if (n <= 0) return 0;
        var rest = pile.Clone();
        rest.Items = pile.Items.Where(e => e != null).Select(e => new SlotData { Slot = e.Slot, Item = e.Item, Count = e.Count, Wear = e.Wear }).ToList();
        rest.Items.First(e => e.Item == item && e.Count > 0).Count -= n;
        rest.Items.RemoveAll(e => e.Count <= 0);
        if (rest.Items.Count == 0)
        {
            Piles.Remove(pile.Id);
            Sink?.Broadcast(new PileRemovedEvent(pile.Id));
        }
        else if (Piles.Upsert(rest) is { } stored) Sink?.Broadcast(new PileUpsertEvent(stored.Clone(), 0));
        return n;
    }

    /// <summary>At the goal: into the building or the village stock; a rest stays with the drone and goes to a store.</summary>
    void DroneDeliver(Building port, Drone d, int team)
    {
        int put = 0;
        if (d.Target != 0)
        {
            var dst = Buildings.Get(d.Target);
            if (dst != null && dst.Construction == null && VillageRules.TeamOf(dst) == team)
            {
                put = DeliverUpgradeMaterial(dst, d.Item, d.Count);
                if (put < d.Count) put += InsertInto(dst, d.Item, d.Count - put);
                if (put > 0) DroneCarried?.Invoke(port, dst.Id, d.Item, put, false);
            }
            (d.Target, d.Up) = (0, false);
        }
        else if (_droneStores.TryGetValue(team, out var stores) && stores.Exists(s => s.Foot.DistanceTo(d.X1, d.Z1) < 0.1 && Buildings.Get(s.Id) is { } at && VillageRules.TeamOf(at) == team))
        {
            put = Math.Clamp(Deposit(team, d.Item, d.Count), 0, d.Count);
            if (put > 0) DroneCarried?.Invoke(port, 0, d.Item, put, false);
        }
        d.Count -= put;
        if (d.Count <= 0) ClearTask(d);
    }

    /// <summary>A loaded drone starts towards the receiver of its load or a store; false = nobody can take it now.</summary>
    bool SetOff(DronePort p, Building b, int slot)
    {
        var d = b.Drones[slot];
        int team = VillageRules.TeamOf(b);
        if (!d.Loaded) return false;
        var receiver = d.Target != 0 ? Buildings.Get(d.Target) : null;
        if (receiver != null && (VillageRules.TeamOf(receiver) != team || receiver.Construction != null || !WantsLoad(receiver, d.Item))) receiver = null;
        var (x, z) = DroneRules.At(d, d.T);
        bool net = DronesNet(team);
        Building goal = null, relay = null;
        if (receiver != null && !WayFor(b, team, net, receiver, x, z, out goal, out relay, out _)) receiver = null;
        if (receiver == null)
        {
            (d.Target, d.Up) = (0, false);
            if (FreeOf(team, d.Item, fresh: true) <= 0 || !WayFor(b, team, net, null, x, z, out goal, out relay, out _)) return false;
        }
        d.Final = relay != null ? receiver?.Id ?? 0 : 0;
        d.Target = relay?.Id ?? receiver?.Id ?? 0;
        FlyTo(p, d, slot, relay != null ? DronePhase.Relay : DronePhase.Bring, relay ?? goal);
        return true;
    }

    bool WantsLoad(Building b, string item) => UpgradeRunning(b) && UpgradeSupplyRules.InTransit(b, item) > 0 || InputNeed(b, item) > 0;

    // ---------------------------------------------------------------- building

    void DroneBuildStep(DronePort p, Building b, int slot)
    {
        var d = b.Drones[slot];
        int team = VillageRules.TeamOf(b);
        bool goes = DronesBuild(team) && Buildings.Get(d.Target) is { } s && VillageRules.TeamOf(s) == team && DroneSite(s);
        while (goes && d.T >= 1)
        {
            d.T -= 1;
            var site = Buildings.Get(d.Target);
            const double work = UnitRules.BuildWorkPerSecond * DroneRules.BuildShare;
            bool done = SiteCheck(site) ? BuildWork(site.Id, work) : UpgradeFirst(site) ? AddUpgradeWork(site, work) : RepairWork(site, work) != 0;
            DroneBuilt?.Invoke(b, site, done);
            goes = !done && Buildings.Get(d.Target) is { } now && DroneSite(now);
        }
        if (!goes) GoHome(p, b, slot);
    }

    /// <summary>Drones build here: a site, an upgrade with its material there, or a repair (no tear-down).</summary>
    bool DroneSite(Building b) => SiteCheck(b) || b.Construction == null && !DemolishRules.Running(b) && (RepairJobOpen(b) || UpgradeJobOpen(b));

    // ---------------------------------------------------------------- network

    /// <summary>The drones that started something new since the last call go to the players; in between every client counts the seconds itself.</summary>
    void SendDrones()
    {
        foreach (var p in _portList)
        {
            if (p.Dirty == 0 && !p.ParcelsDirty || Buildings.Get(p.Id) is not { Drones: not null } b) continue;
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
            Sink?.Broadcast(new DronesEvent(b.Id, changed, b.Parcels?.Select(x => x.Clone()).ToList(), far));
        }
    }

    /// <summary>Ports, drones and drones in the air of a team (0 = all; tests, statistics).</summary>
    public (int Ports, int Drones, int Flying) DroneCounts(int team = 0)
    {
        int ports = 0, drones = 0, flying = 0;
        foreach (var p in _portList)
        {
            if (Buildings.Get(p.Id) is not { } b || team != 0 && VillageRules.TeamOf(b) != team) continue;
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
