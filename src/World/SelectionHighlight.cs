using System;
using System.Collections.Generic;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

// CONTRACT. Owner: highlight agent. Signatures are fixed; bodies implemented.

/// <summary>
/// Shows what the mouse points at and what the player is going for:
/// hover = soft outline around the tree/rock (warning tint when it cannot be worked, e.g. no
/// tool) or a soft ring around an item pile; target = strong outline plus a ground ring that
/// stays until the job ends, with a short pulse when a new target is chosen (click feedback).
/// Follows the effect proxy of a node while it is worked on (HarvestEffects.ProxyOf) and
/// floating-origin shifts. Child of the WorldView.
/// </summary>
/// <remarks>
/// Technique: stencil outline. A copy of the object's mesh (welded, smooth normals) is drawn
/// four times in the transparent pass: a soft tint of the visible surface (shaders/highlight_tint.gdshader), a mask that writes stencil 1 over the whole silhouette
/// (shaders/highlight_mask.gdshader), then a thin line and a wider faint halo, each the same mesh
/// grown by a fixed number of screen pixels and drawn only where the stencil is still 0
/// (shaders/highlight_outline.gdshader). So the outline is a clean band outside the silhouette at
/// every zoom, never fills the object (a crown cut away by CanopyFade stays see-through; the band
/// of a cut crown is dropped for hover, kept faint for the target, using the canopy globals) and
/// never covers the visible player figure (stencil 64, CharacterModel). The tint pass gives the
/// object's visible surface a very soft rim (flashes on a new target). Ground rings are
/// terrain-following disc meshes (shaders/highlight_ring.gdshader) built once per target. Target
/// outline and ring keep a faint x-ray where something opaque hides them.
/// The setters may be called every frame or only on changes (same id / pile = no reset, no pulse);
/// call SetHover again when only <c>blocked</c> changes. Nothing is allocated per frame.
/// </remarks>
public partial class SelectionHighlight : Node3D
{
    // ---------------------------------------------------------------- look

    /// <summary>Hover: warm light.</summary>
    static readonly Color HoverColor = new(1.0f, 0.9f, 0.64f);
    /// <summary>Hover on something that cannot be worked right now (no tool): amber-red.</summary>
    static readonly Color BlockedColor = new(1.0f, 0.42f, 0.18f);
    /// <summary>Target: the UI accent (UiTheme.AccentHover), brighter and more saturated.</summary>
    static readonly Color TargetColor = new(0.3f, 0.82f, 1.0f);

    const float HoverEnergy = 1.25f, TargetEnergy = 1.4f;
    const float HoverLinePx = 2.0f, HoverHaloPx = 4.5f;
    const float TargetLinePx = 2.8f, TargetHaloPx = 6.0f;
    const float HoverHaloAlpha = 0.32f, TargetHaloAlpha = 0.38f;
    const float TargetLineXray = 0.45f, TargetHaloXray = 0.22f, TargetRingXray = 0.5f;
    /// <summary>Alpha the target outline keeps where CanopyFade cuts the crown away (hover: none).</summary>
    const float TargetCutKeep = 0.35f;
    /// <summary>Soft rim tint on the object's own visible surface (alpha); the flash adds to the target's.</summary>
    const float HoverTint = 0.035f, TargetTint = 0.035f, TargetFlashTint = 0.3f;

    const float PulseTime = 0.35f;     // confirmation of a new target
    const float HoverFadeIn = 0.1f;
    const float TargetFadeOut = 0.2f;
    const float PileRingRadius = 0.55f;
    const float RingLift = 0.04f;      // metres above the sampled terrain
    const float SizeRefresh = 0.25f;   // seconds between rock-size checks while no proxy exists

    // Order in the transparent pass (character x-ray and water are 0): the rings first, so the
    // figure's silhouette is drawn over them and highlight masks do not cut them; then masks,
    // lines and halos. Floating texts and pile icons (9, 10) stay on top.
    const int RingPriority = -1, TintPriority = 0, MaskPriority = 1, LinePriority = 2, HaloPriority = 3;

    // Ring disc: centre + RingRings circles of RingSegments vertices (fixed topology).
    const int RingSegments = 48, RingRings = 10;
    const float MaxMeshRadius = 12f;
    const int HeightGrid = 28; // samples per side of the height cache (covers MaxMeshRadius)

    // ---------------------------------------------------------------- parameter names

    static readonly StringName PColor = "color", PEnergy = "energy", PWidth = "width_px", PAlpha = "alpha";
    static readonly StringName POccluded = "occluded_alpha", PTint = "tint", PTintColor = "tint_color";
    static readonly StringName PRadius = "radius", PFlash = "flash", PGlow = "glow", PFill = "fill";
    static readonly StringName PHalfWidth = "half_width", PMeshRadius = "mesh_radius";
    static readonly StringName PCutKeep = "cut_keep", PCutMinY = "cut_min_y";

