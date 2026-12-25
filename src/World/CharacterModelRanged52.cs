using System;
using Godot;

namespace Gnomeworks.World;

/// <summary>A pose over time: channels between keys on smooth curves that never overshoot a key (monotone cubic), so nothing jumps.</summary>
public sealed class PoseTrack52
{
    readonly float[] _at;
    readonly float[][] _keys, _slope;

    /// <summary>Rows: time first, then the channels.</summary>
    public PoseTrack52(params float[][] rows)
    {
        int n = rows.Length, channels = rows[0].Length - 1;
        _at = new float[n];
        (_keys, _slope) = (new float[n][], new float[n][]);
        for (int i = 0; i < n; i++)
        {
            _at[i] = rows[i][0];
            _keys[i] = rows[i][1..];
            _slope[i] = new float[channels];
        }
        for (int c = 0; c < channels; c++)
            for (int i = 1; i < n - 1; i++)
            {
                float d0 = (_keys[i][c] - _keys[i - 1][c]) / (_at[i] - _at[i - 1]), d1 = (_keys[i + 1][c] - _keys[i][c]) / (_at[i + 1] - _at[i]);
                if (d0 * d1 <= 0f) continue; // a turning point: rests for a moment
                float h0 = _at[i] - _at[i - 1], h1 = _at[i + 1] - _at[i], w0 = 2f * h1 + h0, w1 = h1 + 2f * h0;
                _slope[i][c] = (w0 + w1) / (w0 / d0 + w1 / d1);
            }
    }

    public void Sample(float at, Span<float> pose)
    {
        int i = 0;
        while (i < _at.Length - 2 && at >= _at[i + 1]) i++;
        float h = _at[i + 1] - _at[i], u = Mathf.Clamp((at - _at[i]) / h, 0f, 1f), u2 = u * u, u3 = u2 * u;
        float[] a = _keys[i], b = _keys[i + 1], sa = _slope[i], sb = _slope[i + 1];
        for (int c = 0; c < a.Length; c++)
            pose[c] = (2f * u3 - 3f * u2 + 1f) * a[c] + (u3 - 2f * u2 + u) * h * sa[c] + (3f * u2 - 2f * u3) * b[c] + (u3 - u2) * h * sb[c];
    }
}

// 0.52 (wish of the user: crossbow and bow look and move well): the two ranged weapons lead, the figure follows. A weapon has its
// place in the figure's space (carried at his left side, or on the track of its shot); shoulders, elbows, hips, knees and feet
// are solved so that both fists close round their places on it. CharacterModelCrossbow.cs and CharacterModelBow.cs have the tracks.
public partial class CharacterModel
{
    /// <summary>Channels of a ranged pose: turns of torso, hips and head (radians), how deep he crouches, the left foot (m, from its place),
    /// both feet apart, and the weapon in the figure's space (feet at the origin, looking along −Z).</summary>
    const int PTorsoX = 0, PTorsoY = 1, PTorsoZ = 2, PHipsY = 3, PHeadX = 4, PHeadY = 5, PHeadZ = 6, PCrouch = 7, PFootX = 8, PFootY = 9, PFootZ = 10, PStance = 11,
        PX = 12, PY = 13, PZ = 14, PPitch = 15, PYaw = 16, PRoll = 17, PoseChannels = 18;

    /// <summary>Place and turn of a fist in the figure's space.</summary>
    internal readonly record struct HandSpot(Vector3 At, Quaternion Turn);

    /// <summary>A hand moves from place to place: rests at <c>Place</c> from <c>From</c> to <c>To</c>, then on its way to the next one it is lifted by <c>Arc</c>.</summary>
    internal readonly record struct Stay(float From, float To, int Place, float ArcX = 0f, float ArcY = 0f, float ArcZ = 0f);

    Node3D _hips;
    MeshInstance3D _quiver, _inHand;
    StandardMaterial3D[] _weaponMaterials;
    Transform3D _space; // the figure's space in the world, with his size
    bool _levelled;

    StandardMaterial3D[] WeaponMaterials => _weaponMaterials ??= WeaponMeshes52.Materials(WithXray);
    bool HoldsRanged => _activeTool != null && (_activeTool == _bow || _activeTool == _crossbow);

