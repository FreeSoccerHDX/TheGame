using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.World;

// 0.46 late military to see: the ball of a Kanonenturm (ArrowEvent of such a tower: the barrel turns to the aim point, the
// ball lands with the authority's damage), the flash of a Teslaturm (TeslaFlashEvent) and its glowing coil, the darts of the drones.
public partial class BuildingView
{
    sealed class LateShot
    {
        public Node3D Node;
        public Vector3 From, To;
        public float T, Duration, Arc;
        public bool Ball;
    }

    readonly List<LateShot> _lateShots = new();
    static StandardMaterial3D _ballMat46, _flashMat46, _dartMat46, _dartMatBandit46;
    float _coilTimer;

    /// <summary>Balls, flashes and drone darts seen, and balls that landed (tests).</summary>
    public int BallsSeen { get; private set; }
    public int BallsLandedSeen { get; private set; }
    public int FlashesSeen { get; private set; }
    public int FlashTargetsSeen { get; private set; }
    public int DartsSeen { get; private set; }

    /// <summary>How high a unit flies over the ground (m; 0 = it walks).</summary>
    float HoverOf(long unit) =>
        !FlightRules.Flies(_view.Session?.Units?.Get(unit)) ? 0f : _view.Units?.EnemyModelOf(unit) is CombatDroneModel d ? d.Altitude : FlightRules.Hover;

    /// <summary>The same for tests and other views.</summary>
    public float AltitudeOf(long unit) => HoverOf(unit);

    /// <summary>The coil of this Teslaturm shines (tests).</summary>
    public bool CoilGlows(long id) => _nodes.TryGetValue(id, out var e) && e.Node.FindChild(DefenseModels.CoilName, true, false) is Node3D coil
        && coil.GetChildren().OfType<MeshInstance3D>().Any(m => m.MaterialOverride == DefenseModels.CoilOn46);

    static StandardMaterial3D Glow46(ref StandardMaterial3D m, Color c) => m ??= new StandardMaterial3D
    {
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = c, CullMode = BaseMaterial3D.CullModeEnum.Disabled,
    };

    /// <summary>The shot of a Kanonenturm; false = another tower (an arrow).</summary>
    bool ShootBall(ArrowEvent a)
    {
        if (!_nodes.TryGetValue(a.Tower, out var tower) || !LateTowerRules.IsCannon(BuildingDatabase.Get(tower.Building.Def))) return false;
        BallsSeen++;
        var f = tower.Building.GetFootprint();
        double dx = a.ToX - f.CenterX, dz = a.ToZ - f.CenterZ, d = System.Math.Sqrt(dx * dx + dz * dz);
        if (tower.Node.FindChild(DefenseModels.TurretName, true, false) is Node3D turret && turret.IsInsideTree())
            turret.GlobalRotation = new Vector3(0f, Mathf.Atan2(-(float)dx, -(float)dz), 0f);
        var flat = d > 0.1 ? new Vector3((float)(dx / d), 0f, (float)(dz / d)) : Vector3.Forward;
        Vector3 from = tower.Node.Position + new Vector3(0f, DefenseModels.CannonHeight, 0f) + flat * 1.2f, to = OnGround(a.ToX, a.ToZ, 0.3f + HoverOf(a.Target));
        _ballMat46 ??= new StandardMaterial3D { AlbedoColor = new Color(0.1f, 0.1f, 0.12f), Roughness = 0.5f };
        var node = new MeshInstance3D { Name = "Ball", Mesh = new SphereMesh { Radius = 0.15f, Height = 0.3f, RadialSegments = 10, Rings = 5 }, MaterialOverride = _ballMat46, Position = from };
        AddChild(node);
        _lateShots.Add(new LateShot { Node = node, From = from, To = to, Duration = (float)LateTowerRules.FlightSeconds(d), Arc = 0.4f + (float)d * 0.05f, Ball = true });
        SiteDust.Puff(_view, from);
        SiteDust.Puff(_view, from + flat * 0.5f);
        AudioManager.PlayAt(Sfx.TrollSlamHit, from, 0f);
        return true;
    }

