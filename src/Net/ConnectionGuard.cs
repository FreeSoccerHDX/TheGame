using System;
using System.Collections.Generic;
using System.Linq;

namespace Gnomeworks.Net;

// 0.43 server hardening (docs/SERVER.md, "Schutz"): packet size before and after the login, unanswered connections
// per address, password lockout per address with a growing wait, and spam limits per player (chat and commands
// separate, "mittel": drop and warn, kick on a lasting flood). Godot-free (CoreTests); the server feeds the times in
// seconds of its own clock (network protection runs on wall time, the simulation may pause or lag).

/// <summary>A token bucket: <see cref="Capacity"/> at once, then <see cref="PerSecond"/> a second.</summary>
public sealed class TokenBucket
{
    public double Capacity { get; }
    public double PerSecond { get; }
    public double Tokens { get; private set; }
    double _last = double.NaN;

    public TokenBucket(double capacity, double perSecond)
    {
        Capacity = capacity;
        PerSecond = perSecond;
        Tokens = capacity;
    }

    /// <summary>Takes one token at time <paramref name="now"/> (seconds); false = empty.</summary>
    public bool TryTake(double now)
    {
        Refill(now);
        if (Tokens < 1) return false;
        Tokens -= 1;
        return true;
    }

    void Refill(double now)
    {
        if (!double.IsNaN(_last) && now > _last) Tokens = Math.Min(Capacity, Tokens + (now - _last) * PerSecond);
        if (double.IsNaN(_last) || now > _last) _last = now;
    }
}

/// <summary>What the server does with one message of a player.</summary>
public enum SpamVerdict { Ok, Drop, DropWarn, Kick }

/// <summary>Which limit a message counts against.</summary>
public enum SpamKind { Chat, Command, Packet }

/// <summary>
/// Spam limits of one player. Every dropped message is a strike; strikes fade by
/// <see cref="StrikeFade"/> a second; too many strikes at once (a lasting flood) = kick.
/// The warning goes out at most every <see cref="WarnEvery"/> seconds.
/// </summary>
public sealed class SpamLimiter
{
    // Chat: 8 lines at once, then one a second (normal talk never reaches it).
    public const double ChatBurst = 8, ChatPerSecond = 1, ChatKickStrikes = 40;
    // Commands (also "/..." chat commands and chat clicks): far above a fast player or a scripted test client.
    public const double CommandBurst = 300, CommandPerSecond = 60, CommandKickStrikes = 600;
    // Every packet (movement 20 a second, pings, commands, chat).
    public const double PacketBurst = 600, PacketPerSecond = 200, PacketKickStrikes = 2000;
    public const double StrikeFade = 1;
    public const double WarnEvery = 5;

    public const string TextWarnChat = "Du schreibst zu schnell – Nachricht verworfen.";
    public const string TextWarnCommand = "Zu viele Befehle – einige wurden verworfen.";
    public const string TextKick = "Zu viele Nachrichten (Spam).";

    sealed class Lane
    {
        public TokenBucket Bucket;
        public double KickAt;
        public double Strikes, StrikesAt = double.NaN, WarnedAt = double.NegativeInfinity;
        public long Dropped;
    }

    readonly Lane _chat = new() { Bucket = new TokenBucket(ChatBurst, ChatPerSecond), KickAt = ChatKickStrikes };
    readonly Lane _command = new() { Bucket = new TokenBucket(CommandBurst, CommandPerSecond), KickAt = CommandKickStrikes };
    readonly Lane _packet = new() { Bucket = new TokenBucket(PacketBurst, PacketPerSecond), KickAt = PacketKickStrikes };

    public long Dropped(SpamKind kind) => LaneOf(kind).Dropped;

    Lane LaneOf(SpamKind kind) => kind switch { SpamKind.Chat => _chat, SpamKind.Command => _command, _ => _packet };

    /// <summary>One message of <paramref name="kind"/> at <paramref name="now"/> (seconds).</summary>
    public SpamVerdict Take(SpamKind kind, double now)
    {
        var lane = LaneOf(kind);
        if (lane.Bucket.TryTake(now)) return SpamVerdict.Ok;
        lane.Dropped++;
        if (!double.IsNaN(lane.StrikesAt) && now > lane.StrikesAt) lane.Strikes = Math.Max(0, lane.Strikes - (now - lane.StrikesAt) * StrikeFade);
        lane.StrikesAt = now;
        lane.Strikes++;
        if (lane.Strikes >= lane.KickAt) return SpamVerdict.Kick;
        if (kind != SpamKind.Packet && now - lane.WarnedAt >= WarnEvery)
        {
            lane.WarnedAt = now;
            return SpamVerdict.DropWarn;
        }
        return SpamVerdict.Drop;
    }

