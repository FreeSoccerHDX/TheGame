using System.Collections.Generic;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

/// <summary>A hero as the portals see him.</summary>
internal readonly record struct PortalHero(double X, double Z, bool Swimming, bool Down);

/// <summary>0.50: everything the portals need from the game (GameAuthority.PortalHost50.cs gives it to them).</summary>
internal interface IPortalHost
{
    BuildingStore Buildings { get; }
    UnitStore Units { get; }
    IEnumerable<int> Heroes { get; }
    /// <summary>False: this hero is not in the game (any more).</summary>
    bool Hero(int netId, out PortalHero hero);

    void Send(int netId, GameEvent e);
    void Broadcast(GameEvent e);
    /// <summary>The Heimportal or the name of a portal changed.</summary>
    void Changed(Building portal, int byNet);

    double Modifier(int team, string key);
    bool MayUse(int netId, int team);

    /// <summary>What the team (and the backpack of its hero, 0 = none) lacks for the fee; "" = nothing.</summary>
    string Missing(int team, int netId, List<BuildCost> fee);
    /// <summary>Takes the whole fee, or nothing (false).</summary>
    bool Pay(int team, int netId, List<BuildCost> fee);

    /// <summary>The side (rotation) of the building people go in at.</summary>
    int DoorSide(Building b);
    /// <summary>Level with (levelX, levelZ), dry, and no tree, rock, building or mine wall within the radius.</summary>
    bool RoomFor(double x, double z, double radius, double levelX, double levelZ);
    (double X, double Z) FreeSpot(double x, double z);

    /// <summary>The hero stands somewhere else now: enemies lose him, everybody gets the trip, he the notice.</summary>
    void MoveHero(PortalTravelEvent trip, string notice);
    /// <summary>What this player gets to see changed (his journey looks ahead).</summary>
    void RefreshView(int netId);

    void WalkTo(Unit u, double x, double z);
    /// <summary>The unit appears at (x, z) with nothing to do.</summary>
    void MoveUnit(Unit u, double x, double z);
    void TripChanged(Unit u);
    /// <summary>A step of the walkers: afterwards one notice per team and reason tells of the units stopped in it.</summary>
    void BeginStep();
    void StopTrip(Unit u, string why);
    void EndStep();
}
