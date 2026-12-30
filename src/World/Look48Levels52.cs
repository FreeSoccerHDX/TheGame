using System;
using System.Collections.Generic;
using Godot;

namespace Gnomeworks.World;

// 0.52.1: every level of a work building shows. Two things change with a level: the roof climbs one step on the ladder
// thatch, shingles, red tiles, slate, copper (Dress, while the plain model is made), and the building gets
// parts of its own (AddLevel): dormers, cupolas, a second chimney, a pump at the well, a roof on the stone tower.
// Measures are those of the drawn models (before ModelSizes scales them); BuildingModels.Create calls both.
static partial class Look48
{
    /// <summary>Level (0 = the first) of the model being made: other levels have their own shifts in Look48Settle.cs.</summary>
    [ThreadStatic] static int _level;
    [ThreadStatic] static (StandardMaterial3D[] From, StandardMaterial3D[] To) _roof;

    static readonly StandardMaterial3D CrystalBlue = C(0.45f, 0.88f, 0.98f);

    static (StandardMaterial3D[] From, StandardMaterial3D[] Second, StandardMaterial3D[] Third) RoofLadder(string id) => id switch
    {
        "storehouse" or "sawmill" or "toolmaker" => (Bark, RedTiles, Slate),
        "hunter" => (Bark, Slate, CopperTiles),
        "gatherer" => (Thatch, Bark, RedTiles),
        "coop" => (Thatch, RedTiles, Slate),
        "forester" => (Moss, RedTiles, CopperTiles),
        "woodcutter_hut" => (Moss, RedTiles, Slate),
        "fisher" or "harbour" => (Teal, Slate, CopperTiles),
        "well" or "mill" or "watchtower" or "brickworks" or "weaving_mill" => (RedTiles, Slate, CopperTiles),
        "smelter" or "weapon_smith" => (Slate, Teal, CopperTiles),
        _ => default,
    };

    /// <summary>Before a model is made: the materials of this level. Always followed by <see cref="Undress"/>.</summary>
    public static void Dress(string id, int level)
    {
        _level = level;
        _roof = default;
        var (from, second, third) = RoofLadder(Plain(id));
        if (level > 0 && from != null && !Rises(id)) _roof = (from, level == 1 ? second : third);
    }

    public static void Undress() => (_level, _roof) = (0, default);

    /// <summary>The roof tones of this level: Shakes and Spire ask here, so logs and boards of the same tones stay wood.</summary>
    static StandardMaterial3D[] RoofTones(StandardMaterial3D[] tones) => tones != null && ReferenceEquals(tones, _roof.From) ? _roof.To : tones;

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

    /// <summary>A lean-to with firewood along a side wall: x = wall, reach outwards.</summary>
    static void WoodShed(Node3D root, float wallX, float reach, float z0, float z1, float high, float low, StandardMaterial3D[] tones, Random rng)
    {
        float s = Mathf.Sign(reach), out_ = wallX + reach, len = z1 - z0, mid = (z0 + z1) / 2;
        foreach (float z in new[] { z0 + 0.08f, z1 - 0.08f }) Box(root, 0.09f, low, 0.09f, WoodDark, new Vector3(out_ - s * 0.07f, low / 2, z));
        var turned = Group(root, new Vector3(0, 0, mid), 90); // eave along Z
        Shakes(turned, new Vector3(0, low, out_ + s * 0.08f), new Vector3(0, high, wallX - s * 0.02f), len + 0.16f, 3, 0.3f, 0.05f, tones, rng);
        Box(root, Mathf.Abs(reach) - 0.12f, 0.06f, len - 0.2f, Wood, new Vector3(wallX + reach / 2, 0.06f, mid));
        Logs(root, new Vector3(wallX + reach / 2, 0.09f, mid), 0, 2, 0.09f, len - 0.35f, rng);
    }

    // ---------------------------------------------------------------- the additions

