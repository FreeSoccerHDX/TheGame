using Godot;
using static Gnomeworks.World.FigureShape;

namespace Gnomeworks.World;

/// <summary>0.49: colours shared by all figures, taken from the hero (red cap, blue coat, brown leather, brass).</summary>
public static class FigurePalette
{
    public static readonly Color Skin = new(0.93f, 0.69f, 0.55f), SkinPink = new(0.93f, 0.56f, 0.47f), SkinTan = new(0.83f, 0.60f, 0.45f), White = new(0.95f, 0.94f, 0.90f),
        Eye = new(0.08f, 0.06f, 0.05f), Leather = new(0.50f, 0.31f, 0.17f), LeatherDark = new(0.31f, 0.19f, 0.11f), Boot = new(0.34f, 0.21f, 0.13f),
        Brass = new(0.93f, 0.72f, 0.25f), Iron = new(0.63f, 0.66f, 0.71f), IronDark = new(0.38f, 0.40f, 0.45f), Wood = new(0.58f, 0.40f, 0.23f),
        WoodDark = new(0.40f, 0.26f, 0.15f), Bone = new(0.93f, 0.87f, 0.72f), Rope = new(0.74f, 0.60f, 0.38f), Red = new(0.72f, 0.16f, 0.12f);
}

/// <summary>
/// 0.49: the parts of the bandits (about 1.8 m), used by <see cref="BanditModel"/> and <see cref="WarbandFighterModel"/>:
/// pivots at the hips (0.85), torso +0.05, arms at ±0.24/0.55 like before, so the animations stay as they were.
/// </summary>
public static class HumanParts49
{
    static readonly Color Pants = new(0.36f, 0.31f, 0.24f);

    public static void Leg(FigureShape s) => s
        .Loft(10, R(0f, 0.06f, 0f, 0.105f, 0.115f, Pants), R(0f, -0.30f, -0.005f, 0.088f, 0.095f, Pants), R(0f, -0.46f, 0f, 0.082f, 0.088f, Pants))
        .Loft(10, R(0f, -0.43f, 0f, 0.112f, 0.115f, FigurePalette.Leather), R(0f, -0.48f, 0f, 0.108f, 0.112f, FigurePalette.Leather), R(0f, -0.50f, 0f, 0.096f, 0.10f, FigurePalette.Boot), R(0f, -0.74f, 0f, 0.088f, 0.10f, FigurePalette.Boot))
        .Blob(new Vector3(0f, -0.775f, -0.065f), new Vector3(0.092f, 0.082f, 0.165f), FigurePalette.Boot, under: FigurePalette.LeatherDark);

    /// <summary>Upper arm, sleeve with a cuff, hand (its middle at y -0.57).</summary>
    public static void Arm(FigureShape s, Color sleeve, Color cuff) => s
        .Loft(10, R(0f, 0.03f, 0f, 0.095f, 0.10f, sleeve), R(0f, -0.16f, 0f, 0.082f, 0.088f, sleeve), R(0f, -0.42f, 0f, 0.074f, 0.078f, sleeve))
        .Loft(10, R(0f, -0.38f, 0f, 0.090f, 0.094f, cuff), R(0f, -0.47f, 0f, 0.084f, 0.088f, cuff))
        .Blob(new Vector3(0f, -0.565f, 0f), new Vector3(0.068f, 0.082f, 0.075f), FigurePalette.SkinTan, sides: 10)
        .Blob(new Vector3(0f, -0.55f, -0.07f), new Vector3(0.028f, 0.05f, 0.03f), FigurePalette.SkinTan, sides: 8);

    /// <summary>A coat with a skirt over the hips.</summary>
    public static void Coat(FigureShape s, Color coat, Color hem, float wide = 0f) => s
        .Loft(16, 3, 0.25f, null, R(0f, -0.24f, 0f, 0.262f + wide, 0.235f + wide, hem), R(0f, -0.21f, 0f, 0.257f + wide, 0.228f + wide, coat), R(0f, 0.02f, 0f, 0.212f + wide, 0.178f + wide, coat),
            R(0f, 0.22f, -0.005f, 0.232f + wide, 0.185f + wide, coat), R(0f, 0.44f, 0f, 0.236f + wide, 0.168f + wide, coat), R(0f, 0.56f, 0f, 0.165f + wide, 0.135f + wide, coat), R(0f, 0.63f, 0f, 0.09f, 0.09f, coat));

