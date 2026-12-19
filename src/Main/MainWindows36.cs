using Godot;
using Gnomeworks.Game;
using Gnomeworks.UI;

namespace Gnomeworks;

// 0.36 (agent E) windows and selection: the building window parts (work area button, occupants with "Rausholen")
// and the inventory's way into the selected worker (Shift+click, drag onto the selection panel). The combined
// inventory/hero window is HeroInventoryDock (bound in BindRunes); "," is UnitControlVillagers.cs.
public partial class Main
{
    static bool _windows36Registered;

    void RegisterWindows36()
    {
        if (_windows36Registered) return;
        _windows36Registered = true;
        FactorySection.Register(); // 0.46: what the Fabrik makes (FactorySection.cs)
        GroundSection.Register(); // forester, field, well: the ground of the region (GroundSection.cs)
        TransportSection.Register(); // "Träger schicken" (TransportSection.cs)
        WorkAreaSection.Register();
        WonderSection.Register(); // 0.46
        FuelSection.Register(); // 0.39: fuel order, wood reserve (FuelSection.cs)
        FocusSection.Register(); // 0.40: "Fokus" of a mine (FocusSection.cs)
        HarbourSection.Register(); // 0.40: ships (HarbourSection.cs)
        DroneSection.Register(); // 0.46: drones of a Drohnenhafen (DroneSection46.cs)
        HousingSection.Register(); // 0.45: places, residents, needs of a house (HousingSection45.cs)
        OccupantsSection.Register();
        OccupantsSection.KickPressed += id => _world?.Units?.SelectOnly(id); // he comes out selected: the player gives the order
    }

    void BindWindows36()
    {
        var inv = _hud.Inventory;
        inv.QuickGive = slot => _world?.Units?.GiveToSelectedWorker(slot) == true;
        inv.QuickGiveHint = () => _world?.Units?.SelectedWorker == null ? null
            : HeroInventoryDock.Find(_hud) is { HeroShown: true } ? WorkerGiveRules.TextHintFolded : WorkerGiveRules.TextHint;
        inv.ExternalDrop = (slot, at) =>
        {
            if (_world?.Units is { } units && units.OverWorkerPanel(at)) return units.GiveToSelectedWorker(slot);
            return CharacterWindow.Find(_hud) is { IsOpen: true } hero && hero.PanelRect.HasPoint(at); // never onto the ground through the hero half
        };
        inv.ExternalDropHint = at =>
            _world?.Units is { } units && units.OverWorkerPanel(at) ? "Dem Arbeiter geben"
            : CharacterWindow.Find(_hud) is { IsOpen: true } hero && hero.PanelRect.HasPoint(at) ? "" : null;
    }
}
