using System.Collections.Generic;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

/// <summary>0.50: everything chat, commands and rights need from the game (GameAuthority.ChatHost50.cs gives it to them).</summary>
internal interface IChatHost
{
    /// <summary>The connections of the players in the world.</summary>
    IReadOnlyCollection<int> NetIds { get; }
    /// <summary>The PlayerId of a connection (null = none).</summary>
    string PlayerId(int netId);
    int TeamOf(int netId);
    void Send(int netId, GameEvent e);
    void Broadcast(GameEvent e);

    WorldClock Clock { get; }
    /// <summary>Tells everybody the changed time or weather.</summary>
    void BroadcastClock();

    /// <summary>There is a village stock.</summary>
    bool HasVillage { get; }
    /// <summary>Returns how many fitted in; the players see the new stock.</summary>
    int AddToStock(int team, string item, int count);

    /// <summary>Commands of other parts of the game ("/waypoint").</summary>
    IEnumerable<CommandSpec> MoreCommands { get; }
}
