using System;
using System.Collections.Generic;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

/// <summary>
/// 0.44 (agent D): the number key rule in the game (DigitKeyRules). <see cref="Mode"/> is the one place that says what
/// 1–9 do now: GearHotbar takes them in a cave or first person (weapon and tool slots), this node with the build menu
/// open (its tabs, IDigitCategoryMenu), UnitControlTroops otherwise (troop groups, Strg+digit stores). A small line
/// shows it: left of the hotbar, above the build menu or at the bottom centre. Child "DigitKeys" of the HUD.
/// </summary>
public partial class DigitKeyHint : Control
{
    /// <summary>Main: the situation (underground, first person, build menu open); null = no game (troop groups).</summary>
    public static Func<DigitKeyMode> Probe { get; set; }
    /// <summary>What 1–9 do right now.</summary>
    public static DigitKeyMode Mode => Probe?.Invoke() ?? DigitKeyMode.TroopGroups;

    /// <summary>Main: the line is shown (in game, no menu over it).</summary>
    public Func<bool> Shown { get; set; }
    public Func<IDigitCategoryMenu> Menu { get; set; }
    /// <summary>Main: screen rect of the build menu panel (the line stands above it).</summary>
    public Func<Control> Hotbar { get; set; }
    public Func<IReadOnlyCollection<int>> Groups { get; set; }

    readonly PanelContainer _box;
    readonly Label _label;

    /// <summary>The shown line ("" while hidden; tests).</summary>
    public string Text => Visible ? _label.Text : "";
    public Rect2 PanelRect => Visible ? _box.GetGlobalRect() : new Rect2();
    /// <summary>Tabs picked by a number key (tests).</summary>
    public int CategoryKeys { get; private set; }

    public static DigitKeyHint Ensure(Control hud)
    {
        var h = hud.GetNodeOrNull<DigitKeyHint>("DigitKeys");
        if (h == null)
        {
            h = new DigitKeyHint { Name = "DigitKeys" };
            hud.AddChild(h);
            HudOrder.BelowWindows(hud, h);
        }
        return h;
    }

    public static DigitKeyHint Find(Control hud) => hud?.GetNodeOrNull<DigitKeyHint>("DigitKeys");

    public DigitKeyHint()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        _box = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore };
        _box.AddThemeStyleboxOverride("panel", UiTheme.Box(new Color(0.04f, 0.08f, 0.11f, 0.7f), 6, null, 0, 8, 2));
        AddChild(_box);
        _label = UiTheme.Label("", 14, UiTheme.TextDim);
        _label.MouseFilter = MouseFilterEnum.Ignore;
        _box.AddChild(_label);
    }

    public override void _Process(double delta)
    {
        bool on = Shown?.Invoke() == true;
        if (Visible != on) Visible = on;
        if (!on) return;
        var mode = Mode;
        int slots = mode == DigitKeyMode.Weapons ? GearRules.SlotCount
            : mode == DigitKeyMode.BuildCategories ? Menu?.Invoke()?.DigitCategories.Count ?? 0 : DigitKeyRules.MaxDigit;
        string text = DigitKeyRules.Label(mode, slots, mode == DigitKeyMode.TroopGroups ? Groups?.Invoke() : null);
        if (_label.Text != text) _label.Text = text;
        _box.Size = Vector2.Zero;
        var size = _box.GetCombinedMinimumSize();
        var view = GetViewportRect().Size;
        Vector2 pos;
        if (mode == DigitKeyMode.Weapons && Hotbar?.Invoke() is { Visible: true } bar)
        {
            var r = bar.GetGlobalRect();
            // Left of the slots; on a narrow screen the hero's bars stand there: right of them.
            float left = r.Position.X - size.X - 8f;
            pos = new Vector2(left >= HudLayout.BarsRight + 6f ? left : r.End.X + 8f, r.End.Y - size.Y + 4f);
        }
        else
        {
            // In the middle at the lower edge, above the key bar (the panels of the selection and the build menu end above it).
            float below = Onboard44.Find(GetParent() as Control) is { KeyBarShown: true } b ? b.KeyBarRect.Position.Y - 1f : view.Y - 6f;
            pos = new Vector2((view.X - size.X) * 0.5f, below - size.Y);
        }
        _box.Position = pos;
    }

    public override void _Input(InputEvent e)
    {
        if (!Visible || e is not InputEventKey { Pressed: true, Echo: false } k || k.CtrlPressed || k.AltPressed || k.ShiftPressed) return;
        if (Mode != DigitKeyMode.BuildCategories || GetViewport()?.GuiGetFocusOwner() is LineEdit or TextEdit) return;
        var key = k.PhysicalKeycode != Key.None ? k.PhysicalKeycode : k.Keycode;
        if (key < Key.Key1 || key > Key.Key9) return;
        if (Menu?.Invoke()?.SelectDigitCategory((int)(key - Key.Key1) + 1) == true) CategoryKeys++;
        GetViewport().SetInputAsHandled(); // a digit without a tab does nothing else either
    }
}
