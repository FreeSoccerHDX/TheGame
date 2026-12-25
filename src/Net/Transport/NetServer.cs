using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.World;

namespace Gnomeworks.Net;

/// <summary>How a <see cref="NetServer"/> listens.</summary>
/// <param name="BindAddress">Local address to listen on; null, "" or "*" = all interfaces.</param>
public sealed record ServerOptions(int Port, string BindAddress = null, int MaxPlayers = NetConst.MaxPlayers);

/// <summary>
/// Network side of the authority (host or dedicated server): ENet (ENetMultiplayerPeer) with
/// SceneMultiplayer raw packets. Handles the handshake, keeps one guest per connection, feeds
/// their commands and positions into the <see cref="GameAuthority"/>, delivers its events
/// (<see cref="IEventSink"/>), relays movement 20 times a second and stores every guest in
/// players/&lt;PlayerId&gt;.json of the save. On a host the own player is NetId 1 and gets its
/// events in-process through <see cref="LocalActions"/>.
/// </summary>
public partial class NetServer : Node, IEventSink, IPlayerDirectory
{
    /// <summary>A connection (before the handshake) or a guest player (after the Welcome).</summary>
    sealed class Guest
    {
        public int NetId;
        public PlayerInfo Info;
        public bool Welcomed => Info != null;
        /// <summary>Connection closed; the leave is finished after the current poll (a Bye in the same poll still counts).</summary>
        public bool Gone;
        public ulong ConnectedMsec;
        public ulong RejectedMsec;
        public long JoinOrder;
        public Inventory Inventory;
        public PlayerVitals Vitals;
        public double GoodX, GoodZ;
        public float Facing;
        public ulong GoodAtMsec;
        public ulong CorrectedAtMsec;
        public int Corrections;
        public MoveState? State;
        public bool StateDirty;
        public uint LastSeq;
        public bool HasSeq;
        public bool Quit;
        public int BadPackets;
        /// <summary>0.19 load test: bytes and packets sent to this guest since the last <see cref="TakeTraffic"/>.</summary>
        public long BytesOut, PacketsOut;
        /// <summary>0.19: thrown out by an admin (/kick, /ban); the leave reason is LeaveReasons.Kicked.</summary>
        public bool Kicked;
        /// <summary>0.42: when the server last asked this connection for the password (0 = never) and its wrong answers.</summary>
        public ulong PasswordAskedMsec;
        public int PasswordWrong;
        /// <summary>0.43: remote address and spam limits (NetServer.Guard.cs).</summary>
        public string Ip;
        public SpamLimiter Spam;
        public int PreLoginPackets;
        /// <summary>0.49: the challenges of the last status answer (NetServer.Join49.cs).</summary>
        public string ClientNonce, ServerNonce;
        /// <summary>0.49: passed every check and waits for the host's yes (ServerAccess.Ask).</summary>
        public HelloMsg Waiting;
        public PlayerInfo WaitInfo;
        public ulong WaitingMsec;
    }

    const double PendingTimeout = 10.0;
    const double PingRefresh = 2.0;

    ENetMultiplayerPeer _peer;
    SceneMultiplayer _mp;
    GameAuthority _authority;
    SaveInfo _save;
    WorldGenerator _gen;
    LocalActions _hostLocal;
    PlayerInfo _hostInfo;
    Func<MoveState?> _hostState;
    MoveState? _hostSent;
    uint _hostSeq;
    int _maxPlayers;
    readonly Dictionary<int, Guest> _guests = new();
    readonly List<int> _gone = new();
    List<PlayerInfo> _players = new();
    long _joinCounter;
    double _tickTime;
    long _tick;
    double _pingTime;
    (double X, double Z)? _spawn;

    /// <summary>A guest finished the handshake (raised after the Welcome went out).</summary>
    public event Action<PlayerInfo> PlayerJoined;
    /// <summary>0.49: a guest changed the look of the figure.</summary>
    public event Action<PlayerInfo> LookChanged;
    /// <summary>A guest left; reason = <see cref="LeaveReasons"/>.</summary>
    public event Action<PlayerInfo, string> PlayerLeft;
    /// <summary>An accepted movement state of a guest (the host shows it in WorldView.Remotes).</summary>
    public event Action<int, MoveState> RemoteMoved;
    /// <summary>Players joined or left, or the pings were refreshed (every 2 s).</summary>
    public event Action Changed;

    /// <summary>0.42: seconds a joining player gets to type the password (tests: --password-seconds).</summary>
    public double PasswordSeconds { get; set; } = JoinPassword.AskSeconds;

    public bool IsRunning => _peer != null;
    public int Port { get; private set; }
    public string BindAddress { get; private set; }
    public int LocalNetId => NetConst.HostNetId;
    public IReadOnlyList<PlayerInfo> Players => _players;
    /// <summary>Number of guests (without the host's own player).</summary>
    public int GuestCount => Active.Count();

    /// <summary>Guests that finished the handshake and are still connected.</summary>
    IEnumerable<Guest> Active => _guests.Values.Where(g => g.Welcomed && !g.Gone);

