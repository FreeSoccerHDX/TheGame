using System.Collections.Generic;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

/// <summary>
/// 0.49 (exploring 3): the hero's own hand in first person: a sleeve and a fist from the lower right edge of the screen, the
/// item of the selected gear slot in it. Since 0.34 the item hung upside down below the edge of the screen, nobody saw it.
/// Child of the camera; the camera looks along −Z. The tools' handles run along −Y from the fist with the striking side at +Z
/// (CharacterModel.BuildHeldModel): the wrist angle 180° holds them upright with the edge ahead, 90° points them forward.
/// A blow swings back, comes down at CharacterModel.StrikePhase (when it hits) and returns; a spear thrusts;
/// walking sways the hand. Bow and crossbow are held with both hands (0.52, FirstPersonRanged52.cs).
/// </summary>
public sealed partial class FirstPersonHand49 : Node3D
{
    /// <summary>One pose: place of the fist (m, from its rest) and angles of the wrist (degrees; X as above, Z = lean to the right).</summary>
    readonly record struct Key(float X, float Y, float Z, float Pitch, float Roll);

    static readonly float[] Phases = { 0f, 0.1f, 0.42f, CharacterModel.StrikePhase, 0.68f, 1f };
    static readonly Key Rest = new(0f, 0f, 0f, 158f, -14f);
    static readonly Key[] Chop = { Rest, Rest, new(0.05f, 0.1f, 0.1f, 196f, 4f), new(0f, 0.04f, -0.1f, 116f, -40f), new(-0.05f, -0.03f, -0.08f, 98f, -62f), Rest };
    static readonly Key Level = new(0f, 0.02f, 0f, 104f, 0f);
    static readonly Key[] Thrust = { Level, Level, new(0.04f, 0.02f, 0.2f, 98f, 0f), new(-0.12f, 0.06f, -0.3f, 92f, 0f), new(-0.1f, 0.05f, -0.24f, 94f, 0f), Level };

    /// <summary>Where the fist rests in front of the camera.</summary>
    static readonly Vector3 At = new(0.3f, -0.235f, -0.66f);

    readonly Node3D _wrist = new() { Name = "Wrist" };
    readonly List<MeshInstance3D> _itemParts = new();
    readonly List<MeshInstance3D> _armParts = new();

    Node3D _fist;
    bool _spear;
    float _walk, _move, _time;

    /// <summary>0.52: the crossbow is spanned (while the hero does not work with it).</summary>
    public bool Loaded { get; set; } = true;
    /// <summary>0.52: the crossbow in the hand (tests).</summary>
    public CrossbowModel Crossbow => _crossbow;
    /// <summary>The item in the hand (tests).</summary>
    public string Item { get; private set; } = "";

    public static FirstPersonHand49 For(CharacterModel model, ItemDef item)
    {
        if (item == null || model?.BuildHeldModel(item) is not { } held) return null;
        var h = new FirstPersonHand49 { Name = "FirstPersonHand", Item = item.Id };
        if (held is CrossbowModel or BowModel) // 0.52
        {
            h.AddRanged(held, model.HandColors);
            h.Pose(0f, false, 0f, 0f);
            return h;
        }
        h._spear = item.ToolClass == "spear";
        h.AddChild(h._wrist);
        float size = h._spear ? 0.8f : item.ToolClass == ToolMakingRules.Rake ? 0.52f : 0.78f; // the rake has the longest handle
        held.Scale = Vector3.One * size;
        h._wrist.AddChild(held);
        h._wrist.AddChild(h._fist = new Node3D { Name = "Fist" });
        h.Collect(held, h._itemParts);
        h.AddArm(model.HandColors);
        h.Pose(0f, false, 0f, 0f);
        return h;
    }

    void Collect(Node node, List<MeshInstance3D> into)
    {
        if (node is MeshInstance3D m)
        {
            m.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
            into.Add(m);
        }
        foreach (var c in node.GetChildren()) Collect(c, into);
    }

