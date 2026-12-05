using ModularSandbox.Game;

namespace ModularSandbox.World;

// 0.16 attributes (roadmap stage 35): the hero's own movement, gathering and swing speed follow the
// attributes the modifier pipeline computes from research and socketed runes (HeroStats, the same rules the
// authority uses to validate strikes, hits and movement). Re-read twice a second.
public partial class PlayerCharacter
{
    const double HeroStatsInterval = 0.5;
    double _heroStatsAge = double.PositiveInfinity;
    float _heroMove = 1f, _heroGather = 1f, _heroAttack = 1f;

    /// <summary>"Laufgeschwindigkeit" total / base (walking, running and swimming).</summary>
    public float HeroMoveFactor { get { RefreshHeroStats(); return _heroMove; } }
    /// <summary>"Abbautempo" total / base (strike cycle on trees and rocks).</summary>
    public float HeroGatherFactor { get { RefreshHeroStats(); return _heroGather; } }
    /// <summary>"Angriffstempo" total / base (swing time in combat).</summary>
    public float HeroAttackFactor { get { RefreshHeroStats(); return _heroAttack; } }

    void RefreshHeroStats()
    {
        double now = Godot.Time.GetTicksMsec() / 1000.0;
        if (now - _heroStatsAge < HeroStatsInterval && now >= _heroStatsAge) return;
        _heroStatsAge = now;
        var tech = _session?.Tech?.Of(VillageRules.DefaultTeam);
        var runes = _session?.Runes?.Slots;
        var extra = SkillRules.Sources(_session?.Progress); // 0.16: skills and equipment (HeroSkills.cs)
        _heroMove = Clamp(HeroStats.Factor(HeroStats.MoveSpeed, tech, runes, extra));
        _heroGather = Clamp(HeroStats.Factor(HeroStats.GatherSpeed, tech, runes, extra));
        _heroAttack = Clamp(HeroStats.Factor(HeroStats.AttackSpeed, tech, runes, extra));
    }

    /// <summary>Forces a fresh read (tests after socketing).</summary>
    public void RefreshHeroStatsNow()
    {
        _heroStatsAge = double.PositiveInfinity;
        RefreshHeroStats();
    }

    static float Clamp(double f) => double.IsFinite(f) ? (float)System.Math.Clamp(f, 0.1, 10.0) : 1f;
}
