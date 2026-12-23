using Godot;
using static Gnomeworks.World.FigureShape;

namespace Gnomeworks.World;

/// <summary>0.49: the rider's horse and the gnome on it (pivots as in <see cref="RiderModel"/>: horse 1.0, neck, tail, legs, rider 0.42).</summary>
public static class RiderParts49
{
    static readonly Color Coat = new(0.60f, 0.36f, 0.19f), Belly = new(0.70f, 0.47f, 0.28f), Dark = new(0.36f, 0.21f, 0.13f), Mane = new(0.22f, 0.14f, 0.10f), Hoof = new(0.25f, 0.21f, 0.19f),
        Blaze = new(0.95f, 0.91f, 0.84f), Shirt = new(0.20f, 0.36f, 0.58f);

    public static void Body(FigureShape s)
    {
        s.Loft(18, R(0f, 0.09f, 0.72f, 0.17f, 0.19f, Coat), R(0f, 0.07f, 0.56f, 0.275f, 0.285f, Coat), R(0f, 0.01f, 0.24f, 0.295f, 0.30f, Coat), R(0f, -0.02f, -0.08f, 0.285f, 0.31f, Coat), R(0f, 0.03f, -0.42f, 0.275f, 0.305f, Coat), R(0f, 0.10f, -0.63f, 0.20f, 0.235f, Coat));
        // Girth, saddle with raised front and back.
        s.Loft(18, 1, 0.05f, null, R(0f, -0.005f, 0.06f, 0.306f, 0.322f, FigurePalette.LeatherDark), R(0f, -0.015f, -0.02f, 0.302f, 0.326f, FigurePalette.LeatherDark));
        s.Loft(14, R(0f, 0.385f, 0.30f, 0.135f, 0.085f, FigurePalette.LeatherDark), R(0f, 0.335f, 0.22f, 0.185f, 0.075f, FigurePalette.Leather), R(0f, 0.31f, 0.04f, 0.185f, 0.065f, FigurePalette.Leather), R(0f, 0.34f, -0.14f, 0.135f, 0.075f, FigurePalette.Leather), R(0f, 0.405f, -0.20f, 0.07f, 0.055f, FigurePalette.LeatherDark));
        s.Loft(12, R(-0.17f, 0.34f, 0.30f, 0.06f, 0.05f, FigurePalette.LeatherDark), R(0f, 0.42f, 0.32f, 0.065f, 0.05f, FigurePalette.LeatherDark), R(0.17f, 0.34f, 0.30f, 0.06f, 0.05f, FigurePalette.LeatherDark));
        // A rolled blanket behind the saddle.
        s.Loft(12, 2, 0.3f, null, R(-0.23f, 0.35f, 0.44f, 0.075f, 0.075f, FigurePalette.Rope), R(0.23f, 0.35f, 0.44f, 0.075f, 0.075f, FigurePalette.Rope));
        foreach (float x in new[] { -0.12f, 0.12f })
            s.Loft(12, 1, 0.1f, null, R(x - 0.015f, 0.35f, 0.44f, 0.083f, 0.083f, FigurePalette.LeatherDark), R(x + 0.015f, 0.35f, 0.44f, 0.083f, 0.083f, FigurePalette.LeatherDark));
        // Breast strap.
        s.Loft(18, 1, 0.05f, null, R(0f, 0.045f, -0.485f, 0.268f, 0.298f, FigurePalette.LeatherDark), R(0f, 0.055f, -0.52f, 0.260f, 0.288f, FigurePalette.LeatherDark));
        s.Blob(new Vector3(0f, -0.21f, -0.575f), new Vector3(0.04f, 0.04f, 0.025f), FigurePalette.Brass, sides: 10);
    }

    /// <summary>Saddle cloth hanging down on both sides (team colour), then its brass border.</summary>
    public static void Cloth(FigureShape s) => s
        .Loft(28, 3, 0f, p => p.Y > -0.17f, R(0f, 0.012f, 0.36f, 0.312f, 0.322f, Colors.White), R(0f, 0.00f, 0.10f, 0.314f, 0.332f, Colors.White), R(0f, -0.015f, -0.26f, 0.303f, 0.334f, Colors.White));

