using System;
using System.Collections.Generic;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;

namespace Gnomeworks.World;

/// <summary>
/// 0.32: faint names of the visible waypoints floating in the world (above the marker post, or a little above the ground
/// for waypoints set on the map), within <see cref="Range"/> metres of the camera focus. Follows the floating origin.
/// Created by Main.BindWaypoints as child "WaypointLabels" of the world view; <see cref="Visible"/> = the map layer switch.
/// </summary>
public partial class WaypointLabels : Node3D
{
    public const float Range = 140f;

    WorldView _world;
    WaypointStore _store;
    readonly Dictionary<long, Label3D> _labels = new();
    bool _dirty = true;
    double _timer;

    /// <summary>Called about four times a second (Main: compass marks).</summary>
    public Action Refreshed;
    /// <summary>Main: the switch "Wegpunkte" (map layer) is on.</summary>
    public Func<bool> Enabled;
    /// <summary>Labels shown now (tests).</summary>
    public int ShownCount { get; private set; }

    // 0.33: the pennants of the marker posts: the waypoint colour when this player may see the waypoint, else neutral
    // cloth (a private post shows neither name nor colour to others).
    readonly Dictionary<long, (MeshInstance3D Mesh, int Color)> _flags = new();
    readonly Dictionary<long, Waypoint> _byBuilding = new();
    readonly HashSet<long> _flagSeen = new();
    readonly List<long> _flagGone = new();
    static StandardMaterial3D[] _flagMats;
    static StandardMaterial3D _neutralFlag;
    static readonly Color NeutralCloth = new(0.80f, 0.76f, 0.66f);

    /// <summary>Colour index the pennant of a post shows (<see cref="WaypointListRules.NeutralFlag"/> = neutral), int.MinValue = no pennant (tests).</summary>
    public int FlagColorOf(long buildingId) =>
        _flags.TryGetValue(buildingId, out var f) && f.Mesh != null && IsInstanceValid(f.Mesh) ? f.Color : int.MinValue;

    static StandardMaterial3D FlagMaterial(int color)
    {
        if (color < 0) return _neutralFlag ??= new StandardMaterial3D { AlbedoColor = NeutralCloth, Roughness = 0.95f, CullMode = BaseMaterial3D.CullModeEnum.Disabled };
        _flagMats ??= new StandardMaterial3D[WaypointRules.Colors.Count];
        int i = WaypointRules.CleanColor(color);
        return _flagMats[i] ??= new StandardMaterial3D { AlbedoColor = UI.WaypointIcons.ColorOf(i).Darkened(0.12f), Roughness = 0.95f, CullMode = BaseMaterial3D.CullModeEnum.Disabled };
    }

    /// <summary>Tints the pennants of the marker posts the building view shows (4 times a second; only changes touch a material).</summary>
    void UpdateFlags()
    {
        var view = _world.Buildings;
        var buildings = _world.Session?.Buildings;
        if (view == null || buildings == null) return;
        _flagSeen.Clear();
        foreach (var b in buildings.All)
        {
            if (!WaypointRules.IsMarker(b.Def)) continue;
            _flagSeen.Add(b.Id);
            _flags.TryGetValue(b.Id, out var f);
            if (f.Mesh == null || !IsInstanceValid(f.Mesh) || f.Mesh.IsQueuedForDeletion())
            {
                var node = view.NodeOf(b.Id);
                f = (node?.FindChild(WaypointModels.PennantName, true, false) as MeshInstance3D, int.MinValue);
                if (f.Mesh == null)
                {
                    _flags.Remove(b.Id); // a construction site: no pennant yet
                    continue;
                }
            }
            int color = WaypointListRules.FlagColor(_byBuilding.TryGetValue(b.Id, out var w) ? w : null);
            if (color != f.Color)
            {
                f.Mesh.MaterialOverride = FlagMaterial(color);
                f.Color = color;
            }
            _flags[b.Id] = f;
        }
        if (_flags.Count == _flagSeen.Count) return;
        _flagGone.Clear();
        foreach (var id in _flags.Keys)
            if (!_flagSeen.Contains(id)) _flagGone.Add(id);
        foreach (var id in _flagGone) _flags.Remove(id);
    }

    public static WaypointLabels Ensure(WorldView world, WaypointStore store)
    {
        if (world == null) return null;
        var n = world.GetNodeOrNull<WaypointLabels>("WaypointLabels");
        if (n == null)
        {
            n = new WaypointLabels { Name = "WaypointLabels" };
            world.AddChild(n);
        }
        n.Bind(world, store);
        return n;
    }

    void Bind(WorldView world, WaypointStore store)
    {
        if (_store != null) _store.Changed -= MarkDirty;
        _world = world;
        _store = store;
        if (_store != null) _store.Changed += MarkDirty;
        _dirty = true;
        _flags.Clear(); // 0.33
    }

    void MarkDirty() => _dirty = true;

    public override void _ExitTree()
    {
        if (_store != null) _store.Changed -= MarkDirty;
        _store = null;
    }

    public override void _Process(double delta)
    {
        _timer -= delta;
        if (_timer > 0 && !_dirty) return;
        _timer = 0.25;
        Refreshed?.Invoke();
        if (_world == null || _store == null || !IsInstanceValid(_world) || _world.Rig == null) return;
        if (_dirty) Rebuild();
        UpdateFlags(); // 0.33
        bool on = Enabled?.Invoke() ?? true;
        double fx = _world.FocusWorldX, fz = _world.FocusWorldZ;
        int shown = 0;
        foreach (var w in _store.All)
        {
            if (!_labels.TryGetValue(w.Id, out var label)) continue;
            double dx = w.X - fx, dz = w.Z - fz;
            double d = Math.Sqrt(dx * dx + dz * dz);
            bool show = on && d < Range;
            label.Visible = show;
            if (!show) continue;
            shown++;
            float ground = _world.Generator?.Height(w.X, w.Z) ?? 0f;
            float lift = w.Building != 0 ? 2.75f : 1.6f;
            label.Position = new Vector3((float)(w.X - _world.OriginX), ground + lift, (float)(w.Z - _world.OriginZ));
            float fade = (float)Math.Clamp(1.0 - (d - Range * 0.6) / (Range * 0.4), 0.0, 1.0);
            var c = UI.WaypointIcons.ColorOf(w.Color);
            label.Modulate = new Color(c.Lightened(0.35f), 0.85f * fade);
            label.OutlineModulate = new Color(0.04f, 0.04f, 0.05f, 0.75f * fade);
        }
        ShownCount = shown;
    }

    void Rebuild()
    {
        _dirty = false;
        var keep = new HashSet<long>();
        _byBuilding.Clear(); // 0.33: pennant colours
        foreach (var w in _store.All)
        {
            keep.Add(w.Id);
            if (w.Building != 0) _byBuilding[w.Building] = w;
            if (!_labels.TryGetValue(w.Id, out var label))
            {
                label = new Label3D
                {
                    Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
                    Shaded = false,
                    FontSize = 34,
                    OutlineSize = 8,
                    PixelSize = 0.01f,
                    RenderPriority = 5,
                    OutlineRenderPriority = 4,
                    Visible = false,
                };
                AddChild(WorldLabel.Limit(label, 0)); // hidden by its distance to the focus (Range)
                _labels[w.Id] = label;
            }
            label.Raw().Text = w.Name;
        }
        foreach (var id in new List<long>(_labels.Keys))
        {
            if (keep.Contains(id)) continue;
            _labels[id].QueueFree();
            _labels.Remove(id);
        }
    }
}
