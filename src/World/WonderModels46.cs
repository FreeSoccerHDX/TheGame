using System.Linq;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

// 0.46 (package G) the wonder "Weltenuhr" (building.wonder, 8×8, 15 m, 0.52.1: 18 m), one look per finished section:
//   1 Fundament        round stone steps on a square base, a brass dial with twelve marks, four corner posts
//   2 Räderwerk        boiler with brass bands under a stone floor, big gears on three sides, pipes
//   3 Uhrturm          square tower with a clock on every side, brass posts, balcony and copper cap; turrets on the corners
//   4 Himmelsringe     three brass rings around a dark globe, held by four claws
//   5 Leuchtender Kern the globe glows, inner rings turn with their planets, a star on top, the corner turrets become high pylons with glow coils
// Origin at the footprint centre on the ground, front towards −Z. Parts overlap or stay at least 1 cm apart (zfight).
// The gears, hands and rings turn (WonderMotion); everything else is one baked mesh per surface look (StaticBatch).
public static class WonderModels
{
    /// <summary>Height of the model after each section (scaffold, effects).</summary>
    static readonly float[] Tops = { 2.0f, 5.6f, 9.6f, 14.8f, 18.4f };
    public const float CoreHeight = 12.3f;

    static StandardMaterial3D _stone, _stoneLight, _brick, _iron, _boiler, _brass, _copper, _dial, _dark, _glow, _warm, _wood;

    static StandardMaterial3D Mat(ref StandardMaterial3D slot, Color c, float rough = 0.85f, float metal = 0f) =>
        slot ??= new StandardMaterial3D { AlbedoColor = c, Roughness = rough, Metallic = metal };

    static StandardMaterial3D Stone => Mat(ref _stone, new Color(0.50f, 0.49f, 0.46f));
    static StandardMaterial3D StoneLight => Mat(ref _stoneLight, new Color(0.64f, 0.61f, 0.55f));
    static StandardMaterial3D Brick => Mat(ref _brick, new Color(0.52f, 0.27f, 0.20f));
    static StandardMaterial3D Iron => Mat(ref _iron, new Color(0.22f, 0.22f, 0.25f), 0.5f, 0.6f);
    static StandardMaterial3D Boiler => Mat(ref _boiler, new Color(0.18f, 0.32f, 0.30f), 0.45f, 0.5f);
    static StandardMaterial3D Brass => Mat(ref _brass, new Color(0.82f, 0.64f, 0.28f), 0.35f, 0.8f);
    static StandardMaterial3D Copper => Mat(ref _copper, new Color(0.66f, 0.38f, 0.24f), 0.45f, 0.7f);
    static StandardMaterial3D Dial => Mat(ref _dial, new Color(0.93f, 0.89f, 0.76f), 0.7f);
    static StandardMaterial3D Dark => Mat(ref _dark, new Color(0.13f, 0.17f, 0.21f), 0.3f, 0.4f);
    static StandardMaterial3D Wood => Mat(ref _wood, new Color(0.70f, 0.55f, 0.33f), 0.9f);
    static StandardMaterial3D Glow => _glow ??= new StandardMaterial3D
    {
        AlbedoColor = new Color(0.55f, 0.95f, 1f), EmissionEnabled = true, Emission = new Color(0.30f, 0.85f, 1f), EmissionEnergyMultiplier = 2.4f,
    };
    static StandardMaterial3D Warm => _warm ??= new StandardMaterial3D
    {
        AlbedoColor = new Color(1f, 0.82f, 0.45f), EmissionEnabled = true, Emission = new Color(1f, 0.66f, 0.25f), EmissionEnergyMultiplier = 1.6f,
    };

    /// <summary>Model of the wonder with <paramref name="tier"/> + 1 finished sections, or null for another id.</summary>
    public static Node3D Create(string id, BuildingDef def, int tier)
    {
        if (id is not (WonderRules.Wonder or "wonder")) return null;
        var root = new Node3D();
        root.SetMeta("wonderTier", tier);
        Foundation(root, tier);
        if (tier < 1) return root;
        var motion = new WonderMotion { Name = "Motion", Speed = tier >= 4 ? 1f : 0.45f };
        root.AddChild(motion);
        Works(root, motion);
        if (tier >= 2) Tower(root, motion);
        if (tier >= 3) Rings(root, tier >= 4);
        if (tier >= 4) Core(root, motion);
        for (int i = 0; i < motion.Parts.Count; i++)
        {
            motion.Parts[i].Node.Name = $"Turn{i}"; // named: the bake of the whole model leaves it alone
            StaticBatch.Bake(motion.Parts[i].Node);
        }
        return root;
    }