    /// <summary>The parts a building gains with its level (1 = "II", 2 = "III", with those of II).</summary>
    public static void AddLevel(Node3D root, string id, int level)
    {
        _roof = default; // the parts below name their own materials
        if (root == null || level <= 0) return;
        id = Plain(id);
        bool third = level >= 2;
        var rng = new Random(700 + id.Length * 31 + level);
        var (_, second, last) = RoofLadder(id);
        var tones = third ? last : second;
        switch (id)
        {
            case "storehouse":
            {
                foreach (float x in third ? new[] { -1.05f, 1.05f } : new[] { 0f }) Cupola(root, new Vector3(x, 3.12f, 0.1f), 1f, tones);
                foreach (float x in new[] { -1.94f, 1.94f }) Box(root, 0.1f, 0.5f, 3.3f, third ? StoneLight : Wood, new Vector3(x, 0.62f, 0.05f));
                if (!third) break;
                CogSign(Group(root, new Vector3(0.95f, 2.8f, -1.86f)), 0, 0, 0.24f);
                break;
            }
            case "mill":
            {
                // A fantail at the back turns the cap into the wind.
                Beam(root, new Vector3(0, 3.35f, 0.5f), new Vector3(0, 3.72f, 1.3f), 0.1f, WoodDark);
                Beam(root, new Vector3(0, 3.05f, 0.7f), new Vector3(0, 3.66f, 1.22f), 0.07f, WoodDark);
                var fan = Group(root, new Vector3(0, 3.75f, 1.36f));
                Cyl(fan, 0.07f, 0.07f, 0.18f, Brass, Vector3.Zero, new Vector3(90, 0, 0), 8);
                for (int i = 0; i < 6; i++)
                {
                    float a = 60 * i, rad = Mathf.DegToRad(a);
                    Box(fan, 0.4f, 0.14f, 0.025f, i % 2 == 0 ? Cream : Red, new Vector3(Mathf.Cos(rad) * 0.25f, Mathf.Sin(rad) * 0.25f, 0.03f), new Vector3(20, 0, a));
                }
                if (!third) break;
                // Grain silo at the back corner.
                var at = new Vector3(-1.16f, 0, 1.14f);
                Cyl(root, 0.32f, 0.32f, 1.5f, WoodLight, at + new Vector3(0, 0.83f, 0), null, 14);
                foreach (float y in new[] { 0.3f, 0.85f, 1.4f }) Cyl(root, 0.335f, 0.335f, 0.06f, Iron, at + new Vector3(0, y, 0), null, 14);
                Spire(root, at + new Vector3(0, 1.56f, 0), 0.42f, 0.02f, 0.42f, 3, 10, tones);
                Ball(root, 0.05f, Brass, at + new Vector3(0, 2.0f, 0), null, 7);
                break;
            }
            case "sawmill":
            {
                var r = new Roof(0, 0, 2.76f, 2.25f, 0.95f, 2.86f);
                if (!third) { Cupola(root, new Vector3(0, r.Ridge, 0), 0.8f, tones); break; }
                foreach (float x in new[] { -0.8f, 0.8f }) Cupola(root, new Vector3(x, r.Ridge, 0), 0.8f, tones);
                Dormer(root, r, 0, 0.62f, tones, rng);
                break;
            }
            case "woodcutter_hut":
            {
                var r = new Roof(0, 0.4f, 3.0f, 2.16f, 1.2f, 2.46f);
                WoodShed(root, 1.5f, 0.46f, -0.35f, 1.4f, 1.5f, 1.05f, tones, rng);
                Vane(root, new Vector3(-1.35f, r.Ridge, r.Z));
                if (!third) break;
                foreach (float x in new[] { -1.08f, 1.08f }) Dormer(root, r, x, 0.52f, tones, rng);
                WoodShed(root, -1.5f, -0.46f, -0.35f, 1.4f, 1.5f, 1.05f, tones, rng);
                break;
            }
            case "hunter":
            {
                var r = new Roof(0, 0.22f, 1.5f, 1.30f, 1.0f, 1.41f);
                Chimney(root, new Vector3(0.45f, r.Y(0.5f) - 0.2f, 0.5f), 0.24f, 0.95f, Masonry, rng);
                Dormer(root, r, 0, 0.42f, tones, rng);
                if (!third) break;
                // Antlers over the dormer, a vane, a lamp by the door.
                Vane(root, new Vector3(-0.55f, r.Ridge, r.Z), 0.7f);
                var head = new Vector3(0, r.Base + 0.72f, r.FrontZ(r.Base + 0.2f) - 0.08f);
                Ball(root, 0.065f, WoodLight, head, null, 7);
                foreach (float s in new[] { -1f, 1f })
                {
                    Beam(root, head, head + new Vector3(s * 0.2f, 0.16f, -0.04f), 0.035f, Cream);
                    Beam(root, head + new Vector3(s * 0.12f, 0.09f, -0.02f), head + new Vector3(s * 0.1f, 0.24f, -0.03f), 0.03f, Cream);
                    Beam(root, head + new Vector3(s * 0.2f, 0.16f, -0.04f), head + new Vector3(s * 0.19f, 0.3f, -0.05f), 0.03f, Cream);
                }
                Crest(root, r);
                break;
            }
            case "forester":
            {
                var r = new Roof(0, 0.3f, 1.45f, 1.42f, 0.95f, 1.36f);
                Dormer(root, r, 0.05f, 0.46f, tones, rng);
                if (!third) break;
                Dormer(root, r, 0, 0.46f, tones, rng, true);
                Vane(root, new Vector3(-0.5f, r.Ridge, r.Z), 0.7f);
                Crest(root, r);
                break;
            }
            case "gatherer":
            {
                // A lantern turret on the tip of the round roof; level III hangs a garland of fruit under it.
                Cyl(root, 0.17f, 0.2f, 0.3f, WoodDark, new Vector3(0, 2.0f, 0.25f), null, 8);
                Cyl(root, 0.13f, 0.13f, 0.24f, LampGlass, new Vector3(0, 2.2f, 0.25f), null, 8);
                Spire(root, new Vector3(0, 2.3f, 0.25f), 0.26f, 0.02f, 0.3f, 3, 8, tones);
                Ball(root, 0.045f, Brass, new Vector3(0, 2.62f, 0.25f), null, 7);
                if (!third) break;
                for (int i = 0; i < 14; i++)
                {
                    float a = Mathf.Tau * i / 14;
                    Ball(root, 0.055f, i % 3 == 0 ? Red : i % 3 == 1 ? Gold : LeafLight, new Vector3(Mathf.Cos(a) * 0.33f, 1.88f, 0.25f + Mathf.Sin(a) * 0.33f), null, 7);
                }
                break;
            }
            case "fisher":
            {
                var r = new Roof(0, 0.28f, 1.40f, 1.32f, 0.78f, 1.31f);
                Chimney(root, new Vector3(-0.42f, r.Y(0.55f) - 0.2f, 0.55f), 0.22f, 0.75f, Masonry, rng);
                Dormer(root, r, 0.05f, 0.42f, tones, rng);
                if (!third) break;
                Cupola(root, new Vector3(0.38f, r.Ridge, r.Z), 0.62f, tones, Cream, LampGlass); // a light for the boats
                Crest(root, r with { X = -0.2f, W = 0.7f });
                break;
            }
            case "harbour":
            {
                var r = new Roof(0, 0.8f, 5.50f, 2.65f, 1.42f, 3.16f);
                foreach (float x in new[] { -1.52f, 0.63f }) Dormer(root, r, x, 0.72f, tones, rng);
                if (!third) break;
                Cupola(root, new Vector3(-0.45f, r.Ridge, r.Z), 1.5f, tones, Cream, LampGlass); // harbour light
                Chimney(root, new Vector3(-2.2f, r.Y(1.5f) - 0.2f, 1.5f), 0.42f, 1.4f, Bricks, rng);
                break;
            }
            case "coop":
            {
                var r = new Roof(0, 0.85f, 2.45f, 1.15f, 0.58f, 1.21f);
                Cupola(root, new Vector3(0.3f, r.Ridge, r.Z), 0.5f, tones, Cream);
                if (!third) break;
                Cupola(root, new Vector3(-0.7f, r.Ridge, r.Z), 0.5f, tones, Cream);
                Dormer(root, r, 0, 0.36f, tones, rng);
                break;
            }
            case "well":
            {
                // A hand pump beside the shaft.
                var at = new Vector3(0.78f, 0, -0.74f);
                Cyl(root, 0.16f, 0.18f, 0.1f, StoneLight, at + new Vector3(0, 0.05f, 0), null, 10);
                Cyl(root, 0.065f, 0.08f, 0.68f, BoilerGreen, at + new Vector3(0, 0.4f, 0), null, 10);
                Ball(root, 0.09f, Brass, at + new Vector3(0, 0.77f, 0), null, 8);
                Beam(root, at + new Vector3(0, 0.58f, 0), at + new Vector3(-0.05f, 0.5f, -0.24f), 0.055f, Brass);
                Beam(root, at + new Vector3(0, 0.78f, 0.02f), at + new Vector3(0.12f, 0.5f, 0.24f), 0.035f, Iron);
                var r = new Roof(0, 0, 1.50f, 1.88f, 0.42f, 1.08f);
                Crest(root, r);
                if (!third) break;
                // A stone basin that is always full, and a bell under a vane.
                Box(root, 0.36f, 0.3f, 0.56f, StoneLight, new Vector3(-1.02f, 0.15f, -0.42f));
                Box(root, 0.26f, 0.03f, 0.46f, Water, new Vector3(-1.02f, 0.305f, -0.42f));
                Cupola(root, new Vector3(0, r.Ridge, 0), 0.52f, tones);
                break;
            }
            case "watchtower":
            {
                foreach (int s in new[] { 0, 2 })
                foreach (float x in new[] { -1f, 1f })
                    if (s == 2 || x > 0) WallBanner(Face(root, s, 2.06f, 2.1f, 0), x * 0.55f, 3.95f, 0.36f, 0.8f, Red);
                // A guard room of stone between the legs.
                StoneBody(root, 1.16f, 1.5f, 1.16f, 0f, Masonry, rng, 0, 0, 0.22f);
                Box(root, 1.3f, 0.1f, 1.3f, WoodDark, new Vector3(0, 1.53f, 0));
                foreach (int s in new[] { 1, 3 }) Slit(Face(root, s, 1.16f, 1.16f, 0), 0, 0.85f, 0.4f);
                if (!third) break;
                // Iron-bound corners at the platform and lanterns at its rim.
                foreach (float x in new[] { -1f, 1f })
                foreach (float z in new[] { -1f, 1f }) Box(root, 0.16f, 0.9f, 0.16f, Iron, new Vector3(x * 1.0f, 3.9f, z * 1.02f));
                foreach (float x in new[] { -1f, 1f }) Lantern(root, new Vector3(x * 1.06f, 4.45f, -1.08f), 1.3f);
                break;
            }
            case "stone_tower":
            {
                foreach (int s in new[] { 1, 2, 3 }) WallBanner(Face(root, s, 1.66f, 1.66f, 0), 0, 4.1f, 0.5f, 1.2f, ClanGreen);
                foreach (float x in new[] { -1f, 1f }) // buttresses at the foot
                foreach (float z in new[] { -1f, 1f })
                {
                    Box(root, 0.3f, 1.5f, 0.3f, StoneLight, new Vector3(x * 0.82f, 0.75f, z * 0.82f));
                    Box(root, 0.2f, 0.4f, 0.2f, Stone, new Vector3(x * 0.8f, 1.65f, z * 0.8f));
                }
                if (!third) break;
                // A slate roof on four posts keeps the archers dry.
                foreach (float x in new[] { -1f, 1f })
                foreach (float z in new[] { -1f, 1f }) Box(root, 0.13f, 1.8f, 0.13f, WoodDark, new Vector3(x * 0.7f, 6.3f, z * 0.7f));
                Box(root, 1.7f, 0.1f, 1.7f, WoodDark, new Vector3(0, 7.16f, 0));
                Spire(root, new Vector3(0, 7.2f, 0), 1.45f, 0.04f, 1.3f, 5, 4, Slate);
                Ball(root, 0.09f, Brass, new Vector3(0, 8.55f, 0), null, 8);
                break;
            }
            case "toolmaker":
            {
                Cupola(root, new Vector3(0.45f, 2.5f, 0.05f), 0.55f, tones);
                if (!third) break;
                Chimney(root, new Vector3(-0.1f, 2.4f, 0.6f), 0.24f, 0.75f, Bricks, rng);
                Vane(root, new Vector3(-0.6f, 2.2f, -0.3f), 0.6f);
                break;
            }
            case "weapon_smith":
            {
                var r = new Roof(0, 0, 2.80f, 1.47f, 0.67f, 2.96f);
                foreach (float x in new[] { -1.0f, 1.0f }) Dormer(root, r, x, 0.5f, tones, rng);
                if (!third) break;
                Chimney(root, new Vector3(-0.62f, r.Y(0.7f) - 0.15f, 0.7f), 0.4f, 1.15f, Bricks, rng);
                Crest(root, r);
                break;
            }
            case "smelter":
            {
                var r = new Roof(-0.83f, 0.11f, 2.90f, 2.38f, 1.24f, 4.50f);
                foreach (float x in new[] { -1.55f, -0.15f }) Dormer(root, r, x, 0.72f, tones, rng);
                if (!third) break;
                Chimney(root, new Vector3(-1.5f, r.Y(1.2f) - 0.25f, 1.2f), 0.62f, 2.1f, Bricks, rng);
                Crest(root, r);
                // A copper pipe takes the hot air from the shaft back into the hall.
                PipeRun(root, 0.09f, Copper, new[] { new Vector3(1.3f, 3.9f, 1.0f), new Vector3(0.3f, 3.9f, 1.0f), new Vector3(0.3f, r.Y(1.0f) - 0.1f, 1.0f) });
                break;
            }
            case "charcoal_kiln":
            {
                // Small piles beside the big one, each with its own vent.
                foreach (float x in third ? new[] { -1.52f, 1.52f } : new[] { -1.52f })
                {
                    var at = new Vector3(x, 0, 1.5f);
                    Ball(root, 0.48f, Moss[1], at + new Vector3(0, 0.12f, 0), new Vector3(1, 1.5f, 1), 12);
                    for (int i = 0; i < 9; i++) Ball(root, 0.1f, Pick(rng, Masonry), at + new Vector3(Mathf.Cos(i * 0.7f) * 0.46f, 0.05f, Mathf.Sin(i * 0.7f) * 0.46f), null, 6);
                    Cyl(root, 0.12f, 0.15f, 0.22f, Stone, at + new Vector3(0, 0.86f, 0), null, 8);
                    Cyl(root, 0.08f, 0.08f, 0.03f, Dark, at + new Vector3(0, 0.98f, 0), null, 8);
                }
                Cyl(root, 0.24f, 0.3f, 0.55f, Stone, new Vector3(0, 2.85f, 0.3f), null, 10);
                Cyl(root, 0.32f, 0.32f, 0.08f, StoneLight, new Vector3(0, 3.14f, 0.3f), null, 10);
                Cyl(root, 0.2f, 0.2f, 0.03f, Dark, new Vector3(0, 3.19f, 0.3f), null, 10);
                if (!third) break;
                foreach (float a in new[] { 0f, 90f, 180f, 270f }) Beam(root, new Vector3(0, 3.1f, 0.3f) + Turn(a, 0.24f), new Vector3(0, 3.52f, 0.3f) + Turn(a, 0.24f), 0.045f, Iron);
                Spire(root, new Vector3(0, 3.5f, 0.3f), 0.46f, 0.03f, 0.3f, 3, 8, CopperTiles);
                break;
            }
            case "mechanics_workshop":
            {
                foreach (int s in new[] { 1, 3 }) CogSign(Face(root, s, 3.42f, 2.2f, 0, 0, 0.65f), s == 1 ? 0.45f : -0.45f, 1.7f, 0.36f, s == 1 ? Brass : Copper);
                if (third) foreach (int s in new[] { 1, 3 }) CogSign(Face(root, s, 3.42f, 2.2f, 0, 0, 0.65f), s == 1 ? 0.98f : -0.98f, 1.42f, 0.22f, s == 1 ? Copper : Brass, -0.09f);
                Cupola(root, new Vector3(0, 3.45f, 0.1f), 0.62f, CopperTiles, Cream, third ? LampGlass : null);
                if (third) Coil(root, new Vector3(0, 3.4f, 1.15f), 0.85f, LampGlass);
                break;
            }
            case "blast_furnace":
            {
                // Hot-blast stoves in the back corner.
                foreach (var (x, h) in third ? new[] { (-0.32f, 2.5f), (-1.02f, 2.1f) } : new[] { (-0.32f, 2.5f) })
                {
                    Cyl(root, 0.27f, 0.27f, h, BoilerGreen, new Vector3(x, h / 2, 1.62f), null, 14);
                    Ball(root, 0.27f, Brass, new Vector3(x, h, 1.62f), new Vector3(1, 0.7f, 1), 14);
                    foreach (float at in new[] { 0.12f, 0.5f, 0.88f }) Cyl(root, 0.29f, 0.29f, 0.07f, Brass, new Vector3(x, h * at, 1.62f), null, 14);
                }
                PipeRun(root, 0.07f, Copper, new[] { new Vector3(-0.32f, 2.2f, 1.62f), new Vector3(-0.32f, 2.2f, 1.1f), new Vector3(0.6f, 2.2f, 1.1f), new Vector3(0.75f, 2.2f, 0.8f) });
                break;
            }
            case "brickworks":
            {
                var r = new Roof(-1.16f, 0.12f, 2.34f, 2.25f, 0.83f, 3.56f);
                Dormer(root, r, -1.16f, 0.66f, tones, rng);
                for (int i = 0; i < (third ? 3 : 2); i++) // pallets of finished bricks
                {
                    var at = new Vector3(0.45f + i * 0.62f, 0.12f, 1.72f);
                    Box(root, 0.52f, 0.07f, 0.4f, Wood, at + new Vector3(0, 0.02f, 0));
                    for (int k = 0; k < 4; k++) Box(root, 0.48f - k % 2 * 0.03f, 0.12f, 0.36f, Bricks[(i + k) % Bricks.Length], at + new Vector3(0, 0.12f + k * 0.125f, 0));
                }
                if (!third) break;
                Cupola(root, new Vector3(-1.16f, r.Ridge, r.Z), 0.8f, tones);
                break;
            }
            case "weaving_mill":
            {
                var r = new Roof(0, 0.01f, 3.50f, 2.23f, 1.17f, 3.94f);
                foreach (float x in new[] { -0.95f, 0.95f }) Dormer(root, r, x, 0.72f, tones, rng);
                if (!third) break;
                Cupola(root, new Vector3(0, r.Ridge, r.Z), 0.85f, tones);
                Crest(root, r with { X = -1.2f, W = 0.9f, Z = r.Z + 0.1f });
                var cloths = new[] { Red, Gold, C(0.30f, 0.45f, 0.70f) };
                foreach (int s in new[] { 1, 3 })
                    for (int i = 0; i < 3; i++) WallBanner(Face(root, s, 3.44f, 3.4f, 0), -1.1f + i * 1.1f, 2.06f, 0.34f, 0.5f, cloths[i]);
                break;
            }
            case "steam_engine":
            {
                // A second steam dome and a gauge; level III bands the stack in brass and adds a feed tank.
                Cyl(root, 0.14f, 0.15f, 0.42f, Brass, new Vector3(-0.35f, 1.55f, 0.18f), null, 12);
                Ball(root, 0.14f, Brass, new Vector3(-0.35f, 1.76f, 0.18f), null, 12);
                Cyl(root, 0.2f, 0.2f, 0.8f, BoilerGreen, new Vector3(1.44f, 0.5f, -0.6f), null, 12);
                Ball(root, 0.2f, Brass, new Vector3(1.44f, 0.9f, -0.6f), new Vector3(1, 0.6f, 1), 12);
                foreach (float y in new[] { 0.25f, 0.75f }) Cyl(root, 0.215f, 0.215f, 0.05f, Brass, new Vector3(1.44f, y, -0.6f), null, 12);
                if (!third) break;
                // The firehouse gets a copper roof and a flue of its own.
                Spire(root, new Vector3(-1.08f, 1.62f, 0.1f), 0.86f, 0.12f, 0.42f, 3, 4, CopperTiles);
                Cyl(root, 0.1f, 0.12f, 1.0f, Iron, new Vector3(-1.08f, 2.3f, 0.1f), null, 10);
                foreach (float y in new[] { 2.1f, 2.76f }) Cyl(root, 0.15f, 0.15f, 0.07f, Brass, new Vector3(-1.08f, y, 0.1f), null, 10);
                break;
            }
            case "burner_generator":
            {
                foreach (float x in new[] { -0.3f, 0.3f }) Cyl(root, 0.05f, 0.05f, 0.34f, Copper, new Vector3(x, 0.17f, 0.4f), null, 8);
                Ball(root, 0.09f, Brass, new Vector3(0, 0.98f, 0.12f), null, 10);
                foreach (float x in new[] { -1f, 1f }) // feed pipes from the fire box over the boiler
                    PipeRun(root, 0.034f, Copper, new[] { new Vector3(x * 0.37f, 0.13f, -0.2f), new Vector3(x * 0.37f, 1.03f, -0.2f), new Vector3(x * 0.06f, 1.03f, -0.12f) });
                if (!third) break;
                foreach (float x in new[] { -1f, 1f }) // coils on the front corners
                {
                    Cyl(root, 0.03f, 0.05f, 0.72f, Iron, new Vector3(x * 0.38f, 0.49f, -0.38f), null, 8);
                    for (int i = 0; i < 4; i++) Ring(root, 0.03f, 0.085f - i * 0.008f, Copper, new Vector3(x * 0.38f, 0.42f + i * 0.1f, -0.38f), null, 12);
                    Ball(root, 0.06f, LampGlass, new Vector3(x * 0.38f, 0.9f, -0.38f), null, 8);
                }
                Spire(root, new Vector3(0, 1.5f, 0.24f), 0.17f, 0.02f, 0.14f, 2, 10, CopperTiles);
                Cyl(root, 0.03f, 0.03f, 0.12f, Iron, new Vector3(0, 1.45f, 0.24f), null, 6);
                Cyl(root, 0.02f, 0.04f, 0.4f, Iron, new Vector3(0, 1.1f, 0.3f), null, 6);
                for (int i = 0; i < 3; i++) Ring(root, 0.03f, 0.1f - i * 0.015f, Copper, new Vector3(0, 1.05f + i * 0.09f, 0.3f), null, 12);
                Ball(root, 0.065f, LampGlass, new Vector3(0, 1.34f, 0.3f), null, 8);
                break;
            }
            case "portal":
            {
                foreach (float x in new[] { -1f, 1f })
                foreach (float z in new[] { -1f, 1f })
                {
                    Shard(root, new Vector3(x * 2.72f, 0.3f, z * 1.2f), 1.3f, 0.15f, x * -7);
                    Shard(root, new Vector3(x * 2.5f, 0.3f, z * 1.3f), 0.8f, 0.1f, x * 12);
                }
                if (!third) break;
                foreach (float x in new[] { -1f, 1f }) Box(root, 1.12f, 0.14f, 1.36f, Brass, new Vector3(x * 2.38f, 2.45f, 0));
                Box(root, 0.7f, 0.12f, 0.98f, Brass, new Vector3(0, 5.54f, 0));
                Shard(root, new Vector3(0, 5.6f, 0), 1.2f, 0.2f);
                foreach (float x in new[] { -0.24f, 0.24f }) Shard(root, new Vector3(x, 5.6f, 0), 0.7f, 0.11f, x * -70);
                break;
            }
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
            case "greenhouse":
            {
                foreach (float z in third ? new[] { -1.3f, 0.1f, 1.5f } : new[] { 0.1f }) Cupola(root, new Vector3(0, 3.92f, z), 0.85f, CopperTiles, Brass, LampGlass);
                if (!third) break;
                foreach (float x in new[] { -2.35f, 2.35f }) // beds of flowers along the glass
                    for (int i = 0; i < 6; i++) Plant(root, new Vector3(x + Mathf.Sign(x) * 0.33f, 0.02f, -1.8f + i * 0.8f), 0.16f, i % 2 == 0 ? Red : Gold, rng);
                break;
            }
        }
    }

    static Vector3 Turn(float degrees, float r) => new(Mathf.Cos(Mathf.DegToRad(degrees)) * r, 0, Mathf.Sin(Mathf.DegToRad(degrees)) * r);

    /// <summary>A wall face at distance <paramref name="r"/> of a turned group (round towers).</summary>
    static Node3D AddFace(this Node3D turned, float r) => Group(turned, new Vector3(0, 0, -r));
}
