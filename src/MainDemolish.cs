using System.Collections.Generic;
using System.Linq;
using Godot;
using ModularSandbox.Core;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.UI;
using ModularSandbox.World;

namespace ModularSandbox;

// 0.39 demolish tool in the game flow (build menu side: BuildMenuMarks.cs):
// - Key "toggle_demolish" (Entf) opens the build menu with the tool, the same key closes it. Not in caves, not while a
//   text field has the focus.
// - Buildings clicked with the tool form one list: the hero works them off in the clicked order. Those in reach are started
//   at once, so workers with "Bauen" help as before; those beyond the reach start when he arrives (the server's reach check
//   stays). A second click takes a waiting one back; WASD, another order or Esc ends the list; no way = message, next one.
// - The clan's marked trees and rocks: mirror of the server's ClearMarksEvents, markers in the world, hover texts.
public partial class Main
{
    /// <summary>Series number of the demolish list in the hero's queue (MainConstruction.cs).</summary>
    const int DemolishSeries = -2;

    ClearMarkSet _markSet = new();
    IGameActions _markActions;

    /// <summary>Marked trees and rocks of the local clan (tests).</summary>
    public ClearMarkSet MarkSet => _markSet;
    /// <summary>Buildings waiting for the hero to come and tear them down (tests).</summary>
    public IReadOnlyList<long> WaitingDemolitions => _autoQueue.Where(e => e.Raze != 0).Select(e => e.Raze).ToList();

    /// <summary>Authority side (single player, host, dedicated server; from InitVillage).</summary>
    void InitClearMarks(GameAuthority authority, WorldSession session)
    {
        session.ClearMarks ??= new ClearMarkStore();
        authority.ClearMarks = session.ClearMarks;
        authority.ClearMarksChanged -= OnClearMarksLog;
        authority.ClearMarksChanged += OnClearMarksLog;
    }

    static void OnClearMarksLog(string text) => GD.Print($"[marks] {text}");

    /// <summary>A game started (after the hero exists): mirror, markers, build menu and hover follow this session.</summary>
    void BindClearMarks()
    {
        if (_markActions != null) _markActions.EventReceived -= OnClearMarksEvent;
        _markSet = new ClearMarkSet();
        _markActions = _session?.Actions;
        if (_markActions != null) _markActions.EventReceived += OnClearMarksEvent;
        _markActions?.Send(new MarkNodesCommand(MarkNodesCommand.Sync)); // the server sends the clan's marks (Full)
        _hud.Build.Marks = _markSet;
        _hud.Build.DemolishWaits = id => _autoQueue.Any(e => e.Raze == id);
        if (_world?.Player is { } p)
        {
            p.NodeMarked = id => _markSet.Has(id);
            p.DemolishWaits = _hud.Build.DemolishWaits;
        }
        if (ClearMarkView.Ensure(_world, _markSet) is { } view) view.Hidden = () => HeroUnderground;
    }

    void OnClearMarksEvent(GameEvent e)
    {
        if (e is ClearMarksEvent m) _markSet.Apply(m.Full, m.Added, m.Removed);
    }

    /// <summary>Key "toggle_demolish": the tool on or off; false = the key belongs to a text field.</summary>
    bool ToggleDemolishTool()
    {
        if (GetViewport().GuiGetFocusOwner() is LineEdit or TextEdit) return false;
        var menu = _hud.Build;
        if (menu.IsOpen && menu.Current == BuildMenu.Mode.Remove)
        {
            menu.Close();
            return true;
        }
        if (HeroUnderground)
        {
            _hud.Feed.Message("In der Höhle gibt es nichts abzureißen", true);
            AudioManager.Play(Sfx.Denied);
            return true;
        }
        if (!menu.IsOpen) menu.Open();
        menu.SetMode(BuildMenu.Mode.Remove);
        return true;
    }

