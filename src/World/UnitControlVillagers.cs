using System.Linq;
using Godot;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.World;

// 0.36 (agent E, playtest feedback): "," cycles through ALL own villagers (workers and soldiers, free or inside a
// building – asleep in a house, in a mine or workshop) and pans the camera to each; one selected worker takes items
// from the hero's inventory (Shift+click or a drag onto the selection panel: WorkerGiveCommand, the authority moves
// only what fits and only food or his tools); "Rausholen" in a building window selects the worker it brought out.
public partial class UnitView
{
    int _villagerCursor = -1;

    /// <summary>Own villagers in the order "," walks through them (by id).</summary>
    System.Collections.Generic.List<Unit> Villagers() =>
        _store.All.Where(u => u.Team == LocalTeam && !CombatRules.IsHostile(u) && (u.Kind == UnitRules.Worker || MilitaryRules.IsSoldier(u))).OrderBy(u => u.Id).ToList();

    /// <summary>Selects the next own villager after the selected one (also inside buildings) and pans the camera to it.</summary>
    public void SelectNextVillager()
    {
        var all = Villagers();
        if (all.Count == 0) return;
        int at = -1;
        if (_selected.Count == 1) at = all.FindIndex(u => u.Id == _selected.First());
        if (at < 0) at = _villagerCursor;
        _villagerCursor = (at + 1) % all.Count;
        SelectOnly(all[_villagerCursor].Id);
    }

    /// <summary>Selects just this own unit and pans the camera to it (",", "Rausholen").</summary>
    public void SelectOnly(long id)
    {
        if (_store.Get(id) is not { } u || u.Team != LocalTeam) return;
        _selected.Clear(); _ships.Clear(); // 0.40
        if (_view.Player != null) _view.Player.FreeCamSelected = false;
        _selected.Add(id);
        RefreshPanel();
        LookAt(id);
    }

    /// <summary>0.40: no unit selected any more (tests).</summary>
    public void ClearSelection()
    {
        _selected.Clear();
        RefreshPanel();
    }

    /// <summary>"im Haus", "in der Mine" … for a selected unit inside a building, else null.</summary>
    string InsideText(Unit u)
    {
        if (u == null || u.Activity != UnitActivity.Inside) return null;
        long id = u.Home != 0 ? u.Home : u.Target;
        var b = _view.Session?.Buildings?.Get(id);
        return $"im Gebäude: {BuildingDatabase.Get(b?.Def)?.Name ?? "Gebäude"}";
    }

    /// <summary>The one own worker selected now (null for none, several or a soldier).</summary>
    public Unit SelectedWorker =>
        _selected.Count == 1 && _store.Get(_selected.First()) is { } u && u.Team == LocalTeam && u.Kind == UnitRules.Worker ? u : null;

    /// <summary>Gives inventory slot <paramref name="slot"/> to the selected worker (Shift+click, drop); false = no worker selected.</summary>
    public bool GiveToSelectedWorker(int slot)
    {
        var u = SelectedWorker;
        var actions = _view.Session?.Actions;
        var inv = _view.Session?.Inventory;
        if (u == null || actions == null || inv == null || slot < 0 || slot >= inv.SlotCount || inv[slot].IsEmpty) return false;
        actions.Send(new WorkerGiveCommand(u.Id, slot));
        Core.AudioManager.Play(Core.Sfx.UiClick);
        _panelRefresh = 0.2;
        return true;
    }

    /// <summary>True if the screen point is over the selection panel of one selected worker (drop target).</summary>
    public bool OverWorkerPanel(Vector2 screen) =>
        SelectedWorker is { } w && ((_panel != null && _panel.WorkerDropRect.HasPoint(screen)) || PickUnit(screen)?.Id == w.Id); // the panel or the figure itself
}
