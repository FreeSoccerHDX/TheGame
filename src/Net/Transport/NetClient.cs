using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.World;

namespace Gnomeworks.Net;

/// <summary>Everything Main needs to start playing in someone else's world (built from the Welcome).</summary>
public sealed class ClientGame
{
    public WorldInfo World { get; init; }
    public WorldGenerator Generator { get; init; }
    /// <summary>Mirrored shared state; <c>Session.Actions</c> is the <see cref="Mirror"/>.</summary>
    public WorldSession Session { get; init; }
    public ClientMirror Mirror { get; init; }
    /// <summary>Start position, facing and camera of the own figure.</summary>
    public PlayerState Player { get; init; }
    public PlayerInfo Self { get; init; }
    /// <summary>"host:port" as typed (for the loading screen and logs).</summary>
    public string Address { get; init; }
    public string ServerVersion { get; init; }
}

/// <summary>
/// Client side of a multiplayer session: connects (with timeout and cancel), does the handshake,
/// builds the <see cref="ClientGame"/> from the Welcome, then mirrors the server: events go to the
/// <see cref="ClientMirror"/>, other players' movement to <c>WorldView.Remotes</c>, the own figure's
/// state goes to the server 20 times a second, and the world clock follows the server's.
/// </summary>
public partial class NetClient : Node, IPlayerDirectory
{
    public enum Phase { Idle, Resolving, Connecting, Handshake, Playing, Closed }

    /// <summary>Seconds until a connection attempt without Welcome gives up.</summary>
    public const double ConnectTimeout = 8.0;
    const double PingInterval = 2.0;
    const double HeartbeatInterval = 0.5;

    sealed class RemoteTrack
    {
        public MoveState State;
        public int Updates;
        public double FirstX, FirstZ, MaxDistance;
    }

    ENetMultiplayerPeer _peer;
    SceneMultiplayer _mp;
    string _host;
    int _port;
    string _name;
    string _playerId;
    /// <summary>0.43: this player's secret key for the server (ClientSecrets); the server binds the PlayerId to it.</summary>
    string _key;
    string _password;
    int _resolveId = -1;
    string _ip; // 0.49
    double _elapsed;
    WorldView _view;
    PlayerInfo _self;
    List<PlayerInfo> _players = new();
    readonly Dictionary<int, int> _pings = new();
    readonly Dictionary<int, RemoteTrack> _remotes = new();
    double _sendTime;
    double _sinceSent;
    double _pingTime;
    uint _seq;
    MoveState? _lastSent;
    double _serverTime;
    double _serverTimeAt;
    int _rtt = -1;

    /// <summary>
    /// 0.37: the server's game time and simulation tick as last received (MovesMsg, NetConst.StateRate a second; the
    /// welcome before), without any extrapolation, and the wall second it arrived (Time.GetTicksMsec). Tests on a client
    /// measure in this clock (Main.TestClock), so a lagging server or client does not change a measured duration.
    /// </summary>
    public double LastServerTime { get; private set; } = double.NaN;
    public long LastServerTick { get; private set; } = -1;
    public double LastServerTimeAt { get; private set; }
    /// <summary>0.37: the clock extrapolation runs at most this far past the last server time (a lagging server is not overtaken).</summary>
    const double MaxExtrapolation = 0.5;

    public Phase State { get; private set; } = Phase.Idle;
    public ClientGame Game { get; private set; }
    /// <summary>"host:port" of the current or last attempt.</summary>
    public string Address => $"{_host}:{_port}";

