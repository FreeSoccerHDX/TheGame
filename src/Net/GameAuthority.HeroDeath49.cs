using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.49 a fair defeat:
// - The goods the hero leaves behind carry his player id (ItemPile.Owner, saved). The owner hears where his newest pile
//   lies (HeroPileEvent) until it is picked up, hauled away or merged; so the marker is still there after loading.
// - The death screen names who defeated him, and speaks of goods only when he lost some; his arrows stay with him.
// - Near the own town centre his health comes back faster while nobody hits him.
public sealed partial class GameAuthority
{
    /// <summary>The hero recovers faster within this distance of the town centre (m), after so many seconds without a hit.</summary>
    public const double HomeHealRadius = 14, HomeHealCalm = 6;
    /// <summary>Extra health per second there.</summary>
    public const float HomeHealPerSecond = 1.5f;

    readonly Dictionary<int, (long Id, double X, double Z, double SentAt)> _heroPiles49 = new();
    readonly Dictionary<int, (double CheckAt, double CalmFrom, bool Near)> _homeHeal49 = new();
    double _heroPileTimer49;
    const double HeroPileScan = 0.5, HeroPileRepeat = 10;

    /// <summary>The newest pile with goods this hero left behind, or null (tests).</summary>
    public ItemPile HeroPileOf(int netId)
    {
        string key = HeroKey(netId);
        ItemPile best = null;
        foreach (var pile in Piles.All)
            if (pile.Owner != null && (best == null || pile.Id > best.Id) && pile.OwnedBy(key)) best = pile;
        return best;
    }

    void TickHeroPiles49(double dt)
    {
        _heroPileTimer49 += dt;
        if (_heroPileTimer49 < HeroPileScan || Piles == null) return;
        _heroPileTimer49 = 0;
        bool any = false;
        foreach (var pile in Piles.All)
            if (pile.Owner != null) { any = true; break; }
        if (!any && _heroPiles49.Count == 0) return;
        foreach (int netId in _players.Keys)
        {
            var pile = any ? HeroPileOf(netId) : null;
            bool known = _heroPiles49.TryGetValue(netId, out var was);
            if (pile == null)
            {
                if (!known) continue;
                _heroPiles49.Remove(netId);
                Sink?.Send(netId, new HeroPileEvent(false, was.X, was.Z));
            }
            else if (!known || was.Id != pile.Id || was.X != pile.X || was.Z != pile.Z || SimSeconds - was.SentAt >= HeroPileRepeat) // again now and then: a guest still loading the world missed it
            {
                _heroPiles49[netId] = (pile.Id, pile.X, pile.Z, SimSeconds);
                Sink?.Send(netId, new HeroPileEvent(true, Math.Round(pile.X, 2), Math.Round(pile.Z, 2)));
            }
        }
    }

    /// <summary>Who defeated the hero, for the death screen: "Wolf", "Krieger aus Moosheim"; empty = nobody known.</summary>
    string KillerName49(Unit by)
    {
        if (by == null) return "";
        if (CombatRules.IsHostile(by)) return EnemyDatabase.Get(by.Kind)?.Name ?? "";
        string name = MilitaryRules.Get(by.Kind)?.Name ?? "Gnom";
        string clan = by.Team > 0 ? Teams.NameOf(by.Team) : "";
        return string.IsNullOrEmpty(clan) ? name : $"{name} („{clan}“)";
    }

    /// <summary>A hit: the calm at the town centre starts anew.</summary>
    void HeroHurt49(int netId) => _homeHeal49[netId] = (0, _downClock + HomeHealCalm, false);

    void HealAtHome49(int netId, Player p, double dt, Balancing b)
    {
        if (p.Vitals.Health <= 0 || p.Vitals.Health >= PlayerVitals.Max || p.Vitals.Food <= 0 || p.Vitals.Water <= 0 || HeroIsDown(netId)) return;
        _homeHeal49.TryGetValue(netId, out var h);
        if (_downClock >= h.CheckAt)
        {
            bool near = NearestTownCentre(TeamOf(netId), p.X, p.Z)?.GetFootprint() is { } f && f.DistanceTo(p.X, p.Z) <= HomeHealRadius;
            _homeHeal49[netId] = h = (_downClock + 0.5, h.CalmFrom, near);
        }
        if (h.Near && _downClock >= h.CalmFrom) p.Vitals.Set(p.Vitals.Food, p.Vitals.Water, p.Vitals.Health + (float)(HomeHealPerSecond * dt));
    }
}
