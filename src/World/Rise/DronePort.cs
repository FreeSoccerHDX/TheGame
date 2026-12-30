using System;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

static partial class Look48
{
    /// <summary>0.52.1: the model for every look, null = not drawn anew. Its model number is 936.</summary>
    static Func<Look, Node3D> DronePortRise => DronePortLevels;

    static readonly StandardMaterial3D DronePad = Metal(0.36f, 0.37f, 0.40f), DroneGlow = new()
    {
        AlbedoColor = new Color(0.55f, 0.95f, 1f), EmissionEnabled = true, Emission = new Color(0.30f, 0.85f, 1f), EmissionEnergyMultiplier = 1.8f,
    };

    /// <summary>
    /// The drone port (7 × 6): four pads on a plank deck, a boarded hangar and a mast; six pads, a brick hangar and a brass control tower;
    /// eight pads, a hangar of two storeys and a tall tower. The pads lie where DroneRules.PadLocal says, their tops at
    /// DroneRules.PadHeight; nothing may stand over them.
    /// </summary>
    static Node3D DronePortLevels(Look k)
    {
        var rng = Start(936);
        var root = new Node3D();
        int drones = Mathf.Min(DroneRules.MaxDrones, DroneRules.BaseDrones + DroneRules.DronesPerLevel * k.Step);
        if (k.Step <= 0) DroneCamp(root, rng);
        else if (k.Step == 1) DroneHangar(root, rng);
        else DroneStation(root, rng);
        for (int i = 0; i < drones; i++)
        {
            var (x, z) = DroneRules.PadLocal(i);
            Cyl(root, 0.66f, 0.66f, 0.2f, k.Step <= 0 ? Copper : Brass, new Vector3(x, 0.42f, z), null, 20);
            Cyl(root, 0.58f, 0.58f, 0.28f, DronePad, new Vector3(x, 0.46f, z), null, 20); // its top carries the skids
            Ring(root, 0.40f, 0.46f, DroneGlow, new Vector3(x, 0.6f, z));
        }
        return root;
    }

    /// <summary>A deck of planks (top at 0.36) from z0 to z1 with an edge beam and a step at the front.</summary>
    static void DroneDeck(Node3D root, float w, float z0, float z1, Material edge, Material body, Random rng)
    {
        float d = z1 - z0, mid = (z0 + z1) / 2;
        Box(root, w - 0.06f, 0.26f, d - 0.06f, body, new Vector3(0, 0.13f, mid));
        int n = Mathf.RoundToInt(w / 0.5f);
        for (int i = 0; i < n; i++) Box(root, w / n - 0.02f, 0.1f, d - 0.1f, Pick(rng, Boards), new Vector3(-w / 2 + (i + 0.5f) * w / n, 0.31f - i % 2 * 0.006f, mid));
        foreach (float s in new[] { -1f, 1f }) Box(root, 0.12f, 0.2f, d, edge, new Vector3(s * (w / 2 - 0.05f), 0.32f, mid));
        foreach (float s in new[] { -1f, 1f }) Box(root, w / 2 - 0.6f, 0.2f, 0.12f, edge, new Vector3(s * (w / 4 + 0.27f), 0.32f, z0 + 0.05f));
        Box(root, 1.1f, 0.17f, 0.24f, StoneLight, new Vector3(0, 0.085f, z0 - 0.1f));
    }

    /// <summary>A barrel roof along X with brass hoops over a hall; its axis at height y.</summary>
    static void DroneVault(Node3D root, float x, float y, float z, float len, float r, int hoops, Material skin, Material hoop)
    {
        Cyl(root, r, r, len, skin, new Vector3(x, y, z), new Vector3(0, 0, 90), 24);
        for (int i = 0; i < hoops; i++) Cyl(root, r + 0.05f, r + 0.05f, 0.1f, hoop, new Vector3(x - len / 2 + 0.06f + i * (len - 0.12f) / (hoops - 1), y, z), new Vector3(0, 0, 90), 24);
    }

    /// <summary>A wide dark gate with a rolling door half up, in a frame; origin at its foot in the wall.</summary>
    static void DroneGate(Node3D face, float w, float h, Material frame)
    {
        Box(face, w, h, 0.08f, Dark, new Vector3(0, h / 2, -0.02f));
        for (int i = 0; i < 3; i++) Box(face, w, 0.13f, 0.06f, i % 2 == 0 ? Steel : DronePad, new Vector3(0, h - 0.07f - i * 0.135f, -0.055f));
        foreach (float s in new[] { -1f, 1f }) Box(face, 0.14f, h, 0.18f, frame, new Vector3(s * (w / 2 + 0.05f), h / 2, -0.03f));
        Box(face, w + 0.36f, 0.16f, 0.2f, frame, new Vector3(0, h + 0.07f, -0.035f));
    }

