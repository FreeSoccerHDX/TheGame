using Godot;
using Gnomeworks.World;

namespace Gnomeworks.UI;

/// <summary>
/// Hover tooltip next to the mouse cursor (what is under it and what a click does) and a work
/// progress bar above the hint bar while gathering. Water under the cursor („Wasser – Rechtsklick:
/// Trinken“) is shown whenever nothing else is: the game hides the tooltip when there is no
/// tree, rock or pile, and <see cref="HideHover"/> then asks the local player character. The same
/// way a building under the cursor („Kiste – öffnen“, in the build menu's remove mode
/// „Kiste – abreißen“) is shown (stage 20).
/// </summary>
/// <remarks>Full-screen overlay that ignores the mouse everywhere.</remarks>
public partial class InteractionPanel : Control
{
    const float CursorOffset = 18;
    const float EdgeMargin = 8;
    /// <summary>Distance of the work bar's bottom edge from the screen bottom (clears the hint bar).</summary>
    const float WorkBarBottom = 64;

    readonly PanelContainer _hover;
    readonly Label _title;
    readonly Label _detail;
    readonly PanelContainer _work;
    readonly Label _workLabel;
    readonly ProgressBar _workBar;
    bool _hoverWanted;

    /// <summary>Hides the hover tooltip while true (the Hud sets it while the pointer is over the inventory).</summary>
    public bool HoverSuppressed { get; set; }
    /// <summary>0.49: places the card must not cover (the panels of the selection; Main).</summary>
    public System.Func<System.Collections.Generic.IEnumerable<Rect2>> KeepClear { get; set; }

    /// <summary>Test hook: position used instead of the mouse cursor.</summary>
    internal Vector2? PointerOverride { get; set; }

    public bool HoverVisible => _hover.Visible;
    public bool WorkVisible => _work.Visible;

    public InteractionPanel()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;

        // Work bar: centred above the bottom hint bar.
        _work = new PanelContainer { Name = "Work", MouseFilter = MouseFilterEnum.Ignore, Visible = false };
        _work.AddThemeStyleboxOverride("panel", UiTheme.Box(UiTheme.Overlay, 8, new Color(1, 1, 1, 0.07f), 1, 16, 9));
        _work.SetAnchorsPreset(LayoutPreset.CenterBottom);
        _work.GrowHorizontal = GrowDirection.Both;
        _work.GrowVertical = GrowDirection.Begin;
        _work.OffsetTop = _work.OffsetBottom = -WorkBarBottom;
        AddChild(_work);
        var wv = UiTheme.VBox(7);
        wv.MouseFilter = MouseFilterEnum.Ignore;
        _work.AddChild(wv);
        _workLabel = UiTheme.Label("", 16, UiTheme.Text, bold: true);
        _workLabel.HorizontalAlignment = HorizontalAlignment.Center;
        _workLabel.MouseFilter = MouseFilterEnum.Ignore;
        wv.AddChild(_workLabel);
        _workBar = UiTheme.WorkBar(300, 10);
        wv.AddChild(_workBar);

