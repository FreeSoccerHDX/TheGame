using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using static Gnomeworks.World.SkinShape;

namespace Gnomeworks.World;

/// <summary>
/// 0.52: the shapes of the hero's crossbow and bow, their bolt and arrow, the quiver and a fist for first person: smooth solids like the
/// gnome himself (SkinShapes.cs), built once and shared by all figures. A mesh has at most two surfaces, "matt" (wood, leather, cord,
/// feathers) and "metal"; the colours are in the vertices. The limbs have the blend shape "drawn", so they really bend.
/// Weapons point along −Z with their top at +Y; the origin lies in the left fist.
/// </summary>
public static class WeaponMeshes52
{
    public static readonly Color Wood = new("8E5B31"), WoodLight = new("B98148"), WoodDark = new("5C3820"), Leather = new("6B3F24"), CordColor = new("D9C79C"),
        CordDark = new("4A3523"), Steel = new("6E7884"), SteelLight = new("A9B3BD"), Brass = new("E0A93C"), StringColor = new("F1E8CF"), Red = new("C23A2B"), White = new("F3EEDF"), Shaft = new("D6AE72");

    /// <summary>Solids with a colour each, collected into one mesh.</summary>
    sealed class Sketch
    {
        readonly List<(SkinShape Shape, SkinShape Drawn, Color Color, bool Metal)> _parts = new();

        public void Matt(Color c, params SkinShape[] shapes) => _parts.AddRange(shapes.Select(s => (s, (SkinShape)null, c, false)));
        public void Metal(Color c, params SkinShape[] shapes) => _parts.AddRange(shapes.Select(s => (s, (SkinShape)null, c, true)));
        /// <summary>A solid that changes its shape when the string is drawn; both shapes come from the same call.</summary>
        public void Bends(Color c, bool metal, Func<float, SkinShape> shape) => _parts.Add((shape(0f), shape(1f), c, metal));

        public ArrayMesh Build()
        {
            var mesh = new ArrayMesh();
            bool bends = _parts.Any(p => p.Drawn != null);
            if (bends)
            {
                mesh.AddBlendShape("drawn");
                mesh.BlendShapeMode = Mesh.BlendShapeMode.Normalized;
            }
            foreach (var group in _parts.GroupBy(p => p.Metal).OrderBy(g => g.Key))
            {
                var (pos, nor, idx, col) = (new List<Vector3>(), new List<Vector3>(), new List<int>(), new List<Color>());
                var (pos1, nor1) = (new List<Vector3>(), new List<Vector3>());
                foreach (var (shape, drawn, color, _) in group)
                {
                    if (drawn == null)
                    {
                        int from = pos.Count;
                        SkinMesh.Shade(shape, Vector3.Zero, pos, nor, idx);
                        for (int i = from; i < pos.Count; i++)
                        {
                            col.Add(color);
                            pos1.Add(pos[i]);
                            nor1.Add(nor[i]);
                        }
                        continue;
                    }
                    // Smooth all over, so both shapes have the same vertices.
                    int at = pos.Count;
                    pos.AddRange(shape.V);
                    pos1.AddRange(drawn.V);
                    nor.AddRange(Normals(shape));
                    nor1.AddRange(Normals(drawn));
                    for (int i = 0; i < shape.V.Length; i++) col.Add(color);
                    for (int i = 0; i < shape.T.Length; i += 3) idx.AddRange(new[] { at + shape.T[i], at + shape.T[i + 2], at + shape.T[i + 1] });
                }
                var arrays = new Godot.Collections.Array();
                arrays.Resize((int)Mesh.ArrayType.Max);
                arrays[(int)Mesh.ArrayType.Vertex] = pos.ToArray();
                arrays[(int)Mesh.ArrayType.Normal] = nor.ToArray();
                arrays[(int)Mesh.ArrayType.Color] = col.ToArray();
                arrays[(int)Mesh.ArrayType.Index] = idx.ToArray();
                Godot.Collections.Array<Godot.Collections.Array> blend = null;
                if (bends)
                {
                    var shapes = new Godot.Collections.Array();
                    shapes.Resize((int)Mesh.ArrayType.Max);
                    shapes[(int)Mesh.ArrayType.Vertex] = pos1.ToArray();
                    shapes[(int)Mesh.ArrayType.Normal] = nor1.ToArray();
                    blend = new() { shapes };
                }
                mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, blend);
                mesh.SurfaceSetName(mesh.GetSurfaceCount() - 1, group.Key ? "metal" : "matt");
            }
            return mesh;
        }

