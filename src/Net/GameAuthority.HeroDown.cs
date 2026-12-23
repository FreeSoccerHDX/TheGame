using System.Collections.Generic;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.14: a defeated hero is not teleported at once. DefeatHero (GameAuthority.Combat.cs) drops his goods and calls
// StartHeroDown: health 0, a HeroDownEvent(Down) to everybody (the figure falls, a death sound, the owner's
// screen dims with "Du wurdest besiegt", his input is blocked) and the notice to him. HeroDownSeconds later
// RespawnHero stands him up next to the town centre (HeroRespawnEvent to him, HeroDownEvent(not Down) to all).
// While down his health stays 0: no enemy picks him (they skip heroes at 0), no regeneration, no moves.
public sealed partial class GameAuthority
{
    /// <summary>Seconds a defeated hero lies on the ground before he stands again at the town centre.</summary>
    public const double HeroDownSeconds = 4.0;

    readonly Dictionary<int, double> _heroDown = new();
    double _downClock;

    /// <summary>True while the hero lies defeated (tests, commands).</summary>
    public bool HeroIsDown(int netId) => _heroDown.ContainsKey(netId);

    void StartHeroDown(int netId, Player p, string killer = "", bool lost = false)
    {
        p.Vitals.Set(p.Vitals.Food, p.Vitals.Water, 0f);
        p.Vitals.SetMeal(0f, 0f); // 0.40: a defeat ends the meal's effect
        _heroDown[netId] = _downClock + HeroDownSeconds;
        if (_vitalsTrack.TryGetValue(netId, out var track)) SendVitals(netId, p, track, force: true);
        else Sink?.Send(netId, new VitalsEvent(p.Vitals.Food, p.Vitals.Water, p.Vitals.Health));
        Sink?.Broadcast(new HeroDownEvent(netId, true, p.X, p.Z, killer ?? "", lost));
        Sink?.Send(netId, new NoticeEvent(lost ? CombatRules.TextDefeated : CombatRules.TextDefeatedKept, true));
    }

    void TickHeroDown(double dt)
    {
        _downClock += dt;
        foreach (var (netId, p) in _players)
            if (p.Vitals != null && p.Vitals.Health <= 0f && !_heroDown.ContainsKey(netId))
                _heroDown[netId] = _downClock; // e.g. saved while down: stands again at once
        if (_heroDown.Count == 0) return;
        foreach (var (netId, until) in new List<KeyValuePair<int, double>>(_heroDown))
        {
            if (!_players.TryGetValue(netId, out var p))
            {
                _heroDown.Remove(netId);
                continue;
            }
            if (_downClock < until)
            {
                if (p.Vitals.Health > 0f) p.Vitals.Set(p.Vitals.Food, p.Vitals.Water, 0f); // no regeneration while down
                continue;
            }
            _heroDown.Remove(netId);
            RespawnHero(netId, p);
        }
    }
}
