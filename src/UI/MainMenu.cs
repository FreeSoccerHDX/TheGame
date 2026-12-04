using System;
using Godot;

namespace ModularSandbox.UI;

/// <summary>
/// Start screen over the slowly orbiting demo world. Top level: Einzelspieler, Mehrspieler,
/// Optionen, Beenden (update check and version in the footer). "Einzelspieler" opens a sub-page
/// with Weiterspielen, Neue Welt, Welt laden and Zurück. The page stays as it is while the menu
/// is hidden, so returning from "Neue Welt" or "Welt laden" lands on the Einzelspieler page;
/// call <see cref="ShowTop"/> when coming back from a game.
/// </summary>
public partial class MainMenu : Control
{
    public event Action ContinueRequested;
    public event Action NewWorldRequested;
    public event Action LoadWorldRequested;
    public event Action QuitRequested;
    /// <summary>Button "Mehrspieler" (opens the server list).</summary>
    public event Action MultiplayerRequested;
    /// <summary>CONTRACT: button "Optionen" (added by the options agent).</summary>
    public event Action OptionsRequested;
    /// <summary>CONTRACT: button "Nach Updates suchen" (added by the options agent).</summary>
    public event Action UpdateRequested;

    readonly Control _top;
    readonly Control _single;
    readonly Button _singlePlayer;
    readonly Button _continue;
    readonly Button _newWorld;

    public MainMenu()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;

        // Dark gradient on the left keeps the text readable over the 3D scene.
        var shade = new TextureRect
        {
            Texture = new GradientTexture2D
            {
                Gradient = new Gradient
                {
                    Colors = new[] { new Color(0.02f, 0.05f, 0.07f, 0.88f), new Color(0.02f, 0.05f, 0.07f, 0.0f) },
                    Offsets = new[] { 0.35f, 1f },
                },
                FillFrom = new Vector2(0, 0),
                FillTo = new Vector2(1, 0),
                Width = 256,
                Height = 8,
            },
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.Scale,
            MouseFilter = MouseFilterEnum.Ignore,
            AnchorRight = 0.62f,
            AnchorBottom = 1f,
        };
        AddChild(shade);

        var margin = UiTheme.Margin(96, 40, 40, 40);
        margin.SetAnchorsPreset(LayoutPreset.FullRect);
        margin.MouseFilter = MouseFilterEnum.Ignore;
        AddChild(margin);

        var col = UiTheme.VBox(12);
        col.Alignment = BoxContainer.AlignmentMode.Center;
        col.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        margin.AddChild(col);

        col.AddChild(UiTheme.Label("MODULARE SANDBOX", 54, UiTheme.Text, bold: true));
        col.AddChild(UiTheme.Label("Bauen · Erkunden · Automatisieren — Prototyp", 20, UiTheme.TextDim));
        col.AddChild(UiTheme.Spacer(34));

        // Both pages share one area of fixed height, so the title does not move when switching.
        var pages = new Control { CustomMinimumSize = new Vector2(360, PageHeight), MouseFilter = MouseFilterEnum.Ignore };
        col.AddChild(pages);

        var top = PageBox(pages);
        _top = top;
        _singlePlayer = MenuButton(top, "Einzelspieler", ShowSinglePlayer);
        MenuButton(top, "Mehrspieler", () => MultiplayerRequested?.Invoke());
        MenuButton(top, "Optionen", RaiseOptions);
        MenuButton(top, "Beenden", () => QuitRequested?.Invoke());

        var single = PageBox(pages);
        _single = single;
        var caption = UiTheme.Label("Einzelspieler", 18, UiTheme.AccentHover, bold: true);
        caption.CustomMinimumSize = new Vector2(0, CaptionHeight);
        caption.VerticalAlignment = VerticalAlignment.Bottom;
        single.AddChild(caption);
        _continue = MenuButton(single, "Weiterspielen", () => ContinueRequested?.Invoke());
        _newWorld = MenuButton(single, "Neue Welt", () => NewWorldRequested?.Invoke());
        MenuButton(single, "Welt laden", () => LoadWorldRequested?.Invoke());
        MenuButton(single, "Zurück", ShowTop);
        single.Visible = false;