    public static void ClothEdge(FigureShape s) => s
        .Loft(28, 1, 0f, p => p.Y > -0.17f, R(0f, 0.013f, 0.385f, 0.309f, 0.320f, FigurePalette.Brass), R(0f, 0.012f, 0.34f, 0.317f, 0.328f, FigurePalette.Brass))
        .Loft(28, 1, 0f, p => p.Y > -0.17f, R(0f, -0.012f, -0.235f, 0.309f, 0.339f, FigurePalette.Brass), R(0f, -0.014f, -0.28f, 0.306f, 0.336f, FigurePalette.Brass));

    public static void Neck(FigureShape s)
    {
        s.Loft(16, R(0f, -0.12f, 0.10f, 0.19f, 0.27f, Coat), R(0f, 0.12f, -0.04f, 0.155f, 0.22f, Coat), R(0f, 0.38f, -0.17f, 0.115f, 0.16f, Coat), R(0f, 0.58f, -0.25f, 0.098f, 0.125f, Coat));
        // Head: broad cheeks, narrow bridge, soft dark muzzle.
        s.Loft(16, R(0f, 0.655f, -0.20f, 0.092f, 0.095f, Coat), R(0f, 0.635f, -0.31f, 0.118f, 0.142f, Coat), R(0f, 0.555f, -0.45f, 0.096f, 0.110f, Coat), R(0f, 0.475f, -0.58f, 0.078f, 0.083f, Dark), R(0f, 0.42f, -0.665f, 0.080f, 0.080f, Dark));
        s.Loft(10, R(0f, 0.725f, -0.415f, 0.030f, 0.020f, Blaze), R(0f, 0.655f, -0.495f, 0.036f, 0.020f, Blaze), R(0f, 0.575f, -0.585f, 0.022f, 0.016f, Blaze)); // blaze
        s.Both((f, side) =>
        {
            f.Loft(8, R(side * 0.062f, 0.74f, -0.225f, 0.040f, 0.030f, Coat), R(side * 0.075f, 0.82f, -0.23f, 0.034f, 0.024f, Coat), R(side * 0.080f, 0.905f, -0.25f, 0.006f, 0.006f, Dark)); // ear
            f.Blob(new Vector3(side * 0.104f, 0.675f, -0.385f), new Vector3(0.022f, 0.034f, 0.034f), FigurePalette.Eye, sides: 10);
            f.Blob(new Vector3(side * 0.122f, 0.688f, -0.392f), new Vector3(0.007f, 0.009f, 0.009f), FigurePalette.White, sides: 6);
            f.Blob(new Vector3(side * 0.050f, 0.445f, -0.722f), new Vector3(0.017f, 0.020f, 0.017f), FigurePalette.Eye, sides: 8); // nostril
            // Bridle and reins.
            f.Curve(FigurePalette.LeatherDark, 0.011f, 0.011f, new Vector3(side * 0.090f, 0.775f, -0.27f), new Vector3(side * 0.128f, 0.62f, -0.36f), new Vector3(side * 0.093f, 0.49f, -0.565f));
            f.Blob(new Vector3(side * 0.090f, 0.485f, -0.575f), new Vector3(0.018f, 0.028f, 0.028f), FigurePalette.Brass, sides: 8);
            f.Curve(FigurePalette.LeatherDark, 0.009f, 0.009f, new Vector3(side * 0.095f, 0.48f, -0.57f), new Vector3(side * 0.165f, 0.34f, -0.22f), new Vector3(side * 0.12f, 0.38f, 0.10f), new Vector3(-0.09f, 0.49f, 0.30f));
        });
        s.Loft(14, 1, 0.1f, null, R(0f, 0.505f, -0.535f, 0.090f, 0.097f, FigurePalette.LeatherDark), R(0f, 0.488f, -0.56f, 0.087f, 0.093f, FigurePalette.LeatherDark));
        // Mane: locks along the crest and a forelock.
        for (int i = 0; i < 7; i++)
        {
            float t = i / 6f;
            var at = new Vector3(0f, Mathf.Lerp(0.74f, 0.12f, t), Mathf.Lerp(-0.155f, 0.17f, t));
            float side = i % 2 == 0 ? 1f : 0.75f;
            s.Loft(8, new Ring(at + new Vector3(-0.012f, 0.025f, 0f), 0.040f, 0.060f, Mane), new Ring(at + new Vector3(0.065f * side, -0.04f, 0.01f), 0.036f, 0.062f, Mane), new Ring(at + new Vector3(0.125f + 0.02f * t, -0.17f, 0.015f), 0.018f, 0.030f, Mane));
        }
        s.Curve(Mane, 0.045f, 0.012f, new Vector3(0f, 0.775f, -0.24f), new Vector3(0.012f, 0.765f, -0.33f), new Vector3(0.02f, 0.70f, -0.425f));
    }