    /// <summary>
    /// Starts listening. <paramref name="hostLocal"/>, <paramref name="hostInfo"/> and
    /// <paramref name="hostState"/> describe the host's own player (all null on a dedicated server);
    /// the server numbers the host's states itself.
    /// The caller sets <c>authority.Sink = server</c> after a successful start.
    /// </summary>
    public Error Start(ServerOptions options, GameAuthority authority, SaveInfo save, WorldGenerator gen,
        LocalActions hostLocal = null, PlayerInfo hostInfo = null, Func<MoveState?> hostState = null)
    {
        if (_peer != null) return Error.AlreadyInUse;
        _authority = authority;
        _authority.PlayerRespawned += OnPlayerRespawned; // 0.14
        _save = save;
        _gen = gen;
        _hostLocal = hostLocal;
        _hostInfo = hostInfo;
        _hostState = hostState;
        _maxPlayers = Math.Clamp(options.MaxPlayers, 1, 64);

        var peer = new ENetMultiplayerPeer();
        string bind = string.IsNullOrWhiteSpace(options.BindAddress) || options.BindAddress == "*" ? null : options.BindAddress.Trim();
        if (bind != null) peer.SetBindIP(bind);
        // A few spare connections, so that a client of a full server still gets the "voll" answer.
        var err = peer.CreateServer(options.Port, 64 + 2); // 0.49: the host may change the slots while the world is open
        if (err != Error.Ok)
        {
            GD.PushWarning($"[server] cannot listen on {bind ?? "*"}:{options.Port}: {err}");
            return err;
        }
        _peer = peer;
        // Polled by this node (not registered in the scene tree); raw packets still need a root path.
        _mp = new SceneMultiplayer { ServerRelay = false, AllowObjectDecoding = false, RootPath = IsInsideTree() ? GetPath() : "/root" };
        _mp.MultiplayerPeer = _peer;
        _mp.PeerConnected += OnPeerConnected;
        _mp.PeerDisconnected += OnPeerDisconnected;
        _mp.PeerPacket += OnPeerPacket;
        Port = options.Port;
        BindAddress = bind ?? "*";
        ProcessMode = ProcessModeEnum.Always;
        RebuildPlayers();
        GD.Print($"[server] listening on {BindAddress}:{Port}, world '{save.Meta.Name}', max {_maxPlayers} players{(hostInfo != null ? $", host '{hostInfo.Name}'" : ", dedicated")}");
        return Error.Ok;
    }

    /// <summary>Saves every guest, says goodbye to all clients and closes the port.</summary>
    public void Shutdown(string reason = "Der Server wurde beendet.", string kind = ByeKinds.Closed)
    {
        if (_peer == null) return;
        SaveGuests();
        byte[] bye = NetCodec.Encode(new ByeMsg(reason, kind));
        foreach (var g in _guests.Values.Where(g => !g.Gone)) _mp.SendBytes(bye, g.NetId, MultiplayerPeer.TransferModeEnum.Reliable, 0);
        foreach (var g in _guests.Values.Where(g => g.Welcomed)) _authority.RemovePlayer(g.NetId);
        _mp.PeerConnected -= OnPeerConnected;
        _mp.PeerDisconnected -= OnPeerDisconnected;
        _mp.PeerPacket -= OnPeerPacket;
        _authority.PlayerRespawned -= OnPlayerRespawned;
        // The clients get the Bye before the connection ends (waits at most 300 ms).
        EnetClose.Graceful(_peer, _guests.Values.Where(g => !g.Gone).Select(g => g.NetId).ToList());
        _mp.MultiplayerPeer = null;
        _peer = null;
        _mp = null;
        int count = _guests.Values.Count(g => g.Welcomed);
        _guests.Clear();
        _gone.Clear();
        RebuildPlayers();
        GD.Print($"[server] closed ({count} guests disconnected): {reason}");
        Changed?.Invoke();
    }

    public override void _ExitTree() => Shutdown();

    /// <summary>Writes players/&lt;PlayerId&gt;.json of every connected guest (called with every world save).</summary>
    public void SaveGuests()
    {
        int n = 0;
        foreach (var g in _guests.Values)
        {
            if (!g.Welcomed) continue;
            SaveGuest(g);
            n++;
        }
        if (n > 0) GD.Print($"[server] saved {n} guest player files");
    }

    public int PingMs(int netId)
    {
        if (netId == NetConst.HostNetId) return _hostInfo != null ? 0 : -1;
        // 0.35: a guest whose connection dropped earlier in the same poll is still listed (Gone) until FinishLeaves,
        // but ENet no longer knows the peer: GetPeer would log "!peers.has(p_id)" (another guest's ping answer).
        if (_peer == null || !_guests.TryGetValue(netId, out var g) || g.Gone) return -1;
        var p = _peer.GetPeer(netId);
        return p == null ? -1 : (int)Math.Round(p.GetStatistic(ENetPacketPeer.PeerStatistic.RoundTripTime));
    }