    /// <summary>The handshake succeeded; Main starts the client game.</summary>
    public event Action<ClientGame> Welcomed;
    /// <summary>Joining failed before the Welcome (German text for the player).</summary>
    public event Action<string> Failed;
    /// <summary>0.49: with <see cref="Failed"/>: who has to update (Ok = that was not the reason), and the refusal itself (null = none).</summary>
    public FitKind FailFit { get; private set; }
    public RejectReason? FailReason { get; private set; }
    /// <summary>0.49: with <see cref="Disconnected"/>: how the server ended it (ByeKinds; null = the connection broke).</summary>
    public string EndKind { get; private set; }
    /// <summary>0.42: the server asks for its password (wrong = the last one was wrong, seconds left, wrong tries left); answer with <see cref="SubmitPassword"/>.</summary>
    public event Action<bool, int, int> PasswordRequested;
    /// <summary>0.42: waiting for the player to type the password (the connect timeout stands still).</summary>
    public bool AwaitingPassword { get; private set; }
    /// <summary>0.42: the password sent with the last Hello (null = none); after the Welcome the one that was right.</summary>
    public string Password => _password;
    /// <summary>0.42: how often the server asked for the password in this attempt.</summary>
    public int PasswordAsks { get; private set; }
    /// <summary>0.42: the Welcome came with mods that do not fit: what to switch on/off here to fit (null = no such fix).</summary>
    public List<ModChoice> ModFix { get; private set; }
    /// <summary>0.42: the server's mods of that Welcome (with <see cref="ModFix"/>).</summary>
    public List<ModRef> ServerMods { get; private set; }
    /// <summary>The connection ended while playing (German reason for the player).</summary>
    public event Action<string> Disconnected;
    public event Action<PlayerInfo> PlayerJoined;
    public event Action<PlayerInfo, string> PlayerLeft;
    /// <summary>The server moved the own figure back to (x, z).</summary>
    public event Action<double, double> Corrected;
    public event Action Changed;

    public int LocalNetId => _self?.NetId ?? 0;
    public IReadOnlyList<PlayerInfo> Players => _players;

    /// <summary>0.49: tells the server the hero's new look.</summary>
    public void SendLook(string skin)
    {
        if (State == Phase.Playing) SendReliable(new LookMsg(LocalNetId, skin));
    }
    public int Corrections { get; private set; }

    public int PingMs(int netId)
    {
        if (netId == LocalNetId) return _rtt;
        return _pings.TryGetValue(netId, out int ms) ? ms : -1;
    }

    /// <summary>Starts connecting to host:port. Raises Welcomed or Failed later.</summary>
    public void Connect(string host, int port, string playerName, string playerId, string key, string password = null)
    {
        Close();
        _host = (host ?? "").Trim();
        _port = port;
        _name = NetRules.CleanName(playerName);
        _playerId = playerId;
        _key = key;
        _password = string.IsNullOrEmpty(password) ? null : password; // 0.19
        AwaitingPassword = false;
        PasswordAsks = 0;
        ModFix = null;
        ServerMods = null;
        _elapsed = 0;
        StartJoin49(); // NetClient.Join49.cs
        Game = null;
        _self = null;
        _players = new List<PlayerInfo>();
        _pings.Clear();
        _remotes.Clear();
        _rtt = -1;
        ProcessMode = ProcessModeEnum.Always;
        GD.Print($"[net] connecting to {Address} as '{_name}'");
        if (_name.Length == 0)
        {
            Fail("Bitte einen Spielernamen eingeben.");
            return;
        }
        if (_host.IsValidIPAddress())
        {
            StartPeer(_host);
            return;
        }
        State = Phase.Resolving;
        _resolveId = IP.ResolveHostnameQueueItem(_host, IP.Type.Any);
        if (_resolveId < 0) Fail($"Die Adresse „{_host}“ kann nicht aufgelöst werden.");
    }

    /// <summary>0.42: the password typed into the dialog: the Hello goes again with it.</summary>
    public void SubmitPassword(string password)
    {
        if (!AwaitingPassword || State != Phase.Handshake) return;
        AwaitingPassword = false;
        _password = password ?? "";
        _elapsed = 0;
        SendHello();
        GD.Print($"[net] password sent to {Address}");
    }

    /// <summary>"Abbrechen" while connecting: closes quietly, no events.</summary>
    public void Cancel()
    {
        if (State is Phase.Resolving or Phase.Connecting or Phase.Handshake) GD.Print($"[net] connecting to {Address} cancelled");
        Close();
    }