    public static void Belt(FigureShape s, float wide = 0f) => s
        .Loft(16, 1, 0.1f, null, R(0f, 0.00f, 0f, 0.228f + wide, 0.194f + wide, FigurePalette.LeatherDark), R(0f, 0.07f, 0f, 0.230f + wide, 0.198f + wide, FigurePalette.LeatherDark))
        .Block(new Vector3(0f, 0.035f, -0.198f - wide), new Vector3(0.10f, 0.085f, 0.035f), FigurePalette.Brass)
        .Block(new Vector3(0f, 0.035f, -0.214f - wide), new Vector3(0.052f, 0.04f, 0.02f), FigurePalette.LeatherDark)
        .Block(new Vector3(0.17f + wide, 0.0f, -0.10f), new Vector3(0.10f, 0.11f, 0.09f), FigurePalette.Leather, new Vector3(0f, -0.9f, 0f), 0.5f);

    /// <summary>Head with a big nose, dark eyes and angry brows; the mask hides mouth and chin.</summary>
    public static void Head(FigureShape s, Color? mask, Color hair)
    {
        s.Blob(new Vector3(0f, 0.765f, -0.015f), new Vector3(0.152f, 0.168f, 0.155f), FigurePalette.SkinTan, sides: 16)
            .Blob(new Vector3(0f, 0.755f, -0.178f), new Vector3(0.042f, 0.046f, 0.05f), FigurePalette.SkinPink, sides: 10);
        s.Both((f, side) =>
        {
            f.Blob(new Vector3(side * 0.058f, 0.80f, -0.150f), new Vector3(0.030f, 0.027f, 0.020f), FigurePalette.White, sides: 10);
            f.Blob(new Vector3(side * 0.054f, 0.798f, -0.166f), new Vector3(0.015f, 0.018f, 0.012f), FigurePalette.Eye, sides: 8);
            f.Block(new Vector3(side * 0.058f, 0.838f, -0.158f), new Vector3(0.078f, 0.024f, 0.035f), hair, new Vector3(0f, -side * 0.35f, side * 0.38f), 0.5f);
        });
        if (mask is { } m)
        {
            s.Loft(16, 2, 0.3f, null, R(0f, 0.625f, -0.022f, 0.125f, 0.135f, m), R(0f, 0.68f, -0.018f, 0.153f, 0.160f, m), R(0f, 0.738f, -0.016f, 0.163f, 0.169f, m));
            // The point of the cloth over the chest, the knot behind.
            s.Loft(10, R(0f, 0.68f, -0.16f, 0.10f, 0.022f, m), R(0f, 0.58f, -0.185f, 0.055f, 0.018f, m), R(0f, 0.50f, -0.198f, 0.012f, 0.01f, m));
        }
        else // a stubbly beard
            s.Loft(14, R(0f, 0.60f, -0.09f, 0.07f, 0.06f, hair), R(0f, 0.655f, -0.055f, 0.125f, 0.112f, hair), R(0f, 0.715f, -0.03f, 0.150f, 0.132f, hair));
    }

    /// <summary>A hood with a drooping tip and a cape over the shoulders.</summary>
    public static void Hood(FigureShape s, Color hood, Color edge) => s
        .Loft(16, R(0f, 0.44f, 0.01f, 0.285f, 0.222f, edge), R(0f, 0.465f, 0.01f, 0.280f, 0.216f, hood), R(0f, 0.56f, 0.01f, 0.215f, 0.172f, hood), R(0f, 0.64f, 0.02f, 0.150f, 0.135f, hood))
        .Loft(16, R(0f, 0.60f, 0.055f, 0.135f, 0.115f, hood), R(0f, 0.70f, 0.045f, 0.180f, 0.150f, hood), R(0f, 0.82f, 0.025f, 0.186f, 0.168f, hood), R(0f, 0.915f, 0.03f, 0.145f, 0.145f, hood),
            R(0f, 0.985f, 0.10f, 0.075f, 0.085f, hood), R(0f, 0.985f, 0.20f, 0.042f, 0.045f, hood), R(0f, 0.93f, 0.27f, 0.014f, 0.014f, hood))
        // The rolled edge around the face.
        .Curve(edge, 0.024f, 0.024f, new Vector3(-0.150f, 0.66f, -0.065f), new Vector3(-0.172f, 0.78f, -0.075f), new Vector3(-0.125f, 0.895f, -0.085f), new Vector3(0f, 0.945f, -0.09f), new Vector3(0.125f, 0.895f, -0.085f),
            new Vector3(0.172f, 0.78f, -0.075f), new Vector3(0.150f, 0.66f, -0.065f));

