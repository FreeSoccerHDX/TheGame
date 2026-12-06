using System;
using System.Collections.Generic;
using Godot;

namespace ModularSandbox.World;

/// <summary>
/// 0.34 military control: dotted lines, small point discs and flags on the ground for patrol routes (while placing
/// them and of selected patrolling soldiers) and for the rally point of a troop building (UnitControlTroops.cs).
/// Pooled nodes: Begin, then Path / Flag / Point, then End hides what was not used. Child of the UnitView.
/// </summary>
public partial class TroopMarkers : Node3D
{
    public static readonly Color PatrolColor = new(0.35f, 0.75f, 1f);
    public static readonly Color PatrolGhost = new(0.35f, 0.75f, 1f, 0.55f);
    public static readonly Color RallyColor = new(1f, 0.78f, 0.25f);
    public static readonly Color RallyGhost = new(1f, 0.78f, 0.25f, 0.55f);

    const float DashLength = 0.45f, DashGap = 0.4f, Lift = 0.12f;
    const int MaxDashes = 900;

    readonly List<MeshInstance3D> _dashes = new();
    readonly List<Node3D> _flags = new();
    readonly List<MeshInstance3D> _points = new();
    readonly Dictionary<Color, StandardMaterial3D> _mats = new();
    BoxMesh _dashMesh;
    CylinderMesh _pointMesh;
    int _dashUsed, _flagUsed, _pointUsed;
    WorldView _view;

    /// <summary>Dashes, flags and points shown now (tests).</summary>
    public int DashCount => _dashUsed;
    public int FlagCount => _flagUsed;
    public int PointCount => _pointUsed;

    public void Begin(WorldView view)
    {
        _view = view;
        _dashUsed = _flagUsed = _pointUsed = 0;
    }

    public void End()
    {
        for (int i = _dashUsed; i < _dashes.Count; i++) _dashes[i].Visible = false;
        for (int i = _flagUsed; i < _flags.Count; i++) _flags[i].Visible = false;
        for (int i = _pointUsed; i < _points.Count; i++) _points[i].Visible = false;
    }

    /// <summary>A dotted line through the points (loop: back to the first; <paramref name="faintClose"/>: that closing part fainter), flags at the points.</summary>
    public void Path(IReadOnlyList<(double X, double Z)> pts, bool loop, Color color, bool flags, bool faintClose = false)
    {
        if (_view == null || pts == null || pts.Count == 0) return;
        int n = pts.Count;
        int segs = loop && n > 2 ? n : n - 1;
        for (int i = 0; i < segs; i++)
        {
            var a = pts[i];
            var b = pts[(i + 1) % n];
            bool closing = loop && i == n - 1;
            Dashes(a.X, a.Z, b.X, b.Z, closing && faintClose ? new Color(color, color.A * 0.45f) : color);
        }
        if (flags)
            for (int i = 0; i < n; i++)
                Flag(pts[i].X, pts[i].Z, color);
    }

    /// <summary>A flag on the ground.</summary>
    public void Flag(double x, double z, Color color)
    {
        if (_view == null) return;
        Node3D f;
        if (_flagUsed < _flags.Count) f = _flags[_flagUsed];
        else
        {
            f = BuildFlag(color);
            AddChild(f);
            _flags.Add(f);
        }
        _flagUsed++;
        var cloth = f.GetNode<MeshInstance3D>("Cloth");
        cloth.MaterialOverride = Mat(new Color(color, 1f));
        f.Position = At(x, z, 0f);
        f.Visible = true;
    }

    /// <summary>A small disc on the ground (the mouse while placing).</summary>
    public void Point(double x, double z, Color color)
    {
        if (_view == null) return;
        MeshInstance3D p;
        if (_pointUsed < _points.Count) p = _points[_pointUsed];
        else
        {
            _pointMesh ??= new CylinderMesh { TopRadius = 0.32f, BottomRadius = 0.32f, Height = 0.04f, RadialSegments = 16, Rings = 1 };
            p = new MeshInstance3D { Mesh = _pointMesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            AddChild(p);
            _points.Add(p);
        }
        _pointUsed++;
        p.MaterialOverride = Mat(color);
        p.Position = At(x, z, Lift);
        p.Visible = true;
    }

    void Dashes(double ax, double az, double bx, double bz, Color color)
    {
        double dx = bx - ax, dz = bz - az, len = Math.Sqrt(dx * dx + dz * dz);
        if (len < 0.05) return;
        double ux = dx / len, uz = dz / len;
        float yaw = Mathf.Atan2((float)dx, (float)dz);
        var mat = Mat(color);
        for (double s = 0.3; s < len - 0.2 && _dashUsed < MaxDashes; s += DashLength + DashGap)
        {
            double mid = Math.Min(s + DashLength * 0.5, len);
            MeshInstance3D d;
            if (_dashUsed < _dashes.Count) d = _dashes[_dashUsed];
            else
            {
                _dashMesh ??= new BoxMesh { Size = new Vector3(0.12f, 0.04f, DashLength) };
                d = new MeshInstance3D { Mesh = _dashMesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
                AddChild(d);
                _dashes.Add(d);
            }
            _dashUsed++;
            d.MaterialOverride = mat;
            d.Position = At(ax + ux * mid, az + uz * mid, Lift);
            d.Rotation = new Vector3(0f, yaw, 0f);
            d.Visible = true;
        }
    }

    Vector3 At(double x, double z, float up)
    {
        float ground = Mathf.Max(TileBuilder.SurfaceHeight(_view.Generator, x, z), 0f);
        return new Vector3((float)(x - _view.OriginX), ground + up, (float)(z - _view.OriginZ));
    }

    StandardMaterial3D Mat(Color c)
    {
        if (_mats.TryGetValue(c, out var m)) return m;
        m = new StandardMaterial3D
        {
            AlbedoColor = c,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = c.A < 0.99f ? BaseMaterial3D.TransparencyEnum.Alpha : BaseMaterial3D.TransparencyEnum.Disabled,
            NoDepthTest = false,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
        _mats[c] = m;
        return m;
    }

    Node3D BuildFlag(Color color)
    {
        var root = new Node3D { Name = "Flag" };
        var wood = new StandardMaterial3D { AlbedoColor = new Color(0.42f, 0.28f, 0.16f), Roughness = 0.9f };
        root.AddChild(new MeshInstance3D
        {
            Name = "Pole",
            Mesh = new CylinderMesh { TopRadius = 0.035f, BottomRadius = 0.045f, Height = 1.7f, RadialSegments = 6, Rings = 1, Material = wood },
            Position = new Vector3(0f, 0.85f, 0f),
        });
        root.AddChild(new MeshInstance3D
        {
            Name = "Base",
            Mesh = new CylinderMesh { TopRadius = 0.16f, BottomRadius = 0.22f, Height = 0.1f, RadialSegments = 8, Rings = 1, Material = wood },
            Position = new Vector3(0f, 0.05f, 0f),
        });
        root.AddChild(new MeshInstance3D
        {
            Name = "Cloth",
            Mesh = new BoxMesh { Size = new Vector3(0.62f, 0.4f, 0.03f) },
            Position = new Vector3(0.33f, 1.45f, 0f),
            MaterialOverride = Mat(new Color(color, 1f)),
        });
        return root;
    }
}
