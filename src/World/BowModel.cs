using Godot;

namespace Gnomeworks.World;

/// <summary>
/// 0.52: the hero's bow, a recurve whose limbs bend with the draw, in his hands (CharacterModelBow.cs) and in first person
/// (FirstPersonHand49.cs). It points along −Z, the origin lies in the fist round the grip, the string is towards the archer (+Z).
/// </summary>
public sealed partial class BowModel : Node3D
{
    public const float ArrowLength = 0.63f, LooseZ = 0.135f, FullZ = 0.47f, NockY = 0.057f;

    // Middle line of the upper limb (height, z) loose and drawn; the string hangs in the last but one point.
    static readonly Vector2[] Loose = { new(0f, 0f), new(0.09f, -0.006f), new(0.2f, 0.012f), new(0.31f, 0.055f), new(0.4f, 0.108f), new(0.455f, 0.122f), new(0.5f, 0.09f) };
    static readonly Vector2[] Full = { new(0f, 0f), new(0.09f, 0.004f), new(0.193f, 0.042f), new(0.286f, 0.105f), new(0.352f, 0.176f), new(0.386f, 0.212f), new(0.43f, 0.212f) };
    const float StringAt = 5f / 6f;

    MeshInstance3D _stave, _top, _bottom, _arrow;
    float _drawn = -1f;

    public float Drawn => _drawn;
    public bool HasArrow => _arrow.Visible;
    /// <summary>The middle of the string.</summary>
    public Vector3 Nock => new(0f, NockY, Mathf.Lerp(LooseZ, FullZ, Mathf.Max(0f, _drawn)));

    /// <summary>Point of the upper limb, u from 0 (grip) to 1 (tip).</summary>
    public static Vector3 LimbAt(float u, float drawn)
    {
        float f = Mathf.Clamp(u, 0f, 1f) * (Loose.Length - 1);
        int i = Mathf.Min((int)f, Loose.Length - 2);
        Vector2 P(int k)
        {
            if (k < 0) return P(1) with { X = -P(1).X };
            k = Mathf.Min(k, Loose.Length - 1);
            return Loose[k].Lerp(Full[k], drawn);
        }
        var p = P(i).CubicInterpolate(P(i + 1), P(i - 1), P(i + 2), f - i);
        return new Vector3(0f, p.X, p.Y);
    }

    public static BowModel Build(StandardMaterial3D[] materials)
    {
        var m = new BowModel { Name = "Bow" };
        MeshInstance3D ShapePart(string name, ArrayMesh mesh)
        {
            var node = WeaponMeshes52.ShapePart(name, mesh, materials);
            m.AddChild(node);
            return node;
        }
        m._stave = ShapePart("Stave", WeaponMeshes52.Bow);
        (m._top, m._bottom) = (ShapePart("StringTop", WeaponMeshes52.String), ShapePart("StringBottom", WeaponMeshes52.String));
        m._arrow = ShapePart("Arrow", WeaponMeshes52.Arrow);
        m._arrow.Visible = false;
        m.Set(0f, false);
        return m;
    }

    /// <summary>Draws the string (0..1; a little below 0 it swings through after the shot) and shows the arrow on it.</summary>
    public void Set(float drawn, bool arrow)
    {
        if (_arrow.Visible != arrow) _arrow.Visible = arrow;
        if (Mathf.Abs(drawn - _drawn) < 1e-5f) return;
        _drawn = drawn;
        float bend = Mathf.Max(0f, drawn);
        _stave.SetBlendShapeValue(0, bend);
        var nock = new Vector3(0f, NockY, Mathf.Lerp(LooseZ, FullZ, drawn));
        var tip = LimbAt(StringAt, 0f).Lerp(LimbAt(StringAt, 1f), bend);
        _top.Transform = CrossbowModel.StringTo(tip, nock);
        _bottom.Transform = CrossbowModel.StringTo(tip with { Y = -tip.Y }, nock);
        // The arrow rests on the fist, left of the grip.
        var rest = new Vector3(-0.036f, 0.063f, 0f);
        var z = (nock - rest).Normalized();
        var x = Vector3.Up.Cross(z).Normalized();
        _arrow.Transform = new Transform3D(new Basis(x, z.Cross(x), z), nock);
    }
}
