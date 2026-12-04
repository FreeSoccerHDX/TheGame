using System;
using Godot;

namespace ModularSandbox.UI;

/// <summary>Start screen over the slowly orbiting demo world.</summary>
public partial class MainMenu : Control
{
    public event Action ContinueRequested;
    public event Action NewWorldRequested;
    public event Action LoadWorldRequested;
    public event Action QuitRequested;
    /// <summary>CONTRACT: button "Optionen" (added by the options agent).</summary>
    public event Action OptionsRequested;
    /// <summary>CONTRACT: button "Nach Updates suchen" (added by the options agent).</summary>
    public event Action UpdateRequested;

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

        _continue = UiTheme.Button("Weiterspielen", 360, 52, 20);
        _continue.Alignment = HorizontalAlignment.Left;
        _continue.Pressed += () => ContinueRequested?.Invoke();
        col.AddChild(_continue);

        _newWorld = UiTheme.Button("Neue Welt erstellen", 360, 52, 20);
        _newWorld.Alignment = HorizontalAlignment.Left;
        _newWorld.Pressed += () => NewWorldRequested?.Invoke();
        col.AddChild(_newWorld);

        var load = UiTheme.Button("Welt laden", 360, 52, 20);
        load.Alignment = HorizontalAlignment.Left;
        load.Pressed += () => LoadWorldRequested?.Invoke();
        col.AddChild(load);

        var options = UiTheme.Button("Optionen", 360, 52, 20);
        options.Alignment = HorizontalAlignment.Left;
        options.Pressed += RaiseOptions;
        col.AddChild(options);

        var quit = UiTheme.Button("Beenden", 360, 52, 20);
        quit.Alignment = HorizontalAlignment.Left;
        quit.Pressed += () => QuitRequested?.Invoke();
        col.AddChild(quit);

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

    public void FocusFirst()
    {
        if (_continue.Visible) _continue.GrabFocus();
        else _newWorld.GrabFocus();
    }
}
