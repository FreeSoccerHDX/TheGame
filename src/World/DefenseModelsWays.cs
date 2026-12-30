using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

// The stone wall ("Steinmauer"; 0.37 "Steinmauer mit Wehrgang", 0.40 the only one): thick masonry filling its whole cell up
// to the deck (WayRules.Deck, 2.6 m), a plank walkway on top and low crenellated parapets along its open sides. The mask holds
// the WallJoin arms in world directions (a diagonal step gets a spur to the touching corner) and, in bits 8–11, the sides
// where stairs arrive (WalkOpenN/E/S/W): no parapet there.
// 0.40: every face lies in a plane of its own. Plinth, courses and coping are strips on the OPEN sides only (they were boxes
// around the whole block: their ends shared the cell border with the neighbour, and on joints the arms' tops lay in the
// pillar's). The stone gate carries the same deck across its passage, so a walkway runs on over it.
public static partial class DefenseModels
{
    public const int WalkOpenN = 1 << 8, WalkOpenE = 1 << 9, WalkOpenS = 1 << 10, WalkOpenW = 1 << 11;

    static StandardMaterial3D _deckWood;
    static StandardMaterial3D DeckWood => Mat(ref _deckWood, new Color(0.56f, 0.42f, 0.27f));

    /// <summary>The coping under the planks: its top lies 3 cm below the deck.</summary>
    const float CopingDrop = 0.03f, CopingHeight = 0.12f;
    /// <summary>Masonry below the floor (no gap on a slope; the wall stands on up to 1.6 m of it).</summary>
    const float WallSunk = 0.6f;

    /// <summary>The four orthogonal arms: their bit, the outward direction and the stairs bit of that side.</summary>
    static readonly (int Dir, int X, int Z, int Open)[] WalkSides = { (0, 0, -1, WalkOpenN), (2, 1, 0, WalkOpenE), (4, 0, 1, WalkOpenS), (6, -1, 0, WalkOpenW) };

    static Node3D WallWalk(int mask, float deck)
    {
        var root = new Node3D();
        int arms = mask & 0xFF;
        bool Arm(int dx, int dz)
        {
            for (int d = 0; d < 8; d++)
                if ((arms & 1 << d) != 0 && WallJoin.Dirs[d] == (dx, dz)) return true;
            return false;
        }
        WalkCore(root, 1f, 1f, deck, Vector3.Zero);
        // The planks reach to the edge where the wall runs on, and leave 15 cm of coping on the open sides.
        float x0 = Arm(-1, 0) ? -0.5f : -0.35f, x1 = Arm(1, 0) ? 0.5f : 0.35f, z0 = Arm(0, -1) ? -0.5f : -0.35f, z1 = Arm(0, 1) ? 0.5f : 0.35f;
        Box(root, new Vector3(x1 - x0, CopingDrop, z1 - z0), DeckWood, new Vector3((x0 + x1) * 0.5f, deck - CopingDrop * 0.5f, (z0 + z1) * 0.5f));
        var railed = new bool[4];
        for (int i = 0; i < 4; i++)
        {
            var (_, sx, sz, open) = WalkSides[i];
            if (Arm(sx, sz)) continue;
            var side = new Node3D { Rotation = new Vector3(0f, Mathf.Atan2(sx, sz), 0f) }; // local +Z = outwards
            root.AddChild(side);
            // Where the next side is open too, the strips run round the corner (local +X of this side is the side's left or right).
            var right = side.Basis.X;
            bool openR = !Arm(Mathf.RoundToInt(right.X), Mathf.RoundToInt(right.Z)), openL = !Arm(-Mathf.RoundToInt(right.X), -Mathf.RoundToInt(right.Z));
            if ((mask & open) == 0) WallFace(side, -0.5f, 0.5f, 0.5f, deck, openL, openR); // stairs lean against the plain masonry
            // A parapet, unless stairs arrive here or a diagonal step leads over one of the corners.
            bool diagonal = false;
            foreach (int c in new[] { -1, 1 }) diagonal |= sx != 0 ? Arm(sx, c) : Arm(c, sz);
            if ((mask & open) != 0 || diagonal) continue;
            railed[i] = true;
            Parapet(side, 1f, deck, 0.43f);
        }
        for (int d = 0; d < 8; d++)
        {
            if ((arms & 1 << d) == 0 || !WallJoin.Diagonal(d)) continue;
            var arm = new Node3D { Rotation = new Vector3(0f, ArmYaw(d), 0f) };
            root.AddChild(arm);
            WalkSpur(arm, 0.2f, 0.7071f - 0.2f, deck);
        }
        // A merlon on every corner that neither an arm leads over nor a parapet ends at.
        foreach (var (cx, cz) in new[] { (-1, -1), (1, -1), (-1, 1), (1, 1) })
        {
            if (Arm(cx, 0) || Arm(0, cz) || Arm(cx, cz)) continue;
            bool rail = false;
            for (int i = 0; i < 4; i++) rail |= railed[i] && (WalkSides[i].X == cx || WalkSides[i].Z == cz);
            if (!rail) Box(root, new Vector3(0.22f, 0.42f, 0.22f), StoneMid, new Vector3(cx * 0.39f, deck - CopingDrop + 0.21f, cz * 0.39f));
        }
        return root;
    }

