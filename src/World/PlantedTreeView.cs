using System;
using System.Collections.Generic;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;

namespace Gnomeworks.World;

/// <summary>
/// 0.13 forestry: draws the planted trees of WorldChanges (ResourceState.Plant): growing saplings by
/// stage, grown trees (same meshes as the terrain's trees) and their stumps until cleared. The natural
/// trees stay on the terrain tiles (TerrainStreamer hides a natural tree whose cell holds a planted one).
/// Plays the planting sound when a sapling appears and a soft crumble when a stump vanishes nearby.
/// Child of the BuildingView; follows WorldChanges.Changed and the floating origin.
/// </summary>
public partial class PlantedTreeView : Node3D
{
    const double StageCheckSeconds = 2.0;
    /// <summary>Sounds play within this distance of the camera focus.</summary>
    const double SoundRange = 60;
    const double PlantSoundGap = 0.35, StumpSoundGap = 1.2;

    readonly WorldView _view;
    WorldChanges _changes;
    readonly Dictionary<ResourceId, ResourceState> _states = new();
    readonly HashSet<ResourceId> _hidden = new();
    readonly Dictionary<ResourceId, (Node3D Node, int Stage)> _saplings = new();
    readonly MultiMeshInstance3D[] _layers = new MultiMeshInstance3D[TreeKinds.LayerCount]; // index = TreeKind / StumpLayer; made when first used
    Node3D _saplingRoot;
    bool _dirty = true;
    long _originX = long.MinValue, _originZ = long.MinValue;
    double _stageTimer, _clock, _lastPlantSound = -10, _lastStumpSound = -10;

    public PlantedTreeView(WorldView view)
    {
        _view = view;
        Name = "PlantedTrees";
    }

    public PlantedTreeView() { }

    /// <summary>Drawn saplings, standing planted trees and stumps of planted trees (tests).</summary>
    public int SaplingCount { get; private set; }
    public int TreeCount { get; private set; }
    public int StumpCount { get; private set; }
    /// <summary>Plant / stump sounds started (tests).</summary>
    public int PlantSounds { get; private set; }
    public int StumpSounds { get; private set; }

    public override void _Ready()
    {
        _changes = _view?.Session?.Changes;
        if (_changes == null) return;
        _saplingRoot = new Node3D { Name = "Saplings" };
        AddChild(_saplingRoot);
        foreach (var (id, s) in _changes.Find((id, s) => s.Plant != null)) _states[id] = s;
        _changes.Changed += OnChanged;
        TerrainStreamer.ProxyHiddenChanged += OnProxyHidden;
    }

    public override void _ExitTree()
    {
        if (_changes != null) _changes.Changed -= OnChanged;
        TerrainStreamer.ProxyHiddenChanged -= OnProxyHidden;
    }

    void OnProxyHidden(ResourceId id, bool hidden)
    {
        if (hidden ? !_hidden.Add(id) : !_hidden.Remove(id)) return;
        if (_states.ContainsKey(id)) _dirty = true;
    }

    void OnChanged(ResourceId id)
    {
        if (id.Kind != ResourceKind.Tree || !IsInstanceValid(this)) return;
        if (!_changes.TryGet(id, out var s)) s = null;
        if (s?.Plant != null)
        {
            _states[id] = s;
            _dirty = true;
        }
        else if (_states.Remove(id)) _dirty = true;
        try
        {
            Sounds(id, s);
        }
        catch (Exception e)
        {
            GD.PushError($"[forestry] sound: {e.Message}");
        }
    }

    /// <summary>Planting and stump sounds for fresh changes only (not for a snapshot of old states).</summary>
    void Sounds(ResourceId id, ResourceState s)
    {
        if (s == null || _view == null) return;
        double now = _changes.Now;
        if (ForestryRules.IsSapling(s) && now - s.Plant.Planted < 3.0 && now - s.Plant.Planted >= -1.0)
        {
            if (_clock - _lastPlantSound < PlantSoundGap || !Near(s.Plant.X, s.Plant.Z)) return;
            _lastPlantSound = _clock;
            PlantSounds++;
            AudioManager.PlayAt(Sfx.Plant, Local(s.Plant.X, s.Plant.Z, 0.2f));
            return;
        }
        if (s.Cleared && s.Status == NodeStatus.Depleted && Math.Abs(now - s.LastTime - ForestryRules.StumpSeconds(_changes.Seed, id)) < 10)
        {
            var (x, z) = StumpPos(id, s);
            if (_clock - _lastStumpSound < StumpSoundGap || !Near(x, z)) return;
            _lastStumpSound = _clock;
            StumpSounds++;
            AudioManager.PlayAt(Sfx.StumpVanish, Local(x, z, 0.2f));
        }
    }

    (double X, double Z) StumpPos(ResourceId id, ResourceState s)
    {
        if (s.Plant != null) return (s.Plant.X, s.Plant.Z);
        return ((id.GX + 0.5) * ResourceId.TreeGrid, (id.GZ + 0.5) * ResourceId.TreeGrid);
    }

    bool Near(double x, double z)
    {
        double dx = x - _view.FocusWorldX, dz = z - _view.FocusWorldZ;
        return dx * dx + dz * dz <= SoundRange * SoundRange;
    }

    Vector3 Local(double x, double z, float up)
    {
        float g = _view.Generator != null ? Mathf.Max(TileBuilder.SurfaceHeight(_view.Generator, x, z), 0f) : 0f;
        return new Vector3((float)(x - _view.OriginX), g + up, (float)(z - _view.OriginZ));
    }

