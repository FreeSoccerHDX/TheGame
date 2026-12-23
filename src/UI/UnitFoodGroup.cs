using System;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

/// <summary>
/// 0.15: the food slot of a single selected worker in the unit panel. 0.49: the slot shows item, count and his hunger as a
/// bar (value in the tooltip); "Geben" puts food from the hero's inventory into it, "Nehmen" takes it back. A button that can
/// do nothing is not shown, the slot's tooltip says why (UnitControl sends WorkerFoodCommand; the authority checks reach and room).
/// </summary>
public partial class UnitFoodGroup : VBoxContainer
{
    readonly Label _title;
    readonly UnitSlotView _slot = new();
    readonly VBoxContainer _buttons;
    readonly Button _give;
    readonly Button _take;
    long _unit;

    /// <summary>A button was pressed: unit id, +1 = give food, -1 = take it out.</summary>
    public event Action<long, int> Requested;

    /// <summary>The slot view (tests, screenshots).</summary>
    public UnitSlotView Slot => _slot;
    /// <summary>"satt 80 %" / "hungrig – kein Essen" (tests).</summary>
    public string HungerText { get; private set; } = "";
    public Button GiveButton => _give;
    public Button TakeButton => _take;

    public UnitFoodGroup()
    {
        AddThemeConstantOverride("separation", 3);
        MouseFilter = MouseFilterEnum.Ignore;
        _title = UiTheme.Label("Essen", 13, UiTheme.AccentHover, bold: true);
        _title.MouseFilter = MouseFilterEnum.Ignore;
        AddChild(_title);
        var row = UiTheme.HBox(5);
        row.MouseFilter = MouseFilterEnum.Ignore;
        row.AddChild(_slot);
        _buttons = UiTheme.VBox(2);
        _buttons.MouseFilter = MouseFilterEnum.Ignore;
        _buttons.Alignment = AlignmentMode.Center;
        _give = Small("Geben", "Essen aus deinem Inventar in den Essplatz des Arbeiters legen.\nDein Held muss in der Nähe stehen.", +1);
        _take = Small("Nehmen", "Das Essen des Arbeiters in dein Inventar nehmen.\nDein Held muss in der Nähe stehen.", -1);
        _buttons.AddChild(_give);
        _buttons.AddChild(_take);
        row.AddChild(_buttons);
        AddChild(row);
    }

    Button Small(string text, string tooltip, int dir)
    {
        var b = CraftingStyle.SmallButton(text, 0, 18, 12);
        b.TooltipText = tooltip;
        b.MouseFilter = MouseFilterEnum.Stop;
        b.Pressed += () =>
        {
            if (_unit > 0) Requested?.Invoke(_unit, dir);
            AudioManager.Play(Sfx.UiClick);
        };
        return b;
    }

    /// <summary>Shows the worker's slot and hunger; <paramref name="canGive"/> = the hero has food that fits into the slot.</summary>
    public void Set(Unit u, bool canGive)
    {
        _unit = u?.Id ?? 0;
        if (u == null) return;
        bool has = u.FoodCount > 0 && u.FoodItem != null, hungry = WorkerFoodRules.IsHungry(u);
        HungerText = WorkerFoodRules.HungerText(u);
        string tip = $"Der Arbeiter ist {HungerText}.\n" + (has ? $"Er hat {u.FoodCount} {ItemDatabase.NameOf(u.FoodItem)} dabei." : "Er hat kein Essen dabei und holt es aus dem Lager.");
        if (!canGive) tip += has ? "\nMehr passt nicht hinein, oder dein Held hat kein passendes Essen." : "\nDein Held hat kein Essen zum Geben.";
        _slot.Set(has ? u.FoodItem : null, u.FoodCount, 0, tip, share: WorkerFoodRules.Satiety(u) / 100f);
        _title.AddThemeColorOverride("font_color", hungry ? UiTheme.Warning : UiTheme.AccentHover);
        _give.Visible = canGive;
        _take.Visible = has;
        _buttons.Visible = canGive || has;
    }
}
