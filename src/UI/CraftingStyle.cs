using System;
using System.Globalization;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

/// <summary>Styles and small widgets shared by the parts of the crafting window.</summary>
internal static class CraftingStyle
{
    // Style boxes are created per use: static Godot resources would outlive the engine at exit (leak warnings).
    public static readonly Color Missing = new(0.95f, 0.45f, 0.40f);
    public static StyleBoxFlat Row => UiTheme.Box(new Color(0.10f, 0.175f, 0.225f), 6, new Color(1, 1, 1, 0.06f), 1, 0, 0);
    public static StyleBoxFlat RowHover => UiTheme.Box(new Color(0.15f, 0.28f, 0.36f), 6, UiTheme.AccentHover, 1, 0, 0);
    public static StyleBoxFlat RowSelected => UiTheme.Box(UiTheme.Accent.Darkened(0.35f), 6, UiTheme.AccentHover, 2, 0, 0);
    public static StyleBoxFlat Section => UiTheme.Box(new Color(0.045f, 0.085f, 0.11f, 0.9f), 8, new Color(1, 1, 1, 0.05f), 1, 12, 10);
    public static StyleBoxFlat IconBack => UiTheme.Box(new Color(0.055f, 0.10f, 0.135f, 0.95f), 6, new Color(1, 1, 1, 0.06f), 1, 0, 0);

    static readonly CultureInfo German = global::Gnomeworks.Game.GermanFormat.Culture;

    /// <summary>"3 s", "2,5 s", "1:05 min".</summary>
    public static string Seconds(double s)
    {
        if (s >= 60) return $"{(int)(s / 60)}:{(int)(s % 60):00} min";
        double r = Math.Round(s, 1);
        return (Math.Abs(r - Math.Round(r)) < 0.05 ? Math.Round(r).ToString("0", German) : r.ToString("0.0", German)) + " s";
    }

    /// <summary>Square icon on a dark slot background: an item id, or a file of assets/icons ("tech_ram.png").</summary>
    public static Control Icon(string item, float size)
    {
        var back = new Panel { CustomMinimumSize = new Vector2(size, size), MouseFilter = Control.MouseFilterEnum.Ignore };
        back.AddThemeStyleboxOverride("panel", IconBack);
        back.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        var icon = new TextureRect
        {
            Texture = item?.EndsWith(".png", StringComparison.OrdinalIgnoreCase) == true ? GameData.IconFile(item) : GameData.Icon(item),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        icon.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        float pad = Mathf.Round(size * 0.1f);
        icon.OffsetLeft = icon.OffsetTop = pad;
        icon.OffsetRight = icon.OffsetBottom = -pad;
        back.AddChild(icon);
        return back;
    }

    /// <summary>Small flat button (count selector, cancel).</summary>
    public static Button SmallButton(string text, float width, int height = 30, int font = 15)
    {
        var b = UiTheme.Button(text, width, height, font);
        b.FocusMode = Control.FocusModeEnum.None;
        b.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        b.AddThemeStyleboxOverride("normal", UiTheme.Box(new Color(0.12f, 0.21f, 0.27f), 5, new Color(1, 1, 1, 0.06f), 1, 6, 2));
        b.AddThemeStyleboxOverride("hover", UiTheme.Box(new Color(0.17f, 0.32f, 0.41f), 5, UiTheme.AccentHover, 1, 6, 2));
        b.AddThemeStyleboxOverride("pressed", UiTheme.Box(UiTheme.Accent.Darkened(0.15f), 5, UiTheme.AccentHover, 1, 6, 2));
        b.AddThemeStyleboxOverride("hover_pressed", UiTheme.Box(UiTheme.Accent.Darkened(0.05f), 5, UiTheme.AccentHover, 1, 6, 2)); // 0.49: the theme's own has wider margins and cut the text ("Bef")
        b.AddThemeStyleboxOverride("disabled", UiTheme.Box(new Color(0.08f, 0.13f, 0.16f, 0.7f), 5, null, 0, 6, 2));
        return b;
    }

    public static Label Text(string text, int size, Color color, bool bold = false)
    {
        var l = UiTheme.Label(text, size, color, bold);
        l.MouseFilter = Control.MouseFilterEnum.Ignore;
        l.VerticalAlignment = VerticalAlignment.Center;
        return l;
    }

    /// <summary>
    /// 0.49: a text of one line that ends in "…" where the room ends; while it is cut, the full text is its tooltip (unless
    /// the text or something around it, a card or a button, has a tooltip already).
    /// </summary>
    public static Label Ellipsis(Label l)
    {
        l.ClipText = true;
        l.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        if (l.MouseFilter == Control.MouseFilterEnum.Ignore) l.MouseFilter = Control.MouseFilterEnum.Pass;
        string own = "";
        l.Draw += () =>
        {
            if (l.TooltipText != own) return; // set by the window itself
            bool cut = l.GetThemeFont("font").GetStringSize(L.T(l.Text), HorizontalAlignment.Left, -1, l.GetThemeFontSize("font_size")).X > l.Size.X + 0.5f;
            if (cut)
                for (var (n, up) = (l.GetParent() as Control, 0); n != null && up < 5; n = n.GetParent() as Control, up++)
                    if (n.TooltipText.Length > 0) cut = false;
            own = cut ? l.Text : "";
            if (l.TooltipText != own) l.TooltipText = own;
        };
        return l;
    }

    public static T Quiet<T>(T c) where T : Control
    {
        c.MouseFilter = Control.MouseFilterEnum.Ignore;
        return c;
    }
}
