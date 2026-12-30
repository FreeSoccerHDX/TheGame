using System;

namespace Gnomeworks.Game;

/// <summary>Where a building window and the inventory beside it stand (UI units); <paramref name="Scale"/> = drawing scale of the window.</summary>
public readonly record struct InventoryPair(float Slot, float Scale, float WindowX, float WindowY, float BagX, float BagY, float BagW, float BagH);

/// <summary>
/// 0.54: a window that needs the player's inventory and the inventory stand side by side, centred as a pair, both completely
/// on the screen. Too little room: first the slots get smaller, then the window is drawn smaller. Godot-free (CoreTests).
/// </summary>
public static class InventoryPairRules
{
    /// <summary>Least distance from the screen edge, and the gap between window and inventory.</summary>
    public const float Edge = 8, Gap = 12;
    /// <summary>Slot sizes from the normal one down to the smallest.</summary>
    public static readonly float[] Slots = { 72, 66, 60, 54, 48 };
    /// <summary>Below this slot size the header is narrow too.</summary>
    public const float CompactBelow = 66;

    public static float Smallest => Slots[^1];

    /// <summary>
    /// <paramref name="bag"/>: size of the inventory panel at a slot size. <paramref name="left"/>: left limit (an open crafting
    /// window), <paramref name="top"/>: lower edge of the resource bar. <paramref name="asideTop"/> (the build menu is open): the
    /// pair stands at this height at the right edge, <paramref name="asideRight"/> away from it, the menu beside or below it.
    /// </summary>
    public static InventoryPair Place(float screenW, float screenH, float left, float top, float winW, float winH, Func<float, (float W, float H)> bag,
        float? asideTop = null, float asideRight = Edge)
    {
        left = Math.Max(left, Edge);
        float room = screenW - Edge - left, high = screenH - 2 * Edge;
        float slot = Smallest;
        foreach (float s in Slots)
        {
            var b = bag(s);
            if (winW + Gap + b.W > room || b.H > high) continue;
            slot = s;
            break;
        }
        var (bagW, bagH) = bag(slot);
        float scale = 1f;
        if (winW > 0) scale = Math.Min(scale, (room - Gap - bagW) / winW);
        if (winH > 0) scale = Math.Min(scale, high / winH);
        scale = Math.Max(scale, 0.3f);
        float w = MathF.Ceiling(winW * scale), total = w + Gap + bagW;
        float x = asideTop != null ? screenW - asideRight - total : left + (screenW - left - (left > Edge ? Edge : left) - total) / 2;
        x = MathF.Round(Math.Clamp(x, left, Math.Max(left, screenW - Edge - total)));
        float h = Math.Max(winH * scale, bagH), last = Math.Max(Edge, screenH - Edge - h);
        float y = MathF.Round(Math.Clamp(asideTop ?? (screenH - h) / 2, Math.Min(last, Math.Max(Edge, top)), last));
        return new InventoryPair(slot, scale, x, y, x + w + Gap, y, bagW, bagH);
    }
}
