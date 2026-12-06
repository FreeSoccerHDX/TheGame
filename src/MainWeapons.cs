using ModularSandbox.UI;

namespace ModularSandbox;

// 0.34 weapons (agent D): the first-person hotbar of the hero's weapon and tool slots (UI/GearHotbar.cs).
public partial class Main
{
    /// <summary>A game started (BindVillage): the hotbar follows the first-person view.</summary>
    void BindGear()
    {
        if (_hud == null) return;
        GearHotbar.Ensure(_hud).Bind(_world, _session);
    }
}
