using System;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

// 0.46 models of the late dwellings (rules: src/Game/Housing45.cs), "Gnomen-Technik": brick and brass, copper steam
// pipes, gear wheels, glowing windows. One building, three looks by Building.Tier like the Hütte:
//   Mietshaus (8×6)  two floors under a mansard roof with a boiler at the side -> a third floor and a balcony -> a
//                    clock tower with a gear wheel and a water tank on the roof.
//   Wohnblock (8×8)  three floors of brick between brass pillars, roof terrace -> a set-back storey -> a second one and a
//                    copper dome with a glowing coil.
// Same conventions as VillageModels: origin at the footprint centre on the ground, front (door) towards −Z. Faces that
// look the same way keep at least a centimetre of distance (tour step "zfight").
public static partial class VillageModels
{
    static StandardMaterial3D _brick46, _brickDark46, _iron46, _brass46, _copper46, _glow46, _coil46, _dial46;

    static StandardMaterial3D Brick46 => Mat(ref _brick46, new Color(0.68f, 0.34f, 0.24f));
    static StandardMaterial3D BrickDark46 => Mat(ref _brickDark46, new Color(0.50f, 0.25f, 0.18f));
    static StandardMaterial3D Iron46 => Metal46(ref _iron46, new Color(0.27f, 0.28f, 0.31f), 0.5f, 0.3f);
    static StandardMaterial3D Brass46 => Metal46(ref _brass46, new Color(0.92f, 0.70f, 0.32f), 0.45f, 0.15f);
    static StandardMaterial3D Copper46 => Metal46(ref _copper46, new Color(0.80f, 0.46f, 0.28f), 0.45f, 0.2f);
    static StandardMaterial3D Glow46 => Light46(ref _glow46, new Color(1f, 0.80f, 0.42f), new Color(1f, 0.66f, 0.26f), 0.9f);
    static StandardMaterial3D Coil46 => Light46(ref _coil46, new Color(0.50f, 0.95f, 1f), new Color(0.30f, 0.85f, 1f), 2.2f);
    static StandardMaterial3D Dial46 => Light46(ref _dial46, new Color(0.98f, 0.94f, 0.80f), new Color(0.95f, 0.85f, 0.60f), 0.5f);

    static StandardMaterial3D Metal46(ref StandardMaterial3D slot, Color c, float rough, float metal) =>
        slot ??= new StandardMaterial3D { AlbedoColor = c, Roughness = rough, Metallic = metal };

    static StandardMaterial3D Light46(ref StandardMaterial3D slot, Color c, Color light, float energy) =>
        slot ??= new StandardMaterial3D { AlbedoColor = c, Roughness = 0.35f, EmissionEnabled = true, Emission = light, EmissionEnergyMultiplier = energy };

    static readonly float[] Sides46 = { -1f, 1f };

    // ---------------------------------------------------------------- parts

    /// <summary>A lit window with a brass frame; the pane stands on the wall, the frame sticks out of it.</summary>
    static void GlowWindow46(Node3D root, Vector3 at, float yaw, float w = 0.62f, float h = 0.95f)
    {
        var n = new Node3D { Position = at, RotationDegrees = new Vector3(0, yaw, 0) };
        Box(n, new Vector3(w, h, 0.05f), Glow46, Vector3.Zero);
        Box(n, new Vector3(w + 0.22f, 0.1f, 0.18f), Brass46, new Vector3(0, -h / 2 - 0.03f, 0));
        Box(n, new Vector3(w + 0.16f, 0.1f, 0.15f), Brass46, new Vector3(0, h / 2 + 0.03f, 0));
        foreach (float s in Sides46) Box(n, new Vector3(0.07f, h, 0.11f), Brass46, new Vector3(s * (w / 2 + 0.015f), 0, 0));
        Box(n, new Vector3(0.045f, h, 0.085f), Iron46, Vector3.Zero);
        Box(n, new Vector3(w, 0.045f, 0.075f), Iron46, new Vector3(0, h * 0.14f, 0));
        root.AddChild(n);
    }

