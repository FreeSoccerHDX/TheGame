using System;
using System.Collections.Generic;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

/// <summary>
/// 0.46: all drones of the world, of every clan (Building.Drones, src/Game/Drones46.cs). A flight is a straight line with
/// known seconds, so the picture counts them itself between two reports: nothing is sent while a drone flies. All bodies of a
/// kind, all propellers and all loads are one MultiMesh each (at most four draw calls however many drones there are).
/// </summary>
public partial class DroneView46 : Node3D
{
    /// <summary>Drones farther than this from the camera's ground point are not drawn (m).</summary>
    const double DrawRadius = 400;
    /// <summary>Propellers turn only this near (m); farther ones are left out.</summary>
    const float RotorRadius = 140;
    const double GroundSeconds = 0.3;

    sealed class Shown
    {
        public double T, DataT, Since;
        public double X0 = double.NaN, Z0, X1, Z1;
        public DronePhase Phase;
        public float G0, G1, Ground = float.NaN, GroundTo, Yaw, Tilt, Lift;
        public double GroundAt;
        public Vector3 Pos;
        public bool Placed, Visible;
    }

    sealed class Batch
    {
        public MultiMeshInstance3D Node;
        public float[] Buf = Array.Empty<float>();
        public int Count, Stride;
    }

    readonly Dictionary<(long, int), Shown> _shown = new();
    readonly HashSet<(long, int)> _live = new();
    readonly List<(long, int)> _gone = new();
    WorldView _view;
    BuildingStore _store;
    Batch _carriers, _builders, _rotors, _loads;
    double _time, _ports;
    readonly List<long> _portIds = new();

    /// <summary>The view of the world shown now (tests).</summary>
    public static DroneView46 Current { get; private set; }
    /// <summary>Drones drawn in the last frame, those with a load, and the milliseconds it took (tests, bench).</summary>
    public int Count { get; private set; }
    public int Loads { get; private set; }
    public double LastMs { get; private set; }

    public static DroneView46 For(WorldView view, BuildingStore store) => new() { Name = "Drones", _view = view, _store = store };

    public override void _EnterTree() => Current = this;
    public override void _ExitTree() { if (Current == this) Current = null; }

    /// <summary>Where a drone is drawn (scene coordinates; null = not drawn; tests).</summary>
    public Vector3? PositionOf(long port, int slot) => _shown.TryGetValue((port, slot), out var s) && s.Visible ? s.Pos : null;

