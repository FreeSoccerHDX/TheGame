using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks;

/// <summary>
/// 0.19 multiplayer load test, client side (roadmap stage 47, tools/mp_load.ps1, docs/PERFORMANCE.md "0.19"):
/// <c>--bench-clients=N --join=HOST:PORT [--bench-seconds=S] [--bench-orders=SECONDS]</c> connects N light bot
/// clients from one headless process (no world, no mirror): each does the real handshake (Hello/Welcome), then
/// walks a circle around its spawn point (MoveMsg 20 times a second, plausible speed), pings every 2 s and every
/// few seconds orders the ten workers nearest to it (from the Welcome snapshot) to walk next to it. Counts what
/// each bot receives (bytes, packets, events, unit poses, moves) and prints "[mpload] ..." lines and a summary,
/// then says goodbye and quits. Not part of tools/mp_test.ps1.
/// </summary>
public partial class BenchBots : Node
{
    sealed class Bot
    {
        public int Index;
        public ENetMultiplayerPeer Peer;
        public SceneMultiplayer Mp;
        public bool Connected, Welcomed, Rejected, Lost;
        public int NetId;
        public double X0, Z0, X, Z, Angle;
        public uint Seq;
        public long Bytes, Packets, Events, Poses, PoseBytes, Moves, MoveBytes;
        public int WelcomeBytes;
        public double WelcomeMs;
        public ulong ConnectAt;
        public readonly List<int> Rtt = new();
        public List<(long Id, double X, double Z)> Workers = new();
        public int Orders;
        public string Reject;
    }

    readonly Dictionary<string, (long Count, long Bytes)> _byType = new();

    readonly List<Bot> _bots = new();
    string _host;
    int _port, _count;
    double _seconds, _orderEvery, _time, _sendTime, _pingTime, _orderTime, _measureFrom = -1;
    int _phase; // 0 connecting, 1 measuring, 2 done

    public static BenchBots FromArgs(CmdArgs args)
    {
        string join = args.Get("join") ?? "127.0.0.1";
        int port = NetConst.DefaultPort;
        int colon = join.LastIndexOf(':');
        if (colon > 0 && int.TryParse(join[(colon + 1)..], out int p))
        {
            port = p;
            join = join[..colon];
        }
        return new BenchBots
        {
            Name = "BenchBots",
            _host = join,
            _port = port,
            _count = Math.Clamp(int.TryParse(args.Get("bench-clients"), out int n) ? n : 4, 1, 64),
            _seconds = double.TryParse(args.Get("bench-seconds"), NumberStyles.Float, CultureInfo.InvariantCulture, out double s) ? Math.Max(2, s) : 30,
            _orderEvery = double.TryParse(args.Get("bench-orders"), NumberStyles.Float, CultureInfo.InvariantCulture, out double o) ? o : 5,
        };
    }