    /// <summary>Leaves the world on purpose: says goodbye to the server and closes. No events.</summary>
    public void Disconnect(string reason = "Spiel verlassen")
    {
        if (_peer != null && State is Phase.Handshake or Phase.Playing)
        {
            SendReliable(new ByeMsg(reason));
            GD.Print($"[net] disconnected from {Address}: {reason}");
            Close(graceful: true);
            return;
        }
        Close();
    }

    /// <summary>The client game's world view is ready: other players get figures, the own figure its colour and state updates.</summary>
    public void Attach(WorldView view)
    {
        _view = view;
        if (view?.Remotes != null)
        {
            foreach (var p in _players)
            {
                if (p.NetId == LocalNetId) continue;
                view.Remotes.Add(p);
                if (_remotes.TryGetValue(p.NetId, out var t)) view.Remotes.Apply(p.NetId, t.State);
            }
        }
        if (_self != null) view?.Player?.SetColorIndex(_self.ColorIndex);
    }

    public void Detach() => _view = null;

    /// <summary>Latest movement state received for another player, with the number of updates and how far it moved from the first one.</summary>
    public bool TryGetRemote(int netId, out MoveState state, out int updates, out double moved)
    {
        state = default;
        updates = 0;
        moved = 0;
        if (!_remotes.TryGetValue(netId, out var t)) return false;
        state = t.State;
        updates = t.Updates;
        moved = t.MaxDistance;
        return true;
    }

    public override void _ExitTree() => Disconnect("Spiel beendet");

    // ---------------------------------------------------------------- loop

    public override void _Process(double delta)
    {
        using var prof = Gnomeworks.Game.Profiler.Scope("net.client"); // 0.15 profiler
        switch (State)
        {
            case Phase.Resolving:
                PollResolve();
                break;
            case Phase.Idle:
            case Phase.Closed:
                return;
        }
        if ((State is Phase.Resolving or Phase.Connecting or Phase.Handshake) && !AwaitingPassword && !AwaitingHost) // 0.42: the server's own limit counts while the player types
        {
            _elapsed += delta;
            if (State == Phase.Handshake) PollJoin49();
            if (_elapsed > StepTimeout)
            {
                Fail(State == Phase.Handshake ? $"{Address} hat sich gemeldet, die Welt kam aber nicht an. Versuch es gleich noch einmal."
                    : State == Phase.Resolving
                    ? $"Die Adresse „{_host}“ antwortet nicht."
                    : $"Keine Antwort von {Address}. Läuft dort ein Server, und ist der Port freigegeben?");
                return;
            }
        }
        _mp?.Poll();
        if (State != Phase.Playing || Game == null) return;

        // World clock: last server time plus the time since it arrived.
        double now = Time.GetTicksMsec() / 1000.0;
        double estimate = _serverTime + Math.Clamp(now - _serverTimeAt, 0, MaxExtrapolation); // 0.37: bounded
        var changes = Game.Session.Changes;
        double before = changes.Now;
        changes.Now = Math.Abs(estimate - changes.Now) > 2.0 ? estimate : Math.Max(changes.Now, estimate);
        // World time between TimeEvents (stage 29). 0.37: by the server's game time, not the frame time (a lagging server
        // runs slower than the wall clock; at most a second per frame, a resync jump is left to the next TimeEvent).
        Game.Session.Clock?.Advance(Math.Clamp(changes.Now - before, 0, 1));

        _sendTime += delta;
        _sinceSent += delta;
        double step = 1.0 / NetConst.StateRate;
        if (_sendTime >= step)
        {
            _sendTime = Math.Min(_sendTime - step, step);
            SendOwnState();
        }
        _pingTime += delta;
        if (_pingTime >= PingInterval)
        {
            _pingTime = 0;
            SendReliable(new PingMsg((long)Time.GetTicksMsec()));
        }
    }

