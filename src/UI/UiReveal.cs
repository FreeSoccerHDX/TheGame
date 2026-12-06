using Godot;

namespace ModularSandbox.UI;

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
            int v0 = scroll.ScrollVertical, h0 = scroll.ScrollHorizontal;
            scroll.EnsureControlVisible(c);
            // the children move by the scroll change on the next layout pass: shift the rectangle by it right away
            rect.Position += new Vector2(h0 - scroll.ScrollHorizontal, v0 - scroll.ScrollVertical);
        }
        return rect;
    }
}
