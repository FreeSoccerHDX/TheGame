using System;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

// 0.52 the hero's crossbow. One shot (3 s, times counted from the shot at 0.55 to 1.55): the butt kicks into the shoulder, he
// puts the nose on the ground and his left foot into the stirrup, takes the spanning cord from the belt, bends down, hooks it to
// the string and straightens up with both hands until the string clicks into the nut; then the cord goes back to the belt, he
// lifts the weapon, takes a bolt from the quiver, lays it on the track and aims. The cord is there because of his short arms:
// with the bare hands on the string his face would lie on the stock.
public partial class CharacterModel
{
    CrossbowModel _crossbow;
    float _string = 1f;
    bool _bolted;

    /// <summary>The crossbow in the figure's hands, or null (tests).</summary>
    public CrossbowModel Crossbow => _crossbow != null && _activeTool == _crossbow ? _crossbow : null;
    /// <summary>Largest distance (m) between a hand and its place on the crossbow (tests).</summary>
    public float CrossbowHandGap => Mathf.Max(HandGapLeft, HandGapRight);

    static readonly PoseTrack52 XbowTrack = new(
        //       at     torsoX  Y      Z     hipsY  headX  headY  headZ  crouch footX  footY  footZ  stance  x      y      z      pitch  yaw    roll
        new[] { 0.550f, -0.03f, -0.72f, 0.00f, -0.45f, -0.03f, 1.10f, -0.16f, 0.025f, 0.000f, 0.000f, -0.020f, 0.085f, 0.205f, 0.865f, -0.350f, 0.00f, 0.00f, 0.00f },
        new[] { 0.570f, 0.20f, -0.98f, 0.03f, -0.52f, 0.06f, 1.28f, -0.12f, 0.035f, 0.000f, 0.000f, -0.020f, 0.085f, 0.205f, 0.895f, -0.250f, 0.26f, 0.02f, 0.00f },
        new[] { 0.605f, 0.03f, -0.78f, 0.01f, -0.45f, 0.00f, 1.12f, -0.10f, 0.030f, 0.000f, 0.000f, -0.020f, 0.085f, 0.215f, 0.850f, -0.345f, -0.03f, 0.00f, 0.00f },
        new[] { 0.680f, 0.02f, -0.580f, 0.00f, -0.18f, -0.18f, 0.40f, 0.04f, 0.010f, 0.020f, 0.050f, -0.080f, 0.050f, 0.165f, 0.670f, -0.430f, -0.80f, 0.06f, 0.05f },
        new[] { 0.745f, -0.280f, 0.00f, 0.00f, 0.00f, -0.30f, -0.00f, 0.08f, 0.020f, 0.020f, 0.050f, -0.235f, 0.030f, 0.020f, 0.400f, -0.470f, -1.50f, 0.00f, 0.00f },
        new[] { 0.780f, -0.460f, 0.12f, 0.00f, 0.00f, -0.28f, -0.08f, 0.06f, 0.045f, 0.020f, 0.025f, -0.235f, 0.030f, -0.100f, 0.326f, -0.485f, -1.600f, 0.00f, 0.00f },
        new[] { 0.840f, -0.600f, 0.26f, 0.00f, 0.00f, 0.030f, -0.18f, 0.00f, 0.095f, 0.020f, 0.025f, -0.235f, 0.030f, -0.100f, 0.326f, -0.490f, -1.730f, 0.00f, 0.00f },
        new[] { 0.860f, -0.620f, 0.27f, 0.00f, 0.00f, 0.030f, -0.19f, 0.00f, 0.100f, 0.020f, 0.025f, -0.235f, 0.030f, -0.100f, 0.326f, -0.490f, -1.760f, 0.00f, 0.00f },
        new[] { 0.950f, -0.520f, 0.30f, 0.02f, 0.00f, 0.08f, -0.21f, 0.05f, 0.060f, 0.020f, 0.025f, -0.235f, 0.030f, -0.100f, 0.326f, -0.470f, -1.47f, 0.00f, 0.00f },
        new[] { 1.060f, -0.48f, 0.24f, -0.02f, 0.00f, 0.16f, -0.17f, -0.05f, 0.050f, 0.020f, 0.025f, -0.235f, 0.030f, -0.100f, 0.326f, -0.470f, -1.42f, 0.00f, 0.00f },
        new[] { 1.085f, -0.45f, 0.24f, 0.00f, 0.00f, 0.02f, -0.17f, 0.00f, 0.050f, 0.020f, 0.025f, -0.235f, 0.030f, -0.100f, 0.326f, -0.470f, -1.42f, 0.00f, 0.00f },
        new[] { 1.170f, -0.46f, -0.120f, 0.00f, 0.00f, -0.18f, -0.00f, 0.00f, 0.050f, 0.020f, 0.025f, -0.235f, 0.030f, -0.100f, 0.314f, -0.470f, -1.42f, 0.00f, 0.00f },
        new[] { 1.225f, -0.10f, -0.420f, 0.00f, -0.12f, -0.28f, 0.28f, 0.00f, 0.015f, 0.030f, 0.050f, -0.100f, 0.050f, 0.090f, 0.575f, -0.430f, -0.75f, 0.08f, 0.05f },
        new[] { 1.285f, -0.06f, -0.380f, 0.00f, -0.28f, -0.25f, 0.70f, -0.04f, 0.015f, 0.000f, 0.000f, -0.030f, 0.070f, 0.125f, 0.680f, -0.400f, -0.22f, 0.04f, 0.10f },
        new[] { 1.330f, -0.04f, -0.480f, 0.00f, -0.32f, -0.20f, 0.80f, -0.06f, 0.015f, 0.000f, 0.000f, -0.020f, 0.080f, 0.160f, 0.715f, -0.385f, -0.14f, 0.02f, 0.05f },
        new[] { 1.410f, -0.05f, -0.76f, 0.00f, -0.46f, -0.04f, 1.14f, -0.17f, 0.030f, 0.000f, 0.000f, -0.020f, 0.085f, 0.205f, 0.880f, -0.340f, 0.05f, 0.00f, 0.00f },
        new[] { 1.450f, -0.03f, -0.72f, 0.00f, -0.45f, -0.03f, 1.10f, -0.16f, 0.025f, 0.000f, 0.000f, -0.020f, 0.085f, 0.205f, 0.863f, -0.350f, -0.01f, 0.00f, 0.00f },
        new[] { 1.550f, -0.03f, -0.72f, 0.00f, -0.45f, -0.03f, 1.10f, -0.16f, 0.025f, 0.000f, 0.000f, -0.020f, 0.085f, 0.205f, 0.865f, -0.350f, 0.00f, 0.00f, 0.00f });

