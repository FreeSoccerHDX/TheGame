using System.Collections.Generic;
using Godot;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.UI;
using ModularSandbox.World;

namespace ModularSandbox;

// 0.13: the hero works at a production building himself (HeroWorkRules). 0.15: a click on a field, mill, fisher,
// hunter, gatherer, forester, well or mine walks there (PlayerGathering.StartUsing) and opens the building's window
// (StorageWindow with the WorkplaceSection: storage, workers, recipe); its button "Mitarbeiten" starts the work:
// the figure works there (PlayerHeroWork.cs) and Main sends a HeroWorkCommand; the authority counts him like one
// more worker while he stays close (GameAuthority.HeroWork.cs). Walking away or "Mitarbeit beenden" ends it
// (stop command). Every player's work is followed through HeroWorkEvents (logs, tests).
public partial class Main
{
    IGameActions _heroWorkActions;
    PlayerCharacter _heroWorkFigure;
    /// <summary>Players working at buildings as reported by the authority: net id → (building, busy).</summary>
    readonly Dictionary<int, (long Building, bool Busy)> _heroWorkers = new();

    /// <summary>Who works where (tests, logs): net id → (building, busy).</summary>
    public IReadOnlyDictionary<int, (long Building, bool Busy)> HeroWorkers => _heroWorkers;

    /// <summary>
    /// VillageBuildingUsed: the hero reached a village work building (field, mill, mine …); true = handled.
    /// 0.15: a click opens its window (storage, workers, recipe; StorageWindow + WorkplaceSection) – the hero
    /// works there only after "Mitarbeiten" in that window.
    /// </summary>
    bool HeroWorkUsed(Building building, BuildingDef def)
    {
        if (!HeroWorkRules.CanWork(def) || building.Construction != null) return false;
        if (_world?.Player == null || _session?.Actions == null) return true;
        if (WellDrinkUsed(building, def)) return true; // 0.31: a thirsty hero drinks at the well (MainWell.cs)
        OpenWorkBuilding(building.Id);
        return true;
    }

    /// <summary>0.15: the window of a work building with the inventory (like a chest's).</summary>
    void OpenWorkBuilding(long buildingId)
    {
        HookWorkplaceWindow();
        if (!_hud.Inventory.IsOpen) _hud.Inventory.Toggle(_session.Inventory);
        StationWindow.Find(_hud)?.Close();
        VillageWindow.Find(_hud)?.Close();
        _hud.Storage.Open(buildingId);
        if (_pressWorkOn == buildingId) // tests: "click" Mitarbeiten in the window
        {
            _pressWorkOn = 0;
            _hud.Storage.Workplace.PressWork();
        }
    }

    long _pressWorkOn;
    bool _workplaceHooked;

    /// <summary>Tests: walk to the building like a click (the window opens) and press "Mitarbeiten" there.</summary>
    public void StartUsingToWork(Building building)
    {
        if (building == null || _world?.Player == null) return;
        _pressWorkOn = building.Id;
        _world.Player.StartUsing(building);
    }

    /// <summary>0.15: "Mitarbeiten" / "Mitarbeit beenden" in the building window.</summary>
    void HookWorkplaceWindow()
    {
        if (_workplaceHooked || _hud?.Storage == null) return;
        _workplaceHooked = true;
        var w = _hud.Storage.Workplace;
        w.HeroWorkId = () => _world?.Player?.HeroWorkId ?? 0;
        _hud.Storage.Tower.RepairPressed += id => // 0.31: "Selbst reparieren" in the watchtower window
        {
            var t = _session?.Buildings?.Get(id);
            if (t != null && _state == State.Playing && DefenseRules.NeedsRepair(t)) StartHeroBuild(t);
        };
        w.WorkToggled += (id, start) =>
        {
            var p = _world?.Player;
            if (p == null || _session?.Actions == null || _state != State.Playing) return;
            if (!start)
            {
                if (p.HeroWorkId == id) p.EndHeroWork(); // sends the stop (OnHeroWorkEnded)
                return;
            }
            var b = _session.Buildings.Get(id);
            if (b == null || b.Construction != null) return;
            if (!HeroWorkRules.InReach(b.GetFootprint(), p.WorldX, p.WorldZ, 0.3))
            {
                _hud.Feed.Message(GameAuthority.TextTooFar);
                return;
            }
            StartHeroWork(b);
        };
    }

