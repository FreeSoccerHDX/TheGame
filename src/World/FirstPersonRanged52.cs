using System;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

// 0.52: crossbow and bow in first person. The weapon has its place in the camera's space (it looks along −Z), both fists close round
// their places on it and the sleeves come from the lower edge of the screen. The phases are those of the figure (CharacterModelCrossbow.cs, …Bow.cs).
public sealed partial class FirstPersonHand49
{
    const float CrossbowSize = 0.8f, BowSize = 0.74f;
    const int VX = 0, VY = 1, VZ = 2, VPitch = 3, VYaw = 4, VRoll = 5, ViewChannels = 6;

    static readonly PoseTrack52 XbowView = new(
        //       at     x      y      z      pitch  yaw    roll
        new[] { 0.550f, 0.075f, -0.150f, -0.600f, 0.03f, 0.015f, 0.00f },
        new[] { 0.568f, 0.080f, -0.140f, -0.515f, 0.13f, 0.02f, 0.03f },
        new[] { 0.610f, 0.075f, -0.158f, -0.605f, 0.02f, 0.01f, 0.00f },
        new[] { 0.740f, 0.020f, -0.260f, -0.880f, -0.10f, 0.05f, 0.05f },
        new[] { 0.830f, 0.000f, -0.235f, -0.940f, -0.07f, 0.00f, 0.00f },
        new[] { 0.870f, 0.000f, -0.245f, -0.955f, -0.09f, 0.00f, 0.00f },
        new[] { 0.960f, 0.004f, -0.235f, -0.925f, -0.06f, 0.00f, 0.02f },
        new[] { 1.060f, 0.000f, -0.225f, -0.890f, -0.02f, 0.00f, -0.01f },
        new[] { 1.075f, 0.000f, -0.236f, -0.900f, -0.04f, 0.00f, 0.00f },
        new[] { 1.160f, 0.010f, -0.235f, -0.860f, -0.04f, 0.00f, 0.00f },
        new[] { 1.260f, 0.055f, -0.205f, -0.720f, -0.01f, 0.08f, 0.16f },
        new[] { 1.310f, 0.060f, -0.205f, -0.700f, -0.03f, 0.08f, 0.14f },
        new[] { 1.410f, 0.075f, -0.146f, -0.600f, 0.04f, 0.015f, 0.00f },
        new[] { 1.450f, 0.075f, -0.151f, -0.600f, 0.03f, 0.015f, 0.00f },
        new[] { 1.550f, 0.075f, -0.150f, -0.600f, 0.03f, 0.015f, 0.00f });
    static readonly float[] XbowRest = { 0.09f, -0.185f, -0.61f, 0.0f, 0.09f, 0.06f };

    static readonly PoseTrack52 BowView = new(
        new[] { 0.550f, 0.050f, -0.105f, -0.750f, 0.03f, 0.03f, -0.62f },
        new[] { 0.580f, 0.040f, -0.095f, -0.790f, -0.03f, 0.05f, -0.66f },
        new[] { 0.660f, 0.030f, -0.120f, -0.780f, -0.16f, 0.08f, -0.74f },
        new[] { 0.800f, 0.000f, -0.200f, -0.750f, -0.06f, 0.10f, -1.00f },
        new[] { 1.000f, 0.010f, -0.215f, -0.740f, 0.00f, 0.08f, -0.95f },
        new[] { 1.100f, 0.030f, -0.195f, -0.740f, 0.02f, 0.05f, -0.85f },
        new[] { 1.220f, 0.050f, -0.120f, -0.755f, 0.03f, 0.03f, -0.66f },
        new[] { 1.400f, 0.050f, -0.104f, -0.750f, 0.03f, 0.03f, -0.61f },
        new[] { 1.550f, 0.050f, -0.105f, -0.750f, 0.03f, 0.03f, -0.62f });
    static readonly float[] BowRest = { 0.0f, -0.2f, -0.75f, -0.05f, 0.12f, -0.98f };

    CrossbowModel _crossbow;
    BowModel _bow;
    MeshInstance3D _held;
    readonly Node3D[] _fists = new Node3D[2], _sleeves = new Node3D[2];
    float _work, _string = 1f;

    bool Ranged => _bow != null || _crossbow != null;

