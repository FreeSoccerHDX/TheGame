using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.UI;

namespace Gnomeworks;

// 0.49 tear down from the building's own window (row DemolishStrip in every building window; Entf with the window open means
// that building), and the build menu's messages and pipette key.
public partial class Main
{
    readonly List<DemolishStrip> _demolishStrips = new();

    /// <summary>The "Abreißen" row of the open building window (null = none; tests).</summary>
    public DemolishStrip OpenDemolishStrip => _demolishStrips.FirstOrDefault(s => IsInstanceValid(s) && s.Building != null);

    /// <summary>A game started: the row in every building window (once per window).</summary>
    void BindDemolishStrips()
    {
        _hud.Build.Told -= BuildTold;
        _hud.Build.Told += BuildTold;
        _demolishStrips.Clear();
        AttachStrips(_hud);
    }

    void BuildTold(string text) => _hud.Feed.Message(text, true);

    void AttachStrips(Node node)
    {
        foreach (var c in node.GetChildren())
        {
            var strip = c switch
            {
                StorageWindow w => Strip(w, () => w.BuildingId),
                StationWindow w => Strip(w, () => w.BuildingId),
                VillageWindow w => Strip(w, () => w.LookOnly ? 0 : w.BuildingId), // 0.52.1: only a look from afar
                TroopWindow w => Strip(w, () => w.BuildingId),
                ResearchWindow w => Strip(w, () => w.LookOnly ? 0 : w.BuildingId),
                MachineWindow w => Strip(w, () => w.BuildingId),
                PortalWindow w => Strip(w, () => w.BuildingId),
                _ => null,
            };
            if (strip != null) _demolishStrips.Add(strip);
            else if (c is CanvasLayer or Control { Visible: true }) AttachStrips(c);
        }
    }

    DemolishStrip Strip(Control window, System.Func<long> id) => DemolishStrip.Attach(window, id, () => _session, b => _hud.Build.RemoveBuilding(b));

    /// <summary>Entf with a building window open: tears that building down (or stops it). False = no such window.</summary>
    bool DemolishOpenWindow()
    {
        if (OpenDemolishStrip?.Building is not { } b) return false;
        _hud.Build.RemoveBuilding(b);
        return true;
    }

    /// <summary>Key "build_pick": the building under the mouse once more in the hand.</summary>
    bool PickBuildingKey()
    {
        if (HeroUnderground || GetViewport().GuiGetFocusOwner() is LineEdit or TextEdit) return false;
        return _hud.Build.PickUnderMouse();
    }
}