    public static void Cloak(FigureShape s, Color cloak, Color edge) => s
        .Loft(16, 3, 0.4f, null, R(0f, 0.55f, 0.12f, 0.21f, 0.07f, cloak), R(0f, 0.35f, 0.19f, 0.255f, 0.05f, cloak), R(0f, 0f, 0.245f, 0.285f, 0.04f, cloak), R(0f, -0.33f, 0.30f, 0.325f, 0.045f, cloak), R(0f, -0.36f, 0.305f, 0.33f, 0.045f, edge), R(0f, -0.40f, 0.31f, 0.33f, 0.04f, edge));

    /// <summary>A wooden club with iron nails, held at the hand (y -0.57), pointing forward (-Z).</summary>
    public static void Club(FigureShape s)
    {
        s.Loft(10, R(0f, -0.57f, 0.15f, 0.036f, 0.036f, FigurePalette.WoodDark), R(0f, -0.57f, 0.12f, 0.028f, 0.028f, FigurePalette.WoodDark), R(0f, -0.57f, -0.09f, 0.031f, 0.031f, FigurePalette.WoodDark), R(0f, -0.57f, -0.11f, 0.032f, 0.032f, FigurePalette.Wood),
            R(0f, -0.57f, -0.30f, 0.052f, 0.052f, FigurePalette.Wood), R(0f, -0.57f, -0.46f, 0.086f, 0.086f, FigurePalette.Wood), R(0f, -0.57f, -0.62f, 0.092f, 0.092f, FigurePalette.Wood));
        s.Loft(10, 1, 0.1f, null, R(0f, -0.57f, -0.385f, 0.079f, 0.079f, FigurePalette.IronDark), R(0f, -0.57f, -0.425f, 0.088f, 0.088f, FigurePalette.IronDark));
        for (int i = 0; i < 8; i++)
        {
            float a = Mathf.Tau * i / 8f, z = i % 2 == 0 ? -0.50f : -0.60f;
            var o = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
            s.Curve(FigurePalette.Iron, 0.018f, 0.004f, new Vector3(0f, -0.57f, z) + o * 0.08f, new Vector3(0f, -0.57f, z) + o * 0.125f);
        }
    }

    /// <summary>A short sword, held at the hand, pointing forward.</summary>
    public static void Sword(FigureShape s) => s
        .Loft(8, R(0f, -0.57f, 0.08f, 0.018f, 0.018f, FigurePalette.LeatherDark), R(0f, -0.57f, -0.06f, 0.018f, 0.018f, FigurePalette.LeatherDark))
        .Blob(new Vector3(0f, -0.57f, 0.105f), new Vector3(0.03f, 0.03f, 0.03f), FigurePalette.Brass, sides: 8)
        .Block(new Vector3(0f, -0.57f, -0.085f), new Vector3(0.045f, 0.20f, 0.04f), FigurePalette.Brass, edge: 0.45f)
        .Loft(8, 2, 0.2f, null, R(0f, -0.57f, -0.10f, 0.011f, 0.040f, FigurePalette.Iron), R(0f, -0.57f, -0.48f, 0.010f, 0.034f, FigurePalette.Iron), R(0f, -0.57f, -0.62f, 0.003f, 0.004f, FigurePalette.Iron));

    /// <summary>The bow lies across the hand (upright when the arm points forward); limbs bent towards the body, string behind.</summary>
    public static void Bow(FigureShape s) => s
        .Curve(FigurePalette.Wood, 0.020f, 0.020f, new Vector3(0f, -0.60f, -0.14f), new Vector3(0f, -0.615f, 0f), new Vector3(0f, -0.60f, 0.14f))
        .Curve(FigurePalette.WoodDark, 0.025f, 0.025f, new Vector3(0f, -0.613f, -0.06f), new Vector3(0f, -0.613f, 0.06f))
        .Curve(FigurePalette.Wood, 0.020f, 0.008f, new Vector3(0f, -0.60f, -0.14f), new Vector3(0f, -0.55f, -0.33f), new Vector3(0f, -0.44f, -0.47f), new Vector3(0f, -0.43f, -0.53f))
        .Curve(FigurePalette.Wood, 0.020f, 0.008f, new Vector3(0f, -0.60f, 0.14f), new Vector3(0f, -0.55f, 0.33f), new Vector3(0f, -0.44f, 0.47f), new Vector3(0f, -0.43f, 0.53f))
        .Curve(FigurePalette.White, 0.004f, 0.004f, new Vector3(0f, -0.44f, -0.49f), new Vector3(0f, -0.44f, 0.49f));

