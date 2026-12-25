using System;
using System.Collections.Generic;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.World;

/// <summary>
/// 0.14 enemies in the unit view: hostile units (CombatRules.IsHostile) are drawn with their own
/// <see cref="EnemyModel"/> (wolf, bandit; a handful near the camera, no crowd instances) instead of a gnome.
/// Also: health bars over damaged units and enemies (2D, drawn on the unit UI layer), a red ring under the
/// enemy below the mouse (<see cref="HoverEnemy"/>, the attack cursor reads it), hit feedback from
/// <see cref="CombatHitEvent"/>s (red flash of the enemy, floating damage numbers, hit and death sounds, the
/// death animation) and wolf howls at night.
/// </summary>
public partial class UnitView
{
    /// <summary>Health bars within this distance of the camera's ground point (m).</summary>
    public const float HealthBarRadius = 70f;

    readonly Dictionary<long, EnemyModel> _enemyModels = new();
    readonly List<EnemyModel> _dyingModels = new();
    readonly HashSet<long> _killed = new();
    HealthBarOverlay _bars;
    MeshInstance3D _hoverRing;
    Unit _hoverEnemy;
    Vector2 _hoverAt;

    /// <summary>
    /// 0.40: the unit a click at this point means. A moving enemy can slip out of the exact pick for one frame while the
    /// cursor still shows it as the target: then the enemy shown there counts (before, such a click did nothing).
    /// </summary>
    public Unit PickClicked(Vector2 screen) =>
        PickUnit(screen) ?? (_hoverEnemy != null && _hoverAt.DistanceTo(screen) < 12f ? _store.Get(_hoverEnemy.Id) : null);

    double _hoverTimer, _howlTimer = 20;
    IGameActions _combatActions;

    /// <summary>The enemy under the mouse cursor (or the test aim), refreshed about 15 times a second.</summary>
    public Unit HoverEnemy => _hoverEnemy;
    /// <summary>Enemies drawn in the last frame (tests).</summary>
    public int EnemiesDrawn { get; private set; }
    int _enemiesThisFrame;
    /// <summary>Health bars drawn in the last frame (tests).</summary>
    public int HealthBarsShown => _bars?.Count ?? 0;
    /// <summary>Hits seen through CombatHitEvents (tests) and the floating numbers shown.</summary>
    public int HitsSeen { get; private set; }
    /// <summary>
    /// 0.37: blows of own units that started while the figure had no full model (just spawned, or a crowd instance): the
    /// swing is picked up where it should be when the full model comes, so the blow still lands at the hit phase.
    /// </summary>
    readonly System.Collections.Generic.Dictionary<long, (double At, float Windup, long Tick)> _pendingStrikes = new();

    void ResumeStrike(Shown s)
    {
        if (_pendingStrikes.Count == 0 || !_pendingStrikes.Remove(s.Unit.Id, out var pend) || s.Full == null) return;
        float elapsed = (float)(_simTime - pend.At); // 0.49: game time since it arrived
        if (elapsed < pend.Windup) s.Full.Model.StartStrike(pend.Windup, elapsed, pend.Tick);
    }

    /// <summary>0.32: attack starts of enemies seen through UnitStrikeEvents (tests).</summary>
    public int StrikesSeen { get; private set; }
    /// <summary>0.33: blows of workers and soldiers seen through UnitStrikeEvents (tests).</summary>
    public int OwnStrikesSeen { get; private set; }
    /// <summary>Death animations started (tests).</summary>
    public int DeathsSeen { get; private set; }

    /// <summary>The model of an enemy (tests), or null.</summary>
    public EnemyModel EnemyModelOf(long id) => _enemyModels.TryGetValue(id, out var m) ? m : null;

