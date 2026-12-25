using System;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

/// <summary>
/// 0.52: the hero's crossbow, in his hands (CharacterModelCrossbow.cs) and in first person (FirstPersonHand49.cs). It points
/// along −Z, its origin lies in the left fist under the fore stock. The string runs from the limbs to the nock, which the crank on
/// the right side draws back to the nut; a bolt lies on the track when it is spanned.
/// </summary>
public sealed partial class CrossbowModel : Node3D
{
    const float TipX = 0.27f, TipZ = -0.11f, StringY = 0.083f, LooseZ = -0.1f, NutZ = 0.08f, CrankRadius = 0.055f;
    static readonly Vector3 CrankAt = new(0.05f, 0.045f, 0.15f);
    /// <summary>Where the right hand holds it: at the trigger, at the bolt's end.</summary>
    public static readonly Vector3 Trigger = new(0f, -0.005f, 0.2f), BoltEnd = new(0.03f, 0.09f, 0.125f);

    Node3D _left, _right, _bolt, _crank;
    float _drawn = 1f;

    /// <summary>How far the string is drawn (tests).</summary>
    public float Drawn => _drawn;
    /// <summary>A bolt lies on the track (tests).</summary>
    public bool HasBolt => _bolt?.Visible == true;
    /// <summary>The knob of the crank now, in the model's space.</summary>
    public Vector3 Knob => CrankAt + new Vector3(0.045f, 0f, 0f) + _crank.Basis * new Vector3(0f, CrankRadius, 0f);

