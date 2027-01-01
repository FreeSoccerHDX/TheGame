using System;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

/// <summary>
/// 0.44 (agent G): small game speed display left of the clock (one row, placed by HudLayout49.cs): "‖ 1× 2× 3×", the current step highlighted. Clicks and
/// the keys "speed_pause", "speed_down", "speed_up" choose a step (Main decides whether it may change: alone only).
/// Hidden where the speed is no option (a guest, a world with "Spieltempo" off).
/// </summary>
public partial class GameSpeedBar : PanelContainer
{
    /// <summary>A step was clicked (0 = pause, 1–3).</summary>
    public event Action<int> Chosen;
    /// <summary>A key: -1 slower, +1 faster, 0 pause / go on.</summary>
    public event Action<int> Stepped;
    /// <summary>0.51: "Morgen »" was clicked: fast-forward to the morning, or cancel it.</summary>
    public event Action Forward;
    /// <summary>The keys work now (playing, no overlay).</summary>
    public Func<bool> Playing { get; set; }

    readonly Button[] _buttons = new Button[GameSpeedRules.Steps.Length];
    readonly Button _forward;
    int _shown = -1;
    bool _may = true;

    public static GameSpeedBar Ensure(Control hud)
    {
        if (hud.GetNodeOrNull<GameSpeedBar>("GameSpeedBar") is { } bar) return bar;
        bar = new GameSpeedBar { Name = "GameSpeedBar" };
        hud.AddChild(bar);
        HudOrder.BelowWindows(hud, bar); // the inventory (top right) covers the bar, not the other way round
        return bar;
    }

    public GameSpeedBar()
    {
        MouseFilter = MouseFilterEnum.Stop;
        AddThemeStyleboxOverride("panel", UiTheme.Box((UiTheme.Field with { A = 0.72f }), 8, null, 0, 4, 2));
        var row = UiTheme.HBox(2);
        AddChild(row);
        for (int i = 0; i < _buttons.Length; i++)
        {
            int step = GameSpeedRules.Steps[i];
            var b = StepButton(step == 0 ? "‖" : GameSpeedRules.Label(step), 27);
            b.Name = "Speed" + step;
            b.Pressed += () => Chosen?.Invoke(step);
            row.AddChild(b);
            _buttons[i] = b;
        }
        _forward = StepButton("Morgen »", 74); // 0.51
        _forward.Name = "Forward";
        _forward.Visible = false;
        _forward.Pressed += () => Forward?.Invoke();
        row.AddChild(_forward);
        Visible = false;
    }

    static Button StepButton(string text, float width)
    {
        var b = new Button { Text = text, FocusMode = FocusModeEnum.None, ToggleMode = true };
        b.CustomMinimumSize = new Vector2(width, 22);
        HudText.Fit(b, 14);
        b.AddThemeStyleboxOverride("pressed", UiTheme.Box(UiTheme.Accent, 5, null, 0, 3, 2)); // the current step
        b.AddThemeColorOverride("font_pressed_color", UiTheme.Text);
        b.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
        var nothing = new StyleBoxEmpty { ContentMarginLeft = 3, ContentMarginRight = 3, ContentMarginTop = 2, ContentMarginBottom = 2 };
        b.AddThemeStyleboxOverride("disabled", nothing);
        b.RestBox(nothing);
        b.AddThemeStyleboxOverride("hover", UiTheme.Box(UiTheme.PanelLight, 5, null, 0, 3, 2));
        b.AddThemeStyleboxOverride("hover_pressed", UiTheme.Box(UiTheme.AccentHover, 5, null, 0, 3, 2));
        return b;
    }

    /// <summary>0.51: the button "Morgen »" (only at night, highlighted while it runs).</summary>
    public Button ForwardButton => _forward;

    /// <summary>0.51 Main, every frame after <see cref="Show"/>: fast-forward runs, and whether its button shows.</summary>
    public void ShowForward(bool active, bool offered)
    {
        if (_forward.Visible != offered) _forward.Visible = offered;
        _forward.Disabled = !_may;
        _forward.SetPressedNoSignal(active);
        string tip = !_may ? GameSpeedRules.TextForced : active ? "Vorspulen abbrechen" : "Bis zum Morgen (5 Uhr) vorspulen.\nHält bei Gefahr oder Hunger von selbst an; ein Klick bricht ab.";
        if (_forward.TooltipText != tip) _forward.TooltipText = tip;
    }

    /// <summary>The step shown (tests).</summary>
    public int Shown => _shown;

    /// <summary>Main, every frame in a world: the current step, whether it may change (else the buttons are off), whether the bar shows at all.</summary>
    public void Show(int speed, bool mayChange, bool visible)
    {
        Visible = visible;
        if (!visible) return;
        if (speed != _shown || mayChange != _may)
        {
            _shown = speed;
            _may = mayChange;
            for (int i = 0; i < _buttons.Length; i++)
            {
                var b = _buttons[i];
                b.SetPressedNoSignal(GameSpeedRules.Steps[i] == speed);
                b.Disabled = !mayChange;
                b.TooltipText = !mayChange ? GameSpeedRules.TextForced
                    : GameSpeedRules.Steps[i] == 0 ? KeyText.Resolve("Spiel anhalten ({key:speed_pause})")
                    : KeyText.Resolve($"Spieltempo {GameSpeedRules.Label(GameSpeedRules.Steps[i])} ({{key:speed_down}} langsamer, {{key:speed_up}} schneller)");
            }
        }
    }

    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (!Visible || e.IsEcho() || Playing?.Invoke() != true) return;
        int dir = e.IsActionPressed("speed_pause") ? 0 : e.IsActionPressed("speed_down") ? -1 : e.IsActionPressed("speed_up") ? 1 : 2;
        if (dir == 2) return;
        Stepped?.Invoke(dir);
        GetViewport().SetInputAsHandled();
    }
}
