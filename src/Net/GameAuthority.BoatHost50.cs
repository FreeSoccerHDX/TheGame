using System;
using System.Collections.Generic;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.50: the boats are a class of their own (BoatFleet); this is the only place where they and the rest of the rules meet.
// The short forms below are what orders, harbour, passengers, tour and tests use.
public sealed partial class GameAuthority
{
    BoatFleet _fleet;

    BoatFleet Fleet
    {
        get
        {
            if (_fleet != null) return _fleet;
            _fleet = new BoatFleet(new BoatHost(this));
            _fleet.CourseEnded += ShipCourseEnded; // GameAuthority.Ships.cs
            _fleet.BuildingGone += HarbourRemoved; // GameAuthority.Harbour.cs
            return _fleet;
        }
    }

    /// <summary>All boats (the session's store on a host; set by the owner of the world).</summary>
    public BoatStore Boats
    {
        get => Fleet.Boats;
        set
        {
            Fleet.Boats = value;
            ResetShipTrade(); // GameAuthority.ShipTrade.cs
        }
    }
    /// <summary>Area boats may sail in (world bounds without the edge; set by the owner of the world; null = unlimited).</summary>
    public (double MinX, double MinZ, double MaxX, double MaxZ)? WaterBounds { get => Fleet.Bounds; set => Fleet.Bounds = value; }
    /// <summary>Depths of the world's water with the buildings in it (piers, water wheels) as obstacles.</summary>
    public WaterMap Water => Fleet.Water;

    public event Action<Boat> BoatArrived { add => Fleet.Arrived += value; remove => Fleet.Arrived -= value; }
    public event Action<Boat> BoatRouteFailed { add => Fleet.RouteFailed += value; remove => Fleet.RouteFailed -= value; }

    public Boat SpawnBoat(string kind, int team, double x, double z, float heading = 0, long home = 0, int rowers = 0) => Fleet.Spawn(kind, team, x, z, heading, home, rowers);
    public bool RemoveBoat(long id, bool sunk = false)
    {
        ForgetShipTrade(id);
        return Fleet.Remove(id, sunk);
    }
    public bool SailTo(long id, double x, double z, int askedBy = 0) => Fleet.SailTo(id, x, z, askedBy);
    public void StopBoat(long id) => Fleet.Stop(id);
    void BoatChanged(Boat b) => Fleet.Changed(b);

    void TickBoats(double dt)
    {
        TickPiers(); // GameAuthority.Piers.cs
        TickSeats(); // GameAuthority.Ships.cs
        TickHarbours(dt); // GameAuthority.Harbour.cs
        if (!Fleet.Move(dt))
        {
            TickBoarders(); // their ship is gone
            return;
        }
        TickShips(dt); // boarding, heroes at the helm (GameAuthority.Ships.cs)
        TickTrades(dt); // 0.52 trade trips (GameAuthority.ShipTrade.cs)
        Fleet.Send(dt);
    }

    sealed class BoatHost : IBoatHost
    {
        readonly GameAuthority _a;
        public BoatHost(GameAuthority a) => _a = a;

        public BuildingStore Buildings => _a.Buildings;
        public float Bottom(double x, double z) => _a.BottomAt?.Invoke(x, z) ?? 1f;
        public bool InCave(double x, double z) => _a.InCaveSpace(x, z);
        public bool NearAnyPlayer(double x, double z, double radius) => _a.NearAnyPlayer(x, z, radius);

        public IEnumerable<int> Watchers
        {
            get
            {
                if (_a.Sink == null) yield break;
                foreach (int netId in _a._players.Keys)
                    if (_a.Watches(netId)) yield return netId;
            }
        }

        public bool Sees(int netId, double x, double z, double radius) => _a._players.TryGetValue(netId, out var p) && _a.PlayerSees(netId, p, x, z, radius);
        public int TeamOf(int netId) => _a.TeamOf(netId);
        public void Send(int netId, GameEvent e) => _a.Sink?.Send(netId, e);

        public void SendHostView(GameEvent e)
        {
            if (_a.HostSharesUnits && _a._players.ContainsKey(NetConst.HostNetId)) _a.Sink?.Send(NetConst.HostNetId, e);
        }
    }
}
