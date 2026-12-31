using System;

namespace Gnomeworks.Game;

/// <summary>Where a building window and the inventory beside it stand (UI units); <paramref name="Scale"/> = drawing scale of the window.</summary>
public readonly record struct InventoryPair(float Slot, float Scale, float WindowX, float WindowY, float BagX, float BagY, float BagW, float BagH);

/// <summary>
/// 0.54: the player's inventory always stands at the right edge (the user's wish: it stays there while walking), a window that needs
/// it left of it, both completely on the screen. Too little room: first the slots get smaller, then the window is drawn smaller. Godot-free (CoreTests).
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
    /// <paramref name="bag"/>: size of the inventory panel at a slot size, <paramref name="bagTop"/> and <paramref name="right"/>: its
    /// fixed place (upper edge, distance from the right screen edge). <paramref name="left"/>: left limit (an open crafting window),
    /// <paramref name="top"/>: lower edge of the resource bar. The window touches the inventory and is centred in height;
    /// <paramref name="aside"/> (the build menu is open): it starts at the inventory's height, the menu goes below or beside it.
    /// </summary>
    public static InventoryPair Place(float screenW, float screenH, float left, float top, float winW, float winH, Func<float, (float W, float H)> bag,
        float bagTop, float right, bool aside = false)
    {
        left = Math.Max(left, Edge);
        float room = screenW - right - left, high = screenH - 2 * Edge;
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
        float bagX = screenW - right - bagW, x = MathF.Floor(Math.Max(left, bagX - Gap - winW * scale));
        float last = Math.Max(Edge, screenH - Edge - winH * scale);
        float y = MathF.Round(Math.Clamp(aside ? bagTop : (screenH - winH * scale) / 2, Math.Min(last, Math.Max(Edge, top)), last));
        float bagY = Math.Max(Edge, Math.Min(bagTop, screenH - Edge - bagH));
        return new InventoryPair(slot, scale, x, y, bagX, bagY, bagW, bagH);
    }
}
