using Godot;

namespace Gnomeworks.UI;

/// <summary>
/// 0.49: a window or box of the HUD that is used with the mouse. In first person (caves) the mouse is caught; while one of
/// these needs it, it is free (Main.CaveUiBlocker). Every new window of the HUD implements this (checked by the CoreTests).
/// </summary>
public interface INeedsMouse
{
    /// <summary>It needs the mouse now; by default as long as it is visible.</summary>
    bool NeedsMouse => this is CanvasItem { Visible: true };
}
