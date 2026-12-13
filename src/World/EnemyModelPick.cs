using System.Collections.Generic;
using Godot;

namespace ModularSandbox.World;

// 0.40 (playtest): what a click on an enemy means. Every visible part of the model (head, torso, arms, weapon) in its
// current pose counts, so the pick shape always follows the size of the model: bat, wolf, rider, ram and the 3 m troll.
public abstract partial class EnemyModel
{
    /// <summary>Extra room around every part (m): thin legs and tails stay easy to hit.</summary>
    public const float PickMargin = 0.07f;

    readonly Dictionary<MeshInstance3D, Aabb> _partBounds = new();

    /// <summary>
    /// Distance (in lengths of <paramref name="dir"/>) at which a ray in global coordinates enters the figure, or -1.
    /// </summary>
    public float RayHit(Vector3 from, Vector3 dir)
    {
        float best = -1f;
        foreach (var part in Parts)
        {
            if (!IsInstanceValid(part) || part.Mesh == null || !part.IsVisibleInTree()) continue;
            if (!_partBounds.TryGetValue(part, out var box)) _partBounds[part] = box = part.Mesh.GetAabb();
            var xf = part.GlobalTransform;
            var scale = xf.Basis.Scale;
            if (Mathf.Min(scale.X, Mathf.Min(scale.Y, scale.Z)) < 1e-4f) continue;
            var grow = new Vector3(PickMargin / scale.X, PickMargin / scale.Y, PickMargin / scale.Z);
            var inv = xf.AffineInverse();
            float t = UnitPick.RayBox(inv * from, inv.Basis * dir, box.Position - grow, box.End + grow);
            if (t >= 0f && (best < 0f || t < best)) best = t;
        }
        return best;
    }
}

/// <summary>0.40: ray tests of the unit picking.</summary>
public static class UnitPick
{
    /// <summary>Entry distance of a ray into an axis-aligned box (0 when it starts inside), or -1.</summary>
    public static float RayBox(Vector3 from, Vector3 dir, Vector3 min, Vector3 max)
    {
        float t0 = 0f, t1 = float.MaxValue;
        for (int i = 0; i < 3; i++)
        {
            float o = from[i], d = dir[i];
            if (Mathf.Abs(d) < 1e-9f)
            {
                if (o < min[i] || o > max[i]) return -1f;
                continue;
            }
            float a = (min[i] - o) / d, b = (max[i] - o) / d;
            if (a > b) (a, b) = (b, a);
            t0 = Mathf.Max(t0, a);
            t1 = Mathf.Min(t1, b);
            if (t0 > t1) return -1f;
        }
        return t0;
    }

    /// <summary>Distance along a ray (normalised direction) where it passes an upright figure (capsule on its feet), or -1.</summary>
    public static float RayFigure(Vector3 from, Vector3 dir, Vector3 feet, float height, float radius)
    {
        Vector3 low = feet + new Vector3(0f, radius, 0f), high = feet + new Vector3(0f, Mathf.Max(radius + 0.01f, height - radius), 0f);
        var p = Geometry3D.GetClosestPointsBetweenSegments(from, from + dir * 1000f, low, high);
        return p[0].DistanceTo(p[1]) <= radius ? Mathf.Max(0f, (p[0] - from).Dot(dir) - radius) : -1f;
    }
}