    // ---------------------------------------------------------------- IEventSink

    public void Send(int netId, GameEvent e)
    {
        if (netId == NetConst.HostNetId)
        {
            _hostLocal?.Deliver(e);
            return;
        }
        if (_guests.TryGetValue(netId, out var g) && g.Welcomed && !g.Gone)
        {
            int bytes = SendTo(netId, new EventMsg(e));
            if (e is InterestEvent ie) // 0.20
                GD.Print(FormattableString.Invariant($"[server] interest '{g.Info.Name}' #{netId}: +{ie.Enter?.Count ?? 0} -{ie.Leave?.Count ?? 0} regions, {ie.Nodes?.Count ?? 0} nodes, {ie.Piles?.Count ?? 0} piles, {ie.Buildings?.Count ?? 0} buildings, {ie.Units?.Count ?? 0} units, {bytes} bytes"));
        }
    }

    public void Broadcast(GameEvent e)
    {
        using var prof = Profiler.Scope("net.send"); // 0.15 profiler: encode and send
        _hostLocal?.Deliver(e);
        if (_mp == null) return;
        var scope = _authority.ScopeOf(e); // 0.20 interest: spatial events only to guests whose area holds them
        byte[] bytes = null;
        foreach (var g in Active)
        {
            if (!_authority.Wants(g.NetId, scope)) continue;
            bytes ??= NetCodec.Encode(new EventMsg(e));
            _mp.SendBytes(bytes, g.NetId, MultiplayerPeer.TransferModeEnum.Reliable, 0);
            Count(g, bytes.Length);
        }
    }

    // ---------------------------------------------------------------- loop

    public override void _Process(double delta)
    {
        using var prof = Gnomeworks.Game.Profiler.Scope("net.server"); // 0.15 profiler
        if (_mp == null) return;
        _mp.Poll();
        if (_mp == null) return; // shut down while handling a packet
        FinishLeaves();

        ulong now = Time.GetTicksMsec();
        foreach (var g in _guests.Values.ToList())
        {
            if (g.Welcomed || g.Gone) continue;
            if (g.Waiting != null && g.RejectedMsec == 0) // 0.49: the host decides (NetServer.Join49.cs)
            {
                if ((now - g.WaitingMsec) / 1000.0 > AskSeconds) EndWaiting(g, new RejectMsg(RejectReason.Access, ServerAccess.TextTimeout));
                continue;
            }
            // 0.46 fix (r46d, "second Anna"): the hard end comes only after the ENet timeout. ENet ends a refused connection
            // itself once the client acknowledged the RejectMsg (PeerDisconnectLater). A forced end after 3 s overtook it
            // when the client's frame stalled under load: reject and disconnect then arrived in one poll, and Godot's
            // ENetMultiplayerPeer drops the queued packet on a disconnect – the client only saw "Verbindung beendet".
            if (g.RejectedMsec > 0 && now - g.RejectedMsec > (ulong)NetTimeouts.MaxMs)
            {
                _guests.Remove(g.NetId);
                _peer.DisconnectPeer(g.NetId, true);
            }
            else if (g.RejectedMsec == 0 && g.PasswordAskedMsec > 0) // 0.42: waiting for the password
            {
                if ((now - g.PasswordAskedMsec) / 1000.0 <= PasswordSeconds) continue;
                GD.Print($"[server] #{g.NetId}: no password within {PasswordSeconds:0} s, refused");
                SendTo(g.NetId, new RejectMsg(RejectReason.Password, JoinPassword.TextTimeout));
                g.RejectedMsec = now;
                _peer.GetPeer(g.NetId)?.PeerDisconnectLater();
            }
            else if (g.RejectedMsec == 0 && (now - g.ConnectedMsec) / 1000.0 > PendingTimeout)
            {
                GD.Print($"[server] #{g.NetId}: no hello within {PendingTimeout:0} s, disconnecting");
                _peer.DisconnectPeer(g.NetId);
                g.RejectedMsec = now;
            }
        }

        _tickTime += delta;
        double step = 1.0 / NetConst.StateRate;
        if (_tickTime >= step)
        {
            _tickTime = Math.Min(_tickTime - step, step);
            SendMoves();
        }
        _pingTime += delta;
        if (_pingTime >= PingRefresh)
        {
            _pingTime = 0;
            if (GuestCount > 0) Changed?.Invoke();
        }
    }

