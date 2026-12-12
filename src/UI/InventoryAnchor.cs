using Godot;

namespace ModularSandbox.UI;

/// <summary>
/// 0.38 (user: "das Inventar sollte immer rechts an der gleichen Stelle auftauchen"): the one place of the player's
/// inventory panel. Whatever opens it (E with the hero half, a store, chest, station, machine, the village window,
/// crafting, a portal), the panel stands at the right edge with the same top, width and height; the other window goes
/// left of it (WindowPlacement.CenterAvoiding, StorageWindow.Place, HeroInventoryDock). All in UI units, so it is the
/// same at every UI scale and resolution relative to the visible rect.
/// </summary>
public static class InventoryAnchor
{
    /// <summary>Distance (UI units) from the right screen edge.</summary>
    public const float RightMargin = 24;
    /// <summary>Fixed panel width: the slot grid (6 × 72 + gaps + margins = 498) with a little room; the header fits in every mode.</summary>
    public const float Width = 500;
    /// <summary>Panel height on big screens (the hero half of the E window has the same height).</summary>
    public const float Height = 760;
    /// <summary>Room kept free above and below together on small screens (the resource bar at the top stays visible).</summary>
    public const float VerticalRoom = 112;

    /// <summary>The panel's rectangle for a visible rect of <paramref name="screen"/> and the panel's content minimum size.</summary>
    public static Rect2 For(Vector2 screen, Vector2 contentMin)
    {
        float w = Mathf.Max(Width, contentMin.X);
        float h = Mathf.Min(Height, screen.Y - VerticalRoom);
        h = Mathf.Max(h, contentMin.Y);
        float top = Mathf.Max(8f, Mathf.Round((screen.Y - h) * 0.45f));
        float left = Mathf.Round(screen.X - RightMargin - w);
        return new Rect2(left, top, w, h);
    }
}