    public static void Tail(FigureShape s) => s
        .Loft(10, R(0f, 0.02f, -0.06f, 0.050f, 0.050f, Coat), R(0f, 0.03f, 0.05f, 0.060f, 0.060f, Mane), R(0f, -0.10f, 0.16f, 0.085f, 0.075f, Mane), R(0f, -0.38f, 0.20f, 0.085f, 0.075f, Mane), R(0f, -0.60f, 0.16f, 0.018f, 0.018f, Mane));

    public static void HorseLeg(FigureShape s, bool sock)
    {
        var low = sock ? Blaze : Dark;
        s.Loft(12, R(0f, 0.14f, 0f, 0.115f, 0.17f, Coat), R(0f, -0.10f, 0f, 0.115f, 0.135f, Coat), R(0f, -0.30f, 0.005f, 0.074f, 0.084f, Coat), R(0f, -0.42f, 0f, 0.069f, 0.076f, Coat), R(0f, -0.54f, 0.005f, 0.052f, 0.056f, low), R(0f, -0.67f, 0f, 0.052f, 0.056f, low), R(0f, -0.735f, -0.005f, 0.068f, 0.074f, low));
        s.Loft(12, 1, 0.05f, null, R(0f, -0.735f, -0.01f, 0.069f, 0.076f, Hoof), R(0f, -0.85f, -0.03f, 0.092f, 0.102f, Hoof));
    }

