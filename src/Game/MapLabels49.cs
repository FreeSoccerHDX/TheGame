using System;
using System.Collections.Generic;
using System.Linq;

namespace Gnomeworks.Game;

/// <summary>
/// 0.49: where the names on the map go. Every name tries the right, left, upper and lower side of its marker; one that would
/// lie on another name or marker is left out (it shows while the mouse is on its marker). Names of a higher priority are
/// placed first. Pure geometry (pixels), so the rule tests check it without a screen.
/// </summary>
public static class MapLabelRules
{
    /// <summary>A marker with a name: its centre, its radius, the size of the name's plate and its priority.</summary>
    public readonly record struct Spot(float X, float Y, float Radius, float W, float H, int Priority);
    public readonly record struct Box(float X, float Y, float W, float H)
    {
        public bool Hits(Box o, float gap = 0f) => X < o.X + o.W + gap && o.X < X + W + gap && Y < o.Y + o.H + gap && o.Y < Y + H + gap;
    }

    const float Side = 4f, Gap = 2f;

    /// <summary>The plate of every spot, null = left out. <paramref name="hovered"/> (-1 = none) always gets one, even over others.</summary>
    public static Box?[] Place(IReadOnlyList<Spot> spots, int hovered, float width, float height)
    {
        var result = new Box?[spots.Count];
        var taken = new List<Box>();
        var order = Enumerable.Range(0, spots.Count).OrderBy(i => i == hovered ? 0 : 1).ThenByDescending(i => spots[i].Priority).ThenBy(i => i);
        foreach (int i in order)
        {
            var s = spots[i];
            foreach (var box in Sides(s))
            {
                bool outside = box.X < 0 || box.Y < 0 || box.X + box.W > width || box.Y + box.H > height;
                if (outside || taken.Any(t => t.Hits(box, Gap)) || OnMarker(spots, i, box)) continue;
                result[i] = box;
                break;
            }
            if (result[i] == null && i == hovered) result[i] = Inside(Sides(s).First(), width, height);
            if (result[i] is { } placed) taken.Add(placed);
        }
        return result;
    }

    static IEnumerable<Box> Sides(Spot s)
    {
        yield return new Box(s.X + s.Radius + Side, s.Y - s.H / 2, s.W, s.H);
        yield return new Box(s.X - s.Radius - Side - s.W, s.Y - s.H / 2, s.W, s.H);
        yield return new Box(s.X - s.W / 2, s.Y - s.Radius - Side - s.H, s.W, s.H);
        yield return new Box(s.X - s.W / 2, s.Y + s.Radius + Side, s.W, s.H);
    }

    static bool OnMarker(IReadOnlyList<Spot> spots, int own, Box box)
    {
        for (int i = 0; i < spots.Count; i++)
        {
            var o = spots[i];
            if (i != own && new Box(o.X - o.Radius, o.Y - o.Radius, 2 * o.Radius, 2 * o.Radius).Hits(box)) return true;
        }
        return false;
    }

    static Box Inside(Box b, float width, float height) =>
        b with { X = Math.Clamp(b.X, 0, Math.Max(0, width - b.W)), Y = Math.Clamp(b.Y, 0, Math.Max(0, height - b.H)) };

    /// <summary>The marker under a point (nearest within its radius + 4 px), -1 = none.</summary>
    public static int At(IReadOnlyList<Spot> spots, float x, float y)
    {
        int best = -1;
        double bestD = double.MaxValue;
        for (int i = 0; i < spots.Count; i++)
        {
            double d = Math.Sqrt((spots[i].X - x) * (spots[i].X - x) + (spots[i].Y - y) * (spots[i].Y - y));
            if (d > Math.Max(8f, spots[i].Radius) + 4f || d >= bestD) continue;
            best = i;
            bestD = d;
        }
        return best;
    }
}
