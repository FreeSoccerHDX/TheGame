using Godot;

namespace Gnomeworks.World;

/// <summary>
/// 0.52: the hero's crossbow, in his hands (CharacterModelCrossbow.cs) and in first person (FirstPersonHand49.cs). It points
/// along −Z, its origin lies in the left fist round the fore stock. The limbs bend when the string is drawn to the nut; a bolt lies on
/// the track when it is spanned. The spanning cord (two handles with hooks) is pulled out only while he spans it.
/// The meshes are shared (WeaponMeshes52.cs).
/// </summary>
public sealed partial class CrossbowModel : Node3D
{
    /// <summary>Middle of the bow, the nut, the end of the stirrup (−Z), the string's height.</summary>
    public const float ProdZ = -0.135f, NutZ = 0.085f, StirrupZ = 0.3f, StringY = 0.0585f;
    public const float BoltLength = 0.33f, RopeLength = 0.24f;
    const float HalfSpan = 0.355f, LooseZ = -0.075f, DrawnTipZ = -0.022f;

    /// <summary>Where the right hand holds it: the wrist of the stock behind the trigger, the seat of the bolt.</summary>
    public static readonly Vector3 Trigger = new(0f, -0.006f, 0.255f), BoltSeat = new(0f, StringY + 0.004f, NutZ - 0.002f);

    MeshInstance3D _limbs, _left, _right, _bolt;
    readonly MeshInstance3D[] _claw = new MeshInstance3D[2];
    float _drawn = -1f;

    /// <summary>How far the string is drawn (tests).</summary>
    public float Drawn => _drawn;
    /// <summary>A bolt lies on the track (tests).</summary>
    public bool HasBolt => _bolt.Visible;
    /// <summary>The middle of the string.</summary>
    public Vector3 Nock => new(0f, StringY, Mathf.Lerp(LooseZ, NutZ, _drawn));

    /// <summary>Tip of a limb (side −1 or 1): loose the string is straight, drawn it keeps its length.</summary>
    public static Vector3 Tip(float drawn, float side)
    {
        float z = Mathf.Lerp(LooseZ, DrawnTipZ, drawn), d = NutZ - DrawnTipZ;
        return new Vector3(side * Mathf.Lerp(HalfSpan, Mathf.Sqrt(HalfSpan * HalfSpan - d * d), drawn), StringY - 0.004f, z);
    }

    /// <summary>Where a hook of the spanning cord holds the string and where its handle is then.</summary>
    public static Vector3 HookAt(int hand, Vector3 nock) => nock + new Vector3(hand == 0 ? -0.036f : 0.036f, 0.01f, 0f);
    public static Vector3 HandleAt(int hand, Vector3 nock) => HookAt(hand, nock) + new Vector3(hand == 0 ? -0.05f : 0.05f, 0.012f, 0.233f);

    public static CrossbowModel Build(StandardMaterial3D[] materials)
    {
        var m = new CrossbowModel { Name = "Crossbow" };
        MeshInstance3D ShapePart(string name, ArrayMesh mesh)
        {
            var node = WeaponMeshes52.ShapePart(name, mesh, materials);
            m.AddChild(node);
            return node;
        }
        ShapePart("Stock", WeaponMeshes52.Crossbow);
        m._limbs = ShapePart("Limbs", WeaponMeshes52.CrossbowLimbs);
        (m._left, m._right) = (ShapePart("StringLeft", WeaponMeshes52.String), ShapePart("StringRight", WeaponMeshes52.String));
        m._bolt = ShapePart("Bolt", WeaponMeshes52.Bolt);
        m._bolt.Position = BoltSeat;
        for (int i = 0; i < 2; i++)
        {
            m._claw[i] = ShapePart("Claw" + i, WeaponMeshes52.Claw);
            m._claw[i].Visible = false;
        }
        m._bolt.Visible = false;
        m.Set(1f, false);
        return m;
    }

    /// <summary>Moves string and limbs, shows the bolt.</summary>
    public void Set(float drawn, bool bolt)
    {
        if (_bolt.Visible != bolt) _bolt.Visible = bolt;
        if (Mathf.Abs(drawn - _drawn) < 1e-5f) return;
        _drawn = drawn;
        _limbs.SetBlendShapeValue(0, drawn);
        _left.Transform = StringTo(Tip(drawn, -1f), Nock);
        _right.Transform = StringTo(Tip(drawn, 1f), Nock);
    }

    /// <summary>One handle of the spanning cord (0 left, 1 right) in the model's space, its hook towards <paramref name="hook"/>.</summary>
    public void SetClaw(int i, bool shown, Vector3 handle, Vector3 hook)
    {
        var c = _claw[i];
        if (c.Visible != shown) c.Visible = shown;
        if (!shown) return;
        var y = (handle - hook).Normalized();
        var x = (Vector3.Right - y * y.X).Normalized();
        c.Transform = new Transform3D(new Basis(x, y, x.Cross(y)), handle);
    }

    /// <summary>The unit string scaled from one point to the other.</summary>
    public static Transform3D StringTo(Vector3 from, Vector3 to)
    {
        var y = to - from;
        var n = y.Normalized();
        var z = Vector3.Right.Cross(n);
        z = z.LengthSquared() < 1e-6f ? Vector3.Up : z.Normalized();
        return new Transform3D(new Basis(n.Cross(z), y, z), from);
    }
}
