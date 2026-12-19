using System;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

// 0.45 handcarts (Unit.Cart): a two-wheeled wooden cart behind the carrier with his goods on it. All carts of the view, of
// full models and of the crowd, are instances of two baked meshes each (cart and load, tinted by the item): one pair with a
// heap (stone, sacks), one with logs and boards – at most four draw calls however many carriers there are.
public partial class UnitView
{
    /// <summary>Axle behind the carrier (m).</summary>
    const float CartAxle = 0.86f;

    /// <summary>[0] with a heap, [1] with long goods (logs, boards).</summary>
    Crowd[] _cartCrowds;

    /// <summary>Carts drawn in the last frame and those with a load on them (tests).</summary>
    public int CartsShown { get; private set; }
    public int CartLoadsShown { get; private set; }

    static Crowd CartCrowd(Node parent, string name, ArrayMesh cart, ArrayMesh load)
    {
        MultiMeshInstance3D Make(string n, ArrayMesh mesh, bool colors) => new()
        {
            Name = n,
            Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = colors, Mesh = mesh },
            MaterialOverride = WorkerModel.VertexColorMaterial(),
        };
        var c = new Crowd { Body = Make(name, cart, false), Cap = Make(name + "Load", load, true) };
        parent.AddChild(c.Body);
        parent.AddChild(c.Cap);
        return c;
    }

    void BeginCarts()
    {
        CartsShown = CartLoadsShown = 0;
        if (_cartCrowds != null)
            foreach (var c in _cartCrowds) c.Count = 0;
    }

    void DrawCart(Shown s, float dt)
    {
        var u = s.Unit;
        if (_cartCrowds == null)
        {
            var cart = BakeCart();
            _cartCrowds = new[] { CartCrowd(this, "Carts", cart, BakeHeap()), CartCrowd(this, "CartsLong", cart, BakeLogs()) };
        }
        // The cart follows like a trailer: it swings in behind him while he walks.
        s.CartYaw = float.IsNaN(s.CartYaw) ? s.Facing : Mathf.LerpAngle(s.CartYaw, s.Facing, 1f - Mathf.Exp(-dt * (0.8f + s.Speed * 1.8f)));
        var turn = new Basis(Vector3.Up, s.CartYaw);
        var back = turn.Z; // behind him
        float rise = s.Flat ? 0f : (s.Hb - s.Ha) * back.X + (s.Hc - s.Ha) * back.Z; // slope of his ground cell towards the cart
        var basis = turn * new Basis(Vector3.Right, -Mathf.Atan(Mathf.Clamp(rise, -0.8f, 0.8f)));
        bool loaded = u.CarryCount > 0 && u.Carry != null;
        var crowd = _cartCrowds[loaded && LongGoods(u.Carry) ? 1 : 0];
        int i = crowd.Count++;
        EnsureCapacity(crowd, crowd.Count);
        PutTransform(crowd.BodyBuf, i * 12, new Transform3D(basis, s.Pos));
        // A bigger load is a higher heap.
        float fill = loaded ? 0.6f + 0.4f * Mathf.Clamp(u.CarryCount / 30f, 0f, 1f) : 0f;
        PutTransform(crowd.CapBuf, i * 16, new Transform3D(basis * Basis.FromScale(loaded ? new Vector3(1f, fill, 1f) : Vector3.Zero), s.Pos + basis * new Vector3(0f, 0.36f, CartAxle)));
        var color = loaded ? LoadColor(u.Carry) : Colors.White;
        (crowd.CapBuf[i * 16 + 12], crowd.CapBuf[i * 16 + 13], crowd.CapBuf[i * 16 + 14], crowd.CapBuf[i * 16 + 15]) = (color.R, color.G, color.B, 1f);
        CartsShown++;
        if (loaded) CartLoadsShown++;
    }

    void EndCarts()
    {
        if (_cartCrowds == null) return;
        foreach (var c in _cartCrowds)
        {
            c.Body.Multimesh.VisibleInstanceCount = c.Count;
            c.Cap.Multimesh.VisibleInstanceCount = c.Count;
            if (c.Count == 0) continue;
            RenderingServer.MultimeshSetBuffer(c.Body.Multimesh.GetRid(), c.BodyBuf);
            RenderingServer.MultimeshSetBuffer(c.Cap.Multimesh.GetRid(), c.CapBuf);
        }
    }

    static bool LongGoods(string item) => item.Contains("wood") || item.Contains("log") || item.Contains("plank") || item.Contains("stick");

    internal static Color LoadColor(string item) =>
        item.Contains("plank") ? new Color(0.8f, 0.62f, 0.38f)
        : LongGoods(item) ? new Color(0.46f, 0.31f, 0.18f)
        : item.Contains("coal") ? new Color(0.16f, 0.16f, 0.17f)
        : item.Contains("ore") ? new Color(0.55f, 0.42f, 0.36f)
        : item.Contains("stone") || item.Contains("flint") || item.Contains("iron") ? new Color(0.6f, 0.6f, 0.58f)
        : new Color(0.76f, 0.65f, 0.45f); // sacks

    // ---------------------------------------------------------------- meshes (origin: the carrier's feet, +Z behind him)

    static readonly Color CartWood = new(0.62f, 0.45f, 0.27f), CartDark = new(0.4f, 0.27f, 0.16f), CartIron = new(0.32f, 0.32f, 0.34f);

    sealed class CartBaker
    {
        readonly SurfaceTool _st = new();
        public CartBaker() => _st.Begin(Mesh.PrimitiveType.Triangles);
        public void Add(PrimitiveMesh mesh, Color color, Vector3 at, Vector3? rotation = null) =>
            WorkerModel.Append(_st, mesh, new Transform3D(Basis.FromEuler(rotation ?? Vector3.Zero), at), color);
        public ArrayMesh Done() => _st.Commit();
    }

    static ArrayMesh BakeCart()
    {
        var b = new CartBaker();
        var lie = new Vector3(0f, 0f, Mathf.Pi / 2f); // a cylinder along X
        b.Add(new BoxMesh { Size = new Vector3(0.5f, 0.05f, 0.8f) }, CartWood, new Vector3(0f, 0.34f, CartAxle)); // bed
        foreach (float side in new[] { -1f, 1f })
        {
            b.Add(new BoxMesh { Size = new Vector3(0.04f, 0.2f, 0.82f) }, CartWood, new Vector3(side * 0.26f, 0.43f, CartAxle));
            b.Add(new BoxMesh { Size = new Vector3(0.05f, 0.04f, 0.86f) }, CartDark, new Vector3(side * 0.26f, 0.54f, CartAxle));
            // Shaft from the bed to his hand.
            b.Add(new CylinderMesh { TopRadius = 0.02f, BottomRadius = 0.022f, Height = 0.56f, RadialSegments = 5, Rings = 0 }, CartDark, new Vector3(side * 0.29f, 0.42f, 0.22f), new Vector3(-1.32f, 0f, 0f));
            // Wheel: rim, lighter disc, hub.
            b.Add(new CylinderMesh { TopRadius = 0.25f, BottomRadius = 0.25f, Height = 0.05f, RadialSegments = 14, Rings = 0 }, CartDark, new Vector3(side * 0.34f, 0.25f, CartAxle), lie);
            b.Add(new CylinderMesh { TopRadius = 0.2f, BottomRadius = 0.2f, Height = 0.062f, RadialSegments = 12, Rings = 0 }, CartWood, new Vector3(side * 0.34f, 0.25f, CartAxle), lie);
            b.Add(new CylinderMesh { TopRadius = 0.05f, BottomRadius = 0.05f, Height = 0.09f, RadialSegments = 8, Rings = 0 }, CartIron, new Vector3(side * 0.34f, 0.25f, CartAxle), lie);
        }
        foreach (float end in new[] { -0.4f, 0.4f })
            b.Add(new BoxMesh { Size = new Vector3(0.5f, 0.18f, 0.04f) }, CartWood, new Vector3(0f, 0.42f, CartAxle + end));
        b.Add(new CylinderMesh { TopRadius = 0.025f, BottomRadius = 0.025f, Height = 0.66f, RadialSegments = 6, Rings = 0 }, CartIron, new Vector3(0f, 0.25f, CartAxle), lie); // axle
        return b.Done();
    }

    /// <summary>Lumps filling the bed (white: the instance colour tints them); origin on the bed.</summary>
    static ArrayMesh BakeHeap()
    {
        var b = new CartBaker();
        (float X, float Y, float Z, float R, float Shade)[] lumps =
        {
            (-0.12f, 0.1f, -0.24f, 0.15f, 0.92f), (0.12f, 0.1f, -0.22f, 0.15f, 1f), (-0.11f, 0.12f, 0.02f, 0.16f, 1f), (0.12f, 0.12f, 0.04f, 0.16f, 0.9f),
            (-0.12f, 0.1f, 0.26f, 0.14f, 0.95f), (0.11f, 0.1f, 0.27f, 0.14f, 1f), (0f, 0.25f, -0.1f, 0.15f, 1f), (0.01f, 0.24f, 0.14f, 0.14f, 0.94f),
        };
        foreach (var l in lumps)
            b.Add(new SphereMesh { Radius = l.R, Height = l.R * 1.7f, RadialSegments = 7, Rings = 4 }, new Color(l.Shade, l.Shade, l.Shade), new Vector3(l.X, l.Y, l.Z), new Vector3(0f, l.X * 9f, 0f));
        return b.Done();
    }

    /// <summary>Logs or boards lying lengthwise; origin on the bed.</summary>
    static ArrayMesh BakeLogs()
    {
        var b = new CartBaker();
        (float X, float Y)[] logs = { (-0.15f, 0.08f), (0f, 0.08f), (0.15f, 0.08f), (-0.08f, 0.2f), (0.08f, 0.2f), (0f, 0.32f) };
        for (int i = 0; i < logs.Length; i++)
        {
            float z = (i % 3 - 1) * 0.04f, shade = i % 2 == 0 ? 1f : 0.88f;
            var along = new Vector3(Mathf.Pi / 2f, 0f, 0f);
            b.Add(new CylinderMesh { TopRadius = 0.072f, BottomRadius = 0.072f, Height = 0.98f, RadialSegments = 7, Rings = 0 }, new Color(shade, shade, shade), new Vector3(logs[i].X, logs[i].Y, z), along);
            b.Add(new CylinderMesh { TopRadius = 0.056f, BottomRadius = 0.056f, Height = 0.99f, RadialSegments = 7, Rings = 0 }, new Color(1.5f, 1.5f, 1.45f), new Vector3(logs[i].X, logs[i].Y, z), along); // cut ends
        }
        return b.Done();
    }
}