    /// <summary>Masonry and coping of a block (length × width) without its trim.</summary>
    static void WalkCore(Node3D parent, float len, float width, float deck, Vector3 centre, float bottom = -WallSunk)
    {
        float top = deck - CopingDrop - CopingHeight;
        Box(parent, new Vector3(len, top - bottom, width), StoneLight, centre + new Vector3(0, (top + bottom) * 0.5f, 0));
        Box(parent, new Vector3(len, CopingHeight, width), StoneDark, centre + new Vector3(0, top + CopingHeight * 0.5f, 0));
    }

    /// <summary>Trim of one open long side along X from <paramref name="x0"/> to <paramref name="x1"/> at z = <paramref name="face"/>: plinth, courses, coping edge.</summary>
    static void WallFace(Node3D side, float x0, float x1, float face, float deck, bool cornerL = false, bool cornerR = false)
    {
        // Strips lying on the face (not reaching into the masonry: at a line's end both would show in one plane).
        void Strip(float y, float height, float proud, Material mat)
        {
            float a = x0 - (cornerL ? proud : 0f), b = x1 + (cornerR ? proud : 0f);
            Box(side, new Vector3(b - a, height, proud), mat, new Vector3((a + b) * 0.5f, y, face + proud * 0.5f));
        }
        Strip(-0.12f, 0.76f, 0.05f, StoneDark);
        Look48.WallStones(side, x0, x1, 0.28f, deck - CopingDrop - CopingHeight - 0.08f, face); // 0.48
        Strip(deck - CopingDrop - CopingHeight * 0.5f - 0.01f, CopingHeight, 0.04f, StoneDark);
    }

    /// <summary>A piece of walkway 0.72 m wide along +X (diagonal steps, the wings of a 45° gate).</summary>
    static void WalkSpur(Node3D arm, float from, float len, float deck)
    {
        const float width = 0.72f;
        WalkCore(arm, len, width, deck, new Vector3(from + len * 0.5f, 0, 0));
        Box(arm, new Vector3(len, CopingDrop, width - 0.24f), DeckWood, new Vector3(from + len * 0.5f, deck - CopingDrop * 0.5f, 0));
        foreach (float yaw in new[] { 0f, Mathf.Pi })
        {
            var side = new Node3D { Rotation = new Vector3(0f, yaw, 0f) };
            arm.AddChild(side);
            WallFace(side, yaw == 0f ? from : -from - len, yaw == 0f ? from + len : -from, width * 0.5f, deck);
        }
    }

    /// <summary>A low parapet with merlons every half metre along the side's X at z = <paramref name="z"/>.</summary>
    static void Parapet(Node3D side, float len, float deck, float z)
    {
        float foot = deck - CopingDrop;
        Box(side, new Vector3(len, 0.33f, 0.14f), StoneMid, new Vector3(0, foot + 0.165f, z));
        for (float x = -len * 0.5f + 0.25f; x < len * 0.5f; x += 0.5f)
        {
            Box(side, new Vector3(0.28f, 0.3f, 0.18f), StoneLight, new Vector3(x, foot + 0.48f, z));
            Box(side, new Vector3(0.33f, 0.06f, 0.23f), StoneDark, new Vector3(x, foot + 0.65f, z)); // 0.48: a cap
        }
    }