        static Vector3[] Normals(SkinShape s)
        {
            var n = new Vector3[s.V.Length];
            for (int i = 0; i < s.T.Length; i += 3)
            {
                Vector3 a = s.V[s.T[i]], f = (s.V[s.T[i + 1]] - a).Cross(s.V[s.T[i + 2]] - a);
                for (int k = 0; k < 3; k++) n[s.T[i + k]] += f;
            }
            for (int i = 0; i < n.Length; i++) n[i] = n[i].LengthSquared() < 1e-16f ? Vector3.Up : n[i].Normalized();
            return n;
        }
    }

    static ArrayMesh _crossbow, _crossbowLimbs, _bow, _arrow, _bolt, _flyingArrow, _flyingBolt, _quiver, _string, _claw, _fist;
    static StandardMaterial3D[] _plain;

    public static ArrayMesh Crossbow => _crossbow ??= CrossbowStock();
    public static ArrayMesh CrossbowLimbs => _crossbowLimbs ??= Prod();
    public static ArrayMesh Bow => _bow ??= BowStave();
    /// <summary>An arrow or a bolt: nock at the origin, pointing to −Z.</summary>
    public static ArrayMesh Arrow => _arrow ??= Missile(BowModel.ArrowLength, 0.0085f, 0.019f, 0.062f, 0.027f, 0.1f);
    public static ArrayMesh Bolt => _bolt ??= Missile(CrossbowModel.BoltLength, 0.0105f, 0.021f, 0.06f, 0.027f, 0.085f);
    /// <summary>In flight (drawn larger): a slim, long head, so it does not look like a ball when it comes towards the camera.</summary>
    public static ArrayMesh FlyingArrow => _flyingArrow ??= Missile(BowModel.ArrowLength, 0.0085f, 0.0145f, 0.085f, 0.03f, 0.12f);
    public static ArrayMesh FlyingBolt => _flyingBolt ??= Missile(CrossbowModel.BoltLength, 0.0095f, 0.0145f, 0.085f, 0.028f, 0.095f);
    public static ArrayMesh Quiver => _quiver ??= QuiverShape();
    /// <summary>A piece of string along +Y, 1 m long (scaled to its length).</summary>
    public static ArrayMesh String => _string ??= Of(s => s.Matt(StringColor, Lathe(0f, 0f, 6, null, (0.0055f, 0f), (0.0055f, 1f))));
    /// <summary>Wooden handle (along X at the origin) with its cord down to a steel hook at −Y·<see cref="CrossbowModel.RopeLength"/>.</summary>
    public static ArrayMesh Claw => _claw ??= Of(s =>
    {
        const float l = CrossbowModel.RopeLength;
        s.Matt(WoodLight, Tube(new Vector4(-0.062f, 0f, 0f, 0.011f), new Vector4(-0.05f, 0f, 0f, 0.0165f), new Vector4(0f, 0f, 0f, 0.0145f), new Vector4(0.05f, 0f, 0f, 0.0165f), new Vector4(0.062f, 0f, 0f, 0.011f)));
        s.Matt(CordColor, Lathe(0f, 0f, 8, null, (0.0075f, -l + 0.03f), (0.0075f, 0f)), Ball(0f, 0f, 0f, 0.02f));
        s.Metal(SteelLight, Tube(new Vector4(0f, -l + 0.045f, 0f, 0.0085f), new Vector4(0f, -l + 0.008f, 0.012f, 0.0085f), new Vector4(0f, -l - 0.012f, 0f, 0.0085f), new Vector4(0f, -l + 0.004f, -0.013f, 0.006f)));
    });
    /// <summary>A gnome's fist round a bar along Y at the origin; the back of the hand points to +X (white: the material gives the colour).</summary>
    public static ArrayMesh Fist => _fist ??= Of(s =>
    {
        s.Matt(Colors.White, Ball(0.036f, 0f, 0.004f, 0.036f, 0.058f, 0.05f, 16, 10));
        for (int k = 0; k < 4; k++)
        {
            float y = (k - 1.5f) * 0.027f;
            s.Matt(Colors.White, Tube(Vector3.Up, 1f, 10, 3, Arc(0.4f, y, 0.034f, 0.014f), Arc(1.2f, y, 0.034f, 0.0175f), Arc(2.1f, y, 0.034f, 0.0175f), Arc(3.0f, y, 0.034f, 0.0165f), Arc(3.6f, y, 0.034f, 0.011f)));
        }
        s.Matt(Colors.White, Tube(Vector3.Up, 1f, 10, 3, Arc(-0.5f, 0.026f, 0.036f, 0.017f), Arc(-1.2f, 0.036f, 0.037f, 0.02f), Arc(-2f, 0.046f, 0.037f, 0.019f), Arc(-2.6f, 0.054f, 0.036f, 0.012f)));
        static Vector4 Arc(float a, float y, float r, float w) => new(Mathf.Cos(a) * r, y, Mathf.Sin(a) * r, w);
    });

    static ArrayMesh Of(Action<Sketch> draw)
    {
        var s = new Sketch();
        draw(s);
        return s.Build();
    }

    /// <summary>The two materials of a weapon (matt, metal); <paramref name="finish"/> adds a figure's own passes.</summary>
    public static StandardMaterial3D[] Materials(Func<StandardMaterial3D, StandardMaterial3D> finish = null)
    {
        StandardMaterial3D[] Make() => new[]
        {
            new StandardMaterial3D { ResourceName = "weapon_matt", VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, Roughness = 0.78f },
            new StandardMaterial3D { ResourceName = "weapon_metal", VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, Roughness = 0.36f, Metallic = 0.5f },
        };
        if (finish == null) return _plain ??= Make();
        return Make().Select(finish).ToArray();
    }

    /// <summary>An instance of one of the meshes with the two materials.</summary>
    public static MeshInstance3D ShapePart(string name, ArrayMesh mesh, StandardMaterial3D[] materials)
    {
        var m = new MeshInstance3D { Name = name, Mesh = mesh };
        for (int i = 0; i < mesh.GetSurfaceCount(); i++) m.SetSurfaceOverrideMaterial(i, materials[mesh.SurfaceGetName(i) == "metal" ? 1 : 0]);
        return m;
    }

    // ---------------------------------------------------------------- crossbow

    /// <summary>One slice of the stock: rounded box (half width, half height) at z.</summary>
    static Vector3[] Slice(float z, float y, float w, float h, float power = 0.62f, int n = 20)
    {
        static float P(float q, float e) => Mathf.Sign(q) * Mathf.Pow(Mathf.Abs(q), e);
        return Enumerable.Range(0, n).Select(i =>
        {
            float a = Mathf.Tau * (i + 0.5f) / n;
            return new Vector3(w * 1.12f * P(Mathf.Cos(a), power), y + h * P(Mathf.Sin(a), power), z);
        }).ToArray();
    }

    /// <summary>Slices with smooth lengthways curves between the given ones (z, middle y, half width, half height).</summary>
    static SkinShape Loft(params (float Z, float Y, float W, float H)[] rows)
    {
        var rings = new List<Vector3[]> { Slice(rows[0].Z, rows[0].Y, rows[0].W * 0.02f, rows[0].H * 0.02f) };
        for (int i = 0; i < rows.Length - 1; i++)
            for (int k = 0; k < 4; k++)
            {
                float t = k / 4f;
                var (a, b, c, d) = (rows[Math.Max(i - 1, 0)], rows[i], rows[i + 1], rows[Math.Min(i + 2, rows.Length - 1)]);
                float C(float p, float q, float r, float s) => 0.5f * (2f * q + (r - p) * t + (2f * p - 5f * q + 4f * r - s) * t * t + (3f * q - p - 3f * r + s) * t * t * t);
                rings.Add(Slice(Mathf.Lerp(b.Z, c.Z, t), C(a.Y, b.Y, c.Y, d.Y), C(a.W, b.W, c.W, d.W), C(a.H, b.H, c.H, d.H)));
            }
        var e = rows[^1];
        rings.Add(Slice(e.Z, e.Y, e.W, e.H));
        rings.Add(Slice(e.Z, e.Y, e.W * 0.02f, e.H * 0.02f));
        return Rings(rings);
    }

    static ArrayMesh CrossbowStock() => Of(s =>
    {
        // Stock: round nose, waist for the left hand, deep lock, slim wrist for the right hand, shaped butt.
        s.Matt(Wood, Loft((-0.168f, 0.012f, 0.02f, 0.02f), (-0.155f, 0.012f, 0.031f, 0.03f), (-0.1f, 0.01f, 0.034f, 0.033f), (-0.03f, 0.011f, 0.029f, 0.032f), (0.03f, 0.01f, 0.029f, 0.033f), (0.09f, 0.004f, 0.036f, 0.039f),
            (0.15f, 0.001f, 0.038f, 0.042f), (0.2f, 0.002f, 0.032f, 0.036f), (0.25f, -0.006f, 0.027f, 0.028f), (0.3f, -0.016f, 0.029f, 0.034f), (0.36f, -0.026f, 0.034f, 0.05f), (0.415f, -0.03f, 0.036f, 0.06f), (0.43f, -0.03f, 0.034f, 0.058f)));
        s.Matt(WoodDark, Loft((-0.16f, 0.043f, 0.012f, 0.004f), (-0.15f, 0.043f, 0.0155f, 0.007f), (0.05f, 0.043f, 0.0155f, 0.007f), (0.125f, 0.043f, 0.0155f, 0.007f), (0.135f, 0.043f, 0.012f, 0.004f)));
        s.Metal(Brass, Loft((0.424f, -0.03f, 0.031f, 0.055f), (0.43f, -0.03f, 0.037f, 0.062f), (0.444f, -0.03f, 0.037f, 0.062f), (0.452f, -0.03f, 0.03f, 0.054f)));
        s.Metal(Brass, Loft((0.212f, 0.0f, 0.03f, 0.034f), (0.215f, 0.0f, 0.034f, 0.038f), (0.229f, -0.002f, 0.033f, 0.036f), (0.232f, -0.002f, 0.029f, 0.032f)));
        foreach (float side in new[] { -1f, 1f })
            s.Metal(Brass, Ball(side * 0.037f, 0.008f, CrossbowModel.NutZ + 0.017f, 0.007f, 0.018f, 0.018f, 12, 7));
        // Nut in the track, the tickler below it.
        s.Metal(SteelLight, Ball(0f, 0.047f, CrossbowModel.NutZ + 0.018f, 0.017f, 0.02f, 0.02f, 12, 8));
        s.Metal(Steel, Tube(new Vector4(0f, -0.02f, 0.12f, 0.01f), new Vector4(0f, -0.055f, 0.135f, 0.0095f), new Vector4(0f, -0.075f, 0.18f, 0.009f), new Vector4(0f, -0.068f, 0.235f, 0.009f), new Vector4(0f, -0.075f, 0.262f, 0.006f)));
        // The bow is lashed to the nose with cord: crossed over the top, rings behind it.
        foreach (float side in new[] { -1f, 1f })
        {
            s.Matt(CordColor, Tube(Vector3.Up, 1f, 8, 3, new Vector4(side * 0.036f, -0.018f, -0.095f, 0.0085f), new Vector4(side * 0.043f, 0.03f, -0.1f, 0.0085f), new Vector4(side * 0.026f, 0.061f, -0.125f, 0.0085f), new Vector4(-side * 0.02f, 0.063f, -0.155f, 0.0085f), new Vector4(-side * 0.036f, 0.03f, -0.174f, 0.0085f), new Vector4(-side * 0.026f, -0.012f, -0.165f, 0.0085f)));
            s.Matt(CordDark, Loft((-0.094f + side * 0.009f, 0.01f, 0.033f, 0.032f), (-0.0925f + side * 0.009f, 0.01f, 0.041f, 0.041f), (-0.0855f + side * 0.009f, 0.01f, 0.041f, 0.041f), (-0.084f + side * 0.009f, 0.01f, 0.033f, 0.032f)));
        }
        // Foot stirrup: a strong round loop.
        const float r = 0.0145f;
        s.Metal(Steel, Tube(Vector3.Up, 1f, 10, 4, new Vector4(-0.024f, 0.004f, -0.13f, r), new Vector4(-0.045f, 0.004f, -0.168f, r), new Vector4(-0.092f, 0.004f, -0.2f, r), new Vector4(-0.108f, 0.004f, -0.248f, r), new Vector4(-0.08f, 0.004f, -0.287f, r),
            new Vector4(0f, 0.004f, -CrossbowModel.StirrupZ, r * 1.15f), new Vector4(0.08f, 0.004f, -0.287f, r), new Vector4(0.108f, 0.004f, -0.248f, r), new Vector4(0.092f, 0.004f, -0.2f, r), new Vector4(0.045f, 0.004f, -0.168f, r), new Vector4(0.024f, 0.004f, -0.13f, r)));
    });

    /// <summary>The thick steel bow of the crossbow, curved back; drawn its tips come in and back.</summary>
    static ArrayMesh Prod() => Of(s =>
    {
        SkinShape Limbs(float drawn, float from, float grow, float to = 1f)
        {
            var tip = CrossbowModel.Tip(drawn, 1f);
            var rows = new Vector4[13];
            for (int i = 0; i < rows.Length; i++)
            {
                float u = Mathf.Lerp(from, to, i / 12f), a = Mathf.Abs(u), k = a * a;
                float x = Mathf.Sign(u) * tip.X * (a + 0.12f * a * (1f - a));
                rows[i] = new Vector4(x, Mathf.Lerp(0.03f, tip.Y, k), Mathf.Lerp(CrossbowModel.ProdZ, tip.Z - 0.006f, k), Mathf.Lerp(0.0345f, 0.0165f, Mathf.Pow(a, 0.8f)) + grow);
            }
            return Tube(Vector3.Back, 0.66f, 12, 2, rows);
        }
        s.Bends(Steel, true, d => Limbs(d, -1f, 0f));
        // Leather sleeves on the limbs, brass tips with the string's loop.
        foreach (float side in new[] { -1f, 1f })
        {
            s.Bends(Leather, false, d => Limbs(d, side * 0.17f, 0.0035f, side * 0.4f));
            s.Bends(Brass, true, d => Limbs(d, side * 0.9f, 0.0045f, side * 1.03f));
        }
    });

    // ---------------------------------------------------------------- bow

    static ArrayMesh BowStave() => Of(s =>
    {
        foreach (float side in new[] { -1f, 1f })
        {
            SkinShape Limb(float drawn, int from, int to, float grow)
            {
                var rows = new List<Vector4>();
                for (int i = from; i <= to; i++)
                {
                    var p = BowModel.LimbAt(i / 14f, drawn);
                    float u = i / 14f, w = u < 0.8f ? Mathf.Lerp(0.0245f, 0.0165f, u / 0.8f) : Mathf.Lerp(0.0165f, 0.0095f, (u - 0.8f) / 0.2f);
                    rows.Add(new Vector4(0f, side * p.Y, p.Z, w + grow));
                }
                return Tube(Vector3.Right, 1f, 12, 2, rows.ToArray()).Map(p => p with { X = p.X * 1.3f });
            }
            s.Bends(Wood, false, d => Limb(d, 0, 14, 0f));
            s.Bends(CordColor, false, d => Limb(d, 3, 4, 0.004f));
            s.Bends(Red, false, d => Limb(d, 8, 9, 0.003f));
            s.Bends(Brass, true, d => Limb(d, 12, 13, 0.0035f));
            s.Matt(WoodDark, Ball(0f, side * 0.062f, 0f, 0.03f, 0.018f, 0.031f));
        }
        s.Matt(Leather, Lathe(0f, 0f, 14, null, (0.024f, -0.058f), (0.0275f, -0.045f), (0.026f, -0.02f), (0.0285f, 0f), (0.026f, 0.02f), (0.0275f, 0.045f), (0.024f, 0.058f)));
    });

    // ---------------------------------------------------------------- arrow, bolt, quiver

    static ArrayMesh Missile(float length, float shaft, float head, float headLength, float vane, float vaneLength) => Of(s =>
    {
        SkinShape Along(params (float R, float Z)[] profile) => Lathe(0f, 0f, 10, null, profile).Map(p => new Vector3(p.X, -p.Z, -p.Y));
        s.Matt(Shaft, Along((shaft * 0.8f, -0.006f), (shaft * 1.25f, 0f), (shaft * 1.1f, 0.012f), (shaft, 0.03f), (shaft, length - headLength * 0.8f)));
        s.Metal(SteelLight, Along((shaft * 1.05f, length - headLength * 1.15f), (shaft * 1.3f, length - headLength), (head * 0.72f, length - headLength * 0.86f), (head, length - headLength * 0.7f), (head * 0.6f, length - headLength * 0.32f), (0.0006f, length)));
        for (int i = 0; i < 3; i++)
        {
            float a = Mathf.Pi / 2f + i * Mathf.Tau / 3f;
            var outward = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
            var feather = new Vector2[] { new(0.012f, 0f), new(0.012f, vane * 0.8f), new(0.024f, vane), new(0.05f, vane * 0.86f), new(vaneLength, shaft * 0.9f), new(vaneLength, 0f) };
            s.Matt(i == 0 ? Red : White, Plate(feather, 0.0055f, Vector3.Zero, Vector3.Forward, outward));
        }
        s.Matt(Red, Along((shaft * 1.05f, vaneLength + 0.008f), (shaft * 1.3f, vaneLength + 0.012f), (shaft * 1.3f, vaneLength + 0.022f), (shaft * 1.05f, vaneLength + 0.026f)));
    });

    /// <summary>Belt quiver: its mouth at the origin, hanging down along −Y, the back towards +Z.</summary>
    static ArrayMesh QuiverShape() => Of(s =>
    {
        SkinShape Body(params (float R, float Y)[] p) => Lathe(0f, 0f, 16, null, p).Map(q => q with { Z = q.Z * 0.8f });
        s.Matt(Leather, Body((0.028f, -0.235f), (0.038f, -0.225f), (0.045f, -0.12f), (0.052f, -0.012f), (0.05f, 0f), (0.043f, -0.004f), (0.04f, -0.03f)));
        s.Matt(WoodDark, Body((0.036f, -0.2f), (0.0445f, -0.195f), (0.0465f, -0.165f), (0.039f, -0.16f)));
        s.Metal(Brass, Body((0.05f, -0.03f), (0.0545f, -0.027f), (0.0555f, -0.006f), (0.051f, -0.003f)), Ball(0f, -0.09f, -0.037f, 0.012f));
        s.Matt(Leather, Box(0f, -0.07f, 0.045f, 0.05f, 0.05f, 0.045f));
        for (int i = 0; i < 5; i++)
        {
            float a = i * Mathf.Tau / 5f + 0.3f, r = i == 4 ? 0.004f : 0.024f;
            var foot = new Vector3(Mathf.Cos(a) * r * 0.8f, -0.05f, Mathf.Sin(a) * r * 0.6f);
            var up = new Vector3(Mathf.Cos(a) * 0.1f, 1f, Mathf.Sin(a) * 0.08f).Normalized();
            float top = 0.115f + 0.012f * (i % 3);
            var end = foot + up * (top + 0.05f);
            s.Matt(Shaft, Tube(new Vector4(foot.X, foot.Y, foot.Z, 0.0065f), new Vector4(end.X, end.Y, end.Z, 0.0065f)));
            var side = up.Cross(new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a))).Normalized();
            foreach (var across in new[] { side, side.Cross(up) })
                s.Matt(i % 2 == 0 ? Red : White, Plate(new Vector2[] { new(-0.004f, 0f), new(-0.018f, 0.012f), new(-0.02f, 0.055f), new(-0.014f, 0.066f), new(0.014f, 0.066f), new(0.02f, 0.055f), new(0.018f, 0.012f), new(0.004f, 0f) }, 0.005f, end - up * 0.075f, across, up));
        }
    });
}
