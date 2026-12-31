using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

// 0.47 detail levels of buildings (graphics preset, GraphicsQuality47.cs): small parts of a building (lamps, barrels,
// chimneys, tools, unbaked trim; largest side under SmallPart) end at the preset's PartRange, and on the lower presets
// cast no shadows; whole buildings end at BuildingRange (0 = never). The renderer culls them by distance (visibility
// range, with a little hysteresis), so nothing is checked per frame. Fields and pastures keep their crops.
public partial class BuildingView
{
    /// <summary>A part whose largest side is under this (m) counts as small.</summary>
    internal const float SmallPart = 1.6f;
    /// <summary>Hysteresis of the ranges (m): a part shown again comes back a little closer than it went.</summary>
    const float RangeMargin = 4f;
    const string ShadowMeta = "lod47Shadow";

    bool _lodHooked;

    void HookLod()
    {
        if (_lodHooked) return;
        _lodHooked = true;
        GraphicsQuality.Changed += LodChanged;
    }

    void UnhookLod()
    {
        if (!_lodHooked) return;
        _lodHooked = false;
        GraphicsQuality.Changed -= LodChanged;
    }

    void LodChanged()
    {
        foreach (var (b, node) in _nodes.Values) ApplyLod(node, b);
    }

    /// <summary>Sets the ranges and shadows of every mesh of a building's node (after it was built or changed).</summary>
    static void ApplyLod(Node3D node, Building b)
    {
        if (node == null) return;
        bool keepAll = b?.Def is "building.field" or "building.pasture"; // rows of crops and animals: small, but the field is them
        var q = GraphicsQuality.Current;
        Walk(node, Transform3D.Identity, true);

        void Walk(Node n, Transform3D parent, bool root)
        {
            var xf = root ? Transform3D.Identity : n is Node3D n3 ? parent * n3.Transform : parent;
            if (n is MeshInstance3D mi && mi.Mesh != null)
            {
                bool detail = mi.Name == StaticBatch.DetailName; // 0.48: shingles, stones and boards of a whole building
                var size = mi.Mesh.GetAabb().Size * xf.Basis.Scale.Abs();
                bool small = detail || !keepAll && (mi.HasMeta(StaticBatch.SmallPartsMeta) || Mathf.Max(size.X, Mathf.Max(size.Y, size.Z)) < SmallPart) && mi.Name != "GroundShadow";
                float end = small ? q.PartRange : q.BuildingRange;
                if (mi.VisibilityRangeEnd != end)
                {
                    mi.VisibilityRangeEnd = end;
                    mi.VisibilityRangeEndMargin = end > 0 ? RangeMargin : 0f;
                }
                if (small)
                {
                    if (!mi.HasMeta(ShadowMeta)) mi.SetMeta(ShadowMeta, (int)mi.CastShadow);
                    var own = (GeometryInstance3D.ShadowCastingSetting)(int)mi.GetMeta(ShadowMeta);
                    var want = q.SmallShadows ? own : GeometryInstance3D.ShadowCastingSetting.Off;
                    if (mi.CastShadow != want) mi.CastShadow = want;
                }
            }
            foreach (var c in n.GetChildren()) Walk(c, xf, false);
        }
    }
}