    void SendMoves()
    {
        _tick++;
        bool heartbeat = _tick % (NetConst.StateRate / 2) == 0;
        var moves = new List<NetMove>();
        if (_hostInfo != null && _hostState?.Invoke() is { } hs)
        {
            if (heartbeat || _hostSent == null || NetRules.MoveDiffers(hs, _hostSent.Value))
            {
                // One sequence number per state that goes out (receivers drop older ones).
                var sent = hs with { Seq = ++_hostSeq };
                moves.Add(new NetMove(NetConst.HostNetId, sent));
                _hostSent = sent;
            }
        }
        bool anyGuest = false;
        foreach (var g in Active)
        {
            anyGuest = true;
            if (g.State is { } s && (g.StateDirty || heartbeat)) moves.Add(new NetMove(g.NetId, s));
            g.StateDirty = false;
        }
        if (!anyGuest) return;
        // 0.20 interest: every guest gets the players in its area at the full rate, the others once a second
        // (map, player list), never its own state; guests with the same list share the encoded bytes.
        bool farBeat = _tick % Math.Max(1, NetConst.StateRate / NetInterest.FarMoveRate) == 0;
        var encoded = new Dictionary<string, byte[]>();
        var list = new List<NetMove>();
        var key = new System.Text.StringBuilder();
        foreach (var g in Active)
        {
            list.Clear();
            key.Clear();
            foreach (var m in moves)
            {
                if (m.NetId == g.NetId) continue;
                if (!farBeat && !_authority.InInterest(g.NetId, m.State.X, m.State.Z)) continue;
                list.Add(m);
                key.Append(m.NetId).Append(',');
            }
            string k = key.ToString();
            if (!encoded.TryGetValue(k, out var bytes)) encoded[k] = bytes = NetCodec.Encode(new MovesMsg(_authority.Changes.Now, list.ToList(), _authority.SimTick));
            _mp.SendBytes(bytes, g.NetId, MultiplayerPeer.TransferModeEnum.UnreliableOrdered, 1);
            Count(g, bytes.Length);
        }
    }

    // ---------------------------------------------------------------- connections

    void OnPeerConnected(long id)
    {
        int netId = (int)id;
        var p = _peer.GetPeer(netId);
        var g = _guests[netId] = new Guest { NetId = netId, ConnectedMsec = Time.GetTicksMsec(), Ip = p?.GetRemoteAddress() ?? "" };
        // Notice a vanished client after 5–12 s instead of ENet's default of up to 30 s.
        p?.SetTimeout(NetTimeouts.Limit, NetTimeouts.MinMs, NetTimeouts.MaxMs);
        GD.Print($"[server] #{netId} connected from {p?.GetRemoteAddress()}:{p?.GetRemotePort()}");
        GuardConnect(g); // 0.43: too many connections of this address still logging in (NetServer.Guard.cs)
    }

    void OnPeerDisconnected(long id)
    {
        int netId = (int)id;
        if (!_guests.TryGetValue(netId, out var g) || g.Gone) return;
        if (!g.Welcomed)
        {
            _guests.Remove(netId);
            GD.Print($"[server] #{netId} disconnected before joining");
            if (g.Waiting != null) _authority.Chat.SendJoinRequests(); // 0.49
            return;
        }
        // Packets that arrived in the same poll (a Bye) are still handled; the leave is finished after the poll.
        g.Gone = true;
        _gone.Add(netId);
    }

    void FinishLeaves()
    {
        if (_gone.Count == 0) return;
        foreach (int netId in _gone.ToList()) FinishLeave(netId);
        _gone.Clear();
    }

    void FinishLeave(int netId)
    {
        if (!_guests.Remove(netId, out var g)) return;
        SaveGuest(g);
        _authority.RemovePlayer(netId);
        string reason = g.Kicked ? LeaveReasons.Kicked : g.Quit ? LeaveReasons.Quit : LeaveReasons.Lost;
        BroadcastMsg(new PlayerLeftMsg(netId, reason));
        RebuildPlayers();
        GD.Print(FormattableString.Invariant($"[server] '{g.Info.Name}' #{netId} left ({reason}) at ({g.GoodX:0.0}, {g.GoodZ:0.0}); {GuestCount} guests"));
        PlayerLeft?.Invoke(g.Info, reason);
        Changed?.Invoke();
        _authority.Chat.BroadcastAdmins(); // 0.19
    }

    /// <summary>
    /// 0.19 /kick and /ban: the guest gets a Bye with the German <paramref name="text"/> (the client shows it),
    /// is saved and leaves with reason "kicked". False if there is no such connected guest.
    /// </summary>
    /// <param name="kind">0.49: <see cref="ByeKinds.Rejoin"/> = only to log in again (no removal in the eyes of the others).</param>
    public bool Kick(int netId, string text, string kind = ByeKinds.Kicked)
    {
        if (!_guests.TryGetValue(netId, out var g) || !g.Welcomed || g.Gone) return false;
        GD.Print($"[server] '{g.Info.Name}' #{netId} kicked: {text}");
        SendTo(netId, new ByeMsg(text, kind));
        if (kind == ByeKinds.Kicked) g.Kicked = true;
        else g.Quit = true;
        g.Gone = true;
        _peer.GetPeer(netId)?.PeerDisconnectLater();
        FinishLeave(netId);
        return true;
    }