    /// <summary>The list of buildings clicked with the tool: a new one only when nothing of it is left.</summary>
    void StartDemolishSeries()
    {
        if (_autoSeries == DemolishSeries && _autoQueue.Count > 0) return;
        _autoSeries = int.MinValue;
        StartSeries(DemolishSeries);
        if (_world?.Player is not { } p) return;
        p.StopGathering();
        p.StopPickup();
        p.StopDrinking();
        p.StopUsing();
    }

    /// <summary>A tear-down in reach was sent: the hero hammers on it (after those before it).</summary>
    void QueueDemolished(Building b)
    {
        if (b == null || _state != State.Playing || _session == null) return;
        StartDemolishSeries();
        _autoQueue.RemoveAll(e => e.Site == b.Id || e.Raze == b.Id);
        _autoQueue.Add(new AutoEntry { Site = b.Id, Await = Time.GetTicksMsec() + 4000 });
    }

    /// <summary>A building beyond the reach was clicked: the hero goes there (or no longer does).</summary>
    void OnDemolishDeferred(Building b)
    {
        if (b == null || _state != State.Playing || _session == null) return;
        AudioManager.Play(Sfx.UiClick);
        if (_autoQueue.FirstOrDefault(e => e.Raze == b.Id) is { } waiting)
        {
            DropDemolishWalk(waiting);
            return;
        }
        StartDemolishSeries();
        _autoQueue.Add(new AutoEntry { Raze = b.Id });
    }

    void DropDemolishWalk(AutoEntry e)
    {
        var p = _world?.Player;
        if (e.Walking && p != null && p.HasTarget && Near(p.TargetX, p.TargetZ, e.WalkX, e.WalkZ)) p.ClearTarget();
        _autoQueue.Remove(e);
    }

    /// <summary>The head of the queue is a building to tear down beyond the reach: walk there, start it, then hammer.</summary>
    void TickDemolishWalk(PlayerCharacter p, AutoEntry e)
    {
        var b = _session.Buildings.Get(e.Raze);
        if (b == null)
        {
            DropDemolishWalk(e); // gone meanwhile
            return;
        }
        if (p.IsGathering || p.PickupTarget != null || p.IsDrinking || p.IsHeroWorking || p.IsBuilding || p.UseTarget != null)
        {
            CancelAutoBuild(); // another order meanwhile
            return;
        }
        bool running = DemolishRules.Running(b); // somebody else started it: help
        if (running || LocalNoReachLimit || PlacementWalk.Arrived(b.GetFootprint(), p.WorldX, p.WorldZ))
        {
            if (p.HasTarget) p.ClearTarget();
            if (!running) _session.Actions.Send(new RemoveBuildingCommand(b.Id));
            if (b.Construction != null)
            {
                _autoQueue.Remove(e); // a site goes at once, nothing to hammer
                return;
            }
            e.Raze = 0;
            e.Walking = false;
            e.Site = b.Id;
            e.Await = Time.GetTicksMsec() + 4000;
            return;
        }
        if (!e.Walking)
        {
            (e.WalkX, e.WalkZ) = PlacementWalk.ApproachPoint(b.GetFootprint(), p.WorldX, p.WorldZ);
            p.WalkTo(e.WalkX, e.WalkZ);
            e.Walking = true;
            return;
        }
        if (p.HasTarget && Near(p.TargetX, p.TargetZ, e.WalkX, e.WalkZ)) return; // on the way
        if (p.HasTarget || MovePressed())
        {
            CancelAutoBuild(); // a click elsewhere or WASD
            return;
        }
        _hud.Feed.Message($"{BuildingDatabase.Get(b.Def)?.Name ?? "Gebäude"}: kein Weg dorthin", true);
        _autoQueue.Remove(e);
    }

    static bool MovePressed() =>
        Input.IsActionPressed("move_forward") || Input.IsActionPressed("move_back") || Input.IsActionPressed("move_left") || Input.IsActionPressed("move_right");
}
