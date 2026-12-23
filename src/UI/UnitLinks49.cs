using System;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

/// <summary>0.49: names of gnomes in windows that can be clicked: Main selects the unit and moves the camera there.</summary>
public static class UnitLinks
{
    /// <summary>A name was clicked: the unit's id.</summary>
    public static event Action<long> Clicked;

    public static void Open(long id)
    {
        if (id != 0) Clicked?.Invoke(id);
    }

    /// <summary>Makes a label a link to the unit <paramref name="id"/> names at the click (0 = plain text then).</summary>
    public static void Attach(Label label, Func<long> id)
    {
        label.GuiInput += e =>
        {
            if (e is not InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } || id() is not (not 0 and var unit)) return;
            label.AcceptEvent();
            Core.AudioManager.Play(Core.Sfx.UiClick);
            Open(unit);
        };
    }

    /// <summary>Shows whether the label is a link now: hand pointer and tooltip.</summary>
    public static void Mark(Label label, Unit unit, string tooltip = null)
    {
        bool link = unit != null;
        label.MouseFilter = link || !string.IsNullOrEmpty(tooltip) ? Control.MouseFilterEnum.Stop : Control.MouseFilterEnum.Ignore;
        label.MouseDefaultCursorShape = link ? Control.CursorShape.PointingHand : Control.CursorShape.Arrow;
        string jump = link ? $"Klick: {GnomeNames.Full(unit)} auswählen und zeigen" : "";
        label.TooltipText = string.IsNullOrEmpty(tooltip) ? jump : link ? $"{tooltip}\n\n{jump}" : tooltip;
    }
}
