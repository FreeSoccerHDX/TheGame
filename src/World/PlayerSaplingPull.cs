using System;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.World;

// 0.34 pulling saplings: holding "interact" (left mouse) for ForestryRules.PullHoldSeconds on a growing sapling (wild,
// planted, in a forester's area) lets the hero walk there, bend down for a short pull and send a PullSaplingCommand; the
// authority checks reach and the clan right "Benutzen" (GameAuthority.Forestry.cs) and puts the sapling into the
// inventory. A short click does what it did before (pile, building, tree … under the cursor) or explains the hold.
// The work bar shows the hold and the pull ("Setzling herausziehen") above the sapling (0.36); the figure uses the "pull" work pose.
public partial class PlayerCharacter
{
    /// <summary>Tool class of the pull gesture (CharacterModel: PullKeys, no tool in the hand).</summary>
    public const string PullTool = "pull";

    ResourceId? _pullHold;
    double _pullHeld;
    Vector2 _pullScreen;
    bool _pullHoldForced;
    ResourceId? _pullId;
    int _pullTries;
    bool _pullSent;
    ResourceId? _hoverSapling;

    /// <summary>The growing sapling under the cursor (cell), or null.</summary>
    public ResourceId? HoverSapling => _hoverSapling;
    /// <summary>The sapling the hero walks to or pulls (cell), or null.</summary>
    public ResourceId? PullTarget => _pullId;
    /// <summary>The left mouse button is held on a sapling (not yet long enough).</summary>
    public bool PullHolding => _pullHold != null;
    /// <summary>Pull commands sent so far (tests).</summary>
    public int PullsSent { get; private set; }

    /// <summary>
    /// 0.36: the screen point above the sapling being held or pulled (the work bar stands there instead of at the
    /// hotbar: "direkt am Ort des Geschehens"); false when there is none or it is behind the camera.
    /// </summary>
    public bool PullBarScreen(out Vector2 screen)
    {
        screen = default;
        var id = _pullHold ?? _pullId;
        var cam = _view?.Rig?.Camera;
        if (id == null || cam == null || SaplingAt(id.Value) is not { } sp) return false;
        float ground = Mathf.Max(GroundAt(sp.X, sp.Z), WaterLevel);
        var top = new Vector3((float)(sp.X - _view.OriginX), ground + sp.H + 0.5f, (float)(sp.Z - _view.OriginZ));
        if (cam.IsPositionBehind(top)) return false;
        screen = cam.UnprojectPosition(top);
        return true;
    }

    /// <summary>Position of the growing sapling in cell <paramref name="id"/>, or null.</summary>
    (double X, double Z, float H)? SaplingAt(ResourceId id)
    {
        if (_session == null || !_session.Changes.TryGet(id, out var s) || !ForestryRules.IsSapling(s)) return null;
        int stage = ForestryRules.SaplingStage(s.Plant, _session.Changes.Now);
        return (s.Plant.X, s.Plant.Z, 0.35f + stage * 0.45f);
    }

    /// <summary>The growing sapling under a screen position (screen distance to its stem, at least 16 px), or null.</summary>
    public ResourceId? PickSapling(Vector2 screen)
    {
        if (_session == null || _view?.Rig?.Camera == null || !_view.PickGround(screen, out double gx, out double gz)) return null;
        var cam = _view.Rig.Camera;
        var right = cam.GlobalBasis.X;
        var c = ForestryRules.CellOf(gx, gz);
        ResourceId? best = null;
        float bestD = float.MaxValue;
        for (long z = c.GZ - 2; z <= c.GZ + 2; z++)
        for (long x = c.GX - 2; x <= c.GX + 2; x++)
        {
            var id = new ResourceId(ResourceKind.Tree, x, z);
            if (SaplingAt(id) is not { } sp) continue;
            float ground = Mathf.Max(GroundAt(sp.X, sp.Z), WaterLevel);
            var bottom = new Vector3((float)(sp.X - _view.OriginX), ground + 0.05f, (float)(sp.Z - _view.OriginZ));
            var top = bottom + new Vector3(0f, sp.H, 0f);
            if (cam.IsPositionBehind(bottom)) continue;
            Vector2 a = cam.UnprojectPosition(bottom), b = cam.UnprojectPosition(top);
            float radius = Mathf.Max(16f, (cam.UnprojectPosition(bottom + right * 0.4f) - a).Length());
            float d = DistanceToSegment(screen, a, b);
            if (d <= radius && d < bestD)
            {
                best = id;
                bestD = d;
            }
        }
        return best;
    }

    /// <summary>"interact" pressed on a sapling: starts the hold (true). A release before the time does a normal click.</summary>
    bool BeginPullHold(Vector2 screen)
    {
        if (InBuildMode || Swimming || PickSapling(screen) is not { } id) return false;
        _pullHold = id;
        _pullHeld = 0;
        _pullScreen = screen;
        _pullHoldForced = false;
        return true;
    }