    void DrawEnemy(Shown s, float dt)
    {
        var u = s.Unit;
        if (!_enemyModels.TryGetValue(u.Id, out var m))
        {
            m = EnemyModel.For(u.Kind);
            m.Name = "Enemy" + u.Id;
            AddChild(m);
            _enemyModels[u.Id] = m;
        }
        if (s.Full != null) Release(s);
        m.Visible = true;
        m.Position = s.Pos;
        m.Rotation = new Vector3(0f, s.Facing, 0f);
        if (m is CombatDroneModel drone) drone.Roof = RoofBelow(u.X, u.Z); // 0.46
        TroopModels.Update(m, u, _selected.Contains(u.Id), dt, (float)_simTime); // 0.33: team colour, selection, own troops' swings
        m.Animate(dt, s.Speed, u.Activity == UnitActivity.Work, EnemyDatabase.Get(u.Kind)?.AttackSeconds ?? MilitaryRules.Get(u.Kind)?.AttackSeconds ?? 1.3f);
        if (CaveThemes.IsBoss(u.Kind)) BossSteps(m); // 0.40 (UnitViewSteps40.cs)
        _enemiesThisFrame++;
    }

    /// <summary>0.46: height of the tallest building right below a flying unit (0 = open ground).</summary>
    float RoofBelow(double x, double z)
    {
        float top = 0f;
        if (_view.Session?.Buildings is { } store)
            foreach (var b in store.Near(x, z, 2))
                if (b.Level == 0 && b.Construction == null && BuildingDatabase.Get(b.Def) is { } def && b.GetFootprint(def).DistanceTo(x, z) < 1.2) top = Mathf.Max(top, def.Height);
        return top;
    }

    void HideEnemy(long id)
    {
        if (_enemyModels.TryGetValue(id, out var m) && m.Visible) m.Visible = false;
    }

    /// <summary>A unit left the store: a killed enemy falls over, others just vanish.</summary>
    void EnemyRemoved(Unit u)
    {
        if (u == null || !_enemyModels.Remove(u.Id, out var m)) return;
        if (_killed.Remove(u.Id) && m.Visible)
        {
            m.Die();
            _dyingModels.Add(m);
            DeathsSeen++;
        }
        else m.QueueFree();
    }

    /// <summary>Per frame after the units are drawn: dying models, hover ring, health bars, events, howls.</summary>
    void ProcessCombat(double delta)
    {
        float dt = (float)(delta * SimRate); // 0.49: game time
        EnemiesDrawn = _enemiesThisFrame;
        _enemiesThisFrame = 0;
        ProcessWorkerDeaths(dt); // 0.14 (UnitViewDeaths.cs)
        for (int i = _dyingModels.Count - 1; i >= 0; i--)
        {
            var m = _dyingModels[i];
            m.Animate(dt, 0f, false, 1f);
            if (m.DeathLeft <= 0f)
            {
                m.QueueFree();
                _dyingModels.RemoveAt(i);
            }
        }
        HookCombatEvents();
        UpdateHover(delta);
        UpdateBars();
        Howls(delta);
    }

    /// <summary>Radius in metres of the "attack_nearest" key (F).</summary>
    public const double AttackKeyRadius = 25;

    /// <summary>"attack_nearest": the hero attacks the nearest enemy within <see cref="AttackKeyRadius"/>.</summary>
    bool AttackNearest(PlayerCharacter p)
    {
        var u = p.NearestEnemy(AttackKeyRadius);
        if (u == null) return false;
        return p.StartAttack(u.Id);
    }

    // ---------------------------------------------------------------- hover ring

