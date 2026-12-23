using Godot;

namespace Gnomeworks.UI;

/// <summary>Shared theme and small widget helpers for the code-built UI.</summary>
public static class UiTheme
{
    public static readonly Color Panel = new(0.065f, 0.12f, 0.16f, 0.94f);
    public static readonly Color PanelLight = new(0.10f, 0.18f, 0.23f, 1f);
    public static readonly Color Accent = new(0.26f, 0.58f, 0.74f);
    public static readonly Color AccentHover = new(0.33f, 0.67f, 0.84f);
    public static readonly Color Text = new(0.92f, 0.95f, 0.97f);
    public static readonly Color TextDim = new(0.63f, 0.71f, 0.77f);
    public static readonly Color Danger = new(0.78f, 0.29f, 0.26f);
    public static readonly Color Dim = new(0f, 0.02f, 0.04f, 0.55f);

    static Font _bold;
    public static Font Bold => _bold ??= new FontVariation { BaseFont = ThemeDB.FallbackFont, VariationEmbolden = 0.75f };

    public static Theme Create()
    {
        var t = new Theme { DefaultFontSize = 18 };
        t.SetColor("font_color", "Label", Text);

        foreach (var type in new[] { "Button", "OptionButton" })
        {
            t.SetStylebox("normal", type, Box(new Color(0.12f, 0.21f, 0.27f), 6, new Color(1, 1, 1, 0.06f), 1));
            t.SetStylebox("hover", type, Box(new Color(0.17f, 0.32f, 0.41f), 6, AccentHover, 1));
            t.SetStylebox("pressed", type, Box(Accent.Darkened(0.15f), 6, AccentHover, 1));
            t.SetStylebox("disabled", type, Box(new Color(0.10f, 0.15f, 0.18f, 0.7f), 6));
            t.SetStylebox("focus", type, Box(new Color(0, 0, 0, 0), 6, AccentHover, 2));
            t.SetColor("font_color", type, Text);
            t.SetColor("font_hover_color", type, Colors.White);
            t.SetColor("font_pressed_color", type, Colors.White);
            t.SetColor("font_focus_color", type, Colors.White);
            t.SetColor("font_disabled_color", type, TextDim.Darkened(0.3f));
            // Toggle buttons (tabs, choices) that are on and hovered.
            t.SetStylebox("hover_pressed", type, Box(Accent.Darkened(0.05f), 6, AccentHover, 1));
            t.SetColor("font_hover_pressed_color", type, Colors.White);
        }

        t.SetStylebox("normal", "LineEdit", Box(new Color(0.04f, 0.08f, 0.11f), 5, new Color(1, 1, 1, 0.12f), 1, 12, 8));
        t.SetStylebox("focus", "LineEdit", Box(new Color(0, 0, 0, 0), 5, AccentHover, 2, 12, 8));
        t.SetStylebox("read_only", "LineEdit", Box(new Color(0.06f, 0.10f, 0.13f, 0.7f), 5, new Color(1, 1, 1, 0.05f), 1, 12, 8));
        t.SetColor("font_color", "LineEdit", Text);
        t.SetColor("font_uneditable_color", "LineEdit", TextDim);
        t.SetColor("font_placeholder_color", "LineEdit", TextDim.Darkened(0.25f));
        t.SetColor("caret_color", "LineEdit", AccentHover);
        t.SetColor("selection_color", "LineEdit", Accent.Darkened(0.3f));

        // 0.49: a check box is a box with a text, not a button that lights up blue while it is on.
        foreach (var state in new[] { "normal", "hover", "pressed", "hover_pressed", "disabled", "focus" })
            t.SetStylebox(state, "CheckBox", Box(new Color(0, 0, 0, 0), 5, null, 0, 4, 6));
        t.SetStylebox("panel", "PanelContainer", Box(Panel, 10, new Color(1, 1, 1, 0.07f), 1, 0, 0));
        t.SetStylebox("panel", "PopupMenu", Box(PanelLight, 6, new Color(1, 1, 1, 0.1f), 1, 6, 6));
        t.SetStylebox("hover", "PopupMenu", Box(Accent.Darkened(0.2f), 4));
        t.SetColor("font_color", "PopupMenu", Text);
        t.SetColor("font_hover_color", "PopupMenu", Colors.White);

        t.SetStylebox("background", "ProgressBar", Box(new Color(0.04f, 0.08f, 0.11f), 6, new Color(1, 1, 1, 0.08f), 1, 0, 0));
        t.SetStylebox("fill", "ProgressBar", Box(Accent, 6, null, 0, 0, 0));
        // 0.31: tooltips (Godot's own popup) in the game's look; TooltipStyler wraps their text at ~360 px.
        t.SetStylebox("panel", "TooltipPanel", Box(Tooltip, 6, new Color(1, 1, 1, 0.14f), 1, 10, 7));
        t.SetColor("font_color", "TooltipLabel", Text);
        t.SetFontSize("font_size", "TooltipLabel", 15);
        AddSettingsControls(t);
        return t;
    }

