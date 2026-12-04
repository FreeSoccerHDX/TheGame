using Godot;

namespace ModularSandbox.UI;

/// <summary>
/// Full-screen drop target behind the inventory panel. Only visible while a slot of the window
/// is dragged, so it never blocks the world otherwise. Dropping here means "put on the ground".
/// </summary>
public partial class InventoryDropZone : Control
{
    InventoryWindow _window;

    public InventoryDropZone()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;
    }

    public void Init(InventoryWindow window) => _window = window;

    public override bool _CanDropData(Vector2 atPosition, Variant data) => _window != null && _window.IsOwnDrag(data, out _);

    public override void _DropData(Vector2 atPosition, Variant data)
    {
        if (_window != null && _window.IsOwnDrag(data, out int from)) _window.DropOutside(from);
    }
}