    void UpdateHover(double delta)
    {
        var p = _view.Player;
        _hoverTimer -= delta;
        if (_hoverTimer <= 0)
        {
            _hoverTimer = 0.066;
            Unit hit = null;
            _hoverUnit = null;
            if (p != null && p.InputEnabled && !p.InBuildMode)
            {
                var screen = p.AimOverride ?? GetViewport().GetMousePosition();
                var u = PickUnit(screen);
                _hoverUnit = u;
                if (u != null && CombatRules.IsHostile(u)) hit = u;
                _hoverAt = screen;
            }
            _hoverEnemy = hit;
        }
        if (_hoverEnemy != null && _store.Get(_hoverEnemy.Id) == null) _hoverEnemy = null;
        if (_hoverUnit != null && _store.Get(_hoverUnit.Id) == null) _hoverUnit = null;
        if (_hoverRing == null)
        {
            _hoverRing = new MeshInstance3D
            {
                Name = "EnemyRing",
                Mesh = new TorusMesh { InnerRadius = 0.5f, OuterRadius = 0.6f, Rings = 28, RingSegments = 4 },
                MaterialOverride = new StandardMaterial3D
                {
                    ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                    Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                    AlbedoColor = new Color(1f, 0.18f, 0.12f, 0.9f),
                    NoDepthTest = true,
                },
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                Visible = false,
            };
            AddChild(_hoverRing);
        }
        // The ring also marks the hero's current attack target.
        var mark = _hoverEnemy ?? (p != null && p.AttackTargetId != 0 ? _store.Get(p.AttackTargetId) : null);
        // 0.40: not in first person: the pulsing red circle under the troll looked like one of his attacks. There the
        // crosshair turns red instead (CaveHud).
        if (mark != null && _view.Rig?.FirstPerson != true && _shown.TryGetValue(mark.Id, out var s) && s.Visible)
        {
            float r = CombatRules.RadiusOf(mark) * 2.2f + 0.3f;
            _hoverRing.Position = s.Pos + new Vector3(0f, 0.08f, 0f);
            float pulse = 1f + 0.06f * Mathf.Sin((float)_time * 6f);
            _hoverRing.Scale = new Vector3(r * pulse, 0.25f, r * pulse);
            _hoverRing.Visible = true;
        }
        else _hoverRing.Visible = false;
    }

    /// <summary>Is the enemy ring visible (tests)?</summary>
    public bool EnemyRingVisible => _hoverRing?.Visible == true;

    // ---------------------------------------------------------------- health bars

    void UpdateBars()
    {
        if (_bars == null && _layer != null)
        {
            _bars = new HealthBarOverlay { Name = "HealthBars", MouseFilter = Control.MouseFilterEnum.Ignore };
            _bars.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            _layer.AddChild(_bars);
            _layer.MoveChild(_bars, 0);
        }
        if (_bars == null) return;
        _bars.Entries.Clear();
        var cam = _view.Rig?.Camera;
        if (cam != null)
        {
            var cp = cam.GlobalPosition;
            double cx = cp.X + _view.OriginX, cz = cp.Z + _view.OriginZ;
            float r2 = HealthBarRadius * HealthBarRadius;
            foreach (var s in _shown.Values)
            {
                var u = s.Unit;
                if (!s.Visible || u.Damage <= 0f) continue;
                double dx = u.X - cx, dz = u.Z - cz;
                if (dx * dx + dz * dz > r2) continue;
                bool hostile = CombatRules.IsHostile(u);
                float h = _enemyModels.TryGetValue(u.Id, out var m) ? m.Height : WorkerModel.Height; // 0.33: also the Reiter and the Rammbock
                var top = s.Pos + new Vector3(0f, h + 0.25f, 0f);
                if (cam.IsPositionBehind(top)) continue;
                _bars.Entries.Add((cam.UnprojectPosition(top), CombatRules.Fraction(u), hostile, 1f));
            }
            AddPlayerBars(cam, cx, cz, r2); // 0.14: heroes (UnitViewPlayers.cs)
        }
        _bars.QueueRedraw();
    }

    // ---------------------------------------------------------------- hit feedback

    void HookCombatEvents()
    {
        var actions = _view.Session?.Actions;
        if (ReferenceEquals(actions, _combatActions)) return;
        if (_combatActions != null) _combatActions.EventReceived -= OnCombatEvent;
        _combatActions = actions;
        if (_combatActions != null) _combatActions.EventReceived += OnCombatEvent;
    }

    public override void _ExitTree()
    {
        if (_combatActions != null) _combatActions.EventReceived -= OnCombatEvent;
        _combatActions = null;
    }