    /// <summary>The crossbow along the forearm, its steel bow across the front end.</summary>
    public static void Crossbow(FigureShape s) => s
        .Block(new Vector3(0f, -0.64f, -0.075f), new Vector3(0.055f, 0.58f, 0.07f), FigurePalette.Wood, edge: 0.35f)
        .Block(new Vector3(0f, -0.40f, -0.06f), new Vector3(0.06f, 0.16f, 0.12f), FigurePalette.WoodDark, edge: 0.4f)
        .Curve(FigurePalette.IronDark, 0.012f, 0.012f, new Vector3(-0.31f, -0.76f, -0.085f), new Vector3(-0.17f, -0.86f, -0.085f), new Vector3(0f, -0.89f, -0.085f), new Vector3(0.17f, -0.86f, -0.085f), new Vector3(0.31f, -0.76f, -0.085f))
        .Curve(FigurePalette.White, 0.004f, 0.004f, new Vector3(-0.31f, -0.76f, -0.085f), new Vector3(0f, -0.70f, -0.115f), new Vector3(0.31f, -0.76f, -0.085f))
        .Curve(FigurePalette.Iron, 0.010f, 0.006f, new Vector3(0f, -0.70f, -0.118f), new Vector3(0f, -0.95f, -0.118f));

    public static void Quiver(FigureShape s)
    {
        var up = Basis.FromEuler(new Vector3(0.3f, 0f, -0.35f)) * Vector3.Up;
        var foot = new Vector3(0.03f, 0.20f, 0.225f);
        Ring At(float t, float r, Color c) => new(foot + up * t, r, r, c);
        s.Loft(10, 2, 0.4f, null, At(0f, 0.058f, FigurePalette.LeatherDark), At(0.03f, 0.062f, FigurePalette.Leather), At(0.38f, 0.075f, FigurePalette.Leather), At(0.40f, 0.080f, FigurePalette.Brass), At(0.425f, 0.080f, FigurePalette.Brass));
        for (int i = 0; i < 4; i++)
        {
            var o = foot + new Vector3((i % 2 - 0.5f) * 0.06f, 0f, (i / 2 - 0.5f) * 0.05f);
            s.Curve(FigurePalette.Wood, 0.008f, 0.008f, o + up * 0.36f, o + up * 0.52f);
            s.Loft(6, 1, 0.3f, null, new Ring(o + up * 0.48f, 0.022f, 0.006f, FigurePalette.White), new Ring(o + up * 0.58f, 0.018f, 0.005f, FigurePalette.White));
        }
        s.Curve(FigurePalette.LeatherDark, 0.022f, 0.022f, new Vector3(0.20f, 0.50f, 0.03f), new Vector3(0.12f, 0.42f, -0.165f), new Vector3(-0.04f, 0.24f, -0.200f), new Vector3(-0.19f, 0.08f, -0.13f));
    }

