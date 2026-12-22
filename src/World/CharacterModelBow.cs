using Godot;

namespace Gnomeworks.World;

// 0.42 (playtest: "shooting the bow, the hero's animation is a strike"): the bow has its own shot. The bow sits in the
// left hand (the stave upright, the string towards the figure); the figure turns its left side to the target, raises the
// bow arm, nocks, draws the string back to the chin with the right hand (the string follows the hand, an arrow lies on
// it), releases at the strike phase (the hand flies back, the string snaps straight, the arrow is gone) and lowers the
// bow again. The hit lands at StrikePhase as before; only the look changed.
public partial class CharacterModel
{
    Node3D _handL, _bow, _stringTop, _stringBottom, _arrow, _stringStraight;
    float _pull;

    /// <summary>0.42: share of the draw (0 = string straight, 1 = full draw; tests).</summary>
    public float BowPull => _pull;
    /// <summary>0.42: the arrow lies on the string (tests).</summary>
    public bool ArrowNocked => _arrow?.Visible == true;
    /// <summary>0.42: the figure shoots the bow (its own animation, not a swing; tests).</summary>
    public bool ShootsBow => _toolClass == "bow" && _bow != null && _activeTool == _bow;
    /// <summary>0.42: phase of the current swing or shot (0..1; tests).</summary>
    public float WorkPhase => _workPhase;
    /// <summary>0.42: weight of the work pose (0..1; tests).</summary>
    public float WorkWeight => _work;

    const float BowTip = 0.6f, GripDepth = 0.16f;

    // Keys as the other swings (KeyPhases): ready → nocked (0.1) → full draw (0.42) → release (StrikePhase) → after the
    // release (0.66) → ready. Torso turned right (left side to the target), the head looks back at it.
    //                                    TorsoX TorsoY HeadX  ArmRX  ArmRZ ElbowR Wrist  ArmLX  ArmLZ  ElbowL Bend
    static readonly float[] BowReady = { -0.04f, -0.50f, -0.05f, 1.00f, 0.00f, 1.40f, 0.50f, 1.10f, 0.00f, 0.30f, 0.15f };
    static readonly float[] BowNock = { -0.02f, -0.90f, -0.02f, 1.70f, 0.00f, 2.20f, 0.50f, 1.75f, 0.00f, 0.08f, 0.20f };
    static readonly float[] BowDraw = { 0.00f, -0.95f, 0.00f, 2.50f, 0.00f, 2.50f, 0.50f, 1.80f, 0.00f, 0.06f, 0.25f };
    static readonly float[] BowLoose = { 0.02f, -0.95f, 0.00f, 2.30f, 0.00f, 2.00f, 0.50f, 1.80f, 0.00f, 0.06f, 0.25f };
    static readonly float[] BowAfter = { 0.00f, -0.90f, 0.00f, 2.00f, 0.00f, 1.80f, 0.50f, 1.70f, 0.00f, 0.08f, 0.22f };
    static readonly float[][] BowKeys = { BowReady, BowNock, BowDraw, BowLoose, BowAfter, BowReady };
    // The arms also swing around the shoulder (Y): the bow arm points at the target past the turned chest, the right
    // upper arm goes back so its elbow stands behind the shoulder at full draw and the hand rests at the cheek.
    static readonly float[] BowArmRY = { -0.30f, -1.00f, -2.00f, -1.40f, -1.10f, -0.30f };
    static readonly float[] BowArmLY = { 0.25f, 0.42f, 0.44f, 0.44f, 0.42f, 0.25f };

    /// <summary>Arm Y of the bow pose (0 for other tools).</summary>
    float BowArmY(int arm)
    {
        if (_toolClass != "bow" || _work <= 0f) return 0f;
        var keys = arm == 1 ? BowArmRY : BowArmLY;
        int seg = 0;
        while (seg < KeyPhases.Length - 2 && _workPhase >= KeyPhases[seg + 1]) seg++;
        float u = Mathf.Clamp((_workPhase - KeyPhases[seg]) / (KeyPhases[seg + 1] - KeyPhases[seg]), 0f, 1f);
        u = u * u * (3f - 2f * u);
        return Mathf.Lerp(keys[seg], keys[seg + 1], u);
    }

