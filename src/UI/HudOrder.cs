using Godot;

namespace Gnomeworks.UI;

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

    /// <summary>HUD parts created on demand that would lie over the windows.</summary>
    static readonly string[] LateParts = { "RaidWarning", "CaveHud", "GearHotbar", "Onboard44", "AgeProgress" };

    /// <summary>0.54: names of the HUD parts drawn over the windows (tests: none while the inventory is open).</summary>
    public static System.Collections.Generic.List<string> PartsOverWindows(Control hud)
    {
        var over = new System.Collections.Generic.List<string>();
        foreach (string name in LateParts)
            if (hud?.GetNodeOrNull<Control>(name) is { } part && !IsBelowWindows(hud, part)) over.Add(name);
        return over;
    }

    /// <summary>
    /// 0.54: the inventory opens: the HUD parts go below it, and it goes above an open window that does not use it (research,
    /// troops, trade …). Windows that take items stay above it: its drop zone fills the screen while dragging.
    /// </summary>
    public static void InventoryOnTop(Control hud, InventoryWindow inventory)
    {
        if (hud == null || inventory.GetParent() != hud) return;
        foreach (string name in LateParts) BelowWindows(hud, hud.GetNodeOrNull<Control>(name));
        int top = -1;
        foreach (var c in hud.GetChildren())
            if (c is Control { Visible: true } and INeedsMouse and not (InventoryWindow or StorageWindow or StationWindow or MachineWindow or VillageWindow
                or CharacterWindow or CraftingWindow or BuildMenu or ConfirmPanel or WikiWindow or DebugPanel or EventPanel or ClanPrompt)) top = c.GetIndex();
        if (top > inventory.GetIndex()) hud.MoveChild(inventory, top);
    }

    /// <summary>0.54: draws <paramref name="window"/> after <paramref name="other"/>.</summary>
    public static void After(Control hud, Control window, Control other)
    {
        if (hud == null || window?.GetParent() != hud || other?.GetParent() != hud || window.GetIndex() > other.GetIndex()) return;
        hud.MoveChild(window, other.GetIndex());
    }

    static int FirstWindowIndex(Control hud)
    {
        if (hud is Hud h && h.Build != null && h.Build.GetParent() == hud) return h.Build.GetIndex();
        return hud.GetNodeOrNull<Control>(FirstWindow)?.GetIndex() ?? -1;
    }
}
