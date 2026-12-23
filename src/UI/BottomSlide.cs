using Godot;

namespace Gnomeworks.UI;

/// <summary>
/// Place of a panel at the bottom centre of the screen (selected workers, soldiers, ships): above the hint bar, or directly
/// above the open build menu; it slides between the two. Beside the open inventory it uses the room left of it. The build
/// menu reports the places every frame (BuildMenuLayout.cs).
/// </summary>
public sealed class BottomSlide
{
    /// <summary>Lower edge over the hint bar (from the bottom of the screen) and the gap to the build menu.</summary>
    public const float Rest = -62f, Gap = 6f;
    /// <summary>Right edge of the hero's bars in the bottom left corner (health, food, water).</summary>
    public const float BarsRight = 373f;
    /// <summary>Seconds of the slide.</summary>
    public const float Seconds = 0.18f;

    Rect2 _menu;
    Vector2 _room;
    float _from = Rest, _to = Rest, _t = 1f;

    /// <summary>The open build menu (empty = closed) and the left and right limit of the room for the panel.</summary>
    public void Set(Rect2 menu, float left, float right) => (_menu, _room) = (menu, new Vector2(left, right));

    /// <summary>The panel stands at its place (no slide running; tests).</summary>
    public bool Settled => _t >= 1f;
    /// <summary>Width the panel may use (0 = not known yet).</summary>
    public float Room => _room.Y - (_menu.Size.Y > 0 ? _room.X : Mathf.Max(_room.X, BarsRight)); // 0.49: right of the hero's bars at rest

    /// <summary>Height the shown panel takes above the menu, with the gap (0 = hidden).</summary>
    public float Taken { get; private set; }

    public void Step(PanelContainer panel, double delta)
    {
        Taken = panel.Visible ? panel.GetCombinedMinimumSize().Y + Gap : 0f;
        var screen = panel.GetViewportRect().Size;
        float want = _menu.Size.Y > 0 ? _menu.Position.Y - Gap - screen.Y : Rest;
        if (!Mathf.IsEqualApprox(want, _to))
        {
            (_from, _to, _t) = (panel.OffsetBottom, want, 0f);
            if (!panel.Visible) _t = 1f; // nobody sees it: no slide when it appears
        }
        _t = Mathf.Min(1f, _t + (float)delta / Seconds);
        float ease = 1f - (1f - _t) * (1f - _t);
        float y = Mathf.Round(Mathf.Lerp(_from, _to, ease));
        float shift = 0f;
        if (Room > 0)
        {
            // At rest right of the hero's bars, as long as the right limit allows it.
            float half = panel.GetCombinedMinimumSize().X * 0.5f;
            float centre = _menu.Size.Y > 0 ? _menu.GetCenter().X : Mathf.Max(screen.X * 0.5f, BarsRight + half);
            shift = Mathf.Round(Mathf.Max(_room.X + half, Mathf.Min(centre, _room.Y - half)) - screen.X * 0.5f);
        }
        if (panel.OffsetBottom == y && panel.OffsetLeft == shift && panel.OffsetRight == shift) return;
        panel.OffsetTop = panel.OffsetBottom = y;
        panel.OffsetLeft = panel.OffsetRight = shift; // the size follows the content by itself
    }
}