    void OnCombatEvent(GameEvent e)
    {
        if (e is PlayerHealthEvent ph && IsInstanceValid(this))
        {
            OnPlayerHealth(ph); // 0.14: bars over the heroes (UnitViewPlayers.cs)
            return;
        }
        if (e is OrderNoteEvent note && IsInstanceValid(this))
        {
            ShowOrderNote(note); // why an order cannot be done (UnitOrderNotes.cs)
            return;
        }
        if (e is HeroDownEvent hd && IsInstanceValid(this))
        {
            // 0.14: another hero falls or stands again (the own hero: PlayerDeath.cs).
            if (_combatActions != null && hd.NetId != _combatActions.LocalNetId) _view.Remotes?.Get(hd.NetId)?.SetDown(hd.Down, hd.X, hd.Z);
            return;
        }
        if (e is UnitStrikeEvent st && IsInstanceValid(this))
        {
            // 0.32: an enemy starts an attack; its swing hits when the damage comes (CombatHitEvent after st.Windup s).
            StrikesSeen++;
            if (_enemyModels.TryGetValue(st.Unit, out var sm)) sm.StartStrike(st.Windup, tick: st.Tick);
            else if (_shown.TryGetValue(st.Unit, out var ss)) // 0.33: a worker's or soldier's blow (GameAuthority.Blows.cs)
            {
                OwnStrikesSeen++;
                if (ss.Full != null) ss.Full.Model.StartStrike(st.Windup, 0f, st.Tick);
                else { if (_pendingStrikes.Count > 256) _pendingStrikes.Clear(); _pendingStrikes[st.Unit] = (_simTime, st.Windup, st.Tick); } // 0.37: shown as a crowd figure or not drawn yet
            }
            else _pendingStrikes[st.Unit] = (_simTime, st.Windup, st.Tick); // 0.37: a just spawned unit not in the view yet
            return;
        }
        if (e is BossSlamEvent bs && IsInstanceValid(this))
        {
            // 0.32: the boss raises its club with both arms and slams the ground when the warning circle closes.
            bool sweep = BossAttackRules.KindOf(bs.Kind) == BossAttack.Sweep; // 0.40: the club sweep has its own pose
            if (_enemyModels.TryGetValue(bs.Unit, out var bm)) bm.StartStrike(bs.Seconds, slam: !sweep, tick: bs.Tick, sweep: sweep);
            return;
        }
        if (e is not CombatHitEvent h || !IsInstanceValid(this)) return;
        HitsSeen++;
        Vector3 at;
        float top;
        bool firstPerson = _view.Rig?.FirstPerson == true; // 0.49
        bool hostileTarget = false;
        EnemyKindDef kind = null;
        Unit target = null;
        if (h.Target != 0)
        {
            var u = target = _store.Get(h.Target);
            hostileTarget = u != null && CombatRules.IsHostile(u);
            if (hostileTarget) kind = EnemyDatabase.Get(u.Kind);
            if (_shown.TryGetValue(h.Target, out var s) && s.Visible) at = s.Pos;
            else at = Ground(h.X, h.Z);
            top = hostileTarget && _enemyModels.TryGetValue(h.Target, out var m) ? m.Height : WorkerModel.Height;
            if (hostileTarget && _enemyModels.TryGetValue(h.Target, out var em)) em.Flash(firstPerson);
            if (h.Killed) _killed.Add(h.Target);
        }
        else
        {
            bool me = _combatActions != null && h.TargetNet == _combatActions.LocalNetId && _view.Player != null;
            at = me ? _view.Player.Position : Ground(h.X, h.Z);
            top = 1.9f;
            if (me) AudioManager.Play(Sfx.HeroHurt);
        }
        // Floating damage: white on enemies, red on own workers and heroes.
        var color = hostileTarget ? new Color(1f, 0.95f, 0.85f) : new Color(1f, 0.35f, 0.3f);
        var number = at + new Vector3(0f, top + 0.2f, 0f);
        if (firstPerson && hostileTarget && _view.Rig.Camera is { } eye)
        {
            // 0.49: from so close the top of a troll is above the screen: number and sparks come from where the blow lands.
            var back = (eye.Position - at) with { Y = 0f };
            back = back.LengthSquared() > 0.01f ? back.Normalized() : Vector3.Back;
            number = at + back * CombatRules.RadiusOf(_store.Get(h.Target)) + new Vector3(0f, Mathf.Min(top * 0.62f, eye.Position.Y - at.Y - 0.1f), 0f);
            _view.Effects?.HitSparks(number, back, kind?.HitSound is "hit_stone" or "hit_bone" ? new Color(1f, 0.82f, 0.45f) : new Color(0.62f, 0.1f, 0.07f));
        }
        _view.Effects?.FloatingText(number.X + _view.OriginX, number.Z + _view.OriginZ, number.Y, $"-{Mathf.RoundToInt(h.Amount)}", color);
        AudioManager.PlayAt(Sfx.Known(CombatSounds.Hit(target), Sfx.CombatHit), at + new Vector3(0f, 0.6f, 0f));
        var by = h.By != 0 ? _store.Get(h.By) : null;
        if (by?.Kind == CombatRules.Wolf && GD.Randf() < 0.5f) AudioManager.PlayAt(Sfx.WolfGrowl, at);
        if (h.Killed && h.Target != 0)
        {
            string sound = Sfx.Known(CombatSounds.Death(target), hostileTarget ? Sfx.BanditDeath : Sfx.WorkerDeath); // 0.14: own death sound of workers; 0.51: and of machines
            AudioManager.PlayAt(sound, at + new Vector3(0f, 0.5f, 0f));
            if (sound == Sfx.WorkerDeath) GD.Print($"[death] worker #{h.Target} sound {sound}");
        }
    }