    void SendOwnState()
    {
        var player = _view?.Player;
        if (player == null || !IsInstanceValid(player)) return;
        var state = player.CaptureMoveState(0);
        if (_lastSent is { } last && !NetRules.MoveDiffers(state, last) && _sinceSent < HeartbeatInterval) return;
        state = state with { Seq = ++_seq };
        _lastSent = state;
        _sinceSent = 0;
        _mp?.SendBytes(NetCodec.Encode(new MoveMsg(state)), NetConst.HostNetId, MultiplayerPeer.TransferModeEnum.UnreliableOrdered, 1);
    }

    void PollResolve()
    {
        var status = IP.GetResolveItemStatus(_resolveId);
        if (status == IP.ResolverStatus.Waiting) return;
        string ip = status == IP.ResolverStatus.Done ? IP.GetResolveItemAddress(_resolveId) : "";
        IP.EraseResolveItem(_resolveId);
        _resolveId = -1;
        if (string.IsNullOrEmpty(ip))
        {
            Fail($"Die Adresse „{_host}“ wurde nicht gefunden.");
            return;
        }
        StartPeer(ip);
    }

    void StartPeer(string ip)
    {
        var peer = new ENetMultiplayerPeer();
        var err = peer.CreateClient(ip, _port);
        if (err != Error.Ok)
        {
            Fail($"Verbindung zu {Address} nicht möglich ({err}).");
            return;
        }
        _peer = peer;
        _elapsed = 0; // 0.49: every step has its own limit
        // Polled by this node (not registered in the scene tree); raw packets still need a root path.
        _mp = new SceneMultiplayer { ServerRelay = false, AllowObjectDecoding = false, RootPath = IsInsideTree() ? GetPath() : "/root" };
        _mp.MultiplayerPeer = _peer;
        _mp.ConnectedToServer += OnConnected;
        _mp.ConnectionFailed += OnConnectionFailed;
        _mp.ServerDisconnected += OnServerDisconnected;
        _mp.PeerPacket += OnPacket;
        State = Phase.Connecting;
        if (ip != _host) GD.Print($"[net] {_host} resolved to {ip}");
    }

    void OnConnected()
    {
        State = Phase.Handshake;
        _peer.GetPeer(NetConst.HostNetId)?.SetTimeout(NetTimeouts.Limit, NetTimeouts.MinMs, NetTimeouts.MaxMs);
        _elapsed = 0;
        GD.Print($"[net] connected to {Address}");
        AskStatus(); // 0.49: first who is there, then the hello (NetClient.Join49.cs)
    }

    void OnConnectionFailed() => Fail($"Keine Verbindung zu {Address} möglich. Läuft dort ein Server?");

    void OnServerDisconnected()
    {
        if (State == Phase.Playing) Lose("Die Verbindung zum Server ist abgebrochen.", null);
        else Fail("Der Server hat die Verbindung beendet.");
    }

