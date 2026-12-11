using System;
using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.World;

/// <summary>
/// Low-poly models of the level buildings (roadmap stage 11), hooked into
/// <see cref="BuildingModels.Create"/>. Conventions as there (origin at the footprint centre,
/// front towards −Z), except: the platform's origin is its floor (deck top at y = 0, posts reach
/// down below the ground) and the stairs rise from y = 0 at the back edge (+Z) to
/// <see cref="LevelRules.Height"/> at the front edge (−Z); BuildingView scales them to the real rise.
/// </summary>
public static class LevelModels
{
    static StandardMaterial3D _deck, _beam, _post;

    static StandardMaterial3D Mat(ref StandardMaterial3D slot, Color c) =>
        slot ??= new StandardMaterial3D { AlbedoColor = c, Roughness = 0.9f };

    static StandardMaterial3D Deck => Mat(ref _deck, new Color(0.70f, 0.53f, 0.32f));
    static StandardMaterial3D Beam => Mat(ref _beam, new Color(0.45f, 0.30f, 0.17f));
    static StandardMaterial3D Post => Mat(ref _post, new Color(0.36f, 0.24f, 0.14f));

    /// <summary>Model for a level building id, or null (not a level building).</summary>
    public static Node3D Create(string id, BuildingDef def) => id switch
    {
        "building.platform" or "platform" => Platform(def.SizeX, def.SizeZ),
        "building.stairs" or "stairs" => Stairs(def.SizeX, def.SizeZ),
        "building.stone_stairs" or "stone_stairs" => StoneStairs(def.SizeX, def.SizeZ), // 0.37
        _ => null,
    };

    /// <summary>Metadata flag of the vertical support posts (BuildingView stretches them down to the ground).</summary>
    public const string PostMeta = "support_post";

    static MeshInstance3D Box(Node3D parent, Vector3 size, Material mat, Vector3 pos, float rotXDeg = 0f)
    {
        var mi = new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = size },
            MaterialOverride = mat,
            Position = pos,
            RotationDegrees = new Vector3(rotXDeg, 0f, 0f),
        };
        parent.AddChild(mi);
        return mi;
    }

    static Node3D Platform(int w, int d)
    {
        var root = new Node3D();
        // Deck planks along X with small gaps.
        int planks = Math.Max(1, (int)Math.Round(d / 0.25f));
        float pitch = d / (float)planks;
        for (int i = 0; i < planks; i++)
            Box(root, new Vector3(w - 0.02f, 0.06f, pitch - 0.025f), Deck, new Vector3(0, -0.03f, -d / 2f + pitch * (i + 0.5f)));
        // Beams under the deck and posts at the corners (long enough to reach the lowest ground).
        foreach (float z in new[] { -d / 2f + 0.12f, d / 2f - 0.12f })
            Box(root, new Vector3(w, 0.16f, 0.14f), Beam, new Vector3(0, -0.14f, z));
        foreach (float x in new[] { -w / 2f + 0.12f, w / 2f - 0.12f })
            Box(root, new Vector3(0.14f, 0.12f, d - 0.1f), Beam, new Vector3(x, -0.26f, 0));
        float postLen = LevelRules.Height + 1.4f;
        foreach (float x in new[] { -w / 2f + 0.12f, w / 2f - 0.12f })
            foreach (float z in new[] { -d / 2f + 0.12f, d / 2f - 0.12f })
                Box(root, new Vector3(0.16f, postLen, 0.16f), Post, new Vector3(x, -0.06f - postLen / 2f, z)).SetMeta(PostMeta, true);
        // Low edge boards (visual only) along the long sides.
        foreach (float z in new[] { -d / 2f + 0.03f, d / 2f - 0.03f })
            Box(root, new Vector3(w, 0.1f, 0.05f), Beam, new Vector3(0, 0.05f, z));
        return root;
    }

    static StandardMaterial3D _stone, _stoneDark;
    static StandardMaterial3D Stone => Mat(ref _stone, new Color(0.63f, 0.61f, 0.57f));
    static StandardMaterial3D StoneDark => Mat(ref _stoneDark, new Color(0.47f, 0.46f, 0.43f));

    /// <summary>
    /// 0.37 stone stairs: solid blocks from y = 0 at the back edge (+Z) to <see cref="LevelRules.Height"/> at the front
    /// (−Z; scaled by the view to the real rise), each reaching down below the ground, with low side walls.
    /// </summary>
    static Node3D StoneStairs(int w, int d)
    {
        var root = new Node3D();
        float h = LevelRules.Height;
        int steps = Math.Max(4, (int)Math.Round(d / 0.4f));
        float run = d / (float)steps;
        for (int i = 1; i <= steps; i++)
        {
            float top = h * i / steps, bottom = -1.2f;
            Box(root, new Vector3(w - 0.3f, top - bottom, run + 0.01f), i % 2 == 0 ? Stone : StoneDark,
                new Vector3(0, (top + bottom) * 0.5f, d / 2f - run * (i - 0.5f)));
            Box(root, new Vector3(w - 0.28f, 0.05f, 0.08f), StoneDark, new Vector3(0, top + 0.005f, d / 2f - run * (i - 1) - 0.04f));
        }
        foreach (float x in new[] { -w / 2f + 0.09f, w / 2f - 0.09f })
        {
            for (int i = 1; i <= steps; i++)
            {
                float top = h * i / steps + 0.35f, bottom = -1.2f;
                Box(root, new Vector3(0.18f, top - bottom, run + 0.02f), Stone, new Vector3(x, (top + bottom) * 0.5f, d / 2f - run * (i - 0.5f)));
            }
        }
        return root;
    }

    static Node3D Stairs(int w, int d)
    {
        var root = new Node3D();
        float h = LevelRules.Height;
        float len = Mathf.Sqrt(d * d + h * h);
        float angle = Mathf.RadToDeg(Mathf.Atan2(h, d));
        foreach (float x in new[] { -w / 2f + 0.06f, w / 2f - 0.06f })
        {
            // Stringers rising towards −Z, posts under the upper end.
            Box(root, new Vector3(0.08f, 0.22f, len), Beam, new Vector3(x, h / 2f - 0.08f, 0), angle);
            Box(root, new Vector3(0.12f, h, 0.12f), Post, new Vector3(x, h / 2f - 0.1f, -d / 2f + 0.1f)).SetMeta(PostMeta, true);
        }
        int steps = Math.Max(3, (int)Math.Round(h / 0.22f));
        float run = d / (float)steps;
        for (int i = 1; i <= steps; i++)
            Box(root, new Vector3(w - 0.14f, 0.05f, run + 0.05f), Deck, new Vector3(0, h * i / steps - 0.03f, d / 2f - run * (i - 0.5f)));
        return root;
    }
}
