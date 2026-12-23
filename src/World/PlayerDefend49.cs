using System;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.World;

// 0.49 the standing hero defends himself (rules: DefendRules in src/Game/Dodge49.cs): hit by an enemy while he stands
// without a task he turns on it, and after a victory he takes the next enemy close by. It never replaces an order of the
// player: walking, working, a click or a key ends it like every attack, and he strays only a few metres from his place.
// Settings → Spiel → "Held wehrt sich von selbst". Hits also show where they came from (HeroHitFx49.cs) and he flinches.
public partial class PlayerCharacter
{
    double _standing;
    bool _defending;
    (double X, double Z) _post;
    HeroHitFx _hitFx;
    float _flinchT = 1f, _flinchPower;
    Vector2 _flinchDir;

    /// <summary>Main switches it off in the scripted runs, where the test steers the hero.</summary>
    public bool DefendAllowed { get; set; } = true;
    /// <summary>He fights on his own account (tests).</summary>
    public bool Defending => _defending && _attackId != 0;
    /// <summary>Fights he began by himself (tests).</summary>
    public int DefendsStarted { get; private set; }
    /// <summary>The red edge of the screen after a hit (tests).</summary>
    public HeroHitFx HitFx => _hitFx;

    /// <summary>He stands without any task: nothing the player ordered would be lost.</summary>
    bool Idle49 => InputEnabled && !Downed && !Swimming && Ship == null && !Rolling && !HasTarget && _attackId == 0 && _job == null && _pileJob == null
                   && _buildSite == 0 && _heroWorkId == 0 && _useId == 0 && !_drinking && _view.Rig?.FirstPerson != true;

    void UpdateDefend(float dt, bool moveInput)
    {
        _standing = moveInput || HasTarget || Rolling ? 0 : _standing + dt;
        if (!_defending) return;
        if (_attackId == 0 || moveInput) _defending = false;
        else if (_session?.Units.Get(_attackId) is { } u && DefendRules.Strays(_post.X, _post.Z, u.X, u.Z)) StopAttack(); // it draws him away
    }

    bool MayDefend => DefendAllowed && GameSettings.Current.HeroFightsBack;

    void OnHeroHit(CombatHitEvent h)
    {
        var by = h.By != 0 ? _session.Units.Get(h.By) : null;
        ShowHit(h, by);
        if (!MayDefend || _standing < DefendRules.StandSeconds || !Idle49) return;
        _post = (WorldX, WorldZ);
        var target = by != null && CombatRules.IsHostile(by) && DefendRules.Within(WorldX, WorldZ, _post.X, _post.Z, by.X, by.Z, DefendRules.AttackerRadius)
            ? by : NearestEnemy(DefendRules.NextRadius);
        Defend(target);
    }

    /// <summary>The enemy he fought is gone: the next one close by.</summary>
    void NextEnemy49()
    {
        if (!MayDefend || !Idle49)
        {
            _defending = false;
            return;
        }
        if (!_defending) _post = (WorldX, WorldZ);
        _defending = false;
        var next = NearestEnemy(DefendRules.NextRadius);
        if (next != null && DefendRules.Within(WorldX, WorldZ, _post.X, _post.Z, next.X, next.Z, DefendRules.NextRadius)) Defend(next);
    }

    void Defend(Unit target)
    {
        if (target == null || !StartAttack(target.Id)) return;
        _defending = true;
        DefendsStarted++;
    }

    // ---------------------------------------------------------------- feedback

    void ShowHit(CombatHitEvent h, Unit by)
    {
        if (_downed || _view?.Player != this) return;
        if (_hitFx == null) AddChild(_hitFx = new HeroHitFx { Name = "HitFx" });
        Vector2 from = Vector2.Zero;
        if (by != null)
        {
            var shown = _view.Units?.ShownPosition(by.Id);
            from = new Vector2((float)((shown?.X ?? by.X) - WorldX), (float)((shown?.Z ?? by.Z) - WorldZ));
        }
        float power = Mathf.Clamp(0.45f + h.Amount / 30f, 0.45f, 1f);
        float yaw = _view.Rig?.Yaw ?? 0f;
        // World direction to screen: right and down of the camera.
        var screen = from.LengthSquared() < 1e-4f ? Vector2.Zero : new Vector2(
            from.X * Mathf.Cos(yaw) - from.Y * Mathf.Sin(yaw),
            from.X * Mathf.Sin(yaw) + from.Y * Mathf.Cos(yaw)).Normalized();
        _hitFx.Hit(screen, power);
        if (GameSettings.Current.ReducedEffects) return;
        // Away from the blow, seen from the figure (it looks along -Z).
        _flinchDir = from.LengthSquared() < 1e-4f ? Vector2.Zero : (-from.Normalized()).Rotated(Facing);
        _flinchPower = power;
        _flinchT = 0f;
    }

    void UpdateFlinch(float dt)
    {
        const float seconds = 0.28f;
        if (_flinchT >= 1f) return;
        _flinchT = Mathf.Min(1f, _flinchT + dt / seconds);
        float k = Mathf.Sin(Mathf.Pi * Mathf.Sqrt(_flinchT)) * _flinchPower;
        if (_flinchT >= 1f) RollPose.Reset(_model, 0f);
        else
        {
            _model.Rotation = new Vector3(_flinchDir.Y * 0.3f * k, 0f, -_flinchDir.X * 0.3f * k);
            _model.Position = new Vector3(_flinchDir.X, 0f, _flinchDir.Y) * (0.10f * k);
        }
    }
}