    /// <summary>A drone's shot: a short glowing dart; false = no drone.</summary>
    bool ShootDart(long unit, Vector3 from, Vector3 to)
    {
        var u = _view.Session?.Units?.Get(unit);
        if (!FlightRules.Flies(u)) return false;
        DartsSeen++;
        var mat = CombatRules.IsHostile(u) ? Glow46(ref _dartMatBandit46, new Color(1f, 0.55f, 0.25f)) : Glow46(ref _dartMat46, new Color(0.5f, 0.9f, 1f));
        var node = new MeshInstance3D { Name = "Dart", Mesh = new BoxMesh { Size = new Vector3(0.07f, 0.07f, 0.7f) }, MaterialOverride = mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Position = from };
        AddChild(node);
        if (from.DistanceTo(to) > 0.2f && Mathf.Abs((to - from).Normalized().Y) < 0.99f) node.LookAt(node.GlobalPosition + (to - from), Vector3.Up);
        _lateShots.Add(new LateShot { Node = node, From = from, To = to, Duration = (float)ProjectileRules.FlightSeconds(new Vector2(to.X - from.X, to.Z - from.Z).Length()) });
        AudioManager.PlayAt(Sfx.ArrowShot, from, -2f);
        return true;
    }

    void ShowFlash(TeslaFlashEvent e)
    {
        if (!_nodes.TryGetValue(e.Tower, out var tower) || e.Units == null) return;
        FlashesSeen++;
        var at = tower.Node.Position + new Vector3(0f, DefenseModels.TeslaHeight, 0f);
        var points = new List<Vector3> { at };
        foreach (long id in e.Units)
            if (_view.Session?.Units?.Get(id) is { } u) points.Add(OnGround(u.X, u.Z, FlightRules.Flies(u) ? HoverOf(id) : 0.9f));
        FlashTargetsSeen += points.Count - 1;
        if (points.Count < 2) return;
        // Jagged ribbons from point to point, two crossed ones each so they show from every side.
        var mesh = new ImmediateMesh();
        mesh.SurfaceBegin(Mesh.PrimitiveType.Triangles);
        for (int i = 1; i < points.Count; i++)
        {
            Vector3 a = points[i - 1], b = points[i];
            int n = Mathf.Clamp((int)(a.DistanceTo(b) / 1.2f), 3, 14);
            float wide = 0.05f / i + 0.025f;
            var last = a;
            for (int k = 1; k <= n; k++)
            {
                var p = a.Lerp(b, (float)k / n);
                if (k < n) p += new Vector3(GD.Randf() - 0.5f, GD.Randf() - 0.5f, GD.Randf() - 0.5f) * 0.7f;
                foreach (var w in new[] { new Vector3(wide, 0f, wide), new Vector3(0f, wide, 0f) })
                    foreach (var v in new[] { last - w, last + w, p + w, last - w, p + w, p - w }) mesh.SurfaceAddVertex(v);
                last = p;
            }
        }
        mesh.SurfaceEnd();
        var node = new MeshInstance3D { Name = "Flash", Mesh = mesh, MaterialOverride = Glow46(ref _flashMat46, new Color(0.7f, 0.95f, 1f)), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        node.AddChild(new OmniLight3D { Position = points[1], LightColor = new Color(0.5f, 0.85f, 1f), LightEnergy = 2.5f, OmniRange = 7f });
        AddChild(node);
        _lateShots.Add(new LateShot { Node = node, Duration = 0.22f });
        AudioManager.PlayAt(Sfx.PortalArrive, at, -8f);
        AudioManager.PlayAt(Sfx.CombatHit, points[1], -2f);
    }

    void AnimateLate(float dt)
    {
        for (int i = _lateShots.Count - 1; i >= 0; i--)
        {
            var s = _lateShots[i];
            s.T += dt;
            float t = Mathf.Clamp(s.T / Mathf.Max(0.05f, s.Duration), 0f, 1f);
            if (s.From != s.To) s.Node.Position = s.From.Lerp(s.To, t) + new Vector3(0f, 4f * s.Arc * t * (1f - t), 0f);
            if (t < 1f) continue;
            if (s.Ball)
            {
                BallsLandedSeen++;
                SiteDust.Puff(_view, s.To);
                SiteDust.Puff(_view, s.To + new Vector3(0.6f, 0.1f, 0.2f));
                SiteDust.Puff(_view, s.To + new Vector3(-0.4f, 0.2f, -0.5f));
                AudioManager.PlayAt(Sfx.RockCrumble, s.To, 2f);
            }
            s.Node.QueueFree();
            _lateShots.RemoveAt(i);
        }
        _coilTimer -= dt;
        if (_coilTimer > 0f) return;
        _coilTimer = 0.3f;
        foreach (var (b, node) in _nodes.Values)
        {
            var def = BuildingDatabase.Get(b.Def);
            if (!LateTowerRules.IsTesla(def) || node.FindChild(DefenseModels.CoilName, true, false) is not Node3D coil) continue;
            var mat = PowerNeedRules.Powered(b, def) ? DefenseModels.CoilOn46 : DefenseModels.CoilOff46;
            foreach (var c in coil.GetChildren())
                if (c is MeshInstance3D mi) mi.MaterialOverride = mat;
        }
    }
}
