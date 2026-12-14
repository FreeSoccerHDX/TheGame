using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

/// <summary>Far meshes of the plants of savanna, jungle, desert and snow land (near: DecorationsBiomes.cs).</summary>
public static partial class FarDecor
{
    /// <summary>Bushes are far too small for the coarse tiles: the ground colour stands for them there.</summary>
    static bool ShownFar(TreeKind kind, int level) => level <= TreeMinLevel || !TreeKinds.Of(kind).Bush;

    /// <summary>Far mesh of a biome plant. Grade 0: level-3 tiles; grade 1: coarser ones (trees a few pixels tall).</summary>
    static Mesh BuildBiomePlant(TreeKind kind, int grade)
    {
        var mb = new MeshBuilder();
        var wood = Near((int)kind, 0, new Color(0.42f, 0.33f, 0.24f), 0.9f);
        void Crown(float y, float rx, float ry, float x = 0f)
        {
            if (grade == 0) Blob(mb, new Vector3(x, y, 0f), new Vector3(rx, ry, rx), 6, new[] { 34f, -20f }, 0.3f, 0.6f);
            else Blob(mb, new Vector3(x, y, 0f), new Vector3(rx, ry, rx), 5, new[] { 8f }, 0.3f, 0.7f);
        }
        void Stem(float radius, float height)
        {
            if (grade == 0) Trunk(mb, radius, radius * 0.7f, height);
            else Spike(mb, radius, height * 1.1f);
        }
        switch (kind)
        {
            case TreeKind.Umbrella:
                Stem(0.28f, 4.5f);
                Crown(4.85f, 2.75f, 0.62f);
                break;
            case TreeKind.Jungle:
                Stem(0.32f, 5.6f);
                Crown(6.65f, 2.35f, 1.75f);
                break;
            case TreeKind.Palm:
                Stem(0.22f, 5.6f);
                Crown(5.75f, 1.75f, 0.5f, 0.8f);
                break;
            case TreeKind.JungleBush:
                Crown(0.7f, 1.05f, 0.75f);
                break;
            case TreeKind.Fern:
                Crown(0.45f, 1.0f, 0.45f);
                break;
            case TreeKind.Cactus:
                Trunk(mb, 0.32f, 0.28f, 2.75f);
                break;
            case TreeKind.DryShrub:
                Crown(0.55f, 0.65f, 0.4f);
                break;
            default: // snowy conifer
                Stem(0.24f, 2.0f);
                if (grade == 0)
                {
                    float y = 1.6f;
                    foreach (var (radius, height) in new[] { (2.3f, 3.2f), (1.85f, 2.8f), (1.3f, 2.4f) })
                    {
                        Cone(mb, y, radius, height, 5, 0f);
                        y += height * 0.55f;
                    }
                }
                else Cone(mb, 1.3f, 2.25f, 6.0f, 5, 0f);
                break;
        }
        var m = Material(wood.Albedo, Decorations.CrownColor(kind), wood.Roughness, 0.9f);
        m.SetShaderParameter("seasonal", 0f);
        m.SetShaderParameter("snow", kind == TreeKind.SnowConifer ? 0.72f : 0f);
        m.SetMeta("rock", true); // SetSeasonal leaves it alone
        return mb.Commit(m);
    }
}