    /// <summary>An iron cap with a rim, a nose guard and mail over the neck.</summary>
    public static void Helmet(FigureShape s)
    {
        s.Loft(16, R(0f, 0.60f, 0.05f, 0.175f, 0.140f, FigurePalette.IronDark), R(0f, 0.72f, 0.045f, 0.172f, 0.145f, FigurePalette.IronDark), R(0f, 0.82f, 0.03f, 0.168f, 0.150f, FigurePalette.IronDark));
        s.Loft(16, 3, 0.4f, null, R(0f, 0.845f, 0f, 0.184f, 0.186f, FigurePalette.Iron), R(0f, 0.91f, 0f, 0.168f, 0.170f, FigurePalette.Iron), R(0f, 0.985f, 0f, 0.098f, 0.10f, FigurePalette.Iron), R(0f, 1.04f, 0f, 0.022f, 0.022f, FigurePalette.Iron));
        s.Loft(16, 1, 0.2f, null, R(0f, 0.835f, 0f, 0.194f, 0.196f, FigurePalette.IronDark), R(0f, 0.872f, 0f, 0.192f, 0.194f, FigurePalette.IronDark));
        s.Block(new Vector3(0f, 0.80f, -0.192f), new Vector3(0.036f, 0.13f, 0.028f), FigurePalette.IronDark, edge: 0.5f);
        for (int i = 0; i < 8; i++)
        {
            float a = Mathf.Tau * (i + 0.5f) / 8f;
            s.Blob(new Vector3(Mathf.Cos(a) * 0.194f, 0.853f, Mathf.Sin(a) * 0.196f), new Vector3(0.012f, 0.012f, 0.012f), FigurePalette.Brass, sides: 6);
        }
    }

    /// <summary>Leather over the shoulders of a fighter.</summary>
    public static void Shoulders(FigureShape s) => s
        .Loft(16, R(0f, 0.36f, 0f, 0.262f, 0.196f, FigurePalette.LeatherDark), R(0f, 0.385f, 0f, 0.262f, 0.196f, FigurePalette.Leather), R(0f, 0.48f, 0f, 0.245f, 0.180f, FigurePalette.Leather), R(0f, 0.60f, 0f, 0.13f, 0.12f, FigurePalette.Leather))
        .Both((f, side) => f.Blob(new Vector3(side * 0.245f, 0.555f, 0f), new Vector3(0.115f, 0.085f, 0.125f), FigurePalette.Leather, new Vector3(0f, 0f, -side * 0.45f), under: FigurePalette.LeatherDark));

    /// <summary>The round shield's face (team colour), then its iron rim and boss.</summary>
    public static void ShieldFace(FigureShape s) => s
        .Loft(20, 2, 0.05f, null, R(-0.085f, -0.40f, -0.06f, 0.262f, 0.262f, Colors.White), R(-0.112f, -0.40f, -0.06f, 0.250f, 0.250f, Colors.White), R(-0.140f, -0.40f, -0.06f, 0.10f, 0.10f, Colors.White));

    public static void ShieldIron(FigureShape s)
    {
        s.Loft(20, 1, 0.05f, null, R(-0.075f, -0.40f, -0.06f, 0.278f, 0.278f, FigurePalette.IronDark), R(-0.106f, -0.40f, -0.06f, 0.278f, 0.278f, FigurePalette.IronDark), R(-0.108f, -0.40f, -0.06f, 0.235f, 0.235f, FigurePalette.IronDark));
        s.Loft(14, 2, 0.8f, null, R(-0.12f, -0.40f, -0.06f, 0.085f, 0.085f, FigurePalette.Iron), R(-0.15f, -0.40f, -0.06f, 0.065f, 0.065f, FigurePalette.Iron));
        for (int i = 0; i < 8; i++)
        {
            float a = Mathf.Tau * i / 8f;
            s.Blob(new Vector3(-0.107f, -0.40f + Mathf.Sin(a) * 0.257f, -0.06f + Mathf.Cos(a) * 0.257f), new Vector3(0.012f, 0.015f, 0.015f), FigurePalette.Brass, sides: 6);
        }
    }
}

/// <summary>Colours of a troll: the one of the caves and those of the themed caves (CaveBossModels49.cs). <see cref="Key"/> tells their meshes apart.</summary>
public sealed record TrollLook(string Key, Color Skin, Color Belly, Color Dark, Color Moss, Color Nose, Color Eyes, Color Stone, Color StoneDark)
{
    public static readonly TrollLook
        Cave = new("", new(0.42f, 0.52f, 0.36f), new(0.62f, 0.66f, 0.46f), new(0.30f, 0.38f, 0.27f), new(0.33f, 0.45f, 0.14f), new(0.62f, 0.45f, 0.36f),
            new(1f, 0.82f, 0.2f), new(0.55f, 0.54f, 0.51f), new(0.42f, 0.41f, 0.40f)),
        Frost = new(".frost", new(0.56f, 0.67f, 0.74f), new(0.80f, 0.87f, 0.90f), new(0.40f, 0.52f, 0.62f), new(0.92f, 0.96f, 1f), new(0.50f, 0.56f, 0.70f),
            new(0.55f, 0.95f, 1f), new(0.5f, 0.72f, 0.9f), new(0.72f, 0.9f, 1f)),
        Crystal = new(".crystal", new(0.40f, 0.33f, 0.50f), new(0.56f, 0.48f, 0.64f), new(0.27f, 0.21f, 0.35f), new(0.46f, 0.30f, 0.62f), new(0.50f, 0.34f, 0.48f),
            new(0.95f, 0.6f, 1f), new(0.5f, 0.38f, 0.72f), new(0.38f, 0.28f, 0.58f));
}