    /// <summary>The scaffold around the section being built (UpgradeDecor).</summary>
    public static Node3D Scaffold(BuildingDef def, int tier)
    {
        var root = new Node3D();
        float h = Tops[Mathf.Clamp(tier + 1, 0, Tops.Length - 1)] * 0.94f, x = def.SizeX / 2f + 0.15f, z = def.SizeZ / 2f + 0.15f;
        int levels = Mathf.Max(2, Mathf.RoundToInt(h / 2.2f));
        foreach (float px in new[] { -x, 0, x })
        foreach (float pz in new[] { -z, 0, z })
            if (px != 0 || pz != 0) Box(root, new Vector3(0.10f, h, 0.10f), Wood, new Vector3(px, h / 2, pz));
        for (int i = 1; i <= levels; i++)
        {
            float y = h * i / levels - 0.12f;
            foreach (float s in new[] { -1f, 1f })
            {
                Box(root, new Vector3(2 * x + 0.22f, 0.07f, 0.07f), Wood, new Vector3(0, y, s * z));
                Box(root, new Vector3(0.07f, 0.07f, 2 * z + 0.22f), Wood, new Vector3(s * x, y + 0.03f, 0));
                // Boards to walk on and a brace per bay, alternating.
                Box(root, new Vector3(2 * x - 0.2f, 0.05f, 0.42f), Wood, new Vector3(0, y + 0.07f, s * (z - 0.22f)));
                float bay = h / levels;
                Box(root, new Vector3(0.05f, Mathf.Sqrt(x * x + bay * bay) * 0.96f, 0.05f), Wood, new Vector3(s * x / 2, y - bay / 2, -z - 0.03f), new Vector3(0, 0, (i % 2 == 0 ? 1 : -1) * Mathf.RadToDeg(Mathf.Atan2(x, bay))));
            }
        }
        return root;
    }

    // ---------------------------------------------------------------- parts

    static MeshInstance3D Add(Node3D parent, Mesh mesh, Material mat, Vector3 pos, Vector3? rotDeg = null)
    {
        var mi = new MeshInstance3D { Mesh = mesh, MaterialOverride = mat, Position = pos };
        if (rotDeg is { } r) mi.RotationDegrees = r;
        parent.AddChild(mi);
        return mi;
    }

    static MeshInstance3D Box(Node3D parent, Vector3 size, Material mat, Vector3 pos, Vector3? rotDeg = null) => Add(parent, new BoxMesh { Size = size }, mat, pos, rotDeg);

    static MeshInstance3D Cyl(Node3D parent, float bottom, float top, float height, Material mat, Vector3 pos, Vector3? rotDeg = null, int sides = 16) =>
        Add(parent, new CylinderMesh { TopRadius = top, BottomRadius = bottom, Height = height, RadialSegments = sides, Rings = 1 }, mat, pos, rotDeg);

    static MeshInstance3D Ring(Node3D parent, float inner, float outer, Material mat, Vector3 pos, Vector3? rotDeg = null, int rings = 40) =>
        Add(parent, new TorusMesh { InnerRadius = inner, OuterRadius = outer, Rings = rings, RingSegments = 8 }, mat, pos, rotDeg);

    static MeshInstance3D Ball(Node3D parent, float radius, Material mat, Vector3 pos, int sides = 16) =>
        Add(parent, new SphereMesh { Radius = radius, Height = radius * 2, RadialSegments = sides, Rings = sides / 2 }, mat, pos);

    static void Beam(Node3D parent, Vector3 a, Vector3 b, float radius, Material mat)
    {
        var mi = Cyl(parent, radius, radius, (b - a).Length(), mat, (a + b) / 2, null, 10);
        mi.Quaternion = new Quaternion(Vector3.Up, (b - a).Normalized());
    }