    void OnPeerPacket(long id, byte[] packet)
    {
        int netId = (int)id;
        if (!_guests.TryGetValue(netId, out var g)) return;
        if (!GuardPacket(g, packet)) return; // 0.43: 64 KB before the login, 4 MB after (NetServer.Guard.cs)
        if (!NetCodec.TryDecode(packet, out var msg, out string error, ConnectionGuard.PacketLimit(g.Welcomed)))
        {
            if (++g.BadPackets <= 3) GD.PushWarning($"[server] #{netId}: unreadable packet ({packet.Length} bytes): {error}");
            if (g.BadPackets > 50) _peer.DisconnectPeer(netId);
            return;
        }
        if (!g.Welcomed)
        {
            if (g.RejectedMsec > 0 || g.Gone || g.Waiting != null) return;
            if (msg is StatusAskMsg ask) HandleStatusAsk(g, ask); // 0.49 (NetServer.Join49.cs)
            // A hello with neither key nor proof is the question of a client that got no status yet (it is on its way).
            else if (msg is HelloMsg hello && !(hello.Key == null && hello.Proof == null && hello.ProtocolVersion == NetConst.ProtocolVersion)) HandleHello(g, hello);
            return;
        }
        if (g.Gone && msg is not ByeMsg) return;
        if (msg is not ByeMsg && !GuardMessage(g, msg)) return; // 0.43 spam limits (NetServer.Guard.cs)
        switch (msg)
        {
            case MoveMsg m:
                HandleMove(g, m.State);
                break;
            case CommandMsg { Command: not null } c:
                try
                {
                    _authority.Handle(netId, c.Command);
                }
                catch (Exception e)
                {
                    GD.PushError($"[server] command {c.Command.GetType().Name} of #{netId} failed: {e}");
                }
                break;
            case LookMsg look: // 0.49
                if (HeroSkin.Clean(look.Skin) == g.Info.Skin) break;
                g.Info = g.Info with { Skin = HeroSkin.Clean(look.Skin) };
                TellLook(g.Info);
                LookChanged?.Invoke(g.Info);
                break;
            case PingMsg ping:
                SendTo(netId, new PongMsg(ping.Stamp, Players.Select(p => new NetPing(p.NetId, PingMs(p.NetId))).ToList()));
                break;
            case ByeMsg bye:
                g.Quit = true;
                GD.Print($"[server] '{g.Info.Name}' #{netId} says goodbye ({bye.Reason})");
                // Leave at once (nothing more is sent to it); the client closes the connection itself.
                if (!g.Gone)
                {
                    g.Gone = true;
                    _gone.Add(netId);
                    _peer.GetPeer(netId)?.PeerDisconnectLater();
                }
                break;
        }
    }

    /// <summary>0.43: who owns which PlayerId (identities.json of the server's config; only in memory without one).</summary>
    PlayerIdentities Identities => _authority.Chat.Admin?.Identities ?? (_memoryIdentities ??= new PlayerIdentities());
    PlayerIdentities _memoryIdentities;

