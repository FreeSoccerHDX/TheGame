using System;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

// 0.52 the hero's crossbow: the left hand carries it under the fore stock at all times, so it can never float. While he
// shoots he stands sideways with the butt at the shoulder and the right hand at the trigger; after the shot he lowers it, turns
// the crank with the right hand (the string follows), puts a bolt on the track and takes aim again (CrossbowRules has
// the phases). Both arms reach for their places by a two-bone solution, so the hands meet the weapon in every pose and size.
public partial class CharacterModel
{
    CrossbowModel _crossbow;

    /// <summary>The crossbow in the figure's hands, or null (tests).</summary>
    public CrossbowModel Crossbow => _crossbow != null && _activeTool == _crossbow ? _crossbow : null;
    /// <summary>Distance (m) between the right hand and its place on the crossbow while working (tests).</summary>
    public float CrossbowHandGap { get; private set; }

    //                                    TorsoX TorsoY HeadX  ArmRX  ArmRZ ElbowR Wrist  ArmLX  ArmLZ  ElbowL Bend
    static readonly float[] XbowSpan = { -0.12f, -0.66f, -0.20f, 0.60f, 0.00f, 1.60f, 0.50f, 1.10f, 0.00f, 0.60f, 0.35f };
    static readonly float[] XbowAim = { -0.02f, -0.95f, -0.02f, 0.70f, 0.00f, 2.00f, 0.50f, 1.50f, 0.00f, 0.20f, 0.25f };
    static readonly float[] XbowKick = { 0.00f, -0.85f, 0.02f, 0.70f, 0.00f, 2.00f, 0.50f, 1.50f, 0.00f, 0.30f, 0.20f };
    static readonly float[][] XbowKeys = { XbowSpan, XbowSpan, XbowAim, XbowAim, XbowKick, XbowSpan };

    Node3D BuildCrossbow() => CrossbowModel.Build((on, mesh, color, at, turn) => Part(on, mesh, color, at.X, at.Y, at.Z, rotation: turn), Wood, WoodDark, Steel, Cord);

    void HoldCrossbow(Node3D weapon)
    {
        _crossbow = (CrossbowModel)weapon;
        _handL.AddChild(weapon);
    }

    /// <summary>Per frame with the crossbow in hand, after the pose of the body.</summary>
    void AnimateCrossbow(float w, bool working)
    {
        if (!IsInsideTree()) return;
        float low = CrossbowRules.Lowered(_workPhase);
        if (working)
        {
            if (CrossbowRules.Cranking(_workPhase) && _crossbow.Drawn < 0.05f && CrossbowRules.Drawn(_workPhase) >= 0.05f) Core.AudioManager.PlayAt(Core.Sfx.CrossbowSpan, _crossbow.GlobalPosition);
            _crossbow.SetPhase(_workPhase);
        }
        float kick = _workPhase >= StrikePhase && _workPhase < 0.62f ? Mathf.Sin((_workPhase - StrikePhase) / 0.07f * Mathf.Pi) : 0f;
        var figure = GlobalTransform;
        // In the figure's space (it looks along −Z): aiming at the cheek, spanning in front of the belly, nose down.
        var grip = new Vector3(0.2f, 0.88f, -0.36f + 0.05f * kick).Lerp(new Vector3(0.13f, 0.70f, -0.31f), low);
        if (w > 0f) Reach(0, figure * (grip + new Vector3(0f, Lift, 0f)), w, new Vector3(-0.4f, -1f, 0.1f));
        // Carried it points ahead and down, clear of the ground; with the wrist it stays in the fist.
        var turn = Basis.FromEuler(new Vector3(Mathf.Lerp(0.14f * kick, -0.62f, low), Mathf.Lerp(0f, 0.1f, low), Mathf.Lerp(0f, 0.15f, low)));
        var carried = Basis.FromEuler(new Vector3(-0.5f, 0.12f, 0f));
        var basis = figure.Basis.Orthonormalized() * new Basis(carried.GetRotationQuaternion().Slerp(turn.GetRotationQuaternion(), w));
        _crossbow.GlobalTransform = new Transform3D(basis, _handL.GlobalPosition);
        if (w <= 0f) return;
        var spot = CrossbowModel.Trigger;
        if (working)
        {
            float since = _workPhase < StrikePhase ? _workPhase + 1f : _workPhase;
            float crank = Mathf.SmoothStep(0.57f, 0.64f, since) * (1f - Mathf.SmoothStep(CrossbowRules.CrankTo, 1.18f, since));
            float bolt = Mathf.SmoothStep(CrossbowRules.CrankTo, 1.18f, since) * (1f - Mathf.SmoothStep(1.26f, 1.34f, since));
            spot = spot.Lerp(_crossbow.Knob, crank).Lerp(CrossbowModel.BoltEnd, bolt);
        }
        var place = _crossbow.GlobalTransform * spot;
        Reach(1, place, w, new Vector3(0.6f, -1f, 0.5f));
        CrossbowHandGap = w > 0.95f ? _hand.GlobalPosition.DistanceTo(place) : 0f;
    }

    /// <summary>Turns shoulder and elbow so that the hand comes to a place (as near as the arm reaches); the elbow points to <paramref name="pole"/> (the torso's space).</summary>
    void Reach(int i, Vector3 at, float w, Vector3 pole)
    {
        Node3D arm = _arm[i], elbow = _elbow[i], hand = i == 1 ? _hand : _handL;
        var to = arm.GetParent<Node3D>().ToLocal(at) - arm.Position;
        float a = (elbow.Position * arm.Scale).Length(), b = (hand.Position * elbow.Scale * arm.Scale).Length();
        float d = Mathf.Clamp(to.Length(), Mathf.Abs(a - b) + 0.03f, a + b - 0.002f);
        float bend = Mathf.Acos(Mathf.Clamp((d * d - a * a - b * b) / (2f * a * b), -1f, 1f));
        var rest = new Vector3(0f, -(a + b * Mathf.Cos(bend)), -b * Mathf.Sin(bend)).Normalized();
        var dir = to.LengthSquared() < 1e-8f ? Vector3.Down : to.Normalized();
        var turn = rest.Dot(dir) < -0.9999f ? new Quaternion(Vector3.Right, Mathf.Pi) : new Quaternion(rest, dir);
        // Swing the elbow round the line from shoulder to hand towards the pole.
        Vector3 Flat(Vector3 v) => v - dir * v.Dot(dir);
        var now = Flat(turn * Vector3.Down);
        var want = Flat(pole);
        if (now.LengthSquared() > 1e-6f && want.LengthSquared() > 1e-6f) turn = new Quaternion(dir, now.Normalized().SignedAngleTo(want.Normalized(), dir)) * turn;
        var scale = arm.Scale;
        arm.Basis = new Basis(arm.Basis.GetRotationQuaternion().Slerp(turn.Normalized(), w)).Scaled(scale);
        elbow.Rotation = new Vector3(Mathf.Lerp(elbow.Rotation.X, bend, w), 0f, 0f);
    }
}
