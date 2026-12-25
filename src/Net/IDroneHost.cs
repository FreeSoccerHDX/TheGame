using System.Collections.Generic;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

/// <summary>0.50: everything the drones need from the game (GameAuthority.DroneHost50.cs gives it to them).</summary>
internal interface IDroneHost
{
    BuildingStore Buildings { get; }
    /// <summary>The clock of the job boards (s).</summary>
    double JobTime { get; }
    /// <summary>Counts JobTime on when there are no workers who do it.</summary>
    void KeepJobTime(double dt);
    bool FarFromPlayers(double x, double z, double radius);
    void Broadcast(GameEvent e);

    bool HasPower(Building b);
    double Modifier(int team, string key);
    JobBoard BoardOf(int team);
    /// <summary>Workers and drones may put goods into the village stock here.</summary>
    bool IsStore(Building b);

    /// <summary>How many of an item the village stock still has room for.</summary>
    int Free(int team, string item, bool fresh);
    int InputNeed(Building b, string item);
    /// <summary>The building takes such a load now, as input or for its upgrade.</summary>
    bool Wants(Building b, string item);

    // Goods: each returns how many really changed hands.
    int TakeFromStock(int team, Building receiver, string item, int max);
    int TakeFromBuilding(Building b, string item, int max);
    int TakeFromPile(long pile, string item, int max);
    /// <summary>Material reserved for the upgrade of a building.</summary>
    int TakeUpgradeMaterial(Building b, string item, int max);
    /// <summary>Upgrade material first, the rest as input.</summary>
    int Give(Building b, string item, int count);
    int Deposit(int team, string item, int count);
    void DropPile(double x, double z, IReadOnlyCollection<ItemStack> goods);

    /// <summary>There is something to build, upgrade (with its material there) or repair.</summary>
    bool CanBuild(Building b);
    /// <summary>Seconds of work on it; true = finished (or, for a repair, something happened).</summary>
    bool Work(Building b, double seconds);
}
