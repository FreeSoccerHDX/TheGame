using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace Gnomeworks.Net;

/// <summary>
/// 0.49 asks servers for their state without joining (StatusAskMsg): the server list shows who is online, how many play, which
/// version runs there and how far away it is. A few addresses at a time; every question ends after <see cref="Patience"/> seconds.
/// </summary>
public partial class ServerProbe : Node
{
    public const double Patience = 4.0;
    const int AtOnce = 4;
    /// <summary>Test runs ask only this machine; every other address counts as not reachable.</summary>
    public static bool LoopbackOnly { get; set; }

    /// <summary>The answer for one address; Status null = nobody answered.</summary>
    public readonly record struct Answer(string Host, int Port, StatusMsg Status, int PingMs);

    sealed class Ask
    {
        public string Host;
        public int Port;
        public int Resolve = -1;
        public ENetMultiplayerPeer Peer;
        public SceneMultiplayer Mp;
        public ulong Started, Sent;
    }

    readonly Queue<(string Host, int Port)> _queue = new();
    readonly List<Ask> _open = new();

    public event Action<Answer> Answered;
    public bool Busy => _queue.Count > 0 || _open.Count > 0;

    /// <summary>Asks these addresses; one already being asked is not asked twice.</summary>
    public void Query(IEnumerable<(string Host, int Port)> servers)
    {
        foreach (var s in servers)
        {
            bool Same((string Host, int Port) o) => o.Port == s.Port && string.Equals(o.Host, s.Host, StringComparison.OrdinalIgnoreCase);
            if (!string.IsNullOrWhiteSpace(s.Host) && !_queue.Any(Same) && !_open.Any(o => Same((o.Host, o.Port)))) _queue.Enqueue(s);
        }
    }

    public void Stop()
    {
        _queue.Clear();
        foreach (var a in _open.ToList()) End(a);
    }

    public override void _ExitTree() => Stop();

    public override void _Process(double delta)
    {
        while (_open.Count < AtOnce && _queue.Count > 0) Begin(_queue.Dequeue());
        foreach (var a in _open.ToList())
        {
            if (a.Resolve >= 0)
            {
                var status = IP.GetResolveItemStatus(a.Resolve);
                if (status != IP.ResolverStatus.Waiting)
                {
                    string ip = status == IP.ResolverStatus.Done ? IP.GetResolveItemAddress(a.Resolve) : "";
                    IP.EraseResolveItem(a.Resolve);
                    a.Resolve = -1;
                    if (string.IsNullOrEmpty(ip) || !Open(a, ip))
                    {
                        Finish(a, null);
                        continue;
                    }
                }
            }
            a.Mp?.Poll();
            if (_open.Contains(a) && (Time.GetTicksMsec() - a.Started) / 1000.0 > Patience) Finish(a, null);
        }
    }

    void Begin((string Host, int Port) s)
    {
        var a = new Ask { Host = s.Host.Trim(), Port = s.Port, Started = Time.GetTicksMsec() };
        _open.Add(a);
        if (LoopbackOnly && !ConnectionGuard.IsLoopback(a.Host))
        {
            Finish(a, null);
            return;
        }
        if (a.Host.IsValidIPAddress())
        {
            if (!Open(a, a.Host)) Finish(a, null);
            return;
        }
        a.Resolve = IP.ResolveHostnameQueueItem(a.Host, IP.Type.Any);
        if (a.Resolve < 0) Finish(a, null);
    }

    bool Open(Ask a, string ip)
    {
        a.Peer = new ENetMultiplayerPeer();
        if (a.Peer.CreateClient(ip, a.Port) != Error.Ok) return false;
        a.Mp = new SceneMultiplayer { ServerRelay = false, AllowObjectDecoding = false, RootPath = IsInsideTree() ? GetPath() : "/root" };
        a.Mp.MultiplayerPeer = a.Peer;
        a.Mp.ConnectedToServer += () =>
        {
            a.Sent = Time.GetTicksMsec();
            a.Mp.SendBytes(NetCodec.Encode(new StatusAskMsg(ServerProof.NewNonce())), NetConst.HostNetId, MultiplayerPeer.TransferModeEnum.Reliable, 0);
        };
        a.Mp.PeerPacket += (_, packet) =>
        {
            if (NetCodec.TryDecode(packet, out var msg, out string _, ConnectionGuard.PacketLimit(false)) && msg is StatusMsg s) Finish(a, s);
        };
        return true;
    }

    void Finish(Ask a, StatusMsg status)
    {
        if (!_open.Contains(a)) return;
        int ping = status == null ? -1 : (int)(Time.GetTicksMsec() - a.Sent);
        End(a);
        GD.Print($"[probe] {a.Host}:{a.Port}: {(status == null ? "no answer" : $"'{status.World}', {status.Players}/{status.MaxPlayers}, {status.GameVersion}, {ping} ms")}");
        Answered?.Invoke(new Answer(a.Host, a.Port, status, ping));
    }

    void End(Ask a)
    {
        _open.Remove(a);
        if (a.Resolve >= 0) IP.EraseResolveItem(a.Resolve);
        // Closed after the poll: this may run inside a packet handler of the same connection.
        if (a.Peer != null) Callable.From(() => a.Peer.Close()).CallDeferred();
    }
}