    // Places of the hands.
    internal const int XGrip = 0, XBelt = 1, XHandle = 2, XQuiver = 3, XSeat = 4, XPlaces = 5;
    internal static readonly Stay[] XbowLeft =
    {
        new(0.55f, 0.70f, XGrip), new(0.755f, 0.77f, XBelt), new(0.835f, 1.065f, XHandle), new(1.125f, 1.13f, XBelt), new(1.185f, 1.55f, XGrip),
    };
    internal static readonly Stay[] XbowRight =
    {
        new(0.55f, 0.615f, XGrip), new(0.695f, 0.72f, XBelt), new(0.80f, 1.065f, XHandle), new(1.125f, 1.13f, XBelt), new(1.19f, 1.205f, XQuiver, 0.05f, 0.09f, -0.05f),
        new(1.275f, 1.295f, XSeat, 0.06f, 0.05f, 0f), new(1.365f, 1.55f, XGrip),
    };
    /// <summary>The cord comes off the string; the bolt is in his hand from here on.</summary>
    internal const float HookOff = 1.075f, BoltTaken = 1.198f;
    /// <summary>The fist holds the bolt this far before its nock.</summary>
    internal const float BoltBehind = 0.07f;

    CrossbowModel BuildCrossbow() => CrossbowModel.Build(WeaponMaterials);

    void HoldCrossbow(Node3D weapon)
    {
        _crossbow = (CrossbowModel)weapon;
        _handL.AddChild(weapon);
    }