    /// <summary>The most his arms had to grow to reach their places since it was last set to 1 (tests).</summary>
    public float ArmStretch { get; set; } = 1f;
    /// <summary>Distance (m) between each hand and its place on the weapon (tests; 0 when nothing is held).</summary>
    public float HandGapLeft { get; private set; }
    public float HandGapRight { get; private set; }
    /// <summary>The hands in the world (tests).</summary>
    public (Vector3 Left, Vector3 Right) Hands => (_handL.GlobalPosition, _hand.GlobalPosition);
    /// <summary>The weapon he holds with both hands, or null (tests).</summary>
    public Node3D Ranged => HoldsRanged ? _activeTool : null;

    /// <summary>The quiver on his belt, in front of the right hip: clear of cape, wings, backpack and the swinging arm.</summary>
    void ShowQuiver(bool shown)
    {
        if (!shown && _quiver == null) return;
        if (_quiver == null)
        {
            _quiver = WeaponMeshes52.ShapePart("Quiver", WeaponMeshes52.Quiver, WeaponMaterials);
            _torso.AddChild(_quiver);
            _inHand = new MeshInstance3D { Name = "InHand", Visible = false };
            _hand.AddChild(_inHand);
        }
        _quiver.Visible = shown;
        _quiver.Transform = QuiverPlace();
        if (!shown)
        {
            _inHand.Visible = false;
            return;
        }
        var mesh = _toolClass == "bow" ? WeaponMeshes52.Arrow : WeaponMeshes52.Bolt;
        if (_inHand.Mesh == mesh) return;
        _inHand.Mesh = mesh;
        for (int i = 0; i < 2; i++) _inHand.SetSurfaceOverrideMaterial(i, WeaponMaterials[i]);
    }

    /// <summary>Place of the quiver (mouth) in the torso's space.</summary>
    Transform3D QuiverPlace()
    {
        float belly = _skin.Factor(Net.SkinSlot.Belly);
        const float a = 0.72f; // from the front to his right
        var at = new Vector3(Mathf.Sin(a) * (0.29f * belly + 0.05f), 0.565f, -Mathf.Cos(a) * (0.255f * belly + 0.05f)) - TorsoPivot;
        return new Transform3D(Basis.FromEuler(new Vector3(-0.12f, 0f, -0.3f)) * new Basis(Vector3.Up, -a), at);
    }

    /// <summary>The turn of a fist: the bar in it runs along <paramref name="bar"/>, the back of the hand points to <paramref name="back"/>.</summary>
    static Quaternion Fist(int hand, Vector3 bar, Vector3 back)
    {
        var y = bar.Normalized();
        var b = (back - y * back.Dot(y)).Normalized();
        var local = new Vector3(hand == 1 ? 1f : -1f, 0f, 0.35f).Normalized();
        var from = new Basis(local, Vector3.Up, local.Cross(Vector3.Up));
        return (new Basis(b, y, b.Cross(y)) * from.Transposed()).Orthonormalized().GetRotationQuaternion();
    }

    static float Ease(float from, float to, float x)
    {
        float u = Mathf.Clamp((x - from) / (to - from), 0f, 1f);
        return u * u * u * (u * (6f * u - 15f) + 10f);
    }

    /// <summary>The place of a hand at a time of its way.</summary>
    internal static HandSpot On(Stay[] way, float at, ReadOnlySpan<HandSpot> places)
    {
        int i = 0;
        while (i < way.Length - 1 && at >= way[i + 1].From) i++;
        var a = places[way[i].Place];
        if (at <= way[i].To || i == way.Length - 1) return a;
        var b = places[way[i + 1].Place];
        float u = Ease(way[i].To, way[i + 1].From, at), up = Mathf.Sin(u * Mathf.Pi);
        return new HandSpot(a.At.Lerp(b.At, u) + new Vector3(way[i].ArcX, way[i].ArcY, way[i].ArcZ) * up, a.Turn.Slerp(b.Turn, u));
    }

