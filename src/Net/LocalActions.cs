using System;

namespace ModularSandbox.Net;

/// <summary>
/// IGameActions of a player whose rules run in this process (single player, host): commands go
/// straight to the <see cref="GameAuthority"/>, events come back synchronously through
/// <see cref="Deliver"/>. Godot-free.
/// </summary>
public sealed class LocalActions : IGameActions
{
    readonly GameAuthority _authority;

    public LocalActions(GameAuthority authority, int netId = NetConst.HostNetId)
    {
        _authority = authority;
        LocalNetId = netId;
    }

    public int LocalNetId { get; }
    public bool IsAuthority => true;
    public event Action<GameEvent> EventReceived;

    public void Send(GameCommand command) => _authority.Handle(LocalNetId, command);

    /// <summary>Called by the event sink for events meant for this player (own and broadcast).</summary>
    public void Deliver(GameEvent e) => EventReceived?.Invoke(e);
}

/// <summary>Event sink of single player: everything goes to the one local player.</summary>
public sealed class LocalSink : IEventSink
{
    readonly LocalActions _local;

    public LocalSink(LocalActions local) => _local = local;

    public void Send(int netId, GameEvent e)
    {
        if (netId == _local.LocalNetId) _local.Deliver(e);
    }

    public void Broadcast(GameEvent e) => _local.Deliver(e);
}
