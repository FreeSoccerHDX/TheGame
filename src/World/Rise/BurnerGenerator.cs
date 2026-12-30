using System;
using Godot;

namespace Gnomeworks.World;

// The burner generator (1 × 1), front towards −Z: it grows upwards. Level 1: a pot-bellied iron stove with a little dynamo.
// Level 2: a lying boiler on a brick firebox. Level 3: a boiler tower with a brick hearth, a tall stack and two glow lamps.
// The node "Glow" (the fire behind the grate) is switched by PowerView.
static partial class Look48
{
    /// <summary>0.52.1: the model for every look, null = not drawn anew. Its model number is 935.</summary>
    static Func<Look, Node3D> BurnerGeneratorRise => BurnerGeneratorLevels;

    static Node3D BurnerGeneratorLevels(Look k)
    {
        var root = new Node3D();
        var rng = Start(935);
        float yard = k.Step <= 0 ? 0.96f : k.Step == 1 ? 0.99f : 0.84f;
        Box(root, yard, 0.04f, yard, PlantEarth, new Vector3(0, 0.02f, 0));
        if (k.Step <= 0)
        {
            // A small stove on a stone slab, firewood beside it.
            StoneBody(root, 0.62f, 0.1f, 0.62f, 0f, Masonry, rng, -0.08f, 0.06f, 0.1f, false);
            Cyl(root, 0.24f, 0.2f, 0.22f, Iron, new Vector3(-0.08f, 0.2f, 0.06f), null, 16);
            Cyl(root, 0.17f, 0.24f, 0.2f, BoilerGreen, new Vector3(-0.08f, 0.41f, 0.06f), null, 16);
            Cyl(root, 0.255f, 0.255f, 0.04f, Brass, new Vector3(-0.08f, 0.31f, 0.06f), null, 16);
            Cyl(root, 0.19f, 0.19f, 0.035f, Brass, new Vector3(-0.08f, 0.515f, 0.06f), null, 16);
            BurnerFire(root, new Vector3(-0.08f, 0.21f, -0.15f), 0.18f, 0.12f);
            Cyl(root, 0.045f, 0.05f, 0.64f, Iron, new Vector3(-0.08f, 0.83f, 0.1f), null, 12);
            Cyl(root, 0.07f, 0.05f, 0.05f, Brass, new Vector3(-0.08f, 1.15f, 0.1f), null, 12);
            BurnerDynamo(root, new Vector3(0.24f, 0.17f, 0.1f), 0.07f, 0.26f, 0.09f);
            Logs(root, new Vector3(0.3f, 0.04f, -0.3f), 90, 2, 0.045f, 0.28f, rng);
        }
        else if (k.Step == 1)
        {
            StoneBody(root, 0.88f, 0.13f, 0.88f, 0f, Masonry, rng, 0, 0, 0.13f, false);
            PlantBricks(root, 0.6f, 0.44f, 0.66f, 0.12f, -0.06f, 0f, rng, 0.105f, 0.8f);
            BurnerFire(root, new Vector3(-0.06f, 0.34f, -0.33f), 0.3f, 0.21f);
            Cyl(root, 0.27f, 0.27f, 0.76f, BoilerGreen, new Vector3(-0.06f, 0.78f, 0), new Vector3(90, 0, 0), 18);
            foreach (float z in new[] { -0.33f, -0.11f, 0.11f, 0.33f }) Cyl(root, 0.286f, 0.286f, 0.045f, Brass, new Vector3(-0.06f, 0.78f, z), new Vector3(90, 0, 0), 18);
            Gauge(root, new Vector3(-0.06f, 0.78f, -0.4f), 0.13f);
            Cyl(root, 0.085f, 0.095f, 0.52f, Iron, new Vector3(-0.06f, 1.26f, 0.22f), null, 12);
            Cyl(root, 0.12f, 0.09f, 0.08f, Brass, new Vector3(-0.06f, 1.54f, 0.22f), null, 12);
            Cyl(root, 0.1f, 0.12f, 0.14f, Brass, new Vector3(-0.06f, 1.09f, -0.12f), null, 12);
            Ball(root, 0.1f, Brass, new Vector3(-0.06f, 1.16f, -0.12f), null, 10);
            BurnerDynamo(root, new Vector3(0.35f, 0.27f, 0.02f), 0.11f, 0.5f, 0.12f);
        }
        else
        {
            StoneBody(root, 0.92f, 0.16f, 0.92f, 0f, Ashlars, rng, 0, 0, 0.16f, false);
            PlantBricks(root, 0.7f, 0.56f, 0.72f, 0.15f, 0, 0.06f, rng, 0.11f, 0.7f);
            Box(root, 0.8f, 0.07f, 0.82f, StoneLight, new Vector3(0, 0.73f, 0.06f));
            BurnerFire(root, new Vector3(0, 0.42f, -0.3f), 0.38f, 0.28f);
            // The standing boiler with a brass dome, the stack behind it.
            Cyl(root, 0.3f, 0.3f, 0.78f, BoilerGreen, new Vector3(0, 1.14f, 0), null, 20);
            foreach (float y in new[] { 0.8f, 1.14f, 1.5f })
            {
                Cyl(root, 0.32f, 0.32f, 0.055f, Brass, new Vector3(0, y, 0), null, 20);
                Rivets(root, new Vector3(0, y, 0), 0.322f, 12, 1, 0.016f, Copper);
            }
            Ball(root, 0.3f, Copper, new Vector3(0, 1.52f, 0), new Vector3(1f, 0.6f, 1f), 18);
            Cyl(root, 0.05f, 0.07f, 0.12f, Brass, new Vector3(0, 1.73f, 0), null, 10);
            Gauge(root, new Vector3(0, 1.32f, -0.32f), 0.12f);
            Cyl(root, 0.085f, 0.11f, 1.45f, Iron, new Vector3(0, 1.475f, 0.34f), null, 14);
            foreach (float y in new[] { 1.3f, 1.9f }) Cyl(root, 0.115f, 0.115f, 0.05f, Copper, new Vector3(0, y, 0.34f), null, 14);
            Cyl(root, 0.15f, 0.09f, 0.12f, Copper, new Vector3(0, 2.21f, 0.34f), null, 14);
            Cyl(root, 0.1f, 0.1f, 0.012f, Dark, new Vector3(0, 2.272f, 0.34f), null, 12);
            // Two dynamos and two lamps fed by them.
            foreach (float s in new[] { -1f, 1f })
            {
                BurnerDynamo(root, new Vector3(s * 0.39f, 0.3f, 0.14f), 0.1f, 0.5f, 0.15f);
                Cyl(root, 0.03f, 0.045f, 0.85f, Iron, new Vector3(s * 0.4f, 0.58f, -0.38f), null, 8);
                for (int i = 0; i < 4; i++) Ring(root, 0.03f, 0.085f - i * 0.006f, Copper, new Vector3(s * 0.4f, 0.55f + i * 0.1f, -0.38f), null, 12);
                Ball(root, 0.075f, LampGlass, new Vector3(s * 0.4f, 1.05f, -0.38f), null, 10);
            }
        }
        return root;
    }