    /// <summary>Starts the hero's work at a building next to him (tests call it directly).</summary>
    public void StartHeroWork(Building building)
    {
        var p = _world?.Player;
        if (p == null || building == null || _session?.Actions == null) return;
        StopHeroBuild();
        CancelAutoBuild();
        HookHeroWork();
        p.BeginHeroWork(building);
        _session.Actions.Send(new HeroWorkCommand(building.Id));
    }

    /// <summary>Every frame (TickVillage): follows the session's actions and the figure.</summary>
    void HookHeroWork()
    {
        var actions = _session?.Actions;
        if (!ReferenceEquals(actions, _heroWorkActions))
        {
            if (_heroWorkActions != null) _heroWorkActions.EventReceived -= OnHeroWorkEvent;
            _heroWorkActions = actions;
            _heroWorkers.Clear();
            if (actions != null) actions.EventReceived += OnHeroWorkEvent;
        }
        if (_world?.Buildings != null) _world.Buildings.HeroWorkers = _heroWorkers; // the bar above the building (BuildingViewHeroBars.cs)
        HookWorkplaceWindow(); // 0.15
        var p = _world?.Player;
        if (ReferenceEquals(p, _heroWorkFigure)) return;
        if (_heroWorkFigure != null && IsInstanceValid(_heroWorkFigure)) _heroWorkFigure.HeroWorkEnded -= OnHeroWorkEnded;
        _heroWorkFigure = p;
        if (p != null) p.HeroWorkEnded += OnHeroWorkEnded;
    }

    /// <summary>The figure stopped working on this side (walked away …): tell the authority.</summary>
    void OnHeroWorkEnded(long buildingId)
    {
        if (_state != State.Playing) return;
        _session?.Actions?.Send(new HeroWorkCommand(buildingId, true));
    }

    /// <summary>MP test: a moment after a hero started working, the bar above the building on this side ("[mp] herobar …").</summary>
    async System.Threading.Tasks.Task MpLogHeroBar(int netId, long buildingId)
    {
        await ToSignal(GetTree().CreateTimer(1.2), SceneTreeTimer.SignalName.Timeout);
        if (!IsInsideTree() || _world?.Buildings == null) return;
        string text = _world.Buildings.HeroBarText(buildingId, anyRange: true);
        GD.Print($"[mp] herobar net={netId} building=#{buildingId} shown={text != null} text='{text}'");
    }

    void OnHeroWorkEvent(GameEvent e)
    {
        if (e is not HeroWorkEvent h) return;
        if (h.Working) _heroWorkers[h.NetId] = (h.BuildingId, h.Busy);
        else _heroWorkers.Remove(h.NetId);
        if (_args?.Has("mp-test") == true)
        {
            GD.Print($"[mp] herowork net={h.NetId} building=#{h.BuildingId} working={h.Working} busy={h.Busy}");
            if (h.Working && h.Busy) _ = MpLogHeroBar(h.NetId, h.BuildingId); // 0.13: the bar above the building (BuildingViewHeroBars.cs)
        }
        var p = _world?.Player;
        if (p == null || _heroWorkActions == null || h.NetId != _heroWorkActions.LocalNetId) return;
        if (!h.Working)
        {
            if (p.HeroWorkId == h.BuildingId) p.EndHeroWork(quiet: true);
        }
        else if (p.HeroWorkId == h.BuildingId) p.HeroWorkBusy = h.Busy;
    }
}
