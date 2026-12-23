using System.Collections.Generic;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

/// <summary>
/// Shows the placed buildings of a world (roadmap stage 20): the model of
/// <see cref="BuildingModels.Create"/> (owner: stations agent) or a plain box of the footprint,
/// turned by the building's rotation and set onto the ground at the footprint centre. Also draws
/// the build preview ("ghost", green = allowed, red = blocked), a highlight box around a hovered
/// building and answers hit tests (screen position → building). Follows floating-origin shifts by
/// itself. Child of the <see cref="WorldView"/>.
/// </summary>
public partial class BuildingView : Node3D // levels: BuildingViewLevels.cs
{
    static readonly Color GhostOk = new(0.3f, 0.92f, 0.42f);
    static readonly Color GhostBlocked = new(1f, 0.24f, 0.18f);
    /// <summary>Trees and rocks there are cleared first (0.49).</summary>
    static readonly Color GhostClears = new(1f, 0.62f, 0.15f);
    /// <summary>0.49: the ghost is the real model in its own colours: how much shows through it, how strong the tint and the ground plate are.</summary>
    const float GhostThrough = 0.3f, GhostTint = 0.2f, GhostPlate = 0.62f;
    static readonly Color HighlightUse = new(1f, 0.95f, 0.75f, 0.16f);
    static readonly Color HighlightRemove = new(1f, 0.25f, 0.2f, 0.38f);

    WorldView _view;
    BuildingStore _store;
    readonly Dictionary<long, (Building Building, Node3D Node)> _nodes = new();
    long _originX = long.MinValue, _originZ = long.MinValue;
    int _placedGround = -1; // 0.40: TerrainEditStore.AnyRevision of the last placing of all buildings

    Node3D _ghost;
    string _ghostDef;
    (BuildingDef, int, int, int, int, bool, bool, long, long, int, long) _ghostState; // 0.40
    StandardMaterial3D _ghostMaterial, _ghostTint, _ghostEdge;
    MeshInstance3D _highlight;
    StandardMaterial3D _highlightMaterial;
    Building _highlighted;
    bool _highlightRemove;

    /// <summary>Number of buildings shown (for tests).</summary>
    public int Count => _nodes.Count;
    /// <summary>The preview is visible.</summary>
    public bool GhostVisible => _ghost != null && _ghost.Visible;
    /// <summary>Colour state of the preview: true = green (allowed).</summary>
    public bool GhostOkShown { get; private set; }
    /// <summary>The preview is orange (allowed, trees or rocks are cleared first).</summary>
    public bool GhostClearsShown { get; private set; }
    /// <summary>0.15: the preview shows an entrance marker (tests).</summary>
    public bool GhostEntranceShown => GhostVisible && _ghost.GetNodeOrNull<Node3D>("Entrance") != null;
    /// <summary>0.15: the node of a placed building (tests), or null.</summary>
    public Node3D NodeOf(long id) => _nodes.TryGetValue(id, out var e) ? e.Node : null;

    public void Init(WorldView view, BuildingStore store)
    {
        _view = view;
        _store = store;
        Residents = view?.Session?.Units; // 0.49: lit windows of inhabited houses
    }

    public override void _Ready()
    {
        if (_store == null) return;
        _store.Added += Add;
        _store.Removed += Remove;
        _store.Changed += Refresh;
        foreach (var b in _store.All) _toShow.Enqueue(b.Id); // 0.39: in portions behind the loading screen (ShowQueued)
        AddChild(new PlantedTreeView(_view)); // 0.13: planted saplings and trees (PlantedTreeView.cs)
        HookLod(); // 0.47 (BuildingViewLod47.cs)
    }

    public override void _ExitTree()
    {
        UnhookDefenseEvents(); // 0.14
        UnhookTerrainShadows(); // 0.18 (BuildingViewGround.cs)
        UnhookPathLayer(); // 0.38
        FreePrototypes(); // 0.40
        UnhookLod(); // 0.47
        if (_store == null) return;
        _store.Added -= Add;
        _store.Removed -= Remove;
        _store.Changed -= Refresh;
    }

