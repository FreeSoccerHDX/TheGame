using System;
using Godot;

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
        Mathf.Ceil(label.GetThemeFont("font").GetMultilineStringSize(text ?? "", HorizontalAlignment.Left, -1, label.GetThemeFontSize("font_size")).X) + 4f;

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

/// <summary>Big centred announcement of a new age: "Neues Zeitalter: Dorf" and what it brings, fades out after a few seconds.</summary>
public partial class AgeAnnouncement : Control
{
    const float SideMargin = 36;

    readonly PanelContainer _back;
    readonly Label _title, _sub;
    Tween _tween;

    public string Text => _title.Text;
    /// <summary>Screen rectangle of the banner (empty while hidden; tests).</summary>
    public Rect2 PanelRect => Visible ? _back.GetGlobalRect() : new Rect2();
    /// <summary>Seconds the last announcement stands before it fades (tests).</summary>
    public double ShownSeconds { get; private set; }

    public AgeAnnouncement()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        _back = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore };
        _back.AddThemeStyleboxOverride("panel", UiTheme.Shadowed(UiTheme.Box(new Color(0.04f, 0.07f, 0.09f, 0.88f), 12, new Color(1f, 0.86f, 0.52f, 0.5f), 2, (int)SideMargin, 16), 18, 0.45f));
        _back.SetAnchorsPreset(LayoutPreset.CenterTop);
        _back.GrowHorizontal = GrowDirection.Both;
        _back.OffsetTop = 110;
        AddChild(_back);
        var col = CraftingStyle.Quiet(UiTheme.VBox(4));
        _back.AddChild(col);
        _title = UiTheme.Outlined(CraftingStyle.Text("", 42, new Color(1f, 0.86f, 0.52f), bold: true), 10, new Color(0, 0, 0, 0.75f));
        _sub = UiTheme.Outlined(CraftingStyle.Text("", 18, UiTheme.Text), 6, new Color(0, 0, 0, 0.7f));
        foreach (var l in new[] { _title, _sub })
        {
            l.HorizontalAlignment = HorizontalAlignment.Center;
            l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            col.AddChild(l);
        }
        Visible = false;
    }

    /// <summary>Shows the announcement under the HUD (created on first use).</summary>
    public static AgeAnnouncement Show(Control hud, string title, string subtitle)
    {
        var a = hud.GetNodeOrNull<AgeAnnouncement>("AgeAnnouncement");
        if (a == null)
        {
            a = new AgeAnnouncement { Name = "AgeAnnouncement" };
            hud.AddChild(a);
        }
        a.Play(title, subtitle);
        return a;
    }

    void Play(string title, string subtitle)
    {
        _title.Text = title;
        _sub.Text = subtitle ?? "";
        Visible = true;
        Fit();
        Modulate = Colors.White;
        ShownSeconds = BannerText.Seconds(4.0, title, subtitle);
        _tween?.Kill();
        _tween = CreateTween();
        _tween.TweenInterval(ShownSeconds);
        _tween.TweenProperty(this, "modulate:a", 0f, 1.2f);
        _tween.TweenCallback(Callable.From(() => Visible = false));
    }

    /// <summary>The text wraps at 60 % of the screen; a short one keeps a small banner.</summary>
    void Fit()
    {
        float screen = GetViewportRect().Size.X;
        foreach (var l in new[] { _title, _sub })
        {
            var min = new Vector2(BannerText.Width(l, l.Text, screen, 2 * SideMargin), 0);
            if (l.CustomMinimumSize != min) l.CustomMinimumSize = min;
        }
    }

    public override void _Notification(int what)
    {
        if (what == NotificationResized && Visible) Fit();
    }
}
