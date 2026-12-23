using System;
using Godot;

namespace Gnomeworks.World;

// 0.46 late towers in the gnome style. Kanonenturm (2×2): a squat masonry drum with brass bands, a deck with battlements and
// a cannon on a turntable ("Turret", turned to its target by BuildingViewLate46.cs; barrel along -Z), the gunner is "Guard".
// Teslaturm (2×2): an iron lattice on a stone foot, a mast with copper windings and a brass ball; the glowing rings ("Coil")
// shine only while it has power. No two faces lie closer than 1 cm in one plane.
public static partial class DefenseModels
{
    static StandardMaterial3D _brass46, _copper46, _coilOn46, _coilOff46, _black46;
    static StandardMaterial3D Brass46 => Mat(ref _brass46, new Color(0.80f, 0.62f, 0.27f), 0.45f);
    static StandardMaterial3D Copper46 => Mat(ref _copper46, new Color(0.70f, 0.40f, 0.25f), 0.5f);
    static StandardMaterial3D Black46 => Mat(ref _black46, new Color(0.10f, 0.10f, 0.12f), 0.6f);
    public static StandardMaterial3D CoilOn46 => _coilOn46 ??= new StandardMaterial3D
    {
        AlbedoColor = new Color(0.45f, 0.9f, 1f), EmissionEnabled = true, Emission = new Color(0.3f, 0.8f, 1f), EmissionEnergyMultiplier = 1.8f, Roughness = 0.4f,
    };
    public static StandardMaterial3D CoilOff46 => Mat(ref _coilOff46, new Color(0.24f, 0.32f, 0.36f), 0.5f);

    public const string TurretName = "Turret", CoilName = "Coil";

    /// <summary>Height of the cannon's barrel and of the ball of the Teslaturm over the ground (m).</summary>
    public const float CannonHeight = 5.55f, TeslaHeight = 7.35f;

    static Node3D CannonTower()
    {
        var root = Look48.CannonTowerBody(); // 0.48
        // The cannon on its turntable.
        var turret = new Node3D { Name = TurretName, Position = new Vector3(0, 4.82f, 0) };
        root.AddChild(turret);
        Cyl(turret, 0.52f, 0.56f, 0.1f, Brass46, new Vector3(0, 0.05f, 0), null, 16);
        foreach (float x in new[] { -0.25f, 0.25f }) Box(turret, new Vector3(0.1f, 0.62f, 0.7f), Beam, new Vector3(x, 0.4f, 0.02f));
        Cyl(turret, 0.07f, 0.07f, 0.7f, Iron, new Vector3(0, 0.66f, 0), new Vector3(0, 0, 90), 8);
        var tilt = new Vector3(-90 + 6, 0, 0); // the muzzle a little up
        Cyl(turret, 0.145f, 0.2f, 1.5f, Black46, new Vector3(0, 0.74f, -0.4f), tilt, 12);
        Cyl(turret, 0.19f, 0.19f, 0.14f, Brass46, new Vector3(0, 0.812f, -1.09f), tilt, 12);
        Cyl(turret, 0.222f, 0.222f, 0.12f, Brass46, new Vector3(0, 0.69f, 0.1f), tilt, 12);
        Cyl(turret, 0.05f, 0.21f, 0.18f, Black46, new Vector3(0, 0.65f, 0.43f), new Vector3(90 + 6, 0, 0), 12);
        // Balls beside the gunner.
        foreach (var (x, y, z) in new[] { (0.62f, 4.92f, 0.42f), (0.45f, 4.92f, 0.6f), (0.56f, 5.08f, 0.53f) })
            root.AddChild(new MeshInstance3D { Mesh = new SphereMesh { Radius = 0.12f, Height = 0.24f, RadialSegments = 8, Rings = 4 }, MaterialOverride = Black46, Position = new Vector3(x, y, z) });
        // The gunner: a leather apron, goggles and a ramrod.
        var guard = new Node3D { Name = "Guard", Position = new Vector3(-0.5f, 4.8f, 0.55f), Visible = false };
        root.AddChild(guard);
        Cyl(guard, 0.15f, 0.19f, 0.7f, Cloth, new Vector3(0, 0.36f, 0), null, 8);
        Box(guard, new Vector3(0.22f, 0.42f, 0.06f), Beam, new Vector3(0, 0.34f, -0.17f));
        guard.AddChild(new MeshInstance3D { Mesh = new SphereMesh { Radius = 0.15f, Height = 0.3f, RadialSegments = 10, Rings = 6 }, MaterialOverride = Skin, Position = new Vector3(0, 0.84f, 0) });
        Box(guard, new Vector3(0.24f, 0.07f, 0.06f), Brass46, new Vector3(0, 0.88f, -0.13f));
        Cyl(guard, 0.03f, 0.17f, 0.3f, Roof, new Vector3(0, 1.08f, 0.02f), null, 8);
        Cyl(guard, 0.02f, 0.02f, 1.2f, Stake, new Vector3(0.24f, 0.6f, -0.08f), null, 6);
        BakeLater("cannon_tower/" + TurretName, turret);
        BakeLater("cannon_tower/Guard", guard);
        return root;
    }

