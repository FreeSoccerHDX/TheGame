using System.Collections.Generic;
using Godot;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.UI;
using ModularSandbox.World;

namespace ModularSandbox;

// 0.13: the hero works at a production building himself (HeroWorkRules). A click on a field, mill, fisher,
// hunter, gatherer or well walks there (PlayerGathering.StartUsing); arriving starts the work: the figure
// works there (PlayerHeroWork.cs) and Main sends a HeroWorkCommand; the authority counts him like one more
// worker while he stays close (GameAuthority.HeroWork.cs). A second click on the same building opens its
// store (look and take out). Walking away ends it (stop command). Every player's work is followed through
// HeroWorkEvents (logs, tests).
public partial class Main
{
    IGameActions _heroWorkActions;
    PlayerCharacter _heroWorkFigure;
    /// <summary>Players working at buildings as reported by the authority: net id → (building, busy).</summary>
    readonly Dictionary<int, (long Building, bool Busy)> _heroWorkers = new();

    /// <summary>Who works where (tests, logs): net id → (building, busy).</summary>
    public IReadOnlyDictionary<int, (long Building, bool Busy)> HeroWorkers => _heroWorkers;

    /// <summary>VillageBuildingUsed: the hero reached a building he can work at; true = handled.</summary>
    bool HeroWorkUsed(Building building, BuildingDef def)
    {
        if (!HeroWorkRules.CanWork(def) || building.Construction != null) return false;
        var p = _world?.Player;
        if (p == null || _session?.Actions == null) return false;
        if (p.HeroWorkId == building.Id)
        {
            // Second click: the store of the building (look and take out only).
            if (def.StorageSlots <= 0) return true;
            if (!_hud.Inventory.IsOpen) _hud.Inventory.Toggle(_session.Inventory);
            StationWindow.Find(_hud)?.Close();
            _hud.Storage.Open(building.Id);
            return true;
        }
        StartHeroWork(building);
        return true;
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
