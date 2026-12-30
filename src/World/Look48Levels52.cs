using System;
using System.Collections.Generic;
using Godot;

namespace Gnomeworks.World;

// 0.52.1: levels of buildings that src/World/Rise does not draw: the plain model gets parts of its own (AddLevel, the mine),
// and a level has its own shifts (Dress). The roof parts are shared with src/World/Rise. Measures are those of the drawn
// models (before ModelSizes scales them); BuildingModels.Create calls both.
static partial class Look48
{
    /// <summary>Level (0 = the first) of the model being made: other levels have their own shifts in Look48Settle.cs.</summary>
    [ThreadStatic] static int _level;

    static readonly StandardMaterial3D CrystalBlue = C(0.45f, 0.88f, 0.98f);

    /// <summary>Before a model is made: the level of its shifts. Always followed by <see cref="Undress"/>.</summary>
    public static void Dress(int level) => _level = level;

    public static void Undress() => _level = 0;

    static string Plain(string id) => id.StartsWith("building.") ? id["building.".Length..] : id;

    // ---------------------------------------------------------------- parts for roofs

    /// <summary>A gable roof (ridge along X) as the model draws it: centre, width, top of the walls, rise, depth of the filled gable.</summary>
    readonly record struct Roof(float X, float Z, float W, float Base, float Rise, float Depth)
    {
        public float Ridge => Base + Rise;
        /// <summary>Height of the roof plane at a Z.</summary>
        public float Y(float z) => Base + Rise * (1f - Mathf.Abs(z - Z) / (Depth / 2));
        /// <summary>Z on the front slope at a height.</summary>
        public float FrontZ(float y) => Z - Depth / 2 * (1f - (y - Base) / Rise);
    }

    /// <summary>A dormer on the front (or back) slope whose roof runs into the main roof.</summary>
    static void Dormer(Node3D root, Roof r, float x, float w, StandardMaterial3D[] tones, Random rng, bool back = false)
    {
        var side = back ? Group(root, new Vector3(0, 0, 2 * r.Z), 180) : root;
        if (back) x = -x;
        float low = r.Base + r.Rise * 0.2f, zf = r.FrontZ(low), h = Mathf.Min(w * 0.85f, r.Rise * 0.5f), rise = Mathf.Min(w * 0.42f, r.Rise * 0.24f);
        float zb = Mathf.Min(r.FrontZ(low + h + rise), r.Z - 0.02f);
        Box(side, w, h + 0.2f, zb - zf, Plaster, new Vector3(x, low + h / 2 - 0.1f, (zf + zb) / 2));
        var face = Group(side, new Vector3(x, low - 0.05f, zf));
        Window(face, 0, h * 0.55f, w * 0.44f, h * 0.55f, null, false);
        foreach (float s in new[] { -1f, 1f }) Box(face, w * 0.12f, h + 0.05f, 0.06f, WoodDark, new Vector3(s * w * 0.45f, h / 2, -0.012f));
        FrontGable(side, x, (zf + zb) / 2, zb - zf, w, low + h, rise, 2, w * 0.4f, tones, Plaster, WoodDark, rng);
    }

    /// <summary>A little louvred turret with a pointed roof on a ridge.</summary>
    static void Cupola(Node3D root, Vector3 ridge, float s, StandardMaterial3D[] tones, Material body = null, Material inside = null)
    {
        Box(root, 0.5f * s, 0.55f * s, 0.5f * s, body ?? Wood, ridge + new Vector3(0, 0.02f * s, 0));
        Box(root, 0.6f * s, 0.06f * s, 0.6f * s, WoodDark, ridge + new Vector3(0, 0.3f * s, 0));
        Box(root, 0.34f * s, 0.36f * s, 0.34f * s, inside ?? Dark, ridge + new Vector3(0, 0.5f * s, 0));
        foreach (float x in new[] { -0.2f, 0.2f })
        foreach (float z in new[] { -0.2f, 0.2f }) Box(root, 0.08f * s, 0.38f * s, 0.08f * s, WoodLight, ridge + new Vector3(x * s, 0.51f * s, z * s));
        Spire(root, ridge + new Vector3(0, 0.68f * s, 0), 0.5f * s, 0.03f * s, 0.5f * s, 3, 4, tones);
        Ball(root, 0.06f * s, Brass, ridge + new Vector3(0, 1.2f * s, 0), null, 7);
    }

    /// <summary>A weather vane: rod, arrow and a ball.</summary>
    static void Vane(Node3D root, Vector3 foot, float s = 1f)
    {
        Cyl(root, 0.02f * s, 0.028f * s, 0.75f * s, Iron, foot + new Vector3(0, 0.3f * s, 0), null, 6);
        Ball(root, 0.055f * s, Brass, foot + new Vector3(0, 0.36f * s, 0), null, 7);
        Beam(root, foot + new Vector3(-0.24f * s, 0.58f * s, 0), foot + new Vector3(0.24f * s, 0.58f * s, 0), 0.035f * s, Brass);
        Box(root, 0.13f * s, 0.13f * s, 0.022f, Brass, foot + new Vector3(0.24f * s, 0.58f * s, 0), new Vector3(0, 0, 45));
        Box(root, 0.12f * s, 0.16f * s, 0.024f, Red, foot + new Vector3(-0.22f * s, 0.58f * s, 0));
    }

