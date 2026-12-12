using System.Collections.Generic;
using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.World;

// 0.38 (agent F, playtest "Holzfällerhütte nicht anklickbar"): the pick and highlight box of a building is its footprint
// box (footprint × def height, as before) joined with the bounds of the drawn model. Since 0.37 the procedural models are
// scaled to the bigger footprints; parts that stand out over the footprint or above def.Height (roof eaves, chimneys,
// a mine set into the cliff, a door step) were visible but not clickable. The model bounds are measured once per
// building object (the mirror replaces the object on every change, a rebuilt model clears the cache in PlaceBuilding).
public partial class BuildingView
{
    readonly Dictionary<long, (Building B, Vector3 Min, Vector3 Max, bool Has, List<(Vector3 Min, Vector3 Max)> Parts)> _bodyCache = new();

    /// <summary>
    /// The box a click picks the building in (view space): the footprint box from <paramref name="ground"/> up to
    /// def.Height + 0.15, joined with the model's bounds.
    /// </summary>
    void PickBox(Building b, BuildingDef def, float ground, out Vector3 min, out Vector3 max)
    {
        var f = b.GetFootprint(def);
        min = new Vector3((float)(f.X0 - _view.OriginX), ground - 0.2f, (float)(f.Z0 - _view.OriginZ));
        max = new Vector3((float)(f.X1 - _view.OriginX), ground + (def?.Height ?? 1f) + 0.15f, (float)(f.Z1 - _view.OriginZ));
        if (!BodyBounds(b, out var bmin, out var bmax)) return;
        min = min.Min(bmin);
        max = max.Max(bmax);
    }

    /// <summary>0.38: bounds (view space) of the drawn body of a placed building (model, site, fallback box); false = none.</summary>
    bool BodyBounds(Building b, out Vector3 min, out Vector3 max)
    {
        if (_bodyCache.TryGetValue(b.Id, out var c) && ReferenceEquals(c.B, b))
        {
            (min, max) = (c.Min, c.Max);
            return c.Has;
        }
        min = max = Vector3.Zero;
        bool has = false;
        var parts = new List<(Vector3, Vector3)>();
        if (_nodes.TryGetValue(b.Id, out var e) && e.Node.IsInsideTree())
            foreach (var name in ModelNames)
                if (e.Node.GetNodeOrNull<Node3D>(name) is { } model && !model.IsQueuedForDeletion())
                    Bounds(model, ref min, ref max, ref has, parts);
        _bodyCache[b.Id] = (b, min, max, has, parts);
        return has;
    }

    /// <summary>0.38 fix: the boxes of the single drawn parts (view space) of a building, measured with BodyBounds.</summary>
    List<(Vector3 Min, Vector3 Max)> BodyParts(Building b)
    {
        BodyBounds(b, out _, out _);
        return _bodyCache.TryGetValue(b.Id, out var c) ? c.Parts : null;
    }

    static void Bounds(Node node, ref Vector3 min, ref Vector3 max, ref bool has, List<(Vector3, Vector3)> parts)
    {
        if (node is Node3D n3 && !n3.Visible) return;
        if (node is MeshInstance3D mi && mi.Mesh != null)
        {
            var box = mi.GlobalTransform * mi.GetAabb();
            if (box.Size.LengthSquared() > 1e-8f)
            {
                var lo = box.Position;
                var hi = box.End;
                parts.Add((lo, hi));
                if (!has) (min, max, has) = (lo, hi, true);
                else (min, max) = (min.Min(lo), max.Max(hi));
            }
        }
        foreach (var child in node.GetChildren()) Bounds(child, ref min, ref max, ref has, parts);
    }

    /// <summary>0.38: the pick box of a placed building (tests): view-space min and max, false = not shown.</summary>
    public bool PickBoxOf(long id, out Vector3 min, out Vector3 max)
    {
        min = max = Vector3.Zero;
        if (!_nodes.TryGetValue(id, out var e)) return false;
        var def = BuildingDatabase.Get(e.Building.Def);
        PickBox(e.Building, def, PickBase(e.Building, def), out min, out max);
        return true;
    }

    /// <summary>
    /// 0.38: the building a ray (view space) hits first, or null (Pick without a camera; tests). 0.38 fix: the joined pick
    /// boxes of close neighbours overlap, so the nearest entry into a joined box is not always what the player sees. Among the buildings whose joined box the ray hits, the
    /// nearest REAL hit wins: the entry into a building's footprint box (footprint × def height) or into one of its drawn
    /// parts' boxes. A part hit whose entry point lies over the footprint of another hit building does not count (a roof
    /// eave or step reaching over the neighbour never steals the neighbour's click: a building's own footprint wins there).
    /// Only when no real hit is left, the nearest joined box decides (as before).
    /// </summary>
    public Building PickRay(Vector3 o, Vector3 d)
    {
        var hits = new List<(Building B, BuildingDef Def, float Ground, float Outer)>();
        foreach (var (b, _) in _nodes.Values)
        {
            if (!Pickable(b)) continue; // hidden or faded levels are not clickable
            var def = BuildingDatabase.Get(b.Def);
            float ground = PickBase(b, def);
            PickBox(b, def, ground, out var min, out var max);
            if (RayBox(o, d, min, max, out float t)) hits.Add((b, def, ground, t));
        }
        if (hits.Count == 0) return null;
        if (hits.Count == 1) return hits[0].B;
        Building best = null, outerBest = null;
        float bestT = float.MaxValue, outerT = float.MaxValue;
        foreach (var h in hits)
        {
            if (h.Outer < outerT) (outerT, outerBest) = (h.Outer, h.B);
            var f = h.B.GetFootprint(h.Def);
            var fmin = new Vector3((float)(f.X0 - _view.OriginX), h.Ground - 0.2f, (float)(f.Z0 - _view.OriginZ));
            var fmax = new Vector3((float)(f.X1 - _view.OriginX), h.Ground + (h.Def?.Height ?? 1f) + 0.15f, (float)(f.Z1 - _view.OriginZ));
            if (RayBox(o, d, fmin, fmax, out float tf) && tf < bestT) (bestT, best) = (tf, h.B);
            if (BodyParts(h.B) is not { } parts) continue;
            foreach (var (pmin, pmax) in parts)
            {
                if (!RayBox(o, d, pmin, pmax, out float tp) || tp >= bestT) continue;
                var at = o + d * tp;
                if (OverOtherFootprint(hits, h.B, at)) continue;
                (bestT, best) = (tp, h.B);
            }
        }
        return best ?? outerBest;
    }

    bool OverOtherFootprint(List<(Building B, BuildingDef Def, float Ground, float Outer)> hits, Building self, Vector3 at)
    {
        double x = at.X + _view.OriginX, z = at.Z + _view.OriginZ;
        foreach (var h in hits)
            if (!ReferenceEquals(h.B, self) && h.B.GetFootprint(h.Def).Contains(x, z)) return true;
        return false;
    }
}
