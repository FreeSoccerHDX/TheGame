using System;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.World;

// 0.49 dodge roll of the own hero (key "dodge"; rules: src/Game/Dodge49.cs). The key only asks the authority; the roll
// starts with its answer (HeroDodgeEvent) and goes through the ordinary movement (Move), so walls, trees and slopes stop it.
// It rolls where the movement keys point, else where he walks, else away from the enemy he fights, else where he looks.
public partial class PlayerCharacter
{
    float _rollT = -1f;
    Vector2 _rollDir;
    double _dodgeReadyAt = double.NegativeInfinity;

    /// <summary>He rolls right now.</summary>
    public bool Rolling => _rollT >= 0f;
    /// <summary>Rolls started and hits avoided (tests).</summary>
    public int RollsSeen { get; private set; }
    public int HitsAvoided { get; private set; }

    /// <summary>Asks the authority for a roll; false = not now.</summary>
    public bool RequestDodge()
    {
        if (_actions == null || !InputEnabled || Downed || Swimming || Rolling || Ship != null || _time < _dodgeReadyAt) return false;
        var dir = DodgeDirection();
        _actions.Send(new HeroDodgeCommand(dir.X, dir.Y));
        return true;
    }

    Vector2 DodgeDirection()
    {
        if (_view.Rig is { FreeMode: false } rig)
        {
            var keys = UI.TextFocus.Vector("move_left", "move_right", "move_forward", "move_back");
            if (keys != Vector2.Zero)
            {
                var forward = new Vector2(-Mathf.Sin(rig.Yaw), -Mathf.Cos(rig.Yaw));
                var right = new Vector2(Mathf.Cos(rig.Yaw), -Mathf.Sin(rig.Yaw));
                return (right * keys.X - forward * keys.Y).Normalized();
            }
        }
        if (_velocity.Length() > 1f) return _velocity.Normalized();
        if (_attackId != 0 && _session?.Units.Get(_attackId) is { } u)
        {
            var away = new Vector2((float)(WorldX - u.X), (float)(WorldZ - u.Z));
            if (away.LengthSquared() > 1e-4f) return away.Normalized();
        }
        return new Vector2(-Mathf.Sin(Facing), -Mathf.Cos(Facing));
    }

    void OnDodge(HeroDodgeEvent d)
    {
        if (d.NetId != _actions?.LocalNetId) return;
        if (d.Avoided)
        {
            HitsAvoided++;
            _view.Effects?.FloatingText(WorldX, WorldZ, Elevation + 2.1f, DodgeRules.TextDodged, new Color(0.75f, 0.95f, 1f));
            return;
        }
        if (_downed || _model == null) return;
        // The fight goes on after the roll, other work was given up for it.
        StopGathering();
        StopPickup();
        StopDrinking();
        StopUsing();
        EndBuildWork();
        if (_heroWorkId != 0) EndHeroWork();
        if (HasTarget) ClearTarget();
        _attackSwing = _attackStruck = _working = false;
        _rollDir = new Vector2((float)d.Dx, (float)d.Dz);
        _rollT = 0f;
        _dodgeReadyAt = _time + DodgeRules.Cooldown;
        if (_view.Rig?.FirstPerson != true) Facing = Mathf.Atan2(-_rollDir.X, -_rollDir.Y);
        RollsSeen++;
        AudioManager.PlayAt(Sfx.DodgeRoll, Position + new Vector3(0f, 0.6f, 0f));
    }

    /// <summary>Speed of the roll this frame, or null.</summary>
    Vector2? RollVelocity(float dt)
    {
        if (_rollT < 0f || dt <= 0f) return _rollT < 0f ? null : Vector2.Zero;
        float speed = DodgeRules.SpeedAt(_rollT + dt * 0.5f);
        _rollT += dt;
        return _rollDir * speed;
    }

    /// <summary>After the figure was animated: the roll or the flinch of a hit.</summary>
    void PoseBody49(float dt)
    {
        if (_model == null || _downed) return;
        if (_rollT >= 0f)
        {
            RollPose.Apply(_model, 0f, _rollT, _model.TopHeight);
            if (_rollT >= DodgeRules.Seconds) _rollT = -1f;
            return;
        }
        UpdateFlinch(dt);
    }

    /// <summary>He fell or was moved: no half roll stays on the figure.</summary>
    void EndRoll49()
    {
        _rollT = -1f;
        _flinchT = 1f;
        if (_model != null) RollPose.Reset(_model, 0f);
    }
}