    /// <summary>A brass crest along a ridge with balls at the ends.</summary>
    static void Crest(Node3D root, Roof r)
    {
        float y = r.Ridge + 0.13f, half = r.W / 2 + 0.05f;
        Box(root, 2 * half, 0.05f, 0.07f, Brass, new Vector3(r.X, y, r.Z));
        int n = Mathf.Max(3, Mathf.RoundToInt(half * 2 / 0.4f));
        for (int i = 0; i <= n; i++)
            Box(root, 0.09f, 0.09f, 0.035f, Brass, new Vector3(r.X - half + i * 2 * half / n, y + 0.05f, r.Z), new Vector3(0, 0, 45));
        foreach (float s in new[] { -1f, 1f }) Ball(root, 0.075f, Brass, new Vector3(r.X + s * (half + 0.02f), y + 0.05f, r.Z), null, 8);
    }

    /// <summary>A cog wheel on a wall face.</summary>
    static void CogSign(Node3D face, float x, float y, float r, Material metal = null, float z = -0.07f)
    {
        metal ??= Brass;
        Ring(face, r * 0.62f, r, metal, new Vector3(x, y, z), new Vector3(90, 0, 0), 16);
        for (int i = 0; i < 8; i++)
        {
            float a = Mathf.Tau * i / 8;
            Box(face, r * 0.3f, r * 0.3f, 0.06f, metal, new Vector3(x + Mathf.Cos(a) * r, y + Mathf.Sin(a) * r, z), new Vector3(0, 0, Mathf.RadToDeg(a)));
        }
        foreach (int i in new[] { 0, 1 }) Box(face, r * 1.7f, r * 0.16f, 0.045f - i * 0.012f, metal, new Vector3(x, y, z), new Vector3(0, 0, 45 + i * 90));
        Cyl(face, r * 0.2f, r * 0.2f, -z + 0.09f, Iron, new Vector3(x, y, z / 2), new Vector3(90, 0, 0), 10);
    }

    static void LampPole(Node3D root, Vector3 foot, float h)
    {
        Cyl(root, 0.045f, 0.06f, h + 0.3f, WoodDark, foot + new Vector3(0, h / 2 - 0.15f, 0), null, 7);
        Beam(root, foot + new Vector3(0, h - 0.06f, 0), foot + new Vector3(0, h - 0.06f, -0.26f), 0.06f, WoodDark);
        Lantern(root, foot + new Vector3(0, h - 0.22f, -0.22f), 1.2f);
    }

    /// <summary>A crystal standing up, for portals.</summary>
    static void Shard(Node3D root, Vector3 foot, float h, float r, float lean = 0f)
    {
        var n = Group(root, foot);
        n.RotationDegrees = new Vector3(0, 30, lean);
        Cyl(n, r, r * 0.8f, h * 0.7f, CrystalBlue, new Vector3(0, h * 0.35f, 0), null, 6);
        Cyl(n, 0.01f, r, h * 0.35f, CrystalBlue, new Vector3(0, h * 0.86f, 0), null, 6);
    }

    // ---------------------------------------------------------------- the additions

    /// <summary>The parts a building gains with its level (1 = "II", 2 = "III", with those of II).</summary>
    public static void AddLevel(Node3D root, string id, int level)
    {
        if (root == null || level <= 0) return;
        id = Plain(id);
        bool third = level >= 2;
        switch (id)
        {
            case "mine":
            {
                foreach (float x in new[] { -1.65f, 1.65f }) LampPole(root, new Vector3(x, 0, -2.0f), 1.7f);
                Crate(root, new Vector3(-1.62f, 0, -1.55f), 0.42f, 12);
                Crate(root, new Vector3(-1.2f, 0, -1.75f), 0.34f, -20);
                Crate(root, new Vector3(-1.5f, 0.42f, -1.55f), 0.3f, 30);
                // A winding frame over the entrance yard; level III: its cog and lamps.
                foreach (float x in new[] { -1.15f, 1.15f }) Cyl(root, 0.09f, 0.11f, 3.4f, WoodDark, new Vector3(x, 1.4f, -2.1f), null, 8);
                Box(root, 2.7f, 0.18f, 0.2f, WoodDark, new Vector3(0, 3.08f, -2.1f));
                if (!third) break;
                CogSign(Group(root, new Vector3(0, 3.0f, -2.2f)), 0, 0, 0.42f, Brass);
                foreach (float x in new[] { -0.8f, 0.8f })
                {
                    Cyl(root, 0.015f, 0.015f, 0.3f, Iron, new Vector3(x, 2.88f, -2.1f), null, 5);
                    Lantern(root, new Vector3(x, 2.68f, -2.1f), 1.5f);
                }
                break;
            }
        }
    }

    static Vector3 Turn(float degrees, float r) => new(Mathf.Cos(Mathf.DegToRad(degrees)) * r, 0, Mathf.Sin(Mathf.DegToRad(degrees)) * r);

    /// <summary>A wall face at distance <paramref name="r"/> of a turned group (round towers).</summary>
    static Node3D AddFace(this Node3D turned, float r) => Group(turned, new Vector3(0, 0, -r));
}