    /// <summary>Body and legs of a ranged pose; the arms follow with <see cref="Hold"/>.</summary>
    void StandRanged(ReadOnlySpan<float> p, float w)
    {
        float size = _skin.Factor(Net.SkinSlot.Height), stand = w * (1f - _move);
        _body.Position += new Vector3(0f, -p[PCrouch] * size * w, 0f);
        _hips.Rotation = new Vector3(0f, p[PHipsY] * stand, 0f);
        _torso.Rotation += new Vector3(p[PTorsoX], p[PTorsoY] + p[PHipsY] * (1f - _move * w), p[PTorsoZ]) * w - _hips.Rotation;
        _head.Rotation += new Vector3(p[PHeadX], p[PHeadY], p[PHeadZ]) * w;
        // The beard hangs down and a little away from the stock.
        _beard.Rotation = new Vector3(_beardLean - 0.8f * _head.Rotation.X + 0.55f * p[PTorsoX] * -w, 0f, -p[PHeadZ] * w * 1.6f);
        if (stand <= 0.001f)
        {
            if (_levelled) LevelFeet();
            return;
        }
        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? -1f : 1f;
            var foot = new Vector3(side * 0.125f, 0f, side * p[PStance]);
            if (i == 0) foot += new Vector3(p[PFootX], p[PFootY], p[PFootZ]);
            var hip = new Vector3(side * 0.125f, 0.4f, 0f).Rotated(Vector3.Up, _hips.Rotation.Y) + new Vector3(0f, -p[PCrouch] - 0.012f, 0f);
            var to = (foot - hip).Rotated(Vector3.Up, -_hips.Rotation.Y);
            const float a = 0.16f, b = 0.24f;
            float d = Mathf.Clamp(to.Length(), 0.12f, a + b - 0.0005f);
            float bend = Mathf.Acos(Mathf.Clamp((d * d - a * a - b * b) / (2f * a * b), -1f, 1f));
            var rest = new Vector3(0f, -(a + b * Mathf.Cos(bend)), b * Mathf.Sin(bend)).Normalized();
            _leg[i].Quaternion = _leg[i].Quaternion.Slerp(new Quaternion(rest, to.Normalized()), stand);
            _knee[i].Rotation = new Vector3(Mathf.Lerp(_knee[i].Rotation.X, -bend, stand), 0f, 0f);
            LevelFoot(i, stand);
        }
        _levelled = true;
    }

    void LevelFeet()
    {
        for (int i = 0; i < 2; i++) LevelFoot(i, 0f);
        _levelled = false;
    }

    /// <summary>Turns the foot at the ankle so that the sole lies flat.</summary>
    void LevelFoot(int i, float w)
    {
        float tilt = w <= 0f ? 0f : -(_leg[i].Basis * _knee[i].Basis).GetEuler().X * w;
        foreach (var child in _knee[i].GetChildren())
            if (child is Node3D n && n.Name.ToString().Contains("oot")) n.Rotation = new Vector3(tilt, 0f, 0f);
    }

    /// <summary>Brings a fist to its place.</summary>
    void Hold(int i, HandSpot spot, float w, Vector3 pole)
    {
        if (w <= 0f) return;
        Reach(i, _space * spot.At, w, _space.Basis.Orthonormalized() * pole);
        var hand = i == 1 ? _hand : _handL;
        var turn = ((_elbow[i].GlobalBasis.Orthonormalized().Inverse() * _space.Basis.Orthonormalized()).GetRotationQuaternion() * spot.Turn).Normalized();
        hand.Quaternion = hand.Quaternion.Normalized().Slerp(turn, w);
        float gap = w > 0.95f ? hand.GlobalPosition.DistanceTo(_space * spot.At) : 0f;
        if (i == 1) HandGapRight = gap;
        else HandGapLeft = gap;
    }

    /// <summary>
    /// Turns shoulder and elbow so that the hand comes to a place; the elbow points to <paramref name="pole"/> (world). A very big
    /// belly or head keeps the weapon away from him: then his arms grow a little instead of letting go.
    /// </summary>
    void Reach(int i, Vector3 at, float w, Vector3 pole)
    {
        Node3D arm = _arm[i], elbow = _elbow[i], hand = i == 1 ? _hand : _handL;
        var parent = arm.GetParent<Node3D>();
        var to = parent.ToLocal(at) - arm.Position;
        pole = (parent.GlobalBasis.Orthonormalized().Inverse() * pole).Normalized();
        float a = elbow.Position.Length(), b = hand.Position.Length();
        float grow = Mathf.Clamp(to.Length() / (a + b - 0.004f), 1f, 1.6f);
        if (w > 0.95f) ArmStretch = Mathf.Max(ArmStretch, grow);
        a *= grow;
        b *= grow;
        float d = Mathf.Clamp(to.Length(), Mathf.Abs(a - b) + 0.03f, a + b - 0.0005f);
        float bend = Mathf.Acos(Mathf.Clamp((d * d - a * a - b * b) / (2f * a * b), -1f, 1f));
        var rest = new Vector3(0f, -(a + b * Mathf.Cos(bend)), -b * Mathf.Sin(bend)).Normalized();
        var dir = to.LengthSquared() < 1e-8f ? Vector3.Down : to.Normalized();
        // A frame of the line from shoulder to hand and the side of the elbow, once at rest and once as wanted.
        static Basis Frame(Vector3 along, Vector3 elbowSide)
        {
            var s = (elbowSide - along * elbowSide.Dot(along)).Normalized();
            return new Basis(along, s, along.Cross(s));
        }
        var turn = (Frame(dir, pole) * Frame(rest, bend < 0.02f ? Vector3.Back : Vector3.Down).Transposed()).Orthonormalized().GetRotationQuaternion();
        arm.Basis = new Basis(arm.Basis.Orthonormalized().GetRotationQuaternion().Slerp(turn, w)).Scaled(Vector3.One * Mathf.Lerp(1f, grow, w));
        elbow.Rotation = new Vector3(Mathf.Lerp(elbow.Rotation.X, bend, w), 0f, 0f);
    }

    /// <summary>The bolt or arrow between the quiver and the weapon: held a little below its nock.</summary>
    void ShowInHand(bool shown, float nockAbove)
    {
        if (_inHand.Visible != shown) _inHand.Visible = shown;
        if (shown) _inHand.Transform = new Transform3D(new Basis(Vector3.Right, -Mathf.Pi / 2f), new Vector3(0f, nockAbove, 0f));
    }

    /// <summary>Figure's space of this frame and the weapon carried at the left side, swinging with his steps.</summary>
    Transform3D CarryRanged(Vector3 at, Vector3 turn)
    {
        float size = _skin.Factor(Net.SkinSlot.Height), wide = Mathf.Max(0f, _skin.Factor(Net.SkinSlot.Belly) - 1f);
        _space = GlobalTransform.Orthonormalized() * new Transform3D(Basis.FromScale(Vector3.One * size), new Vector3(0f, Lift, 0f));
        float s = Mathf.Sin(_phase), c = Mathf.Cos(_phase), breath = Mathf.Sin(_time * 1.9f);
        at += new Vector3(-0.3f * wide, 0.004f * breath * (1f - _move) + (Mathf.Abs(c) - 1f) * 0.045f * _move + 0.03f * _run, -0.045f * s * _move);
        return new Transform3D(Basis.FromEuler(turn + new Vector3(0.05f * s * _move + 0.1f * _run, 0.05f * s * _move, 0f)), at);
    }

    static Transform3D WeaponOf(ReadOnlySpan<float> p) => new(Basis.FromEuler(new Vector3(p[PPitch], p[PYaw], p[PRoll])), new Vector3(p[PX], p[PY], p[PZ]));

    /// <summary>From carrying to the pose of the shot, in a small arc away from the body.</summary>
    static Transform3D Between(Transform3D a, Transform3D b, float w) =>
        new(new Basis(a.Basis.GetRotationQuaternion().Slerp(b.Basis.GetRotationQuaternion(), w)), a.Origin.Lerp(b.Origin, w) + new Vector3(-0.05f, 0f, -0.12f) * (4f * w * (1f - w)));
}
