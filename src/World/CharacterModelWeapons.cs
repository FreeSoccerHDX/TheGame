using Godot;

namespace ModularSandbox.World;

// 0.14 combat: weapons in the hero's right hand (same convention as the tools: the handle runs along -Y
// from the wrist, the striking end points to +Z). The swing uses the axe keys.
public partial class CharacterModel
{
    static readonly Color ClubHead = new(0.5f, 0.35f, 0.2f);
    static readonly Color Flint = new(0.36f, 0.38f, 0.44f);
    static readonly Color Fur = new(0.55f, 0.5f, 0.44f);

    /// <summary>Holzkeule: a short grip and a thick knotted head.</summary>
    Node3D BuildClub()
    {
        var root = new Node3D { Name = "Club" };
        Part(root, new CylinderMesh { TopRadius = 0.022f, BottomRadius = 0.03f, Height = 0.5f, RadialSegments = 6, Rings = 1 }, Wood, 0f, -0.2f, 0f);
        Part(root, new CapsuleMesh { Radius = 0.075f, Height = 0.28f, RadialSegments = 8, Rings = 3 }, ClubHead, 0f, -0.52f, 0.01f);
        Part(root, new SphereMesh { Radius = 0.03f, Height = 0.06f, RadialSegments = 6, Rings = 3 }, WoodDark, 0.05f, -0.5f, 0.05f);
        Part(root, new SphereMesh { Radius = 0.028f, Height = 0.056f, RadialSegments = 6, Rings = 3 }, WoodDark, -0.05f, -0.58f, 0.04f);
        return root;
    }

    /// <summary>Speer: a long shaft held near its middle, a flint point at the far end (+Z after the strike).</summary>
    Node3D BuildSpear()
    {
        var root = new Node3D { Name = "Spear" };
        Part(root, new CylinderMesh { TopRadius = 0.018f, BottomRadius = 0.018f, Height = 1.6f, RadialSegments = 6, Rings = 1 }, Wood, 0f, -0.35f, 0f);
        Part(root, new CylinderMesh { TopRadius = 0.026f, BottomRadius = 0.026f, Height = 0.18f, RadialSegments = 6, Rings = 1 }, Fur, 0f, 0f, 0f);
        Part(root, new CylinderMesh { TopRadius = 0.0f, BottomRadius = 0.045f, Height = 0.2f, RadialSegments = 4, Rings = 1 }, Flint, 0f, -1.24f, 0f,
            rotation: new Vector3(Mathf.Pi, 0f, 0f), scale: new Vector3(1f, 1f, 0.45f));
        Part(root, new CylinderMesh { TopRadius = 0.024f, BottomRadius = 0.024f, Height = 0.05f, RadialSegments = 6, Rings = 1 }, Cord, 0f, -1.13f, 0f);
        return root;
    }
}