    // ---------------------------------------------------------------- state

    /// <summary>Stencil outline of up to two mesh parts sharing one material chain.</summary>
    sealed class Outline
    {
        public Node3D Root;
        public readonly MeshInstance3D[] Parts = new MeshInstance3D[2];
        public ShaderMaterial Tint, Mask, Line, Halo;
        public bool Shown;
    }

    /// <summary>Terrain-following disc drawn as a ring.</summary>
    sealed class Ring
    {
        public MeshInstance3D Instance;
        public ArrayMesh Mesh;
        public ShaderMaterial Material;
        public double X, Z;
        public float Ground, Radius, MeshRadius;
        public bool Shown;
    }

    /// <summary>Hover or target on a tree or rock.</summary>
    sealed class NodeSlot
    {
        public Outline Outline;
        public Ring Ring;              // target only
        public ResourceNode Node;      // shown node (kept while fading out)
        public bool Active;            // set by the caller; false while fading out
        public bool Blocked;
        public float Age, Fade;
        public float RockSize = 1f, SizeTimer;
        public int Kind = -1;
        public bool RingDirty;
    }

    /// <summary>Hover or target on an item pile.</summary>
    sealed class PileSlot
    {
        public Outline Outline;
        public Ring Ring;
        public ItemPile Pile;
        public bool Active;
        public float Age, Fade, Ground;
        public bool Dirty;
    }

    WorldView _view;
    PileStore _piles;
    bool _built;
    float _time;

    readonly NodeSlot _hover = new(), _target = new();
    readonly PileSlot _hoverPile = new(), _targetPile = new();

    // Per instance (not static), so nothing outlives the world.
    readonly ArrayMesh[] _nodeMeshes = new ArrayMesh[TreeKinds.LayerCount];
    ArrayMesh _sackMesh, _knotMesh;
    Shader _tintShader, _maskShader, _outlineShader, _ringShader;
    float[] _rockExtent; // horizontal mesh vertices of the rock (x, y, z triples), for the ring radius

    // Ring build buffers (reused).
    readonly Vector3[] _ringVerts = new Vector3[1 + RingRings * RingSegments];
    int[] _ringIndices;
    readonly float[] _heights = new float[HeightGrid * HeightGrid];
    long _hx0, _hz0;
    int _hn;
    Godot.Collections.Array _ringArrays;

    public void Init(WorldView view)
    {
        _view = view;
        _piles = view?.Session?.Piles;
    }

    // ---------------------------------------------------------------- contract

    /// <summary>Tree or rock under the cursor, or null. <paramref name="blocked"/>: cannot be worked right now.</summary>
    public void SetHover(ResourceNode node, bool blocked)
    {
        if (node == null)
        {
            _hover.Node = null;
            _hover.Active = false;
            _hover.Fade = 0f;
            return;
        }
        _hover.Blocked = blocked;
        if (_hover.Active && _hover.Node != null && _hover.Node.Id == node.Id)
        {
            _hover.Node = node;
            return;
        }
        _hover.Node = node;
        _hover.Active = true;
        _hover.Age = 0f;
        _hover.Fade = 0f;
        _hover.SizeTimer = 0f;
    }

    /// <summary>Item pile under the cursor, or null.</summary>
    public void SetHoverPile(ItemPile pile)
    {
        if (pile == null)
        {
            _hoverPile.Pile = null;
            _hoverPile.Active = false;
            _hoverPile.Fade = 0f;
            return;
        }
        if (_hoverPile.Active && SamePile(_hoverPile.Pile, pile)) return;
        _hoverPile.Pile = pile;
        _hoverPile.Active = true;
        _hoverPile.Age = 0f;
        _hoverPile.Fade = 0f;
        _hoverPile.Dirty = true;
    }

    /// <summary>Tree or rock the player walks to / works on, or null. A new target pulses once.</summary>
    public void SetTarget(ResourceNode node)
    {
        if (node == null)
        {
            _target.Active = false; // fades out on the node it showed
            return;
        }
        if (_target.Active && _target.Node != null && _target.Node.Id == node.Id)
        {
            _target.Node = node;
            return;
        }
        _target.Node = node;
        _target.Active = true;
        _target.Age = 0f;
        _target.Fade = 1f;
        _target.SizeTimer = 0f;
        _target.RingDirty = true;
    }

    /// <summary>Item pile the player walks to for pickup, or null. A new target pulses once.</summary>
    public void SetTargetPile(ItemPile pile)
    {
        if (pile == null)
        {
            _targetPile.Active = false;
            return;
        }
        if (_targetPile.Active && SamePile(_targetPile.Pile, pile)) return;
        _targetPile.Pile = pile;
        _targetPile.Active = true;
        _targetPile.Age = 0f;
        _targetPile.Fade = 1f;
        _targetPile.Dirty = true;
    }

