using System;
using Gnomeworks.Game;

namespace Gnomeworks.CoreTests;

/// <summary>0.54: window and inventory side by side, both on the screen.</summary>
public static class InventoryPair54Tests
{
    public static void Register(Action<string, Action> add)
    {
        add("inventorypair54: both on the screen, apart and centred for every window size", Fits);
        add("inventorypair54: slots shrink before the window does", SlotsFirst);
    }

    static (float, float) Bag(float slot) => (Math.Max(slot * 6 + 66, slot == 72 ? 500 : 0), slot * 4 + 134);

    static void True(bool ok, string text)
    {
        if (!ok) throw new Exception(text);
    }

    static void Fits()
    {
        foreach (var (sw, sh) in new[] { (1280f, 720f), (1280f, 750f), (1600f, 900f), (2560f, 1440f) })
        foreach (float left in new[] { 8f, 476f })
        foreach (float w in new[] { 300f, 704f, 862f, 1100f })
        foreach (float h in new[] { 200f, 430f, 652f })
        foreach (bool aside in new[] { false, true })
        {
            var p = InventoryPairRules.Place(sw, sh, left, 60, w, h, Bag, aside ? 56 : null, 24);
            string at = $"{sw}x{sh} left {left} window {w}x{h} aside {aside}: {p}";
            True(p.WindowX >= left && p.WindowY >= InventoryPairRules.Edge, "off the left or top edge: " + at);
            True(p.WindowX + w * p.Scale + InventoryPairRules.Gap <= p.BagX + 0.01f, "covers the inventory: " + at);
            True(p.BagX + p.BagW <= sw - InventoryPairRules.Edge + 1.01f, "inventory off the right edge: " + at);
            True(p.WindowY + h * p.Scale <= sh - 7 && p.BagY + p.BagH <= sh - 7, "off the lower edge: " + at);
            if (!aside && left <= InventoryPairRules.Edge) True(Math.Abs(p.WindowX - (sw - p.BagX - p.BagW)) <= 2.01f, "not centred: " + at);
        }
    }

    static void SlotsFirst()
    {
        True(InventoryPairRules.Place(1600, 900, 8, 60, 862, 652, Bag) is { Slot: 72, Scale: 1f }, "normal slots at 1600");
        True(InventoryPairRules.Place(1280, 720, 8, 60, 862, 652, Bag) is { Slot: < 72, Scale: 1f }, "smaller slots at 1280, the window stays");
        True(InventoryPairRules.Place(1280, 720, 8, 60, 1100, 652, Bag) is { Slot: 48, Scale: < 1f }, "a very wide window is drawn smaller");
    }
}
