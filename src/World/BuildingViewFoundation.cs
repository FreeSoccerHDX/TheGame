using System;
using Godot;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.World;

/// <summary>
/// Foundations on slopes (0.10): ground-level buildings stand on the highest ground point of their
/// footprint (<see cref="Foundations"/>) on a plinth that reaches below the lowest one: a stone
/// plinth for stone buildings, wooden posts with a skirt for wooden ones, a compact solid base for
/// small low things (campfire). Platform posts and the front posts of stairs are
/// stretched down to the ground. Derived from terrain and building data only (same on every client);
/// the build preview shows it too.
/// </summary>
public partial class BuildingView
{
    const string FoundationName = "Foundation";

    static StandardMaterial3D _fStone, _fStoneDark, _fWood, _fWoodDark;

    static StandardMaterial3D FMat(ref StandardMaterial3D slot, Color c) =>
        slot ??= new StandardMaterial3D { AlbedoColor = c, Roughness = 0.95f };

    static StandardMaterial3D FStone => FMat(ref _fStone, new Color(0.50f, 0.49f, 0.46f));
    static StandardMaterial3D FStoneDark => FMat(ref _fStoneDark, new Color(0.36f, 0.35f, 0.33f));
    static StandardMaterial3D FWood => FMat(ref _fWood, new Color(0.47f, 0.32f, 0.19f));
    static StandardMaterial3D FWoodDark => FMat(ref _fWoodDark, new Color(0.33f, 0.22f, 0.13f));

    /// <summary>True if the building stands on a foundation (level 0, not platform, stairs or water wheel).</summary>
    static bool HasFoundation(Building b, BuildingDef def) => Foundations.Has(def, b.Level, PowerRules.NeedsWater(def));

    /// <summary>Foundation depth below the floor shown for a building (0 = none; for tests).</summary>
    public float FoundationDepth(long id) =>
        _nodes.TryGetValue(id, out var e) && e.Node.GetNodeOrNull<Node3D>(FoundationName) is { } fn ? (float)fn.GetMeta("depth", 0f) : 0f;

    /// <summary>Foundation depth shown under the build preview (0 = none; for tests).</summary>
    public float GhostFoundationDepth =>
        _ghost != null && _ghost.GetNodeOrNull<Node3D>(FoundationName) is { } fn ? (float)fn.GetMeta("depth", 0f) : 0f;

    /// <summary>Height of the building node (its floor) in local coordinates, or NaN.</summary>
    public float FloorShown(long id) => _nodes.TryGetValue(id, out var e) ? e.Node.Position.Y : float.NaN;

    /// <summary>Lowest world-local y of the support posts of a platform or stairs (NaN = none; for tests).</summary>
    public float PostBottom(long id)
    {
        if (!_nodes.TryGetValue(id, out var e)) return float.NaN;
        float lo = float.NaN;
        foreach (var mi in Posts(e.Node))
        {
            var box = (BoxMesh)mi.Mesh;
            float y = (mi.GlobalTransform * new Vector3(0f, -box.Size.Y * 0.5f, 0f)).Y;
            if (float.IsNaN(lo) || y < lo) lo = y;
        }
        return lo;
    }

    static System.Collections.Generic.IEnumerable<MeshInstance3D> Posts(Node node)
    {
        foreach (var child in node.GetChildren())
        {
            if (child is MeshInstance3D mi && mi.HasMeta(LevelModels.PostMeta) && mi.Mesh is BoxMesh) yield return mi;
            foreach (var p in Posts(child)) yield return p;
        }
    }

    /// <summary>Foundation of a ground-level building, or the posts of platforms and stairs, down to the ground.</summary>
    void UpdateSupports(Node3D node, Building b, BuildingDef def, float floor, float scaleY)
    {
        if (_view?.Generator == null || def == null) return;
        var f = b.GetFootprint(def);
        if (LevelRules.IsPlatform(def))
        {
            float bottom = Foundations.GroundSpan(f, Ground).Lo - Foundations.Sink;
            StretchPosts(node, bottom - floor, 1f);
        }
        else if (LevelRules.IsConnector(def) && def.ConnectsTo > b.Level)
        {
            StretchPosts(node, FrontGround(f, b.Rotation) - Foundations.Sink - floor, scaleY);
        }
        if (PierRules.IsPier(def)) // 0.40: stands in the water: no foundation, no contact shadow; posts on some cells only
        {
            if (node.FindChild(HarbourModels.PostsName, true, false) is Node3D posts) posts.Visible = HarbourModels.HasPosts(b.X, b.Z);
            return;
        }
        UpdateFoundation(node, b, def, floor);
        UpdateGroundShadow(node, b, def); // 0.16 grounding: soft contact shadow (BuildingViewGround.cs)
        if (WayRules.IsPath(def) && b.Level == 0) UpdatePathSurface(node, b, def, floor); // 0.37 (BuildingViewWays.cs)
    }

    /// <summary>Lowest ground on the grid points of the front edge of stairs.</summary>
    float FrontGround(Footprint f, int rotation)
    {
        var (fx, fz) = LevelRules.Front(rotation);
        float lo = float.MaxValue;
        if (fz != 0)
        {
            int z = fz < 0 ? f.Z0 : f.Z1;
            for (int x = f.X0; x <= f.X1; x++) lo = Mathf.Min(lo, Ground(x, z));
        }
        else
        {
            int x = fx < 0 ? f.X0 : f.X1;
            for (int z = f.Z0; z <= f.Z1; z++) lo = Mathf.Min(lo, Ground(x, z));
        }
        return lo;
    }