    // ---------------------------------------------------------------- lifetime

    public override void _EnterTree()
    {
        if (_piles != null) _piles.Removed += OnPileRemoved;
        if (_piles != null) _piles.Changed += OnPileChanged; // 0.40
    }

    public override void _ExitTree()
    {
        if (_piles != null) _piles.Removed -= OnPileRemoved;
        if (_piles != null) _piles.Changed -= OnPileChanged; // 0.40
    }

    /// <summary>0.40: the pile grew or shrank: its bundle may be drawn in another size.</summary>
    void OnPileChanged(ItemPile pile)
    {
        if (SamePile(_hoverPile.Pile, pile)) _hoverPile.Dirty = true;
        if (SamePile(_targetPile.Pile, pile)) _targetPile.Dirty = true;
    }

    public override void _Ready() => EnsureBuilt();

    void OnPileRemoved(ItemPile pile)
    {
        if (pile == null) return;
        if (SamePile(_hoverPile.Pile, pile)) SetHoverPile(null);
        if (SamePile(_targetPile.Pile, pile))
        {
            _targetPile.Active = false;
            _targetPile.Fade = 0f;
            _targetPile.Pile = null;
        }
    }

    static bool SamePile(ItemPile a, ItemPile b) => a != null && b != null && (ReferenceEquals(a, b) || a.Id == b.Id);

    bool ViewAlive => _view != null && GodotObject.IsInstanceValid(_view) && !_view.IsQueuedForDeletion();

    // ---------------------------------------------------------------- frame

    public override void _Process(double delta)
    {
        using var prof = Gnomeworks.Game.Profiler.Scope("selection"); // 0.15 profiler
        if (!ViewAlive || _view.Generator == null)
        {
            if (_built) HideAll();
            return;
        }
        EnsureBuilt();
        float dt = (float)delta;
        _time += dt;
        var viewXform = _view.GlobalTransform;

        UpdateTarget(dt, viewXform);
        UpdateHover(dt, viewXform);
        UpdatePile(_targetPile, dt, viewXform, target: true);
        UpdatePile(_hoverPile, dt, viewXform, target: false);
    }

    void UpdateTarget(float dt, in Transform3D viewXform)
    {
        var s = _target;
        if (s.Node == null)
        {
            Show(s.Outline, false);
            Show(s.Ring, false);
            return;
        }
        s.Age += dt;
        if (!s.Active)
        {
            s.Fade -= dt / TargetFadeOut;
            if (s.Fade <= 0f)
            {
                s.Fade = 0f;
                s.Node = null;
                Show(s.Outline, false);
                Show(s.Ring, false);
                return;
            }
        }
        if (!PlaceNode(s, dt, viewXform))
        {
            // Gone (depleted, no proxy left): nothing to follow.
            Show(s.Outline, false);
            Show(s.Ring, false);
            if (!s.Active) s.Node = null;
            return;
        }

        float u = Mathf.Clamp(s.Age / PulseTime, 0f, 1f);
        float flash = (1f - u) * (1f - u);
        var color = TargetColor.Lerp(Colors.White, 0.45f * flash);
        ApplyOutline(s.Outline, color, TargetEnergy * (1f + 0.5f * flash), s.Fade,
            TargetLinePx * (1f + 0.8f * flash), TargetHaloPx * (1f + 0.6f * flash), TargetHaloAlpha,
            TargetLineXray, TargetHaloXray, (TargetTint + TargetFlashTint * flash) * s.Fade,
            s.Node.IsTree ? TargetCutKeep : 1f, CutMinY(s.Node, viewXform));
        Show(s.Outline, true);

        if (s.RingDirty)
        {
            s.RingDirty = false;
            float r = RingRadius(s.Node, s.RockSize);
            BuildRing(s.Ring, s.Node.X, s.Node.Z, r, StartRadius(r) + Mathf.Max(0.5f, r * 0.3f));
        }
        PlaceRing(s.Ring, viewXform);
        float ease = 1f - (1f - u) * (1f - u) * (1f - u);
        float radius = Mathf.Lerp(StartRadius(s.Ring.Radius), s.Ring.Radius, ease);
        ApplyRing(s.Ring, TargetColor, TargetEnergy, radius, flash, s.Fade, 0.3f, 0.1f, TargetRingXray);
        Show(s.Ring, true);
    }