    static void DroneCamp(Node3D root, Random rng)
    {
        Box(root, 6.6f, 0.05f, 5.6f, Soil, new Vector3(0, 0.025f, 0));
        DroneDeck(root, 6.5f, -2.75f, -1.15f, WoodDark, WoodDark, rng);
        // A boarded hangar right behind the pads, its gate a step below the deck.
        const float w = 3.2f, d = 1.7f, h = 1.25f, cx = -0.75f, front = -0.85f, cz = front + d / 2;
        Box(root, w, h, d, WoodDark, new Vector3(cx, 0.05f + h / 2, cz));
        for (int s = 0; s < 4; s++) BoardWall(Face(root, s, w, d, 0.05f, cx, cz), s % 2 == 0 ? w : d, h, Boards, rng, 0.27f);
        foreach (float x in new[] { -1f, 1f })
        foreach (float z in new[] { front, front + d }) Box(root, 0.16f, h, 0.16f, WoodDark, new Vector3(cx + x * w / 2, 0.05f + h / 2, z));
        DroneVault(root, cx, h + 0.02f, cz, w + 0.3f, 0.92f, 3, Bark[2], WoodDark);
        DroneGate(Face(root, 0, w, d, 0.05f, cx, cz), 1.7f, 1.05f, WoodDark);
        // The mast: four legs, a platform with a lamp that shows the way.
        const float mx = 2.1f, mz = 0.1f, top = 3.0f;
        foreach (float x in new[] { -1f, 1f })
        foreach (float z in new[] { -1f, 1f }) Beam(root, new Vector3(mx + x * 0.55f, 0.03f, mz + z * 0.55f), new Vector3(mx + x * 0.3f, top, mz + z * 0.3f), 0.12f, WoodDark);
        for (int i = 0; i < 2; i++)
        foreach (float s in new[] { -1f, 1f })
        {
            float y0 = 0.35f + i * 1.3f, y1 = y0 + 1.15f, r0 = Mathf.Lerp(0.55f, 0.3f, y0 / top), r1 = Mathf.Lerp(0.55f, 0.3f, y1 / top);
            Beam(root, new Vector3(mx - r0, y0, mz + s * r0), new Vector3(mx + r1, y1, mz + s * r1), 0.07f, Wood);
            Beam(root, new Vector3(mx + s * r0, y0, mz - r0), new Vector3(mx + s * r1, y1, mz + r1), 0.07f, Wood);
        }
        Box(root, 1.0f, 0.1f, 1.0f, Wood, new Vector3(mx, top + 0.03f, mz));
        foreach (float x in new[] { -1f, 1f })
        foreach (float z in new[] { -1f, 1f }) Box(root, 0.07f, 0.42f, 0.07f, WoodDark, new Vector3(mx + x * 0.44f, top + 0.28f, mz + z * 0.44f));
        foreach (float s in new[] { -1f, 1f })
        {
            Box(root, 0.95f, 0.06f, 0.05f, WoodDark, new Vector3(mx, top + 0.47f, mz + s * 0.44f));
            Box(root, 0.05f, 0.06f, 0.95f, WoodDark, new Vector3(mx + s * 0.44f, top + 0.46f, mz));
        }
        Cyl(root, 0.16f, 0.2f, 0.24f, Copper, new Vector3(mx, top + 0.18f, mz), null, 12);
        Ball(root, 0.27f, DroneGlow, new Vector3(mx, top + 0.48f, mz), null, 12);
        // Freight and a fence on the free ground behind.
        Crate(root, new Vector3(-2.3f, 0.05f, 1.6f), 0.62f, 8);
        Crate(root, new Vector3(-1.55f, 0.05f, 1.75f), 0.5f, -10);
        Barrel(root, new Vector3(-0.8f, 0.05f, 1.7f), 0.24f, 0.62f);
        Logs(root, new Vector3(1.4f, 0.05f, 1.85f), 90, 3, 0.12f, 1.5f, rng);
        for (int i = 0; i < 7; i++) Box(root, 0.09f, 0.66f, 0.09f, WoodDark, new Vector3(-3.15f + i * 1.05f, 0.33f, 2.65f));
        foreach (float y in new[] { 0.3f, 0.53f }) Box(root, 6.4f, 0.07f, 0.05f, Wood, new Vector3(0, y, 2.6f));
    }