    void AddRanged(Node3D held, (Color Skin, Color Sleeve) look)
    {
        (_crossbow, _bow) = (held as CrossbowModel, held as BowModel);
        held.Scale = Vector3.One * (_bow != null ? BowSize : CrossbowSize);
        AddChild(held);
        Collect(held, _itemParts);
        _held = WeaponMeshes52.ShapePart("InHand", _bow != null ? WeaponMeshes52.Arrow : WeaponMeshes52.Bolt, WeaponMeshes52.Materials());
        (_held.Visible, _held.CastShadow) = (false, GeometryInstance3D.ShadowCastingSetting.Off);
        AddChild(_held);
        var skin = new StandardMaterial3D { AlbedoColor = look.Skin, Roughness = 0.8f };
        for (int i = 0; i < 2; i++)
        {
            AddChild(_fists[i] = new Node3D { Name = "Fist" + i });
            var fist = new MeshInstance3D { Mesh = WeaponMeshes52.Fist, MaterialOverride = skin, Scale = new Vector3(i == 1 ? 0.85f : -0.85f, 0.85f, 0.85f), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            _fists[i].AddChild(fist);
            _armParts.Add(fist);
            // Wrist, cuff and sleeve along −Y of the arm.
            AddChild(_sleeves[i] = new Node3D { Name = "Sleeve" + i });
            _armParts.Add(Piece(_sleeves[i], new CylinderMesh { TopRadius = 0.034f, BottomRadius = 0.038f, Height = 0.1f, RadialSegments = 14, Rings = 1 }, look.Skin, new Vector3(0f, -0.07f, 0f)));
            _armParts.Add(Piece(_sleeves[i], new TorusMesh { InnerRadius = 0.034f, OuterRadius = 0.066f, Rings = 18, RingSegments = 10 }, look.Sleeve.Darkened(0.3f), new Vector3(0f, -0.115f, 0f), scale: new Vector3(1f, 1.5f, 1f)));
            _armParts.Add(Piece(_sleeves[i], new CylinderMesh { TopRadius = 0.052f, BottomRadius = 0.09f, Height = 0.5f, RadialSegments = 16, Rings = 1 }, look.Sleeve, new Vector3(0f, -0.365f, 0f)));
        }
    }

    /// <summary>Puts a fist to its place, the sleeve runs from there to the lower edge of the screen.</summary>
    void Grip(int i, CharacterModel.HandSpot spot)
    {
        _fists[i].Transform = new Transform3D(new Basis(spot.Turn), spot.At);
        var elbow = new Vector3(i == 0 ? -0.30f : 0.34f, -0.5f, -0.12f);
        var y = (spot.At - elbow).Normalized();
        var x = Vector3.Right.Cross(y).Cross(y).Normalized();
        _sleeves[i].Transform = new Transform3D(new Basis(x, y, x.Cross(y)), spot.At);
    }

    void PoseRanged(float phase, bool working, Vector3 sway, float dt)
    {
        _work = Mathf.MoveToward(_work, working ? 1f : 0f, dt * 5f);
        float w = _work * _work * (3f - 2f * _work);
        if (working) _rangedPhase = phase;
        float at = _rangedPhase < CharacterModel.StrikePhase ? _rangedPhase + 1f : _rangedPhase;
        Span<float> v = stackalloc float[ViewChannels];
        (_bow != null ? BowView : XbowView).Sample(at, v);
        var rest = _bow != null ? BowRest : XbowRest;
        for (int i = 0; i < ViewChannels; i++) v[i] = Mathf.Lerp(rest[i], v[i], w);
        var size = Vector3.One * (_bow != null ? BowSize : CrossbowSize);
        var basis = Basis.FromEuler(new Vector3(v[VPitch] + sway.Y * 0.7f, v[VYaw] - sway.X * 0.9f, v[VRoll] - sway.X * 1.5f));
        var place = new Transform3D(basis, new Vector3(v[VX], v[VY], v[VZ]) + sway);
        var weapon = new Transform3D(basis.Scaled(size), place.Origin);
        if (_bow != null) PoseBow(at, w, place, weapon);
        else PoseCrossbow(at, w, working, place, weapon, dt);
    }

    float _rangedPhase = CrossbowRules.AimPhase;

    void PoseCrossbow(float at, float w, bool working, Transform3D place, Transform3D weapon, float dt)
    {
        float drawn = CrossbowRules.Drawn(at);
        if (working) _string = drawn >= 1f ? 1f : drawn * w;
        else _string = Loaded ? 1f : Mathf.MoveToward(_string >= 1f ? 0f : _string, 0f, dt * 9f);
        _crossbow.Set(_string, working ? CrossbowRules.HasBolt(at) : Loaded);
        _crossbow.Transform = weapon;
        var b = place.Basis;
        Span<CharacterModel.HandSpot> left = stackalloc CharacterModel.HandSpot[CharacterModel.XPlaces], right = stackalloc CharacterModel.HandSpot[CharacterModel.XPlaces];
        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? -1f : 1f;
            var spots = i == 0 ? left : right;
            spots[CharacterModel.XBelt] = new(new Vector3(side * 0.2f, -0.42f, -0.42f), Fist(i, Vector3.Right, new Vector3(0f, 0.3f, -1f)));
            spots[CharacterModel.XHandle] = new(weapon * CrossbowModel.HandleAt(i, _crossbow.Nock), Fist(i, b.X, b.Z * 0.5f + b.Y));
        }
        left[CharacterModel.XGrip] = left[CharacterModel.XQuiver] = left[CharacterModel.XSeat] = new(place.Origin, Fist(0, b.Z, -b.Y - b.X * 0.8f));
        right[CharacterModel.XGrip] = new(weapon * CrossbowModel.Trigger, Fist(1, b * new Vector3(0f, -0.35f, 1f), b * new Vector3(1f, -0.2f, 0.2f)));
        right[CharacterModel.XQuiver] = new(new Vector3(0.3f, -0.44f, -0.42f), Fist(1, new Vector3(0.1f, 0.9f, 0.3f), Vector3.Right));
        right[CharacterModel.XSeat] = new(weapon * (CrossbowModel.BoltSeat + new Vector3(0f, 0f, -CharacterModel.BoltBehind)), Fist(1, b.Z, b.Y * 0.8f + b.X));
        var l = CharacterModel.On(CharacterModel.XbowLeft, at, left);
        var r = CharacterModel.On(CharacterModel.XbowRight, at, right);
        l = new(left[CharacterModel.XGrip].At.Lerp(l.At, w), left[CharacterModel.XGrip].Turn.Slerp(l.Turn, w));
        r = new(right[CharacterModel.XGrip].At.Lerp(r.At, w), right[CharacterModel.XGrip].Turn.Slerp(r.Turn, w));
        Grip(0, l);
        Grip(1, r);
        ShowHeld(w > 0.9f && at >= CharacterModel.BoltTaken && at < CrossbowRules.BoltOn, r, CharacterModel.BoltBehind);
        CharacterModel.MoveClaws(_crossbow, at, w > 0.9f, weapon, Vector3.Down, l.At, r.At);
    }