    void UpdateHover(float dt, in Transform3D viewXform)
    {
        var s = _hover;
        bool sameAsTarget = s.Node != null && _target.Active && _target.Node != null && _target.Node.Id == s.Node.Id;
        if (s.Node == null || !s.Active || sameAsTarget)
        {
            Show(s.Outline, false);
            return;
        }
        s.Age += dt;
        s.Fade = Mathf.Min(1f, s.Fade + dt / HoverFadeIn);
        if (!PlaceNode(s, dt, viewXform))
        {
            Show(s.Outline, false);
            return;
        }
        float breathe = 0.5f + 0.5f * Mathf.Sin(_time * Mathf.Tau * 0.75f);
        float alpha = s.Fade * (0.74f + 0.26f * breathe);
        float width = 0.9f + 0.2f * breathe;
        ApplyOutline(s.Outline, s.Blocked ? BlockedColor : HoverColor, HoverEnergy, alpha,
            HoverLinePx * width, HoverHaloPx * width, HoverHaloAlpha, 0f, 0f, HoverTint * s.Fade,
            s.Node.IsTree ? 0f : 1f, CutMinY(s.Node, viewXform));
        Show(s.Outline, true);
    }

    /// <summary>Render height below which the canopy cut never removes the outline (trunk, not crown).</summary>
    float CutMinY(ResourceNode node, in Transform3D viewXform) => (viewXform * Local(node.X, node.Ground + 1.2f, node.Z)).Y;

    void UpdatePile(PileSlot s, float dt, in Transform3D viewXform, bool target)
    {
        bool hidden = s.Pile == null;
        if (!target && !hidden)
        {
            hidden = !s.Active || (_targetPile.Active && SamePile(_targetPile.Pile, s.Pile));
        }
        if (hidden)
        {
            Show(s.Outline, false);
            Show(s.Ring, false);
            return;
        }
        s.Age += dt;
        if (target && !s.Active)
        {
            s.Fade -= dt / TargetFadeOut;
            if (s.Fade <= 0f)
            {
                s.Fade = 0f;
                s.Pile = null;
                Show(s.Outline, false);
                Show(s.Ring, false);
                return;
            }
        }
        else if (!target)
        {
            s.Fade = Mathf.Min(1f, s.Fade + dt / HoverFadeIn);
        }

        if (s.Dirty)
        {
            s.Dirty = false;
            s.Ground = Mathf.Max(TileBuilder.SurfaceHeight(_view.Generator, s.Pile.X, s.Pile.Z), 0f);
            // 0.40: same turn and size as ItemPileView's bundle.
            float size = ItemPileView.ScaleOf(s.Pile);
            var turn = Basis.FromEuler(new Vector3(0f, ItemPileView.YawOf(s.Pile), 0f));
            var big = new Vector3(size, size, size);
            s.Outline.Parts[0].Transform = new Transform3D((turn * Basis.FromEuler(new Vector3(0.12f, 0f, 0.05f))).Scaled(big), new Vector3(0f, 0.17f * size, 0f));
            s.Outline.Parts[1].Transform = new Transform3D(turn.Scaled(big), new Vector3(0f, 0.38f * size, 0f));
            BuildRing(s.Ring, s.Pile.X, s.Pile.Z, PileRingRadius, StartRadius(PileRingRadius) + 0.5f);
        }
        s.Outline.Root.GlobalTransform = viewXform * new Transform3D(Basis.Identity, Local(s.Pile.X, s.Ground, s.Pile.Z));
        PlaceRing(s.Ring, viewXform);

        if (target)
        {
            float u = Mathf.Clamp(s.Age / PulseTime, 0f, 1f);
            float flash = (1f - u) * (1f - u);
            float ease = 1f - (1f - u) * (1f - u) * (1f - u);
            var color = TargetColor.Lerp(Colors.White, 0.45f * flash);
            ApplyOutline(s.Outline, color, TargetEnergy * (1f + 0.5f * flash), s.Fade,
                TargetLinePx * (1f + 0.8f * flash), TargetHaloPx * (1f + 0.6f * flash), TargetHaloAlpha,
                TargetLineXray, TargetHaloXray, (TargetTint + TargetFlashTint * flash) * s.Fade);
            // Gentle breathing once settled, so a pile target reads as "go there".
            float breathe = Mathf.Sin(_time * Mathf.Tau * 0.6f) * 0.04f * u;
            float radius = Mathf.Lerp(StartRadius(PileRingRadius), PileRingRadius, ease) * (1f + breathe);
            ApplyRing(s.Ring, TargetColor, TargetEnergy, radius, flash, s.Fade, 0.4f, 0.16f, TargetRingXray);
        }
        else
        {
            float breathe = 0.5f + 0.5f * Mathf.Sin(_time * Mathf.Tau * 0.75f);
            float alpha = s.Fade * (0.74f + 0.26f * breathe);
            ApplyOutline(s.Outline, HoverColor, HoverEnergy, alpha, HoverLinePx, HoverHaloPx, HoverHaloAlpha, 0f, 0f, HoverTint * s.Fade);
            float radius = PileRingRadius * (1f + 0.06f * Mathf.Sin(_time * Mathf.Tau * 0.75f));
            ApplyRing(s.Ring, HoverColor, HoverEnergy, radius, 0f, alpha, 0.4f, 0.14f, 0f);
        }
        Show(s.Outline, true);
        Show(s.Ring, true);
    }

