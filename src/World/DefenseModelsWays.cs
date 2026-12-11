using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.World;

// 0.37 "Steinmauer mit Wehrgang": a thick masonry wall filling its whole cell up to the deck (WayRules.Deck, 2.6 m),
// a plank walkway on top and low crenellated parapets along the long sides of straight pieces. The mask holds the
// WallJoin arms in world directions (diagonal steps get a bridging block to the touching corner) and, in bits 8–11,
// the sides where stairs arrive (WalkOpenN/E/S/W): no parapet there.
public static partial class DefenseModels
{
    public const int WalkOpenN = 1 << 8, WalkOpenE = 1 << 9, WalkOpenS = 1 << 10, WalkOpenW = 1 << 11;

    static StandardMaterial3D _deckWood;
    static StandardMaterial3D DeckWood => Mat(ref _deckWood, new Color(0.56f, 0.42f, 0.27f));

    static Node3D WallWalk(int mask, float deck)
    {
        var root = new Node3D();
        int arms = mask & 0xFF;
        // The core: the whole cell, 0.6 m into the ground (no gap on a slope), courses every 0.6 m.
        WalkBlock(root, 1.0f, 1.0f, deck, Vector3.Zero, 0f);
        for (int d = 1; d < 8; d += 2)
        {
            if ((arms & 1 << d) == 0) continue;
            // A diagonal step: a block from the centre across the touching corner, so the deck runs on.
            var (dx, dz) = WallJoin.Dirs[d];
            var dir = new Vector3(dx, 0, dz).Normalized();
            WalkBlock(root, 0.72f, 1.0f, deck, dir * 0.5f, Mathf.Atan2(-dz, dx));
        }
        bool straightEW = arms == (WallJoin.E | WallJoin.W), straightNS = arms == (WallJoin.N | WallJoin.S);
        if (straightEW)
        {
            if ((mask & WalkOpenN) == 0) Parapet(root, deck, new Vector3(0, 0, -0.43f), 0f);
            if ((mask & WalkOpenS) == 0) Parapet(root, deck, new Vector3(0, 0, 0.43f), 0f);
        }
        else if (straightNS)
        {
            if ((mask & WalkOpenW) == 0) Parapet(root, deck, new Vector3(-0.43f, 0, 0), Mathf.Pi * 0.5f);
            if ((mask & WalkOpenE) == 0) Parapet(root, deck, new Vector3(0.43f, 0, 0), Mathf.Pi * 0.5f);
        }
        else
        {
            // Joints: a merlon on every corner of the cell that no arm leads over.
            foreach (var (cx, cz) in new[] { (-1, -1), (1, -1), (-1, 1), (1, 1) })
            {
                bool used = false;
                for (int d = 0; d < 8; d++)
                {
                    if ((arms & 1 << d) == 0) continue;
                    var (dx, dz) = WallJoin.Dirs[d];
                    if ((dx == cx || dx == 0) && (dz == cz || dz == 0)) used = true;
                }
                if (!used) Box(root, new Vector3(0.22f, 0.42f, 0.22f), StoneMid, new Vector3(cx * 0.39f, deck + 0.21f, cz * 0.39f));
            }
        }
        return root;
    }

    /// <summary>A masonry block <paramref name="len"/> × <paramref name="width"/> up to the deck, with its plank deck.</summary>
    static void WalkBlock(Node3D root, float len, float width, float deck, Vector3 centre, float yaw)
    {
        var piece = new Node3D { Position = centre, Rotation = new Vector3(0f, yaw, 0f) };
        root.AddChild(piece);
        Box(piece, new Vector3(len, deck + 0.6f, width), StoneLight, new Vector3(0, (deck - 0.6f) * 0.5f - 0.03f, 0));
        Box(piece, new Vector3(len + 0.04f, 0.32f, width + 0.08f), StoneDark, new Vector3(0, 0.1f, 0));
        for (float y = 0.6f; y < deck - 0.3f; y += 0.6f)
            Box(piece, new Vector3(len + 0.01f, 0.05f, width + 0.02f), StoneMid, new Vector3(0, y, 0));
        Box(piece, new Vector3(len, 0.08f, width + 0.04f), StoneDark, new Vector3(0, deck - 0.1f, 0));
        Box(piece, new Vector3(len - 0.02f, 0.05f, width - 0.24f), DeckWood, new Vector3(0, deck - 0.03f, 0));
    }

    /// <summary>A low parapet with two merlons along the model's X (turned by <paramref name="yaw"/>).</summary>
    static void Parapet(Node3D root, float deck, Vector3 at, float yaw)
    {
        var piece = new Node3D { Position = at, Rotation = new Vector3(0f, yaw, 0f) };
        root.AddChild(piece);
        Box(piece, new Vector3(1.0f, 0.3f, 0.14f), StoneMid, new Vector3(0, deck + 0.15f, 0));
        foreach (float x in new[] { -0.25f, 0.25f })
            Box(piece, new Vector3(0.26f, 0.3f, 0.14f), StoneLight, new Vector3(x, deck + 0.45f, 0));
    }
}