    void OnPacket(long id, byte[] packet)
    {
        using var prof = Profiler.Scope("net.apply"); // 0.15 profiler: decode and apply
        if (!NetCodec.TryDecode(packet, out var msg, out string error))
        {
            GD.PushWarning($"[net] unreadable packet ({packet.Length} bytes): {error}");
            return;
        }
        if (Profiler.Enabled) Profiler.ClientReceived(packet.Length, msg is EventMsg, msg is MovesMsg);
        if (State == Phase.Handshake)
        {
            switch (msg)
            {
                case StatusMsg status: // 0.49
                    HandleStatus(status);
                    break;
                case JoinWaitMsg: // 0.49
                    AwaitingHost = true;
                    GD.Print($"[net] {Address}: waiting to be let in");
                    break;
                case WelcomeMsg w:
                    HandleWelcome(w);
                    break;
                case PasswordAskMsg ask: // 0.42
                    AwaitingPassword = true;
                    PasswordAsks++;
                    GD.Print($"[net] {Address} asks for the password (wrong {ask.Wrong}, {ask.Seconds} s, {ask.TriesLeft} tries left)");
                    PasswordRequested?.Invoke(ask.Wrong, ask.Seconds, ask.TriesLeft);
                    break;
                case RejectMsg r:
                    AwaitingPassword = AwaitingHost = false;
                    GD.Print($"[net] rejected ({r.Reason}): {r.Text}");
                    FailRejected(r); // 0.49
                    break;
                case ByeMsg b:
                    Fail(b.Reason);
                    break;
            }
            return;
        }
        if (State != Phase.Playing) return;
        switch (msg)
        {
            case MovesMsg m:
                HandleMoves(m);
                break;
            case EventMsg { Event: not null } e:
                Game.Mirror.Deliver(e.Event);
                break;
            case PlayerJoinedMsg j:
                if (_players.Any(p => p.NetId == j.Player.NetId)) break;
                _players.Add(j.Player);
                _view?.Remotes?.Add(j.Player);
                GD.Print($"[net] '{j.Player.Name}' #{j.Player.NetId} joined (colour {j.Player.ColorIndex})");
                PlayerJoined?.Invoke(j.Player);
                Changed?.Invoke();
                break;
            case LookMsg look: // 0.49
                int at = _players.FindIndex(p => p.NetId == look.NetId);
                if (at < 0) break;
                _players[at] = _players[at] with { Skin = HeroSkin.Clean(look.Skin) };
                if (look.NetId != LocalNetId) _view?.Remotes?.Add(_players[at]);
                GD.Print($"[net] '{_players[at].Name}' now wears {_players[at].Skin}, figure {_view?.Remotes?.LookOf(look.NetId)}");
                break;
            case PlayerLeftMsg l:
                var gone = _players.FirstOrDefault(p => p.NetId == l.NetId);
                if (gone == null) break;
                _players.Remove(gone);
                _remotes.Remove(l.NetId);
                _pings.Remove(l.NetId);
                _view?.Remotes?.Remove(l.NetId);
                GD.Print($"[net] '{gone.Name}' #{gone.NetId} left ({l.Reason})");
                PlayerLeft?.Invoke(gone, l.Reason);
                Changed?.Invoke();
                break;
            case CorrectionMsg c:
                Corrections++;
                var player = _view?.Player;
                if (player != null && IsInstanceValid(player)) player.ApplyCorrection(c.X, c.Z);
                _lastSent = null;
                GD.Print(FormattableString.Invariant($"[net] position corrected by the server to ({c.X:0.0}, {c.Z:0.0})"));
                Corrected?.Invoke(c.X, c.Z);
                break;
            case SlotsMsg slots: // 0.49
                MaxPlayers = slots.MaxPlayers;
                Changed?.Invoke();
                break;
            case PongMsg p:
                _rtt = (int)Math.Max(0, (long)Time.GetTicksMsec() - p.Stamp);
                Profiler.ClientRttMs = _rtt; // 0.15 tick overlay of a client
                if (p.Pings != null)
                {
                    foreach (var ping in p.Pings) _pings[ping.NetId] = ping.Ms;
                }
                Changed?.Invoke();
                break;
            case ByeMsg b:
                Lose(string.IsNullOrWhiteSpace(b.Reason) ? "Der Server hat die Verbindung beendet." : b.Reason, b.Kind ?? ByeKinds.Closed);
                break;
        }
    }

