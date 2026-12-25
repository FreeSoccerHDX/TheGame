using System;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

/// <summary>0.50: everything the fishers' boats need from the game besides the boats themselves (GameAuthority.Fishing.cs gives it to them).</summary>
internal interface IFishingHost
{
    BuildingStore Buildings { get; }
    UnitStore Units { get; }
    /// <summary>Height of the ground, null = no world yet.</summary>
    Func<double, double, float> GroundAt { get; }
    /// <summary>The clock of the job boards (s).</summary>
    double JobTime { get; }
    /// <summary>The clock of the world (s), saved with it.</summary>
    double Now { get; }
    long SimTick { get; }

    /// <summary>He counts as working although he is not at the hut.</summary>
    void AtWork(Unit u);
    /// <summary>He is so hungry that he works slowly.</summary>
    bool IsHungry(Unit u);
    /// <summary>Seconds without a meal: he gets hungrier and eats what he has with him.</summary>
    void GetHungrier(Unit u, double seconds);
    /// <summary>The players are told about the unit.</summary>
    void Changed(Unit u);
    void Changed(Building b);

    /// <summary>Fish into the hut; returns how many fitted.</summary>
    int StoreCatch(Building hut, int count);
    /// <summary>Fish into the village stock; returns how many fitted.</summary>
    int StoreInVillage(int team, int count);
}
