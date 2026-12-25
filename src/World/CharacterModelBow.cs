using System;
using Godot;

namespace Gnomeworks.World;

// 0.42: the bow has its own shot, no strike. 0.52: new bow and motion. One shot (1.4 s, times counted from the release at 0.55 to
// 1.55): the string sings, the bow tips forward and the right hand flies back past the ear; he takes an arrow from the quiver,
// lays it on the string, raises the bow and draws to the cheek with his left side to the target. The hit lands at StrikePhase.
public partial class CharacterModel
{
    Node3D _handL;
    BowModel _bow;
    float _pull;

    /// <summary>0.42: share of the draw (0 = string straight, 1 = full draw; tests).</summary>
    public float BowPull => _pull;
    /// <summary>0.42: the arrow lies on the string (tests).</summary>
    public bool ArrowNocked => _bow?.HasArrow == true;
    /// <summary>0.42: the figure shoots the bow (its own animation, not a swing; tests).</summary>
    public bool ShootsBow => _toolClass == "bow" && _bow != null && _activeTool == _bow;
    /// <summary>0.42: phase of the current swing or shot (0..1; tests).</summary>
    public float WorkPhase => _workPhase;
    /// <summary>0.42: weight of the work pose (0..1; tests).</summary>
    public float WorkWeight => _work;

    static readonly PoseTrack52 BowTrack = new(
        //       at     torsoX  Y      Z     hipsY  headX  headY  headZ  crouch footX  footY  footZ  stance  x      y      z      pitch  yaw    roll
        new[] { 0.550f, 0.02f, -0.78f, 0.00f, -0.45f, 0.00f, 1.18f, -0.10f, 0.015f, 0.00f, 0.00f, -0.02f, 0.085f, 0.200f, 0.915f, -0.460f, 0.00f, 0.00f, -0.12f },
        new[] { 0.580f, 0.07f, -0.90f, 0.02f, -0.48f, 0.02f, 1.30f, -0.06f, 0.012f, 0.00f, 0.00f, -0.02f, 0.085f, 0.185f, 0.925f, -0.475f, -0.10f, 0.08f, -0.16f },
        new[] { 0.660f, 0.05f, -0.86f, 0.01f, -0.46f, 0.00f, 1.24f, -0.04f, 0.012f, 0.00f, 0.00f, -0.02f, 0.085f, 0.170f, 0.890f, -0.490f, -0.30f, 0.10f, -0.22f },
        new[] { 0.800f, -0.10f, -0.35f, 0.00f, -0.25f, -0.24f, 0.48f, 0.00f, 0.020f, 0.00f, 0.00f, -0.02f, 0.080f, 0.020f, 0.780f, -0.500f, -0.18f, 0.10f, -0.70f },
        new[] { 0.850f, -0.11f, -0.35f, 0.00f, -0.25f, -0.26f, 0.48f, 0.00f, 0.022f, 0.00f, 0.00f, -0.02f, 0.080f, 0.020f, 0.775f, -0.500f, -0.14f, 0.10f, -0.72f },
        new[] { 1.000f, -0.08f, -0.350f, 0.00f, -0.260f, -0.20f, 0.500f, -0.02f, 0.022f, 0.00f, 0.00f, -0.02f, 0.085f, 0.055f, 0.800f, -0.445f, -0.06f, 0.05f, -0.55f },
        new[] { 1.080f, -0.05f, -0.420f, 0.00f, -0.300f, -0.14f, 0.620f, -0.04f, 0.022f, 0.00f, 0.00f, -0.02f, 0.085f, 0.085f, 0.835f, -0.435f, -0.02f, 0.03f, -0.42f },
        new[] { 1.220f, 0.00f, -0.640f, 0.00f, -0.44f, -0.02f, 1.08f, -0.08f, 0.018f, 0.00f, 0.00f, -0.02f, 0.085f, 0.195f, 0.915f, -0.450f, 0.05f, 0.00f, -0.18f },
        new[] { 1.400f, 0.03f, -0.80f, 0.00f, -0.46f, 0.00f, 1.20f, -0.10f, 0.015f, 0.00f, 0.00f, -0.02f, 0.085f, 0.200f, 0.917f, -0.460f, 0.01f, 0.00f, -0.12f },
        new[] { 1.550f, 0.02f, -0.78f, 0.00f, -0.45f, 0.00f, 1.18f, -0.10f, 0.015f, 0.00f, 0.00f, -0.02f, 0.085f, 0.200f, 0.915f, -0.460f, 0.00f, 0.00f, -0.12f });

