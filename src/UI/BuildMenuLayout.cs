using System;
using System.Linq;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

// Place and width of the build menu, and the line that says what pays for the chosen building.
// - The open inventory keeps its place at the right edge: the menu takes the room left of it, with fewer cards in a row
//   when the screen is narrow, so the two never overlap.
// - "3 Äste je Meter · aus Lager: 75 · Inventar: 0" for the chosen building (0.54: no line while none is chosen).
public partial class BuildMenu
{
    const int MaxColumns = 8, BesideColumns = 7, CardGap = 6, PanelMargins = 24, ScrollBar = 12;
    /// <summary>Kept free at the top of the screen (the resource bar) above the menu and the panel of the selection.</summary>
    const float TopRoom = 48, LeastCardHeight = 84;

    /// <summary>Rectangle of the open inventory panel (empty = closed); set by the HUD.</summary>
    public Func<Rect2> InventoryRect { get; set; }

    Label _payLine;
    readonly ScrollContainer _cardScroll = new() { Name = "CardScroll", HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, FollowFocus = true };
    int _widestTab = 1;

    /// <summary>What pays for the chosen building, as shown ("" while closed; tests).</summary>
    public string PayText => _payLine?.IsVisibleInTree() == true || _slimPay?.IsVisibleInTree() == true ? _payLine.Text : "";
    /// <summary>Cards in one row (tests).</summary>
    public int Columns => _cards.Columns;

    void BuildPayLine(Container col)
    {
        _payLine = CraftingStyle.Text("", 13, UiTheme.AccentHover);
        _payLine.Name = "PayLine";
        _payLine.Visible = false;
        _payLine.AutowrapMode = TextServer.AutowrapMode.WordSmart; // 0.49: never cut
        _payLine.CustomMinimumSize = new Vector2(200, 0);
        col.AddChild(_payLine);
        UpdatePayLine();
    }

    bool PayShown(string text) => text.Length > 0 && Current != Mode.Remove && !_slim.Visible;

    PaySource Purse => BuildRules.Purse(_session?.Inventory, Stock);

    void UpdatePayLine()
    {
        if (_payLine == null) return;
        bool chosen = Current == Mode.Place && _selected != null && _session != null;
        string text = chosen ? PayRules.SourceText(_selected.Cost, Purse, WayRules.IsStrip(_selected) ? "Feld" : WayRules.IsLine(_selected) ? "Meter" : null)
            : "";
        _payLine.Visible = PayShown(text);
        if (_payLine.Text == text) return;
        _payLine.Text = _slimPay.Text = text;
        var color = !chosen ? UiTheme.TextDim : BuildRules.CanAfford(_selected, _session.Inventory, Stock) ? UiTheme.AccentHover : CraftingStyle.Missing;
        _payLine.AddThemeColorOverride("font_color", color);
        _slimPay.AddThemeColorOverride("font_color", color);
    }

    /// <summary>"4 m · 12 Äste aus dem Lager": the first line beside the mouse while a line is drawn (null = nothing would be built).</summary>
    string LinePayHint(int ok) => ok <= 0 || _selected == null ? null
        : $"{(WayRules.IsStrip(_selected) ? Plural.Text(ok, "{0} Feld", "{0} Felder") : $"{ok} m")} · {PayRules.PaidText(_selected.Cost, Purse, ok)}";

    /// <summary>The open chest or building window (empty = none; set by Hud).</summary>
    public Func<Rect2> WindowRect { get; set; }
    /// <summary>Narrowest room a panel of selected units still fits into (it wraps into two rows).</summary>
    const float LeastPanelRoom = 560f;

    /// <summary>The panels of the selected workers, soldiers and ships stand directly above the open menu and slide down when it closes.</summary>
    void PlaceUnitPanels()
    {
        if (_world == null || !IsInstanceValid(_world) || _world.Units is not { } units || !IsInstanceValid(units)) return;
        var (left, right) = InventoryAnchor.MenuRoom(GetViewportRect().Size, InventoryRect?.Invoke() ?? new Rect2());
        // 0.49: a chest window that ends just above the menu stands where the panel would: the panel ends beside it.
        var window = WindowRect?.Invoke() ?? new Rect2();
        if (window.Size.X > 0 && PanelRect.Size.Y > 0 && window.End.Y > PanelRect.Position.Y - Mathf.Max(units.Panel?.Slide.Taken ?? 0, units.ShipPanel?.Slide.Taken ?? 0)
            && window.Position.X - InventoryAnchor.Gap - left >= LeastPanelRoom) right = Mathf.Min(right, window.Position.X - InventoryAnchor.Gap);
        units.Panel?.Slide.Set(PanelRect, left, right);
        units.ShipPanel?.Slide.Set(PanelRect, left, right);
    }

    /// <summary>Fits the panel into the room beside the inventory (every frame: window size, UI scale and the inventory change).</summary>
    void LayOut()
    {
        if (!IsInsideTree()) return;
        var screen = GetViewportRect().Size;
        var (left, right) = InventoryAnchor.MenuRoom(screen, InventoryRect?.Invoke() ?? new Rect2());
        // 0.49: right of the hero's bars where enough cards fit there (else it covers them and they hide, HudLayout).
        float beside = HudLayout.BarsRight + BottomSlide.Gap;
        if (!_slim.Visible && right - beside >= PanelMargins + ScrollBar + BesideColumns * (BuildCard.CardWidth + CardGap)) left = Mathf.Max(left, beside);
        // 0.49: the slim row stands beside the bars of the hero while there is room for it.
        if (_slim.Visible && right - HudLayout.BarsRight > LeastSlimRoom)
            left = Mathf.Max(left, HudLayout.BarsRight + 8);
        float room = right - left;
        int columns = Math.Clamp((int)((room - PanelMargins - ScrollBar + CardGap) / (BuildCard.CardWidth + CardGap)), 1, MaxColumns);
        // Same width for every tab (the widest one), so switching does not move the panel.
        int shown = Math.Min(_widestTab, columns);
        var min = new Vector2(shown * BuildCard.CardWidth + (shown - 1) * CardGap, 0);
        if (_cards.Columns != columns) _cards.Columns = columns;
        if (_cards.CustomMinimumSize != min) _cards.CustomMinimumSize = min;
        LayOutSlim(room - PanelMargins); // 0.49
        // All rows, or as many as fit under the resource bar together with the panel of the selected units; the rest scrolls.
        float want = _cards.GetCombinedMinimumSize().Y, others = _panel.GetCombinedMinimumSize().Y - _cardScroll.GetCombinedMinimumSize().Y;
        var units = _world != null && IsInstanceValid(_world) ? _world.Units : null;
        float above = units == null ? 0 : Mathf.Max(units.Panel?.Slide.Taken ?? 0, units.ShipPanel?.Slide.Taken ?? 0);
        float height = Mathf.Min(want, Mathf.Max(LeastCardHeight, Mathf.Floor(screen.Y - BottomOffset - TopRoom - above - others)));
        var area = new Vector2(min.X + (height < want ? ScrollBar : 0), height);
        if (_cardScroll.CustomMinimumSize != area) _cardScroll.CustomMinimumSize = area;
        float w = _panel.GetCombinedMinimumSize().X;
        float shift = Mathf.Round(Mathf.Clamp(screen.X * 0.5f, left + w * 0.5f, Mathf.Max(left + w * 0.5f, right - w * 0.5f)) - screen.X * 0.5f);
        if (_panel.OffsetLeft == shift && _panel.OffsetRight == shift) return;
        _panel.OffsetLeft = _panel.OffsetRight = shift; // the size follows the content by itself, the lower edge stays
    }
}