    MeshInstance3D Piece(Node3D parent, Mesh mesh, Color color, Vector3 at, Vector3? turn = null, Vector3? scale = null)
    {
        var m = new MeshInstance3D
        {
            Mesh = mesh, MaterialOverride = new StandardMaterial3D { AlbedoColor = color, Roughness = 0.85f }, Position = at, Rotation = turn ?? Vector3.Zero,
            Scale = scale ?? Vector3.One, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        parent.AddChild(m);
        return m;
    }

    /// <summary>A gnome's fist round the handle, the cuff and the sleeve down to the edge of the screen.</summary>
    void AddArm((Color Skin, Color Sleeve) look)
    {
        // The fist turns with the wrist: four fingers round the handle and the thumb on it.
        for (int i = 0; i < 4; i++)
            _armParts.Add(Piece(_fist, new CapsuleMesh { Radius = 0.021f, Height = 0.088f, RadialSegments = 8, Rings = 3 }, look.Skin, new Vector3(0f, 0.045f - i * 0.03f, -0.026f), new Vector3(0f, 0f, Mathf.Pi * 0.5f)));
        _armParts.Add(Piece(_fist, new SphereMesh { Radius = 0.052f, Height = 0.12f, RadialSegments = 10, Rings = 6 }, look.Skin, new Vector3(0.012f, 0f, 0.012f)));
        _armParts.Add(Piece(_fist, new CapsuleMesh { Radius = 0.018f, Height = 0.075f, RadialSegments = 8, Rings = 3 }, look.Skin.Lightened(0.05f), new Vector3(-0.03f, -0.035f, 0.022f), new Vector3(0.5f, 0f, 0.35f)));
        // The forearm keeps its direction (from below right), only its place follows the fist.
        var arm = new Node3D { Name = "Arm", Rotation = new Vector3(0.62f, -0.38f, 0f) };
        AddChild(arm);
        _armParts.Add(Piece(arm, new CylinderMesh { TopRadius = 0.034f, BottomRadius = 0.038f, Height = 0.08f, RadialSegments = 10, Rings = 1 }, look.Skin, new Vector3(0f, -0.005f, 0.075f), new Vector3(Mathf.Pi * 0.5f, 0f, 0f)));
        _armParts.Add(Piece(arm, new CylinderMesh { TopRadius = 0.062f, BottomRadius = 0.062f, Height = 0.035f, RadialSegments = 12, Rings = 1 }, look.Sleeve.Darkened(0.3f), new Vector3(0f, -0.005f, 0.115f), new Vector3(Mathf.Pi * 0.5f, 0f, 0f)));
        _armParts.Add(Piece(arm, new CylinderMesh { TopRadius = 0.085f, BottomRadius = 0.056f, Height = 0.34f, RadialSegments = 12, Rings = 1 }, look.Sleeve, new Vector3(0f, -0.005f, 0.29f), new Vector3(Mathf.Pi * 0.5f, 0f, 0f)));
    }

    static Key Sample(Key[] keys, float phase)
    {
        int i = 0;
        while (i < Phases.Length - 2 && phase >= Phases[i + 1]) i++;
        float u = Mathf.Clamp((phase - Phases[i]) / (Phases[i + 1] - Phases[i]), 0f, 1f);
        u = i == 2 ? u * u : i == 3 ? 1f - (1f - u) * (1f - u) : u * u * (3f - 2f * u); // the blow speeds up into its hit and brakes after it
        var (a, b) = (keys[i], keys[i + 1]);
        return new Key(Mathf.Lerp(a.X, b.X, u), Mathf.Lerp(a.Y, b.Y, u), Mathf.Lerp(a.Z, b.Z, u), Mathf.Lerp(a.Pitch, b.Pitch, u), Mathf.Lerp(a.Roll, b.Roll, u));
    }

    /// <summary>Per frame: the phase of the blow (0..1, <paramref name="working"/>), the hero's speed (m/s).</summary>
    public void Pose(float phase, bool working, float speed, float dt)
    {
        _time += dt;
        _move = Mathf.Lerp(_move, Mathf.Clamp(speed / 4f, 0f, 1f), 1f - Mathf.Exp(-dt * 8f));
        _walk = Mathf.PosMod(_walk + speed * dt * Mathf.Tau / 1.5f, Mathf.Tau * 2f);
        float w = working ? Mathf.Clamp(phase, 0f, 1f) : 0f;
        // Two steps per stride: the hand sinks with each and swings from side to side over both; standing it breathes.
        var sway = new Vector3(Mathf.Sin(_walk * 0.5f) * 0.016f, -Mathf.Abs(Mathf.Sin(_walk * 0.5f)) * 0.018f, 0f) * _move + new Vector3(0f, Mathf.Sin(_time * 1.7f) * 0.0035f, 0f);
        if (Ranged)
        {
            PoseRanged(phase, working, sway, dt);
            return;
        }
        var k = Sample(_spear ? Thrust : Chop, w);
        Position = At + sway + new Vector3(k.X, k.Y, k.Z);
        _wrist.RotationDegrees = new Vector3(k.Pitch, 0f, k.Roll);
    }

    /// <summary>Share (0..1) of the item's (or the arm's) parts whose middle is really on the screen: in front of the near plane and inside the picture (tests).
    /// With bow or crossbow: of the arm that shows more, the other one is out of the picture while it hangs down.</summary>
    public float OnScreen(bool arm = false)
    {
        var parts = arm ? _armParts : _itemParts;
        if (!IsInsideTree() || GetViewport()?.GetCamera3D() is not { } cam || parts.Count == 0) return 0f;
        var screen = cam.GetViewport().GetVisibleRect().Size;
        int seen = 0, most = 0, each = arm && Ranged ? parts.Count / 2 : parts.Count;
        for (int i = 0; i < parts.Count; i++)
        {
            var m = parts[i];
            if (i % each == 0) seen = 0;
            var at = m.GlobalTransform * m.GetAabb().GetCenter();
            if (!m.IsVisibleInTree() || -(cam.GlobalTransform.AffineInverse() * at).Z <= cam.Near) continue;
            if (new Rect2(Vector2.Zero, screen).HasPoint(cam.UnprojectPosition(at))) most = Mathf.Max(most, ++seen);
        }
        return most / (float)each;
    }
}
