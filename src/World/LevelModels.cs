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