    public override void _Process(double delta)
    {
        using var prof = Gnomeworks.Game.Profiler.Scope("buildings"); // 0.15 profiler
        if (_toShow.Count > 0) // 0.39: still loading; joints, paths and heights follow once when all are there
        {
            ShowQueued();
            if (_toShow.Count > 0) return;
        }
        using (Profiler.Scope("buildings.levels")) UpdateLevelVisibility(delta); // 0.40 profiler sub-sections
        UpdateSiteBars(delta); // 0.13: progress bars above construction sites (BuildingViewSiteBars.cs)
        UpdateHeroBars(delta); // 0.13: the hero's work bar above the building (BuildingViewHeroBars.cs)
        UpdateTerrainShadows(); // 0.18: contact shadows follow ramps dug next to buildings (BuildingViewGround.cs)
        using (Profiler.Scope("buildings.defense")) UpdateDefense(delta); // 0.14: health bars, arrows, gates, archers (BuildingViewDefense.cs)
        using (Profiler.Scope("buildings.joints")) UpdateWallJoints(); // 0.31: wall segments join their neighbours (BuildingViewWalls.cs)
        using (Profiler.Scope("buildings.paths")) UpdatePathLayer(); // 0.38: path chunks with soft edges (BuildingViewPaths.cs)
        using (Profiler.Scope("buildings.lights")) UpdateNightLights(delta); // 0.49 (BuildingViewLights49.cs)
        using (Profiler.Scope("buildings.add")) ShowLater(); // 0.40: more buildings of a placed line (BuildingViewSpread40.cs)
        if (_view == null || (_view.OriginX == _originX && _view.OriginZ == _originZ && !_replaceAll)) return;
        bool moved = _view.OriginX != _originX || _view.OriginZ != _originZ || TerrainEditStore.AnyRevision != _placedGround; // also when the ground changed since
        _placedGround = TerrainEditStore.AnyRevision;
        _originX = _view.OriginX;
        _originZ = _view.OriginZ;
        _replaceAll = false;
        // 0.40: without a new origin only stairs and buildings on platforms (their height depends on others); placing every
        // building again cost several ms per placed building in a big village.
        using var place = Profiler.Scope("buildings.place");
        foreach (var (b, node) in _nodes.Values)
            if (moved || HeightDependsOnOthers(b)) PlaceBuilding(node, b);
        if (_highlighted != null) SetHighlight(_highlighted, _highlightRemove);
    }

    // ---------------------------------------------------------------- placed buildings

    readonly Queue<long> _toShow = new();
    int _toShowAll = 1;

    /// <summary>0.39: every building the world had when it was loaded has its model (the loading screen waits for it).</summary>
    public bool Settled => _toShow.Count == 0;
    /// <summary>0.39: share of these models, 0..1.</summary>
    public float ShownShare => Settled ? 1f : 1f - (float)_toShow.Count / System.Math.Max(_toShowAll, _toShow.Count);

    long _shownAt;

    /// <summary>
    /// 0.39: creates queued models for a part of a frame; hundreds at once froze the loading screen for seconds. As long as
    /// the rest of the last frame took (100..200 ms: the bar still moves several times a second), so a big village does not wait for slow frames while tiles stream in.
    /// </summary>
    void ShowQueued()
    {
        _toShowAll = System.Math.Max(_toShowAll, _toShow.Count);
        long now = System.Diagnostics.Stopwatch.GetTimestamp(), ms = System.Diagnostics.Stopwatch.Frequency / 1000;
        long end = now + (_shownAt == 0 ? 30 * ms : System.Math.Clamp(now - _shownAt, 100 * ms, 200 * ms));
        while (_toShow.TryDequeue(out long id))
        {
            if (!_nodes.ContainsKey(id) && _store.Get(id) is { } b)
            {
                _addedNow = 0; // 0.40: the time limit below spreads these
                Add(b);
            }
            if (System.Diagnostics.Stopwatch.GetTimestamp() >= end) break;
        }
        _shownAt = System.Diagnostics.Stopwatch.GetTimestamp();
    }

    void Add(Building b)
    {
        if (_nodes.ContainsKey(b.Id))
        {
            Refresh(b);
            return;
        }
        if (AddLater(b)) return; // 0.40: many at once: some per frame (BuildingViewSpread40.cs)
        var def = BuildingDatabase.Get(b.Def);
        var node = new Node3D { Name = $"Building{b.Id}" };
        node.AddChild(CreateModelFor(b, def)); // 0.11: construction sites (BuildingViewVillage.cs)
        AddChild(node);
        _nodes[b.Id] = (b, node);
        PlaceBuilding(node, b);
        FoodModels.Refresh(node, b); // 0.12: crop stage, mill sails
        UpgradeDecor.Refresh(node, b); // 0.15: level marks, upgrade scaffold, sawmill blade (UpgradeDecor.cs)
        ApplyLod(node, b); // 0.47: detail ranges of the graphics preset (BuildingViewLod47.cs)
        _replaceAll = true; // stairs and buildings on platforms depend on other buildings' heights
        WallsTouched(b); // 0.31 (BuildingViewWalls.cs)
        PathsTouched(b); // 0.38 path chunks look again (BuildingViewPaths.cs)
    }