        // Hover tooltip: follows the cursor.
        _hover = new PanelContainer { Name = "Hover", MouseFilter = MouseFilterEnum.Ignore, Visible = false };
        _hover.AddThemeStyleboxOverride("panel",
            UiTheme.Shadowed(UiTheme.Box(UiTheme.Overlay with { A = 0.9f }, 7, new Color(1, 1, 1, 0.09f), 1, 12, 7), 8, 0.3f));
        AddChild(_hover);
        var hv = UiTheme.VBox(1);
        hv.MouseFilter = MouseFilterEnum.Ignore;
        _hover.AddChild(hv);
        _title = UiTheme.Label("", 16, UiTheme.Text, bold: true);
        _title.MouseFilter = MouseFilterEnum.Ignore;
        hv.AddChild(_title);
        _detail = UiTheme.Label("", 14, UiTheme.TextDim);
        _detail.MouseFilter = MouseFilterEnum.Ignore;
        hv.AddChild(_detail);
    }

    /// <param name="blocked">true shows the detail in a warning colour (e.g. "Benötigt eine Axt").</param>
    public void ShowHover(string title, string detail, bool blocked)
    {
        _title.Text = title ?? "";
        _title.Visible = _title.Text != "";
        _detail.Text = Lines(detail);
        _detail.Visible = _detail.Text != "";
        _detail.AddThemeColorOverride("font_color", blocked ? UiTheme.Warning : UiTheme.TextDim);
        _hoverWanted = _title.Visible || _detail.Visible;
        _hover.ResetSize();
        UpdateHover();
    }

    /// <summary>0.34: the hover detail is multi-line like an item tooltip: every " · " part gets its own line.</summary>
    public static string Lines(string detail) => (detail ?? "").Replace(" · ", "\n");

    /// <summary>The shown detail text (tests).</summary>
    public string DetailText => _detail.Visible ? _detail.Text : "";

    public void HideHover()
    {
        if (ShowPlayerHover()) return;
        _hoverWanted = false;
        _hover.Visible = false;
    }

    /// <summary>
    /// Shows the hover of the local player character if it points at water (stage 19) or at a
    /// building (stage 20) – the game only passes trees, rocks and piles itself.
    /// </summary>
    bool ShowPlayerHover()
    {
        if (!IsInsideTree()) return false;
        if (GetTree().GetFirstNodeInGroup(PlayerCharacter.LocalGroup) is not PlayerCharacter p) return false;
        if (!p.IsInsideTree() || p.IsQueuedForDeletion() || !p.InputEnabled) return false;
        bool water = p.HoverWater && !p.IsDrinking;
        bool building = p.HoverBuilding != null && p.UseTarget != p.HoverBuilding;
        bool sapling = p.HoverSapling != null && p.PullTarget != p.HoverSapling;
        bool place = p.HoverPlace != null || p.HoverShip != null || p.HoverFoe != null; // cave mouths, ships, enemies
        if (!water && !building && !sapling && !place) return false;
        ShowHover(p.HoverTitle, p.HoverDetail, p.HoverBlocked);
        return true;
    }

    public void ShowWork(string label, float progress)
    {
        _workLabel.Text = label ?? "";
        _workLabel.Visible = _workLabel.Text != "";
        _workBar.Value = Mathf.Clamp(progress, 0f, 1f);
        // Size follows the minimum size (zero-size offsets + grow both), so it stays centred.
        _work.Visible = true;
        PlaceWork();
    }

    bool _workAtPlace;

    /// <summary>0.36: the work bar stands above the sapling while the hero pulls one (else centred above the hotbar).</summary>
    public bool WorkAtPlace => _work.Visible && _workAtPlace;
    /// <summary>0.36: the work bar's screen rectangle (tests).</summary>
    public Rect2 WorkRect => _work.Visible ? _work.GetGlobalRect() : new Rect2();

    void PlaceWork()
    {
        Vector2 at = default;
        bool place = IsInsideTree() && GetTree().GetFirstNodeInGroup(PlayerCharacter.LocalGroup) is PlayerCharacter p
                     && p.IsInsideTree() && p.PullBarScreen(out at);
        _workBar.CustomMinimumSize = new Vector2(place ? 150 : 300, _workBar.CustomMinimumSize.Y); // a small bar at the sapling
        _workLabel.AddThemeFontSizeOverride("font_size", place ? 14 : 16);
        if (place)
        {
            _work.Size = Vector2.Zero;
            var size = _work.GetCombinedMinimumSize();
            var screen = GetViewportRect().Size;
            var pos = at / Mathf.Max(0.01f, GetGlobalTransform().Scale.X) - new Vector2(size.X * 0.5f, size.Y);
            pos.X = Mathf.Clamp(pos.X, EdgeMargin, Mathf.Max(EdgeMargin, screen.X - size.X - EdgeMargin));
            pos.Y = Mathf.Clamp(pos.Y, EdgeMargin, Mathf.Max(EdgeMargin, screen.Y - size.Y - EdgeMargin));
            _work.SetAnchorsPreset(LayoutPreset.TopLeft);
            _work.Size = size;
            _work.Position = pos.Round();
            _workAtPlace = true;
        }
        else if (_workAtPlace)
        {
            _workAtPlace = false;
            _work.SetAnchorsPreset(LayoutPreset.CenterBottom);
            _work.GrowHorizontal = GrowDirection.Both;
            _work.GrowVertical = GrowDirection.Begin;
            _work.OffsetLeft = _work.OffsetRight = 0;
            _work.OffsetTop = _work.OffsetBottom = -WorkBarBottom;
        }
        if (place) return;
        // 0.49: above the hotbar of the first person and the name over it, not behind them.
        float bottom = GetParent()?.GetNodeOrNull<GearHotbar>("GearHotbar") is { Shown: true } bar ? GetViewportRect().Size.Y - bar.GetGlobalRect().Position.Y + 30f : WorkBarBottom;
        if (_work.OffsetBottom != -bottom) _work.OffsetTop = _work.OffsetBottom = -bottom;
    }

    public void HideWork() => _work.Visible = false;

    public override void _Process(double delta)
    {
        using var prof = Gnomeworks.Game.Profiler.Scope("ui"); // 0.15 profiler
        if (_hoverWanted || _hover.Visible) UpdateHover();
    }

    void UpdateHover()
    {
        bool show = _hoverWanted && !HoverSuppressed;
        _hover.Visible = show;
        if (!show) return;

        var mouse = PointerOverride ?? GetGlobalMousePosition();
        var screen = GetViewportRect().Size;
        var size = _hover.Size;
        var pos = mouse + new Vector2(CursorOffset, CursorOffset);
        // Flip to the other side of the cursor near the right/bottom edge, then clamp.
        if (pos.X + size.X > screen.X - EdgeMargin) pos.X = mouse.X - CursorOffset - size.X;
        if (pos.Y + size.Y > screen.Y - EdgeMargin) pos.Y = mouse.Y - CursorOffset - size.Y;
        pos.X = Mathf.Clamp(pos.X, EdgeMargin, Mathf.Max(EdgeMargin, screen.X - size.X - EdgeMargin));
        pos.Y = Mathf.Clamp(pos.Y, EdgeMargin, Mathf.Max(EdgeMargin, screen.Y - size.Y - EdgeMargin));
        // 0.49: above the panel of the selection, never on its buttons.
        if (KeepClear != null)
            foreach (var r in KeepClear())
                if (r.Size.X > 0 && r.Intersects(new Rect2(pos, size))) pos.Y = Mathf.Max(EdgeMargin, r.Position.Y - size.Y - EdgeMargin);
        _hover.GlobalPosition = pos.Round();
    }
}
