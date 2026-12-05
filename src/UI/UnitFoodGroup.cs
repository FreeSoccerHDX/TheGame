using System;
using Godot;
using ModularSandbox.Core;
using ModularSandbox.Game;

namespace ModularSandbox.UI;

/// <summary>
/// 0.15: the food slot of a single selected worker in the unit panel: the slot (item and count), the hunger
/// ("satt 80 %", "hungrig") and two buttons — "Geben" puts food from the hero's inventory into the slot,
/// "Nehmen" takes it back (UnitControl sends WorkerFoodCommand; the authority checks reach and room).
/// </summary>
public partial class UnitFoodGroup : VBoxContainer
{
    readonly Label _title;
    readonly UnitSlotView _slot = new();
    readonly Button _give;
    readonly Button _take;
    long _unit;

    /// <summary>A button was pressed: unit id, +1 = give food, -1 = take it out.</summary>
    public event Action<long, int> Requested;

    /// <summary>The slot view (tests, screenshots).</summary>
    public UnitSlotView Slot => _slot;
    /// <summary>"satt 80 %" / "hungrig – kein Essen" (tests).</summary>
    public string HungerText => _title.TooltipText;
    public Button GiveButton => _give;
    public Button TakeButton => _take;

    public UnitFoodGroup()
    {
        AddThemeConstantOverride("separation", 2);
        MouseFilter = MouseFilterEnum.Ignore;
        _title = UiTheme.Label("Essen", 12, UiTheme.AccentHover, bold: true);
        _title.HorizontalAlignment = HorizontalAlignment.Center;
        _title.MouseFilter = MouseFilterEnum.Pass;
        AddChild(_title);
        var row = UiTheme.HBox(4);
        row.MouseFilter = MouseFilterEnum.Ignore;
        row.AddChild(_slot);
        var buttons = UiTheme.VBox(3);
        buttons.MouseFilter = MouseFilterEnum.Ignore;
        _give = Small("Geben", "Essen aus deinem Inventar in den Essplatz des Arbeiters legen (du musst in der Nähe stehen)", +1);
        _take = Small("Nehmen", "Das Essen des Arbeiters in dein Inventar nehmen", -1);
        buttons.AddChild(_give);
        buttons.AddChild(_take);
        row.AddChild(buttons);
        AddChild(row);
    }

    Button Small(string text, string tooltip, int dir)
    {
        var b = UiTheme.Button(text, 64, 22, 12);
        b.FocusMode = FocusModeEnum.None;
        b.TooltipText = tooltip;
        b.MouseFilter = MouseFilterEnum.Stop;
        b.Pressed += () =>
        {
            if (_unit > 0) Requested?.Invoke(_unit, dir);
            AudioManager.Play(Sfx.UiClick);
        };
        return b;
    }

    /// <summary>Shows the worker's slot and hunger; <paramref name="canGive"/> = the hero has food to give.</summary>
    public void Set(Unit u, bool canGive)
    {
        _unit = u?.Id ?? 0;
        if (u == null) return;
        bool has = u.FoodCount > 0 && u.FoodItem != null;
        string hunger = WorkerFoodRules.HungerText(u);
        _slot.Set(has ? u.FoodItem : null, u.FoodCount, 0, hunger);
        _title.Text = has ? $"Essen: {u.FoodCount} {ItemDatabase.NameOf(u.FoodItem)}" : "Essen: leer";
        _title.TooltipText = hunger;
        _title.AddThemeColorOverride("font_color", WorkerFoodRules.IsHungry(u) ? UiTheme.Warning : UiTheme.AccentHover);
        _give.Disabled = !canGive;
        _take.Disabled = !has;
    }
}
