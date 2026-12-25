using System.Collections.Generic;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.50: chat, commands and rights are a class of their own (ChatDesk); this is the only place where they and the rest of the rules meet.
public sealed partial class GameAuthority
{
    ChatDesk _chat;
    public ChatDesk Chat => _chat ??= new ChatDesk(new ChatHost(this));

    // Many parts of the rules name players in their messages.
    string NameOfNet(int netId) => Chat.NameOfNet(netId);

    sealed class ChatHost : IChatHost
    {
        readonly GameAuthority _a;
        public ChatHost(GameAuthority a) => _a = a;

        public IReadOnlyCollection<int> NetIds => _a._players.Keys;
        public string PlayerId(int netId) => _a._buildOwnerIds.GetValueOrDefault(netId, null);
        public int TeamOf(int netId) => _a.TeamOf(netId);
        public void Send(int netId, GameEvent e) => _a.Sink?.Send(netId, e);
        public void Broadcast(GameEvent e) => _a.Sink?.Broadcast(e);
        public WorldClock Clock => _a.Clock;
        public void BroadcastClock() => _a.BroadcastClock();
        public bool HasVillage => _a.Village != null;
        public int AddToStock(int team, string item, int count) => _a.AddAndSync(team, item, count);
        public IEnumerable<CommandSpec> MoreCommands => new[] { _a.WaypointChatCommand() }; // 0.32 "/waypoint" (GameAuthority.Waypoints.cs)
    }
}
