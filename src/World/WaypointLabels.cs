using System;
using System.Collections.Generic;
using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.World;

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
        foreach (var w in _store.All)
        {
            keep.Add(w.Id);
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
                AddChild(label);
                _labels[w.Id] = label;
            }
            label.Text = w.Name;
        }
        foreach (var id in new List<long>(_labels.Keys))
        {
            if (keep.Contains(id)) continue;
            _labels[id].QueueFree();
            _labels.Remove(id);
        }
    }
}
