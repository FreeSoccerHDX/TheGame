using System;
using Godot;
using Gnomeworks.Net;

namespace Gnomeworks.UI;

/// <summary>
/// 0.49: the buttons below the slots of a player storage: "Alles nehmen", "Sortieren", "Gleiches einlagern" and "Alles
/// einlagern" (StorageBulkCommand; the authority moves the stacks).
/// </summary>
public partial class StorageBulkBar : GridContainer
{
    readonly Button _take, _same, _all, _sort;

    public StorageBulkBar(Action<StorageBulk> pressed)
    {
        Name = "Bulk";
        Columns = 2;
        MouseFilter = MouseFilterEnum.Ignore;
        AddThemeConstantOverride("h_separation", 6);
        AddThemeConstantOverride("v_separation", 6);
        _take = Add("Alles nehmen", "Alles, was hier liegt, ins Inventar nehmen – so viel hineinpasst", StorageBulk.TakeAll, pressed);
        _sort = Add("Sortieren", "Gleiches zusammenlegen und nach Art und Namen ordnen", StorageBulk.Sort, pressed);
        _same = Add("Gleiches einlagern", "Aus dem Inventar nur das hineinlegen, wovon hier schon etwas liegt", StorageBulk.PutSame, pressed);
        _all = Add("Alles einlagern", "", StorageBulk.PutAll, pressed);
    }

    Button Add(string text, string tooltip, StorageBulk action, Action<StorageBulk> pressed)
    {
        var b = CraftingStyle.SmallButton(text, 0, 30, 13);
        b.Name = action.ToString();
        b.TooltipText = tooltip;
        b.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        b.Pressed += () => pressed(action);
        AddChild(b);
        return b;
    }

    /// <summary>The button of an action (tests).</summary>
    public Button ButtonOf(StorageBulk action) => action switch { StorageBulk.TakeAll => _take, StorageBulk.PutSame => _same, StorageBulk.PutAll => _all, _ => _sort };

    public void Show(bool visible, bool accepts, bool filled, bool can)
    {
        Visible = visible;
        if (!visible) return;
        _same.Visible = _all.Visible = accepts;
        _take.Disabled = _sort.Disabled = !filled || !can;
        _same.Disabled = !filled || !can;
        _all.Disabled = !can;
        string tip = "Dein ganzes Inventar hineinlegen – so viel hineinpasst." + (Core.GameSettings.Current.KeepProvisions
            ? "\n" + Game.HeroKeepRules.TextTooltip + "\n(„Proviant und Ausrüstung behalten“ stellst du im Fenster des Dorflagers um.)" : "");
        if (_all.TooltipText != tip) _all.TooltipText = tip;
    }
}
