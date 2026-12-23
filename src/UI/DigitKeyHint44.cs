using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

/// <summary>
/// 0.44 (agent D): the number key rule in the game (DigitKeyRules). <see cref="Mode"/> is the one place that says what
/// 1–9 do now: GearHotbar takes them in a cave or first person (weapon and tool slots), this node with the build menu
/// open (its tabs, IDigitCategoryMenu), UnitControlTroops otherwise (troop groups, Strg+digit stores). A small line
/// shows it: left of the hotbar, above the build menu or at the bottom centre. 0.49: the troop line only comes with soldiers
/// selected and only the first few times (OnboardRules.TroopHintTimes); stored groups are small tiles, always above the key
/// bar. Child "DigitKeys" of the HUD.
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
    public Func<IReadOnlyList<(int Number, int Count)>> Groups { get; set; }
    public Func<bool> SoldiersSelected { get; set; }
    /// <summary>A click on the tile of a group.</summary>
    public Action<int> GroupChosen { get; set; }
    /// <summary>Main: screen rect of the key bar (empty = hidden); the line stands above it.</summary>
    public Func<Rect2> KeyBar { get; set; }

    readonly VBoxContainer _column;
    readonly HBoxContainer _tiles;
    readonly PanelContainer _box;
    readonly Label _label;
    string _tilesKey = "";
    bool _hadSoldiers, _hintNow;

    /// <summary>The shown line ("" while hidden; tests).</summary>
    public string Text => Visible && _box.Visible ? _label.Text : "";
    /// <summary>0.49: the tiles of the stored groups, "1:5 3:2" ("" = none; tests).</summary>
    public string TilesText => Visible && _tiles.Visible ? _tilesKey : "";
    /// <summary>0.49: screen rectangle of line and tiles (tests).</summary>
    public Rect2 Rect => Visible && (_box.Visible || _tiles.Visible) ? _column.GetGlobalRect() : new Rect2();
    public Rect2 PanelRect => Rect;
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
        _column = UiTheme.VBox(4);
        _column.MouseFilter = MouseFilterEnum.Ignore;
        AddChild(_column);
        _tiles = UiTheme.HBox(4);
        _tiles.MouseFilter = MouseFilterEnum.Ignore;
        _tiles.Alignment = BoxContainer.AlignmentMode.Center;
        _column.AddChild(_tiles);
        _box = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore, SizeFlagsHorizontal = SizeFlags.ShrinkCenter };
        _box.AddThemeStyleboxOverride("panel", UiTheme.Box(new Color(0.04f, 0.08f, 0.11f, 0.7f), 6, null, 0, 8, 2));
        _column.AddChild(_box);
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
        var hotbar = Hotbar?.Invoke();
        int cards = mode == DigitKeyMode.BuildCategories && Menu?.Invoke() is { PickingCards: true } menu ? menu.DigitCards.Count : 0; // 0.49
        string text = DigitKeyRules.Label(mode, slots, d => hotbar is GearHotbar g && g.AbilityHasKey(Key.Key0 + d), cards);
        if (_label.Text != text) _label.Text = text;
        bool troops = mode == DigitKeyMode.TroopGroups;
        _box.Visible = text.Length > 0 && (!troops || TroopHintDue());
        ShowTiles(troops ? Groups?.Invoke() : null);
        if (!_box.Visible && !_tiles.Visible) return;
        _column.Size = Vector2.Zero;
        var size = _column.GetCombinedMinimumSize();
        var view = GetViewportRect().Size;
        Vector2 pos;
        if (mode == DigitKeyMode.Weapons && hotbar is { Visible: true } bar)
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
        _column.Position = pos;
    }

    /// <summary>The troop line: with soldiers selected, for the first few selections of this player.</summary>
    bool TroopHintDue()
    {
        bool soldiers = SoldiersSelected?.Invoke() == true;
        var s = GameSettings.Current.Onboard;
        if (soldiers && !_hadSoldiers)
        {
            _hintNow = s.TroopHints < OnboardRules.TroopHintTimes;
            if (_hintNow) s.TroopHints++; // saved with the next change of the settings (key bar time)
        }
        _hadSoldiers = soldiers;
        return soldiers && _hintNow;
    }

    void ShowTiles(IReadOnlyList<(int Number, int Count)> groups)
    {
        _tiles.Visible = groups is { Count: > 0 };
        if (!_tiles.Visible) return;
        string key = string.Join(" ", groups.Select(g => $"{g.Number}:{g.Count}"));
        if (key == _tilesKey) return;
        _tilesKey = key;
        foreach (var c in _tiles.GetChildren())
        {
            _tiles.RemoveChild(c);
            c.QueueFree();
        }
        foreach (var (number, count) in groups)
        {
            var tile = new Button
            {
                Text = $"{number}  ·  {count}",
                FocusMode = FocusModeEnum.None,
                MouseDefaultCursorShape = CursorShape.PointingHand,
                TooltipText = count == 1 ? $"Gruppe {number}: 1 Einheit. Klick oder Taste {number} wählt sie aus." : $"Gruppe {number}: {count} Einheiten. Klick oder Taste {number} wählt sie aus.",
            };
            tile.AddThemeFontSizeOverride("font_size", 14);
            foreach (var state in new[] { "normal", "hover", "pressed" })
                tile.AddThemeStyleboxOverride(state, UiTheme.Box(new Color(0.05f, 0.1f, 0.14f, state == "normal" ? 0.8f : 0.95f), 5, state == "normal" ? UiTheme.TextDim with { A = 0.4f } : UiTheme.AccentHover, 1, 8, 2));
            int n = number;
            tile.Pressed += () => GroupChosen?.Invoke(n);
            _tiles.AddChild(tile);
        }
    }

    public override void _Input(InputEvent e)
    {
        if (!Visible || e is not InputEventKey { Pressed: true, Echo: false } k || k.CtrlPressed || k.AltPressed || k.ShiftPressed) return;
        if (Mode != DigitKeyMode.BuildCategories || GetViewport()?.GuiGetFocusOwner() is LineEdit or TextEdit) return;
        var key = k.PhysicalKeycode != Key.None ? k.PhysicalKeycode : k.Keycode;
        if (key < Key.Key0 || key > Key.Key9) return; // 0.49: 0 = back to the tabs
        if (Menu?.Invoke()?.SelectDigitCategory((int)(key - Key.Key0)) == true) CategoryKeys++;
        GetViewport().SetInputAsHandled(); // a digit without a tab does nothing else either
    }
}
