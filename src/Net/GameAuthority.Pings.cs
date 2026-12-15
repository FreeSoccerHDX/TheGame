using System;
using System.Collections.Generic;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.42 signals ("Pings"; rules src/Game/Pings.cs, view src/Main/MainPings.cs).
//
// - PingCommand: the sender marks a spot with a signal kind. Checked: a known kind, a sane place, the spam limit
//   (PingLimiter: PingRules.BurstMax within PingRules.BurstSeconds of simulated time; refused with a notice).
// - PingEvent goes to every connected player of the sender's clan (TeamOf), the sender included, never to other clans,
//   whatever the distance. Nothing is stored or saved: every client shows the signal for PingRules.LifeSeconds.
public sealed partial class GameAuthority
{
    readonly PingLimiter _pingLimit = new();
    readonly List<int> _pingTo = new();

    /// <summary>Signals accepted and refused so far (tests, logs).</summary>
    public int PingsSent { get; private set; }
    public int PingsRefused { get; private set; }
    /// <summary>Net ids the last accepted signal went to (tests).</summary>
    public IReadOnlyList<int> LastPingTo => _pingTo;
    /// <summary>A signal was accepted or refused (text for the logs and tests).</summary>
    public event Action<string> PingsChanged;

    bool HandlePings(int netId, GameCommand command)
    {
        if (command is not PingCommand c) return false;
        if (!PingRules.Valid(c.Kind) || !PingRules.PlaceOk(c.X, c.Z))
        {
            PingsRefused++;
            Sink?.Send(netId, new NoticeEvent(PingRules.TextBadPlace, true));
            PingsChanged?.Invoke($"#{netId} refused signal {c.Kind}: bad kind or place");
            return true;
        }
        if (!_pingLimit.Allow(netId, SimSeconds))
        {
            PingsRefused++;
            Sink?.Send(netId, new NoticeEvent(PingRules.TextTooMany, true));
            PingsChanged?.Invoke($"#{netId} refused signal {c.Kind}: too many");
            return true;
        }
        int team = TeamOf(netId);
        var e = new PingEvent(netId, NameOfNet(netId), c.Kind, Math.Round(c.X, 2), Math.Round(c.Z, 2));
        _pingTo.Clear();
        foreach (int id in _players.Keys)
            if (TeamOf(id) == team) _pingTo.Add(id);
        _pingTo.Sort();
        foreach (int id in _pingTo) Sink?.Send(id, e);
        PingsSent++;
        PingsChanged?.Invoke(FormattableString.Invariant($"#{netId} signal '{PingRules.Label((PingKind)c.Kind)}' at ({e.X:0.0}, {e.Z:0.0}) to team {team}: {string.Join(" ", _pingTo)}"));
        return true;
    }
}