    void HandleHello(Guest g, HelloMsg hello)
    {
        // 0.43: the named PlayerId only counts with the key bound to it; another key (or the host's own id) gets the
        // identity of that key instead (PlayerIdentities.cs). Everything below uses the resolved id.
        IdentityResolution who = null;
        bool proven = false;
        string[] reserved = _hostInfo != null ? new[] { _hostInfo.PlayerId } : null;
        if (hello?.Proof != null) // 0.49: the player proves the token this server gave him; his key stays with him
        {
            who = Identities.ResolveProof(hello.PlayerId, g.ClientNonce, g.ServerNonce, hello.Proof, reserved);
            if (who == null)
            {
                Refuse(g, new RejectMsg(RejectReason.BadPlayerId, "Die Anmeldung hat nicht geklappt. Bitte verbinde dich noch einmal."), hello.Name);
                return;
            }
            proven = true;
            hello = hello with { PlayerId = who.PlayerId };
        }
        else if (hello != null && NetRules.IsValidPlayerId(hello.PlayerId) && PlayerIdentities.IsValidKey(hello.Key))
        {
            who = Identities.Resolve(hello.PlayerId, hello.Key, reserved);
            if (who.PlayerId == null)
            {
                Refuse(g, new RejectMsg(RejectReason.BadPlayerId, "Dieser Schlüssel passt zu keiner Spieler-Id."), hello.Name);
                return;
            }
            if (who.Foreign && g.PasswordAskedMsec == 0)
                GD.Print($"[server] #{g.NetId} '{hello.Name}': player id {hello.PlayerId} belongs to another key – own identity {who.PlayerId}");
            hello = hello with { PlayerId = who.PlayerId };
        }
        // The same player again (after a crash, before the old connection timed out, or a second
        // game of the same installation): the old connection ends, the new one takes over - 0.42: only once the new
        // one passed every check (password included), so nobody without the password can throw a player out.
        var stale = _guests.Values.FirstOrDefault(o => o != g && o.Welcomed && !o.Gone
            && string.Equals(o.Info.PlayerId, hello?.PlayerId, StringComparison.OrdinalIgnoreCase));
        var connected = _players.Where(p => stale == null || p.NetId != stale.NetId).ToList();
        var reject = NetRules.CheckHello(hello, connected, _maxPlayers, SaveSystem.GameVersion(), proven, JoinFit.LocalData, WorldGenerator.Version);
        // 0.19: bans (bans.json) and the server password (server.json).
        if (reject == null && _authority.Chat.Admin?.BanText(hello.PlayerId) is { } banned) reject = new RejectMsg(RejectReason.Banned, banned);
        if (reject == null && _authority.Chat.Admin?.AddressBanText(g.Ip, DateTime.UtcNow) is { } addressBanned) reject = new RejectMsg(RejectReason.Banned, addressBanned); // 0.49
        if (reject == null) reject = GuardPasswordLocked(g); // 0.43: too many wrong passwords of this address (NetServer.Guard.cs)
        if (reject == null && _authority.Chat.Admin is { } admin) // 0.42: a missing or wrong password is asked for (JoinPassword.cs)
        {
            var verdict = admin.CheckPassword(hello.Password, g.PasswordWrong, out bool wrong);
            GuardPasswordResult(g, wrong, verdict);
            if (wrong) g.PasswordWrong++;
            if (verdict == JoinPassword.Verdict.Refuse) reject = new RejectMsg(RejectReason.Password, JoinPassword.TextTooMany);
            else if (verdict == JoinPassword.Verdict.Ask)
            {
                g.PasswordAskedMsec = Time.GetTicksMsec();
                GD.Print($"[server] #{g.NetId} '{hello.Name}': password {(wrong ? "wrong" : "missing")}, asked ({JoinPassword.MaxTries - g.PasswordWrong} tries left)");
                SendTo(g.NetId, new PasswordAskMsg(wrong, (int)Math.Round(PasswordSeconds), JoinPassword.MaxTries - g.PasswordWrong));
                return;
            }
        }
        if (reject != null)
        {
            Refuse(g, reject, hello?.Name);
            return;
        }
        g.PasswordAskedMsec = 0;
        if (!MayEnter(g, hello)) return; // 0.49: who may join (NetServer.Join49.cs)
        if (stale != null)
        {
            GD.Print($"[server] '{stale.Info.Name}' #{stale.NetId} is replaced by a new connection of the same player (#{g.NetId})");
            SendTo(stale.NetId, new ByeMsg("Du hast dich mit diesem Spieler erneut angemeldet.", ByeKinds.Replaced));
            stale.Gone = true;
            stale.Quit = true;
            _peer.GetPeer(stale.NetId)?.PeerDisconnectLater();
            FinishLeave(stale.NetId);
        }

        string name = NetRules.CleanName(hello.Name);
        bool nameKnown = who?.Known != true && Identities.NameKnown(name, hello.PlayerId); // 0.49
        if ((proven ? Identities.Seen(hello.PlayerId, name, DateTime.UtcNow) : Identities.Bind(hello.PlayerId, hello.Key, name, DateTime.UtcNow)) is { } idProblem) GD.PushWarning($"[server] identity of '{name}': {idProblem}"); // 0.43
        var stored = SaveSystem.LoadPlayer(_save, hello.PlayerId);
        var inventory = new Inventory(Balancing.Current.InventorySlots);
        double x, z;
        float facing;
        string origin;
        if (stored?.PlayerX is { } sx && stored.PlayerZ is { } sz && _gen.InBounds(sx, sz))
        {
            x = sx;
            z = sz;
            facing = stored.Facing;
            origin = "player file";
        }
        else
        {
            (x, z) = SpawnPoint();
            facing = 0.6f + MathF.PI;
            origin = "new spawn";
        }
        if (stored?.Inventory != null) inventory.LoadData(stored.Inventory);
        else foreach (var item in Balancing.Current.StartKit) inventory.Add(item.Item, item.Count);
        inventory.LoadGear(stored?.Gear); // 0.34: weapon and tool slots (null: AddPlayer moves the tools in)
        var vitals = stored?.Vitals?.Clone() ?? new PlayerVitals();

        int color = NetRules.FreeColor(_players.Select(p => p.ColorIndex));
        ulong now = Time.GetTicksMsec();
        g.Info = new PlayerInfo(g.NetId, hello.PlayerId, name, color, HeroSkin.Clean(hello.Skin)); // never pass on a client's raw text
        g.Inventory = inventory;
        g.Vitals = vitals;
        g.GoodX = x;
        g.GoodZ = z;
        g.Facing = facing;
        g.GoodAtMsec = now;
        g.JoinOrder = ++_joinCounter;
        _authority.AddPlayer(g.NetId, inventory, x, z, vitals);
        _authority.SetPlayerId(g.NetId, hello.PlayerId);
        _authority.SeatReturning(g.NetId); // 0.40: back aboard his ship, or on the shore it left him at
        if (_authority.TryGetPosition(g.NetId, out double px, out double pz)) (x, z, g.GoodX, g.GoodZ) = (px, pz, px, pz);
        RebuildPlayers();

        var changes = _authority.Changes;
        var world = new WorldInfo(_save.Meta.Name, _save.Config.Seed, _save.Config.SeedText, _save.Config.Width, _save.Config.Height,
            WorldGenerator.Version, changes.RegenMultiplier, changes.Unlimited, Gnomeworks.Game.MapTypes.Key(_gen.Map), _gen.LandBridges);
        var welcome = new WelcomeMsg(g.NetId, SaveSystem.GameVersion(), world, _authority.JoinSnapshot(g.NetId), // 0.20: global data + the interest area
            new NetPlayerState(x, z, facing, inventory.ToData(), vitals.Clone(), inventory.GearToData()), _players.ToList(), _authority.Changes.Now,
            new ServerSession(Identities.ServerId, Identities.TokenOf(hello.PlayerId), _maxPlayers, nameKnown)); // 0.49
        LastWelcomeBytes = SendTo(g.NetId, welcome);
        GD.Print(FormattableString.Invariant($"[server] welcome '{name}' #{g.NetId}: {LastWelcomeBytes} bytes, {welcome.Snapshot.Interest?.Count ?? 0} regions, {welcome.Snapshot.Nodes.Count} nodes, {welcome.Snapshot.Piles.Count} piles, {welcome.Snapshot.Buildings.Count} buildings, {welcome.Snapshot.Units.Count} units")); // 0.20
        foreach (var other in Active)
        {
            if (other.NetId != g.NetId) SendTo(other.NetId, new PlayerJoinedMsg(g.Info));
        }
        int items = inventory.ToData().Count;
        GD.Print(FormattableString.Invariant($"[server] '{name}' #{g.NetId} joined (id {hello.PlayerId}, colour {color}, game {hello.GameVersion}, identity {(who?.Foreign == true ? "own" : who?.Known == true ? "known" : "new")}, admin {_authority.Chat.IsAdmin(g.NetId)}) at ({x:0.0}, {z:0.0}) from {origin}, {items} inventory slots used; {GuestCount} guests"));
        PlayerJoined?.Invoke(g.Info);
        Changed?.Invoke();
        _authority.Chat.WelcomeAdmin(g.NetId); // 0.19: message of the day, admin list
    }

