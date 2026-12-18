using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

// 0.45 (agent P): the population limit line of the town centre window: "Bevölkerung 19 / 40 (Zeitalter)". The limit comes
// from the authority (VillageEvent capacity: housing, age cap, world option); the reason is worked out here from the
// housing and the age the client sees (Game.PopulationRules).
public partial class VillageWindow
{
    Label _popCap45;

    /// <summary>Tests: the text of the limit line.</summary>
    public string PopulationCapText45 => _popCap45?.Text ?? "";

    void RefreshPopCap45(int workers, int cap)
    {
        if (_popCap45 == null) return;
        int housing = VillageRules.Capacity(_store?.All, Team);
        int age = TechRules.AgeIndex(_session?.Tech?.Of(Team));
        _popCap45.Text = PopulationRules.Text(workers, housing, age, cap);
    }
}
