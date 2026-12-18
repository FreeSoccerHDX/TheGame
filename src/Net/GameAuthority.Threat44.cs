using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.44 (plan43, package A): the lasting threat line of the town centre window. Every ThreatScanSeconds of game time the
// authority works out each online clan's "Bedrohung: …" line (ThreatStatusRules, from the same facts as the raids) and
// sends a ThreatEvent to a player when his line changed; every ThreatRepeatSeconds it is sent again (players who joined
// meanwhile). Reading the facts never starts a colony's raid clock (unlike RaidOf).
public sealed partial class GameAuthority
{
    const double ThreatScanSeconds = 2, ThreatRepeatSeconds = 20;
    readonly Dictionary<int, string> _threatSent = new();
    double _threatTimer = ThreatScanSeconds, _threatRepeatTimer;

    /// <summary>The threat line of a clan now (what its players see in the town centre window).</summary>
    public string ThreatStatusText(int team) => ThreatStatusRules.Text(ThreatFactsOf(team), EnemyMode);

    /// <summary>Like FactsOf, without creating the clan's raid record (its age counts from its first town centre).</summary>
    ColonyFacts ThreatFactsOf(int team)
    {
        if (_combatClock - _factsAt >= 5 || _combatClock < _factsAt)
        {
            _factsAt = _combatClock;
            CountColonies();
        }
        var r = FactionStates?.Raids.Find(t => t.Team == team);
        return _colonyFacts.GetValueOrDefault(team, NoColony) with
        {
            Age = TechRules.AgeIndex(Tech?.Of(team)), Seconds = r == null ? 0 : Changes.Now - r.Since, Raids = r?.Count ?? 0,
        };
    }

    void TickThreat44(double dt)
    {
        _threatTimer += dt;
        if (_threatTimer < ThreatScanSeconds || Sink == null || Units == null || Buildings == null) return;
        _threatRepeatTimer += _threatTimer;
        _threatTimer = 0;
        bool repeat = _threatRepeatTimer >= ThreatRepeatSeconds;
        if (repeat) _threatRepeatTimer = 0;
        foreach (int id in _threatSent.Keys.Where(id => !_players.ContainsKey(id)).ToList()) _threatSent.Remove(id);
        var byTeam = new Dictionary<int, string>();
        foreach (int id in _players.Keys)
        {
            int team = TeamOf(id);
            if (!byTeam.TryGetValue(team, out string text)) byTeam[team] = text = ThreatStatusText(team);
            if (!repeat && _threatSent.TryGetValue(id, out string sent) && sent == text) continue;
            _threatSent[id] = text;
            Sink.Send(id, new ThreatEvent(text));
        }
    }
}
