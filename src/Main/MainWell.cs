using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks;

// Drinking at the well: a right click on a finished well walks a thirsty hero there (ClickCommands.HeroAt); Main sends a
// TownDrinkCommand: the authority raises the water over a few seconds for free (GameAuthority.TownCentre.cs), the figure
// shows the drinking gesture (PlayerWellDrink.cs). A left click opens the well's window (its worker, the water it draws).
public partial class Main
{
    void DrinkAtWell(Building well)
    {
        _session.Actions?.Send(new TownDrinkCommand(well.Id));
        _hud.Feed.Message(VillageRules.TextDrinkAtWell);
    }
}