/// <summary>0.49: the parts of the cave troll (pivots like before: body 1.15, torso +0.05, arms ±0.7/0.95).</summary>
public static class TrollParts49
{
    static readonly Color Fur = new(0.42f, 0.27f, 0.16f), FurDark = new(0.30f, 0.19f, 0.11f), Claw = new(0.80f, 0.74f, 0.58f);

    public static void Leg(FigureShape s, TrollLook l)
    {
        s.Loft(14, R(0f, 0.12f, 0f, 0.27f, 0.28f, l.Skin), R(0f, -0.25f, -0.03f, 0.255f, 0.27f, l.Skin), R(0f, -0.58f, -0.05f, 0.195f, 0.21f, l.Skin), R(0f, -0.85f, 0f, 0.205f, 0.215f, l.Skin), R(0f, -1.02f, 0f, 0.215f, 0.225f, l.Dark));
        s.Blob(new Vector3(0f, -0.60f, -0.215f), new Vector3(0.11f, 0.09f, 0.06f), l.Dark); // knee
        s.Blob(new Vector3(0f, -1.06f, -0.14f), new Vector3(0.24f, 0.115f, 0.34f), l.Dark, sides: 14);
        for (int i = -1; i <= 1; i++)
        {
            s.Blob(new Vector3(i * 0.135f, -1.08f, -0.42f + Mathf.Abs(i) * 0.05f), new Vector3(0.082f, 0.082f, 0.11f), l.Dark, sides: 10);
            s.Blob(new Vector3(i * 0.135f, -1.065f, -0.515f + Mathf.Abs(i) * 0.05f), new Vector3(0.05f, 0.042f, 0.045f), Claw, sides: 8);
        }
    }