    void HandleWelcome(WelcomeMsg w)
    {
        var info = w.World;
        if (info == null || w.Player == null || info.Width <= 0 || info.Height <= 0)
        {
            Fail("Ungültige Antwort des Servers.");
            return;
        }
        if (ModCompat.Explain(w.Snapshot?.Mods, ModRegistry.Active, Gnomeworks.Core.ModLoader.InstalledRefs) is { } modProblem) // 0.18: exact mod and versions
        {
            ServerMods = w.Snapshot?.Mods?.ToList() ?? new List<ModRef>();
            ModFix = ModCompat.FixFor(w.Snapshot?.Mods, ModRegistry.Active, Gnomeworks.Core.ModLoader.InstalledRefs); // 0.42: "Mods passend machen und verbinden"
            Fail(modProblem); // stage 5: same data mods as the server, or no join
            return;
        }
        if (AssetRules.Mismatch(w.Snapshot?.AssetPacks, AssetPackRegistry.Active) is { } assetProblem)
        {
            Fail(assetProblem); // 0.18: same asset packs (version and content hash) as the server, or no join
            return;
        }
        AwaitingHost = false;

        var balancing = Balancing.Current;
        double serverNow = w.Snapshot?.Now ?? w.ServerTime;
        // Regrowth is computed locally from the mirrored states: same settings as the server.
        var changes = new WorldChanges(info.Seed)
        {
            RegenMultiplier = info.RegenMultiplier,
            Unlimited = info.Unlimited,
            Now = serverNow,
        };
        var piles = new PileStore();
        var inventory = new Inventory(balancing.InventorySlots);
        if (w.Player.Inventory != null) inventory.LoadData(w.Player.Inventory);
        inventory.LoadGear(w.Player.Gear); // 0.34
        var vitals = w.Player.Vitals?.Clone() ?? new PlayerVitals();
        var crafting = new CraftQueue();
        var buildings = new BuildingStore();
        var session = new WorldSession(changes, piles, inventory) { Vitals = vitals, Crafting = crafting, Buildings = buildings };
        var mirror = new ClientMirror(changes, piles, inventory, w.NetId, cmd => SendReliable(new CommandMsg(cmd)))
        {
            Vitals = vitals,
            Crafting = crafting,
            Buildings = buildings,
            Clock = new WorldClock(info.Seed, WorldClock.StartHour, balancing.DayMinutes),
        };
        session.Clock = mirror.Clock;
        session.Units = mirror.Units; // 0.11: worker units
        if (w.Snapshot != null) mirror.ApplySnapshot(w.Snapshot);
        session.Village = mirror.Village; // 0.11
        session.Tech = mirror.Tech; // 0.12
        session.Terrain = mirror.Terrain; // 0.14: ramps (also applied to the generator below)
        session.Caves = mirror.Caves; // 0.16: cave states
        session.Factions = mirror.Factions; // 0.17: NPC factions
        session.Boats = mirror.Boats; // 0.40: boats
        session.Teams = mirror.Teams; // 0.19: player factions
        session.Runes = mirror.Runes; // 0.16: rune slots
        session.Progress = mirror.Progress; // 0.16: experience, skills, equipment
        session.WorldEvents = mirror.WorldEvents; // 0.17: event log and buffs
        session.NeedsEnabled = mirror.NeedsEnabled;
        session.NightRest = mirror.NightRest; // 0.51
        session.Entities = EntityStore.FromList(w.Snapshot?.Entities);
        session.Actions = mirror;

        var start = PlayerState.At(w.Player.X, w.Player.Z);
        start.Facing = w.Player.Facing;
        start.Inventory = w.Player.Inventory;
        start.Gear = w.Player.Gear;
        start.Vitals = vitals.Clone();

        _players = w.Players?.ToList() ?? new List<PlayerInfo>();
        _self = _players.FirstOrDefault(p => p.NetId == w.NetId) ?? new PlayerInfo(w.NetId, "", _name, 1);
        if (!_players.Contains(_self)) _players.Add(_self);
        _serverTime = w.ServerTime;
        _serverTimeAt = Time.GetTicksMsec() / 1000.0;
        LastServerTime = w.Snapshot?.Now ?? w.ServerTime; // 0.37
        LastServerTick = w.Snapshot?.Tick ?? -1;
        LastServerTimeAt = _serverTimeAt;
        _seq = 0;
        _lastSent = null;
        Game = new ClientGame
        {
            World = info,
            Generator = new WorldGenerator(info.Seed, info.Width, info.Height, MapTypes.Parse(info.MapType), info.LandBridges) { Edits = mirror.Terrain },
            Session = session,
            Mirror = mirror,
            Player = start,
            Self = _self,
            Address = Address,
            ServerVersion = w.GameVersion,
        };
        RememberServer(w); // 0.49
        State = Phase.Playing;
        GD.Print(FormattableString.Invariant($"[net] welcome: #{w.NetId} '{_self.Name}' colour {_self.ColorIndex} in '{info.Name}' (seed {info.Seed}, {info.Width}x{info.Height}, map {MapTypes.Key(MapTypes.Parse(info.MapType))}, server {w.GameVersion}) at ({w.Player.X:0.0}, {w.Player.Z:0.0})"));
        GD.Print(FormattableString.Invariant($"[net]   {_players.Count} players, {w.Snapshot?.Nodes.Count ?? 0} changed nodes, {w.Snapshot?.Piles.Count ?? 0} piles, server time {w.ServerTime:0.0} s"));
        Welcomed?.Invoke(Game);
        Changed?.Invoke();
    }

