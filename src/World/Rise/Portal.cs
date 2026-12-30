using System;
using Godot;

namespace Gnomeworks.World;

// The opening (4 m wide, 4.5 m high), the runes and the glowing gate are the same at every level (PortalModels.AddGate):
// units walk through and PortalFx draws over them. What grows is the stonework around it:
//   1 an old ring of rough field stones between boulders
//   2 a gatehouse: square towers with slate caps and crystals, joined by a wall over the arch
//   3 a palace gate: high towers with blue spires, corner turrets, and a great crystal in a brass crown over the arch
static partial class Look48
{
    /// <summary>0.52.1: the model for every look, null = not drawn anew. Its model number is 937.</summary>
    static Func<Look, Node3D> PortalRise => PortalLevels;

    static readonly StandardMaterial3D[] PortalBlue = { C(0.20f, 0.29f, 0.58f), C(0.24f, 0.34f, 0.65f), C(0.18f, 0.26f, 0.52f) };

    static Node3D PortalLevels(Look k)
    {
        var rng = Start(937);
        var root = new Node3D();
        int level = Mathf.Clamp(k.Step, 0, 2);
        // The passage: low enough to walk onto, a darker threshold under the gate.
        Box(root, 4.16f, PortalModels.Slab, level == 0 ? 2.1f : 2.72f, level == 2 ? StoneLight : Stone, new Vector3(0, PortalModels.Slab * 0.5f, 0));
        Box(root, 3.98f, 0.05f, 0.62f, StoneDark, new Vector3(0, PortalModels.Slab - 0.005f, 0));
        PortalArch(root, level);
        if (level == 0) PortalOldRing(root, rng);
        else if (level == 1) PortalGatehouse(root);
        else PortalPalace(root);
        PortalModels.AddGate(root);
        return root;
    }

    /// <summary>A square block, half as wide as <paramref name="top"/> and <paramref name="bottom"/> say.</summary>
    static void PortalBlock(Node3D root, float bottom, float top, float y0, float y1, Material mat, float x, float z) =>
        Frustum(root, top * 1.414f, bottom * 1.414f, y1 - y0, mat, new Vector3(x, (y0 + y1) / 2, z), 4);

    /// <summary>The wedge stones around the opening; their faces carry the runes, so their depth is that of PortalModels.</summary>
    static void PortalArch(Node3D root, int level)
    {
        for (int i = 0; i < PortalModels.Wedges; i++)
        {
            float a = Mathf.Pi * (i + 0.5f) / PortalModels.Wedges;
            bool key = i == PortalModels.Wedges / 2;
            float thick = key ? 0.68f + 0.2f * level : level == 0 ? (i % 2 == 0 ? 0.52f : 0.62f) : 0.78f;
            float r = 2.01f + thick / 2;
            Box(root, 0.72f, thick, PortalModels.WedgeDepth(i), key ? StoneDark : i % 2 == 0 ? Stone : StoneLight,
                new Vector3(Mathf.Cos(a) * r, PortalModels.Spring + Mathf.Sin(a) * r, 0), new Vector3(0, 0, Mathf.RadToDeg(a) - 90f));
        }
    }

    static void PortalOldRing(Node3D root, Random rng)
    {
        foreach (float s in new[] { -1f, 1f })
        {
            // Pillars of stacked field stones, the rune stones in the middle.
            Box(root, 0.78f, 0.42f, 1.36f, StoneDark, new Vector3(s * 2.42f, 0.21f, 0), new Vector3(0, s * 3, 0));
            Box(root, 0.66f, 2.0f, 1.13f, StoneLight, new Vector3(s * 2.38f, 1.4f, 0));
            Box(root, 0.74f, 0.24f, 1.24f, StoneDark, new Vector3(s * 2.41f, 2.46f, 0), new Vector3(0, -s * 2, 0));
            // Fallen boulders with moss around the foot.
            foreach (var (x, z, r) in new[] { (2.55f, -1.05f, 0.30f), (2.68f, 0.98f, 0.36f), (2.32f, 1.16f, 0.2f) })
            {
                Ball(root, r, rng.Next(2) == 0 ? Stone : StoneDark, new Vector3(s * x, r * 0.5f, z), new Vector3(1.1f, 0.85f, 1f), 7);
                Ball(root, r * 0.72f, Moss[0], new Vector3(s * x, r * 1.02f, z), new Vector3(1.1f, 0.6f, 1f), 7);
            }
        }
    }

    /// <summary>The wall over the arch, up to <paramref name="top"/>: strips that end inside the wedge stones.</summary>
    static void PortalSpandrel(Node3D root, float top, float deep, Material mat)
    {
        const int strips = 8;
        for (int i = 0; i < strips; i++)
        {
            float w = 4.1f / strips, x = -2.05f + (i + 0.5f) * w, near = Mathf.Max(0, Mathf.Abs(x) - w / 2);
            float foot = PortalModels.Spring + Mathf.Sqrt(Mathf.Max(0, 2.4f * 2.4f - near * near));
            Box(root, w + 0.01f, top - foot, deep, mat, new Vector3(x, (foot + top) / 2, 0));
        }
    }