    public static void Torso(FigureShape s, TrollLook l)
    {
        // A pear with a round belly, high shoulders and a hump.
        s.Loft(20, R(0f, -0.12f, 0.03f, 0.42f, 0.38f, l.Skin), R(0f, 0.12f, 0.00f, 0.59f, 0.52f, l.Skin, l.Belly), R(0f, 0.42f, -0.02f, 0.65f, 0.57f, l.Skin, l.Belly), R(0f, 0.75f, 0.05f, 0.66f, 0.50f, l.Skin, l.Belly),
            R(0f, 1.02f, 0.10f, 0.63f, 0.44f, l.Skin), R(0f, 1.22f, 0.09f, 0.42f, 0.36f, l.Skin), R(0f, 1.32f, 0.04f, 0.22f, 0.24f, l.Skin));
        s.Blob(new Vector3(0f, 0.36f, -0.60f), new Vector3(0.035f, 0.045f, 0.02f), l.Dark, sides: 8); // navel
        // Chest muscles.
        s.Both((f, side) => f.Blob(new Vector3(side * 0.23f, 0.86f, -0.33f), new Vector3(0.24f, 0.16f, 0.12f), l.Belly, new Vector3(-0.35f, side * 0.3f, 0f)));
        // Fur around the hips, belt, bone buckle.
        s.Loft(20, 2, 0.1f, null, R(0f, -0.27f, 0.02f, 0.60f, 0.56f, FurDark), R(0f, -0.20f, 0.02f, 0.62f, 0.565f, Fur), R(0f, 0.14f, 0f, 0.615f, 0.545f, Fur));
        for (int i = 0; i < 14; i++) // ragged hem
        {
            float a = Mathf.Tau * i / 14f;
            var at = new Vector3(Mathf.Cos(a) * 0.55f, -0.24f, 0.02f + Mathf.Sin(a) * 0.51f);
            s.Loft(8, new Ring(at, 0.10f, 0.06f, FurDark), new Ring(at + new Vector3(0f, -0.10f - 0.05f * (i % 3), 0f), 0.02f, 0.02f, FurDark));
        }
        s.Loft(20, 1, 0.1f, null, R(0f, 0.09f, 0f, 0.63f, 0.56f, FigurePalette.LeatherDark), R(0f, 0.21f, 0f, 0.645f, 0.575f, FigurePalette.LeatherDark));
        s.Blob(new Vector3(0f, 0.15f, -0.575f), new Vector3(0.115f, 0.10f, 0.055f), FigurePalette.Bone); // a skull as buckle
        s.Both((f, side) => f.Blob(new Vector3(side * 0.042f, 0.16f, -0.622f), new Vector3(0.026f, 0.030f, 0.016f), FigurePalette.Eye, sides: 8));
        // Neck and head, pushed forward.
        s.Loft(14, R(0f, 1.05f, 0.02f, 0.32f, 0.28f, l.Skin), R(0f, 1.20f, -0.20f, 0.27f, 0.25f, l.Skin));
        s.Blob(new Vector3(0f, 1.32f, -0.30f), new Vector3(0.285f, 0.27f, 0.28f), l.Skin, sides: 18);
        s.Blob(new Vector3(0f, 1.155f, -0.41f), new Vector3(0.265f, 0.145f, 0.215f), l.Skin, sides: 16, under: l.Belly); // jaw
        s.Curve(FigurePalette.LeatherDark, 0.016f, 0.016f, new Vector3(-0.20f, 1.20f, -0.555f), new Vector3(-0.10f, 1.175f, -0.622f), new Vector3(0f, 1.185f, -0.642f), new Vector3(0.10f, 1.175f, -0.622f), new Vector3(0.20f, 1.20f, -0.555f)); // mouth
        s.Blob(new Vector3(0f, 1.295f, -0.615f), new Vector3(0.095f, 0.10f, 0.105f), l.Nose);
        s.Loft(12, R(-0.21f, 1.43f, -0.50f, 0.05f, 0.05f, l.Dark), R(-0.08f, 1.415f, -0.575f, 0.062f, 0.062f, l.Dark), R(0.08f, 1.415f, -0.575f, 0.062f, 0.062f, l.Dark), R(0.21f, 1.43f, -0.50f, 0.05f, 0.05f, l.Dark)); // brow
        s.Both((f, side) =>
        {
            f.Blob(new Vector3(side * 0.115f, 1.355f, -0.545f), new Vector3(0.050f, 0.043f, 0.034f), l.Eyes, sides: 10);
            f.Blob(new Vector3(side * 0.108f, 1.352f, -0.574f), new Vector3(0.018f, 0.026f, 0.012f), FigurePalette.Eye, sides: 8);
            f.Curve(FigurePalette.Bone, 0.042f, 0.007f, new Vector3(side * 0.145f, 1.14f, -0.57f), new Vector3(side * 0.165f, 1.22f, -0.605f), new Vector3(side * 0.17f, 1.32f, -0.595f)); // tusk
            f.Loft(10, R(side * 0.25f, 1.34f, -0.24f, 0.07f, 0.095f, l.Skin), R(side * 0.38f, 1.39f, -0.20f, 0.045f, 0.075f, l.Skin), R(side * 0.52f, 1.45f, -0.14f, 0.010f, 0.012f, l.Dark)); // ear
            // Moss on the shoulders.
            f.Blob(new Vector3(side * 0.44f, 1.15f, 0.10f), new Vector3(0.22f, 0.075f, 0.24f), l.Moss, new Vector3(0.1f, 0f, -side * 0.42f));
            f.Blob(new Vector3(side * 0.36f, 1.10f, 0.33f), new Vector3(0.14f, 0.13f, 0.07f), l.Moss, new Vector3(0.5f, 0f, 0f));
        });
        // A tuft of moss hair and warts on the hump.
        for (int i = 0; i < 5; i++)
        {
            float x = (i - 2) * 0.075f;
            s.Curve(l.Moss, 0.055f, 0.008f, new Vector3(x, 1.53f - Mathf.Abs(x) * 0.35f, -0.26f), new Vector3(x * 1.5f, 1.66f - Mathf.Abs(x) * 0.5f, -0.18f), new Vector3(x * 2.1f, 1.68f - Mathf.Abs(x) * 0.7f, -0.05f));
        }
        foreach (var (x, y, z, r) in new[] { (0.22f, 0.85f, 0.51f, 0.06f), (-0.16f, 0.64f, 0.575f, 0.075f), (0.05f, 1.02f, 0.515f, 0.05f), (-0.36f, 0.93f, 0.42f, 0.055f) })
            s.Blob(new Vector3(x, y, z), new Vector3(r, r, r * 0.6f), l.Dark, sides: 10);
    }

