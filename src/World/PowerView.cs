using System.Collections.Generic;
using System.Linq;
using Godot;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.World;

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

    Node3D ModelOf(Building b) => _view?.Buildings?.GetNodeOrNull<Node3D>($"Building{b.Id}/Model");

    public override void _Process(double delta)
    {
        using var prof = ModularSandbox.Game.Profiler.Scope("power"); // 0.15 profiler
        if (_store == null) return;
        _timer += delta;
        if (_dirty || _timer > 1.0) RebuildWires(); // buildings may settle on their ground height later
        DrawPreview();
        foreach (var b in _store.All)
        {
            if (b.Def == PowerRules.WaterWheel)
            {
                if (b.Power > 0.5f && ModelOf(b)?.GetNodeOrNull<Node3D>("Wheel") is { } wheel) wheel.RotateX((float)delta * 1.2f);
            }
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
        var segs = Wires(_store.All).ToList();
        if (segs.Count == 0) return;
        _mesh.SurfaceBegin(Mesh.PrimitiveType.Lines);
        foreach (var (a, b) in segs)
        {
            var pa = Anchor(a);
            var pb = Anchor(b);
            if (pa == null || pb == null) continue;
            // slight sag: two segments through a lowered middle point
            var mid = (pa.Value + pb.Value) * 0.5f + Vector3.Down * 0.25f;
            _mesh.SurfaceAddVertex(pa.Value);
            _mesh.SurfaceAddVertex(mid);
            _mesh.SurfaceAddVertex(mid);
            _mesh.SurfaceAddVertex(pb.Value);
            WireCount++;
        }
        if (WireCount == 0)
        {
            _mesh.SurfaceAddVertex(Vector3.Zero); // a surface needs vertices
            _mesh.SurfaceAddVertex(Vector3.Zero);
        }
        _mesh.SurfaceEnd();
    }

    /// <summary>Build mode: lines from the ghost of a power building to everything it would connect to.</summary>
    void DrawPreview()
    {
        _previewMesh.ClearSurfaces();
        var ghost = Ghost;
        var gdef = ghost != null ? BuildingDatabase.Get(ghost.Def) : null;
        if (!PowerRules.IsPowerNode(gdef) || _view?.Buildings?.GetNodeOrNull<Node3D>("Ghost") is not { Visible: true } gnode) return;
        float gh = gdef.PowerRange > 0 ? PowerModels.PoleTop - 0.05f : gdef.Height * 0.7f;
        var from = gnode.GlobalPosition + Vector3.Up * gh;
        var targets = Wires(_store.All.Append(ghost))
            .Where(w => ReferenceEquals(w.A, ghost) || ReferenceEquals(w.B, ghost))
            .Select(w => ReferenceEquals(w.A, ghost) ? w.B : w.A)
            .Select(Anchor).Where(a => a != null).ToList();
        if (targets.Count == 0) return;
        _previewMesh.SurfaceBegin(Mesh.PrimitiveType.Lines);
        foreach (var t in targets)
        {
            _previewMesh.SurfaceAddVertex(from);
            _previewMesh.SurfaceAddVertex(t.Value);
        }
        _previewMesh.SurfaceEnd();
    }

    Vector3? Anchor(Building b)
    {
        var node = _view?.Buildings?.GetNodeOrNull<Node3D>($"Building{b.Id}");
        if (node == null) return null;
        var def = BuildingDatabase.Get(b.Def);
        float h = def?.PowerRange > 0 ? PowerModels.PoleTop - 0.05f : (def?.Height ?? 1f) * 0.7f;
        return node.GlobalPosition + Vector3.Up * h;
    }

    /// <summary>Wire segments: every pole to each power building within its range (pole pairs once).</summary>
    public static IEnumerable<(Building A, Building B)> Wires(IEnumerable<Building> all)
    {
        var nodes = all.Select(b => (B: b, D: BuildingDatabase.Get(b.Def))).Where(x => PowerRules.IsPowerNode(x.D)).ToList();
        for (int i = 0; i < nodes.Count; i++)
        {
            if (nodes[i].D.PowerRange <= 0) continue;
            var fi = nodes[i].B.GetFootprint(nodes[i].D);
            for (int j = 0; j < nodes.Count; j++)
            {
                if (i == j) continue;
                bool pole = nodes[j].D.PowerRange > 0;
                if (pole && j < i) continue;
                double r = pole ? System.Math.Max(nodes[i].D.PowerRange, nodes[j].D.PowerRange) : nodes[i].D.PowerRange;
                if (nodes[j].B.GetFootprint(nodes[j].D).DistanceTo(fi.CenterX, fi.CenterZ) <= r) yield return (nodes[i].B, nodes[j].B);
            }
        }
    }
}