    void Remove(Building b)
    {
        if (!_nodes.Remove(b.Id, out var entry)) return;
        _baseCache.Remove(b.Id); // 0.31
        _bodyCache.Remove(b.Id); // 0.38
        entry.Node.QueueFree();
        WallsTouched(entry.Building); // 0.31
        PathsTouched(entry.Building); // 0.38
        _replaceAll = true;
        _levelState.Remove(b.Id);
        _litShown.Remove(b.Id); // 0.49
        if (_highlighted != null && _highlighted.Id == b.Id) SetHighlight(null, false);
    }

    void Refresh(Building b)
    {
        if (!_nodes.TryGetValue(b.Id, out var entry))
        {
            Add(b);
            return;
        }
        _nodes[b.Id] = (b, entry.Node); // the mirror replaces the object on every upsert
        UpdateSiteModel(b, entry.Node); // 0.11: site progress, finished site → real model
        _litShown.Remove(b.Id); // 0.49: a new model starts with lit windows
        FoodModels.Refresh(entry.Node, b); // 0.12: crop stage, mill sails
        UpgradeDecor.Refresh(entry.Node, b); // 0.15
        ApplyLod(entry.Node, b); // 0.47
        PlaceBuilding(entry.Node, b);
        WallsTouched(b); // 0.31: a finished site gets its joined model (BuildingViewWalls.cs)
        PathsTouched(b); // 0.38
    }

    /// <summary>The model of a building type, or a plain box of its footprint and height.</summary>
    static Node3D CreateModel(BuildingDef def, int tier = 0)
    {
        var model = def != null ? BuildingModels.Create(def, tier) : null;
        if (model != null) return model;
        float w = def?.SizeX ?? 1, d = def?.SizeZ ?? 1, h = def?.Height ?? 1f;
        var color = def?.StorageSlots > 0 ? new Color(0.55f, 0.38f, 0.22f)
            : def?.Station == "campfire" ? new Color(0.45f, 0.42f, 0.4f)
            : new Color(0.62f, 0.47f, 0.3f);
        var root = new Node3D { Name = "Fallback" };
        root.AddChild(new MeshInstance3D
        {
            Name = "Box",
            Mesh = new BoxMesh { Size = new Vector3(w * 0.92f, h, d * 0.92f) },
            MaterialOverride = new StandardMaterial3D { AlbedoColor = color, Roughness = 0.9f },
            Position = new Vector3(0f, h * 0.5f, 0f),
        });
        return root;
    }

    /// <summary>Ground height under a footprint: the centre, but never below the water surface.</summary>
    float GroundOf(Footprint f) => Mathf.Max(TileBuilder.SurfaceHeight(_view.Generator, f.CenterX, f.CenterZ), 0f);

    void Place(Node3D node, Footprint f, int rotation)
    {
        node.Position = new Vector3((float)(f.CenterX - _view.OriginX), GroundOf(f), (float)(f.CenterZ - _view.OriginZ));
        // Quarter turns clockwise seen from above = negative yaw (0.36: 45° turns too).
        node.Rotation = new Vector3(0f, -Mathf.DegToRad(BuildAngle.Degrees(rotation)), 0f);
    }

    // ---------------------------------------------------------------- ghost

    /// <summary>Shows the build preview of <paramref name="def"/> at origin cell (x, z) with the rotation; green when <paramref name="ok"/>.</summary>
    public void ShowGhost(BuildingDef def, int x, int z, int rotation, bool ok, int level = 0) => ShowGhost(def, x, z, rotation, ok, level, false);

