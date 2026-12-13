using System;
using System.Collections.Generic;
using Godot;
using ModularSandbox.Core;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.World;

/// <summary>
/// 0.40 (playtest: "I don't know which attack the troll is charging"): the warning area of one special attack of a cave
/// boss. Shape and size are exactly those of the hit (BossSlamEvent, BossAttackRules.InArea), laid onto the uneven
/// floor; it fills up until the impact. Slam: orange circle with rings; club sweep: yellow sector with rays. Plays the
/// attack's own wind-up and impact sounds. Child of <see cref="CaveView"/>.
/// </summary>
public partial class BossTelegraph : MeshInstance3D
{
    /// <summary>How long the area flashes after the impact (s).</summary>
    const float FlashSeconds = 0.3f;

    BossSlamEvent _event;
    ShaderMaterial _mat;
    float _time, _floor;
    bool _landed;

    public long Unit => _event.Unit;
    public BossAttack Kind => BossAttackRules.KindOf(_event.Kind);
    /// <summary>The event it shows.</summary>
    public BossSlamEvent Event => _event;
    /// <summary>Share of the wind-up that has passed (1 = impact).</summary>
    public float Progress => Mathf.Clamp(_time / Mathf.Max(0.05f, _event.Seconds), 0f, 1f);
    /// <summary>The impact happened (the area only flashes).</summary>
    public bool Landed => _landed;
    public bool Done => _time > _event.Seconds + FlashSeconds;
    /// <summary>Colour of the area, the name and the bar on the HUD.</summary>
    public static Color ColorOf(BossAttack a) => a == BossAttack.Sweep ? new Color(1f, 0.82f, 0.16f) : new Color(1f, 0.36f, 0.12f);

    /// <param name="height">Height of the floor at a world position.</param>
    public static BossTelegraph For(BossSlamEvent e, Func<double, double, float> height)
    {
        var t = new BossTelegraph { Name = "BossTelegraph", _event = e, CastShadow = ShadowCastingSetting.Off };
        t._floor = height(e.X, e.Z);
        t._mat = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/boss_telegraph.gdshader"), RenderPriority = 2 };
        t._mat.SetShaderParameter("tint", ColorOf(t.Kind));
        t._mat.SetShaderParameter("radius", e.Radius);
        t._mat.SetShaderParameter("arc", Mathf.DegToRad(Mathf.Min(360f, e.Arc)));
        t.Mesh = Build(e, height);
        t.MaterialOverride = t._mat;
        return t;
    }

    /// <summary>A fan of the hit area around the origin (the place of the attack at height 0), its points on the floor.</summary>
    static ArrayMesh Build(BossSlamEvent e, Func<double, double, float> height)
    {
        const int rings = 9;
        float arc = Mathf.DegToRad(Mathf.Min(360f, e.Arc));
        int cuts = Mathf.Max(8, Mathf.CeilToInt(arc / Mathf.DegToRad(6f)));
        var verts = new List<Vector3>();
        var uvs = new List<Vector2>();
        var index = new List<int>();
        for (int r = 0; r <= rings; r++)
            for (int c = 0; c <= cuts; c++)
            {
                float u = r / (float)rings, v = c / (float)cuts, a = e.Facing + (v - 0.5f) * arc;
                float dx = -Mathf.Sin(a) * u * e.Radius, dz = -Mathf.Cos(a) * u * e.Radius;
                verts.Add(new Vector3(dx, height(e.X + dx, e.Z + dz) + 0.07f, dz));
                uvs.Add(new Vector2(u, v));
                if (r == rings || c == cuts) continue;
                int i = r * (cuts + 1) + c, n = i + cuts + 1;
                index.AddRange(new[] { i, n, i + 1, i + 1, n, n + 1 });
            }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Godot.Mesh.ArrayType.Max);
        arrays[(int)Godot.Mesh.ArrayType.Vertex] = verts.ToArray();
        arrays[(int)Godot.Mesh.ArrayType.TexUV] = uvs.ToArray();
        arrays[(int)Godot.Mesh.ArrayType.Index] = index.ToArray();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Godot.Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }

    Vector3 Centre => GlobalPosition + new Vector3(0f, _floor + 1f, 0f);

    /// <summary>Wind-up sound (once, when it is in the tree and in its place).</summary>
    public void Begin() => AudioManager.PlayAt(Kind == BossAttack.Sweep ? Sfx.TrollSweepWindup : Sfx.TrollSlamWindup, Centre);

    /// <summary>One frame: fill, impact sound and shake, flash.</summary>
    public void Advance(float dt, CameraRig rig)
    {
        _time += dt;
        _mat.SetShaderParameter("progress", Progress);
        if (!_landed && _time >= _event.Seconds)
        {
            _landed = true;
            bool sweep = Kind == BossAttack.Sweep;
            AudioManager.PlayAt(sweep ? Sfx.TrollSweepHit : Sfx.TrollSlamHit, Centre);
            rig?.Shake(Centre, sweep ? 0.02f : 0.09f, 16f);
        }
        if (_landed) _mat.SetShaderParameter("flash", Mathf.Clamp(1f - (_time - _event.Seconds) / FlashSeconds, 0.001f, 1f));
    }
}