    /// <summary>Keeps the top of every support post and moves its bottom to <paramref name="bottomRel"/> metres relative to the node (world scale).</summary>
    static void StretchPosts(Node3D node, float bottomRel, float scaleY)
    {
        float bottomLocal = bottomRel / Mathf.Max(scaleY, 0.01f);
        foreach (var mi in Posts(node))
        {
            float len0 = ((BoxMesh)mi.Mesh).Size.Y;
            if (!mi.HasMeta("post_top")) mi.SetMeta("post_top", mi.Position.Y + len0 * 0.5f);
            float top = (float)mi.GetMeta("post_top");
            float len = Mathf.Max(top - bottomLocal, 0.2f);
            mi.Scale = new Vector3(1f, len / len0, 1f);
            mi.Position = new Vector3(mi.Position.X, top - len * 0.5f, mi.Position.Z);
        }
    }

    void UpdateFoundation(Node3D node, Building b, BuildingDef def, float floor)
    {
        var old = node.GetNodeOrNull<Node3D>(FoundationName);
        float depth = 0f;
        if (HasFoundation(b, def))
        {
            var (fl, bottom) = Foundations.Extent(b.GetFootprint(def), Ground);
            depth = fl - bottom;
            if (depth < Foundations.Sink + 0.03f) depth = 0f; // flat: the building sits on the ground
        }
        if (old != null)
        {
            if (Mathf.Abs((float)old.GetMeta("depth", 0f) - depth) < 0.005f) return;
            node.RemoveChild(old);
            old.QueueFree();
        }
        if (depth <= 0f) return;
        var fnode = CreateFoundation(def, depth);
        if (node != _ghost) StaticBatch.Bake(fnode); // 0.31: posts, boards and courses as one mesh per look
        fnode.Name = FoundationName;
        fnode.SetMeta("depth", depth);
        node.AddChild(fnode);
        if (node == _ghost) ApplyGhostMaterial(fnode);
        else if (IsFaded(b.Id)) SetTransparency(fnode, FadeTransparency);
    }

    /// <summary>0.40: the foundation's top stands this much above the highest ground (and the floor): where the ground runs on level there, both lay in one plane.</summary>
    const float FoundationProud = 0.025f;

    /// <summary>Foundation model in building space (unrotated footprint, top at y = <see cref="FoundationProud"/>, reaching <paramref name="depth"/> down).</summary>
    internal static Node3D CreateFoundation(BuildingDef def, float depth)
    {
        var root = new Node3D();
        float w = def.SizeX, d = def.SizeZ, cy = -depth * 0.5f;
        switch (Foundations.StyleOf(def))
        {
            case Foundations.Style.Small:
                FBox(root, new Vector3(0.84f, depth + FoundationProud, 0.84f), FStoneDark, new Vector3(0f, cy + FoundationProud * 0.5f, 0f));
                break;
            case Foundations.Style.Stone:
                // 0.32: the wall's top stays 1 cm under the top course (both at y = 0 flickered: z-fighting, the well's plate).
                FBox(root, new Vector3(w - 0.04f, depth - 0.01f, d - 0.04f), FStone, new Vector3(0f, cy - 0.005f, 0f));
                // Darker courses every 0.3 m (slightly proud of the wall) and a top course under the floor.
                FBox(root, new Vector3(w + 0.02f, 0.08f + FoundationProud, d + 0.02f), FStoneDark, new Vector3(0f, (FoundationProud - 0.08f) * 0.5f, 0f));
                for (float y = -0.34f; y > -depth + 0.1f; y -= 0.3f)
                    FBox(root, new Vector3(w + 0.012f, 0.03f, d + 0.012f), FStoneDark, new Vector3(0f, y, 0f));
                break;
            default:
                // Posts at the corners and at most 1.5 m apart along the sides, boards between them.
                int nx = Math.Max(1, (int)Math.Ceiling(w / 1.5f)), nz = Math.Max(1, (int)Math.Ceiling(d / 1.5f));
                for (int i = 0; i <= nx; i++)
                for (int j = 0; j <= nz; j++)
                {
                    if (i != 0 && i != nx && j != 0 && j != nz) continue;
                    float x = -w / 2f + 0.08f + (w - 0.16f) * i / nx, z = -d / 2f + 0.08f + (d - 0.16f) * j / nz;
                    FBox(root, new Vector3(0.14f, depth - 0.02f, 0.14f), FWoodDark, new Vector3(x, cy - 0.01f, z)); // 0.40: ends in the sill beam
                }
                foreach (float z in new[] { -d / 2f + 0.05f, d / 2f - 0.05f })
                    FBox(root, new Vector3(w - 0.12f, depth - 0.02f, 0.04f), FWood, new Vector3(0f, cy - 0.01f, z));
                foreach (float x in new[] { -w / 2f + 0.05f, w / 2f - 0.05f })
                    FBox(root, new Vector3(0.04f, depth - 0.02f, d - 0.12f), FWood, new Vector3(x, cy - 0.01f, 0f));
                // Sill beam under the floor.
                FBox(root, new Vector3(w - 0.02f, 0.1f + FoundationProud, d - 0.02f), FWoodDark, new Vector3(0f, (FoundationProud - 0.1f) * 0.5f, 0f));
                break;
        }
        return root;
    }

    static void FBox(Node3D parent, Vector3 size, Material mat, Vector3 pos) =>
        parent.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = size }, MaterialOverride = mat, Position = pos });
}