    static Node3D TeslaTower()
    {
        var root = new Node3D();
        // Foot: a stone slab, a brass machine box with a dial, cables.
        Box(root, new Vector3(1.9f, 0.7f, 1.9f), StoneDark, new Vector3(0, -0.05f, 0));
        Box(root, new Vector3(1.64f, 0.2f, 1.64f), StoneMid, new Vector3(0, 0.39f, 0));
        Box(root, new Vector3(0.8f, 0.66f, 0.34f), Brass46, new Vector3(0, 0.82f, -0.52f));
        Cyl(root, 0.17f, 0.17f, 0.06f, StoneLight, new Vector3(0, 0.9f, -0.7f), new Vector3(90, 0, 0), 14);
        Box(root, new Vector3(0.03f, 0.14f, 0.03f), Black46, new Vector3(0.03f, 0.94f, -0.745f), new Vector3(0, 0, -35));
        // Four iron legs leaning in, three rings of struts.
        const float top = 4.2f, foot = 0.72f, head = 0.3f;
        foreach (float sx in new[] { -1f, 1f })
            foreach (float sz in new[] { -1f, 1f })
                Strut(root, new Vector3(sx * foot, 0.45f, sz * foot), new Vector3(sx * head, top, sz * head), 0.055f, Iron);
        for (int k = 0; k < 3; k++)
        {
            float y = 1.35f + k * 1.1f, r = Mathf.Lerp(foot, head, (y - 0.45f) / (top - 0.45f)), y2 = y + 0.95f, r2 = Mathf.Lerp(foot, head, (y2 - 0.45f) / (top - 0.45f));
            for (int side = 0; side < 4; side++)
            {
                var face = new Node3D { RotationDegrees = new Vector3(0, side * 90, 0) };
                root.AddChild(face);
                Box(face, new Vector3(r * 2f, 0.07f, 0.05f), Iron, new Vector3(0, y, -r));
                Strut(face, new Vector3(-r, y, -r), new Vector3(r2, y2, -r2), 0.026f, Copper46);
            }
        }
        // Head: a brass plate, the mast with windings, a ball.
        Cyl(root, 0.52f, 0.42f, 0.18f, Brass46, new Vector3(0, top + 0.06f, 0), null, 14);
        Cyl(root, 0.15f, 0.2f, 2.75f, Black46, new Vector3(0, top + 1.45f, 0), null, 12);
        for (int i = 0; i < 6; i++)
            root.AddChild(new MeshInstance3D { Mesh = new TorusMesh { InnerRadius = 0.2f, OuterRadius = 0.34f - i * 0.015f, Rings = 16, RingSegments = 6 }, MaterialOverride = Copper46, Position = new Vector3(0, top + 0.42f + i * 0.2f, 0) });
        Cyl(root, 0.3f, 0.2f, 0.12f, Brass46, new Vector3(0, top + 2.68f, 0), null, 14);
        root.AddChild(new MeshInstance3D { Mesh = new SphereMesh { Radius = 0.36f, Height = 0.72f, RadialSegments = 16, Rings = 8 }, MaterialOverride = Brass46, Position = new Vector3(0, TeslaHeight - 0.05f, 0) });
        // The part that glows with power.
        var coil = new Node3D { Name = CoilName };
        root.AddChild(coil);
        foreach (var (y, r) in new[] { (top + 1.78f, 0.46f), (top + 2.1f, 0.38f), (top + 2.4f, 0.3f) })
            coil.AddChild(new MeshInstance3D { Mesh = new TorusMesh { InnerRadius = r - 0.07f, OuterRadius = r, Rings = 20, RingSegments = 6 }, MaterialOverride = CoilOff46, Position = new Vector3(0, y, 0) });
        BakeGroup("tesla_tower", root, new[] { CoilName });
        return root;
    }

    /// <summary>A round bar between two points.</summary>
    static void Strut(Node3D parent, Vector3 a, Vector3 b, float radius, Material mat)
    {
        var d = b - a;
        var mi = Cyl(parent, radius, radius, d.Length(), mat, (a + b) * 0.5f, null, 6);
        mi.Quaternion = new Quaternion(Vector3.Up, d.Normalized());
    }
}