    static void DroneHangar(Node3D root, Random rng)
    {
        Box(root, 6.8f, 0.12f, 5.8f, StoneDark, new Vector3(0, 0.06f, 0));
        DroneDeck(root, 6.6f, -2.78f, 0.55f, Iron, Stone, rng);
        const float w = 4.0f, d = 1.9f, h = 2.1f, cx = -1.1f, front = 0.75f, cz = front + d / 2;
        Box(root, w, h, d, Bricks[0], new Vector3(cx, 0.1f + h / 2, cz));
        for (int s = 0; s < 4; s++) StoneWall(Face(root, s, w, d, 0.5f, cx, cz), (s % 2 == 0 ? w : d) - 0.1f, h - 0.5f, Bricks, rng, 0.26f, 0.34f);
        Box(root, w + 0.14f, 0.5f, d + 0.14f, Stone, new Vector3(cx, 0.35f, cz));
        DroneVault(root, cx, h + 0.05f, cz, w + 0.24f, 1.05f, 4, Copper, Brass);
        var face = Face(root, 0, w, d, 0.36f, cx, cz);
        DroneGate(Group(face, new Vector3(0, 0, -0.07f)), 1.8f, 1.3f, Brass);
        foreach (float x in new[] { -1.45f, 1.45f }) FactoryWindow(face, x, 0.95f, 0.6f, 0.75f, 2, 2);
        foreach (int s in new[] { 1, 3 }) RoundWindow(Group(Face(root, s, w + 0.24f, d, 0, cx, cz), Vector3.Zero), 0, 2.45f, 0.36f, Brass);
        Chimney(root, new Vector3(-2.5f, 2.7f, 2.0f), 0.34f, 1.3f, Bricks, rng);
        DroneTower(root, 2.15f, 1.75f, 3.2f, 0.72f, 2, rng);
        // The part of the deck without pads: freight for the next flight and a small crane.
        Crate(root, new Vector3(1.0f, 0.36f, -0.3f), 0.6f, 5);
        Crate(root, new Vector3(1.65f, 0.36f, -0.2f), 0.5f, -12);
        Crate(root, new Vector3(1.05f, 0.96f, -0.3f), 0.4f, 20);
        Box(root, 0.5f, 0.12f, 0.5f, Iron, new Vector3(2.75f, 0.4f, -0.2f));
        Cyl(root, 0.07f, 0.09f, 1.7f, Iron, new Vector3(2.75f, 1.25f, -0.2f), null, 8);
        Beam(root, new Vector3(2.85f, 2.02f, -0.2f), new Vector3(1.6f, 2.3f, -0.2f), 0.1f, Brass);
        Cyl(root, 0.02f, 0.02f, 0.75f, Rope, new Vector3(1.68f, 1.92f, -0.2f), null, 5);
        Box(root, 0.12f, 0.14f, 0.12f, Iron, new Vector3(1.68f, 1.5f, -0.2f));
    }