    static void PortalGatehouse(Node3D root)
    {
        PortalSpandrel(root, 5.75f, 0.84f, Stone);
        Box(root, 4.2f, 0.2f, 1.12f, StoneDark, new Vector3(0, 5.82f, 0));
        foreach (float x in new[] { -1.5f, -0.75f, 0f, 0.75f, 1.5f }) Box(root, 0.42f, 0.4f, 0.8f, StoneLight, new Vector3(x, 6.1f, 0));
        foreach (float s in new[] { -1f, 1f })
        {
            Box(root, 0.96f, 0.46f, 2.8f, StoneDark, new Vector3(s * 2.51f, 0.23f, 0));
            Box(root, 0.92f, 2.1f, 1.13f, StoneLight, new Vector3(s * 2.5f, 1.45f, 0));
            Box(root, 1.02f, 0.2f, 1.36f, StoneDark, new Vector3(s * 2.53f, 2.5f, 0));
            Box(root, 0.92f, 4.2f, 0.98f, Stone, new Vector3(s * 2.52f, 4.6f, 0));
            Box(root, 1.2f, 0.24f, 1.3f, StoneDark, new Vector3(s * 2.55f, 6.72f, 0));
            PortalBlock(root, 0.6f, 0.2f, 6.83f, 7.45f, Slate[0], s * 2.55f, 0);
            Shard(root, new Vector3(s * 2.55f, 7.38f, 0), 1.0f, 0.2f);
            foreach (float z in new[] { -1f, 1f })
            {
                Box(root, 0.3f, 0.8f, 0.1f, CrystalBlue, new Vector3(s * 2.55f, 5.5f, z * 0.47f));
                Shard(root, new Vector3(s * 2.72f, 0.4f, z * 1.12f), 1.4f, 0.17f, s * -7);
                Shard(root, new Vector3(s * 2.4f, 0.4f, z * 1.2f), 0.8f, 0.11f, s * 12);
            }
        }
    }

    static void PortalPalace(Node3D root)
    {
        PortalSpandrel(root, 6.1f, 0.88f, Ashlars[1]);
        Box(root, 4.2f, 0.22f, 1.24f, Brass, new Vector3(0, 6.15f, 0));
        // A stepped gable that carries the great crystal in its brass crown.
        Box(root, 3.0f, 0.7f, 0.98f, Ashlars[3], new Vector3(0, 6.6f, 0));
        Box(root, 1.9f, 0.7f, 0.9f, Ashlars[1], new Vector3(0, 7.28f, 0));
        Frustum(root, 0.78f, 0.5f, 0.4f, Brass, new Vector3(0, 7.8f, 0), 8);
        Shard(root, new Vector3(0, 7.85f, 0), 2.7f, 0.46f);
        for (int i = 0; i < 6; i++)
        {
            float a = Mathf.Tau * (i + 0.5f) / 6;
            var dir = new Vector3(Mathf.Sin(a), 0, Mathf.Cos(a));
            Beam(root, dir * 0.62f + Vector3.Up * 7.9f, dir * 0.74f + Vector3.Up * 8.75f, 0.1f, Brass);
        }
        foreach (float x in new[] { -1.22f, 1.22f }) Shard(root, new Vector3(x, 6.9f, 0), 1.1f, 0.2f);
        foreach (float s in new[] { -1f, 1f })
        {
            Box(root, 1.0f, 0.5f, 2.9f, StoneDark, new Vector3(s * 2.52f, 0.25f, 0));
            Box(root, 0.94f, 2.2f, 1.13f, Ashlars[3], new Vector3(s * 2.5f, 1.55f, 0));
            Box(root, 1.04f, 0.2f, 1.4f, Brass, new Vector3(s * 2.54f, 2.52f, 0));
            // The main tower.
            Box(root, 0.98f, 5.0f, 1.0f, Ashlars[1], new Vector3(s * 2.54f, 5.05f, 0));
            Box(root, 1.3f, 0.26f, 1.36f, Brass, new Vector3(s * 2.6f, 7.55f, 0));
            Box(root, 1.1f, 0.9f, 1.12f, Ashlars[3], new Vector3(s * 2.6f, 8.1f, 0));
            Spire(root, new Vector3(s * 2.6f, 8.5f, 0), 1.0f, 0.12f, 2.1f, 4, 4, PortalBlue);
            Ball(root, 0.17f, Gold, new Vector3(s * 2.6f, 10.66f, 0));
            foreach (float z in new[] { -1f, 1f })
            {
                Box(root, 0.36f, 1.3f, 0.1f, CrystalBlue, new Vector3(s * 2.58f, 5.9f, z * 0.48f));
                // Corner turrets on the outer edge: they leave the runes free.
                var at = new Vector3(s * 2.86f, 0, z * 1.06f);
                Frustum(root, 0.33f, 0.36f, 4.3f, Ashlars[0], at + Vector3.Up * 2.6f, 8);
                Frustum(root, 0.46f, 0.36f, 0.3f, Brass, at + Vector3.Up * 4.86f, 8);
                Spire(root, at + Vector3.Up * 5.0f, 0.46f, 0.05f, 1.3f, 3, 8, PortalBlue);
                Ball(root, 0.09f, Gold, at + Vector3.Up * 6.34f);
                Shard(root, new Vector3(s * 2.3f, 0.45f, z * 1.2f), 0.9f, 0.13f, s * 8);
            }
        }
    }
}
