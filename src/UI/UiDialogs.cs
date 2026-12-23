using Godot;

namespace Gnomeworks.UI;

/// <summary>
/// 0.38 (user: a long notice could not be scrolled and its button was off screen): text in a dialog that can grow
/// (notices, errors, lists of problems) goes into a <see cref="BoundedScroll"/>. It is as high as its content but never
/// higher than a share of the visible height, and never so high that the dialog's buttons below it leave the screen;
/// beyond that it scrolls (mouse wheel, scroll bar, keys while focused). Works in UI units, so at every UI scale.
/// </summary>
public static class UiDialogs
{
    /// <summary>Default share of the visible height a dialog's text area may take.</summary>
    public const float TextShare = 0.55f;
    /// <summary>Room (UI units) kept free above and below a dialog panel.</summary>
    public const float ScreenRoom = 24;

    /// <summary>Wraps <paramref name="content"/> (e.g. an autowrapped label or a column of them) in a bounded scroll area.</summary>
    public static BoundedScroll Scroll(Control content, float share = TextShare)
    {
        var s = new BoundedScroll { Share = share };
        s.SetContent(content);
        return s;
    }

    /// <summary>An autowrapped label for growing text, already inside a bounded scroll area; returns the area.</summary>
    public static BoundedScroll ScrollText(Label label, float share = TextShare)
    {
        label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        return Scroll(label, share);
    }

    /// <summary>True if <paramref name="c"/> is visible and lies fully inside the visible rect (tests).</summary>
    public static bool InView(Control c)
    {
        if (c == null || !c.IsVisibleInTree()) return false;
        var view = c.GetViewportRect().Grow(0.5f);
        return view.Encloses(c.GetGlobalRect());
    }
}

/// <summary>
/// 0.38: vertical scroll area that is as high as its content, at most <see cref="Share"/> of the visible height and
/// at most what is left after the rest of its dialog panel (the first PanelContainer above it) and a screen margin.
/// </summary>
public partial class BoundedScroll : ScrollContainer
{
    /// <summary>Share of the visible height the area may take.</summary>
    public float Share { get; set; } = UiDialogs.TextShare;
    /// <summary>Smallest height when content is present (two lines stay readable even on tiny screens).</summary>
    public float MinHeight { get; set; } = 48;
    /// <summary>0.45: a control in the same row that does not scroll; the area is at least as high.</summary>
    public Control Beside { get; set; }

    /// <summary>0.49: the panel stays below the resource bar.</summary>
    public bool BelowBar { get; set; }

    Control _content;

    public BoundedScroll()
    {
        HorizontalScrollMode = ScrollMode.Disabled;
        // The bar keeps its place while it is hidden: otherwise it narrows the text, the text wraps into more lines, needs
        // the bar again, and a window whose content just fits jumps left and right.
        VerticalScrollMode = ScrollMode.Reserve;
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        FollowFocus = true;
        MouseFilter = MouseFilterEnum.Stop;
    }

    public Control Content => _content;

    public void SetContent(Control content)
    {
        if (_content != null) RemoveChild(_content);
        _content = content;
        if (content == null) return;
        content.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        AddChild(content);
        Visible = content.Visible;
        Fit();
    }

    /// <summary>True if the content is higher than the area (a scroll bar is shown).</summary>
    public bool Scrolls => _content != null && _content.GetCombinedMinimumSize().Y > Size.Y + 1;

    /// <summary>True if the end of the content is visible.</summary>
    public bool AtEnd => _content == null || ScrollVertical + Size.Y >= _content.GetCombinedMinimumSize().Y - 2;

    public override void _Process(double delta)
    {
        // Hidden content (an error label that is off) hides the area too, so it takes no room in its column.
        bool show = _content != null && _content.Visible;
        if (Visible != show) Visible = show;
        if (show && IsVisibleInTree()) Fit();
    }

    /// <summary>Sets the height for the current content, screen and panel.</summary>
    public void Fit()
    {
        if (_content == null || !IsInsideTree()) return;
        float want = _content.GetCombinedMinimumSize().Y;
        float screenH = GetViewportRect().Size.Y;
        float max = screenH * Share;
        float beside = Beside is { Visible: true } ? Beside.GetCombinedMinimumSize().Y : 0;
        // The rest of the dialog (title, buttons, margins) must stay on screen below and above the area.
        if (FindPanel() is { } panel)
        {
            float rest = Mathf.Max(0, panel.GetCombinedMinimumSize().Y - Mathf.Max(CustomMinimumSize.Y, beside));
            max = Mathf.Min(max, screenH - Mathf.Max(2 * UiDialogs.ScreenRoom, BelowBar ? WindowPlacement.BarBottom(this) + 8 : 0) - rest);
        }
        float h = Mathf.Max(Mathf.Min(want, Mathf.Max(MinHeight, beside)), Mathf.Min(want, max));
        h = Mathf.Ceil(h); // never a fraction too low, that alone would show the bar
        if (Mathf.Abs(CustomMinimumSize.Y - h) > 0.5f) CustomMinimumSize = new Vector2(CustomMinimumSize.X, h);
    }

    PanelContainer FindPanel()
    {
        for (Node n = GetParent(); n != null; n = n.GetParent())
            if (n is PanelContainer p) return p;
        return null;
    }
}