    /// <summary>Per frame with the crossbow in hand, after the walk.</summary>
    void AnimateCrossbow(float dt, float w, bool working)
    {
        if (!IsInsideTree()) return;
        float at = _workPhase < StrikePhase ? _workPhase + 1f : _workPhase;
        Span<float> p = stackalloc float[PoseChannels];
        var carried = CarryRanged(new Vector3(-0.335f, 0.5f, -0.2f), new Vector3(-0.42f, 0.1f, 0.12f));
        var place = carried;
        if (w > 0f)
        {
            XbowTrack.Sample(at, p);
            float strain = Mathf.Sin(Mathf.Clamp((at - CrossbowRules.PullFrom) / (CrossbowRules.PullTo - CrossbowRules.PullFrom), 0f, 1f) * Mathf.Pi) * w;
            p[PHeadZ] += 0.03f * strain * Mathf.Sin(_time * 31f);
            p[PTorsoZ] += 0.012f * strain * Mathf.Sin(_time * 27f);
            float belly = Mathf.Max(0f, _skin.Factor(Net.SkinSlot.Belly) - 1f);
            p[PZ] -= 0.1f * belly;
            p[PFootZ] -= 0.1f * belly * Ease(0.68f, 0.76f, at) * (1f - Ease(1.17f, 1.24f, at));
            StandRanged(p, w);
            // Bent over the stock he has his beard beside it.
            float aside = Ease(0.66f, 0.78f, at) * (1f - Ease(1.29f, 1.38f, at)) * w;
            _beard.Rotation += new Vector3(-0.25f * aside, 0f, 0.5f * aside);
            place = Between(carried, WeaponOf(p), w);
        }
        // The string: as far as he has pulled it; let go before it is in the nut it slips back. Without work it stays as it is.
        float drawn = CrossbowRules.Drawn(at);
        if (working)
        {
            float held = drawn >= 1f ? 1f : drawn * Mathf.SmoothStep(0.6f, 0.95f, w);
            if (held >= 1f && _string < 1f && at < 1.2f) Core.AudioManager.PlayAt(Core.Sfx.CrossbowClick, _crossbow.GlobalPosition);
            if (_string < 0.03f && held >= 0.03f && held < 0.9f) Core.AudioManager.PlayAt(Core.Sfx.CrossbowSpan, _crossbow.GlobalPosition);
            _string = held;
            _bolted = CrossbowRules.HasBolt(at);
        }
        else if (_string < 1f) _string = Mathf.MoveToward(_string, 0f, dt * 9f);
        _crossbow.Set(_string, _bolted);

        float arms = 1f - _swim;
        Span<HandSpot> left = stackalloc HandSpot[XPlaces], right = stackalloc HandSpot[XPlaces];
        var b = place.Basis;
        left[XGrip] = new HandSpot(place.Origin, Fist(0, b.Z, -b.Y - b.X * 0.5f));
        if (w <= 0f)
        {
            Hold(0, left[XGrip], arms, new Vector3(-0.6f, -0.5f, 1f));
            _crossbow.GlobalTransform = _space * place; // it hangs on the left hand
            HandGapRight = 0f;
            ShowInHand(false, 0f);
            _crossbow.SetClaw(0, false, default, default);
            _crossbow.SetClaw(1, false, default, default);
            return;
        }
        var torso = _space.AffineInverse() * _torso.GlobalTransform;
        var tb = torso.Basis.Orthonormalized();
        float front = -0.262f * _skin.Factor(Net.SkinSlot.Belly) - 0.045f;
        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? -1f : 1f;
            var spots = i == 0 ? left : right;
            spots[XBelt] = new HandSpot(torso * (new Vector3(side * 0.13f, 0.53f, front) - TorsoPivot), Fist(i, tb.X, new Vector3(side * 0.3f, 0f, -1f)));
            spots[XHandle] = new HandSpot(place * CrossbowModel.HandleAt(i, _crossbow.Nock), Fist(i, b.X, b.Z + b.Y * 0.35f));
        }
        left[XQuiver] = left[XSeat] = left[XGrip];
        right[XGrip] = new HandSpot(place * CrossbowModel.Trigger, Fist(1, b * new Vector3(0f, -0.3f, 1f), b * new Vector3(1f, -0.45f, 0f)));
        var quiver = torso * QuiverPlace();
        right[XQuiver] = new HandSpot(quiver * new Vector3(0f, 0.09f, 0f), Fist(1, quiver.Basis.Y, new Vector3(0.6f, 0f, -0.8f)));
        right[XSeat] = new HandSpot(place * (CrossbowModel.BoltSeat + new Vector3(0f, 0f, -BoltBehind)), Fist(1, b.Z, b.Y + b.X * 0.55f));

        var l = On(XbowLeft, at, left);
        var r = On(XbowRight, at, right);
        // While the pose fades in or out the left hand stays at the weapon.
        float free = Mathf.SmoothStep(0.5f, 0.95f, w);
        l = new HandSpot(left[XGrip].At.Lerp(l.At, free), left[XGrip].Turn.Slerp(l.Turn, free));
        Hold(0, l, arms, new Vector3(-0.7f, -1f, 0.15f));
        Hold(1, r, w * arms, new Vector3(0.8f, -0.75f, 0.35f));
        _crossbow.GlobalTransform = _space * place;
        ShowInHand(w > 0.6f && at >= BoltTaken && at < CrossbowRules.BoltOn, BoltBehind);
        MoveClaws(_crossbow, at, w > 0.9f, place, Vector3.Down, l.At, r.At);
    }

    /// <summary>The spanning cord between hands and string: pulled out of the belt, hooked on, put away again (hands in the space of <paramref name="place"/>).</summary>
    internal static void MoveClaws(CrossbowModel bow, float at, bool may, Transform3D place, Vector3 down, Vector3 left, Vector3 right)
    {
        var inverse = place.AffineInverse();
        var hang = (inverse.Basis * down).Normalized() * CrossbowModel.RopeLength;
        for (int i = 0; i < 2; i++)
        {
            var way = i == 0 ? XbowLeft : XbowRight;
            bool shown = may && at >= way[1].To && at < way[3].From;
            var hand = inverse * (i == 0 ? left : right);
            float on = Ease(way[1].To, way[2].From, at) * (1f - Ease(HookOff, way[3].From, at));
            bow.SetClaw(i, shown, hand, (hand + hang).Lerp(CrossbowModel.HookAt(i, bow.Nock), on));
        }
    }
}
