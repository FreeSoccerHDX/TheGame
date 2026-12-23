using System;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

/// <summary>
/// Amount selector of the crafting windows (hand crafting and stations): −10 −5 −1 [count] +1 +5 +10,
/// "½" (half of the maximum) and "Max". The value stays within 1..max(1, <see cref="Max"/>); with
/// Max 0 (nothing can be made) every button is disabled. 0.32: the step buttons snap to multiples of
/// their step (+10 from 1 → 10, 20, …; −10 from 25 → 20; StationCraftRules.SnapStep). Raises <see cref="Changed"/> after a button
/// changed the value. 0.49: the one selector of the game, also for trade and troops; <c>compact</c> leaves out ±10 and "½"
/// where only a few can be chosen.
/// </summary>
public partial class AmountSelector : HBoxContainer
{
    readonly Button _m10, _m5, _m1, _p1, _p5, _p10, _half, _max;
    readonly Label _count;
    bool _enabled = true;

    public int Value { get; private set; } = 1;
    /// <summary>Most units that can be chosen (0 = none).</summary>
    public int Max { get; private set; }

    public event Action<int> Changed;

    public AmountSelector() : this(false) { }

    public AmountSelector(bool compact)
    {
        AddThemeConstantOverride("separation", 3);
        MouseFilter = MouseFilterEnum.Ignore;
        _m10 = Add("−10", 38, () => Step(-10));
        _m5 = Add("−5", 32, () => Step(-5));
        _m1 = Add("−1", 32, () => Step(-1));
        _count = CraftingStyle.Text("1", 17, UiTheme.Text, bold: true);
        _count.Name = "Count";
        _count.CustomMinimumSize = new Vector2(38, 0);
        _count.HorizontalAlignment = HorizontalAlignment.Center;
        AddChild(_count);
        _p1 = Add("+1", 32, () => Step(1));
        _p5 = Add("+5", 32, () => Step(5));
        _p10 = Add("+10", 38, () => Step(10));
        _half = Add("½", 30, () => Pick(StationCraftRules.Half(Max)));
        _half.TooltipText = "Hälfte der möglichen Menge";
        _max = Add("Max", 44, () => Pick(Math.Max(1, Max)));
        _m10.Visible = _p10.Visible = _half.Visible = !compact;
        Refresh();
    }

    Button Add(string text, float width, Action pressed)
    {
        var b = CraftingStyle.SmallButton(text, width, 30, 13);
        b.Name = text;
        b.Pressed += () =>
        {
            pressed();
            AudioManager.Play(Sfx.UiClick);
        };
        AddChild(b);
        return b;
    }

    /// <summary>Sets the maximum (clamps the value) without raising Changed.</summary>
    public void SetMax(int max)
    {
        Max = Math.Max(0, max);
        Value = Math.Clamp(Value, 1, Math.Max(1, Max));
        Refresh();
    }

    /// <summary>Sets the value (clamped) without raising Changed.</summary>
    public void SetValue(int value)
    {
        Value = Math.Clamp(value, 1, Math.Max(1, Max));
        Refresh();
    }

    /// <summary>False disables every button (e.g. nothing can be made here).</summary>
    public void SetEnabled(bool enabled)
    {
        _enabled = enabled;
        Refresh();
    }

    void Step(int delta) => Pick(StationCraftRules.SnapStep(Value, delta)); // 0.32: snaps to multiples of the step

    void Pick(int value)
    {
        int old = Value;
        SetValue(value);
        if (Value != old) Changed?.Invoke(Value);
    }

    void Refresh()
    {
        _count.Text = Value.ToString();
        bool on = _enabled && Max >= 1;
        _m10.Disabled = _m5.Disabled = _m1.Disabled = !on || Value <= 1;
        _p1.Disabled = _p5.Disabled = _p10.Disabled = !on || Value >= Max;
        _half.Disabled = !on || Max < 2;
        _max.Disabled = !on;
        _max.TooltipText = Max >= 1 ? $"Höchstens {Max}" : "";
        // 0.15: "½" is half of the most that can be chosen (Max), never half of the current value.
        _half.TooltipText = Max >= 2 ? $"Hälfte der möglichen Menge: {StationCraftRules.Half(Max)} von {Max}" : "Hälfte der möglichen Menge";
    }

    /// <summary>Presses a button by its label ("−10", "+5", "½", "Max", …) as a click does (test hook); false if disabled or unknown.</summary>
    internal bool Press(string label)
    {
        if (GetNodeOrNull<Button>(label) is not { Disabled: false } b) return false;
        b.EmitSignal(BaseButton.SignalName.Pressed);
        return true;
    }
}
