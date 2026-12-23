using System;
using System.Collections.Generic;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

/// <summary>Width and display time of texts shown big or only for a moment (age announcement, toasts, feed messages).</summary>
public static class BannerText
{
    /// <summary>Share of the screen width a banner may use.</summary>
    public const float ScreenShare = 0.6f;
    /// <summary>Characters read along the way: only longer texts stay longer, at this many characters a second.</summary>
    const int ShortText = 40;
    const double CharsPerSecond = 22, MaxExtra = 8;

    /// <summary>Width of the longest line of a text on one line each.</summary>
    public static float Natural(Label label, string text) =>
        Mathf.Ceil(label.GetThemeFont("font").GetMultilineStringSize(L.T(text ?? ""), HorizontalAlignment.Left, -1, label.GetThemeFontSize("font_size")).X) + 4f;

    /// <summary>Width of a wrapping label: its text, at most <see cref="ScreenShare"/> of the screen less <paramref name="margins"/>.</summary>
    public static float Width(Label label, string text, float screen, float margins = 0f) =>
        Mathf.Floor(Mathf.Min(Natural(label, text), Mathf.Max(200f, screen * ScreenShare - margins)));

    /// <summary>Seconds a text is shown: <paramref name="least"/>, more for a longer one.</summary>
    public static double Seconds(double least, params string[] texts)
    {
        int n = 0;
        foreach (var t in texts) n += t?.Length ?? 0;
        return least + Math.Clamp((n - ShortText) / CharsPerSecond, 0, MaxExtra);
    }
}

/// <summary>
/// Big centred announcement of a new age: "Neues Zeitalter: Dorf" and the icons of its new buildings; fades out after a few
/// seconds, a click closes it. 0.49: it never covers an open window or the open event card (it waits until they are closed),
/// stands below the raid and age banners, and between the columns of the HUD.
/// </summary>
public partial class AgeAnnouncement : Control
{
    const float SideMargin = 36, Highest = 110;
    /// <summary>0.49: room of the HUD's side columns the banner keeps free (tasks and warnings).</summary>
    const float SideColumn = 336;
    const double FadeSeconds = 1.2;
    public const int MaxIcons = 6;
    /// <summary>Font size of the title; a long name gets a smaller one (0.46) so that it stays on one line inside the frame.</summary>
    const int TitleSize = 42, SmallestTitle = 24, TitleOutline = 10;

    readonly PanelContainer _back;
    readonly Label _title, _sub;
    readonly HBoxContainer _icons;
    double _left;

    public string Text => _title.Text;
    /// <summary>Screen rectangle of the banner (empty while hidden; tests).</summary>
    public Rect2 PanelRect => Visible ? _back.GetGlobalRect() : new Rect2();
    /// <summary>Every line of both texts lies inside the frame (tests).</summary>
    public bool TextInside
    {
        get
        {
            if (!Visible) return false;
            var frame = _back.GetGlobalRect();
            foreach (var l in new[] { _title, _sub })
            {
                if (l.Text == "") continue;
                var r = l.GetGlobalRect();
                var font = l.GetThemeFont("font");
                int size = l.GetThemeFontSize("font_size");
                var text = font.GetMultilineStringSize(L.T(l.Text), HorizontalAlignment.Left, r.Size.X, size);
                if (text.X > frame.Size.X - SideMargin || r.Position.Y < frame.Position.Y || r.Position.Y + text.Y > frame.End.Y || r.Position.X < frame.Position.X || r.End.X > frame.End.X) return false;
            }
            return true;
        }
    }
    /// <summary>0.49: the announcement waits for a window or the event card to close, or for the rally point to be set (tests).</summary>
    public bool Waiting => _left > 0 && !Visible;
    /// <summary>0.49: icons of new buildings shown, and the text of the rest ("+11"; tests).</summary>
    public int IconCount { get; private set; }
    public string MoreIcons { get; private set; } = "";
    public int TitleLines => _title.GetLineCount();
    /// <summary>Seconds the last announcement stands before it fades (tests).</summary>
    public double ShownSeconds { get; private set; }

