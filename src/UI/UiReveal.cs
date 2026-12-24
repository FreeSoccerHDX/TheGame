using Godot;

namespace Gnomeworks.UI;

/// <summary>0.31: screen rectangle of a control after scrolling it into view in every scroll container around it
/// (tests click buttons that a long list may have pushed out of the visible area).</summary>
public static class UiReveal
{
    public static Rect2 Rect(Control c)
    {
        if (c == null || !GodotObject.IsInstanceValid(c) || !c.IsVisibleInTree()) return new Rect2();
        var rect = c.GetGlobalRect();
        for (Node n = c.GetParent(); n != null; n = n.GetParent())
        {
            if (n is not ScrollContainer scroll) continue;
            if (scroll.GetGlobalRect().Encloses(rect)) continue;
            scroll.EnsureControlVisible(c);
            // 0.49: the children move now, not on the next layout pass: a click in this frame would still find them at the old place.
            scroll.Notification((int)Container.NotificationSortChildren);
            rect = c.GetGlobalRect();
        }
        return rect;
    }
}
