using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.World;

/// <summary>
/// Shows the worker units of the session (0.11): one <see cref="WorkerModel"/> per unit of the
/// <see cref="UnitStore"/>, drawn where the authority says (on a client between two
/// UnitMovesEvents: extrapolated along the reported velocity and smoothed), standing on the
/// terrain. Selected units get a ring, idle ones a "Zz" above the cap. Selection and orders
/// live in UnitControl.cs (same class). Child of the <see cref="WorldView"/>.
/// </summary>
public partial class UnitView : Node3D
{
    /// <summary>Snap instead of sliding when the shown position is farther off than this (m).</summary>
    const double SnapDistance = 8.0;
    /// <summary>Longest extrapolation along the reported velocity (s).</summary>
    const double MaxExtrapolation = 0.3;

    sealed class Shown
    {
        public Unit Unit;
        public Node3D Root;
        public WorkerModel Model;
        public MeshInstance3D Ring;
        public Label3D Idle;
        public double X, Z;
        public float Facing;
        public double LastX = double.NaN, LastZ = double.NaN;
        public double Age;
        public float Speed;
    }

    WorldView _view;
    UnitStore _store;
    readonly Dictionary<long, Shown> _shown = new();
    static StandardMaterial3D _ringMat;
    double _time;

    /// <summary>Team of the local player (co-op: everybody is team 1).</summary>
    public int LocalTeam { get; set; } = 1;
    /// <summary>Units drawn (tests).</summary>
    public int Count => _shown.Count;

    public static UnitView For(WorldView view, UnitStore store) => new() { Name = "Units", _view = view, _store = store };

    public override void _Ready()
    {
        if (_store == null) return;
        _store.Added += OnAdded;
        _store.Removed += OnRemoved;
        TreeExiting += () =>
        {
            _store.Added -= OnAdded;
            _store.Removed -= OnRemoved;
        };
        foreach (var u in _store.All) OnAdded(u);
        ReadyControl();
    }

    void OnAdded(Unit u)
    {
        if (u == null || _shown.ContainsKey(u.Id)) return;
        var root = new Node3D { Name = $"Unit{u.Id}" };
        var model = new WorkerModel { Name = "Model" };
        var (r, g, b) = PlayerPalette.Rgb(Math.Max(0, u.Team - 1));
        model.SetTeamColor(new Color(r, g, b));
        root.AddChild(model);
        var ring = new MeshInstance3D
        {
            Name = "Ring",
            Mesh = new TorusMesh { InnerRadius = 0.36f, OuterRadius = 0.46f, Rings = 24, RingSegments = 4, Material = RingMaterial() },
            Scale = new Vector3(1f, 0.25f, 1f),
            Position = new Vector3(0f, 0.06f, 0f),
            Visible = false,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        root.AddChild(ring);
        var idle = new Label3D
        {
            Name = "Idle",
            Text = "Zz",
            FontSize = 48,
            PixelSize = 0.0042f,
            OutlineSize = 12,
            Modulate = new Color(1f, 0.88f, 0.4f),
            OutlineModulate = new Color(0.1f, 0.08f, 0.05f),
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            NoDepthTest = true,
            Position = new Vector3(0.18f, WorkerModel.Height + 0.25f, 0f),
            Visible = false,
        };
        root.AddChild(idle);
        AddChild(root);
        _shown[u.Id] = new Shown { Unit = u, Root = root, Model = model, Ring = ring, Idle = idle, X = u.X, Z = u.Z, Facing = u.Facing };
    }

    void OnRemoved(Unit u)
    {
        if (u == null || !_shown.Remove(u.Id, out var s)) return;
        s.Root.QueueFree();
        _selected.Remove(u.Id);
    }

    static StandardMaterial3D RingMaterial() => _ringMat ??= new StandardMaterial3D
    {
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
        AlbedoColor = new Color(0.45f, 1f, 0.5f, 0.9f),
        NoDepthTest = true,
    };

    public override void _Process(double delta)
    {
        if (_view == null || _store == null) return;
        float dt = (float)delta;
        _time += delta;
        foreach (var s in _shown.Values)
        {
            var u = s.Unit;
            // A new report (position changed): extrapolation starts again from there.
            if (u.X != s.LastX || u.Z != s.LastZ)
            {
                s.LastX = u.X;
                s.LastZ = u.Z;
                s.Age = 0;
            }
            else s.Age += delta;
            double ahead = Math.Min(s.Age, MaxExtrapolation);
            double tx = u.X + u.VX * ahead, tz = u.Z + u.VZ * ahead;
            double ox = s.X, oz = s.Z;
            double dx = tx - s.X, dz = tz - s.Z;
            if (dx * dx + dz * dz > SnapDistance * SnapDistance)
            {
                s.X = tx;
                s.Z = tz;
            }
            else
            {
                double k = 1.0 - Math.Exp(-delta * 12.0);
                s.X += dx * k;
                s.Z += dz * k;
            }
            float moved = delta > 0 ? (float)(Math.Sqrt((s.X - ox) * (s.X - ox) + (s.Z - oz) * (s.Z - oz)) / delta) : 0f;
            s.Speed = Mathf.Lerp(s.Speed, moved, 1f - Mathf.Exp(-dt * 10f));
            s.Facing = Mathf.LerpAngle(s.Facing, u.Facing, 1f - Mathf.Exp(-dt * 12f));

            float ground = TileBuilder.SurfaceHeight(_view.Generator, s.X, s.Z);
            s.Root.Position = new Vector3((float)(s.X - _view.OriginX), Mathf.Max(ground, -0.5f), (float)(s.Z - _view.OriginZ));
            s.Model.Rotation = new Vector3(0f, s.Facing, 0f);
            s.Model.SetTool(u.Tool);
            s.Model.SetLoad(u.CarryCount > 0 ? u.Carry : null);
            bool working = u.Activity == UnitActivity.Work;
            s.Model.Animate(dt, working ? 0f : s.Speed, working, 1f);

            bool selected = _selected.Contains(u.Id);
            s.Ring.Visible = selected;
            if (selected) s.Ring.Rotation = new Vector3(0f, (float)_time * 0.8f, 0f);
            s.Idle.Visible = u.IsIdle && u.Team == LocalTeam;
            if (s.Idle.Visible) s.Idle.Position = new Vector3(0.18f, WorkerModel.Height + 0.25f + 0.05f * Mathf.Sin((float)_time * 2.5f + u.Id), 0f);
        }
        ProcessControl(delta);
    }

    /// <summary>Where unit <paramref name="id"/> is drawn (world coordinates), or null.</summary>
    public (double X, double Z)? ShownPosition(long id) => _shown.TryGetValue(id, out var s) ? (s.X, s.Z) : null;

    /// <summary>The drawn model of a unit (tests).</summary>
    public WorkerModel ModelOf(long id) => _shown.TryGetValue(id, out var s) ? s.Model : null;

    /// <summary>Render position of a unit's body centre (for picking and the camera in tests).</summary>
    public Vector3? RenderCenter(long id) =>
        _shown.TryGetValue(id, out var s) ? s.Root.Position + new Vector3(0f, 0.6f, 0f) : null;
}
