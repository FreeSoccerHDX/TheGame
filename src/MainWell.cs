using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.World;

namespace ModularSandbox;

// 0.31: drinking at the well. A left click on a finished well walks the hero there (PlayerGathering.StartUsing); when he
// arrives thirsty (hunger and thirst on), Main sends a TownDrinkCommand for the well: the authority raises the water over
// a few seconds for free (GameAuthority.TownCentre.cs), the figure shows the drinking gesture (PlayerWellDrink.cs).
// Without thirst the click opens the well's window as before (its worker, the water it draws). The hero does not work
// at the well any more ("Mitarbeiten" is hidden there); workers keep drawing water for the stock. The town centre's
// "Trinken" stays only while the village has no finished well (the start, worlds from before 0.31 without a well).
public partial class Main
{
    /// <summary>The hero reached a well: drink when thirsty (true = handled), otherwise the window opens.</summary>
    bool WellDrinkUsed(Building building, BuildingDef def)
    {
        if (!VillageRules.IsWell(def) || building.Construction != null || _session == null) return false;
        if (!_session.NeedsEnabled || !VitalsRules.HasRoom(_session.Vitals?.Water ?? PlayerVitals.Max)) return false;
        _session.Actions.Send(new TownDrinkCommand(building.Id));
        _hud.Feed.Message(VillageRules.TextDrinkAtWell);
        return true;
    }
}