    /// <summary>Lane of a game command: "/..." chat lines and chat clicks are commands, other chat lines chat.</summary>
    public static SpamKind KindOf(GameCommand command) =>
        command is ChatCommand c && (!(c.Text ?? "").TrimStart().StartsWith('/') || AdminCommands.NameOf(c.Text) == "w") ? SpamKind.Chat : SpamKind.Command; // 0.49: whispers count as chat
}

/// <summary>
/// Wrong join passwords per address: <see cref="FreeTries"/> wrong ones (across connections) are free, then every
/// further one locks the address for <see cref="FirstLockSeconds"/>, doubling up to <see cref="MaxLockSeconds"/>.
/// A right password clears the address; an address quiet for <see cref="ForgetSeconds"/> is forgotten.
/// </summary>
public sealed class PasswordLockout
{
    public const int FreeTries = 5;
    public const double FirstLockSeconds = 30, MaxLockSeconds = 3600, ForgetSeconds = 3600;
    const int MaxAddresses = 10000;

    sealed class Entry
    {
        public int Wrong;
        public double LastAt, LockedUntil;
    }

    readonly Dictionary<string, Entry> _byIp = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Seconds the address must still wait (0 = may try).</summary>
    public double LockedFor(string ip, double now)
    {
        if (string.IsNullOrEmpty(ip) || !_byIp.TryGetValue(ip, out var e)) return 0;
        return Math.Max(0, e.LockedUntil - now);
    }

    /// <summary>A wrong password from <paramref name="ip"/>; returns the lock in seconds it caused (0 = none yet).</summary>
    public double Wrong(string ip, double now)
    {
        if (string.IsNullOrEmpty(ip)) return 0;
        Forget(now);
        if (!_byIp.TryGetValue(ip, out var e)) _byIp[ip] = e = new Entry();
        e.Wrong++;
        e.LastAt = now;
        if (e.Wrong < FreeTries) return 0;
        double seconds = Math.Min(MaxLockSeconds, FirstLockSeconds * Math.Pow(2, Math.Min(20, e.Wrong - FreeTries)));
        e.LockedUntil = now + seconds;
        return seconds;
    }

    /// <summary>The right password: the address starts again.</summary>
    public void Right(string ip)
    {
        if (!string.IsNullOrEmpty(ip)) _byIp.Remove(ip);
    }

    public int WrongCount(string ip) => !string.IsNullOrEmpty(ip) && _byIp.TryGetValue(ip, out var e) ? e.Wrong : 0;

    void Forget(double now)
    {
        if (_byIp.Count < 64) return;
        foreach (var key in _byIp.Where(kv => now - kv.Value.LastAt > ForgetSeconds && kv.Value.LockedUntil <= now).Select(kv => kv.Key).ToList())
            _byIp.Remove(key);
        if (_byIp.Count < MaxAddresses) return;
        foreach (var key in _byIp.OrderBy(kv => kv.Value.LastAt).Take(_byIp.Count - MaxAddresses / 2).Select(kv => kv.Key).ToList())
            _byIp.Remove(key);
    }
}

/// <summary>The server's protection rules (one per <c>NetServer</c>).</summary>
public sealed class ConnectionGuard
{
    /// <summary>Largest packet before the login (a Hello is far below 1 KB); bigger = the connection is closed.</summary>
    public const int PreLoginMaxBytes = 64 * 1024;
    /// <summary>Largest packet of a joined player (packed and unpacked); bigger = the connection is closed.</summary>
    public const int MaxBytes = 4 * 1024 * 1024;
    /// <summary>Connections of one address that have not logged in yet (the password dialog included).</summary>
    public const int MaxPendingPerIp = 3;
    /// <summary>Packets a connection may send before its login (Hellos, password answers, pings); more = closed.</summary>
    public const int MaxPreLoginPackets = 40;

    public const string TextLocked = "Zu viele falsche Passwörter von deiner Adresse. Bitte in {0} s erneut versuchen.";

    /// <summary>Local test clients (127.0.0.1, ::1) are not limited per address (load bench); tests: --guard-loopback.</summary>
    public bool ExemptLoopback { get; set; } = true;

    public PasswordLockout Passwords { get; } = new();

    /// <summary>Largest allowed packet for a connection that has (not) logged in.</summary>
    public static int PacketLimit(bool loggedIn) => loggedIn ? MaxBytes : PreLoginMaxBytes;

    public static bool IsLoopback(string ip)
    {
        string a = (ip ?? "").Trim();
        return a == "::1" || a.StartsWith("127.", StringComparison.Ordinal) || a.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || a.StartsWith("::ffff:127.", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// May a new connection from <paramref name="ip"/> stay, with <paramref name="pendingFromIp"/> other connections of
    /// that address still logging in?
    /// </summary>
    public bool AllowPending(string ip, int pendingFromIp) =>
        (ExemptLoopback && IsLoopback(ip)) || pendingFromIp < MaxPendingPerIp;

    public static string LockedText(double seconds) => string.Format(TextLocked, (int)Math.Ceiling(seconds));
}