    void Refuse(Guest g, RejectMsg reject, string name)
    {
        GD.Print($"[server] #{g.NetId} rejected ({reject.Reason}): '{name}' – {reject.Text}");
        SendTo(g.NetId, reject);
        g.RejectedMsec = Time.GetTicksMsec();
        _peer.GetPeer(g.NetId)?.PeerDisconnectLater();
    }

    void HandleMove(Guest g, MoveState s)
    {
        if (g.HasSeq && s.Seq <= g.LastSeq) return;
        g.LastSeq = s.Seq;
        g.HasSeq = true;
        ulong now = Time.GetTicksMsec();
        if (_authority.ShipOf(g.NetId) is { } ship) // 0.40: aboard: the ship moves him (GameAuthority.Ships.cs)
        {
            (g.GoodX, g.GoodZ, g.Facing, g.GoodAtMsec) = (ship.X, ship.Z, s.Facing, now);
            var at = s with { X = ship.X, Z = ship.Z, Swimming = false };
            g.State = at;
            g.StateDirty = true;
            RemoteMoved?.Invoke(g.NetId, at);
            return;
        }
        double seconds = (now - g.GoodAtMsec) / 1000.0;
        bool ok = double.IsFinite(s.X) && double.IsFinite(s.Z) && _gen.InBounds(s.X, s.Z)
            && NetRules.MovePlausible(g.GoodX, g.GoodZ, s.X, s.Z, seconds, PlayerCharacter.RunSpeed * Math.Max(1.0, _authority.HeroFactor(g.NetId, HeroStats.MoveSpeed)) * WayRules.MaxPathSpeed); // 0.16: "Lauftempo"; 0.37: paths
        if (!ok)
        {
            // Packets already on their way after a correction are dropped quietly for a second.
            if (now - g.CorrectedAtMsec > 1000)
            {
                g.CorrectedAtMsec = now;
                g.Corrections++;
                SendTo(g.NetId, new CorrectionMsg(g.GoodX, g.GoodZ));
                double d = Math.Sqrt((s.X - g.GoodX) * (s.X - g.GoodX) + (s.Z - g.GoodZ) * (s.Z - g.GoodZ));
                GD.Print(FormattableString.Invariant($"[server] '{g.Info.Name}' #{g.NetId}: implausible move of {d:0.0} m in {seconds:0.00} s to ({s.X:0.0}, {s.Z:0.0}), corrected to ({g.GoodX:0.0}, {g.GoodZ:0.0})"));
            }
            return;
        }
        g.GoodX = s.X;
        g.GoodZ = s.Z;
        g.Facing = s.Facing;
        g.GoodAtMsec = now;
        g.State = s;
        g.StateDirty = true;
        _authority.UpdatePosition(g.NetId, s.X, s.Z, s.Swimming);
        RemoteMoved?.Invoke(g.NetId, s);
    }

