using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.World;

namespace Gnomeworks.Net;

// 0.49 before the login: the status answer (server list, first step of a join; ServerStatus49.cs), who may join
// (ServerAccess: open, ask, list), and the number of slots the host may change while the world is open.
public partial class NetServer
{
    /// <summary>Seconds a waiting player gets until somebody answered (tests: --ask-seconds).</summary>
    public double AskSeconds { get; set; } = ServerAccess.AskSeconds;

    public int MaxPlayers => _maxPlayers;

    /// <summary>The host changes the slots: nobody is thrown out, but nobody new comes in above the number.</summary>
    public void SetMaxPlayers(int count)
    {
        count = Math.Clamp(count, 1, 64);
        if (count == _maxPlayers) return;
        _maxPlayers = count;
        GD.Print($"[server] slots: {count}");
        BroadcastMsg(new SlotsMsg(count));
        Changed?.Invoke();
    }

    void HandleStatusAsk(Guest g, StatusAskMsg ask)
    {
        if (!ServerProof.IsNonce(ask.Nonce)) return;
        g.ClientNonce = ask.Nonce;
        g.ServerNonce = ServerProof.NewNonce();
        // The proof only for a player this server knows; it says nothing about the token.
        string proof = NetRules.IsValidPlayerId(ask.PlayerId) && Identities.Players.ContainsKey(ask.PlayerId)
            ? ServerProof.Server(Identities.TokenOf(ask.PlayerId), g.ClientNonce, g.ServerNonce) : null;
        var config = _authority.Chat.Admin?.Config;
        SendTo(g.NetId, new StatusMsg(Identities.ServerId, _save.Meta.Name, SaveSystem.GameVersion(), NetConst.ProtocolVersion, JoinFit.LocalData,
            WorldGenerator.Version, _players.Count, _maxPlayers, !string.IsNullOrEmpty(config?.Password), ServerAccess.Clean(config?.Access), g.ServerNonce, proof));
    }

    /// <summary>The last check of a hello: true = come in; else the player waits for the host or is refused.</summary>
    bool MayEnter(Guest g, HelloMsg hello)
    {
        string access = ServerAccess.Clean(_authority.Chat.Admin?.Config?.Access);
        if (access == ServerAccess.Open || _authority.Chat.Admin.IsAllowed(hello.PlayerId)) return true;
        if (access == ServerAccess.List)
        {
            Refuse(g, new RejectMsg(RejectReason.Access, ServerAccess.TextList), hello.Name);
            return false;
        }
        g.Waiting = hello;
        g.WaitInfo = new PlayerInfo(g.NetId, hello.PlayerId, NetRules.CleanName(hello.Name), 0);
        g.WaitingMsec = Time.GetTicksMsec();
        GD.Print($"[server] #{g.NetId} '{g.WaitInfo.Name}' waits to be let in");
        SendTo(g.NetId, new JoinWaitMsg((int)Math.Round(AskSeconds)));
        _authority.Chat.SendJoinRequests();
        return false;
    }

    /// <summary>Players at the door (IServerControl.Waiting).</summary>
    public IReadOnlyList<PlayerInfo> Waiting => _guests.Values.Where(g => g.Waiting != null && !g.Gone && g.RejectedMsec == 0).Select(g => g.WaitInfo).ToList();

    /// <summary>The host's answer; a yes runs all checks again (slots and names may have changed meanwhile).</summary>
    public bool AnswerJoin(int netId, bool allow)
    {
        if (!_guests.TryGetValue(netId, out var g) || g.Waiting == null || g.Gone || g.RejectedMsec > 0) return false;
        if (!allow)
        {
            EndWaiting(g, new RejectMsg(RejectReason.Access, ServerAccess.TextDenied));
            return true;
        }
        var hello = g.Waiting;
        g.Waiting = null;
        HandleHello(g, hello);
        _authority.Chat.SendJoinRequests();
        return true;
    }

    void EndWaiting(Guest g, RejectMsg reject)
    {
        string name = g.WaitInfo?.Name;
        g.Waiting = null;
        Refuse(g, reject, name);
        _authority.Chat.SendJoinRequests();
    }

    /// <summary>Remote address of a player (IServerControl.AddressOf).</summary>
    public string AddressOf(int netId) => _guests.TryGetValue(netId, out var g) ? g.Ip : null;
}