    public AgeAnnouncement()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        _back = new PanelContainer { MouseFilter = MouseFilterEnum.Stop, MouseDefaultCursorShape = CursorShape.PointingHand, TooltipText = "Klicken: schließen" };
        _back.GuiInput += e =>
        {
            if (e is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left }) return;
            Dismiss();
            _back.AcceptEvent();
        };
        _back.AddThemeStyleboxOverride("panel", UiTheme.Shadowed(UiTheme.Box(new Color(0.04f, 0.07f, 0.09f, 0.88f), 12, new Color(1f, 0.86f, 0.52f, 0.5f), 2, (int)SideMargin, 16), 18, 0.45f));
        _back.SetAnchorsPreset(LayoutPreset.CenterTop);
        _back.GrowHorizontal = GrowDirection.Both;
        _back.OffsetTop = Highest;
        AddChild(_back);
        var col = CraftingStyle.Quiet(UiTheme.VBox(4));
        _back.AddChild(col);
        _title = UiTheme.Outlined(CraftingStyle.Text("", TitleSize, new Color(1f, 0.86f, 0.52f), bold: true), TitleOutline, new Color(0, 0, 0, 0.75f));
        _sub = UiTheme.Outlined(CraftingStyle.Text("", 18, UiTheme.Text), 6, new Color(0, 0, 0, 0.7f));
        foreach (var l in new[] { _title, _sub })
        {
            l.HorizontalAlignment = HorizontalAlignment.Center;
            l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            col.AddChild(l);
        }
        _icons = CraftingStyle.Quiet(UiTheme.HBox(8));
        _icons.Alignment = BoxContainer.AlignmentMode.Center;
        col.AddChild(_icons);
        Visible = false;
    }

    /// <summary>0.49: the announcement of an age: its new buildings as icons (at most <see cref="MaxIcons"/>, then "+11"), else its description.</summary>
    public static AgeAnnouncement ShowAge(Control hud, AgeDef age)
    {
        var buildings = TechRules.BuildingsOfAge(age);
        return Show(hud, $"Neues Zeitalter: {age.Name}", buildings.Count == 0 ? age.Description
            : buildings.Count == 1 ? "Ein neues Gebäude im Baumenü" : $"{buildings.Count} neue Gebäude im Baumenü", buildings);
    }

    /// <summary>Shows the announcement under the HUD (created on first use).</summary>
    public static AgeAnnouncement Show(Control hud, string title, string subtitle, IReadOnlyList<BuildingDef> buildings = null)
    {
        var a = hud.GetNodeOrNull<AgeAnnouncement>("AgeAnnouncement");
        if (a == null)
        {
            a = new AgeAnnouncement { Name = "AgeAnnouncement" };
            hud.AddChild(a);
            HudOrder.BelowWindows(hud, a);
        }
        a.Play(title, subtitle, buildings);
        return a;
    }

    void Play(string title, string subtitle, IReadOnlyList<BuildingDef> buildings)
    {
        _title.Text = title;
        _sub.Text = subtitle ?? "";
        _sub.Visible = _sub.Text.Length > 0;
        FillIcons(buildings);
        Fit();
        ShownSeconds = BannerText.Seconds(4.0, title, subtitle);
        _left = ShownSeconds + FadeSeconds;
        Step(0);
    }

    void FillIcons(IReadOnlyList<BuildingDef> buildings)
    {
        foreach (var c in _icons.GetChildren())
        {
            _icons.RemoveChild(c);
            c.QueueFree();
        }
        int n = buildings?.Count ?? 0;
        IconCount = Math.Min(n, MaxIcons);
        MoreIcons = n > MaxIcons ? $"+{n - MaxIcons}" : "";
        _icons.Visible = n > 0;
        for (int i = 0; i < IconCount; i++)
        {
            var icon = HudIcons.Icon(BuildCard.IconOf(buildings[i]), 48);
            icon.MouseFilter = MouseFilterEnum.Pass; // the click goes on to the banner
            icon.TooltipText = buildings[i].Name;
            _icons.AddChild(icon);
        }
        if (n <= MaxIcons) return;
        var more = CraftingStyle.Text(MoreIcons, 20, UiTheme.TextDim, bold: true);
        more.MouseFilter = MouseFilterEnum.Pass;
        var names = new List<string>();
        for (int i = MaxIcons; i < n; i++) names.Add(buildings[i].Name);
        more.TooltipText = string.Join("\n", names);
        _icons.AddChild(more);
    }

    /// <summary>Closes the announcement (a click on it, tests).</summary>
    public void Dismiss()
    {
        _left = 0;
        Visible = false;
    }

    public override void _Process(double delta)
    {
        if (_left > 0) Step(delta);
    }

    void Step(double delta)
    {
        var hud = GetParent() as Control;
        float top = Mathf.Max(Highest, Mathf.Max(RaidHud.BottomOf(hud), AgeProgressBanner.BottomOf(hud)) + 8f);
        if (!Mathf.IsEqualApprox(_back.OffsetTop, top)) _back.OffsetTop = _back.OffsetBottom = top;
        var size = _back.GetCombinedMinimumSize();
        size.Y = Mathf.Max(size.Y, 160f);
        var area = new Rect2((GetViewportRect().Size.X - size.X) * 0.5f, top, size);
        bool blocked = HudLayout.WindowIn(hud, area) || (EventPanel.Find(hud)?.CardRect ?? new Rect2()).Intersects(area)
            || TroopWindow.PendingRally != 0; // the next click belongs to the ground, not to the banner
        if (Visible == blocked) Visible = !blocked;
        if (blocked) return; // the time stands while it waits
        _left -= delta;
        Modulate = new Color(1, 1, 1, (float)Math.Clamp(_left / FadeSeconds, 0, 1));
        if (_left <= 0) Dismiss();
    }

    /// <summary>The text wraps at 60 % of the screen and between the side columns; a short one keeps a small banner.</summary>
    void Fit()
    {
        float view = GetViewportRect().Size.X;
        float screen = Mathf.Min(view, (view - 2f * SideColumn) / BannerText.ScreenShare); // ScreenShare of it = the room
        int size = TitleSize;
        _title.AddThemeFontSizeOverride("font_size", size);
        while (size > SmallestTitle && BannerText.Natural(_title, _title.Text) + TitleOutline > screen * BannerText.ScreenShare - 2 * SideMargin)
            _title.AddThemeFontSizeOverride("font_size", --size);
        foreach (var l in new[] { _title, _sub })
        {
            var min = new Vector2(BannerText.Width(l, l.Text, screen, 2 * SideMargin), 0);
            if (l.CustomMinimumSize != min) l.CustomMinimumSize = min;
        }
        // The frame starts at nothing and grows around the texts (it kept the size of the text before).
        _back.OffsetLeft = _back.OffsetRight = 0;
        _back.OffsetBottom = _back.OffsetTop;
    }

    public override void _Notification(int what)
    {
        if (what == NotificationResized && Visible) Fit();
    }
}