    /// <summary>
    /// Puts the outline mesh on the node: on its effect proxy while one exists (shake, shrink,
    /// fall), else on the decoration transform. False if the node is gone.
    /// </summary>
    bool PlaceNode(NodeSlot s, float dt, in Transform3D viewXform)
    {
        var node = s.Node;
        var part = s.Outline.Parts[0];
        int kind = KindOf(node);
        if (s.Kind != kind)
        {
            s.Kind = kind;
            part.Mesh = _nodeMeshes[kind];
        }

        var proxy = _view.Effects?.ProxyOf(node.Id);
        if (proxy != null && GodotObject.IsInstanceValid(proxy) && proxy.IsInsideTree())
        {
            part.GlobalTransform = proxy.GlobalTransform;
            s.SizeTimer = 0f; // re-read the size when the proxy is gone
            return true;
        }
        var field = _view.Resources;
        if (field == null || !field.IsPresent(node.Id)) return false;

        Transform3D local;
        if (node.IsTree)
        {
            local = TileBuilder.TreeTransform(node.Tree, Local(node.Tree.X, node.Tree.Ground, node.Tree.Z));
        }
        else
        {
            s.SizeTimer -= dt;
            if (s.SizeTimer <= 0f)
            {
                s.SizeTimer = SizeRefresh;
                double ratio = node.MaxUnits > 0 ? Math.Clamp(field.UnitsLeft(node) / node.MaxUnits, 0.0, 1.0) : 1.0;
                s.RockSize = ratio >= 1.0 ? 1f : HarvestEffects.RockSize((float)ratio);
            }
            local = TileBuilder.RockTransform(node.Rock, Local(node.Rock.X, node.Rock.Ground, node.Rock.Z), s.RockSize);
        }
        part.GlobalTransform = viewXform * local;
        return true;
    }

    static int KindOf(ResourceNode node) =>
        node.IsTree ? (int)node.Tree.Kind : TileBuilder.RockKind;

    Vector3 Local(double x, float y, double z) => new((float)(x - _view.OriginX), y, (float)(z - _view.OriginZ));

    /// <summary>Ring radius: reach + 0.5 m, for rocks at least clear of the rock's own flanks.</summary>
    float RingRadius(ResourceNode node, float rockSize)
    {
        float r = node.ReachRadius + 0.5f;
        if (node.IsTree || _rockExtent == null) return r;
        // Widest horizontal extent of the rock mesh above the ground, with its rotation and size.
        float s = node.Rock.Scale * rockSize;
        var basis = Basis.FromEuler(node.Rock.Euler).Scaled(new Vector3(s * 1.2f, s, s));
        float lift = -0.15f * s;
        float max = 0f;
        for (int i = 0; i + 2 < _rockExtent.Length; i += 3)
        {
            var p = basis * new Vector3(_rockExtent[i], _rockExtent[i + 1], _rockExtent[i + 2]);
            if (p.Y + lift < -0.05f) continue;
            max = Mathf.Max(max, new Vector2(p.X, p.Z).Length());
        }
        return Mathf.Max(r, max + 0.3f);
    }

    /// <summary>Radius the confirmation pulse starts from.</summary>
    static float StartRadius(float r) => r + Mathf.Max(0.65f * r, 0.85f);

    // ---------------------------------------------------------------- materials

    void ApplyOutline(Outline o, Color color, float energy, float alpha, float linePx, float haloPx, float haloAlpha,
        float lineXray, float haloXray, float tint, float cutKeep = 1f, float cutMinY = 1e9f)
    {
        o.Line.SetShaderParameter(PCutKeep, cutKeep);
        o.Line.SetShaderParameter(PCutMinY, cutMinY);
        o.Halo.SetShaderParameter(PCutKeep, cutKeep);
        o.Halo.SetShaderParameter(PCutMinY, cutMinY);
        o.Line.SetShaderParameter(PColor, color);
        o.Line.SetShaderParameter(PEnergy, energy);
        o.Line.SetShaderParameter(PAlpha, alpha);
        o.Line.SetShaderParameter(PWidth, linePx);
        o.Line.SetShaderParameter(POccluded, lineXray);
        o.Halo.SetShaderParameter(PColor, color);
        o.Halo.SetShaderParameter(PEnergy, energy);
        o.Halo.SetShaderParameter(PAlpha, alpha * haloAlpha);
        o.Halo.SetShaderParameter(PWidth, haloPx);
        o.Halo.SetShaderParameter(POccluded, haloXray);
        o.Tint.SetShaderParameter(PTintColor, color);
        o.Tint.SetShaderParameter(PTint, tint);
        o.Tint.SetShaderParameter(PEnergy, energy);
    }