    public override void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always;
        GD.Print($"[mpload] {_count} bot clients -> {_host}:{_port}, {_seconds:0} s measured, orders every {_orderEvery:0.#} s");
        for (int i = 0; i < _count; i++)
        {
            var bot = new Bot { Index = i + 1, ConnectAt = Time.GetTicksMsec() };
            bot.Peer = new ENetMultiplayerPeer();
            var err = bot.Peer.CreateClient(_host, _port);
            if (err != Error.Ok)
            {
                GD.PrintErr($"[mpload] bot {bot.Index}: cannot connect ({err})");
                continue;
            }
            bot.Mp = new SceneMultiplayer { ServerRelay = false, AllowObjectDecoding = false, RootPath = "/root" };
            bot.Mp.MultiplayerPeer = bot.Peer;
            var b = bot;
            bot.Mp.ConnectedToServer += () => OnConnected(b);
            bot.Mp.ConnectionFailed += () => { b.Lost = true; GD.Print($"[mpload] bot {b.Index}: connection failed"); };
            bot.Mp.ServerDisconnected += () => { b.Lost = true; if (_phase < 2) GD.Print($"[mpload] bot {b.Index}: disconnected by the server"); };
            bot.Mp.PeerPacket += (_, packet) => OnPacket(b, packet);
            _bots.Add(bot);
        }
    }

    void OnConnected(Bot b)
    {
        b.Connected = true;
        b.Peer.GetPeer(NetConst.HostNetId)?.SetTimeout(NetTimeouts.Limit, NetTimeouts.MinMs, NetTimeouts.MaxMs);
        Send(b, new HelloMsg(NetConst.ProtocolVersion, SaveSystem.GameVersion(), $"bench-bot-{b.Index}", PlayerIdentities.NewKey(), $"Bot {b.Index}"), reliable: true);
    }

    void OnPacket(Bot b, byte[] packet)
    {
        if (_phase == 1)
        {
            b.Bytes += packet.Length;
            b.Packets++;
        }
        if (!NetCodec.TryDecode(packet, out var msg, out _)) return;
        switch (msg)
        {
            case WelcomeMsg w:
                b.Welcomed = true;
                b.NetId = w.NetId;
                b.WelcomeBytes = packet.Length;
                b.WelcomeMs = Time.GetTicksMsec() - b.ConnectAt;
                b.X0 = b.X = w.Player?.X ?? 0;
                b.Z0 = b.Z = w.Player?.Z ?? 0;
                b.Angle = b.Index * 0.7;
                b.Workers = (w.Snapshot?.Units ?? new List<Unit>()).Where(u => u.Team == VillageRules.DefaultTeam && u.Kind == UnitRules.Worker)
                    .Select(u => (u.Id, u.X, u.Z)).OrderBy(u => (u.X - b.X0) * (u.X - b.X0) + (u.Z - b.Z0) * (u.Z - b.Z0)).Take(200).ToList();
                break;
            case RejectMsg r:
                b.Rejected = true;
                b.Reject = r.Text;
                GD.Print($"[mpload] bot {b.Index}: rejected ({r.Reason}): {r.Text}");
                break;
            case PongMsg pong:
                if (_phase == 1) b.Rtt.Add((int)(Time.GetTicksMsec() - (ulong)pong.Stamp));
                break;
            case CorrectionMsg c:
                b.X = c.X;
                b.Z = c.Z;
                break;
            case EventMsg e when _phase == 1:
                b.Events++;
                string type = e.Event?.GetType().Name ?? "null";
                _byType[type] = _byType.TryGetValue(type, out var t) ? (t.Count + 1, t.Bytes + packet.Length) : (1, packet.Length);
                if (e.Event is UnitPosesEvent)
                {
                    b.Poses++;
                    b.PoseBytes += packet.Length;
                }
                break;
            case MovesMsg when _phase == 1:
                b.Moves++;
                b.MoveBytes += packet.Length;
                break;
        }
    }

    static void Send(Bot b, NetMessage msg, bool reliable)
    {
        if (b.Mp == null || b.Lost) return;
        b.Mp.SendBytes(NetCodec.Encode(msg), NetConst.HostNetId,
            reliable ? MultiplayerPeer.TransferModeEnum.Reliable : MultiplayerPeer.TransferModeEnum.UnreliableOrdered, reliable ? 0 : 1);
    }

    public override void _Process(double delta)
    {
        foreach (var b in _bots) b.Mp?.Poll();
        _time += delta;
        if (_phase == 0)
        {
            bool all = _bots.All(b => b.Welcomed || b.Rejected || b.Lost);
            if (all || _time > 60)
            {
                _phase = 1;
                _measureFrom = _time;
                var ok = _bots.Where(b => b.Welcomed).ToList();
                GD.Print(FormattableString.Invariant($"[mpload] {ok.Count}/{_bots.Count} joined in {_time:0.0} s; welcome avg {(ok.Count > 0 ? ok.Average(b => b.WelcomeBytes) / 1024.0 : 0):0.0} KB, {(ok.Count > 0 ? ok.Average(b => b.WelcomeMs) : 0):0} ms after connecting"));
            }
            return;
        }
        if (_phase != 1) return;

        // 20 moves a second: a circle of 15 m around the spawn at ~3 m/s (plausible for the server).
        _sendTime += delta;
        if (_sendTime >= 1.0 / NetConst.StateRate)
        {
            double step = _sendTime;
            _sendTime = 0;
            foreach (var b in _bots.Where(b => b.Welcomed && !b.Lost))
            {
                b.Angle += 3.0 / 15.0 * step;
                double x = b.X0 + Math.Cos(b.Angle) * 15, z = b.Z0 + Math.Sin(b.Angle) * 15;
                float facing = (float)Math.Atan2(x - b.X, z - b.Z);
                b.X = x;
                b.Z = z;
                Send(b, new MoveMsg(new MoveState(x, z, 0f, facing, 3f, false, null, 0f, ++b.Seq)), reliable: false);
            }
        }
        _pingTime += delta;
        if (_pingTime >= 2.0)
        {
            _pingTime = 0;
            foreach (var b in _bots.Where(b => b.Welcomed && !b.Lost)) Send(b, new PingMsg((long)Time.GetTicksMsec()), reliable: true);
        }
        _orderTime += delta;
        if (_orderEvery > 0 && _orderTime >= _orderEvery)
        {
            _orderTime = 0;
            foreach (var b in _bots.Where(b => b.Welcomed && !b.Lost && b.Workers.Count > 0))
            {
                var ids = b.Workers.Skip((b.Orders * 10) % Math.Max(1, b.Workers.Count)).Take(10).Select(w => w.Id).ToList();
                Send(b, new CommandMsg(new UnitOrderCommand(ids, UnitOrder.Move, b.X + 4, b.Z + 3)), reliable: true);
                b.Orders++;
            }
        }
        if (_time - _measureFrom >= _seconds) Finish();
    }

    void Finish()
    {
        _phase = 2;
        double s = Math.Max(1e-3, _time - _measureFrom);
        var ok = _bots.Where(b => b.Welcomed).ToList();
        foreach (var b in ok)
            GD.Print(FormattableString.Invariant($"[mpload] bot {b.Index} #{b.NetId}: {b.Bytes / s:0} B/s, {b.Packets / s:0.0} packets/s, events {b.Events / s:0.0}/s, unit poses {b.Poses / s:0.0}/s {b.PoseBytes / s:0} B/s, moves {b.MoveBytes / s:0} B/s, rtt {(b.Rtt.Count > 0 ? b.Rtt.Average() : -1):0} ms, orders {b.Orders}{(b.Lost ? " LOST" : "")}"));
        if (ok.Count > 0)
        {
            var rates = ok.Select(b => b.Bytes / s).OrderBy(v => v).ToList();
            var rtt = ok.SelectMany(b => b.Rtt).Select(v => (double)v).OrderBy(v => v).ToList();
            GD.Print(FormattableString.Invariant(
                $"[mpload] summary: clients={ok.Count}/{_bots.Count} lost={ok.Count(b => b.Lost)} seconds={s:0.0} recv/client avg={rates.Average():0} min={rates[0]:0} max={rates[^1]:0} B/s poses/client avg={ok.Average(b => b.PoseBytes / s):0} B/s moves/client avg={ok.Average(b => b.MoveBytes / s):0} B/s welcome avg={ok.Average(b => b.WelcomeBytes) / 1024.0:0.0} KB in {ok.Average(b => b.WelcomeMs):0} ms rtt median={LoadBench.Percentile(rtt, 0.5):0} p95={LoadBench.Percentile(rtt, 0.95):0} ms"));
        }
        else GD.Print("[mpload] summary: clients=0 (none joined)");
        if (ok.Count > 0)
            GD.Print("[mpload] events per client by type (B/s): " + string.Join(", ", _byType.OrderByDescending(kv => kv.Value.Bytes).Take(8)
                .Select(kv => FormattableString.Invariant($"{kv.Key} {kv.Value.Bytes / s / ok.Count:0} ({kv.Value.Count / s / ok.Count:0.0}/s)"))));
        foreach (var b in _bots.Where(b => b.Welcomed && !b.Lost)) Send(b, new ByeMsg("Lasttest beendet"), reliable: true);
        foreach (var b in _bots) b.Mp?.Poll();
        foreach (var b in _bots) EnetClose.Graceful(b.Peer, new List<int> { NetConst.HostNetId });
        GetTree().Quit(ok.Count == _bots.Count && ok.All(b => !b.Lost) ? 0 : 1);
    }
}