        // Bottom left, on the dark side of the gradient: update check and version, small and quiet.
        var footer = UiTheme.HBox(16);
        footer.SetAnchorsPreset(LayoutPreset.BottomLeft);
        footer.GrowVertical = GrowDirection.Begin;
        footer.OffsetLeft = 96;
        footer.OffsetBottom = -26;
        AddChild(footer);
        var update = UiTheme.Button("Nach Updates suchen", 0, 36, 15);
        update.AddThemeStyleboxOverride("normal", UiTheme.Box(new Color(0.12f, 0.21f, 0.27f, 0.6f), 6, new Color(1, 1, 1, 0.08f), 1, 14, 6));
        update.AddThemeColorOverride("font_color", UiTheme.TextDim);
        update.Pressed += RaiseUpdate;
        footer.AddChild(update);
        var version = UiTheme.Label(
            $"Version {ProjectSettings.GetSetting("application/config/version", "0.1.0")} · Konzeptstand 2.0 · Godot {Engine.GetVersionInfo()["string"]}",
            14, UiTheme.TextDim);
        version.VerticalAlignment = VerticalAlignment.Center;
        version.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        footer.AddChild(version);
    }

    /// <summary>Shows "Weiterspielen – name" when a save exists.</summary>
    public void SetContinueTarget(string worldName)
    {
        _continue.Visible = !string.IsNullOrEmpty(worldName);
        _continue.Text = $"Weiterspielen – {worldName}";
    }

    void RaiseOptions() => OptionsRequested?.Invoke();
    void RaiseUpdate() => UpdateRequested?.Invoke();

    const float ButtonHeight = 52, Gap = 12, CaptionHeight = 26;
    /// <summary>Height of the taller page: caption + four buttons.</summary>
    const float PageHeight = CaptionHeight + 4 * ButtonHeight + 4 * Gap;

    static VBoxContainer PageBox(Control pages)
    {
        var box = UiTheme.VBox((int)Gap);
        box.SetAnchorsPreset(LayoutPreset.TopWide);
        box.MouseFilter = MouseFilterEnum.Ignore;
        pages.AddChild(box);
        return box;
    }

    static Button MenuButton(VBoxContainer box, string text, Action action)
    {
        var b = UiTheme.Button(text, 360, (int)ButtonHeight, 20);
        b.Alignment = HorizontalAlignment.Left;
        b.Pressed += action;
        box.AddChild(b);
        return b;
    }

    /// <summary>True while the Einzelspieler page is shown.</summary>
    public bool IsSinglePlayerPage => _single.Visible;

    /// <summary>Top level (Einzelspieler, Mehrspieler, Optionen, Beenden); focuses its first button if visible.</summary>
    public void ShowTop()
    {
        _single.Visible = false;
        _top.Visible = true;
        FocusFirst();
    }

    /// <summary>The Einzelspieler page (Weiterspielen, Neue Welt, Welt laden, Zurück).</summary>
    public void ShowSinglePlayer()
    {
        _top.Visible = false;
        _single.Visible = true;
        FocusFirst();
    }

    /// <summary>Esc: on the Einzelspieler page back to the top level. True if Esc was used.</summary>
    public bool HandleCancel()
    {
        if (!IsVisibleInTree() || !_single.Visible) return false;
        ShowTop();
        return true;
    }

    /// <summary>Focuses the first button of the current page ("Weiterspielen" if there is a save).</summary>
    public void FocusFirst()
    {
        if (!IsVisibleInTree()) return;
        if (_top.Visible) _singlePlayer.GrabFocus();
        else if (_continue.Visible) _continue.GrabFocus();
        else _newWorld.GrabFocus();
    }
}