    /// <summary><paramref name="clears"/> (with <paramref name="ok"/>) = orange: trees or rocks there are cleared first.</summary>
    public void ShowGhost(BuildingDef def, int x, int z, int rotation, bool ok, int level, bool clears)
    {
        if (def == null)
        {
            HideGhost();
            return;
        }
        _ghostMaterial ??= new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            CullMode = BaseMaterial3D.CullModeEnum.Back,
        };
        _ghostTint ??= (StandardMaterial3D)_ghostMaterial.Duplicate();
        _ghostEdge ??= new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
        bool diagonal = BuildAngle.Diagonal(rotation) && BuildAngle.AllowsDiagonal(def); // 0.36: a gate at 45°
        string ghostKey = diagonal ? def.Id + "@45" : def.Id;
        bool fresh = _ghost == null || _ghostDef != ghostKey;
        if (fresh)
        {
            if (_ghost != null)
            {
                // 0.34: out of the tree at once: a node still named "Ghost" until the end of the frame made Godot rename the
                // new one, and PowerView (wire preview) and SeasonLook find the ghost by that name.
                _ghost.GetParent()?.RemoveChild(_ghost);
                _ghost.QueueFree();
            }
            _ghost = new Node3D { Name = "Ghost" };
            var model = CreateModel(def);
            ApplyGhostMaterial(model);
            _ghost.AddChild(model);
            if (!diagonal) GhostEdge(def); // 0.49
            // Footprint plate: one flat tile per cell, so the grid snapping is visible (0.36: a 45° gate: the cells
            // along its diagonal, √2 apart in the turned node and turned back onto the grid).
            float step = diagonal ? Mathf.Sqrt2 : 1f;
            for (int cz = 0; cz < def.SizeZ; cz++)
            for (int cx = 0; cx < def.SizeX; cx++)
            {
                _ghost.AddChild(new MeshInstance3D
                {
                    Mesh = new BoxMesh { Size = new Vector3(0.94f, 0.04f, 0.94f) },
                    MaterialOverride = _ghostMaterial,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                    Position = new Vector3((cx - def.SizeX * 0.5f + 0.5f) * step, 0.03f, (cz - def.SizeZ * 0.5f + 0.5f) * step),
                    Rotation = new Vector3(0f, diagonal ? Mathf.Pi * 0.25f : 0f, 0f),
                });
            }
            if (EntranceMarker.Create(def) is { } door) _ghost.AddChild(door); // 0.15: the entrance with an arrow (UpgradeDecor.cs)
            AddChild(_ghost);
            _ghostDef = ghostKey;
        }
        // 0.40: the same preview as in the last frame: nothing to move or recolour (heights, foundation and wires cost about 1 ms).
        var state = (def, x, z, rotation, level, ok, clears, _view.OriginX, _view.OriginZ, TerrainEditStore.AnyRevision, _store?.LayoutVersion ?? 0);
        if (!fresh && _ghost.Visible && state == _ghostState && PowerView.Ghost != null) return;
        _ghostState = state;
        var tint = ok ? (clears ? GhostClears : GhostOk) : GhostBlocked;
        _ghostMaterial.AlbedoColor = new Color(tint, GhostPlate);
        _ghostTint.AlbedoColor = new Color(tint, ok && !clears ? GhostTint : GhostTint * 1.8f);
        _ghostEdge.AlbedoColor = tint;
        GhostOkShown = ok;
        GhostClearsShown = ok && clears;
        PlaceBuilding(_ghost, new Building { Def = def.Id, X = x, Z = z, Rotation = rotation, Level = level });
        _ghost.Visible = true;
        CanopyFade.Ghost = new Vector4(_ghost.Position.X, _ghost.Position.Y + def.Height * 0.4f, _ghost.Position.Z, 0.5f * Mathf.Sqrt(def.SizeX * def.SizeX + def.SizeZ * def.SizeZ) + 0.6f); // 0.49: no crown hides it
        PowerView.Ghost = new Building { Def = def.Id, X = x, Z = z, Rotation = rotation, Level = level }; // stage 24: wire preview
    }

    public void HideGhost()
    {
        if (_ghost != null) _ghost.Visible = false;
        CanopyFade.Ghost = Vector4.Zero;
        PowerView.Ghost = null;
    }

    /// <summary>0.49: a solid frame around the footprint in the colour of the answer.</summary>
    void GhostEdge(BuildingDef def)
    {
        float w = def.SizeX, d = def.SizeZ;
        const float t = 0.09f;
        void Beam(float x, float z, float sx, float sz) => _ghost.AddChild(new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(sx, 0.07f, sz) },
            MaterialOverride = _ghostEdge,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Position = new Vector3(x, 0.05f, z),
        });
        Beam(0, -d * 0.5f, w + t, t);
        Beam(0, d * 0.5f, w + t, t);
        Beam(-w * 0.5f, 0, t, d + t);
        Beam(w * 0.5f, 0, t, d + t);
    }

    void ApplyGhostMaterial(Node node)
    {
        if (node is GeometryInstance3D g)
        {
            g.Transparency = GhostThrough; // 0.49: its own colours stay
            g.MaterialOverlay = _ghostTint;
        }
        if (node is Light3D light) light.Visible = false;
        if (node is GpuParticles3D or CpuParticles3D) ((Node3D)node).Visible = false;
        foreach (var child in node.GetChildren()) ApplyGhostMaterial(child);
    }

    // ---------------------------------------------------------------- highlight and picking

    /// <summary>Outlines a building (hover or the use target); <paramref name="remove"/> = red (tear-down mode). Null hides it.</summary>
    public void SetHighlight(Building building, bool remove)
    {
        _highlighted = building;
        _highlightRemove = remove;
        bool glow = building != null && !remove && BuildingDatabase.Get(building.Def)?.Id == PortalRules.Portal;
        GlowModel(glow ? building : null);
        if (building == null || glow)
        {
            if (_highlight != null) _highlight.Visible = false;
            return;
        }
        if (_highlight == null)
        {
            _highlightMaterial = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            };
            _highlight = new MeshInstance3D
            {
                Name = "Highlight",
                Mesh = new BoxMesh { Size = Vector3.One },
                MaterialOverride = _highlightMaterial,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            AddChild(_highlight);
        }
        var def = BuildingDatabase.Get(building.Def);
        _highlightMaterial.AlbedoColor = remove ? HighlightRemove : HighlightUse;
        PickBox(building, def, PickBase(building, def) + 0.15f, out var lo, out var hi); // 0.38: the whole drawn body (BuildingViewPick38.cs)
        lo.Y -= 0.15f - 0.2f; // the box starts at the ground (PickBox reaches 0.2 below it)
        hi.Y -= 0.15f;
        _highlight.Scale = new Vector3(hi.X - lo.X + 0.12f, hi.Y - lo.Y, hi.Z - lo.Z + 0.12f);
        _highlight.Position = (lo + hi) * 0.5f;
        _highlight.Visible = true;
    }

    readonly List<MeshInstance3D> _glowing = new();
    static StandardMaterial3D _glowMaterial;

    /// <summary>0.40: lights up the stones of a portal: a box around it hid the gate and the hero walking through it. Null = off.</summary>
    void GlowModel(Building building)
    {
        foreach (var g in _glowing)
            if (IsInstanceValid(g) && g.MaterialOverlay == _glowMaterial) g.MaterialOverlay = null;
        _glowing.Clear();
        if (building == null || NodeOf(building.Id)?.GetNodeOrNull<Node3D>("Model") is not { } model) return;
        _glowMaterial ??= new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            AlbedoColor = new Color(1f, 0.86f, 0.45f, 0.2f),
        };
        void Light(Node n)
        {
            if (n is MeshInstance3D { MaterialOverlay: null } g && (g.GetActiveMaterial(0) as BaseMaterial3D)?.Transparency == BaseMaterial3D.TransparencyEnum.Disabled)
            {
                g.MaterialOverlay = _glowMaterial;
                _glowing.Add(g);
            }
            foreach (var c in n.GetChildren()) Light(c);
        }
        Light(model);
    }

    /// <summary>Building under a screen position: the camera ray against the footprint boxes (nearest hit), or null.</summary>
    public Building Pick(Vector2 screen)
    {
        if (_view?.Rig?.Camera == null || _nodes.Count == 0) return null;
        var cam = _view.Rig.Camera;
        return PickRay(cam.ProjectRayOrigin(screen), cam.ProjectRayNormal(screen)); // 0.38: footprint box joined with the model's bounds (BuildingViewPick38.cs)
    }

    internal static bool RayBox(Vector3 o, Vector3 d, Vector3 min, Vector3 max, out float t)
    {
        float t0 = 0f, t1 = float.MaxValue;
        t = 0f;
        for (int i = 0; i < 3; i++)
        {
            float oi = o[i], di = d[i];
            if (Mathf.Abs(di) < 1e-8f)
            {
                if (oi < min[i] || oi > max[i]) return false;
                continue;
            }
            float a = (min[i] - oi) / di, b = (max[i] - oi) / di;
            if (a > b) (a, b) = (b, a);
            t0 = Mathf.Max(t0, a);
            t1 = Mathf.Min(t1, b);
            if (t0 > t1) return false;
        }
        t = t0;
        return true;
    }
}