    Batch Make(string name, Mesh mesh, bool colors)
    {
        var node = new MultiMeshInstance3D
        {
            Name = name, MaterialOverride = DroneModels46.Material(),
            Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = colors, Mesh = mesh },
        };
        AddChild(node);
        return new Batch { Node = node, Stride = colors ? 16 : 12 };
    }

    static void Put(Batch b, in Transform3D t, Color? color = null)
    {
        int at = b.Count++ * b.Stride;
        if (at + b.Stride > b.Buf.Length)
        {
            Array.Resize(ref b.Buf, Math.Max(32 * b.Stride, b.Buf.Length * 2));
            b.Node.Multimesh.InstanceCount = b.Buf.Length / b.Stride;
        }
        var m = t.Basis;
        var f = b.Buf;
        (f[at], f[at + 1], f[at + 2], f[at + 3]) = (m.X.X, m.Y.X, m.Z.X, t.Origin.X);
        (f[at + 4], f[at + 5], f[at + 6], f[at + 7]) = (m.X.Y, m.Y.Y, m.Z.Y, t.Origin.Y);
        (f[at + 8], f[at + 9], f[at + 10], f[at + 11]) = (m.X.Z, m.Y.Z, m.Z.Z, t.Origin.Z);
        if (color is { } c) (f[at + 12], f[at + 13], f[at + 14], f[at + 15]) = (c.R, c.G, c.B, 1f);
    }

    static void Flush(Batch b)
    {
        b.Node.Multimesh.VisibleInstanceCount = b.Count;
        if (b.Count > 0) RenderingServer.MultimeshSetBuffer(b.Node.Multimesh.GetRid(), b.Buf);
        // The instances are spread over the whole picture: no culling by the box of the first ones.
        b.Node.CustomAabb = new Aabb(new Vector3(-600, -50, -600), new Vector3(1200, 400, 1200));
        b.Count = 0;
    }

    public override void _Process(double delta)
    {
        if (_view == null || _store == null) return;
        using var prof = Profiler.Scope("droneview");
        ulong t0 = Time.GetTicksUsec();
        _time += delta;
        if ((_ports -= delta) <= 0)
        {
            _ports = 0.5;
            _portIds.Clear();
            foreach (var b in _store.All)
                if (DroneRules.IsPort(b)) _portIds.Add(b.Id);
        }
        Count = Loads = 0;
        if (_portIds.Count == 0 && _shown.Count == 0) return;
        _carriers ??= Make("Carriers", DroneModels46.Body(DroneLook.Carrier), false);
        _builders ??= Make("Builders", DroneModels46.Body(DroneLook.Builder), false);
        _rotors ??= Make("Rotors", DroneModels46.Rotor(), false);
        _loads ??= Make("Loads", new BoxMesh { Size = new Vector3(0.42f, 0.34f, 0.42f) }, true);

        var cam = _view.Rig?.Camera;
        double cx = cam != null ? cam.GlobalPosition.X + _view.OriginX : 0, cz = cam != null ? cam.GlobalPosition.Z + _view.OriginZ : 0;
        _live.Clear();
        foreach (long id in _portIds)
        {
            if (_store.Get(id) is not { Drones: not null } port) continue;
            for (int i = 0; i < port.Drones.Count; i++)
            {
                var d = port.Drones[i];
                _live.Add((id, i));
                if (!_shown.TryGetValue((id, i), out var s)) _shown[(id, i)] = s = new Shown { Yaw = -Mathf.DegToRad(BuildAngle.Degrees(port.Rotation)) };
                Step(s, d, delta);
                var (x, z) = DroneRules.At(d, s.T);
                double dx = x - cx, dz = z - cz, d2 = dx * dx + dz * dz;
                s.Visible = cam == null || d2 <= DrawRadius * DrawRadius;
                if (!s.Visible)
                {
                    s.Placed = false;
                    continue;
                }
                Draw(s, d, x, z, (float)delta, d2 < RotorRadius * RotorRadius, i);
            }
        }
        if (_shown.Count > _live.Count)
        {
            _gone.Clear();
            foreach (var key in _shown.Keys)
                if (!_live.Contains(key)) _gone.Add(key);
            foreach (var key in _gone) _shown.Remove(key);
        }
        Flush(_carriers);
        Flush(_builders);
        Flush(_rotors);
        Flush(_loads);
        LastMs = (Time.GetTicksUsec() - t0) / 1000.0;
    }

    /// <summary>The seconds of the flight: on from the last report, corrected gently towards a new one.</summary>
    void Step(Shown s, Drone d, double delta)
    {
        if (s.Phase != d.Phase || s.X0 != d.X0 || s.Z0 != d.Z0 || s.X1 != d.X1 || s.Z1 != d.Z1)
        {
            var gen = _view.Generator;
            if (s.X0 != d.X0 || s.Z0 != d.Z0) s.G0 = gen.Height(d.X0, d.Z0);
            if (s.X1 != d.X1 || s.Z1 != d.Z1 || double.IsNaN(s.X0)) s.G1 = gen.Height(d.X1, d.Z1);
            (s.Phase, s.X0, s.Z0, s.X1, s.Z1) = (d.Phase, d.X0, d.Z0, d.X1, d.Z1);
            (s.T, s.DataT, s.Since) = (d.T, d.T, 0);
            s.Ground = float.NaN;
            return;
        }
        // The server's own drones count every tick: there the picture never runs far ahead (pause). A guest counts alone.
        bool own = _view.Session?.Actions is not Gnomeworks.Net.ClientMirror;
        if (d.T != s.DataT)
        {
            (s.DataT, s.Since) = (d.T, 0);
            double off = d.T - s.T;
            s.T = Math.Abs(off) > 1.5 ? d.T : s.T + off * Math.Min(1, delta * 8);
        }
        else s.Since += delta;
        if (!own || s.Since < 0.15) s.T += delta;
    }

    void Draw(Shown s, Drone d, double x, double z, float dt, bool rotors, int slot)
    {
        var (way, up) = DroneRules.Place(d, s.T);
        bool works = d.Phase == DronePhase.Build, docked = d.Phase == DronePhase.Docked;
        float height = DroneRules.HeightAt(d, way, up), ground = Mathf.Lerp(s.G0, s.G1, (float)way);
        if (!docked && !works && up > 0)
        {
            // Over a hill on the way: the ground under it, looked up a few times a second.
            if (float.IsNaN(s.Ground) || _time >= s.GroundAt)
            {
                s.GroundTo = _view.Generator.Height(x, z);
                if (float.IsNaN(s.Ground)) s.Ground = s.GroundTo;
                s.GroundAt = _time + GroundSeconds;
            }
            s.Ground = Mathf.Lerp(s.Ground, s.GroundTo, 1f - Mathf.Exp(-dt * 4f));
            ground = Mathf.Lerp(ground, Mathf.Max(ground, s.Ground), (float)up);
        }
        if (works) // circles slowly around the top of the site
        {
            double a = _time * 0.9 + slot * 2.4;
            x += Math.Cos(a) * 1.3;
            z += Math.Sin(a) * 1.3;
        }
        float hover = docked ? 0f : 0.07f * Mathf.Sin((float)_time * 2.1f + slot * 1.7f);
        var pos = new Vector3((float)(x - _view.OriginX), Mathf.Max(ground, 0f) + height + hover, (float)(z - _view.OriginZ));
        bool moving = !docked && !works && way is > 0 and < 1;
        if (!s.Placed) s.Pos = pos; // came into view
        s.Pos = s.Pos.DistanceSquaredTo(pos) > 64f ? pos : s.Pos.Lerp(pos, 1f - Mathf.Exp(-dt * 14f));
        s.Placed = true;
        float to = works ? Mathf.Atan2((float)(x - d.X1), (float)(z - d.Z1)) : Mathf.Atan2((float)(d.X0 - d.X1), (float)(d.Z0 - d.Z1)); // front −Z
        if (moving || works) s.Yaw = Mathf.LerpAngle(s.Yaw, to, 1f - Mathf.Exp(-dt * 5f));
        s.Tilt = Mathf.Lerp(s.Tilt, moving ? -0.2f : 0f, 1f - Mathf.Exp(-dt * 4f));
        var basis = new Basis(Vector3.Up, s.Yaw) * new Basis(Vector3.Right, s.Tilt);
        Put(d.Phase is DronePhase.ToSite or DronePhase.Build ? _builders : _carriers, new Transform3D(basis, s.Pos));
        Count++;
        if (rotors)
            for (int i = 0; i < 4; i++)
            {
                float turn = docked ? i * 0.8f : (float)(_time * (i % 2 == 0 ? 31 : -31) % Mathf.Tau) + i;
                Put(_rotors, new Transform3D(basis * new Basis(Vector3.Up, turn), s.Pos + basis * DroneModels46.RotorSpots[i]));
            }
        if (!d.Loaded) return;
        Loads++;
        Put(_loads, new Transform3D(basis, s.Pos + basis * new Vector3(0f, (docked ? 0.18f : DroneModels46.LoadTop - 0.17f), 0f)), UnitView.LoadColor(d.Item));
    }
}
