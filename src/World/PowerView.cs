using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.World;

/// <summary>
/// Power visuals (stage 24): wires between poles and the buildings they connect, lamp light and
/// bulb glow by Building.Power, water wheels turning while they work. Reads the session's building
/// store (authority on a host, mirror on a client); added by WorldView next to BuildingView.
/// </summary>
public partial class PowerView : Node3D
{
    /// <summary>Store of the current world (hover text, tests); null outside a game.</summary>
    public static BuildingStore Store { get; private set; }

    /// <summary>Building shown as build-mode ghost (set by BuildingView), null = none: power nodes preview their wires.</summary>
    public static Building Ghost { get; set; }

    /// <summary>0.16: building whose window is open (set by PowerSection), 0 = none: its connection lines are highlighted.</summary>
    public static long SelectedId { get; set; }

    /// <summary>0.16: lines drawn for the ghost or the selected building this frame (tests).</summary>
    public int HighlightCount { get; private set; }

    /// <summary>0.46: the signs over buildings without power.</summary>
    public PowerSigns Signs { get; private set; }
    static PowerSigns _current;
    /// <summary>0.46: the sign over this building is shown (tests).</summary>
    public static bool SignsShown(long buildingId) => _current != null && IsInstanceValid(_current) && _current.Shown(buildingId);

    readonly PowerGraph _graph = new();

    WorldView _view;
    MeshInstance3D _preview;
    ImmediateMesh _previewMesh;
    BuildingStore _store;
    MeshInstance3D _wires;
    ImmediateMesh _mesh;
    bool _dirty = true;
    double _timer;

    public static PowerView For(WorldView view, BuildingStore store)
    {
        var v = new PowerView { Name = "Power" };
        v._view = view;
        v._store = store;
        return v;
    }

    /// <summary>Number of wire segments drawn (tests).</summary>
    public int WireCount { get; private set; }