    public override void _Process(double delta)
    {
        using var prof = Gnomeworks.Game.Profiler.Scope("saplings"); // 0.15 profiler
        if (_changes == null || _view?.Generator == null) return;
        _clock += delta;
        if (_view.OriginX != _originX || _view.OriginZ != _originZ)
        {
            _originX = _view.OriginX;
            _originZ = _view.OriginZ;
            _dirty = true;
            ClearSaplings();
        }
        _stageTimer -= delta;
        if (_stageTimer <= 0)
        {
            _stageTimer = StageCheckSeconds;
            double now = _changes.Now;
            foreach (var (id, s) in _states)
                if (ForestryRules.IsSapling(s) && (!_saplings.TryGetValue(id, out var shown) || shown.Stage != ForestryRules.SaplingStage(s.Plant, now)))
                {
                    _dirty = true;
                    break;
                }
        }
        if (!_dirty) return;
        _dirty = false;
        Rebuild();
    }

    void ClearSaplings()
    {
        foreach (var (node, _) in _saplings.Values) node.QueueFree();
        _saplings.Clear();
    }

    void Rebuild()
    {
        var gen = _view.Generator;
        double now = _changes.Now;
        var trees = new List<(int Kind, Transform3D T, Color C)>();
        var alive = new HashSet<ResourceId>();
        int saplings = 0;
        foreach (var (id, s) in _states)
        {
            var p = s.Plant;
            if (!p.Grown)
            {
                saplings++;
                alive.Add(id);
                int stage = ForestryRules.SaplingStage(p, now);
                if (_saplings.TryGetValue(id, out var shown))
                {
                    if (shown.Stage == stage) continue;
                    shown.Node.QueueFree();
                }
                _saplings[id] = (MakeSapling(p, stage), stage);
                continue;
            }
            var spot = PlantedTrees.SpotOf(gen, id.GX, id.GZ, p);
            var ground = new Vector3((float)(spot.X - _view.OriginX), spot.Ground, (float)(spot.Z - _view.OriginZ));
            if (s.Status == NodeStatus.Active)
            {
                if (!_hidden.Contains(id)) trees.Add(((int)p.Kind, TileBuilder.TreeTransform(spot, ground), spot.Tint));
            }
            else if (ForestryRules.ShowsStump(s))
            {
                trees.Add((TileBuilder.StumpKind, TileBuilder.StumpTransform(spot, ground), TileBuilder.StumpColor(spot)));
            }
        }
        foreach (var id in new List<ResourceId>(_saplings.Keys))
        {
            if (alive.Contains(id)) continue;
            _saplings[id].Node.QueueFree();
            _saplings.Remove(id);
        }
        int[] counts = new int[TreeKinds.LayerCount];
        foreach (var t in trees) counts[t.Kind]++;
        for (int k = 0; k < counts.Length; k++)
        {
            if (counts[k] == 0 && _layers[k] == null) continue;
            var mm = Layer(k).Multimesh;
            mm.InstanceCount = counts[k];
            int i = 0;
            foreach (var t in trees)
            {
                if (t.Kind != k) continue;
                mm.SetInstanceTransform(i, t.T);
                mm.SetInstanceColor(i, t.C);
                i++;
            }
        }
        SaplingCount = saplings;
        StumpCount = counts[TileBuilder.StumpKind];
        TreeCount = trees.Count - StumpCount;
    }

    MultiMeshInstance3D Layer(int kind)
    {
        if (_layers[kind] != null) return _layers[kind];
        var mm = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseColors = true,
            Mesh = Decorations.Get(kind),
        };
        _layers[kind] = new MultiMeshInstance3D { Name = "Layer" + kind, Multimesh = mm };
        AddChild(_layers[kind]);
        return _layers[kind];
    }

    Node3D MakeSapling(TreePlant p, int stage)
    {
        var node = new Node3D();
        float ground = Mathf.Max(TileBuilder.SurfaceHeight(_view.Generator, p.X, p.Z), 0f);
        node.Position = new Vector3((float)(p.X - _view.OriginX), ground, (float)(p.Z - _view.OriginZ));
        float h = 0.35f + stage * 0.45f;
        node.AddChild(new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 0.32f, BottomRadius = 0.38f, Height = 0.06f, RadialSegments = 10, Rings = 1 },
            MaterialOverride = SoilMat,
            Position = new Vector3(0, 0.02f, 0),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });
        if (p.Conifer) FoodModels.Sapling(node, Vector3.Zero, h);
        else
        {
            node.AddChild(new MeshInstance3D
            {
                Mesh = new CylinderMesh { TopRadius = 0.012f + h * 0.015f, BottomRadius = 0.02f + h * 0.025f, Height = h * 0.6f, RadialSegments = 5, Rings = 1 },
                MaterialOverride = StemMat,
                Position = new Vector3(0, h * 0.3f, 0),
            });
            node.AddChild(new MeshInstance3D
            {
                Mesh = new SphereMesh { Radius = h * 0.26f, Height = h * 0.44f, RadialSegments = 8, Rings = 4 },
                MaterialOverride = FoodModels.Leaf,
                Position = new Vector3(0, h * 0.72f, 0),
            });
        }
        _saplingRoot.AddChild(node);
        return node;
    }

    static StandardMaterial3D _soil, _stem;
    static StandardMaterial3D SoilMat => _soil ??= new StandardMaterial3D { AlbedoColor = new Color(0.36f, 0.26f, 0.17f), Roughness = 1f };
    static StandardMaterial3D StemMat => _stem ??= new StandardMaterial3D { AlbedoColor = new Color(0.42f, 0.30f, 0.18f), Roughness = 0.9f };
}