    /// <summary>The gnome in the saddle without his right arm.</summary>
    public static void Rider(FigureShape s)
    {
        s.Loft(16, 3, 0.3f, null, R(0f, -0.02f, 0.02f, 0.205f, 0.19f, FigurePalette.LeatherDark), R(0f, 0.10f, 0f, 0.198f, 0.180f, Shirt), R(0f, 0.28f, 0f, 0.200f, 0.175f, Shirt), R(0f, 0.42f, 0f, 0.170f, 0.145f, Shirt), R(0f, 0.52f, 0f, 0.09f, 0.09f, Shirt));
        s.Loft(16, 1, 0.1f, null, R(0f, 0.085f, 0f, 0.216f, 0.198f, FigurePalette.LeatherDark), R(0f, 0.14f, 0f, 0.217f, 0.199f, FigurePalette.LeatherDark));
        s.Block(new Vector3(0f, 0.112f, -0.200f), new Vector3(0.085f, 0.07f, 0.03f), FigurePalette.Brass);
        s.Both((f, side) =>
        {
            f.Loft(10, R(side * 0.10f, 0.05f, 0.02f, 0.10f, 0.10f, FigurePalette.Leather), R(side * 0.27f, 0.04f, -0.14f, 0.092f, 0.092f, FigurePalette.Leather), R(side * 0.375f, -0.13f, -0.13f, 0.078f, 0.080f, FigurePalette.Leather));
            f.Loft(10, R(side * 0.365f, -0.10f, -0.13f, 0.098f, 0.098f, FigurePalette.LeatherDark), R(side * 0.378f, -0.15f, -0.125f, 0.094f, 0.094f, FigurePalette.LeatherDark), R(side * 0.38f, -0.32f, -0.10f, 0.078f, 0.082f, FigurePalette.Boot));
            f.Blob(new Vector3(side * 0.38f, -0.36f, -0.155f), new Vector3(0.078f, 0.068f, 0.135f), FigurePalette.Boot, under: FigurePalette.LeatherDark);
            f.Curve(FigurePalette.LeatherDark, 0.014f, 0.014f, new Vector3(side * 0.30f, -0.02f, -0.04f), new Vector3(side * 0.39f, -0.24f, -0.12f), new Vector3(side * 0.40f, -0.40f, -0.14f));
            f.Blob(new Vector3(side * 0.20f, 0.43f, 0f), new Vector3(0.095f, 0.075f, 0.10f), FigurePalette.Iron, new Vector3(0f, 0f, -side * 0.35f), under: FigurePalette.IronDark);
        });
        // Left arm with the reins.
        s.Loft(10, R(-0.18f, 0.42f, 0f, 0.075f, 0.078f, Shirt), R(-0.265f, 0.27f, -0.05f, 0.068f, 0.070f, Shirt), R(-0.17f, 0.22f, -0.20f, 0.062f, 0.062f, Shirt));
        s.Loft(10, 1, 0.1f, null, R(-0.185f, 0.222f, -0.18f, 0.074f, 0.074f, FigurePalette.Leather), R(-0.145f, 0.22f, -0.235f, 0.070f, 0.070f, FigurePalette.Leather));
        s.Blob(new Vector3(-0.115f, 0.225f, -0.27f), new Vector3(0.056f, 0.056f, 0.056f), FigurePalette.Skin, sides: 10);
        GnomeParts49.Face(s, new Vector3(0f, 0.53f, 0f), 0.98f);
        GnomeParts49.Beard(s, new Vector3(0f, 0.53f, 0f), 0.98f, longBeard: true);
        // Helmet.
        s.Loft(16, 3, 0.4f, null, R(0f, 0.735f, 0f, 0.180f, 0.182f, FigurePalette.Iron), R(0f, 0.82f, 0f, 0.158f, 0.160f, FigurePalette.Iron), R(0f, 0.90f, 0f, 0.085f, 0.087f, FigurePalette.Iron), R(0f, 0.95f, 0f, 0.025f, 0.025f, FigurePalette.Iron));
        s.Loft(16, 1, 0.2f, null, R(0f, 0.715f, 0f, 0.194f, 0.196f, FigurePalette.IronDark), R(0f, 0.752f, 0f, 0.192f, 0.194f, FigurePalette.IronDark));
        s.Block(new Vector3(0f, 0.695f, -0.190f), new Vector3(0.034f, 0.10f, 0.026f), FigurePalette.IronDark, edge: 0.5f);
        s.Loft(8, 1, 0.3f, null, R(0f, 0.95f, 0f, 0.032f, 0.032f, FigurePalette.Brass), R(0f, 0.99f, 0f, 0.028f, 0.028f, FigurePalette.Brass));
    }

    /// <summary>Tabard and plume (team colour).</summary>
    public static void RiderTeam(FigureShape s)
    {
        s.Loft(16, 3, 0.1f, null, R(0f, 0.145f, 0f, 0.210f, 0.192f, Colors.White), R(0f, 0.28f, 0f, 0.212f, 0.187f, Colors.White), R(0f, 0.40f, 0f, 0.186f, 0.162f, Colors.White), R(0f, 0.47f, 0f, 0.14f, 0.128f, Colors.White));
        s.Loft(10, R(0f, 0.98f, 0f, 0.028f, 0.030f, Colors.White), R(0f, 1.07f, 0.05f, 0.040f, 0.065f, Colors.White), R(0f, 1.05f, 0.18f, 0.036f, 0.060f, Colors.White), R(0f, 0.91f, 0.27f, 0.012f, 0.016f, Colors.White));
    }