    /// <summary>A brass gear around its Z axis.</summary>
    static Node3D Gear(Node3D parent, float r, float thick, int teeth, Material mat, Vector3 pos, float yaw)
    {
        var holder = new Node3D { Position = pos, RotationDegrees = new Vector3(0, yaw, 0) };
        parent.AddChild(holder);
        var g = new Node3D();
        holder.AddChild(g);
        Ring(g, r * 0.74f, r, mat, Vector3.Zero, new Vector3(90, 0, 0), 28);
        Cyl(g, r * 0.24f, r * 0.24f, thick * 1.7f, Copper, Vector3.Zero, new Vector3(90, 0, 0));
        for (int i = 0; i < 3; i++) Box(g, new Vector3(r * 1.72f, r * 0.13f, thick * (0.62f - 0.12f * i)), mat, Vector3.Zero, new Vector3(0, 0, 60 * i));
        for (int i = 0; i < teeth; i++)
        {
            float a = Mathf.Tau * i / teeth;
            Box(g, new Vector3(r * 0.22f, r * Mathf.Pi / teeth, thick), mat, new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0) * (r * 1.03f), new Vector3(0, 0, Mathf.RadToDeg(a)));
        }
        return g;
    }

    static void Foundation(Node3D root, int tier)
    {
        Box(root, new Vector3(7.84f, 0.40f, 7.84f), Stone, new Vector3(0, 0.20f, 0));
        Cyl(root, 3.64f, 3.58f, 0.50f, StoneLight, new Vector3(0, 0.50f, 0), null, 32);
        Cyl(root, 3.24f, 3.18f, 0.50f, Stone, new Vector3(0, 0.85f, 0), null, 32);
        // The dial: a brass ring let into the top with twelve marks.
        Ring(root, 2.62f, 2.80f, Brass, new Vector3(0, 1.10f, 0));
        for (int i = 0; i < 12; i++)
        {
            float a = Mathf.Tau * i / 12;
            Box(root, new Vector3(i % 3 == 0 ? 0.26f : 0.16f, 0.12f, i % 3 == 0 ? 0.16f : 0.09f), i % 3 == 0 ? Copper : Brass, new Vector3(Mathf.Cos(a) * 2.98f, 1.11f, Mathf.Sin(a) * 2.98f), new Vector3(0, -Mathf.RadToDeg(a), 0));
        }
        // Steps at the front.
        Box(root, new Vector3(2.2f, 0.28f, 0.62f), StoneLight, new Vector3(0, 0.45f, -3.56f));
        Box(root, new Vector3(1.8f, 0.32f, 0.70f), Stone, new Vector3(0, 0.69f, -3.36f));
        foreach (float x in new[] { -3.28f, 3.28f })
        foreach (float z in new[] { -3.28f, 3.28f })
        {
            Box(root, new Vector3(0.92f, 1.10f, 0.92f), Brick, new Vector3(x, 0.83f, z));
            Box(root, new Vector3(1.08f, 0.16f, 1.08f), StoneLight, new Vector3(x, 1.42f, z));
            Cyl(root, 0.26f, 0.20f, 0.16f, Brass, new Vector3(x, 1.55f, z));
            if (tier < 2) Ball(root, 0.22f, Brass, new Vector3(x, 1.78f, z));
            else CornerTower(root, x, z, tier >= 4);
        }
    }

    /// <summary>0.52.1: the corner posts grow with the wonder: turrets beside the clock tower, in the end pylons with glow coils as high as its balcony.</summary>
    static void CornerTower(Node3D root, float x, float z, bool lit)
    {
        var turn = new Vector3(0, 45, 0);
        float top = lit ? 7.6f : 4.4f;
        Cyl(root, 0.54f, 0.44f, top - 1.45f, StoneLight, new Vector3(x, (top + 1.45f) / 2, z), turn, 4);
        Cyl(root, 0.62f, 0.60f, 0.24f, Brick, new Vector3(x, 1.75f, z), turn, 4);
        if (lit) Cyl(root, 0.58f, 0.57f, 0.16f, Brass, new Vector3(x, 4.4f, z), turn, 4);
        Cyl(root, 0.52f, 0.70f, 0.24f, Brass, new Vector3(x, top + 0.06f, z), turn, 4);
        if (!lit)
        {
            Cyl(root, 0.66f, 0.06f, 0.95f, Copper, new Vector3(x, top + 0.64f, z), turn, 4);
            Ball(root, 0.13f, Brass, new Vector3(x, top + 1.15f, z), 12);
            return;
        }
        Cyl(root, 0.13f, 0.11f, 1.9f, Iron, new Vector3(x, top + 1.1f, z), null, 10);
        for (int i = 0; i < 4; i++) Ring(root, 0.09f, 0.42f - 0.03f * i, Glow, new Vector3(x, top + 0.55f + i * 0.34f, z), null, 12);
        Ball(root, 0.36f, Glow, new Vector3(x, top + 2.2f, z), 14);
        // A brace over to the balcony of the clock tower.
        float s = Mathf.Sign(x), t = Mathf.Sign(z);
        var knee = new Vector3(s * 2.5f, 8.35f, t * 2.5f);
        Beam(root, new Vector3(x - s * 0.2f, 7.3f, z - t * 0.2f), knee, 0.13f, Copper);
        Beam(root, knee, new Vector3(s * 1.5f, 8.70f, t * 1.5f), 0.13f, Copper);
        Ball(root, 0.2f, Brass, knee, 12);
    }

    static void Works(Node3D root, WonderMotion motion)
    {
        Cyl(root, 1.80f, 1.74f, 1.10f, Brick, new Vector3(0, 1.55f, 0), null, 24);
        Cyl(root, 1.46f, 1.46f, 2.10f, Boiler, new Vector3(0, 3.02f, 0), null, 24);
        foreach (float y in new[] { 2.24f, 3.02f, 3.78f }) Cyl(root, 1.51f, 1.51f, 0.12f, Brass, new Vector3(0, y, 0), null, 24);
        Cyl(root, 2.34f, 2.40f, 0.34f, Stone, new Vector3(0, 4.12f, 0), null, 32);
        Ring(root, 2.30f, 2.50f, Brass, new Vector3(0, 4.12f, 0));
        foreach (float a in new[] { 45f, 135f, 225f, 315f })
        {
            var p = new Vector3(Mathf.Cos(Mathf.DegToRad(a)), 0, Mathf.Sin(Mathf.DegToRad(a))) * 2.06f;
            Cyl(root, 0.16f, 0.14f, 3.0f, StoneLight, p + Vector3.Up * 2.55f, null, 12);
            Cyl(root, 0.24f, 0.20f, 0.22f, Brass, p + Vector3.Up * 1.17f, null, 12);
            Cyl(root, 0.18f, 0.24f, 0.22f, Brass, p + Vector3.Up * 3.88f, null, 12);
        }
        // Three gears on their axles and a small one that meshes with the front one.
        foreach (var (dir, yaw, r) in new[] { (Vector3.Forward, 0f, 1.12f), (Vector3.Left, 90f, 1.00f), (Vector3.Right, 90f, 1.00f) })
        {
            var at = dir * 2.42f + Vector3.Up * 2.72f;
            Beam(root, dir * 1.30f + Vector3.Up * 2.72f, dir * 2.62f + Vector3.Up * 2.72f, 0.12f, Iron);
            motion.Parts.Add((Gear(root, r, 0.20f, 14, Brass, at, yaw), Vector3.Back, dir == Vector3.Forward ? 0.36f : 0.40f));
        }
        Beam(root, new Vector3(1.62f, 1.96f, -1.10f), new Vector3(1.62f, 1.96f, -2.60f), 0.08f, Iron);
        motion.Parts.Add((Gear(root, 0.58f, 0.18f, 7, Copper, new Vector3(1.62f, 1.96f, -2.42f), 0), Vector3.Back, -0.72f));
        // Pipes and a small chimney at the back.
        foreach (float x in new[] { -0.75f, 0.75f })
        {
            Cyl(root, 0.11f, 0.11f, 2.60f, Copper, new Vector3(x, 2.70f, 1.66f), null, 10);
            Cyl(root, 0.15f, 0.15f, 0.12f, Brass, new Vector3(x, 2.86f, 1.66f), null, 10);
        }
        Cyl(root, 0.19f, 0.15f, 4.40f, Iron, new Vector3(0, 3.28f, 2.06f), null, 12);
        Cyl(root, 0.20f, 0.20f, 0.14f, Brass, new Vector3(0, 5.44f, 2.06f), null, 12);
    }

    static void Tower(Node3D root, WonderMotion motion)
    {
        // Four-sided: the half width is the radius × 0.707.
        var turn = new Vector3(0, 45, 0);
        Cyl(root, 1.72f, 1.42f, 4.50f, StoneLight, new Vector3(0, 6.42f, 0), turn, 4);
        Cyl(root, 1.84f, 1.80f, 0.34f, Brick, new Vector3(0, 4.44f, 0), turn, 4);
        Cyl(root, 1.56f, 1.54f, 0.14f, Brass, new Vector3(0, 8.30f, 0), turn, 4);
        foreach (float x in new[] { -1.34f, 1.34f })
        foreach (float z in new[] { -1.34f, 1.34f })
        {
            Cyl(root, 0.10f, 0.10f, 4.50f, Brass, new Vector3(x, 6.46f, z), null, 10);
            Cyl(root, 0.18f, 0.16f, 0.18f, Iron, new Vector3(x, 4.36f, z), null, 10);
        }
        for (int i = 0; i < 4; i++)
        {
            float yaw = 90 * i;
            var dir = new Vector3(0, 0, -1).Rotated(Vector3.Up, Mathf.DegToRad(yaw));
            var lying = new Vector3(90, yaw, 0);
            var at = Vector3.Up * 6.75f;
            Cyl(root, 0.88f, 0.88f, 0.30f, Brass, at + dir * 1.14f, lying, 32);
            Cyl(root, 0.76f, 0.76f, 0.34f, Dial, at + dir * 1.15f, lying, 32);
            for (int k = 0; k < 12; k++)
            {
                var mark = new Node3D { Position = at + dir * 1.33f, RotationDegrees = new Vector3(0, yaw, 30 * k) };
                root.AddChild(mark);
                Box(mark, new Vector3(0.05f, k % 3 == 0 ? 0.16f : 0.08f, 0.03f), Iron, new Vector3(0, 0.64f, 0));
            }
            foreach (var (len, width, off, speed) in new[] { (0.36f, 0.09f, 1.355f, 0.05f), (0.56f, 0.06f, 1.395f, 0.60f) })
            {
                var holder = new Node3D { Position = at + dir * off, RotationDegrees = new Vector3(0, yaw, 0) };
                root.AddChild(holder);
                var hand = new Node3D { RotationDegrees = new Vector3(0, 0, len < 0.5f ? 60 : -50) };
                holder.AddChild(hand);
                Box(hand, new Vector3(width, len, 0.024f), Dark, new Vector3(0, len * 0.42f, 0));
                motion.Parts.Add((hand, Vector3.Back, speed));
            }
            Cyl(root, 0.07f, 0.07f, 0.12f, Copper, at + dir * 1.37f, lying, 12);
            // A lit window above the clock.
            Box(root, new Vector3(0.34f, 0.46f, 0.12f), Warm, Vector3.Up * 5.45f + dir * 1.10f, new Vector3(0, yaw, 0));
            Box(root, new Vector3(0.48f, 0.10f, 0.20f), Brick, Vector3.Up * 5.17f + dir * 1.12f, new Vector3(0, yaw, 0));
        }
        Box(root, new Vector3(3.30f, 0.26f, 3.30f), Stone, new Vector3(0, 8.72f, 0));
        foreach (float s in new[] { -1.50f, 1.50f })
        {
            Box(root, new Vector3(3.10f, 0.07f, 0.07f), Brass, new Vector3(0, 9.36f, s));
            Box(root, new Vector3(0.07f, 0.07f, 3.10f), Brass, new Vector3(s, 9.39f, 0));
            foreach (float t in new[] { -1.50f, -0.75f, 0f, 0.75f, 1.50f })
            {
                Cyl(root, 0.045f, 0.045f, 0.60f, Iron, new Vector3(t, 9.10f, s), null, 8);
                if (Mathf.Abs(t) < 1.4f) Cyl(root, 0.045f, 0.045f, 0.60f, Iron, new Vector3(s, 9.10f, t), null, 8);
            }
        }
        Cyl(root, 1.16f, 0.46f, 0.74f, Copper, new Vector3(0, 9.16f, 0), null, 24);
        Cyl(root, 0.50f, 0.50f, 0.12f, Brass, new Vector3(0, 9.52f, 0), null, 20);
    }

    static void Rings(Node3D root, bool lit)
    {
        var c = new Vector3(0, CoreHeight, 0);
        Cyl(root, 0.26f, 0.18f, 2.30f, Iron, new Vector3(0, 10.55f, 0), null, 12);
        Ring(root, 2.26f, 2.46f, Brass, c, new Vector3(90, 0, 0), 56);
        Ring(root, 2.06f, 2.24f, Brass, c, null, 56);
        Ring(root, 1.84f, 2.00f, Copper, c, new Vector3(0, 0, 23.5f), 56);
        foreach (float x in new[] { -1f, 1f })
        foreach (float z in new[] { -1f, 1f })
        {
            // A claw from each balcony corner to the lying ring, bent outwards.
            var knee = new Vector3(x * 1.86f, 10.55f, z * 1.86f);
            Beam(root, new Vector3(x * 1.36f, 8.80f, z * 1.36f), knee, 0.10f, Iron);
            Beam(root, knee, new Vector3(x * 1.53f, CoreHeight, z * 1.53f), 0.08f, Iron);
            Ball(root, 0.16f, Brass, knee, 12);
            Ball(root, 0.15f, Brass, new Vector3(x * 1.53f, CoreHeight, z * 1.53f), 12);
        }
        Cyl(root, 0.07f, 0.02f, 0.50f, Brass, new Vector3(0, CoreHeight + 2.56f, 0), null, 10);
        if (!lit) Ball(root, 0.74f, Dark, c, 24);
    }

    static void Core(Node3D root, WonderMotion motion)
    {
        var c = new Vector3(0, CoreHeight, 0);
        // 0.52.1: the star over the rings, the highest point of the settlement.
        Cyl(root, 0.15f, 0.07f, 2.1f, Brass, new Vector3(0, CoreHeight + 3.45f, 0), null, 12);
        Ball(root, 0.24f, Brass, new Vector3(0, CoreHeight + 2.5f, 0), 12);
        var star = new Vector3(0, CoreHeight + 4.85f, 0);
        Ball(root, 0.40f, Glow, star, 16);
        for (int i = 0; i < 8; i++)
        {
            var dir = new Vector3(Mathf.Sin(Mathf.Tau * i / 8), Mathf.Cos(Mathf.Tau * i / 8), 0);
            var ray = Cyl(root, 0.12f, 0.01f, i % 2 == 0 ? 0.95f : 0.6f, Brass, star + dir * (i % 2 == 0 ? 0.80f : 0.62f), null, 6);
            ray.RotationDegrees = new Vector3(0, 0, -45 * i);
        }
        Ball(root, 0.80f, Glow, c, 28);
        root.AddChild(new OmniLight3D { Name = "CoreLight", Position = c, LightColor = new Color(0.55f, 0.92f, 1f), LightEnergy = 2.6f, OmniRange = 24f, ShadowEnabled = false });
        foreach (var (r, axis, speed, planet) in new[] { (1.16f, new Vector3(0.3f, 1f, 0.1f), 0.7f, 0.15f), (1.44f, new Vector3(-0.5f, 1f, 0.4f), -0.45f, 0.19f), (1.68f, new Vector3(0.1f, 1f, -0.6f), 0.28f, 0.13f) })
        {
            var holder = new Node3D { Position = c, Quaternion = new Quaternion(Vector3.Up, axis.Normalized()) };
            root.AddChild(holder);
            var spin = new Node3D();
            holder.AddChild(spin);
            Ring(spin, r - 0.05f, r + 0.05f, planet > 0.16f ? Warm : Brass, Vector3.Zero, null, 44);
            Ball(spin, planet, planet > 0.16f ? Copper : Warm, new Vector3(r, 0, 0), 12);
            motion.Parts.Add((spin, Vector3.Up, speed));
        }
    }
}

/// <summary>Turns the gears, hands and rings of the wonder while it is in view.</summary>
public partial class WonderMotion : Node3D
{
    /// <summary>Node, its own axis, radians per second.</summary>
    public readonly System.Collections.Generic.List<(Node3D Node, Vector3 Axis, float Speed)> Parts = new();
    public float Speed { get; init; } = 1f;
    /// <summary>Faster for a moment (celebration).</summary>
    public float Boost { get; set; } = 1f;
    /// <summary>Radians turned by a part of speed 1 (tests).</summary>
    public float Angle { get; private set; }

    public override void _Process(double delta)
    {
        if (!IsVisibleInTree()) return;
        using var prof = Profiler.Scope("fields");
        float step = (float)delta * Speed * Boost;
        Angle += step;
        foreach (var (node, axis, speed) in Parts) node.RotateObjectLocal(axis, speed * step);
    }
}
