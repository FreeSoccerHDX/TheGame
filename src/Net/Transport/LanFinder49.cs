using System;
using System.Collections.Generic;
using System.Text;
using Godot;

namespace Gnomeworks.Net;

/// <summary>
/// 0.49 open worlds in the same network: the server list calls "who is there?" into the local network (one small UDP
/// packet, never beyond the router) and every open world answers with its port. Everything else (name, players, version)
/// comes from the status question (<see cref="ServerProbe"/>). Dedicated servers answer too.
/// </summary>
public static class LanCall
{
    /// <summary>UDP port of the call (all games of a network share it; not the game port).</summary>
    public const int Port = 7776;
    const string Question = "GNOMEWORKS-LAN-1?", Reply = "GNOMEWORKS-LAN-1:";

    public static byte[] Ask() => Encoding.ASCII.GetBytes(Question);
    public static bool IsAsk(byte[] packet) => packet?.Length == Question.Length && Encoding.ASCII.GetString(packet) == Question;
    public static byte[] Answer(int gamePort) => Encoding.ASCII.GetBytes(Reply + gamePort.ToString(System.Globalization.CultureInfo.InvariantCulture));

    /// <summary>The game port of an answer; 0 = none.</summary>
    public static int PortOf(byte[] packet)
    {
        if (packet == null || packet.Length > Reply.Length + 5) return 0;
        string s = Encoding.ASCII.GetString(packet);
        return s.StartsWith(Reply, StringComparison.Ordinal) && int.TryParse(s[Reply.Length..], System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture, out int p) && p is > 0 and <= 65535 ? p : 0;
    }
}

/// <summary>Answers the call while a world is open. A second game on the same machine finds the port taken: it is simply not listed.</summary>
public partial class LanResponder : Node
{
    readonly PacketPeerUdp _udp = new();
    int _gamePort;

    public bool Start(int gamePort, string bind, int lanPort)
    {
        _gamePort = gamePort;
        var err = _udp.Bind(lanPort, string.IsNullOrWhiteSpace(bind) || bind == "*" ? "0.0.0.0" : bind);
        GD.Print($"[lan] {(err == Error.Ok ? $"answering on UDP {lanPort}" : $"not answering ({err})")}");
        return err == Error.Ok;
    }

    public override void _Process(double delta)
    {
        for (int i = 0; i < 20 && _udp.IsBound() && _udp.GetAvailablePacketCount() > 0; i++)
        {
            if (!LanCall.IsAsk(_udp.GetPacket())) continue;
            _udp.SetDestAddress(_udp.GetPacketIP(), _udp.GetPacketPort());
            _udp.PutPacket(LanCall.Answer(_gamePort));
        }
    }

    public override void _ExitTree() => _udp.Close();
}

/// <summary>Calls into the local network and reports every address that answers (each once).</summary>
public partial class LanFinder : Node
{
    readonly PacketPeerUdp _udp = new();
    readonly HashSet<string> _seen = new();
    int _calls;
    double _wait;
    string _target;
    int _port;

    public event Action<string, int> Found;

    /// <param name="target">Broadcast address (tests: 127.0.0.1).</param>
    public void Call(int lanPort = LanCall.Port, string target = "255.255.255.255")
    {
        Stop();
        _seen.Clear();
        (_target, _port) = (target, lanPort);
        if (_udp.Bind(0, target == "127.0.0.1" ? target : "0.0.0.0") != Error.Ok) return;
        _udp.SetBroadcastEnabled(target != "127.0.0.1");
        _calls = 3; // a call may get lost
        _wait = 0;
    }

    public void Stop() => _udp.Close();
    public override void _ExitTree() => Stop();

    public override void _Process(double delta)
    {
        if (!_udp.IsBound()) return;
        _wait -= delta;
        if (_calls > 0 && _wait <= 0)
        {
            _calls--;
            _wait = 0.7;
            _udp.SetDestAddress(_target, _port);
            _udp.PutPacket(LanCall.Ask());
        }
        while (_udp.IsBound() && _udp.GetAvailablePacketCount() > 0)
        {
            int port = LanCall.PortOf(_udp.GetPacket());
            string ip = _udp.GetPacketIP();
            if (port == 0 || _seen.Count >= 32 || !_seen.Add($"{ip}:{port}")) continue;
            GD.Print($"[lan] found {ip}:{port}");
            Found?.Invoke(ip, port);
        }
    }
}