    public static StyleBoxFlat Box(Color bg, int radius = 6, Color? border = null, int borderWidth = 0, int padH = 16, int padV = 10)
    {
        var sb = new StyleBoxFlat { BgColor = bg };
        sb.SetCornerRadiusAll(radius);
        if (border.HasValue && borderWidth > 0)
        {
            sb.BorderColor = border.Value;
            sb.SetBorderWidthAll(borderWidth);
        }
        sb.ContentMarginLeft = sb.ContentMarginRight = padH;
        sb.ContentMarginTop = sb.ContentMarginBottom = padV;
        return sb;
    }

    public static Label Label(string text, int size = 18, Color? color = null, bool bold = false)
    {
        var l = new Label { Text = text };
        l.AddThemeFontSizeOverride("font_size", size);
        if (color.HasValue) l.AddThemeColorOverride("font_color", color.Value);
        if (bold) l.AddThemeFontOverride("font", Bold);
        return l;
    }

    public static Button Button(string text, float width = 0, int height = 46, int fontSize = 19)
    {
        var b = new Button { Text = text, CustomMinimumSize = new Vector2(width, height) };
        b.AddThemeFontSizeOverride("font_size", fontSize);
        return b;
    }

    public static MarginContainer Margin(int all) => Margin(all, all, all, all);

    public static MarginContainer Margin(int left, int top, int right, int bottom)
    {
        var m = new MarginContainer();
        m.AddThemeConstantOverride("margin_left", left);
        m.AddThemeConstantOverride("margin_top", top);
        m.AddThemeConstantOverride("margin_right", right);
        m.AddThemeConstantOverride("margin_bottom", bottom);
        return m;
    }

    public static VBoxContainer VBox(int separation)
    {
        var v = new VBoxContainer();
        v.AddThemeConstantOverride("separation", separation);
        return v;
    }

    public static HBoxContainer HBox(int separation)
    {
        var h = new HBoxContainer();
        h.AddThemeConstantOverride("separation", separation);
        return h;
    }

    /// <summary>Full-screen dim background with a centred panel; returns the panel's content box.</summary>
    public static VBoxContainer CenteredPanel(Control owner, float width, int separation = 14)
    {
        var dim = new ColorRect { Color = Dim, MouseFilter = Control.MouseFilterEnum.Stop };
        dim.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        owner.AddChild(dim);
        var center = new CenterContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        center.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        owner.AddChild(center);
        var panel = new PanelContainer { CustomMinimumSize = new Vector2(width, 0) };
        center.AddChild(panel);
        var margin = Margin(32, 28, 32, 28);
        panel.AddChild(margin);
        var box = VBox(separation);
        margin.AddChild(box);
        return box;
    }

    public static Control Spacer(float height)
    {
        return new Control { CustomMinimumSize = new Vector2(0, height), MouseFilter = Control.MouseFilterEnum.Ignore };
    }

    public static string Number(double value) => value.ToString("N0", global::Gnomeworks.Game.GermanFormat.Culture);

    // ---------------------------------------------------------------- in-game overlays (inventory, feed, interaction)

