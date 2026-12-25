using System.Collections.Generic;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

/// <summary>0.50: everything the boats need from the game (GameAuthority.BoatHost50.cs gives it to them).</summary>
internal interface IBoatHost
{
    /// <summary>Piers and water wheels among them are in the way of boats.</summary>
    BuildingStore Buildings { get; }
    /// <summary>Height of the sea floor, without piers.</summary>
    float Bottom(double x, double z);
    bool InCave(double x, double z);

    /// <summary>A hero or his camera point is within the radius.</summary>
    bool NearAnyPlayer(double x, double z, double radius);
    /// <summary>The connected players who are told about boats (not the host, whose view reads the store).</summary>
    IEnumerable<int> Watchers { get; }
    /// <summary>This player (hero or camera point) sees the place.</summary>
    bool Sees(int netId, double x, double z, double radius);
    int TeamOf(int netId);
    void Send(int netId, GameEvent e);
    /// <summary>Only for the host's own view, if it reads the store.</summary>
    void SendHostView(GameEvent e);
}
