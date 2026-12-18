using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Net;

namespace Gnomeworks;

// 0.43 server hardening (agent B), MP role "guard" (group guard43 of tools/mp_test.ps1: a dedicated server started with
// --guard-loopback). Prints "[mp] guard43: … ok=…".
public partial class Main
{
    bool _guard43Done;

    /// <summary>
    /// A chat flood of 30 lines is throttled (the first lines arrive, the rest is dropped, a warning comes) and the
    /// player stays; a normal line later passes. A raw connection sending a 100 KB packet before its login is closed;
    /// of four raw connections that never log in, the fourth is closed at once. A flood of 200 lines kicks.
    /// </summary>
    async Task MpGuard43(string join)
    {
        try
        {
            var echoes = new List<string>();
            var warnings = new List<string>();
            _session.Actions.EventReceived += e =>
            {
                if (e is not ChatEvent c) return;
                if (c.Kind == ChatKind.Player && (c.Text ?? "").StartsWith("flut ")) echoes.Add(c.Text);
                else if (c.Kind == ChatKind.Player && c.Text == "normal danach") echoes.Add(c.Text);
                else if (c.Kind == ChatKind.Error && (c.Text ?? "").Contains("zu schnell")) warnings.Add(c.Text);
            };
            await Wait(2.0);
            for (int i = 0; i < 30; i++) _chat.Send($"flut {i}");
            await WaitFor(() => warnings.Count > 0 || !InGame, 10);
            await Wait(2.0);
            int floodEchoes = echoes.Count(t => t.StartsWith("flut "));
            bool throttled = InGame && floodEchoes >= 8 && floodEchoes <= 12 && warnings.Count >= 1;
            GD.Print($"[mp] guard43: chat flood throttled: {floodEchoes} of 30 arrived, {warnings.Count} warnings [{warnings.FirstOrDefault()}], still in game {InGame} ok={throttled}");

            await Wait(6.0);
            _chat.Send("normal danach");
            bool normal = await WaitFor(() => echoes.Contains("normal danach") || !InGame, 10) && echoes.Contains("normal danach") && InGame;
            GD.Print($"[mp] guard43: a normal line passes later ok={normal}");

            var (host, port) = SplitJoin(join);
            bool closed = await RawPeerBigPacket(host, port);
            GD.Print($"[mp] guard43: a 100 KB packet before the login closes the connection ok={closed}");

            var (stayed, refused) = await RawPeersPending(host, port, 4);
            bool pendingOk = stayed == 3 && refused == 1;
            GD.Print($"[mp] guard43: four connections without login: {stayed} stay, {refused} closed at once ok={pendingOk}");

            await Wait(1.0);
            for (int i = 0; i < 200; i++) _chat.Send($"flut {i}");
            bool kicked = await WaitFor(() => !InGame, 15);
            GD.Print($"[mp] guard43: a lasting flood kicks ok={kicked}");
        }
        finally
        {
            _guard43Done = true;
        }
    }

    static (string Host, int Port) SplitJoin(string join)
    {
        string host = join ?? "127.0.0.1";
        int port = NetConst.DefaultPort;
        int colon = host.LastIndexOf(':');
        if (colon > 0 && int.TryParse(host[(colon + 1)..], out int p))
        {
            port = p;
            host = host[..colon];
        }
        return (host, port);
    }

    sealed class RawPeer
    {
        public ENetMultiplayerPeer Peer;
        public SceneMultiplayer Mp;
        public bool Connected, Lost;
        public ulong ConnectedAt, LostAt;
    }

    static RawPeer OpenRaw(string host, int port)
    {
        var r = new RawPeer { Peer = new ENetMultiplayerPeer() };
        if (r.Peer.CreateClient(host, port) != Error.Ok)
        {
            r.Lost = true;
            return r;
        }
        r.Mp = new SceneMultiplayer { ServerRelay = false, AllowObjectDecoding = false, RootPath = "/root" };
        r.Mp.MultiplayerPeer = r.Peer;
        r.Mp.ConnectedToServer += () => { r.Connected = true; r.ConnectedAt = Time.GetTicksMsec(); };
        r.Mp.ConnectionFailed += () => { r.Lost = true; r.LostAt = Time.GetTicksMsec(); };
        r.Mp.ServerDisconnected += () => { r.Lost = true; r.LostAt = Time.GetTicksMsec(); };
        return r;
    }

    static void CloseRaw(RawPeer r)
    {
        if (r.Mp == null) return;
        r.Mp.MultiplayerPeer = null;
        r.Peer.Close();
        r.Mp = null;
    }

    async Task PollRaw(IEnumerable<RawPeer> peers, Func<bool> until, double seconds)
    {
        ulong end = Time.GetTicksMsec() + (ulong)(seconds * 1000);
        while (Time.GetTicksMsec() < end)
        {
            foreach (var r in peers) r.Mp?.Poll();
            if (until()) return;
            await Wait(0.05);
        }
    }

    async Task<bool> RawPeerBigPacket(string host, int port)
    {
        var r = OpenRaw(host, port);
        try
        {
            await PollRaw(new[] { r }, () => r.Connected || r.Lost, 10);
            if (!r.Connected) return false;
            var junk = new byte[100_000];
            new Random(43).NextBytes(junk);
            junk[0] = (byte)'{';
            r.Mp.SendBytes(junk, NetConst.HostNetId, MultiplayerPeer.TransferModeEnum.Reliable, 0);
            await PollRaw(new[] { r }, () => r.Lost, 8);
            return r.Lost && (r.LostAt - r.ConnectedAt) < 6000; // well before the 10 s login timeout
        }
        finally
        {
            CloseRaw(r);
        }
    }

    async Task<(int Stayed, int Refused)> RawPeersPending(string host, int port, int count)
    {
        var peers = new List<RawPeer>();
        try
        {
            for (int i = 0; i < count; i++)
            {
                var r = OpenRaw(host, port);
                peers.Add(r);
                await PollRaw(peers, () => r.Connected || r.Lost, 10);
                await PollRaw(peers, () => false, 0.4); // the server handles the connection
            }
            await PollRaw(peers, () => false, 2.0);
            int stayed = peers.Count(r => r.Connected && !r.Lost);
            int refused = peers.Count(r => r.Lost);
            return (stayed, refused);
        }
        finally
        {
            foreach (var r in peers) CloseRaw(r);
        }
    }
}
