using System;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Net;

namespace Gnomeworks.World;

/// <summary>
/// Figure of another player: a <see cref="CharacterModel"/> in the player's colour, moved by
/// <see cref="RemoteMotion"/> (interpolated MoveStates) and a name tag above the head. Keeps
/// world coordinates; the render position follows the floating origin of the <see cref="WorldView"/>.
/// Hidden until the first state arrives. Child of the <see cref="RemotePlayerSet"/>.
/// </summary>
public partial class RemotePlayer : Node3D
{
    /// <summary>Anchor of the name tag above the feet (just over the hair).</summary>
    const float TagHeight = 2.08f;
    const int TagFontSize = 40;
    const float TagPixelSize = 0.004f;
    /// <summary>Font size of the name on screen in pixels, at every zoom level.</summary>
    const float TagScreenPx = 22f;
    /// <summary>Gap between head and name in label pixels (scales with the tag).</summary>
    const float TagGap = 10f;

    WorldView _view;
    CharacterModel _model;
    Label3D _tag;
    string _tool;
    RemoteMotion.Pose _pose;
    bool _placed;
    double _lastX, _lastZ;
    float _lastWorkPhase = -1f;
    Color _tagColor, _tagOutline;
    Vector2 _tagSize; // text size in label pixels
    float _tagLift;   // current stacking lift in screen pixels

    public PlayerInfo Info { get; private set; }
    /// <summary>0.30: clan name and colour of a player (null = no own clan); set by Main. Shown as "[Clan]" under the name.</summary>
    public static Func<PlayerInfo, (string Name, Color Color)?> ClanOf { get; set; }
    /// <summary>0.30: the clan shown in the tag (tests).</summary>
    public string ClanShown { get; private set; }
    public RemoteMotion Motion { get; } = new();
    /// <summary>World position currently drawn (valid once a state arrived).</summary>
    public double WorldX => _pose.X;
    public double WorldZ => _pose.Z;
    public float Elevation => _pose.Elevation;
    public float Facing => _pose.Facing;
    /// <summary>Last drawn pose (position, swing phase, tool …).</summary>
    public RemoteMotion.Pose Pose => _pose;
    public bool HasState => Motion.HasState;
    /// <summary>0.49: for the ripples in the water (WaterRings49.cs).</summary>
    public (double X, double Z, float Y, bool Swims, float Speed) WaterState => (_pose.X, _pose.Z, _pose.Elevation, _pose.Swimming, _pose.Speed);
    /// <summary>Opacity of the name tag (0 = hidden by distance), for tests.</summary>
    public float TagAlpha { get; private set; }

    public void Init(WorldView view, PlayerInfo info)
    {
        _view = view;
        Info = info;
    }