    public static void Arm(FigureShape s, float side, TrollLook l)
    {
        s.Loft(14, R(-side * 0.05f, 0.12f, 0.03f, 0.20f, 0.22f, l.Skin), R(0f, -0.05f, 0.02f, 0.245f, 0.25f, l.Skin), R(0f, -0.42f, 0f, 0.185f, 0.195f, l.Skin), R(0f, -0.72f, -0.03f, 0.195f, 0.205f, l.Skin), R(0f, -0.95f, -0.04f, 0.225f, 0.23f, l.Skin), R(0f, -1.10f, -0.04f, 0.16f, 0.17f, l.Dark));
        s.Loft(14, 1, 0.2f, null, R(0f, -0.93f, -0.04f, 0.242f, 0.247f, FigurePalette.LeatherDark), R(0f, -1.04f, -0.04f, 0.215f, 0.222f, FigurePalette.LeatherDark));
        s.Blob(new Vector3(0f, -1.21f, -0.04f), new Vector3(0.17f, 0.17f, 0.19f), l.Dark, sides: 14);
        for (int i = 0; i < 3; i++) // fingers, closed around the club
        {
            float z = -0.15f + i * 0.11f;
            s.Curve(l.Dark, 0.062f, 0.052f, new Vector3(side * 0.12f, -1.24f, z), new Vector3(side * 0.07f, -1.36f, z), new Vector3(-side * 0.05f, -1.36f, z));
        }
        s.Curve(l.Dark, 0.065f, 0.055f, new Vector3(-side * 0.12f, -1.17f, -0.10f), new Vector3(-side * 0.17f, -1.27f, -0.17f), new Vector3(-side * 0.09f, -1.35f, -0.21f)); // thumb
    }

    /// <summary>A tree trunk with a boulder tied to its end.</summary>
    public static void Club(FigureShape s, TrollLook l)
    {
        s.Loft(12, R(0f, -1.22f, 0.32f, 0.075f, 0.075f, FigurePalette.WoodDark), R(0f, -1.22f, 0.10f, 0.065f, 0.065f, FigurePalette.WoodDark), R(0f, -1.22f, -0.45f, 0.085f, 0.085f, FigurePalette.Wood), R(0f, -1.22f, -0.72f, 0.11f, 0.11f, FigurePalette.Wood));
        s.Block(new Vector3(0f, -1.22f, -0.97f), new Vector3(0.60f, 0.54f, 0.62f), l.Stone, new Vector3(0.12f, 0.2f, 0.25f), 0.62f);
        s.Block(new Vector3(0.17f, -1.10f, -1.13f), new Vector3(0.30f, 0.28f, 0.30f), l.StoneDark, new Vector3(0.6f, 0.3f, 0.5f), 0.6f);
        s.Block(new Vector3(-0.18f, -1.33f, -1.10f), new Vector3(0.28f, 0.26f, 0.30f), l.StoneDark, new Vector3(0.2f, 0.7f, 0.1f), 0.6f);
        foreach (float z in new[] { -0.55f, -0.61f, -0.67f })
            s.Loft(12, 1, 0.2f, null, R(0f, -1.22f, z, 0.122f, 0.122f, FigurePalette.Rope), R(0f, -1.22f, z - 0.042f, 0.126f, 0.126f, FigurePalette.Rope));
        foreach (float turn in new[] { 0.5f, -0.5f }) // the ropes over the stone
        {
            var pts = new Vector3[9];
            for (int i = 0; i < pts.Length; i++)
            {
                float a = Mathf.Lerp(-2.0f, 2.0f, i / 8f);
                pts[i] = new Vector3(0f, -1.22f, -0.95f) + Basis.FromEuler(new Vector3(0f, 0f, turn)) * new Vector3(Mathf.Sin(a) * 0.315f, 0f, -Mathf.Cos(a) * 0.335f);
            }
            s.Curve(FigurePalette.Rope, 0.026f, 0.026f, pts);
        }
    }
}
