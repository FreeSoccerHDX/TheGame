using System.Collections.Generic;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.52: the pace of a hero's blows and shots, one check for enemies, units and buildings of other clans. A crossbow is
// measured from its own last shot, so neither a blow in between nor changing the weapon spans it faster; right after a blow with
// another weapon a spanned one may shoot at once.
public sealed partial class GameAuthority
{
    /// <summary>Net id → time of the last crossbow shot.</summary>
    readonly Dictionary<int, double> _lastBolt = new();

    /// <summary>The hero's blow or shot comes faster than his weapon allows (ignored; the next one tries again).</summary>
    bool HitsTooFast(int netId, HeroWeapon w, double now)
    {
        bool reloads = Reloads52(w);
        double wait = CombatRules.MinHitInterval * w.Seconds / HeroFactor(netId, HeroStats.AttackSpeed); // 0.16: "Angriffstempo"
        if (reloads && _lastBolt.TryGetValue(netId, out double shot) && now >= shot && now - shot < wait) return true;
        if (reloads) wait = System.Math.Min(wait, CrossbowRules.AfterBlow);
        return _lastHit.TryGetValue(netId, out double last) && now >= last && now - last < wait;
    }

    /// <summary>Notes a blow or shot that counts.</summary>
    void NoteHit(int netId, HeroWeapon w, double now)
    {
        _lastHit[netId] = now;
        if (Reloads52(w)) _lastBolt[netId] = now;
    }

    static bool Reloads52(HeroWeapon w) => w.Slot == GearRules.Weapon && GearRules.Reloads(ItemDatabase.Get(w.Item));
}