    /// <summary>Builds the parts; <paramref name="part"/> adds a mesh with a colour (the figure's own materials).</summary>
    public static CrossbowModel Build(Action<Node3D, PrimitiveMesh, Color, Vector3, Vector3> part, Color wood, Color dark, Color steel, Color cord)
    {
        var m = new CrossbowModel { Name = "Crossbow" };
        void Box(Node3D on, Color c, Vector3 size, Vector3 at, Vector3 turn = default) => part(on, new BoxMesh { Size = size }, c, at, turn);
        void Rod(Node3D on, Color c, Vector3 a, Vector3 b, float r0, float r1)
        {
            var y = (b - a).Normalized();
            var x = y.Cross(Mathf.Abs(y.Z) > 0.9f ? Vector3.Up : Vector3.Back).Normalized();
            part(on, new CylinderMesh { BottomRadius = r0, TopRadius = r1, Height = a.DistanceTo(b) + 0.004f, RadialSegments = 6, Rings = 1 }, c, (a + b) * 0.5f, new Basis(x, y, x.Cross(y)).GetEuler());
        }
        // Stock: fore end, butt sloping down to the shoulder, track on top, trigger, binding of the bow and foot stirrup.
        Box(m, wood, new Vector3(0.05f, 0.06f, 0.5f), new Vector3(0f, 0.045f, 0.01f));
        Box(m, dark, new Vector3(0.044f, 0.09f, 0.2f), new Vector3(0f, 0.022f, 0.33f), new Vector3(0.16f, 0f, 0f));
        Box(m, dark, new Vector3(0.022f, 0.012f, 0.32f), new Vector3(0f, 0.077f, -0.07f));
        Box(m, steel, new Vector3(0.03f, 0.03f, 0.03f), new Vector3(0f, 0.078f, NutZ + 0.018f));
        Rod(m, steel, new Vector3(0f, 0.02f, 0.16f), new Vector3(0f, -0.03f, 0.2f), 0.007f, 0.006f);
        Box(m, cord, new Vector3(0.062f, 0.072f, 0.035f), new Vector3(0f, 0.045f, -0.2f));
        foreach (float side in new[] { -1f, 1f })
        {
            Rod(m, steel, new Vector3(0f, 0.06f, -0.215f), new Vector3(side * 0.14f, 0.06f, -0.19f), 0.017f, 0.014f);
            Rod(m, steel, new Vector3(side * 0.135f, 0.06f, -0.192f), new Vector3(side * TipX, 0.075f, TipZ), 0.014f, 0.008f);
            Rod(m, steel, new Vector3(side * 0.03f, 0.045f, -0.21f), new Vector3(side * 0.035f, 0.045f, -0.3f), 0.007f, 0.007f);
        }
        Rod(m, steel, new Vector3(-0.038f, 0.045f, -0.298f), new Vector3(0.038f, 0.045f, -0.298f), 0.007f, 0.007f);
        // Crank: axle through the stock, arm and knob.
        Rod(m, steel, new Vector3(-0.03f, CrankAt.Y, CrankAt.Z), new Vector3(CrankAt.X + 0.006f, CrankAt.Y, CrankAt.Z), 0.013f, 0.013f);
        m._crank = new Node3D { Name = "Crank", Position = CrankAt };
        m.AddChild(m._crank);
        Rod(m._crank, steel, new Vector3(0f, -0.012f, 0f), new Vector3(0f, CrankRadius + 0.008f, 0f), 0.008f, 0.007f);
        Rod(m._crank, dark, new Vector3(-0.004f, CrankRadius, 0f), new Vector3(0.06f, CrankRadius, 0f), 0.011f, 0.012f);
        // String in two halves and the bolt (nock at the origin, pointing to −Z).
        Node3D Half(string name)
        {
            var pivot = new Node3D { Name = name };
            m.AddChild(pivot);
            part(pivot, new CylinderMesh { TopRadius = 0.004f, BottomRadius = 0.004f, Height = 1f, RadialSegments = 4, Rings = 1 }, new Color(0.9f, 0.86f, 0.76f), new Vector3(0f, 0.5f, 0f), Vector3.Zero);
            return pivot;
        }
        (m._left, m._right) = (Half("StringLeft"), Half("StringRight"));
        m._bolt = new Node3D { Name = "Bolt", Position = new Vector3(0f, 0.088f, NutZ - 0.005f) };
        m.AddChild(m._bolt);
        Rod(m._bolt, wood.Lightened(0.15f), new Vector3(0f, 0f, 0.004f), new Vector3(0f, 0f, -0.27f), 0.009f, 0.009f);
        Rod(m._bolt, steel, new Vector3(0f, 0f, -0.26f), new Vector3(0f, 0f, -0.32f), 0.016f, 0.001f);
        Box(m._bolt, new Color(0.7f, 0.25f, 0.2f), new Vector3(0.036f, 0.003f, 0.07f), new Vector3(0f, 0.003f, -0.045f));
        m.Set(1f, false, 0f);
        return m;
    }

    /// <summary>Moves string, bolt and crank (<paramref name="turn"/> in radians).</summary>
    public void Set(float drawn, bool bolt, float turn)
    {
        _drawn = drawn;
        if (_bolt.Visible != bolt) _bolt.Visible = bolt;
        _crank.Rotation = new Vector3(-turn, 0f, 0f);
        var nock = new Vector3(0f, StringY, Mathf.Lerp(LooseZ, NutZ, drawn));
        foreach (var (half, side) in new[] { (_left, -1f), (_right, 1f) })
        {
            var tip = new Vector3(side * TipX, 0.075f, TipZ);
            var y = nock - tip;
            var z = Vector3.Right.Cross(y.Normalized());
            z = z.LengthSquared() < 1e-6f ? Vector3.Up : z.Normalized();
            half.Transform = new Transform3D(new Basis(y.Normalized().Cross(z), y, z), tip);
        }
    }

    /// <summary>String, bolt and crank of a phase of the shot (CrossbowRules).</summary>
    public void SetPhase(float phase) =>
        Set(CrossbowRules.Drawn(phase), CrossbowRules.HasBolt(phase), CrossbowRules.Cranking(phase) ? CrossbowRules.Drawn(phase) * Mathf.Tau * 4f : 0f);
}