    public static void RiderArm(FigureShape s)
    {
        s.Loft(10, R(0f, 0.01f, 0f, 0.076f, 0.078f, Shirt), R(0f, -0.14f, 0f, 0.068f, 0.070f, Shirt), R(0f, -0.26f, 0f, 0.064f, 0.066f, Shirt));
        s.Loft(10, 1, 0.1f, null, R(0f, -0.22f, 0f, 0.077f, 0.079f, FigurePalette.Leather), R(0f, -0.31f, 0f, 0.072f, 0.074f, FigurePalette.Leather));
        s.Blob(new Vector3(0f, -0.365f, 0f), new Vector3(0.058f, 0.062f, 0.062f), FigurePalette.Skin, sides: 10);
        s.Loft(8, R(0f, -0.37f, 0.08f, 0.018f, 0.018f, FigurePalette.LeatherDark), R(0f, -0.37f, -0.06f, 0.018f, 0.018f, FigurePalette.LeatherDark));
        s.Blob(new Vector3(0f, -0.37f, 0.105f), new Vector3(0.03f, 0.03f, 0.03f), FigurePalette.Brass, sides: 8);
        s.Block(new Vector3(0f, -0.37f, -0.085f), new Vector3(0.045f, 0.20f, 0.04f), FigurePalette.Brass, edge: 0.45f);
        s.Loft(8, 2, 0.2f, null, R(0f, -0.37f, -0.10f, 0.011f, 0.042f, FigurePalette.Iron), R(0f, -0.37f, -0.60f, 0.010f, 0.036f, FigurePalette.Iron), R(0f, -0.37f, -0.76f, 0.003f, 0.004f, FigurePalette.Iron));
    }
}

/// <summary>
/// 0.49: the working gnome in the shapes of the hero (pivots as in <see cref="WorkerModel"/>). Sizes stay within those of the
/// soldiers' gear (SoldierLook), which lies over the same body.
/// </summary>
public static class GnomeParts49
{
    static readonly Color Coat = new(0.38f, 0.50f, 0.27f), CoatDark = new(0.28f, 0.38f, 0.20f), Pants = new(0.46f, 0.34f, 0.22f);

    public static void Leg(FigureShape s) => s
        .Loft(10, R(0f, 0.04f, 0f, 0.082f, 0.088f, Pants), R(0f, -0.15f, 0f, 0.074f, 0.080f, Pants))
        .Loft(10, R(0f, -0.13f, 0f, 0.092f, 0.096f, FigurePalette.LeatherDark), R(0f, -0.17f, 0f, 0.090f, 0.094f, FigurePalette.LeatherDark), R(0f, -0.28f, 0f, 0.076f, 0.086f, FigurePalette.Boot))
        .Blob(new Vector3(0f, -0.298f, -0.052f), new Vector3(0.080f, 0.068f, 0.138f), FigurePalette.Boot, under: FigurePalette.LeatherDark);

    public static void Torso(FigureShape s) => s
        .Loft(18, 3, 0.2f, null, R(0f, -0.035f, 0f, 0.258f, 0.240f, CoatDark), R(0f, -0.005f, 0f, 0.256f, 0.238f, CoatDark), R(0f, 0.01f, 0f, 0.252f, 0.234f, Coat), R(0f, 0.17f, -0.005f, 0.246f, 0.232f, Coat), R(0f, 0.30f, 0f, 0.236f, 0.212f, Coat), R(0f, 0.42f, 0f, 0.168f, 0.155f, Coat), R(0f, 0.48f, 0f, 0.09f, 0.09f, Coat))
        .Loft(18, 1, 0.1f, null, R(0f, 0.145f, -0.003f, 0.258f, 0.243f, FigurePalette.LeatherDark), R(0f, 0.200f, -0.003f, 0.257f, 0.242f, FigurePalette.LeatherDark))
        .Block(new Vector3(0f, 0.172f, -0.243f), new Vector3(0.092f, 0.076f, 0.030f), FigurePalette.Brass)
        .Block(new Vector3(0f, 0.172f, -0.255f), new Vector3(0.048f, 0.036f, 0.018f), FigurePalette.LeatherDark);

