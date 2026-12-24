using System;
using System.Linq;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.World;

namespace Gnomeworks.Net;

// 0.49 joining step by step (ServerStatus49.cs): ask who the server is; a known server proves itself and gets the proof of
// my token, a new one gets a key of its own. Also: what the connecting screen says, and how long the server is silent.
public partial class NetClient
{
    /// <summary>Seconds without a status answer until the client says hello anyway (a server before 0.49 knows no question).</summary>
    const double StatusPatience = 4.0;
    /// <summary>Seconds from the hello to the world: a big world takes longer than a connection.</summary>
    const double WorldTimeout = 30.0;

    string _nonce, _askedAs, _proof;
    bool _helloSent;

    /// <summary>The server's answer of this attempt (null = none yet).</summary>
    public StatusMsg Status { get; private set; }
    /// <summary>The host was asked whether I may come in; the connect timeout stands still.</summary>
    public bool AwaitingHost { get; private set; }
    /// <summary>Slots of the server (the welcome, SlotsMsg).</summary>
    public int MaxPlayers { get; private set; } = NetConst.MaxPlayers;
    /// <summary>I am new here, but somebody was here under my name before.</summary>
    public bool NameKnown { get; private set; }

    /// <summary>Seconds since the server's last word while playing (movement packets come 20 times a second).</summary>
    public double SilentSeconds => State == Phase.Playing ? Math.Max(0, Time.GetTicksMsec() / 1000.0 - LastServerTimeAt) : 0;
    /// <summary>Seconds of silence after which the connection counts as lost.</summary>
    public static double SilenceLimit => NetTimeouts.MaxMs / 1000.0;

    double StepTimeout => State == Phase.Handshake && _helloSent ? NetTimeouts.Step(WorldTimeout) : NetTimeouts.Step(ConnectTimeout);

    /// <summary>What the connecting screen says about the current step.</summary>
    public string StepText => State switch
    {
        Phase.Resolving => "Die Adresse wird gesucht …",
        Phase.Handshake when AwaitingHost => "Der Host wird gefragt, ob du mitspielen darfst …",
        Phase.Handshake when _helloSent => "Verbunden. Die Welt wird geladen …",
        Phase.Handshake => "Verbunden. Der Server meldet sich …",
        _ => "Verbindung wird aufgebaut …",
    };

    void StartJoin49()
    {
        Status = null;
        AwaitingHost = NameKnown = _helloSent = false;
        _nonce = _askedAs = _proof = null;
        FailFit = FitKind.Ok;
        FailReason = null;
        EndKind = null;
    }

    static ClientSecrets Secrets => GameSettings.Current.Secrets;

    void AskStatus(string serverId = null)
    {
        _nonce = ServerProof.NewNonce();
        _askedAs = Secrets.Known(serverId ?? Secrets.ServerAt(_host, _port))?.PlayerId;
        SendReliable(new StatusAskMsg(_nonce, _askedAs));
    }

    void PollJoin49()
    {
        if (_helloSent || Status != null || _elapsed < StatusPatience) return;
        GD.Print($"[net] {Address}: no status answer, hello without a key");
        _helloSent = true;
        _elapsed = 0;
        SendReliable(new HelloMsg(NetConst.ProtocolVersion, SaveSystem.GameVersion(), _playerId, null, _name));
    }

    void HandleStatus(StatusMsg s)
    {
        if (Status != null && _helloSent && _proof == null && _key != null) return; // already on its way
        Status = s;
        var fit = JoinFit.Check(SaveSystem.GameVersion(), NetConst.ProtocolVersion, WorldGenerator.Version, JoinFit.LocalData, s.GameVersion, s.Protocol, s.Generator, s.Data);
        if (!fit.Ok)
        {
            FailFit = fit.Kind;
            Fail(fit.Text);
            return;
        }
        var known = Secrets.Known(s.ServerId);
        if (known is { } me)
        {
            if (_askedAs != me.PlayerId)
            {
                GD.Print($"[net] {Address}: server {Short(s.ServerId)} is known from another address, asking for its proof");
                AskStatus(s.ServerId);
                return;
            }
            if (ServerProof.Same(s.Proof, ServerProof.Server(me.Token, _nonce, s.Nonce)))
            {
                _playerId = me.PlayerId;
                _proof = ServerProof.Client(me.Token, _nonce, s.Nonce);
                _password ??= Secrets.PasswordForServer(s.ServerId);
            }
            else GD.Print($"[net] {Address}: server {Short(s.ServerId)} could not prove who it is, joining as a new player");
        }
        if (_proof == null) _key = Secrets.KeyForServer(s.ServerId, _host, _port);
        SendHello();
        GD.Print($"[net] hello sent to {Address} (server {Short(s.ServerId)}, {(_proof != null ? "known" : "new")})");
    }

    static string Short(string id) => id is { Length: > 8 } ? id[..8] : id;

    void SendHello()
    {
        _helloSent = true;
        _elapsed = 0;
        SendReliable(new HelloMsg(NetConst.ProtocolVersion, SaveSystem.GameVersion(), _playerId, _proof == null ? _key : null, _name, _password, GameSettings.Current.Skin,
            _proof, JoinFit.LocalData, WorldGenerator.Version));
    }

    void FailRejected(RejectMsg r)
    {
        FailReason = r.Reason;
        FailFit = r.Fit;
        // A server before 0.49 cannot say who has to update; its text names protocols only.
        if (r.Reason == RejectReason.Version && r.Fit == FitKind.Ok && Status == null)
        {
            FailFit = FitKind.HostOlder;
            Fail($"Der Host muss aktualisieren: Er spielt noch mit einer älteren Version, du hast schon Version {SaveSystem.GameVersion()}.");
            return;
        }
        Fail(r.Text);
    }

    void RememberServer(WelcomeMsg w)
    {
        MaxPlayers = w.Server?.MaxPlayers ?? NetConst.MaxPlayers;
        NameKnown = w.Server?.NameKnown == true;
        if (w.Server == null) return;
        if (Secrets.Remember(w.Server, _self.PlayerId, _proof == null ? _key : null, w.World.Name, _host, _port, DateTime.UtcNow) is { } problem)
            GD.PushWarning($"[net] the server could not be remembered: {problem}");
    }
}