    static void ApplyRing(Ring r, Color color, float energy, float radius, float flash, float alpha, float glow, float fill, float xray)
    {
        var m = r.Material;
        m.SetShaderParameter(PColor, color);
        m.SetShaderParameter(PEnergy, energy);
        m.SetShaderParameter(PRadius, radius);
        m.SetShaderParameter(PFlash, flash);
        m.SetShaderParameter(PAlpha, alpha);
        m.SetShaderParameter(PGlow, glow);
        m.SetShaderParameter(PFill, fill);
        m.SetShaderParameter(POccluded, xray);
    }

    static void Show(Outline o, bool shown)
    {
        if (o == null || o.Shown == shown) return;
        o.Shown = shown;
        o.Root.Visible = shown;
    }

    static void Show(Ring r, bool shown)
    {
        if (r == null || r.Shown == shown) return;
        r.Shown = shown;
        r.Instance.Visible = shown;
    }

    void HideAll()
    {
        Show(_hover.Outline, false);
        Show(_target.Outline, false);
        Show(_target.Ring, false);
        Show(_hoverPile.Outline, false);
        Show(_hoverPile.Ring, false);
        Show(_targetPile.Outline, false);
        Show(_targetPile.Ring, false);
    }

    // ---------------------------------------------------------------- rings

    void PlaceRing(Ring r, in Transform3D viewXform)
    {
        r.Instance.GlobalTransform = viewXform * new Transform3D(Basis.Identity, Local(r.X, r.Ground, r.Z));
    }