    public static void Arm(FigureShape s) => s
        .Loft(10, R(0f, 0.02f, 0f, 0.075f, 0.080f, Coat), R(0f, -0.10f, 0f, 0.064f, 0.068f, Coat), R(0f, -0.19f, 0f, 0.060f, 0.062f, Coat))
        .Loft(10, 1, 0.1f, null, R(0f, -0.165f, 0f, 0.071f, 0.073f, CoatDark), R(0f, -0.215f, 0f, 0.069f, 0.071f, CoatDark))
        .Blob(new Vector3(0f, -0.262f, 0f), new Vector3(0.054f, 0.060f, 0.058f), FigurePalette.Skin, sides: 10)
        .Blob(new Vector3(0f, -0.250f, -0.055f), new Vector3(0.022f, 0.036f, 0.024f), FigurePalette.Skin, sides: 8);

    /// <summary>Head with round nose, rosy cheeks, friendly brows and pointed ears; <paramref name="o"/> = the neck.</summary>
    public static void Face(FigureShape s, Vector3 o, float k)
    {
        Vector3 P(float x, float y, float z) => o + new Vector3(x, y, z) * k;
        Vector3 V(float x, float y, float z) => new Vector3(x, y, z) * k;
        s.Blob(P(0f, 0.125f, 0f), V(0.160f, 0.162f, 0.158f), FigurePalette.Skin, sides: 16);
        s.Blob(P(0f, 0.105f, -0.172f), V(0.050f, 0.046f, 0.052f), FigurePalette.SkinPink, sides: 12);
        s.Both((f, side) =>
        {
            f.Blob(P(side * 0.088f, 0.098f, -0.118f), V(0.045f, 0.036f, 0.030f), FigurePalette.SkinPink, sides: 10);
            f.Blob(P(side * 0.060f, 0.158f, -0.136f), V(0.026f, 0.029f, 0.020f), FigurePalette.White, sides: 10);
            f.Blob(P(side * 0.058f, 0.156f, -0.151f), V(0.014f, 0.019f, 0.010f), FigurePalette.Eye, sides: 8);
            f.Block(P(side * 0.062f, 0.196f, -0.143f), V(0.066f, 0.024f, 0.032f), FigurePalette.White, new Vector3(0f, -side * 0.4f, -side * 0.15f), 0.6f);
            f.Loft(8, new Ring(P(side * 0.150f, 0.115f, 0f), 0.030f * k, 0.042f * k, FigurePalette.Skin), new Ring(P(side * 0.195f, 0.140f, 0.015f), 0.022f * k, 0.036f * k, FigurePalette.Skin), new Ring(P(side * 0.238f, 0.180f, 0.03f), 0.006f * k, 0.008f * k, FigurePalette.SkinPink));
        });
    }

    /// <summary>The white beard: over the chest like the hero's, or a short one that leaves a soldier's armour free.</summary>
    public static void Beard(FigureShape s, Vector3 o, float k, bool longBeard)
    {
        Ring B(float x, float y, float z, float w, float d) => new(o + new Vector3(x, y, z) * k, w * k, d * k, FigurePalette.White);
        if (longBeard)
        {
            s.Loft(16, B(0f, 0.105f, -0.055f, 0.150f, 0.095f), B(0f, 0.03f, -0.110f, 0.158f, 0.090f), B(0f, -0.09f, -0.175f, 0.140f, 0.078f), B(0f, -0.20f, -0.215f, 0.092f, 0.055f), B(0f, -0.285f, -0.232f, 0.022f, 0.022f));
            foreach (float side in new[] { -1f, 1f }) // two locks give it depth
                s.Curve(FigurePalette.White, 0.032f * k, 0.010f * k, o + new Vector3(side * 0.10f, 0.02f, -0.175f) * k, o + new Vector3(side * 0.085f, -0.10f, -0.232f) * k, o + new Vector3(side * 0.035f, -0.21f, -0.258f) * k);
        }
        else s.Loft(16, B(0f, 0.105f, -0.055f, 0.150f, 0.095f), B(0f, 0.03f, -0.108f, 0.155f, 0.085f), B(0f, -0.06f, -0.150f, 0.115f, 0.062f), B(0f, -0.13f, -0.170f, 0.030f, 0.026f));
        foreach (float side in new[] { -1f, 1f }) // moustache
            s.Curve(FigurePalette.White, 0.034f * k, 0.010f * k, o + new Vector3(side * 0.012f, 0.070f, -0.185f) * k, o + new Vector3(side * 0.070f, 0.052f, -0.182f) * k, o + new Vector3(side * 0.135f, 0.062f, -0.145f) * k);
    }