    /// <summary>The fire hole: dark back, the "Glow" node, an iron frame and a grate.</summary>
    static void BurnerFire(Node3D root, Vector3 at, float w, float h)
    {
        Box(root, w, h, 0.03f, PowerModels.BulbOff, at + new Vector3(0, 0, -0.03f)).Name = "Glow";
        foreach (float s in new[] { -1f, 1f })
        {
            Box(root, w + 0.09f, 0.045f, 0.07f, Iron, at + new Vector3(0, s * (h / 2 + 0.012f), -0.025f));
            Box(root, 0.045f, h, 0.06f, Iron, at + new Vector3(s * (w / 2 + 0.012f), 0, -0.025f));
        }
        for (int i = -1; i <= 1; i++) Box(root, 0.02f, h, 0.02f, Iron, at + new Vector3(i * w / 4, 0, -0.052f));
    }

    /// <summary>A dynamo along Z with copper windings on a block that stands at <paramref name="ground"/>.</summary>
    static void BurnerDynamo(Node3D root, Vector3 at, float r, float len, float ground)
    {
        Box(root, r * 1.3f, at.Y - ground, len * 0.8f, Iron, new Vector3(at.X, (at.Y + ground) / 2, at.Z));
        Cyl(root, r * 0.75f, r * 0.75f, len, Iron, at, new Vector3(90, 0, 0), 10);
        for (int i = 0; i < 4; i++) Cyl(root, r, r, len * 0.12f, Copper, at + new Vector3(0, 0, (i - 1.5f) * len * 0.2f), new Vector3(90, 0, 0), 12);
    }
}
