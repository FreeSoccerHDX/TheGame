using System;
using Godot;

namespace Gnomeworks.World;

// 0.52.1: the town centre grows with its village: one model for every age of ages.json (0 Siedlung … 9 Gnomentechnik), all on
// the same terrace (drawn for 4×4, front −Z, door in the middle, flag at the right), so the entrance never moves.
static partial class Look48
{
    static readonly StandardMaterial3D[] CopperGreen = { C(0.36f, 0.58f, 0.50f), C(0.31f, 0.52f, 0.45f), C(0.42f, 0.64f, 0.55f) };
    static readonly StandardMaterial3D BrassBright = Metal(0.92f, 0.72f, 0.32f);

    // ---------------------------------------------------------------- shared parts

    /// <summary>A clock on a wall face.</summary>
    static void Clock(Node3D face, float y, float r)
    {
        Cyl(face, r, r, 0.06f, Cream, new Vector3(0, y, -0.02f), new Vector3(90, 0, 0), 18);
        Ring(face, r * 0.94f, r * 1.18f, Brass, new Vector3(0, y, -0.035f), new Vector3(90, 0, 0), 18);
        for (int i = 0; i < 12; i++)
        {
            float a = Mathf.Tau * i / 12;
            Box(face, r * 0.08f, r * (i % 3 == 0 ? 0.22f : 0.12f), 0.02f, Dark, new Vector3(Mathf.Sin(a) * r * 0.76f, y + Mathf.Cos(a) * r * 0.76f, -0.053f), new Vector3(0, 0, -Mathf.RadToDeg(a)));
        }
        Beam(face, new Vector3(0, y, -0.058f), new Vector3(-r * 0.36f, y + r * 0.3f, -0.058f), r * 0.1f, Dark, 0.012f);
        Beam(face, new Vector3(0, y, -0.07f), new Vector3(r * 0.2f, y + r * 0.66f, -0.07f), r * 0.08f, Dark, 0.012f);
    }

    /// <summary>A bell between four posts under a roof; returns the height of the eave.</summary>
    static float Belfry(Node3D root, float y, float half, float h, Material post)
    {
        foreach (float x in new[] { -half, half })
        foreach (float z in new[] { -half, half }) Box(root, 0.13f, h, 0.13f, post, new Vector3(x, y + h / 2, z));
        Box(root, 0.09f, 0.16f, 0.09f, post, new Vector3(0, y + h - 0.06f, 0));
        Cyl(root, 0.06f, 0.17f, 0.24f, Brass, new Vector3(0, y + h - 0.24f, 0), null, 10);
        Cyl(root, 0.19f, 0.19f, 0.03f, Brass, new Vector3(0, y + h - 0.36f, 0), null, 10);
        Box(root, 2 * half + 0.24f, 0.09f, 2 * half + 0.24f, WoodDark, new Vector3(0, y + h + 0.03f, 0));
        return y + h + 0.07f;
    }

    /// <summary>A dome of stepped rings with ribs.</summary>
    static void Dome(Node3D root, Vector3 foot, float r, float rise, Material skin, Material rib, int sides = 14)
    {
        const int rows = 6;
        for (int i = 0; i < rows; i++)
        {
            float a0 = Mathf.Pi / 2 * i / rows, a1 = Mathf.Pi / 2 * (i + 1) / rows;
            Cyl(root, Mathf.Max(0.02f, r * Mathf.Cos(a1)), r * Mathf.Cos(a0), rise * (Mathf.Sin(a1) - Mathf.Sin(a0)) + 0.006f, skin,
                foot + new Vector3(0, rise * (Mathf.Sin(a0) + Mathf.Sin(a1)) / 2, 0), null, sides);
        }
        for (int k = 0; k < 6; k++)
            for (int i = 0; i < 4; i++)
            {
                float a0 = Mathf.Pi / 2 * i / 4, a1 = Mathf.Pi / 2 * (i + 1) / 4, turn = 60 * k + 30;
                Beam(root, foot + Turn(turn, r * 1.01f * Mathf.Cos(a0)) + new Vector3(0, rise * 1.01f * Mathf.Sin(a0), 0),
                    foot + Turn(turn, r * 1.01f * Mathf.Cos(a1)) + new Vector3(0, rise * 1.01f * Mathf.Sin(a1), 0), 0.05f, rib);
            }
        Cyl(root, r * 1.06f, r * 1.06f, 0.07f, rib, foot, null, sides);
        Ball(root, 0.09f, BrassBright, foot + new Vector3(0, rise + 0.05f, 0), null, 8);
    }

    /// <summary>A coil on a post with a glowing head.</summary>
    static void Coil(Node3D root, Vector3 foot, float h, Material head)
    {
        Cyl(root, 0.07f, 0.12f, h, Iron, foot + new Vector3(0, h / 2, 0), null, 8);
        for (int i = 0; i < 5; i++) Ring(root, 0.07f, 0.19f - i * 0.018f, Copper, foot + new Vector3(0, h * (0.32f + i * 0.13f), 0), null, 14);
        Ball(root, 0.13f, head, foot + new Vector3(0, h + 0.06f, 0), null, 10);
    }
}