    Vector3 Ground(double x, double z) =>
        new((float)(x - _view.OriginX), Mathf.Max(TileBuilder.SurfaceHeight(_view.Generator, x, z), -0.5f), (float)(z - _view.OriginZ));

    // ---------------------------------------------------------------- night howls

    void Howls(double delta)
    {
        _howlTimer -= delta;
        if (_howlTimer > 0) return;
        _howlTimer = 25 + GD.Randf() * 35;
        if ((_view.Session?.Clock?.Night ?? 0) < 0.5) return;
        var cam = _view.Rig?.Camera;
        if (cam == null) return;
        foreach (var (id, m) in _enemyModels)
        {
            if (!m.Visible || _store.Get(id)?.Kind != CombatRules.Wolf) continue;
            if (m.GlobalPosition.DistanceTo(cam.GlobalPosition) > 150f) continue;
            AudioManager.PlayAt(Sfx.WolfHowl, m.GlobalPosition + new Vector3(0f, 1f, 0f));
            return;
        }
    }
}

/// <summary>Draws the health bars collected this frame (screen position of the top, share of health, enemy).</summary>
public partial class HealthBarOverlay : Control
{
    public readonly List<(Vector2 At, float Fraction, bool Hostile, float Alpha)> Entries = new();
    public int Count => Entries.Count;

    public override void _Draw()
    {
        float scale = Math.Max(1f, UI.UiScale.Factor);
        var size = new Vector2(38f, 6f) * scale;
        foreach (var (at, f, hostile, alpha) in Entries)
        {
            var rect = new Rect2(at - new Vector2(size.X * 0.5f, size.Y), size);
            DrawRect(rect.Grow(1.5f), new Color(0f, 0f, 0f, 0.75f * alpha));
            var fill = hostile ? new Color(0.9f, 0.18f, 0.12f) : f > 0.5f ? new Color(0.35f, 0.85f, 0.3f) : f > 0.3f ? new Color(0.95f, 0.75f, 0.2f) : new Color(0.95f, 0.3f, 0.2f);
            fill.A = alpha; // 0.14: heroes' bars fade out
            DrawRect(new Rect2(rect.Position, new Vector2(rect.Size.X * Mathf.Clamp(f, 0f, 1f), rect.Size.Y)), fill);
        }
    }
}