    /// <summary>A vertical steam pipe with brass collars.</summary>
    static void Pipe46(Node3D root, float x, float z, float from, float to, float r = 0.09f)
    {
        Cyl(root, r, r, to - from, Copper46, new Vector3(x, (from + to) / 2, z), null, 10);
        int rings = Math.Max(2, (int)((to - from) / 1.9f) + 1);
        for (int i = 0; i < rings; i++)
            Cyl(root, r + 0.045f, r + 0.045f, 0.09f, Brass46, new Vector3(x, from + 0.15f + i * (to - from - 0.3f) / (rings - 1), z), null, 10);
    }

    /// <summary>A gear wheel facing the front (−Z): rim with teeth, dark inside, hub and spokes.</summary>
    static void Gear46(Node3D root, Vector3 at, float r, Material face, int teeth = 12)
    {
        var n = new Node3D { Position = at };
        Cyl(n, r, r, 0.12f, Brass46, Vector3.Zero, new Vector3(90, 0, 0), 24);
        for (int i = 0; i < teeth; i++)
        {
            float a = Mathf.Tau * i / teeth;
            Box(n, new Vector3(r * 0.26f, r * 0.26f, 0.09f), Brass46, new Vector3(Mathf.Sin(a) * r * 1.06f, Mathf.Cos(a) * r * 1.06f, 0), new Vector3(0, 0, -Mathf.RadToDeg(a)));
        }
        Cyl(n, r * 0.78f, r * 0.78f, 0.05f, face, new Vector3(0, 0, -0.06f), new Vector3(90, 0, 0), 24);
        Cyl(n, r * 0.16f, r * 0.16f, 0.1f, Brass46, new Vector3(0, 0, -0.1f), new Vector3(90, 0, 0), 12);
        root.AddChild(n);
    }

