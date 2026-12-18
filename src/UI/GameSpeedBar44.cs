using System;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

/// <summary>
/// 0.44 (agent G): small game speed display below the clock: "‖ 1× 2× 3×", the current step highlighted. Clicks and
/// the keys "speed_pause", "speed_down", "speed_up" choose a step (Main decides whether it may change: alone only).
/// Hidden where the speed is no option (a guest, a world with "Spieltempo" off).
/// </summary>
public partial class GameSpeedBar : PanelContainer
{
    /// <summary>A step was clicked (0 = pause, 1–3).</summary>
    public event Action<int> Chosen;
    /// <summary>A key: -1 slower, +1 faster, 0 pause / go on.</summary>
    public event Action<int> Stepped;
    /// <summary>The keys work now (playing, no overlay).</summary>
    public Func<bool> Playing { get; set; }
    /// <summary>Where the clock stands (the bar sits below it); null = top right.</summary>
    public Func<Rect2?> Beside { get; set; }

    readonly Button[] _buttons = new Button[GameSpeedRules.Steps.Length];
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
        AddThemeStyleboxOverride("panel", UiTheme.Box(new Color(0.04f, 0.08f, 0.11f, 0.72f), 8, null, 0, 4, 2));
        var row = UiTheme.HBox(2);
        AddChild(row);
        for (int i = 0; i < _buttons.Length; i++)
        {
            int step = GameSpeedRules.Steps[i];
            var b = new Button { Name = "Speed" + step, Text = step == 0 ? "‖" : GameSpeedRules.Label(step), FocusMode = FocusModeEnum.None, ToggleMode = true };
            b.CustomMinimumSize = new Vector2(27, 22);
            b.AddThemeFontSizeOverride("font_size", 12);
            b.AddThemeStyleboxOverride("pressed", UiTheme.Box(UiTheme.Accent, 5, null, 0, 6, 2)); // the current step
            b.AddThemeColorOverride("font_pressed_color", UiTheme.Text);
            foreach (var s in new[] { "normal", "disabled", "focus" }) b.AddThemeStyleboxOverride(s, new StyleBoxEmpty());
            b.AddThemeStyleboxOverride("hover", UiTheme.Box(UiTheme.PanelLight, 5, null, 0, 6, 2));
            b.AddThemeStyleboxOverride("hover_pressed", UiTheme.Box(UiTheme.AccentHover, 5, null, 0, 6, 2));
            b.Pressed += () => Chosen?.Invoke(step);
            row.AddChild(b);
            _buttons[i] = b;
        }
        Visible = false;
    }

    /// <summary>The step shown (tests).</summary>
    public int Shown => _shown;
    /// <summary>The buttons can be used (tests).</summary>
    public bool MayChange => _may;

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
        if (Beside?.Invoke() is { } clock && clock.Size.X > 0)
            Position = new Vector2(clock.Position.X - Size.X - 4, clock.End.Y + 4); // under the top bar, left of the minimap
        else Position = new Vector2(GetParentAreaSize().X - Size.X - 240, 46);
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
