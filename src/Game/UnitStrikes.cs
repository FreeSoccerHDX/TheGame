using System;

namespace ModularSandbox.Game;

// 0.33 combat timing for the own units (playtest: "my soldiers' and workers' blows land when their swing starts").
// Like the enemies since 0.32 (CombatRules.WindupSeconds, UnitStrikeEvent): a worker's or soldier's attack on an enemy
// starts its swing (UnitStrikeEvent to the players near), and the damage lands one wind-up later, when the weapon comes
// down (archers: when the arrow leaves the bow) - only if the attacker still fights that target and the target is still
// within the reach plus CombatRules.StrikeSlack. The cycle (AttackSeconds) and the damage per blow stay the same, so
// the damage per second does not change; only the first blow of a fight comes one wind-up later (soldiers lost their
// 0.3 s pause after closing in instead).

/// <summary>0.33: wind-up of the attacks of workers and soldiers (Godot-free; authority, views, core tests).</summary>
public static class UnitStrikeRules
{
    /// <summary>Seconds from the start of an attack with this cycle to its hit (the enemies' rule: share of the cycle, at most 80 %).</summary>
    public static float Windup(float attackSeconds)
    {
        float cycle = Math.Max(0.3f, attackSeconds);
        return Math.Clamp(cycle * CombatRules.WindupShare, Math.Min(CombatRules.MinWindup, cycle * 0.8f), cycle * 0.8f);
    }

    /// <summary>Wind-up of a soldier kind (archers: drawing the bow).</summary>
    public static float TroopWindup(TroopDef def) => Windup(def?.AttackSeconds ?? CombatRules.WorkerAttackSeconds);

    /// <summary>Wind-up of a worker's blow (it fights with its tool).</summary>
    public static float WorkerWindup => Windup(CombatRules.WorkerAttackSeconds);

    /// <summary>Damage per second of a fighter: one blow per cycle, whatever the wind-up (tests: the balance is unchanged).</summary>
    public static float Dps(float damage, float attackSeconds) => damage / Math.Max(0.3f, attackSeconds);
}
