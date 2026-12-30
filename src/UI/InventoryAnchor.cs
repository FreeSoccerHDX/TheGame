using Godot;

namespace Gnomeworks.UI;

/// <summary>
/// The place of the player's inventory panel while no window uses it: alone, with the hero half (E, HeroInventoryDock) or
/// beside crafting it stands at the right edge with the same top and width and is as high as its content. 0.54: a window that
/// takes items stands beside it, both centred as a pair (InventoryPairRules, InventoryWindow.PlaceBeside); with the build menu
/// open the pair stands at the right edge. The build menu goes left of it (<see cref="MenuRoom"/>). All in UI units, so it is the same at every UI scale
/// and resolution relative to the visible rect.
/// </summary>
public static class InventoryAnchor
{
    /// <summary>Distance (UI units) from the right screen edge.</summary>
    public const float RightMargin = 24;
    /// <summary>Fixed panel width: the slot grid (6 × 72 + gaps + margins = 498) with a little room; the header fits in every mode.</summary>
    public const float Width = 500;
    /// <summary>Height of the hero half of the E window on big screens; the top of both halves follows from it.</summary>
    public const float HeroHeight = 760;
    /// <summary>Room kept free above and below the hero half together on small screens (the resource bar at the top stays visible).</summary>
    public const float VerticalRoom = 112;
    /// <summary>Gap between the panel and a window beside it.</summary>
    public const float Gap = 8;

    /// <summary>Top and height of the hero half for a visible rect of <paramref name="screen"/>.</summary>
    public static (float Top, float Height) HeroSpan(Vector2 screen)
    {
        float h = Mathf.Min(HeroHeight, screen.Y - VerticalRoom);
        return (Mathf.Max(8f, Mathf.Round((screen.Y - h) * 0.45f)), h);
    }

    /// <summary>The panel's rectangle for a visible rect of <paramref name="screen"/> and the panel's content minimum size.</summary>
    public static Rect2 For(Vector2 screen, Vector2 contentMin)
    {
        float w = Mathf.Max(Width, contentMin.X);
        float top = Mathf.Max(8f, Mathf.Min(HeroSpan(screen).Top, screen.Y - contentMin.Y - 8f));
        return new Rect2(Mathf.Round(screen.X - RightMargin - w), top, w, contentMin.Y);
    }

    /// <summary>Least room (four cards in a row) the build menu needs left of an open building window.</summary>
    const float MenuLeast = 660;

    /// <summary>The inventory together with a building window left of it, if the build menu still fits beside both; else the inventory alone.</summary>
    public static Rect2 WithWindow(Rect2 inventory, Rect2 window) =>
        window.Size.X <= 0 || window.Position.X - 2 * Gap < MenuLeast ? inventory : inventory.Size.X > 0 ? inventory.Merge(window) : window;

    /// <summary>Left and right limit of the build menu beside the open inventory (<paramref name="inventory"/> empty = whole width).</summary>
    public static (float Left, float Right) MenuRoom(Vector2 screen, Rect2 inventory) =>
        (Gap, inventory.Size.X > 0 ? inventory.Position.X - Gap : screen.X - Gap);
}