    public static void Head(FigureShape s, bool longBeard)
    {
        Face(s, Vector3.Zero, 1f);
        Beard(s, Vector3.Zero, 1f, longBeard);
    }

    /// <summary>The cap (white, tinted with the team colour): rolled brim, folds, the tip leaning back.</summary>
    public static void Cap(FigureShape s) => s
        .Loft(18, 1, 0.5f, null, R(0f, -0.020f, 0f, 0.180f, 0.180f, new Color(0.86f, 0.86f, 0.86f)), R(0f, 0.022f, 0f, 0.180f, 0.180f, new Color(0.86f, 0.86f, 0.86f)))
        .Loft(18, R(0f, 0.02f, 0f, 0.166f, 0.166f, Colors.White), R(0f, 0.11f, 0.005f, 0.142f, 0.142f, Colors.White), R(0f, 0.22f, 0.02f, 0.105f, 0.105f, Colors.White), R(0f, 0.32f, 0.055f, 0.072f, 0.074f, Colors.White), R(0f, 0.41f, 0.115f, 0.044f, 0.046f, Colors.White), R(0f, 0.455f, 0.195f, 0.018f, 0.018f, Colors.White));
}

/// <summary>0.49: the wolf (pivots as in <see cref="WolfModel"/>: body 0.55, head, jaw, tail, legs).</summary>
public static class WolfParts49
{
    static readonly Color Fur = new(0.53f, 0.51f, 0.50f), Back = new(0.33f, 0.32f, 0.33f), Light = new(0.82f, 0.78f, 0.71f), Nose = new(0.10f, 0.08f, 0.08f), Glow = new(0.98f, 0.76f, 0.18f);

    public static void Body(FigureShape s)
    {
        s.Loft(16, R(0f, 0.05f, 0.42f, 0.105f, 0.12f, Fur), R(0f, 0.035f, 0.30f, 0.160f, 0.170f, Fur), R(0f, 0.015f, 0.06f, 0.152f, 0.160f, Fur), R(0f, 0.00f, -0.20f, 0.185f, 0.215f, Fur), R(0f, 0.05f, -0.38f, 0.165f, 0.190f, Fur), R(0f, 0.12f, -0.50f, 0.125f, 0.135f, Fur));
        s.Loft(12, R(0f, -0.055f, 0.22f, 0.110f, 0.105f, Light), R(0f, -0.065f, 0.0f, 0.118f, 0.112f, Light), R(0f, -0.07f, -0.22f, 0.145f, 0.158f, Light), R(0f, 0.00f, -0.42f, 0.125f, 0.135f, Light)); // belly and chest
        // The dark saddle on the back and a bristling ruff.
        s.Loft(12, R(0f, 0.115f, 0.40f, 0.075f, 0.055f, Back), R(0f, 0.130f, 0.20f, 0.110f, 0.066f, Back), R(0f, 0.140f, -0.08f, 0.120f, 0.075f, Back), R(0f, 0.190f, -0.32f, 0.115f, 0.070f, Back));
        for (int row = 0; row < 3; row++)
            for (int i = -2; i <= 2; i++)
            {
                float a = i * 0.62f, z = -0.44f + row * 0.11f, r = 0.165f + row * 0.012f;
                var o = new Vector3(Mathf.Sin(a) * r, 0.055f - row * 0.012f + Mathf.Cos(a) * r * 1.05f, z);
                var outward = new Vector3(Mathf.Sin(a), Mathf.Cos(a), 0f);
                s.Curve(Mathf.Abs(i) == 2 ? Fur : Back, 0.052f, 0.006f, o - outward * 0.03f, o + outward * 0.018f + new Vector3(0f, 0f, 0.07f), o + outward * 0.035f + new Vector3(0f, 0f, 0.15f));
            }
    }

