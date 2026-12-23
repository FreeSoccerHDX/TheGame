using System;
using System.Collections.Generic;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.49 dodge roll (rules: src/Game/Dodge49.cs). The owner asks with HeroDodgeCommand; the authority checks that the hero
// stands and that the pause is over, protects him for SafeSeconds and tells everybody (HeroDodgeEvent). Only then the
// figure rolls, on the client of its owner through the usual movement; the server checks that way like any other step.
public sealed partial class GameAuthority
{
    readonly Dictionary<int, double> _dodgeReady = new(), _dodgeSafe = new();

    /// <summary>Hits that did nothing because the hero rolled (tests, logs).</summary>
    public int HitsDodged { get; private set; }

    /// <summary>World seconds until the hero can roll again (0 = ready).</summary>
    public double DodgeCooldown(int netId) => _dodgeReady.TryGetValue(netId, out double t) ? Math.Max(0, t - _downClock) : 0;

    /// <summary>True while a roll protects the hero.</summary>
    public bool HeroDodging(int netId) => _dodgeSafe.TryGetValue(netId, out double t) && _downClock < t;

    bool HandleDodge49(int netId, Player p, GameCommand command)
    {
        if (command is not HeroDodgeCommand d) return false;
        if (DodgeRules.Direction(d.Dx, d.Dz) is not { } dir) return true;
        if (p.Swimming || p.Vitals == null || p.Vitals.Health <= 0 || HeroIsDown(netId) || HeroAboard(netId) || DodgeCooldown(netId) > 1e-6) return true;
        _dodgeReady[netId] = _downClock + DodgeRules.Cooldown;
        _dodgeSafe[netId] = _downClock + DodgeRules.SafeSeconds;
        Sink?.Broadcast(new HeroDodgeEvent(netId, Math.Round(dir.X, 3), Math.Round(dir.Z, 3)));
        return true;
    }

    /// <summary>HurtHero: did the roll save him from this hit?</summary>
    bool Dodged49(int netId)
    {
        if (!HeroDodging(netId)) return false;
        HitsDodged++;
        Sink?.Send(netId, new HeroDodgeEvent(netId, 0, 0, Avoided: true));
        return true;
    }

    /// <summary>Where the server has a hero, and his inventory (tests).</summary>
    public (double X, double Z)? HeroPosition49(int netId) => _players.TryGetValue(netId, out var p) ? (p.X, p.Z) : null;
    public Inventory InventoryOf49(int netId) => _players.TryGetValue(netId, out var p) ? p.Inventory : null;

    void ForgetDodge49(int netId)
    {
        _dodgeReady.Remove(netId);
        _dodgeSafe.Remove(netId);
        _heroPiles49.Remove(netId);
        _homeHeal49.Remove(netId);
    }
}
