using System;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.World;

/// <summary>
/// 0.14 hero combat: a right click on an enemy (in caves the left click, or the "attack_nearest" key) starts <see cref="StartAttack"/>: the
/// figure walks up to the enemy, faces it (0.40: and keeps up with it while it swings, ChaseRules) and swings its best weapon (CombatRules.HeroWeapon: club or spear,
/// else an axe or pickaxe, else fists) with the work-phase machinery of gathering, so other players see the
/// swing in the MoveState. At the strike of every swing a <see cref="HitEnemyCommand"/> goes to the authority,
/// which checks reach and rate and answers with a CombatHitEvent (numbers, flash and sounds in UnitViewCombat).
/// Walking (WASD), another click target, swimming or the enemy being gone ends the attack.
/// A <see cref="HeroRespawnEvent"/> (defeated) moves the figure next to the town centre.
/// </summary>
public partial class PlayerCharacter
{
    long _attackId;
    bool _attackStruck;
    double _attackWalkX, _attackWalkZ;
    int _attackTries;

    /// <summary>Enemy unit the hero attacks (0 = none).</summary>
    public long AttackTargetId => _attackId;
    /// <summary>True while the hero attacks (walking up or swinging).</summary>
    public bool IsAttacking => _attackId != 0;
    /// <summary>Hits sent to the authority so far (tests).</summary>
    public int HitsSent { get; private set; }
    /// <summary>Times the hero was defeated and stood again (tests).</summary>
    public int Respawns { get; private set; }

    /// <summary>Starts attacking an enemy unit; false if it is no enemy or the figure swims.</summary>
    public bool StartAttack(long unitId)
    {
        var u = _session?.Units.Get(unitId);
        if (u == null || !CombatRules.IsHostile(u)) return false;
        if (Swimming)
        {
            Warn(GameAuthority.TextInWater);
            AudioManager.Play(Sfx.Denied);
            return false;
        }
        StopGathering();
        StopPickup();
        StopDrinking();
        StopUsing();
        EndBuildWork();
        if (_heroWorkId != 0) EndHeroWork();
        _attackId = unitId;
        _defending = false; // 0.49: set again when he began it by himself
        _attackStruck = false;
        _attackTries = 0;
        _attackSwing = false;
        if (HasTarget) ClearTarget(); // 0.40
        _attackWalkX = double.NaN;
        _phase = 0f;
        return true;
    }

    /// <summary>Stops attacking.</summary>
    public void StopAttack()
    {
        if (_attackId == 0) return;
        _attackId = 0;
        _attackSwing = false;
        _attackPace = 1f;
        if (_job == null && _buildSite == 0 && _heroWorkId == 0) _working = false;
        if (HasTarget) ClearTarget();
    }

    /// <summary>The nearest enemy within <paramref name="radius"/> metres of the figure, or null.</summary>
    public Unit NearestEnemy(double radius)
    {
        Unit best = null;
        double bestD = radius;
        foreach (var u in _session?.Units.All ?? Array.Empty<Unit>())
        {
            if (!CombatRules.IsHostile(u)) continue;
            double d = Distance(u.X, u.Z);
            if (d < bestD)
            {
                bestD = d;
                best = u;
            }
        }
        return best;
    }