    /// <summary>A roof with four sloping sides and a flat top: w×d at the bottom, wTop×dTop at the top.</summary>
    static void Mansard46(Node3D root, float w, float d, float wTop, float dTop, float y, float rise, Material mat)
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        Vector3 P(float sx, float sz, bool top) => new(sx * (top ? wTop : w) / 2, top ? rise : 0f, sz * (top ? dTop : d) / 2);
        void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 e) // clockwise seen from outside
        {
            var normal = (c - a).Cross(b - a).Normalized();
            foreach (var v in new[] { a, b, c, a, c, e })
            {
                st.SetNormal(normal);
                st.SetUV(new Vector2(v.X + v.Z, -v.Y));
                st.AddVertex(v);
            }
        }
        Quad(P(1, -1, false), P(1, -1, true), P(-1, -1, true), P(-1, -1, false)); // front
        Quad(P(-1, 1, false), P(-1, 1, true), P(1, 1, true), P(1, 1, false)); // back
        Quad(P(1, 1, false), P(1, 1, true), P(1, -1, true), P(1, -1, false)); // right
        Quad(P(-1, -1, false), P(-1, -1, true), P(-1, 1, true), P(-1, 1, false)); // left
        Quad(P(-1, -1, true), P(1, -1, true), P(1, 1, true), P(-1, 1, true)); // top
        root.AddChild(new MeshInstance3D { Mesh = st.Commit(), MaterialOverride = mat, Position = new Vector3(0, y, 0) });
    }

    /// <summary>An iron railing around a rectangle (posts and two rails).</summary>
    static void Railing46(Node3D root, float w, float d, float y, float height, int postsX, int postsZ)
    {
        foreach (float s in Sides46)
        {
            for (int i = 0; i <= postsX; i++) Box(root, new Vector3(0.07f, height, 0.07f), Iron46, new Vector3(-w / 2 + i * w / postsX, y + height / 2, s * d / 2));
            for (int i = 1; i < postsZ; i++) Box(root, new Vector3(0.07f, height, 0.07f), Iron46, new Vector3(s * w / 2, y + height / 2, -d / 2 + i * d / postsZ));
            foreach (float h in new[] { 0.5f, 1f })
            {
                Box(root, new Vector3(w + 0.1f, 0.06f, 0.1f), Brass46, new Vector3(0, y + height * h, s * d / 2));
                Box(root, new Vector3(0.1f, 0.06f, d - 0.12f), Brass46, new Vector3(s * w / 2, y + height * h, 0));
            }
        }
    }

    /// <summary>The front door of the late dwellings: double door under a brass canopy, lamps on both sides.</summary>
    static void GrandDoor46(Node3D root, float y, float z)
    {
        Box(root, new Vector3(1.5f, 2.0f, 0.1f), Iron46, new Vector3(0, y + 1.0f, z));
        foreach (float s in Sides46)
        {
            Box(root, new Vector3(0.6f, 1.75f, 0.1f), WoodDark, new Vector3(s * 0.33f, y + 0.9f, z - 0.04f));
            Box(root, new Vector3(0.34f, 0.55f, 0.1f), Glow46, new Vector3(s * 0.33f, y + 1.3f, z - 0.06f));
            Box(root, new Vector3(0.06f, 0.3f, 0.08f), Brass46, new Vector3(s * 0.1f, y + 0.8f, z - 0.1f));
            Box(root, new Vector3(0.2f, 2.05f, 0.24f), Brass46, new Vector3(s * 0.84f, y + 1.02f, z - 0.03f));
            Cyl(root, 0.09f, 0.11f, 0.26f, Glow46, new Vector3(s * 1.14f, y + 1.72f, z - 0.16f), null, 8);
            Cyl(root, 0.02f, 0.14f, 0.12f, Brass46, new Vector3(s * 1.14f, y + 1.91f, z - 0.16f), null, 8);
            Box(root, new Vector3(0.05f, 0.05f, 0.2f), Iron46, new Vector3(s * 1.14f, y + 1.55f, z - 0.08f));
        }
        Box(root, new Vector3(2.1f, 0.12f, 0.62f), Copper46, new Vector3(0, y + 2.12f, z - 0.2f));
        Box(root, new Vector3(2.2f, 0.06f, 0.7f), Brass46, new Vector3(0, y + 2.2f, z - 0.2f));
    }

    /// <summary>A copper tank on iron legs with brass hoops (roof).</summary>
    static void Tank46(Node3D root, float x, float y, float z, float r, float h)
    {
        foreach (float sx in Sides46)
        foreach (float sz in Sides46)
            Box(root, new Vector3(0.09f, 0.5f, 0.09f), Iron46, new Vector3(x + sx * r * 0.6f, y + 0.25f, z + sz * r * 0.6f));
        Cyl(root, r, r, h, Copper46, new Vector3(x, y + 0.45f + h / 2, z), null, 14);
        foreach (float t in new[] { 0.15f, 0.85f }) Cyl(root, r + 0.03f, r + 0.03f, 0.08f, Brass46, new Vector3(x, y + 0.45f + h * t, z), null, 14);
        Cyl(root, 0.05f, r + 0.06f, 0.35f, Iron46, new Vector3(x, y + 0.45f + h + 0.17f, z), null, 14);
    }

    // ---------------------------------------------------------------- Mietshaus (8×6)

    static Node3D Tenement(int tier)
    {
        var root = new Node3D();
        const float w = 6.5f, d = 4.5f, baseY = 0.3f, floor = 2.15f;
        int floors = tier == 0 ? 2 : 3;
        float front = -d / 2, height = floors * floor, roofY = baseY + height;
        Box(root, new Vector3(7.1f, baseY, 5.1f), StoneDark, new Vector3(0, baseY / 2, 0));
        Box(root, new Vector3(2.0f, 0.15f, 0.4f), Stone, new Vector3(0, 0.075f, -2.7f));
        Box(root, new Vector3(w, height, d), Brick46, new Vector3(0, baseY + height / 2, 0));
        Box(root, new Vector3(w + 0.1f, 0.6f, d + 0.1f), BrickDark46, new Vector3(0, baseY + 0.3f, 0));
        foreach (float sx in Sides46)
        foreach (float sz in Sides46)
            Box(root, new Vector3(0.42f, height, 0.42f), BrickDark46, new Vector3(sx * (w / 2 - 0.12f), baseY + height / 2, sz * (d / 2 - 0.12f)));
        for (int i = 1; i <= floors; i++) // a band above every floor, the last one carries the roof
        {
            float y = baseY + i * floor - 0.09f;
            Box(root, new Vector3(w + 0.3f, i == floors ? 0.26f : 0.16f, d + 0.3f), i == floors ? Brass46 : Stone, new Vector3(0, y, 0));
        }
        GrandDoor46(root, baseY, front - 0.03f);
        for (int i = 0; i < floors; i++)
        {
            float y = baseY + i * floor + 1.2f;
            foreach (float x in new[] { -2.45f, -1.6f, 0f, 1.6f, 2.45f })
            {
                if (i == 0 && x == 0f) continue;
                if (tier >= 1 && i == 1 && x == 0f) GlowWindow46(root, new Vector3(x, y - 0.1f, front - 0.04f), 0f, 0.9f, 1.4f); // balcony door
                else if (i > 0 || Math.Abs(x) > 1.5f) GlowWindow46(root, new Vector3(x, y, front - 0.04f), 0f, i == 0 && Math.Abs(x) < 2f ? 0.5f : 0.62f);
                GlowWindow46(root, new Vector3(x, y, -front + 0.04f), 0f);
            }
            foreach (float z in new[] { -1.15f, 1.15f }) GlowWindow46(root, new Vector3(-w / 2 - 0.04f, y, z), 90f);
            GlowWindow46(root, new Vector3(w / 2 + 0.04f, y, -1.15f), 90f);
        }
        // Boiler at the side wall: the steam heating, a pipe up to the roof and a chimney.
        const float bx = w / 2 + 0.36f;
        Cyl(root, 0.32f, 0.32f, 1.5f, Iron46, new Vector3(bx, 0.95f, 0.75f), null, 14);
        Cyl(root, 0.1f, 0.32f, 0.22f, Brass46, new Vector3(bx, 1.81f, 0.75f), null, 14);
        foreach (float y in new[] { 0.5f, 1.4f }) Cyl(root, 0.35f, 0.35f, 0.08f, Brass46, new Vector3(bx, y, 0.75f), null, 14);
        Box(root, new Vector3(0.62f, 0.2f, 0.62f), StoneDark, new Vector3(bx, 0.1f, 0.75f));
        Pipe46(root, w / 2 + 0.22f, 0.75f, 1.8f, roofY + 0.6f);
        Pipe46(root, w / 2 + 0.22f, 1.6f, 0.3f, roofY - 0.5f, 0.07f);
        // Mansard roof with dormers.
        const float rise = 1.7f;
        Mansard46(root, w + 0.34f, d + 0.34f, w - 1.3f, d - 1.3f, roofY + 0.02f, rise, Slate);
        float top = roofY + 0.02f + rise;
        Box(root, new Vector3(w - 1.1f, 0.12f, d - 1.1f), Copper46, new Vector3(0, top + 0.03f, 0));
        foreach (float z in Sides46)
        foreach (float x in tier >= 2 && z < 0 ? new[] { -2.1f, 2.1f } : new[] { -2.1f, 0f, 2.1f })
        {
            Box(root, new Vector3(0.95f, 1.05f, 0.9f), BrickDark46, new Vector3(x, roofY + 0.62f, z * (d / 2 - 0.32f)));
            GlowWindow46(root, new Vector3(x, roofY + 0.62f, z * (d / 2 + 0.17f)), 0f, 0.5f, 0.6f);
            Box(root, new Vector3(1.15f, 0.12f, 1.15f), Copper46, new Vector3(x, roofY + 1.2f, z * (d / 2 - 0.3f)));
        }
        foreach (float x in new[] { -2.2f, 1.2f }) Chimney(root, x, 0.7f, top - 0.2f, top + 1.1f, 0.5f);
        if (tier == 0) return root;

        // Level 2: the balcony over the door.
        float by = baseY + floor + 0.02f;
        Box(root, new Vector3(2.3f, 0.12f, 0.62f), Iron46, new Vector3(0, by + 0.1f, front - 0.45f));
        for (int i = 0; i <= 8; i++) Box(root, new Vector3(0.05f, 0.7f, 0.05f), Iron46, new Vector3(-1.08f + i * 0.27f, by + 0.5f, front - 0.7f));
        Box(root, new Vector3(2.3f, 0.07f, 0.09f), Brass46, new Vector3(0, by + 0.87f, front - 0.7f));
        foreach (float s in Sides46)
            Box(root, new Vector3(0.08f, 0.06f, 0.56f), Brass46, new Vector3(s * 1.1f, by + 0.87f, front - 0.38f));
        if (tier == 1) return root;

        // Level 3: the clock tower in the middle of the front and the water tank.
        const float tw = 1.7f, towerH = 3.1f;
        float tz = front + tw / 2 + 0.06f;
        Box(root, new Vector3(tw, towerH, tw), Brick46, new Vector3(0, roofY + towerH / 2, tz));
        foreach (float sx in Sides46)
        foreach (float sz in Sides46)
            Box(root, new Vector3(0.24f, towerH, 0.24f), Brass46, new Vector3(sx * (tw / 2 - 0.06f), roofY + towerH / 2 + 0.01f, tz + sz * (tw / 2 - 0.06f)));
        Box(root, new Vector3(tw + 0.36f, 0.18f, tw + 0.36f), Copper46, new Vector3(0, roofY + towerH + 0.06f, tz));
        Mansard46Cap(root, tw + 0.2f, roofY + towerH + 0.14f, 1.1f, tz);
        Gear46(root, new Vector3(0, roofY + 2.0f, tz - tw / 2 - 0.08f), 0.62f, Dial46);
        Box(root, new Vector3(0.06f, 0.36f, 0.04f), Iron46, new Vector3(0, roofY + 2.16f, tz - tw / 2 - 0.2f));
        Box(root, new Vector3(0.28f, 0.06f, 0.05f), Iron46, new Vector3(0.12f, roofY + 2.0f, tz - tw / 2 - 0.22f));
        GlowWindow46(root, new Vector3(0, roofY + 0.75f, tz - tw / 2 - 0.04f), 0f, 0.6f, 0.75f);
        Tank46(root, 2.0f, top + 0.08f, -0.35f, 0.5f, 0.9f);
        return root;
    }

    /// <summary>A pointed copper roof with a brass ball on a small square tower.</summary>
    static void Mansard46Cap(Node3D root, float w, float y, float rise, float z)
    {
        Cyl(root, 0.08f, w * 0.7071f, rise, Copper46, new Vector3(0, y + rise / 2, z), new Vector3(0, 45, 0), 4);
        Cyl(root, 0.04f, 0.04f, 0.5f, Brass46, new Vector3(0, y + rise + 0.2f, z), null, 6);
        Cyl(root, 0.11f, 0.11f, 0.16f, Brass46, new Vector3(0, y + rise + 0.2f, z), null, 10);
    }

    // ---------------------------------------------------------------- Wohnblock (8×8)

    static Node3D ApartmentBlock(int tier)
    {
        var root = new Node3D();
        const float w = 6.7f, baseY = 0.35f, floor = 1.95f;
        const int floors = 3;
        float half = w / 2, height = floors * floor, roofY = baseY + height;
        Box(root, new Vector3(7.5f, baseY, 7.5f), StoneDark, new Vector3(0, baseY / 2, 0));
        Box(root, new Vector3(2.4f, 0.17f, 0.22f), Stone, new Vector3(0, 0.085f, -3.86f));
        Box(root, new Vector3(w, height, w), Brick46, new Vector3(0, baseY + height / 2, 0));
        Box(root, new Vector3(w + 0.1f, 0.5f, w + 0.1f), Iron46, new Vector3(0, baseY + 0.25f, 0));
        // Brass pillars at the corners and between the windows.
        foreach (float sx in Sides46)
        foreach (float sz in Sides46)
            Box(root, new Vector3(0.5f, height, 0.5f), Brass46, new Vector3(sx * (half - 0.13f), baseY + height / 2, sz * (half - 0.13f)));
        foreach (float t in new[] { -1.12f, 1.12f })
        foreach (float s in Sides46)
        {
            Box(root, new Vector3(0.2f, height, 0.16f), BrickDark46, new Vector3(t, baseY + height / 2, s * half));
            Box(root, new Vector3(0.16f, height, 0.2f), BrickDark46, new Vector3(s * half, baseY + height / 2, t));
        }
        for (int i = 1; i <= floors; i++)
            Box(root, new Vector3(w + 0.34f, i == floors ? 0.3f : 0.14f, w + 0.34f), i == floors ? Copper46 : Iron46, new Vector3(0, baseY + i * floor - 0.06f, 0));
        GrandDoor46(root, baseY, -half - 0.03f);
        for (int i = 0; i < floors; i++)
        {
            float y = baseY + i * floor + 1.06f;
            foreach (float x in new[] { -2.1f, 0f, 2.1f })
            {
                if (i > 0 || x != 0f) GlowWindow46(root, new Vector3(x, y, -half - 0.04f), 0f, 1.15f, 1.15f);
                GlowWindow46(root, new Vector3(x, y, half + 0.04f), 0f, 1.15f, 1.15f);
                foreach (float s in Sides46) GlowWindow46(root, new Vector3(s * (half + 0.04f), y, x), 90f, 1.15f, 1.15f);
            }
        }
        // Steam risers at the back, joined under the roof.
        foreach (float x in new[] { -1.4f, 1.4f }) Pipe46(root, x, half + 0.24f, baseY, roofY + 0.5f, 0.1f);
        Cyl(root, 0.1f, 0.1f, 2.8f, Copper46, new Vector3(0, roofY + 0.5f, half + 0.24f), new Vector3(0, 0, 90), 10);
        float deck = roofY + 0.09f;
        Railing46(root, w - 0.1f, w - 0.1f, deck, 0.6f, 6, 6);
        foreach (float x in Sides46) Tank46(root, x * 2.55f, deck, 2.5f, 0.42f, 0.8f);
        if (tier == 0)
        {
            // A glass roof light in the middle of the terrace.
            Box(root, new Vector3(2.8f, 0.3f, 2.8f), Iron46, new Vector3(0, deck + 0.15f, -0.3f));
            Mansard46At(root, 2.5f, 1.2f, deck + 0.3f, 0.9f, -0.3f, Glow46);
            foreach (float s in Sides46)
            {
                Box(root, new Vector3(2.7f, 0.08f, 0.1f), Brass46, new Vector3(0, deck + 0.33f, -0.3f + s * 1.26f));
                Box(root, new Vector3(0.1f, 0.07f, 2.5f), Brass46, new Vector3(s * 1.26f, deck + 0.33f, -0.3f));
            }
            Box(root, new Vector3(1.35f, 0.1f, 1.35f), Brass46, new Vector3(0, deck + 1.22f, -0.3f));
            return root;
        }

        // Level 2 and 3: set-back storeys on the terrace.
        const float uw = 4.3f;
        const float uz = -0.35f;
        int upper = tier == 1 ? 1 : 2;
        float upperH = upper * floor, uh = uw / 2;
        Box(root, new Vector3(uw, upperH, uw), Brick46, new Vector3(0, deck + upperH / 2, uz));
        foreach (float sx in Sides46)
        foreach (float sz in Sides46)
            Box(root, new Vector3(0.36f, upperH, 0.36f), Brass46, new Vector3(sx * (uh - 0.09f), deck + upperH / 2, uz + sz * (uh - 0.09f)));
        for (int i = 0; i < upper; i++)
        {
            float y = deck + i * floor + 1.0f;
            foreach (float x in new[] { -0.95f, 0.95f })
            {
                foreach (float s in Sides46)
                {
                    GlowWindow46(root, new Vector3(x, y, uz + s * (uh + 0.04f)), 0f, 1.05f, 1.1f);
                    GlowWindow46(root, new Vector3(s * (uh + 0.04f), y, uz + x), 90f, 1.05f, 1.1f);
                }
            }
            Box(root, new Vector3(uw + 0.3f, 0.2f, uw + 0.3f), i == upper - 1 ? Copper46 : Iron46, new Vector3(0, deck + (i + 1) * floor - 0.05f, uz));
        }
        float top = deck + upperH + 0.05f;
        if (tier == 1)
        {
            Mansard46At(root, uw + 0.1f, uw - 1.5f, top, 0.9f, uz, Slate);
            Box(root, new Vector3(uw - 1.3f, 0.12f, uw - 1.3f), Copper46, new Vector3(0, top + 0.93f, uz));
            Cyl(root, 0.05f, 0.05f, 1.2f, Iron46, new Vector3(0, top + 1.5f, uz), null, 6);
            return root;
        }

        // Level 3: round lantern with a copper dome, a gear wheel and the glowing coil on top.
        Cyl(root, 1.55f, 1.65f, 0.3f, Iron46, new Vector3(0, top + 0.15f, uz), null, 20);
        Cyl(root, 1.35f, 1.35f, 1.1f, Glow46, new Vector3(0, top + 0.85f, uz), null, 20);
        for (int i = 0; i < 10; i++)
        {
            float a = Mathf.Tau * i / 10;
            Box(root, new Vector3(0.14f, 1.1f, 0.14f), Brass46, new Vector3(Mathf.Sin(a) * 1.36f, top + 0.85f, uz + Mathf.Cos(a) * 1.36f), new Vector3(0, Mathf.RadToDeg(a), 0));
        }
        Cyl(root, 1.55f, 1.55f, 0.16f, Brass46, new Vector3(0, top + 1.44f, uz), null, 20);
        Cyl(root, 1.05f, 1.48f, 0.5f, Copper46, new Vector3(0, top + 1.75f, uz), null, 20);
        Cyl(root, 0.3f, 1.04f, 0.4f, Copper46, new Vector3(0, top + 2.19f, uz), null, 20);
        Cyl(root, 0.1f, 0.1f, 1.5f, Iron46, new Vector3(0, top + 3.0f, uz), null, 10);
        for (int i = 0; i < 4; i++) Cyl(root, 0.34f - i * 0.05f, 0.34f - i * 0.05f, 0.09f, Coil46, new Vector3(0, top + 2.65f + i * 0.28f, uz), null, 16);
        Cyl(root, 0.16f, 0.16f, 0.2f, Brass46, new Vector3(0, top + 3.8f, uz), null, 12);
        Box(root, new Vector3(0.3f, 0.3f, 0.26f), Iron46, new Vector3(0, deck + 1.95f, uz - uh - 0.1f)); // 0.52.1: holds the clock
        Gear46(root, new Vector3(0, deck + 1.95f, uz - uh - 0.24f), 0.5f, Dial46);
        return root;
    }

    /// <summary>A square <see cref="Mansard46"/> away from the middle.</summary>
    static void Mansard46At(Node3D root, float w, float wTop, float y, float rise, float z, Material mat)
    {
        var n = new Node3D { Position = new Vector3(0, 0, z) };
        Mansard46(n, w, w, wTop, wTop, y, rise, mat);
        root.AddChild(n);
    }
}
