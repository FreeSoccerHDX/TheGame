using Godot;

namespace ModularSandbox.UI;

/// <summary>
/// 0.34: drawing and click order inside the HUD. Children later in the tree are drawn on top and get the mouse first,
/// and panels created on demand (the event card with its "Ereignisse" button, the hero's ability bar) used to be
/// appended after the windows, so they covered the inventory. They now go right before the first window (the build
/// menu, then inventory, crafting and storage of the HUD); windows created later are appended after them (on top) anyway.
/// </summary>
public static class HudOrder
{
    /// <summary>Name of the first window child of the HUD (Hud.Build).</summary>
    const string FirstWindow = "Build";

    /// <summary>Moves a HUD element (no window) below every window of the HUD.</summary>
    public static void BelowWindows(Control hud, Control element)
    {
        if (hud == null || element == null || element.GetParent() != hud) return;
        int first = FirstWindowIndex(hud);
        if (first < 0 || element.GetIndex() < first) return;
        hud.MoveChild(element, first);
    }

    /// <summary>True if the element is drawn below every window of the HUD (tests).</summary>
    public static bool IsBelowWindows(Control hud, Control element)
    {
        if (hud == null || element == null || element.GetParent() != hud) return false;
        int first = FirstWindowIndex(hud);
        return first >= 0 && element.GetIndex() < first;
    }

    static int FirstWindowIndex(Control hud)
    {
        if (hud is Hud h && h.Build != null && h.Build.GetParent() == hud) return h.Build.GetIndex();
        return hud.GetNodeOrNull<Control>(FirstWindow)?.GetIndex() ?? -1;
    }
}