    public override void _Ready()
    {
        Store = _store;
        _mesh = new ImmediateMesh();
        _wires = new MeshInstance3D
        {
            Name = "Wires", Mesh = _mesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.08f, 0.08f, 0.09f), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded },
        };
        AddChild(_wires);
        _previewMesh = new ImmediateMesh();
        _preview = new MeshInstance3D
        {
            Name = "WirePreview", Mesh = _previewMesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(1f, 0.85f, 0.2f), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, NoDepthTest = true },
        };
        AddChild(_preview);
        AddChild(Signs = _current = new PowerSigns(_view, _store)); // 0.46
        if (_store != null)
        {
            _store.Added += OnChanged;
            _store.Removed += OnChanged;
        }
    }

    public override void _ExitTree()
    {
        if (_store != null)
        {
            _store.Added -= OnChanged;
            _store.Removed -= OnChanged;
        }
        if (Store == _store) Store = null;
    }

    void OnChanged(Building b) => _dirty = true;

    static readonly NodePath ModelPath = "Model";

    /// <summary>0.47: by the view's table and a kept path (the formatted path allocated per animated building and frame).</summary>
    Node3D ModelOf(Building b) => _view?.Buildings?.NodeOf(b.Id)?.GetNodeOrNull<Node3D>(ModelPath);

    public override void _Process(double delta)
    {
        using var prof = Gnomeworks.Game.Profiler.Scope("power"); // 0.15 profiler
        if (_store == null) return;
        _timer += delta;
        if (_graph.Update(_store.All)) _dirty = true; // 0.16: cached topology (finished power buildings)
        if (_dirty || _timer > 1.0) RebuildWires(); // buildings may settle on their ground height later
        DrawPreview();
        foreach (var b in _store.All)
        {
            if (b.Def == PowerRules.WaterWheel)
            {
                if (b.Power > 0.5f && ModelOf(b)?.GetNodeOrNull<Node3D>("Wheel") is { } wheel) wheel.RotateX((float)delta * 1.2f);
            }
            else if (b.Def == PowerRules.SteamEngine) SteamModels.Animate(ModelOf(b), b.Power > 0.5f, delta); // 0.16
            else if (b.Def == PowerRules.PowerPlant) PowerPlantModels.Animate(ModelOf(b), b.Power > 0.5f, delta); // 0.46
            else if (b.Def == CraftRules45.Weaving) CraftModels45.AnimateLoom(ModelOf(b), b.Food?.Working == true, delta); // 0.45
            else if (IndustryModels46.Is(b.Def)) IndustryModels46.Animate(ModelOf(b), b.Food?.Working == true, delta); // 0.46
            else if (SmeltRules.Is(b.Def)) SmeltModels.Animate(ModelOf(b), b.Food?.Working == true, delta); // 0.39 fire and smoke
            else if (b.Def == PowerRules.Lamp || b.Def == PowerRules.BurnerGenerator)
            {
                var model = ModelOf(b);
                if (model == null) continue;
                bool on = b.Power >= 0.99f || (b.Def == PowerRules.Lamp && b.Power > 0.5f);
                if (model.GetNodeOrNull<OmniLight3D>("Light") is { } light)
                {
                    light.Visible = b.Power > 0.01f;
                    light.LightEnergy = 1.6f * b.Power;
                }
                var bulb = model.GetNodeOrNull<MeshInstance3D>(b.Def == PowerRules.Lamp ? "Bulb" : "Glow");
                if (bulb != null) bulb.MaterialOverride = on ? PowerModels.BulbOn : PowerModels.BulbOff;
            }
        }
    }

    void RebuildWires()
    {
        _dirty = false;
        _timer = 0;
        _mesh.ClearSurfaces();
        WireCount = 0;
        var segs = _graph.Links.Select(l => (_store.Get(l.A), _store.Get(l.B))).Where(w => w.Item1 != null && w.Item2 != null).ToList();
        if (segs.Count == 0) return;
        _mesh.SurfaceBegin(Mesh.PrimitiveType.Lines);
        foreach (var (a, b) in segs)
        {
            var pa = Anchor(a);
            var pb = Anchor(b);
            if (pa == null || pb == null) continue;
            // slight sag; 0.33: a curve that hangs deeper on long (pylon) spans
            float sag = 0.25f + 0.02f * pa.Value.DistanceTo(pb.Value);
            const int parts = 6;
            for (int i = 0; i < parts; i++)
            {
                float t0 = (float)i / parts, t1 = (float)(i + 1) / parts;
                _mesh.SurfaceAddVertex(pa.Value.Lerp(pb.Value, t0) + Vector3.Down * (sag * 4f * t0 * (1 - t0)));
                _mesh.SurfaceAddVertex(pa.Value.Lerp(pb.Value, t1) + Vector3.Down * (sag * 4f * t1 * (1 - t1)));
            }
            WireCount++;
        }
        if (WireCount == 0)
        {
            _mesh.SurfaceAddVertex(Vector3.Zero); // a surface needs vertices
            _mesh.SurfaceAddVertex(Vector3.Zero);
        }
        _mesh.SurfaceEnd();
    }

    /// <summary>
    /// Build mode: lines from the ghost of a power building to everything it would connect to; 0.16: else the
    /// connection lines of the building whose window is open (SelectedId).
    /// </summary>
    void DrawPreview()
    {
        _previewMesh.ClearSurfaces();
        HighlightCount = 0;
        var ghost = Ghost;
        var gdef = ghost != null ? BuildingDatabase.Get(ghost.Def) : null;
        Vector3 from;
        var targets = new List<Vector3>();
        if (PowerRules.IsPowerNode(gdef) && _view?.Buildings?.GetNodeOrNull<Node3D>("Ghost") is { Visible: true } gnode)
        {
            float gh = PowerModels.WireHeight(gdef); // 0.33: the pylon is taller
            from = gnode.GlobalPosition + Vector3.Up * gh;
            var g = new PowerRules.Node(ghost, gdef, ghost.GetFootprint(gdef));
            foreach (var b in _store.All)
            {
                if (b.Construction != null) continue;
                var def = BuildingDatabase.Get(b.Def);
                if (!PowerRules.IsPowerNode(def) || !PowerRules.Connects(g, new PowerRules.Node(b, def, b.GetFootprint(def)))) continue;
                if (Anchor(b) is { } a) targets.Add(a);
            }
        }
        else if (Ghost == null && SelectedId != 0 && _store.Get(SelectedId) is { } sel && Anchor(sel) is { } sa)
        {
            from = sa;
            foreach (var (a, b) in _graph.Links)
            {
                long other = a == SelectedId ? b : b == SelectedId ? a : 0;
                if (other != 0 && _store.Get(other) is { } o && Anchor(o) is { } oa) targets.Add(oa);
            }
        }
        else return;
        if (targets.Count == 0) return;
        _previewMesh.SurfaceBegin(Mesh.PrimitiveType.Lines);
        foreach (var t in targets)
        {
            _previewMesh.SurfaceAddVertex(from);
            _previewMesh.SurfaceAddVertex(t);
        }
        _previewMesh.SurfaceEnd();
        HighlightCount = targets.Count;
    }

    Vector3? Anchor(Building b)
    {
        var node = _view?.Buildings?.GetNodeOrNull<Node3D>($"Building{b.Id}");
        if (node == null) return null;
        var def = BuildingDatabase.Get(b.Def);
        float h = PowerModels.WireHeight(def); // 0.33: the pylon is taller
        return node.GlobalPosition + Vector3.Up * h;
    }

    /// <summary>Wire segments: every pole to each power building within its range (pole pairs once; PowerRules.Links).</summary>
    public static IEnumerable<(Building A, Building B)> Wires(IEnumerable<Building> all)
    {
        var nodes = PowerRules.Nodes(all);
        return PowerRules.Links(nodes).Select(l => (nodes[l.A].B, nodes[l.B].B));
    }
}