    public override void _Ready()
    {
        Visible = false; // until the first state
        _model = new CharacterModel { Name = "Model" };
        AddChild(_model);
        if (Info?.Skin != null) GD.Print($"[net] figure of '{Info.Name}' wears {Info.Skin}");
        _tag = new Label3D
        {
            Name = "NameTag",
            FontSize = TagFontSize,
            PixelSize = TagPixelSize,
            OutlineSize = 12,
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            VerticalAlignment = VerticalAlignment.Bottom,
            Offset = new Vector2(0f, TagGap),
            Position = new Vector3(0f, TagHeight, 0f),
            // Always on top (trees, hills, the canopy cut), below floating texts and pile icons (10).
            NoDepthTest = true,
            Shaded = false,
            RenderPriority = 6,
            OutlineRenderPriority = 5,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddChild(_tag);
        ApplyInfo();
    }

    /// <summary>0.49: the look the figure wears (HeroSkin code).</summary>
    public string Look => _model?.Skin.Code;
    /// <summary>The figure (tests).</summary>
    public CharacterModel Model => _model;

    /// <summary>Name or colour changed (PlayerJoined again with new data).</summary>
    public void SetInfo(PlayerInfo info)
    {
        Info = info;
        ApplyInfo();
    }

    void ApplyInfo()
    {
        if (_model == null || Info == null) return;
        int index = Info.ColorIndex;
        _model.SetColorIndex(index);
        _model.SetSkin(HeroSkin.Parse(Info.Skin));
        _tag.Position = new Vector3(0f, Mathf.Max(TagHeight, _model.TopHeight + 0.12f), 0f); // above tall hats
        var c = CharacterModel.TunicColor(index);
        // Silhouette behind trees and hills in the player's colour (lightened, so dark colours still show).
        _model.SetSilhouetteColor(c.Lerp(Colors.White, 0.35f) with { A = 0.6f });
        _tagColor = c.Lerp(Colors.White, 0.62f);
        _tagOutline = c.Darkened(0.72f) with { A = 0.9f };
        _tag.Raw().Text = Info.Name ?? "";
        // 0.30 clans: "[Clan]" on a second line; the tag takes the clan's colour.
        var clan = ClanOf?.Invoke(Info);
        ClanShown = clan?.Name;
        if (clan is { } cl)
        {
            _tag.Text += $"\n[{cl.Name}]";
            _tagColor = cl.Color.Lerp(Colors.White, 0.45f);
            _tagOutline = cl.Color.Darkened(0.75f) with { A = 0.9f };
        }
        _tag.HorizontalAlignment = HorizontalAlignment.Center;
        var font = _tag.Font ?? ThemeDB.FallbackFont;
        int lines = _tag.Text.Split('\n').Length;
        _tagSize = font == null
            ? new Vector2(_tag.Text.Length * TagFontSize * 0.55f, TagFontSize * 1.2f * lines)
            : font.GetMultilineStringSize(_tag.Text, HorizontalAlignment.Center, -1f, TagFontSize);
        _tagSize += new Vector2(_tag.OutlineSize, _tag.OutlineSize * 0.5f);
        UpdateTag();
    }

    // ---------------------------------------------------------------- tag stacking (driven by RemotePlayerSet)

    /// <summary>
    /// Screen rectangle of the name tag as it would be without stacking lift (pixels); false if
    /// the tag is not shown or behind the camera.
    /// </summary>
    internal bool TagRect(Camera3D cam, out Rect2 rect)
    {
        rect = default;
        if (!Visible || _tag == null || !_tag.Visible || !_tag.IsInsideTree()) return false;
        var anchor = _tag.GlobalPosition;
        if (cam.IsPositionBehind(anchor)) return false;
        Vector2 a = cam.UnprojectPosition(anchor);
        const float k = TagScreenPx / TagFontSize; // label pixels -> screen pixels (see UpdateTag)
        var size = _tagSize * k;
        float bottom = a.Y - TagGap * k;
        rect = new Rect2(a.X - size.X * 0.5f, bottom - size.Y, size.X, size.Y);
        return true;
    }

    /// <summary>Moves the tag up by <paramref name="px"/> screen pixels (eased) so it does not cover another one.</summary>
    internal void SetTagLift(float px, float dt)
    {
        if (_tag == null) return;
        _tagLift = dt <= 0f ? px : Mathf.Lerp(_tagLift, px, 1f - Mathf.Exp(-dt * 12f));
        if (Mathf.Abs(_tagLift - px) < 0.05f) _tagLift = px;
        _tag.Offset = new Vector2(0f, TagGap + _tagLift * TagFontSize / TagScreenPx);
    }

    /// <summary>A movement state arrived (receive time = now). Older states than the newest are dropped.</summary>
    public bool Push(MoveState state)
    {
        if (_down) return false; // 0.14: lies where he fell (PlayerDeathRemote.cs)
        if (_awaitUp)
        {
            // Only states from the respawn spot on (older ones from the fall are still on their way).
            if ((state.X - _upX) * (state.X - _upX) + (state.Z - _upZ) * (state.Z - _upZ) > 6.0 * 6.0) return false;
            _awaitUp = false;
            _placed = false;
            _fadeIn = 0f;
            Motion.Restart();
        }
        if (!Motion.Push(state, Now())) return false;
        if (!_placed && IsInsideTree())
        {
            // First state: appear right there, without walking in from nowhere.
            Refresh(0f);
            Visible = true;
        }
        return true;
    }

    public override void _Process(double delta)
    {
        using var prof = Gnomeworks.Game.Profiler.Scope("remotes"); // 0.15 profiler
        if (ProcessDeath((float)delta)) return; // 0.14 (PlayerDeathRemote.cs)
        if (!Motion.HasState) return;
        if (!_placed) Visible = true;
        Refresh((float)delta);
    }

    /// <summary>Re-applies the render position after a floating-origin shift.</summary>
    public void OnOriginChanged()
    {
        if (_placed) UpdateTransform();
    }

    void Refresh(float dt)
    {
        if (_view == null || _model == null) return;
        Motion.Advance(dt);
        _pose = Motion.Sample(Now());

        // Walking backwards (moved against the facing): the stride plays in reverse, as for the local player.
        bool backward = false;
        if (_placed && dt > 0f)
        {
            float vx = (float)(_pose.X - _lastX) / dt, vz = (float)(_pose.Z - _lastZ) / dt;
            float v = Mathf.Sqrt(vx * vx + vz * vz);
            var forward = new Vector2(-Mathf.Sin(_pose.Facing), -Mathf.Cos(_pose.Facing));
            backward = v > 0.5f && v < 20f && new Vector2(vx, vz).Dot(forward) < -0.3f * v;
        }
        _lastX = _pose.X;
        _lastZ = _pose.Z;
        _placed = true;

        if (_view.Session?.Boats is { Count: > 0 } boats && Info != null) // 0.40: aboard a ship: BoatView draws him there, the name tag stays
        {
            var ship = boats.WithHero(Info.NetId);
            _model.Visible = ship == null;
            if (ship != null) _pose = _pose with { X = _view.Boats?.Get(ship.Id)?.X ?? ship.X, Z = _view.Boats?.Get(ship.Id)?.Z ?? ship.Z, Elevation = 0.4f };
        }
        else if (!_model.Visible) _model.Visible = true;
        UpdateTransform();
        if (_pose.Tool != _tool)
        {
            _tool = _pose.Tool;
            _model.SetTool(_tool);
        }
        _model.Animate(dt, _pose.Speed, _pose.Swimming, backward, _pose.WorkPhase, _pose.Airborne);
        PoseRoll49(dt); // 0.49 dodge roll
        RemoteBuildHit(); // 0.13: hammer sound of another player's construction work
        UpdateTag();
    }

    float _rollT = -1f;

    /// <summary>Dodge rolls seen (tests).</summary>
    public int RollsSeen { get; private set; }

    /// <summary>0.49: this hero rolls aside (HeroDodgeEvent); his way comes with his states.</summary>
    public void Roll(double dx, double dz)
    {
        if (_down) return;
        _rollT = 0f;
        RollsSeen++;
        Core.AudioManager.PlayAt(Core.Sfx.DodgeRoll, GlobalPosition + new Vector3(0f, 0.6f, 0f));
    }

    void PoseRoll49(float dt)
    {
        if (_rollT < 0f) return;
        _rollT += dt;
        RollPose.Apply(_model, _pose.Facing, _rollT, _model.TopHeight);
        if (_rollT >= Game.DodgeRules.Seconds) _rollT = -1f;
    }

    void UpdateTransform()
    {
        if (_view == null) return;
        Position = new Vector3((float)(_pose.X - _view.OriginX), _pose.Elevation, (float)(_pose.Z - _view.OriginZ));
        if (_model != null) _model.Rotation = new Vector3(0f, _pose.Facing, 0f);
    }

    /// <summary>
    /// Keeps the name the same size on screen at every zoom (like the floating texts, which
    /// never drop below a minimum) and fades it out for players far beyond the visible area.
    /// </summary>
    void UpdateTag()
    {
        if (_tag == null || !IsInsideTree()) return;
        var vp = GetViewport();
        var cam = vp?.GetCamera3D();
        if (cam == null) return;
        var anchor = _tag.GlobalPosition;
        float dist = anchor.DistanceTo(cam.GlobalPosition);
        float viewHeight, px = vp.GetVisibleRect().Size.Y;
        if (cam.Projection == Camera3D.ProjectionType.Orthogonal) viewHeight = cam.Size;
        else
        {
            float depth = Mathf.Max((anchor - cam.GlobalPosition).Dot(-cam.GlobalBasis.Z), 0.1f);
            viewHeight = 2f * depth * Mathf.Tan(Mathf.DegToRad(cam.Fov) * 0.5f);
        }
        if (px > 0f)
        {
            float scale = Mathf.Max(0.05f, TagScreenPx * viewHeight / (TagFontSize * TagPixelSize * px));
            _tag.Scale = new Vector3(scale, scale, scale);
        }

        // Visible range grows with the zoom: everything on screen keeps its name, far-away
        // players towards the horizon fade out instead of cluttering it.
        float zoom = _view?.Rig?.Distance ?? 85f;
        float near = zoom * 1.5f + 80f, far = near * 1.35f;
        float t = Mathf.Clamp((dist - near) / (far - near), 0f, 1f);
        float alpha = 1f - t * t * (3f - 2f * t);
        TagAlpha = alpha;
        bool show = alpha > 0.01f && !string.IsNullOrEmpty(_tag.Text);
        if (_tag.Visible != show) _tag.Visible = show;
        if (!show) return;
        _tag.Modulate = _tagColor with { A = alpha };
        _tag.OutlineModulate = _tagOutline with { A = _tagOutline.A * alpha };
    }

    static double Now() => Time.GetTicksUsec() * 1e-6;

    /// <summary>
    /// 0.13: another player swings the hammer (tool "hammer" in the MoveState): when the received swing
    /// passes the hit, the construction hit plays in front of the figure (rate-limited, see WorkSounds).
    /// </summary>
    void RemoteBuildHit()
    {
        float ph = _pose.WorkPhase;
        bool hit = _tool == "hammer" && ph >= CharacterModel.StrikePhase && (_lastWorkPhase < CharacterModel.StrikePhase || _lastWorkPhase > ph);
        _lastWorkPhase = ph;
        if (!hit || _view == null || !Visible) return;
        var at = Position + new Vector3(-Mathf.Sin(_pose.Facing) * 0.7f, 0.6f, -Mathf.Cos(_pose.Facing) * 0.7f);
        if (WorkSounds.TryPlay(Core.Sfx.BuildHit, 0x5300_0000_0000L ^ (Info?.NetId ?? 0), at)) SiteDust.Puff(_view, at);
    }
}