    /// <summary>Puts the bow into the left hand: grip in the fist, belly away from the figure; adds the drawn string and the arrow.</summary>
    void HoldBow(Node3D bow)
    {
        _bow = bow;
        bow.Rotation = new Vector3(0f, Mathf.Pi, 0f);
        bow.Position = new Vector3(0f, 0f, GripDepth);
        _handL.AddChild(bow);
        _stringStraight = bow.GetNodeOrNull<Node3D>("String");
        var col = new Color(0.9f, 0.86f, 0.76f);
        _stringTop = StringHalf(bow, col, BowTip);
        _stringBottom = StringHalf(bow, col, -BowTip);
        _arrow = new Node3D { Name = "Arrow", Visible = false };
        bow.AddChild(_arrow);
        // Along the arrow's +Z: shaft, flint head at the front, fletching at the back (the nock end is the origin).
        Part(_arrow, new CylinderMesh { TopRadius = 0.008f, BottomRadius = 0.008f, Height = 0.66f, RadialSegments = 4, Rings = 1 }, Wood, 0f, 0f, 0.33f,
            rotation: new Vector3(Mathf.Pi / 2f, 0f, 0f));
        Part(_arrow, new CylinderMesh { TopRadius = 0f, BottomRadius = 0.022f, Height = 0.07f, RadialSegments = 4, Rings = 1 }, new Color(0.36f, 0.38f, 0.44f), 0f, 0f, 0.69f,
            rotation: new Vector3(Mathf.Pi / 2f, 0f, 0f));
        Part(_arrow, new BoxMesh { Size = new Vector3(0.002f, 0.04f, 0.09f) }, new Color(0.85f, 0.85f, 0.8f), 0f, 0f, 0.07f);
        Part(_arrow, new BoxMesh { Size = new Vector3(0.04f, 0.002f, 0.09f) }, new Color(0.7f, 0.25f, 0.2f), 0f, 0f, 0.07f);
    }

    /// <summary>One half of the drawn string: a pivot at the limb's tip whose −Y runs to the nock, scaled to its length.</summary>
    Node3D StringHalf(Node3D bow, Color col, float y)
    {
        var pivot = new Node3D { Name = y > 0 ? "StringTop" : "StringBottom", Position = new Vector3(0f, y, 0f), Visible = false };
        bow.AddChild(pivot);
        Part(pivot, new CylinderMesh { TopRadius = 0.004f, BottomRadius = 0.004f, Height = 1f, RadialSegments = 4, Rings = 1 }, col, 0f, -0.5f, 0f);
        return pivot;
    }

    /// <summary>Draw share of a shot phase: nocked, drawn by the full-draw key, held, snaps straight at the release.</summary>
    static float DrawShare(float phase)
    {
        if (phase < KeyPhases[1] || phase >= StrikePhase) return 0f;
        float u = Mathf.Clamp((phase - KeyPhases[1]) / (KeyPhases[2] - KeyPhases[1]), 0f, 1f);
        return u * u * (3f - 2f * u);
    }

    /// <summary>Per frame with the bow in hand: keeps the stave upright, draws the string to the right hand, shows the arrow.</summary>
    void AnimateBow(float w)
    {
        // Upright: the hand turns back what the arm and elbow raised (fully while shooting; carried, it leans forward, clear of the ground).
        var arm = _arm[0].Rotation;
        var elbow = _elbow[0].Rotation;
        float upright = -(arm.X + elbow.X);
        _handL.Rotation = new Vector3(Mathf.Lerp(0.5f, upright, w), 0f, 0f);
        bool shooting = w > 0.05f;
        _pull = shooting ? w * DrawShare(_workPhase) : 0f;
        bool nocked = w > 0.5f && (_workPhase < StrikePhase || _workPhase > 0.8f);
        if (_arrow.Visible != nocked) _arrow.Visible = nocked;
        bool drawn = _pull > 0.01f || nocked;
        if (_stringStraight != null && _stringStraight.Visible == drawn) _stringStraight.Visible = !drawn;
        if (_stringTop.Visible != drawn) _stringTop.Visible = _stringBottom.Visible = drawn;
        if (!drawn) return;
        // The nock: the right hand seen from the bow, kept in the bow's plane and in reach of the string.
        var hand = _bow.ToLocal(_hand.GlobalPosition);
        var full = new Vector3(Mathf.Clamp(hand.X, -0.06f, 0.06f), Mathf.Clamp(hand.Y, -0.12f, 0.12f), Mathf.Clamp(hand.Z, -0.72f, -0.05f));
        var nock = Vector3.Zero.Lerp(full, _pull);
        Span(_stringTop, new Vector3(0f, BowTip, 0f), nock);
        Span(_stringBottom, new Vector3(0f, -BowTip, 0f), nock);
        // The arrow from the nock over the grip.
        var dir = (new Vector3(0f, 0f, GripDepth + 0.02f) - nock).Normalized();
        _arrow.Transform = new Transform3D(BasisAlongZ(dir), nock);
    }

    static void Span(Node3D pivot, Vector3 tip, Vector3 nock)
    {
        var d = tip - nock; // −Y of the pivot runs from the tip to the nock: +Y = tip − nock
        float len = Mathf.Max(0.01f, d.Length());
        var y = d / len;
        var z = Vector3.Right.Cross(y);
        z = z.LengthSquared() < 1e-6f ? Vector3.Back : z.Normalized();
        var x = y.Cross(z);
        pivot.Transform = new Transform3D(new Basis(x, y * len, z), tip);
    }

    static Basis BasisAlongZ(Vector3 z)
    {
        var x = Vector3.Up.Cross(z);
        x = x.LengthSquared() < 1e-6f ? Vector3.Right : x.Normalized();
        var y = z.Cross(x);
        return new Basis(x, y, z);
    }
}