    /// <summary>The eight-sided control tower: stone foot, brass shaft with iron belts, a balcony, the glowing dome and its aerial.</summary>
    static void DroneTower(Node3D root, float x, float z, float h, float r, int belts, Random rng)
    {
        Vector3 At(float y) => new(x, y, z);
        Frustum(root, r * 1.16f, r * 1.28f, 0.7f, Stone, At(0.42f), 8);
        Frustum(root, r * 0.86f, r, h, Brass, At(0.6f + h / 2), 8);
        for (int i = 0; i <= belts; i++) Frustum(root, r * 1.05f, r * 1.05f, 0.1f, Iron, At(1.1f + i * (h - 0.9f) / belts), 8);
        float y = 0.6f + h;
        Frustum(root, r * 1.36f, r * 0.9f, 0.3f, Iron, At(y + 0.05f), 8);
        Cyl(root, r * 1.36f, r * 1.36f, 0.08f, Copper, At(y + 0.22f), null, 16);
        for (int i = 0; i < 8; i++)
        {
            float a = Mathf.Tau * i / 8;
            Cyl(root, 0.025f, 0.025f, 0.4f, Iron, At(y + 0.44f) + new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)) * r * 1.27f, null, 5);
        }
        Ring(root, r * 1.23f, r * 1.31f, Brass, At(y + 0.64f), null, 20);
        Ball(root, r * 0.98f, DroneGlow, At(y + 0.5f), null, 16);
        for (int i = 0; i < 4; i++)
        {
            float a = Mathf.Pi * (i / 2f + 0.25f);
            Box(root, 0.08f, 0.95f, 0.08f, Copper, At(y + 0.72f) + new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)) * r * 0.98f);
        }
        Cyl(root, r * 0.4f, r * 1.12f, 0.34f, Copper, At(y + 1.34f), null, 16);
        Cyl(root, 0.045f, 0.06f, 1.0f, Iron, At(y + 1.95f), null, 8);
        Ring(root, 0.2f, 0.28f, Brass, At(y + 2.0f), null, 14);
        foreach (int i in new[] { 0, 1 }) Box(root, 0.46f, 0.04f, 0.04f - i * 0.01f, Iron, At(y + 2.0f), new Vector3(0, i * 90, 0));
        CogSign(Group(root, new Vector3(x, 0.6f, z - r * 0.9f)), 0, h * 0.42f, r * 0.55f, Copper);
    }

    static void DroneStation(Node3D root, Random rng)
    {
        Box(root, 6.9f, 0.12f, 5.9f, Stone, new Vector3(0, 0.06f, 0));
        DroneDeck(root, 6.7f, -2.8f, 0.55f, Brass, StoneLight, rng);
        const float w = 4.6f, d = 2.05f, h = 3.5f, cx = -1.0f, front = 0.75f, cz = front + d / 2;
        Box(root, w, h, d, Bricks[0], new Vector3(cx, 0.1f + h / 2, cz));
        for (int s = 0; s < 4; s++)
        {
            float len = s % 2 == 0 ? w : d;
            var side = Face(root, s, w, d, 0.36f, cx, cz);
            StoneWall(side, len - 0.4f, h - 0.4f, Bricks, rng, 0.26f, 0.3f);
            foreach (float x in new[] { -1f, 1f }) Box(side, 0.26f, h - 0.26f, 0.16f, StoneLight, new Vector3(x * (len / 2 - 0.09f), (h - 0.26f) / 2, -0.02f - s % 2 * 0.012f));
            if (s % 2 == 1) FactoryWindow(side, 0, 2.45f, 0.9f, 0.7f, 3, 2);
            else foreach (float x in new[] { -1.62f, -0.54f, 0.54f, 1.62f }) FactoryWindow(side, x, 2.5f, 0.78f, 0.8f, 3, 2);
            if (s == 0)
            {
                foreach (float x in new[] { -1.12f, 1.12f }) DroneGate(Group(side, new Vector3(x, 0, -0.07f)), 1.6f, 1.35f, Brass);
                Box(side, w - 0.3f, 0.12f, 0.2f, StoneLight, new Vector3(0, 1.8f, -0.02f));
            }
        }
        Box(root, w + 0.16f, 0.45f, d + 0.1f, StoneDark, new Vector3(cx, 0.32f, cz));
        Box(root, w + 0.2f, 0.16f, d + 0.18f, StoneLight, new Vector3(cx, h + 0.06f, cz));
        // The great vault: copper with a glass back along its top, round windows in the ends.
        DroneVault(root, cx, h + 0.1f, cz, w - 0.03f, 1.0f, 6, Copper, Brass);
        Box(root, w - 0.6f, 0.42f, 0.7f, FactorySky, new Vector3(cx, h + 1.12f, cz));
        Box(root, w - 0.45f, 0.1f, 0.9f, Copper, new Vector3(cx, h + 1.37f, cz));
        for (int i = 0; i < 6; i++) Box(root, 0.08f, 0.44f, 0.76f, Iron, new Vector3(cx - (w - 0.6f) / 2 + i * (w - 0.6f) / 5, h + 1.12f, cz));
        foreach (int s in new[] { 1, 3 }) RoundWindow(Face(root, s, w - 0.02f, d, 0, cx, cz), 0, h + 0.58f, 0.32f, Brass);
        DroneTower(root, 2.38f, 1.8f, 5.0f, 0.8f, 4, rng);
        // A second aerial on the hangar.
        Cyl(root, 0.05f, 0.08f, 1.5f, Iron, new Vector3(-2.6f, h + 2.1f, cz), null, 8);
        Ring(root, 0.24f, 0.32f, Copper, new Vector3(-2.6f, h + 2.4f, cz), null, 14);
        foreach (int i in new[] { 0, 1 }) Box(root, 0.54f, 0.04f, 0.04f - i * 0.01f, Iron, new Vector3(-2.6f, h + 2.4f, cz), new Vector3(0, i * 90, 0));
        Ball(root, 0.14f, DroneGlow, new Vector3(-2.6f, h + 2.92f, cz), null, 10);
    }
}
