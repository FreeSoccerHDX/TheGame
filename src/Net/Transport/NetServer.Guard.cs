using System;
using System.Linq;
using Godot;

namespace Gnomeworks.Net;

// 0.43 server hardening (ConnectionGuard.cs): packet sizes, unanswered connections per address, password lockout per
// address, spam limits per player. Network protection uses the server's wall clock (Time.GetTicksMsec).
public partial class NetServer
{
    /// <summary>0.43: the protection rules (tests: --guard-loopback limits local connections too).</summary>
    public ConnectionGuard Guard { get; } = new();

    static double GuardNow => Time.GetTicksMsec() / 1000.0;

    /// <summary>A new connection: false (and closed) when its address already has too many connections logging in.</summary>
    bool GuardConnect(Guest g)
    {
        int pending = _guests.Values.Count(o => o != g && !o.Welcomed && !o.Gone && o.RejectedMsec == 0 && o.Waiting == null && o.Ip == g.Ip);
        if (Guard.AllowPending(g.Ip, pending)) return true;
        GD.Print($"[guard] #{g.NetId} from {g.Ip}: {pending} connections of this address are still logging in, closed");
        _guests.Remove(g.NetId);
        _peer.DisconnectPeer(g.NetId); // not forced: the client learns at once
        return false;
    }

    /// <summary>Packet size check before decoding: false (and closed) for a packet above the limit.</summary>
    bool GuardPacket(Guest g, byte[] packet)
    {
        if (!g.Welcomed && ++g.PreLoginPackets > ConnectionGuard.MaxPreLoginPackets)
        {
            GD.Print($"[guard] #{g.NetId} from {g.Ip}: {g.PreLoginPackets} packets before the login, connection closed");
            CloseForGuard(g, null);
            return false;
        }
        int limit = ConnectionGuard.PacketLimit(g.Welcomed);
        if (packet.Length <= limit) return true;
        GD.Print($"[guard] #{g.NetId} from {g.Ip}: packet of {packet.Length} bytes {(g.Welcomed ? "" : "before the login ")}(limit {limit}), connection closed");
        CloseForGuard(g, g.Welcomed ? "Paket zu groß." : null);
        return false;
    }

    /// <summary>Spam limits of a joined player: false = drop the message (warned or kicked here).</summary>
    bool GuardMessage(Guest g, NetMessage msg)
    {
        g.Spam ??= new SpamLimiter();
        double now = GuardNow;
        var verdict = g.Spam.Take(SpamKind.Packet, now);
        if (verdict == SpamVerdict.Ok && msg is CommandMsg { Command: { } command })
        {
            var kind = SpamLimiter.KindOf(command);
            verdict = g.Spam.Take(kind, now);
            if (verdict == SpamVerdict.DropWarn)
            {
                GD.Print($"[guard] '{g.Info.Name}' #{g.NetId}: {kind} too fast, dropped ({g.Spam.Dropped(kind)} so far), warned");
                Send(g.NetId, new ChatEvent(ChatDesk.ConsoleNetId, "Server",
                    kind == SpamKind.Chat ? SpamLimiter.TextWarnChat : SpamLimiter.TextWarnCommand, ChatKind.Error));
            }
        }
        if (verdict == SpamVerdict.Kick)
        {
            GD.Print($"[guard] '{g.Info.Name}' #{g.NetId}: lasting flood, kicked");
            Kick(g.NetId, SpamLimiter.TextKick);
        }
        return verdict == SpamVerdict.Ok;
    }

    /// <summary>
    /// Before the password check of a Hello: a refusal while the address is locked after too many wrong passwords
    /// (only when the server has a password), else null.
    /// </summary>
    RejectMsg GuardPasswordLocked(Guest g)
    {
        if (string.IsNullOrEmpty(_authority.Chat.Admin?.Config?.Password)) return null;
        double left = Guard.Passwords.LockedFor(g.Ip, GuardNow);
        if (left <= 0) return null;
        GD.Print($"[guard] #{g.NetId} from {g.Ip}: password locked for {Math.Ceiling(left):0} s more");
        return new RejectMsg(RejectReason.Password, ConnectionGuard.LockedText(left));
    }

    /// <summary>After the password check of a Hello: counts a wrong password of the address, clears it on the right one.</summary>
    void GuardPasswordResult(Guest g, bool wrong, JoinPassword.Verdict verdict)
    {
        if (wrong)
        {
            double locked = Guard.Passwords.Wrong(g.Ip, GuardNow);
            if (locked > 0) GD.Print($"[guard] #{g.NetId} from {g.Ip}: {Guard.Passwords.WrongCount(g.Ip)} wrong passwords, locked for {locked:0} s");
        }
        else if (verdict == JoinPassword.Verdict.Accept && !string.IsNullOrEmpty(_authority.Chat.Admin?.Config?.Password)) Guard.Passwords.Right(g.Ip);
    }

    void CloseForGuard(Guest g, string text)
    {
        if (g.Welcomed)
        {
            if (!g.Gone) Kick(g.NetId, text ?? SpamLimiter.TextKick);
            return;
        }
        _guests.Remove(g.NetId);
        _peer.DisconnectPeer(g.NetId); // not forced: the client learns at once
    }
}
