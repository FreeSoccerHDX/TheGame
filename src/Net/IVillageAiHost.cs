using System.Collections.Generic;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

/// <summary>0.50: everything the AI villages need from the game (GameAuthority.VillageAiHost50.cs gives it to them).</summary>
internal interface IVillageAiHost
{
    TeamStore Teams { get; }
    BuildingStore Buildings { get; }
    UnitStore Units { get; }
    /// <summary>World time (s).</summary>
    double Now { get; }
    TechTeamData TechOf(int team);

    // Players
    /// <summary>The team of every connected player (one entry per player).</summary>
    IEnumerable<int> OnlineTeams { get; }
    bool PlayerNear(double x, double z, double radius);
    /// <summary>Where a player's hero is; null = no such player.</summary>
    (double X, double Z)? PlayerAt(int netId);
    int TeamOf(int netId);
    /// <summary>The player may manage its own clan; with <paramref name="refusedFor"/> it is told when not.</summary>
    bool MayManage(int netId, string refusedFor = null);

    // Messages
    /// <summary>A notice to a player (0 = everybody).</summary>
    void Notice(int netId, string text);
    void ClanNotice(int team, string text, bool warning = true, string topic = null);
    void Refuse(int netId, string text, string log);
    /// <summary>Sends the teams with the AI states to everybody.</summary>
    void PublishTeams(string log);
    /// <summary>An attack was announced: the raid banner of the clan.</summary>
    void AttackAnnounced();

    // The village
    /// <summary>A command of the village as if a player gave it standing at (x, z).</summary>
    void Order(int team, double x, double z, GameCommand command);
    bool Unlocked(int team, BuildingDef def);
    bool CanPlace(BuildingDef def, int x, int z);
    int Soldiers(int team);
    /// <summary>Workers and soldiers.</summary>
    int Population(int team);
    int PopulationCap(int team);

    // Goods of the village stock
    int Stock(int team, string item);
    int Free(int team, string item);
    /// <summary>Goods from nowhere (catch-up supply); false = the game has no village stock.</summary>
    bool Supply(int team, IReadOnlyCollection<(string Item, int N)> goods);
    /// <summary><paramref name="from"/> gives goods to <paramref name="to"/>, who may give others back.</summary>
    void Exchange(int from, int to, string item, int count, string backItem = null, int backCount = 0);
}