    /// <summary>Builds the terrain-following disc of a ring (once per new target, not per frame).</summary>
    void BuildRing(Ring r, double cx, double cz, float radius, float meshRadius)
    {
        meshRadius = Mathf.Clamp(meshRadius, radius + 0.2f, MaxMeshRadius);
        SampleHeights(cx, cz, meshRadius);
        float centre = Mathf.Max(CachedHeight(cx, cz), 0f);
        _ringVerts[0] = new Vector3(0f, RingLift, 0f);
        for (int k = 1; k <= RingRings; k++)
        {
            float rr = meshRadius * k / RingRings;
            for (int s = 0; s < RingSegments; s++)
            {
                float a = s * Mathf.Tau / RingSegments;
                float dx = Mathf.Cos(a) * rr, dz = Mathf.Sin(a) * rr;
                float h = Mathf.Max(CachedHeight(cx + dx, cz + dz), 0f);
                _ringVerts[1 + (k - 1) * RingSegments + s] = new Vector3(dx, h - centre + RingLift, dz);
            }
        }
        _ringArrays[(int)Mesh.ArrayType.Vertex] = _ringVerts;
        _ringArrays[(int)Mesh.ArrayType.Index] = _ringIndices;
        r.Mesh.ClearSurfaces();
        r.Mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, _ringArrays);
        r.X = cx;
        r.Z = cz;
        r.Ground = centre;
        r.Radius = radius;
        r.MeshRadius = meshRadius;
        r.Material.SetShaderParameter(PMeshRadius, meshRadius);
        r.Material.SetShaderParameter(PHalfWidth, Mathf.Clamp(radius * 0.04f, 0.035f, 0.09f));
    }

    /// <summary>Generator heights on the 1 m grid around (cx, cz), as used by the finest terrain.</summary>
    void SampleHeights(double cx, double cz, float radius)
    {
        var gen = _view.Generator;
        _hx0 = (long)Math.Floor(cx - radius) - 1;
        _hz0 = (long)Math.Floor(cz - radius) - 1;
        _hn = Math.Min(HeightGrid, (int)Math.Ceiling(radius * 2f) + 4);
        for (int j = 0; j < _hn; j++)
        for (int i = 0; i < _hn; i++)
            _heights[j * HeightGrid + i] = gen.Height(_hx0 + i, _hz0 + j);
    }

    /// <summary>Same surface as <see cref="TileBuilder.SurfaceHeight"/>, from the cached grid.</summary>
    float CachedHeight(double x, double z)
    {
        double fx0 = Math.Floor(x), fz0 = Math.Floor(z);
        int i = (int)((long)fx0 - _hx0), j = (int)((long)fz0 - _hz0);
        if (i < 0 || j < 0 || i + 1 >= _hn || j + 1 >= _hn) return TileBuilder.SurfaceHeight(_view.Generator, x, z);
        float fx = (float)(x - fx0), fz = (float)(z - fz0);
        float ha = _heights[j * HeightGrid + i], hb = _heights[j * HeightGrid + i + 1];
        float hc = _heights[(j + 1) * HeightGrid + i], hd = _heights[(j + 1) * HeightGrid + i + 1];
        if (fx + fz <= 1f) return ha + (hb - ha) * fx + (hc - ha) * fz;
        return hd + (hc - hd) * (1f - fx) + (hb - hd) * (1f - fz);
    }

    // ---------------------------------------------------------------- construction

    void EnsureBuilt()
    {
        if (_built) return;
        _built = true;

        CanopyFade.EnsureGlobals(); // the outline shader reads the canopy fade's global parameters
        _tintShader = GD.Load<Shader>("res://shaders/highlight_tint.gdshader");
        _maskShader = GD.Load<Shader>("res://shaders/highlight_mask.gdshader");
        _outlineShader = GD.Load<Shader>("res://shaders/highlight_outline.gdshader");
        _ringShader = GD.Load<Shader>("res://shaders/highlight_ring.gdshader");

        for (int kind = 0; kind < _nodeMeshes.Length; kind++)
            if (kind != TileBuilder.StumpKind) _nodeMeshes[kind] = Weld(Decorations.Get(kind));
        _sackMesh = Weld(new SphereMesh { Radius = 0.3f, Height = 0.38f, RadialSegments = 10, Rings = 5 });
        _knotMesh = Weld(new SphereMesh { Radius = 0.08f, Height = 0.12f, RadialSegments = 8, Rings = 4 });

        var rockVerts = _nodeMeshes[TileBuilder.RockKind].SurfaceGetArrays(0)[(int)Mesh.ArrayType.Vertex].AsVector3Array();
        _rockExtent = new float[rockVerts.Length * 3];
        for (int i = 0; i < rockVerts.Length; i++)
        {
            _rockExtent[i * 3] = rockVerts[i].X;
            _rockExtent[i * 3 + 1] = rockVerts[i].Y;
            _rockExtent[i * 3 + 2] = rockVerts[i].Z;
        }

        BuildRingTopology();

        _hover.Outline = CreateOutline("HoverOutline", null, null);
        _target.Outline = CreateOutline("TargetOutline", null, null);
        _target.Ring = CreateRing("TargetRing");
        _hoverPile.Outline = CreateOutline("HoverPileOutline", _sackMesh, _knotMesh);
        _hoverPile.Ring = CreateRing("HoverPileRing");
        _targetPile.Outline = CreateOutline("TargetPileOutline", _sackMesh, _knotMesh);
        _targetPile.Ring = CreateRing("TargetPileRing");
    }

    Outline CreateOutline(string name, Mesh part0, Mesh part1)
    {
        var o = new Outline
        {
            Root = new Node3D { Name = name, Visible = false },
            Tint = new ShaderMaterial { Shader = _tintShader, RenderPriority = TintPriority },
            Mask = new ShaderMaterial { Shader = _maskShader, RenderPriority = MaskPriority },
            Line = new ShaderMaterial { Shader = _outlineShader, RenderPriority = LinePriority },
            Halo = new ShaderMaterial { Shader = _outlineShader, RenderPriority = HaloPriority },
        };
        o.Tint.NextPass = o.Mask;
        o.Mask.NextPass = o.Line;
        o.Line.NextPass = o.Halo;
        for (int i = 0; i < o.Parts.Length; i++)
        {
            var mesh = i == 0 ? part0 : part1;
            o.Parts[i] = new MeshInstance3D
            {
                Name = "Part" + i,
                Mesh = mesh,
                MaterialOverride = o.Tint,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                GIMode = GeometryInstance3D.GIModeEnum.Disabled,
                Visible = i == 0 || mesh != null,
            };
            o.Root.AddChild(o.Parts[i]);
        }
        AddChild(o.Root);
        return o;
    }

    Ring CreateRing(string name)
    {
        var r = new Ring
        {
            Mesh = new ArrayMesh(),
            Material = new ShaderMaterial { Shader = _ringShader, RenderPriority = RingPriority },
        };
        r.Instance = new MeshInstance3D
        {
            Name = name,
            Mesh = r.Mesh,
            MaterialOverride = r.Material,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            GIMode = GeometryInstance3D.GIModeEnum.Disabled,
            Visible = false,
        };
        AddChild(r.Instance);
        return r;
    }

    void BuildRingTopology()
    {
        var idx = new List<int>(RingSegments * 3 + (RingRings - 1) * RingSegments * 6);
        for (int s = 0; s < RingSegments; s++)
        {
            idx.Add(0);
            idx.Add(1 + s);
            idx.Add(1 + (s + 1) % RingSegments);
        }
        for (int k = 0; k < RingRings - 1; k++)
        {
            int inner = 1 + k * RingSegments, outer = inner + RingSegments;
            for (int s = 0; s < RingSegments; s++)
            {
                int t = (s + 1) % RingSegments;
                idx.Add(inner + s);
                idx.Add(outer + s);
                idx.Add(outer + t);
                idx.Add(inner + s);
                idx.Add(outer + t);
                idx.Add(inner + t);
            }
        }
        _ringIndices = idx.ToArray();
        _ringArrays = new Godot.Collections.Array();
        _ringArrays.Resize((int)Mesh.ArrayType.Max);
    }

    /// <summary>
    /// One-surface copy of a mesh with coincident vertices merged and smooth (area-weighted)
    /// normals, so growing it along the normals never tears flat-shaded or multi-part meshes apart.
    /// Triangle winding is kept (front faces stay front faces).
    /// </summary>
    static ArrayMesh Weld(Mesh source) => WeldMesh(WeldData(WeldInput(source)));

    /// <summary>0.49: the arrays of a mesh for <see cref="WeldData"/> (main thread; primitives without reading back from the graphics card).</summary>
    internal static List<(Vector3[] Vertices, Vector3[] Normals, int[] Indices)> WeldInput(Mesh source)
    {
        var list = new List<(Vector3[], Vector3[], int[])>();
        for (int surface = 0; surface < source.GetSurfaceCount(); surface++)
        {
            var arrays = source is PrimitiveMesh primitive ? primitive.GetMeshArrays() : source.SurfaceGetArrays(surface);
            var nVar = arrays[(int)Mesh.ArrayType.Normal];
            var iVar = arrays[(int)Mesh.ArrayType.Index];
            list.Add((arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array(), nVar.VariantType == Variant.Type.Nil ? null : nVar.AsVector3Array(),
                iVar.VariantType == Variant.Type.Nil ? null : iVar.AsInt32Array()));
        }
        return list;
    }

    /// <summary>0.49: the welding itself, no engine calls (any thread).</summary>
    internal static (Vector3[] Vertices, Vector3[] Normals, int[] Indices) WeldData(List<(Vector3[] Vertices, Vector3[] Normals, int[] Indices)> source)
    {
        var positions = new List<Vector3>();
        var normals = new List<Vector3>();
        var indices = new List<int>();
        var map = new Dictionary<(int, int, int), int>();
        Span<int> tri = stackalloc int[3];
        foreach (var (v, n, idx) in source)
        {
            bool indexed = idx != null && idx.Length > 0;
            int count = indexed ? idx.Length : v.Length;
            for (int t = 0; t + 2 < count; t += 3)
            {
                var srcNormal = Vector3.Zero;
                for (int c = 0; c < 3; c++)
                {
                    int src = indexed ? idx[t + c] : t + c;
                    var p = v[src];
                    if (n != null && src < n.Length) srcNormal += n[src];
                    var key = (Mathf.RoundToInt(p.X * 1000f), Mathf.RoundToInt(p.Y * 1000f), Mathf.RoundToInt(p.Z * 1000f));
                    if (!map.TryGetValue(key, out int w))
                    {
                        w = positions.Count;
                        map[key] = w;
                        positions.Add(p);
                        normals.Add(Vector3.Zero);
                    }
                    tri[c] = w;
                }
                if (tri[0] == tri[1] || tri[1] == tri[2] || tri[0] == tri[2]) continue; // degenerate after welding
                Vector3 a = positions[tri[0]], b = positions[tri[1]], cc = positions[tri[2]];
                var face = (b - a).Cross(cc - a); // length = 2 × area: area weighting for free
                if (srcNormal != Vector3.Zero && face.Dot(srcNormal) < 0f) face = -face;
                for (int c = 0; c < 3; c++)
                {
                    normals[tri[c]] += face;
                    indices.Add(tri[c]);
                }
            }
        }
        var normalArray = new Vector3[normals.Count];
        for (int i = 0; i < normals.Count; i++)
            normalArray[i] = normals[i].LengthSquared() > 1e-12f ? normals[i].Normalized() : Vector3.Up;
        return (positions.ToArray(), normalArray, indices.ToArray());
    }

    internal static ArrayMesh WeldMesh((Vector3[] Vertices, Vector3[] Normals, int[] Indices) data)
    {
        var outArrays = new Godot.Collections.Array();
        outArrays.Resize((int)Mesh.ArrayType.Max);
        outArrays[(int)Mesh.ArrayType.Vertex] = data.Vertices;
        outArrays[(int)Mesh.ArrayType.Normal] = data.Normals;
        outArrays[(int)Mesh.ArrayType.Index] = data.Indices;
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, outArrays);
        return mesh;
    }
}