    /// <summary>0.14: a defeated guest stands again at the town centre (HeroRespawnEvent moves the figure);
    /// the plausibility check starts from there and drops the moves still on their way for a second.</summary>
    void OnPlayerRespawned(int netId, double x, double z)
    {
        if (!_guests.TryGetValue(netId, out var g) || !g.Welcomed) return;
        ulong now = Time.GetTicksMsec();
        g.GoodX = x;
        g.GoodZ = z;
        g.GoodAtMsec = now;
        g.CorrectedAtMsec = now;
        g.StateDirty = true;
        _authority.RefreshInterest(netId); // 0.20: the area jumps with the hero (cave, settlement, town centre)
    }

    // ---------------------------------------------------------------- helpers

    void SaveGuest(Guest g)
    {
        if (!g.Welcomed || _save == null) return;
        var inventory = _authority.InventoryOf(g.NetId) ?? g.Inventory;
        var state = PlayerState.At(Math.Round(g.GoodX, 3), Math.Round(g.GoodZ, 3));
        state.Facing = g.Facing;
        state.Inventory = inventory?.ToSaveData(); // 0.36: with held craft ingredients
        state.Gear = inventory?.GearToData(); // 0.34
        state.Vitals = (_authority.VitalsOf(g.NetId) ?? g.Vitals)?.Clone();
        try
        {
            SaveSystem.SavePlayer(_save, g.Info.PlayerId, state);
        }
        catch (Exception e)
        {
            GD.PushError($"[server] saving player '{g.Info.Name}' failed: {e.Message}");
        }
    }

    /// <summary>Where a new guest appears: on dry land near the host's figure, or near the world spawn.</summary>
    (double X, double Z) SpawnPoint()
    {
        (double X, double Z) centre;
        if (_hostInfo != null && _hostState?.Invoke() is { } hs) centre = (hs.X, hs.Z);
        else centre = _spawn ??= _gen.FindSpawn();
        double start = _joinCounter * 1.3;
        for (int ring = 0; ring < 4; ring++)
        {
            double r = 2.5 + ring * 2.0;
            for (int i = 0; i < 12; i++)
            {
                double a = start + i * Math.PI / 6;
                double x = centre.X + Math.Cos(a) * r, z = centre.Z + Math.Sin(a) * r;
                if (_gen.InBounds(x, z) && _gen.Height(x, z) > 0.6f) return (x, z);
            }
        }
        return centre;
    }

    int SendTo(int netId, NetMessage msg)
    {
        if (_mp == null) return 0;
        using var prof = Profiler.Scope("net.send"); // 0.15 profiler
        bool movement = NetCodec.IsMovement(msg);
        byte[] bytes = NetCodec.Encode(msg);
        _mp.SendBytes(bytes, netId,
            movement ? MultiplayerPeer.TransferModeEnum.UnreliableOrdered : MultiplayerPeer.TransferModeEnum.Reliable, movement ? 1 : 0);
        if (_guests.TryGetValue(netId, out var g)) Count(g, bytes.Length);
        return bytes.Length;
    }

    // ---------------------------------------------------------------- 0.19 load test: traffic per guest

    /// <summary>Size of the last Welcome (the snapshot a joining client gets), bytes.</summary>
    public int LastWelcomeBytes { get; private set; }

    static void Count(Guest g, int bytes)
    {
        g.BytesOut += bytes;
        g.PacketsOut++;
    }

    /// <summary>Bytes and packets sent to every connected guest since the last call (then reset); for --server-stats.</summary>
    public List<(int NetId, long Bytes, long Packets)> TakeTraffic()
    {
        var list = new List<(int, long, long)>();
        foreach (var g in Active)
        {
            list.Add((g.NetId, g.BytesOut, g.PacketsOut));
            g.BytesOut = g.PacketsOut = 0;
        }
        return list;
    }

    void BroadcastMsg(NetMessage msg)
    {
        if (_mp == null) return;
        byte[] bytes = null;
        foreach (var g in Active)
        {
            bytes ??= NetCodec.Encode(msg);
            _mp.SendBytes(bytes, g.NetId, MultiplayerPeer.TransferModeEnum.Reliable, 0);
            Count(g, bytes.Length);
        }
    }

    /// <summary>0.49: the host changed the look of the own figure.</summary>
    public void SetHostLook(string skin)
    {
        if (_hostInfo == null) return;
        _hostInfo = _hostInfo with { Skin = HeroSkin.Clean(skin) };
        TellLook(_hostInfo);
    }

    void TellLook(PlayerInfo info)
    {
        RebuildPlayers();
        foreach (var other in Active)
            if (other.NetId != info.NetId) SendTo(other.NetId, new LookMsg(info.NetId, info.Skin));
        GD.Print($"[server] '{info.Name}' #{info.NetId} now wears {info.Skin}");
    }

    void RebuildPlayers()
    {
        var list = new List<PlayerInfo>();
        if (_hostInfo != null) list.Add(_hostInfo);
        list.AddRange(Active.OrderBy(g => g.JoinOrder).Select(g => g.Info));
        _players = list;
    }
}