    void PoseBow(float at, float w, Transform3D place, Transform3D weapon)
    {
        float pull = CharacterModel.DrawShare(at) * w;
        _bow.Set(pull + CharacterModel.Twang(at) * w, w > 0.5f && at >= CharacterModel.ArrowOn);
        _bow.Transform = weapon;
        var b = place.Basis;
        Grip(0, new(place.Origin, Fist(0, b.Y, b * new Vector3(-0.75f, 0f, 0.65f))));
        Span<CharacterModel.HandSpot> right = stackalloc CharacterModel.HandSpot[CharacterModel.BPlaces];
        var nock = weapon * (_bow.Nock + new Vector3(0f, 0f, 0.02f));
        right[CharacterModel.BNock] = new(nock, Fist(1, b.Y, b * new Vector3(0.8f, 0f, 0.6f)));
        right[CharacterModel.BLay] = new(nock, Fist(1, b.Z, b * new Vector3(1f, 0.35f, 0f)));
        right[CharacterModel.BFly] = new(new Vector3(0.24f, -0.17f, -0.3f), Fist(1, new Vector3(0.1f, 1f, 0.2f), new Vector3(1f, 0f, 0.3f)));
        right[CharacterModel.BQuiver] = new(new Vector3(0.3f, -0.44f, -0.42f), Fist(1, new Vector3(0.1f, 0.9f, 0.3f), Vector3.Right));
        var r = CharacterModel.On(CharacterModel.BowRight, at, right);
        // At rest the right hand hangs down out of the picture.
        r = new(right[CharacterModel.BQuiver].At.Lerp(r.At, w), right[CharacterModel.BQuiver].Turn.Slerp(r.Turn, w));
        Grip(1, r);
        ShowHeld(w > 0.6f && at >= CharacterModel.ArrowTaken && at < CharacterModel.ArrowOn, r, 0.015f);
    }

    void ShowHeld(bool shown, CharacterModel.HandSpot hand, float nockAbove)
    {
        if (_held.Visible != shown) _held.Visible = shown;
        if (!shown) return;
        float size = _bow != null ? BowSize : CrossbowSize;
        var turn = new Basis(hand.Turn) * new Basis(Vector3.Right, -Mathf.Pi / 2f);
        _held.Transform = new Transform3D(turn.Scaled(Vector3.One * size), hand.At + new Basis(hand.Turn).Y * (nockAbove * size));
    }

    /// <summary>The turn of a fist (WeaponMeshes52.Fist: the back of the hand at +X, mirrored for the left one).</summary>
    static Quaternion Fist(int hand, Vector3 bar, Vector3 back)
    {
        var y = bar.Normalized();
        var x = (back - y * back.Dot(y)).Normalized() * (hand == 1 ? 1f : -1f);
        return new Basis(x, y, x.Cross(y)).Orthonormalized().GetRotationQuaternion();
    }
}
