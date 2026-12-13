using System.Collections.Generic;
using ModularSandbox.Game;

namespace ModularSandbox.Net;

// 0.36 respawn (playtest: "I die in the village because of bandits, respawn right there and die again and again").
// RespawnHero (GameAuthority.Combat.cs) asks SafeRespawnSpot: the candidates of RespawnRules around the town centre
// (the old spot on its south side first, then rings out to ~70 m), the first one with no enemy (rams aside) within
// RespawnRules.SafeRadius; if every one has enemies near, the one farthest from them. Then ProtectHero: for
// RespawnRules.ProtectSeconds the hero takes no damage (HurtHero) and enemies do not pick him (Acquire, TargetOf).
// The clients show the protection on the figure for the same time after HeroDownEvent(not Down) (SpawnShield).
// Not saved (5 s).
public sealed partial class GameAuthority
{
    readonly Dictionary<int, double> _protectedUntil = new();
    readonly List<(double X, double Z)> _respawnCandidates = new(), _respawnThreats = new();

    /// <summary>0.36: hits on protected heroes that did nothing (tests, logs).</summary>
    public int HitsWarded { get; private set; }
    /// <summary>0.36: a hero stood again: net id, spot, safe (no enemy within 30 m) (tests, logs).</summary>
    public event System.Action<int, double, double, bool> HeroRespawnedSafe;

    /// <summary>0.36: true while the hero is protected after standing up.</summary>
    public bool HeroProtected(int netId) => _protectedUntil.TryGetValue(netId, out double until) && _downClock < until || HeroAboard(netId); // 0.40: nobody hits a hero aboard a ship

    /// <summary>0.36: seconds of protection left (0 = none; tests).</summary>
    public double ProtectionLeft(int netId) => _protectedUntil.TryGetValue(netId, out double until) ? System.Math.Max(0, until - _downClock) : 0;

    /// <summary>0.36 tests and tours: an enemy's hit of <paramref name="amount"/> on the hero (spawn protection applies; enough of it defeats him).</summary>
    public void DebugHurtHero(int netId, float amount)
    {
        if (_players.TryGetValue(netId, out var p) && p.Vitals != null) HurtHero(netId, p, amount, null);
    }

    static bool HeroRanged(HeroWeapon w) => w.Slot == GearRules.Weapon && GearRules.IsRanged(ItemDatabase.Get(w.Item));

    (double X, double Z, bool Safe) SafeRespawnSpot(Building tc)
    {
        var f = tc.GetFootprint();
        _respawnCandidates.Clear();
        _respawnThreats.Clear();
        foreach (var c in RespawnRules.Candidates(f)) _respawnCandidates.Add(c);
        double reach = RespawnRules.Rings[^1] + RespawnRules.SafeRadius + System.Math.Max(f.W, f.D);
        foreach (var u in Units.All)
        {
            if (!CombatRules.IsHostile(u) || u.Activity == UnitActivity.Inside || EnemyDatabase.Get(u.Kind)?.Siege == true) continue;
            if (Dist(u.X, u.Z, f.CenterX, f.CenterZ) > reach) continue;
            _respawnThreats.Add((u.X, u.Z));
        }
        // Spots on water, in buildings or trees: FreeSpot moves them aside; a spot it cannot free stays a candidate only if dry.
        int tries = 0;
        while (_respawnCandidates.Count > 0 && tries++ < 4)
        {
            int i = RespawnRules.Pick(_respawnCandidates, _respawnThreats, out bool safe);
            var (cx, cz) = _respawnCandidates[i];
            var (x, z) = FreeSpot(cx, cz);
            if (GroundAt == null || GroundAt(x, z) > 0.2f || i == 0)
                return (x, z, safe);
            _respawnCandidates.RemoveAt(i);
        }
        var (fx, fz) = FreeSpot(f.CenterX, f.Z1 + 1.6);
        return (fx, fz, _respawnThreats.Count == 0);
    }

    void ProtectHero(int netId, double x, double z, bool safe)
    {
        _protectedUntil[netId] = _downClock + RespawnRules.ProtectSeconds;
        foreach (var c in _combat.Values)
            if (c.TargetNet == netId) c.TargetNet = 0;
        Sink?.Send(netId, new NoticeEvent(safe ? RespawnRules.TextSafeSpot : RespawnRules.TextUnsafe, !safe));
        HeroRespawnedSafe?.Invoke(netId, x, z, safe);
    }
}
