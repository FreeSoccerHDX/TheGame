using ModularSandbox.UI;
using ModularSandbox.World;

namespace ModularSandbox;

// 0.16 (agent A): power poles and industry – opening the building window of a power building without other use
// (pole, lamp, water wheel); its network part is PowerSection (src/UI/PowerSection.cs).
public partial class Main
{
    /// <summary>Main.OnBuildingUsed: the building window of a power pole (network line, range circle, connection lines).</summary>
    void OpenPowerBuilding(long buildingId)
    {
        _hud.Crafting.Close();
        StationWindow.Find(_hud)?.Close();
        VillageWindow.Find(_hud)?.Close();
        _hud.GetNodeOrNull<MachineWindow>("Machine")?.Close();
        _hud.Storage.Open(buildingId);
    }
}
