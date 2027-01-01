using System;
using Godot;
using Gnomeworks.Core;

namespace Gnomeworks.UI;

/// <summary>
/// The picture of the update window over the village (Main.RunUpdateWindow): a title bar to drag it by, below a panel with
/// the steps, the progress bar, what is being done and the buttons. It only shows; the work is in MainUpdateWindow.cs.
/// </summary>
public partial class UpdatePanel : Control
{
    static readonly string[] StepNames = { "Herunterladen", "Entpacken", "Sichern", "Installieren" };
    /// <summary>Share of each step of the whole bar (download, unpack, back up, install).</summary>
    static readonly float[] Shares = { 0.6f, 0.13f, 0.12f, 0.15f };

    public event Action CloseRequested;
    readonly Label _title, _detail, _percent, _village;
    readonly ProgressBar _bar;
    readonly Label[] _steps = new Label[StepNames.Length];
    readonly Button _main, _second, _close;
    Action _onMain, _onSecond;
    float _shown, _wanted;
    Vector2I? _drag;

    public UpdatePanel(string from, string to)
    {
        Theme = UiTheme.Create();
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;

        var top = new PanelContainer { MouseFilter = MouseFilterEnum.Stop };
        top.AddThemeStyleboxOverride("panel", UiTheme.Box(UiTheme.Overlay, 0, null, 0, 16, 6));
        top.SetAnchorsPreset(LayoutPreset.TopWide);
        top.GuiInput += Drag;
        AddChild(top);
        var bar = UiTheme.HBox(10);
        bar.MouseFilter = MouseFilterEnum.Ignore;
        bar.AddChild(UiTheme.Label("Gnomeworks", 18, UiTheme.Text, bold: true));
        bar.AddChild(UiTheme.Label($"{from}  →  {to}", 16, UiTheme.TextDim));
        bar.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore });
        _village = UiTheme.Label("", 15, UiTheme.TextDim);
        bar.AddChild(_village);
        var min = UiTheme.Button("–", 40, 32, 18);
        min.Pressed += () => GetWindow().Mode = Window.ModeEnum.Minimized;
        bar.AddChild(min);
        _close = UiTheme.Button("×", 40, 32, 18);
        _close.Pressed += () => CloseRequested?.Invoke();
        bar.AddChild(_close);
        top.AddChild(bar);

        var panel = new PanelContainer { AnchorLeft = 0, AnchorRight = 1, AnchorTop = 1, AnchorBottom = 1, OffsetLeft = 28, OffsetRight = -28, OffsetBottom = -28, OffsetTop = -28, GrowVertical = GrowDirection.Begin };
        panel.AddThemeStyleboxOverride("panel", UiTheme.Shadowed(UiTheme.Box(UiTheme.Panel with { A = 0.9f }, 10, UiTheme.Line(0.14f), 1, 26, 20)));
        AddChild(panel);
        var box = UiTheme.VBox(10);
        panel.AddChild(box);

        var steps = UiTheme.HBox(26);
        for (int i = 0; i < StepNames.Length; i++) steps.AddChild(_steps[i] = UiTheme.Label(StepNames[i], 15, UiTheme.TextDim));
        box.AddChild(steps);

        var head = UiTheme.HBox(12);
        _title = UiTheme.Label("", 24, UiTheme.Text, bold: true);
        _title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        head.AddChild(_title);
        _percent = UiTheme.Label("", 24, UiTheme.AccentHover, bold: true);
        head.AddChild(_percent);
        box.AddChild(head);

        _bar = new ProgressBar { MinValue = 0, MaxValue = 1, Step = 0.0005, ShowPercentage = false, CustomMinimumSize = new Vector2(0, 16) };
        box.AddChild(_bar);

        var foot = UiTheme.HBox(12);
        foot.CustomMinimumSize = new Vector2(0, 48);
        _detail = UiTheme.Label("", 15, UiTheme.TextDim);
        _detail.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _detail.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _detail.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        foot.AddChild(_detail);
        _second = UiTheme.Button("", 150);
        _second.Pressed += () => _onSecond?.Invoke();
        foot.AddChild(_second);
        _main = UiTheme.Button("", 220);
        _main.AddThemeStyleboxOverride("normal", UiTheme.Box(UiTheme.Accent.Darkened(0.2f), 6, UiTheme.AccentHover, 1));
        _main.AddThemeStyleboxOverride("hover", UiTheme.Box(UiTheme.Accent, 6, UiTheme.AccentHover, 1));
        _main.Pressed += () => _onMain?.Invoke();
        foot.AddChild(_main);
        box.AddChild(foot);
        Buttons(null, null);
    }

    /// <summary>Text about the village in the title bar.</summary>
    public void SetVillage(string text) => _village.Text = text;
    public bool Closable { set => _close.Disabled = !value; }
    internal Button MainButton => _main;

    /// <summary>A running step: <paramref name="share"/> of it is done (0 … 1).</summary>
    public void Progress(UpdateStage stage, string title, string detail, float share)
    {
        float before = 0f;
        for (int i = 0; i < (int)stage && i < Shares.Length; i++) before += Shares[i];
        float whole = stage == UpdateStage.Done ? 1f : before + Shares[(int)stage] * Mathf.Clamp(share, 0f, 1f);
        _wanted = whole;
        if (whole < _shown - 0.02f) _shown = whole; // started again
        Say(title, detail, UiTheme.Text);
        for (int i = 0; i < _steps.Length; i++)
        {
            bool done = i < (int)stage, now = i == (int)stage;
            _steps[i].Text = (done ? "✓ " : "") + Tr(StepNames[i]);
            _steps[i].AddThemeColorOverride("font_color", done ? UiTheme.Positive : now ? UiTheme.Text : UiTheme.TextDim with { A = 0.6f });
        }
    }

    public void Say(string title, string detail, Color color)
    {
        _title.Text = title;
        _title.AddThemeColorOverride("font_color", color);
        _detail.Text = detail ?? "";
    }

    /// <summary>The two buttons (null = hidden).</summary>
    public void Buttons((string Text, Action Do)? main, (string Text, Action Do)? second)
    {
        _main.Visible = main != null;
        _second.Visible = second != null;
        if (main is { } m) (_main.Text, _onMain) = (m.Text, m.Do);
        if (second is { } s) (_second.Text, _onSecond) = (s.Text, s.Do);
        if (main != null && IsInsideTree()) _main.GrabFocus();
    }

    public override void _Process(double delta)
    {
        _shown = Mathf.MoveToward(Mathf.Lerp(_shown, _wanted, 1f - Mathf.Exp(-(float)delta * 8f)), _wanted, 0.0005f);
        _bar.Value = _shown;
        _percent.Text = $"{Mathf.FloorToInt(_shown * 100f + 0.01f)} %";
    }

    void Drag(InputEvent e)
    {
        var w = GetWindow();
        if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left } b) _drag = b.Pressed ? DisplayServer.MouseGetPosition() - w.Position : null;
        else if (e is InputEventMouseMotion && _drag is { } grip) w.Position = DisplayServer.MouseGetPosition() - grip;
    }
}