    /// <summary>Amber for warnings and blocked actions ("Inventar voll", "Benötigt eine Axt").</summary>
    public static readonly Color Warning = new(0.97f, 0.74f, 0.33f);
    /// <summary>Soft green for gains ("+3 Holz") and seeds.</summary>
    public static readonly Color Positive = new(0.60f, 0.88f, 0.55f);
    /// <summary>Translucent background of small HUD overlays (feed rows, hover tooltip, work bar).</summary>
    public static readonly Color Overlay = new(0.04f, 0.08f, 0.11f, 0.84f);
    /// <summary>Background of floating tooltips (slightly lighter than Panel, nearly opaque).</summary>
    public static readonly Color Tooltip = new(0.08f, 0.145f, 0.19f, 0.97f);

    /// <summary>Adds a soft drop shadow to a box; returns the same box.</summary>
    public static StyleBoxFlat Shadowed(StyleBoxFlat box, int size = 12, float alpha = 0.35f)
    {
        box.ShadowColor = new Color(0, 0, 0, alpha);
        box.ShadowSize = size;
        box.ShadowOffset = new Vector2(0, 3);
        return box;
    }

    /// <summary>Gives a Label (or RichTextLabel) a dark text outline so it stays readable over icons and terrain.</summary>
    public static T Outlined<T>(T control, int size = 6, Color? color = null) where T : Control
    {
        control.AddThemeConstantOverride("outline_size", size);
        control.AddThemeColorOverride("font_outline_color", color ?? new Color(0.01f, 0.03f, 0.05f, 0.92f));
        return control;
    }

