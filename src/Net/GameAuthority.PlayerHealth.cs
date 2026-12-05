using System;
using System.Collections.Generic;
using ModularSandbox.Game;

namespace ModularSandbox.Net;

// 0.14: health bars over the heroes. Vitals go only to their owner (VitalsEvent); everybody else needs the
// health of the other heroes for the bar over their heads. The authority looks at every hero's health four times
// a second and broadcasts a PlayerHealthEvent when it changed by a whole point (or reached full / zero) – no
// per-frame traffic: a hero at full health or regenerating slowly sends at most one small event per step.
public sealed partial class GameAuthority
{
    /// <summary>Seconds between two looks at the heroes' health.</summary>
    public const double PlayerHealthStep = 0.25;

    readonly Dictionary<int, float> _healthSent = new();
    double _healthTimer;

    void TickPlayerHealth(double dt)
    {
        _healthTimer += dt;
        if (_healthTimer < PlayerHealthStep) return;
        _healthTimer = 0;
        foreach (var (netId, p) in _players)
        {
            if (p.Vitals == null) continue;
            float h = p.Vitals.Health;
            if (!_healthSent.TryGetValue(netId, out float sent))
            {
                _healthSent[netId] = h; // joined: nothing to show yet
                continue;
            }
            bool edge = (h >= PlayerVitals.Max) != (sent >= PlayerVitals.Max) || (h <= 0f) != (sent <= 0f);
            if (Math.Abs(h - sent) < 1f && !edge) continue;
            _healthSent[netId] = h;
            Sink?.Broadcast(new PlayerHealthEvent(netId, h));
        }
        if (_healthSent.Count > _players.Count)
            foreach (int id in new List<int>(_healthSent.Keys))
                if (!_players.ContainsKey(id)) _healthSent.Remove(id);
    }
}