    /// <summary>
    /// 0.40: the stone gate: two pillars and a lintel as thick as the wall carry the wall's deck across the passage (so the
    /// walkway runs on), parapets on both sides with taller corner merlons, two iron-banded door leaves below.
    /// </summary>
    static Node3D StoneGate(float deck)
    {
        const float half = 1.5f, open = 0.94f, pillar = half - open;
        var root = new Node3D();
        float lintel = deck - 0.42f;
        foreach (float x in new[] { -1f, 1f })
            Box(root, new Vector3(pillar, deck - CopingDrop - CopingHeight + WallSunk, 1f), StoneLight, new Vector3(x * (open + pillar * 0.5f), (deck - CopingDrop - CopingHeight - WallSunk) * 0.5f, 0));
        Box(root, new Vector3(open * 2f, deck - CopingDrop - CopingHeight - lintel, 0.96f), StoneLight, new Vector3(0, (deck - CopingDrop - CopingHeight + lintel) * 0.5f, 0));
        Box(root, new Vector3(half * 2f, CopingHeight, 1f), StoneDark, new Vector3(0, deck - CopingDrop - CopingHeight * 0.5f, 0));
        Box(root, new Vector3(half * 2f, CopingDrop, 0.7f), DeckWood, new Vector3(0, deck - CopingDrop * 0.5f, 0));
        foreach (float yaw in new[] { 0f, Mathf.Pi })
        {
            var side = new Node3D { Rotation = new Vector3(0f, yaw, 0f) };
            root.AddChild(side);
            WallFace(side, -half, -open, 0.5f, deck);
            WallFace(side, open, half, 0.5f, deck);
            Box(side, new Vector3(open * 2f, CopingHeight, 0.1f), StoneDark, new Vector3(0, deck - CopingDrop - CopingHeight * 0.5f - 0.01f, 0.49f));
            Box(side, new Vector3(open * 2f, 0.09f, 0.1f), StoneMid, new Vector3(0, lintel + 0.045f, 0.46f)); // the lintel's lower edge
            Parapet(side, half * 2f, deck, 0.43f);
            Look48.GateTrim(side, open, half, lintel, 0.5f); // 0.48
            foreach (float x in new[] { -1f, 1f }) // taller posts over the pillars: the gate stands out of the wall line
            {
                Box(side, new Vector3(0.39f, 0.92f, 0.17f), StoneMid, new Vector3(x * 1.2f, deck - CopingDrop + 0.46f, 0.43f));
                Box(side, new Vector3(0.47f, 0.08f, 0.22f), StoneDark, new Vector3(x * 1.2f, deck - CopingDrop + 0.95f, 0.43f));
            }
        }
        foreach (var (name, px, dir) in new[] { ("DoorL", -open, 1f), ("DoorR", open, -1f) })
        {
            var pivot = new Node3D { Name = name, Position = new Vector3(px, 0, 0) };
            root.AddChild(pivot);
            float h = lintel - 0.05f;
            for (int i = 0; i < 4; i++)
                Box(pivot, new Vector3(0.23f, h, 0.12f), i % 2 == 0 ? StakeDark : Beam, new Vector3(dir * (0.12f + i * 0.235f), 0.03f + h * 0.5f, 0));
            foreach (float y in new[] { 0.45f, 1.1f, 1.75f })
                Box(pivot, new Vector3(0.92f, 0.08f, 0.04f), Iron, new Vector3(dir * 0.47f, y, -0.08f));
        }
        return root;
    }

    /// <summary>
    /// 0.40: door openings of a stone tower at the deck of the walls that meet it; <paramref name="mask"/>: one bit per
    /// half side (TowerDoorBit). Null if no wall arrives.
    /// </summary>
    public static Node3D TowerDoors(int mask, float deck)
    {
        if (mask == 0) return null;
        var root = new Node3D();
        for (int i = 0; i < 4; i++)
            for (int k = 0; k < 2; k++)
            {
                if ((mask & TowerDoorBit(i, k)) == 0) continue;
                var (_, sx, sz, _) = WalkSides[i];
                // In the middle of the cell the wall ends at; proud of the narrowing body, a porch that reaches back to the slim first tower (0.52.1).
                var at = new Vector3(sx != 0 ? sx * 0.955f : k - 0.5f, deck, sz != 0 ? sz * 0.955f : k - 0.5f);
                var n = new Node3D { Position = at, Rotation = new Vector3(0f, Mathf.Atan2(sx, sz), 0f) };
                root.AddChild(n);
                Box(n, new Vector3(0.64f, 1.62f, 0.38f), StoneDark, new Vector3(0, 0.75f, -0.13f));
                Box(n, new Vector3(0.48f, 1.5f, 0.42f), DoorDark, new Vector3(0, 0.74f, -0.13f));
            }
        return Baked($"towerdoors:{deck:0.00}:{mask}", root);
    }

    static StandardMaterial3D _doorDark;
    static StandardMaterial3D DoorDark => Mat(ref _doorDark, new Color(0.07f, 0.06f, 0.05f));

    /// <summary>Bit of a tower side (N, E, S, W) and its half (0 = the lower x or z cell).</summary>
    public static int TowerDoorBit(int side, int half) => 1 << (side * 2 + half);
}
