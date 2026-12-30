using System;
using Godot;

namespace Gnomeworks.World;

static partial class Look48
{
    /// <summary>0.52.1: the model for every look, null = not drawn anew. Its model number is 932.</summary>
    static Func<Look, Node3D> ApartmentBlockRise => ApartmentBlockLevels;

    static readonly StandardMaterial3D ApartmentCoil = new() { AlbedoColor = new Color(0.50f, 0.95f, 1f), Roughness = 0.35f, EmissionEnabled = true, Emission = new Color(0.30f, 0.85f, 1f), EmissionEnergyMultiplier = 2.2f };

    /// <summary>1 = three floors with a flat roof in a garden; 2 = four floors and a penthouse, a lower wing with a roof garden;
    /// 3 = a stepped high-rise over the whole plot: two wings, a tower of six floors, a dome with a glowing coil.</summary>
    static Node3D ApartmentBlockLevels(Look k)
    {
        var root = new Node3D();
        Start(932);
        int level = Math.Clamp(k.Step, 0, 2);
        const float y = 0.35f, fl = 1.9f;
        Box(root, 7.9f, 0.06f, 7.9f, DwellYard, new Vector3(0, 0.03f, 0));
        if (level == 0)
        {
            const float w = 5.5f, cz = 0.2f, roof = y + 3 * fl, deck = roof + 0.08f;
            Box(root, w + 0.5f, y, w + 0.5f, StoneDark, new Vector3(0, y / 2, cz));
            Box(root, 2.2f, 0.18f, 0.5f, Stone, new Vector3(0, 0.1f, cz - w / 2 - 0.4f));
            DwellBody(root, w, w, 0, cz, y, 3, fl, Brass, Iron, Copper);
            DwellDoor(Face(root, 0, w, w, y, 0, cz), 0);
            for (int s = 0; s < 4; s++) DwellPanes(root, s, w, w, 0, cz, y, 0, 3, fl, new[] { -1.75f, 0f, 1.75f }, 1.0f, 1.05f, Brass, s == 0 ? 0f : 99f);
            DwellRailing(root, w - 0.1f, w - 0.1f, 0, cz, deck, 5, 5);
            Box(root, 1.5f, 1.0f, 1.3f, DwellBrickDark, new Vector3(-1.2f, deck + 0.5f, cz + 1.2f)); // the head of the stairs
            Box(root, 1.75f, 0.12f, 1.55f, Copper, new Vector3(-1.2f, deck + 1.04f, cz + 1.2f));
            DwellTank(root, new Vector3(1.6f, deck, cz + 1.5f), 0.5f, 0.8f);
            foreach (float s in DwellSides)
            {
                foreach (float z in new[] { -2.4f, 0.4f, 3.0f }) DwellTree(root, s * 3.42f, z, 1.5f);
                Box(root, 2.4f, 0.4f, 0.3f, Leaf, new Vector3(s * 2.5f, 0.24f, -3.65f)); // hedges
                Box(root, 0.24f, 0.5f, 0.42f, Stone, new Vector3(s * 1.25f, 0.27f, -3.65f));
            }
            return root;
        }
        if (level == 1)
        {
            const float w = 5.0f, d = 6.6f, cx = -1.1f, cz = 0.1f, deck = y + 4 * fl + 0.08f, ww = 2.35f, wd = 5.7f, wx = cx + w / 2 + ww / 2 - 0.05f, wz = 0.4f, garden = y + 2 * fl + 0.08f;
            Box(root, 7.6f, y, 7.1f, StoneDark, new Vector3(0, y / 2, cz));
            Box(root, 2.2f, 0.18f, 0.3f, Stone, new Vector3(0, 0.1f, -3.6f));
            DwellBody(root, w, d, cx, cz, y, 4, fl, Brass, Iron, Copper);
            DwellBody(root, ww, wd, wx, wz, y, 2, fl, Brass, Iron, Copper);
            var front = Face(root, 0, w, d, y, 0, cz);
            DwellDoor(front, 0, 0.55f);
            DwellPanes(root, 0, w, d, cx, cz, y, 0, 4, fl, new[] { -1.6f, 1.1f }, 1.0f, 1.05f, Brass, 1.1f);
            DwellPanes(root, 0, w, d, cx, cz, y, 0, 4, fl, new[] { -0.3f }, 0.75f, 1.05f, Brass, -0.3f);
            for (int i = 1; i < 4; i++) DwellBalcony(front, 0, i * fl + 0.13f, 1.7f, 0.5f, i > 1);
            foreach (int s in new[] { 1, 3 }) DwellPanes(root, s, w, d, cx, cz, y, s == 1 ? 2 : 0, 4, fl, new[] { -2.1f, 0f, 2.1f }, 1.0f, 1.05f, Brass);
            DwellPanes(root, 2, w, d, cx, cz, y, 0, 4, fl, new[] { -1.4f, 0.2f, 1.6f }, 0.95f, 1.05f, Brass);
            DwellPanes(root, 0, ww, wd, wx, wz, y, 0, 2, fl, new[] { 0.05f }, 1.3f, 1.1f, Brass);
            DwellPanes(root, 1, ww, wd, wx, wz, y, 0, 2, fl, new[] { -1.8f, 0f, 1.8f }, 1.0f, 1.05f, Brass);
            // Roof garden on the wing.
            DwellRailing(root, ww - 0.1f, wd - 0.1f, wx, wz, garden, 3, 6);
            Box(root, ww - 0.5f, 0.05f, wd - 0.5f, LeafLight, new Vector3(wx, garden + 0.02f, wz));
            foreach (float z in new[] { -1.8f, 0.4f, 2.6f }) DwellTree(Group(root, new Vector3(0, garden, 0)), wx + 0.25f, z, 1.5f);
            // Penthouse with a slate roof.
            const float pw = 3.4f, pd = 4.4f;
            Box(root, pw, 1.7f, pd, DwellBrick, new Vector3(cx, deck + 0.85f, cz + 0.4f));
            foreach (int s in new[] { 0, 2 }) DwellPanes(root, s, pw, pd, cx, cz + 0.4f, deck, 0, 1, 1.7f, new[] { -0.8f, 0.8f }, 1.0f, 0.95f, Brass);
            foreach (int s in new[] { 1, 3 }) DwellPanes(root, s, pw, pd, cx, cz + 0.4f, deck, 0, 1, 1.7f, new[] { -1.2f, 1.2f }, 1.0f, 0.95f, Brass);
            Box(root, pw + 0.3f, 0.16f, pd + 0.3f, Copper, new Vector3(cx, deck + 1.72f, cz + 0.4f));
            DwellRoof(root, pw + 0.15f, pd + 0.15f, pw - 1.6f, pd - 1.6f, 0.95f, 3, Slate, new Vector3(cx, deck + 1.79f, cz + 0.4f));
            DwellRailing(root, w - 0.1f, d - 0.1f, cx, cz, deck, 5, 6);
            Cyl(root, 0.04f, 0.06f, 1.3f, Iron, new Vector3(cx, deck + 3.3f, cz + 0.4f), null, 7);
            return root;
        }
        {
            const float tw = 3.7f, td = 6.2f, cz = 0.15f, ww = 1.94f, wd = 7.0f, wx = 2.75f, wz = 0.2f, deck = y + 6 * fl + 0.08f, side = y + 4 * fl + 0.08f;
            Box(root, 7.85f, y, 7.7f, StoneDark, new Vector3(0, y / 2, 0));
            DwellBody(root, tw, td, 0, cz, y, 6, fl, Brass, Iron, Copper);
            foreach (float s in DwellSides)
            {
                DwellBody(root, ww, wd, s * wx, wz, y, 4, fl, Brass, Iron, Copper);
                DwellPanes(root, 0, ww, wd, s * wx, wz, y, 0, 4, fl, new[] { 0f }, 1.15f, 1.1f, Brass);
                DwellPanes(root, 2, ww, wd, s * wx, wz, y, 0, 4, fl, new[] { 0f }, 1.15f, 1.1f, Brass);
                DwellPanes(root, s > 0 ? 1 : 3, ww, wd, s * wx, wz, y, 0, 4, fl, new[] { -2.3f, 0f, 2.3f }, 1.3f, 1.1f, Brass);
                DwellRailing(root, ww - 0.1f, wd - 0.1f, s * wx, wz, side, 3, 6);
                foreach (float z in new[] { -2.4f, -0.2f }) DwellTree(Group(root, new Vector3(0, side, 0)), s * wx, z, 1.5f);
                DwellTank(root, new Vector3(s * wx, side, 2.6f), 0.55f, 1.0f);
                DwellPanes(root, s > 0 ? 1 : 3, tw, td, 0, cz, y, 4, 6, fl, new[] { -1.8f, 0f, 1.8f }, 1.1f, 1.05f, Brass);
            }
            var front = Face(root, 0, tw, td, y, 0, cz);
            DwellDoor(front, 0, 0.7f);
            DwellPanes(root, 0, tw, td, 0, cz, y, 1, 6, fl, new[] { -0.72f, 0.72f }, 0.95f, 1.15f, Brass);
            DwellPanes(root, 2, tw, td, 0, cz, y, 0, 6, fl, new[] { -0.72f, 0.72f }, 0.95f, 1.15f, Brass);
            for (int i = 1; i < 6; i++) DwellBalcony(front, 0, i * fl + 0.13f, i < 4 ? 2.9f : 3.2f, 0.62f, i > 1);
            Box(root, 2.2f, 0.18f, 0.7f, StoneLight, new Vector3(0, y + 0.05f, -3.4f));
            // The round lantern under a copper dome with the coil.
            DwellRailing(root, tw - 0.1f, td - 0.1f, 0, cz, deck, 4, 6);
            const float dz = -0.4f;
            Cyl(root, 1.6f, 1.68f, 0.3f, Iron, new Vector3(0, deck + 0.15f, dz), null, 20);
            Cyl(root, 1.38f, 1.38f, 1.1f, Glass, new Vector3(0, deck + 0.85f, dz), null, 20);
            for (int i = 0; i < 10; i++)
            {
                float a = Mathf.Tau * i / 10;
                Box(root, 0.15f, 1.1f, 0.15f, Brass, new Vector3(Mathf.Sin(a) * 1.38f, deck + 0.85f, dz + Mathf.Cos(a) * 1.38f), new Vector3(0, Mathf.RadToDeg(a), 0));
            }
            Cyl(root, 1.62f, 1.62f, 0.17f, Brass, new Vector3(0, deck + 1.46f, dz), null, 20);
            Cyl(root, 1.1f, 1.52f, 0.55f, Copper, new Vector3(0, deck + 1.8f, dz), null, 20);
            Cyl(root, 0.3f, 1.09f, 0.42f, Copper, new Vector3(0, deck + 2.27f, dz), null, 20);
            Cyl(root, 0.1f, 0.1f, 1.3f, Iron, new Vector3(0, deck + 3.0f, dz), null, 10);
            for (int i = 0; i < 3; i++) Cyl(root, 0.4f - i * 0.07f, 0.4f - i * 0.07f, 0.11f, ApartmentCoil, new Vector3(0, deck + 2.75f + i * 0.3f, dz), null, 14);
            Ball(root, 0.2f, Brass, new Vector3(0, deck + 3.7f, dz));
            Box(root, 1.9f, 1.3f, 1.3f, DwellBrickDark, new Vector3(0, deck + 0.65f, 2.3f)); // lift engine
            Box(root, 2.1f, 0.14f, 1.5f, Copper, new Vector3(0, deck + 1.35f, 2.3f));
        }
        return root;
    }
}