    /// <summary>Per frame after the other jobs: true while the hero swings at the enemy (no walking).</summary>
    bool UpdateCombat(float dt, bool moveInput)
    {
        _attackPace = 1f;
        if (_attackId == 0) return false;
        var u = _session?.Units.Get(_attackId);
        if (!InputEnabled || moveInput || Swimming || u == null || _job != null || _buildSite != 0 || _heroWorkId != 0)
        {
            bool won = u == null && InputEnabled && !moveInput;
            StopAttack();
            if (won) NextEnemy49(); // 0.49: the next one close by (PlayerDefend49.cs)
            return false;
        }
        var weapon = CombatRules.HeroWeapon(_session.Inventory);
        var shown = _view.Units?.ShownPosition(u.Id);
        double ux = shown?.X ?? u.X, uz = shown?.Z ?? u.Z;
        double reach = Radius + weapon.Reach + CombatRules.RadiusOf(u);
        double d = Distance(ux, uz);
        bool ranged = weapon.Slot == GearRules.Weapon && GearRules.IsRanged(ItemDatabase.Get(weapon.Item));
        if (weapon.Item != _swingItem) _attackSwing = false; // 0.52: another weapon begins its own swing
        _swingItem = weapon.Item;
        // 0.40: a melee swing that began in reach goes on while the enemy moves away; the hero follows it meanwhile.
        bool swinging = _attackSwing && (ranged ? d <= reach : _attackStruck || d <= reach + ChaseRules.DropBeyond);
        if (!swinging && d > reach)
        {
            if (_attackSwing && !_attackStruck) SwingsDropped++;
            _attackSwing = false;
            _working = false;
            if (!ranged && d < reach + 12) _attackPace = ChaseRules.CloseInSpeed;
            return Follow(ux, uz, d);
        }
        _attackTries = 0;
        double dx = ux - WorldX, dz = uz - WorldZ;
        if (dx * dx + dz * dz > 1e-4) Facing = Mathf.LerpAngle(Facing, Mathf.Atan2((float)-dx, (float)-dz), 1f - Mathf.Exp(-dt * 16f));
        if (!_attackSwing)
        {
            _attackSwing = true;
            (_swingX, _swingZ) = (ux, uz);
            _phase = StartPhase52(weapon); // 0.52: a crossbow goes on with spanning or aims at once
            _attackStruck = _phase >= CharacterModel.StrikePhase;
        }
        _working = true;
        ShowTool(weapon.Tool);
        var def = EnemyDatabase.Get(u.Kind);
        WorkLabel = $"{def?.Name ?? "Gegner"} angreifen";
        _phase += dt / Math.Max(0.3f, weapon.Seconds / HeroAttackFactor); // 0.16: "Angriffstempo" (PlayerRunes.cs)
        TrackReload52(weapon);
        if (!_attackStruck && _phase >= CharacterModel.StrikePhase)
        {
            _attackStruck = true;
            if (!Reloads52(weapon)) AudioManager.PlayAt(Sfx.CombatSwing, Position + new Vector3(0f, 1.2f, 0f), -6f);
            if (ranged || ChaseRules.Hits(d, reach))
            {
                HitsSent++;
                _session.Actions?.Send(new HitEnemyCommand(u.Id));
            }
            else SwingsMissed++;
            if (_attackId == 0) return false;
        }
        if (_phase >= 1f)
        {
            _phase -= 1f;
            _attackStruck = false;
            if (d > reach) _attackSwing = false; // the next swing begins in reach again
        }
        // Only after one that walks away: in front of a standing or coming enemy he keeps the distance of his weapon (a spear's is its advantage).
        if (!ranged && d > reach * ChaseRules.FollowFrom && ((ux - _swingX) * dx + (uz - _swingZ) * dz) / d > 0.15)
        {
            _attackPace = ChaseRules.SwingSpeed;
            return Follow(ux, uz, d);
        }
        if (HasTarget) ClearTarget();
        return true;
    }

    bool _attackSwing;
    string _swingItem;
    /// <summary>0.40: where the enemy stood when the swing began.</summary>
    double _swingX, _swingZ;
    /// <summary>0.40: speed factor of the attack this frame (1 = walks as usual).</summary>
    float _attackPace = 1f;

    /// <summary>0.40 (tests): swings that came down on nothing, and swings dropped before their hit.</summary>
    public int SwingsMissed { get; private set; }
    public int SwingsDropped { get; private set; }

    /// <summary>Walks after the enemy: a new path when it moved away from the last walk goal. Always false (the figure walks).</summary>
    bool Follow(double ux, double uz, double d)
    {
        double moved = double.IsNaN(_attackWalkX) ? double.MaxValue : Math.Abs(_attackWalkX - ux) + Math.Abs(_attackWalkZ - uz);
        if (HasTarget && moved <= (d < 6 ? 0.4 : 1.5)) return false; // 0.40: close by he stays right behind it
        if (!HasTarget && ++_attackTries > 40)
        {
            Warn("Kein Weg dorthin");
            StopAttack();
            return false;
        }
        _attackWalkX = ux;
        _attackWalkZ = uz;
        WalkTo(ux, uz);
        return false;
    }

    /// <summary>The authority defeated the hero: stand again where it says (next to the town centre).</summary>
    void OnRespawn(HeroRespawnEvent r)
    {
        StopAttack();
        StopGathering();
        StopPickup();
        Respawns++;
        EndDown(); // 0.14: stands up, the screen fades in again (PlayerDeath.cs)
        if (_view != null && _view.Player == this) _view.TeleportPlayer(r.X, r.Z);
        else Teleport(r.X, r.Z);
        SpawnShield.Attach(this); // 0.36: protected for a few seconds (RespawnRules.ProtectSeconds)
    }
}