    public static void Head(FigureShape s)
    {
        s.Blob(new Vector3(0f, 0.01f, -0.01f), new Vector3(0.130f, 0.125f, 0.145f), Fur, sides: 14);
        s.Loft(12, R(0f, 0.005f, -0.09f, 0.088f, 0.080f, Fur), R(0f, -0.015f, -0.17f, 0.064f, 0.058f, Fur), R(0f, -0.022f, -0.265f, 0.046f, 0.042f, Fur)); // bridge
        s.Loft(12, R(0f, -0.045f, -0.06f, 0.092f, 0.052f, Light), R(0f, -0.050f, -0.17f, 0.066f, 0.036f, Light), R(0f, -0.048f, -0.265f, 0.047f, 0.026f, Light)); // lips
        s.Blob(new Vector3(0f, -0.006f, -0.300f), new Vector3(0.031f, 0.025f, 0.024f), Nose, sides: 10);
        s.Both((f, side) =>
        {
            f.Blob(new Vector3(side * 0.095f, -0.03f, -0.01f), new Vector3(0.050f, 0.075f, 0.085f), Light, new Vector3(0f, 0f, side * 0.3f), 10); // cheek
            f.Loft(8, R(side * 0.075f, 0.09f, 0.02f, 0.045f, 0.030f, Back), R(side * 0.092f, 0.165f, 0.025f, 0.030f, 0.020f, Back), R(side * 0.100f, 0.225f, 0.02f, 0.005f, 0.005f, Back)); // ear
            f.Blob(new Vector3(side * 0.056f, 0.042f, -0.123f), new Vector3(0.022f, 0.016f, 0.014f), Glow, new Vector3(0f, 0f, side * 0.45f), 8);
            f.Blob(new Vector3(side * 0.054f, 0.042f, -0.135f), new Vector3(0.007f, 0.012f, 0.006f), Nose, sides: 6);
            f.Block(new Vector3(side * 0.058f, 0.064f, -0.118f), new Vector3(0.066f, 0.018f, 0.035f), Back, new Vector3(0f, -side * 0.4f, side * 0.45f), 0.5f); // brow
            f.Curve(FigurePalette.White, 0.009f, 0.002f, new Vector3(side * 0.036f, -0.060f, -0.245f), new Vector3(side * 0.036f, -0.100f, -0.250f)); // fang
        });
    }

    public static void Jaw(FigureShape s)
    {
        s.Loft(10, R(0f, 0f, 0.02f, 0.066f, 0.024f, Light), R(0f, 0f, -0.10f, 0.050f, 0.020f, Light), R(0f, 0.002f, -0.185f, 0.034f, 0.015f, Light));
        s.Loft(8, R(0f, 0.014f, 0f, 0.040f, 0.012f, FigurePalette.SkinPink), R(0f, 0.018f, -0.15f, 0.026f, 0.009f, FigurePalette.SkinPink));
    }

    public static void Tail(FigureShape s) => s
        .Loft(10, R(0f, 0.04f, -0.08f, 0.055f, 0.055f, Fur), R(0f, -0.02f, 0.04f, 0.062f, 0.062f, Back), R(0f, -0.14f, 0.17f, 0.085f, 0.082f, Back), R(0f, -0.26f, 0.27f, 0.066f, 0.064f, Fur), R(0f, -0.34f, 0.335f, 0.014f, 0.014f, Light));

    public static void Leg(FigureShape s, bool front)
    {
        float bend = front ? 0f : 0.055f;
        s.Loft(10, R(0f, 0.09f, 0f, 0.070f, front ? 0.085f : 0.115f, Fur), R(0f, -0.08f, front ? 0f : -0.015f, 0.058f, front ? 0.066f : 0.082f, Fur), R(0f, -0.24f, bend, 0.040f, 0.044f, Fur), R(0f, -0.42f, bend * 0.5f, 0.036f, 0.038f, Light));
        s.Blob(new Vector3(0f, -0.440f, bend * 0.5f - 0.030f), new Vector3(0.050f, 0.034f, 0.070f), Light, sides: 10);
    }
}