    /// <summary>Tests: holds on the sapling as if the button stayed down for the hold time (true if a sapling is there).</summary>
    public bool HoldOnSapling(Vector2 screen)
    {
        if (!BeginPullHold(screen)) return false;
        _pullHoldForced = true;
        return true;
    }

    /// <summary>The hero walks to the sapling of cell <paramref name="id"/> and pulls it out. False if there is none.</summary>
    public bool StartPullSapling(ResourceId id)
    {
        if (_session == null || SaplingAt(id) == null) return false;
        if (Swimming)
        {
            Warn(GameAuthority.TextInWater);
            return false;
        }
        StopGathering();
        StopPickup();
        StopDrinking();
        StopUsing();
        _pullHold = null;
        _pullId = id;
        _pullTries = 0;
        _pullSent = false;
        _phase = 0f;
        return true;
    }

    /// <summary>Stops walking to / pulling a sapling and a running hold.</summary>
    public void StopPullSapling()
    {
        _pullHold = null;
        if (_pullId == null) return;
        _pullId = null;
        _working = false;
        _shownProgress = 0f;
        if (HasTarget) ClearTarget();
    }

    /// <summary>Hover text of a sapling (from UpdateHover when nothing else is under the cursor).</summary>
    void DescribeSapling(ResourceId id)
    {
        if (!_session.Changes.TryGet(id, out var s) || s.Plant == null) return;
        string kind = s.Plant.Conifer ? "Nadelbaum-Setzling" : "Laubbaum-Setzling";
        HoverTitle = s.Plant.Wild ? $"{kind} (wild)" : kind;
        HoverBlocked = Swimming;
        int pct = (int)(ForestryRules.SaplingShare(s.Plant, _session.Changes.Now) * 100);
        HoverDetail = Swimming ? GameAuthority.TextInWater
            : $"{BindingLabel("interact")} 1 s halten: herausziehen (kommt ins Inventar) · wächst: {pct} %" + (Math.Abs(s.Plant.Growth - 1) > 0.01 ? $" (Boden: {s.Plant.Growth * 100:0} % Tempo)" : "");
    }

    /// <summary>Frame update of the hold and the pull job. True while the figure pulls (no walking).</summary>
    bool UpdateSaplingPull(float dt, bool moveInput)
    {
        if (_pullHold is { } hold)
        {
            bool down = _pullHoldForced || Input.IsActionPressed("interact");
            if (!InputEnabled || moveInput || SaplingAt(hold) == null)
                _pullHold = null;
            else if (!down)
            {
                // A short click: whatever a click there did before; on a bare sapling explain the hold.
                _pullHold = null;
                if (!Interact(_pullScreen)) Notice?.Invoke(ForestryRules.TextPullHold, false);
            }
            else
            {
                _pullHeld += dt;
                WorkLabel = ForestryRules.TextPull + " – halten";
                _shownProgress = (float)Math.Clamp(_pullHeld / ForestryRules.PullHoldSeconds, 0, 1);
                if (_pullHeld >= ForestryRules.PullHoldSeconds) StartPullSapling(hold);
            }
        }
        if (_pullId is not { } id) return false;
        if (!InputEnabled || moveInput || Swimming || _job != null || _pileJob != null || _useId != 0 || _drinking || SaplingAt(id) is not { } sp)
        {
            StopPullSapling();
            return false;
        }
        double dx = sp.X - WorldX, dz = sp.Z - WorldZ, dist = Math.Sqrt(dx * dx + dz * dz);
        if (!_working && dist > ForestryRules.PullReach)
        {
            if (!HasTarget)
            {
                if (++_pullTries > 3)
                {
                    Warn("Kein Weg dorthin");
                    StopPullSapling();
                    return false;
                }
                // Beside the sapling, from another side on later tries.
                double ux = dist > 1e-3 ? -dx / dist : 1, uz = dist > 1e-3 ? -dz / dist : 0;
                double angle = (_pullTries - 1) * 0.9, stand = Radius + 0.55;
                double rx = ux * Math.Cos(angle) - uz * Math.Sin(angle), rz = ux * Math.Sin(angle) + uz * Math.Cos(angle);
                WalkTo(sp.X + rx * stand, sp.Z + rz * stand);
            }
            return false;
        }
        if (HasTarget) ClearTarget();
        if (dist > 1e-3) Facing = Mathf.Atan2((float)-dx, (float)-dz);
        if (!_working)
        {
            _working = true;
            _phase = 0f;
        }
        ShowTool(PullTool);
        WorkLabel = ForestryRules.TextPull;
        _phase += dt / (float)ForestryRules.PullSeconds;
        _shownProgress = Mathf.Clamp(_phase, 0f, 1f);
        if (!_pullSent && _phase >= 0.7f)
        {
            _pullSent = true;
            PullsSent++;
            _session.Actions?.Send(new PullSaplingCommand(id));
        }
        if (_phase >= 1f)
        {
            _phase = 0f;
            _pullId = null;
            _working = false;
            _shownProgress = 0f;
            return false;
        }
        return true;
    }
}