    /// <summary>Slim progress bar for work in progress (gathering), without percentage text.</summary>
    public static ProgressBar WorkBar(float width, float height = 10)
    {
        var bar = new ProgressBar
        {
            MinValue = 0, MaxValue = 1, Step = 0.001, ShowPercentage = false,
            CustomMinimumSize = new Vector2(width, height),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        bar.AddThemeStyleboxOverride("background", Box(new Color(0.02f, 0.05f, 0.07f, 0.9f), 5, new Color(1, 1, 1, 0.10f), 1, 0, 0));
        var fill = Box(AccentHover, 5, new Color(1, 1, 1, 0.22f), 1, 0, 0);
        fill.SetBorderWidthAll(0);
        fill.BorderWidthTop = 1;
        bar.AddThemeStyleboxOverride("fill", fill);
        return bar;
    }

    // ---------------------------------------------------------------- settings controls (sliders, switches, scroll bars)

    /// <summary>Background of a settings row (options menu).</summary>
    public static readonly Color RowBg = new(0.10f, 0.17f, 0.22f, 0.72f);
    public static readonly Color RowBgHover = new(0.13f, 0.22f, 0.29f, 0.9f);

    /// <summary>Theme entries for HSlider, CheckButton (drawn as a switch) and vertical scroll bars.</summary>
    static void AddSettingsControls(Theme t)
    {
        // Slider: slim dark track, accent fill, round knob.
        t.SetStylebox("slider", "HSlider", Box(new Color(0.03f, 0.06f, 0.08f), 4, new Color(1, 1, 1, 0.10f), 1, 0, 3));
        t.SetStylebox("grabber_area", "HSlider", Box(Accent, 4, null, 0, 0, 3));
        t.SetStylebox("grabber_area_highlight", "HSlider", Box(AccentHover, 4, null, 0, 0, 3));
        t.SetIcon("grabber", "HSlider", Disc(20, Text, Accent, 2.5f));
        t.SetIcon("grabber_highlight", "HSlider", Disc(20, Colors.White, AccentHover, 2.5f));
        t.SetIcon("grabber_disabled", "HSlider", Disc(20, TextDim.Darkened(0.3f), PanelLight, 2.5f));
        t.SetConstant("center_grabber", "HSlider", 0);
        t.SetConstant("grabber_offset", "HSlider", 0);

        // CheckButton as an on/off switch without a box of its own.
        var none = new StyleBoxEmpty();
        foreach (var state in new[] { "normal", "hover", "pressed", "hover_pressed", "disabled", "focus" })
            t.SetStylebox(state, "CheckButton", none);
        t.SetIcon("unchecked", "CheckButton", Switch(false));
        t.SetIcon("checked", "CheckButton", Switch(true));
        t.SetIcon("unchecked_disabled", "CheckButton", Switch(false, disabled: true));
        t.SetIcon("checked_disabled", "CheckButton", Switch(true, disabled: true));
        t.SetIcon("unchecked_mirrored", "CheckButton", Switch(false));
        t.SetIcon("checked_mirrored", "CheckButton", Switch(true));
        t.SetIcon("unchecked_disabled_mirrored", "CheckButton", Switch(false, disabled: true));
        t.SetIcon("checked_disabled_mirrored", "CheckButton", Switch(true, disabled: true));
        t.SetConstant("h_separation", "CheckButton", 10);
        t.SetColor("font_color", "CheckButton", Text);
        t.SetColor("font_hover_color", "CheckButton", Colors.White);
        t.SetColor("font_pressed_color", "CheckButton", Text);
        t.SetColor("font_hover_pressed_color", "CheckButton", Colors.White);
        t.SetColor("font_focus_color", "CheckButton", Text);

        // Slim vertical scroll bar.
        t.SetStylebox("scroll", "VScrollBar", Box(new Color(0.03f, 0.06f, 0.08f, 0.6f), 5, null, 0, 5, 0));
        t.SetStylebox("scroll_focus", "VScrollBar", Box(new Color(0.03f, 0.06f, 0.08f, 0.6f), 5, null, 0, 5, 0));
        t.SetStylebox("grabber", "VScrollBar", Box(new Color(1, 1, 1, 0.20f), 5, null, 0, 5, 8));
        t.SetStylebox("grabber_highlight", "VScrollBar", Box(new Color(1, 1, 1, 0.32f), 5, null, 0, 5, 8));
        t.SetStylebox("grabber_pressed", "VScrollBar", Box(AccentHover, 5, null, 0, 5, 8));
    }

    /// <summary>Anti-aliased filled circle with an optional ring (slider knobs and similar).</summary>
    public static Texture2D Disc(int diameter, Color fill, Color? ring = null, float ringWidth = 0)
    {
        var img = Image.CreateEmpty(diameter, diameter, false, Image.Format.Rgba8);
        float r = diameter / 2f;
        for (int y = 0; y < diameter; y++)
        for (int x = 0; x < diameter; x++)
        {
            float d = new Vector2(x + 0.5f - r, y + 0.5f - r).Length();
            img.SetPixel(x, y, Shade(r - d, fill, ring, ringWidth));
        }
        return ImageTexture.CreateFromImage(img);
    }

    /// <summary>On/off switch icon (44 × 24 px): accent track with the knob right when on, dark track with the knob left when off.</summary>
    public static Texture2D Switch(bool on, bool disabled = false)
    {
        const int w = 44, h = 24;
        const float knobInset = 3f;
        var img = Image.CreateEmpty(w, h, false, Image.Format.Rgba8);
        Color track = on ? Accent : new Color(0.05f, 0.09f, 0.12f);
        Color border = on ? AccentHover : new Color(1, 1, 1, 0.16f);
        Color knob = on ? Colors.White : TextDim;
        if (disabled)
        {
            track = track.Darkened(0.45f);
            knob = knob.Darkened(0.45f);
        }
        float r = h / 2f;
        float knobR = r - knobInset;
        var knobCentre = new Vector2(on ? w - r : r, r);
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            var p = new Vector2(x + 0.5f, y + 0.5f);
            // Pill = distance to the centre segment minus the radius.
            float sx = Mathf.Clamp(p.X, r, w - r);
            float pill = r - p.DistanceTo(new Vector2(sx, r));
            Color c = Shade(pill, track, border, 1.2f);
            float k = Mathf.Clamp(knobR - p.DistanceTo(knobCentre) + 0.5f, 0f, 1f);
            c = c.Lerp(new Color(knob, c.A > 0 ? 1f : 0f), k);
            img.SetPixel(x, y, c);
        }
        return ImageTexture.CreateFromImage(img);
    }

    /// <summary>Colour of a shape pixel from its signed distance to the edge (positive = inside).</summary>
    static Color Shade(float inside, Color fill, Color? ring, float ringWidth)
    {
        float alpha = Mathf.Clamp(inside + 0.5f, 0f, 1f);
        if (alpha <= 0f) return new Color(0, 0, 0, 0);
        Color c = fill;
        if (ring.HasValue && ringWidth > 0f)
        {
            float core = Mathf.Clamp(inside - ringWidth + 0.5f, 0f, 1f);
            c = ring.Value.Lerp(fill, core);
        }
        c.A *= alpha;
        return c;
    }
}