    internal const int BNock = 0, BFly = 1, BQuiver = 2, BLay = 3, BPlaces = 4;
    internal static readonly Stay[] BowRight =
    {
        new(0.55f, 0.551f, BNock), new(0.60f, 0.655f, BFly, 0.02f, 0.02f, 0f), new(0.80f, 0.835f, BQuiver, 0.1f, 0.05f, 0f), new(0.985f, 1.02f, BLay, 0.05f, 0.09f, 0.02f), new(1.09f, 1.55f, BNock),
    };
    internal const float ArrowTaken = 0.815f, ArrowOn = 1.0f, DrawFrom = 1.12f, DrawTo = 1.4f;

    BowModel BuildBow() => BowModel.Build(WeaponMaterials);

    void HoldBow(Node3D bow)
    {
        _bow = (BowModel)bow;
        _handL.AddChild(bow);
    }

    /// <summary>Draw share at a time of the shot: slow start, quick middle, slow into the anchor; loose at the release.</summary>
    internal static float DrawShare(float at) => at < DrawFrom ? 0f : Ease(DrawFrom - 0.02f, DrawTo, at);

    /// <summary>After the shot the string swings through and dies away.</summary>
    internal static float Twang(float at) => at - StrikePhase is var t && t < 0.12f ? -0.16f * Mathf.Exp(-t * 38f) * Mathf.Cos(t * 260f) : 0f;

    /// <summary>Per frame with the bow in hand, after the walk.</summary>
    void AnimateBow(float w)
    {
        if (!IsInsideTree()) return;
        float at = _workPhase < StrikePhase ? _workPhase + 1f : _workPhase;
        Span<float> p = stackalloc float[PoseChannels];
        var carried = CarryRanged(new Vector3(-0.35f, 0.5f, -0.15f), new Vector3(-1.12f, 0.12f, 0.1f));
        var place = carried;
        if (w > 0f)
        {
            BowTrack.Sample(at, p);
            float hold = Ease(1.36f, 1.45f, at) * w;
            p[PY] += 0.0025f * hold * Mathf.Sin(_time * 23f);
            StandRanged(p, w);
            place = Between(carried, WeaponOf(p), w);
        }
        _pull = w > 0.05f ? DrawShare(at) * Mathf.SmoothStep(0.3f, 0.9f, w) : 0f;
        _bow.Set(_pull + Twang(at) * w, w > 0.5f && at >= ArrowOn);
        float arms = 1f - _swim;
        var b = place.Basis;
        Hold(0, new HandSpot(place.Origin, Fist(0, b.Y, b * new Vector3(-0.75f, 0f, -0.65f))), arms, w > 0f ? new Vector3(-0.8f, -1f, 0f) : new Vector3(-0.6f, -0.5f, 1f));
        _bow.GlobalTransform = _space * place; // it hangs on the left hand
        if (w <= 0f)
        {
            HandGapRight = 0f;
            ShowInHand(false, 0f);
            return;
        }
        Span<HandSpot> right = stackalloc HandSpot[BPlaces];
        var torso = _space.AffineInverse() * _torso.GlobalTransform;
        var quiver = torso * QuiverPlace();
        var nock = (at < 0.7f ? new Vector3(0f, BowModel.NockY, BowModel.FullZ) : _bow.Nock) + new Vector3(0f, 0f, 0.012f);
        right[BNock] = new HandSpot(place * nock, Fist(1, b.Y, b * new Vector3(0.75f, 0f, 0.65f)));
        right[BLay] = new HandSpot(place * nock, Fist(1, b.Z, b * new Vector3(1f, 0.35f, 0f)));
        right[BFly] = new HandSpot(new Vector3(0.33f, 0.99f, 0.17f), Fist(1, new Vector3(0.1f, 1f, 0.2f), new Vector3(0.8f, 0f, 0.6f)));
        right[BQuiver] = new HandSpot(quiver * new Vector3(0f, 0.1f, 0f), Fist(1, quiver.Basis.Y, new Vector3(0.6f, 0f, -0.8f)));
        Hold(1, On(BowRight, at, right), w * arms, new Vector3(1f, -0.1f, 0.7f));
        ShowInHand(w > 0.6f && at >= ArrowTaken && at < ArrowOn, 0.015f);
    }
}
