using System.Collections.Generic;
using Godot;

namespace ModularSandbox.Net;

/// <summary>
/// Closing an ENet connection without losing the last message (Bye). ENetMultiplayerPeer.Close()
/// disconnects at once, and a peer that receives the disconnect together with the Bye drops the
/// Bye. Here the peers are asked to disconnect after their reliable packets were acknowledged,
/// and the connection is serviced for a moment until they are gone.
/// </summary>
public static class EnetClose
{
    /// <summary>Waits at most <paramref name="maxMs"/> (blocking), then closes <paramref name="peer"/>.</summary>
    public static void Graceful(ENetMultiplayerPeer peer, IEnumerable<int> peerIds, int maxMs = 300)
    {
        if (peer == null) return;
        var waiting = new HashSet<ulong>();
        var host = peer.Host;
        if (host != null && peer.GetConnectionStatus() != MultiplayerPeer.ConnectionStatus.Disconnected)
        {
            foreach (int id in peerIds)
            {
                var p = peer.GetPeer(id);
                if (p == null || !p.IsActive()) continue;
                p.PeerDisconnectLater();
                waiting.Add(p.GetInstanceId());
            }
            ulong end = Time.GetTicksMsec() + (ulong)maxMs;
            while (waiting.Count > 0 && Time.GetTicksMsec() < end)
            {
                var ev = host.Service(10);
                if (ev.Count < 2) continue;
                var type = (ENetConnection.EventType)ev[0].AsInt32();
                if (type == ENetConnection.EventType.Error) break;
                if (type == ENetConnection.EventType.Disconnect && ev[1].AsGodotObject() is ENetPacketPeer gone) waiting.Remove(gone.GetInstanceId());
            }
        }
        peer.Close();
    }
}