    void HandleMoves(MovesMsg m)
    {
        if (m.Moves == null) return;
        double now = Time.GetTicksMsec() / 1000.0;
        _serverTime = m.ServerTime + Math.Max(0, _rtt) / 2000.0;
        _serverTimeAt = now;
        if (m.ServerTick >= LastServerTick) // 0.37 (unreliable channel: an older packet does not move the clock back)
        {
            LastServerTime = m.ServerTime;
            LastServerTick = m.ServerTick;
            LastServerTimeAt = now;
        }
        foreach (var move in m.Moves)
        {
            if (move.NetId == LocalNetId) continue;
            if (!_remotes.TryGetValue(move.NetId, out var t))
            {
                t = new RemoteTrack { FirstX = move.State.X, FirstZ = move.State.Z };
                _remotes[move.NetId] = t;
            }
            else if (move.State.Seq < t.State.Seq && move.NetId != NetConst.HostNetId) continue;
            t.State = move.State;
            t.Updates++;
            double dx = move.State.X - t.FirstX, dz = move.State.Z - t.FirstZ;
            t.MaxDistance = Math.Max(t.MaxDistance, Math.Sqrt(dx * dx + dz * dz));
            _view?.Remotes?.Apply(move.NetId, move.State);
        }
    }

    // ---------------------------------------------------------------- helpers

    void SendReliable(NetMessage msg)
    {
        if (_mp == null || _peer == null) return;
        if (_peer.GetConnectionStatus() != MultiplayerPeer.ConnectionStatus.Connected) return;
        _mp.SendBytes(NetCodec.Encode(msg), NetConst.HostNetId, MultiplayerPeer.TransferModeEnum.Reliable, 0);
    }

    void Fail(string text)
    {
        GD.Print($"[net] join failed: {text}");
        Close();
        Failed?.Invoke(text);
    }

    void Lose(string text, string kind)
    {
        EndKind = kind;
        GD.Print($"[net] connection lost: {text}");
        Close();
        Disconnected?.Invoke(text);
    }

    /// <param name="graceful">Wait (at most 300 ms) until the server acknowledged what was sent (the Bye).</param>
    void Close(bool graceful = false)
    {
        if (_resolveId >= 0)
        {
            IP.EraseResolveItem(_resolveId);
            _resolveId = -1;
        }
        if (_mp != null)
        {
            _mp.ConnectedToServer -= OnConnected;
            _mp.ConnectionFailed -= OnConnectionFailed;
            _mp.ServerDisconnected -= OnServerDisconnected;
            _mp.PeerPacket -= OnPacket;
        }
        if (_peer != null)
        {
            if (graceful) EnetClose.Graceful(_peer, new[] { NetConst.HostNetId });
            else _peer.Close();
        }
        if (_mp != null) _mp.MultiplayerPeer = null;
        _peer = null;
        _mp = null;
        _view = null;
        if (State != Phase.Idle) State = Phase.Closed;
    }
}
