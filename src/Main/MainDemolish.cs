using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;
using Gnomeworks.World;

namespace Gnomeworks;

// 0.39 demolish tool in the game flow (build menu side: BuildMenuMarks.cs):
// - Key "toggle_demolish" (Entf) opens the build menu with the tool, the same key closes it. Not in caves, not while a
//   text field has the focus.
// - Buildings clicked with the tool form one list: the hero works them off in the clicked order. 0.49: all of them start at
//   once, however far they are, so workers with "Bauen" help. A second click stops a tear-down; WASD or another order only
//   ends the hero's list, the tear-downs go on.
// - The clan's marked trees and rocks: mirror of the server's ClearMarksEvents, markers in the world, hover texts.
public partial class Main
{
    /// <summary>Series number of the demolish list in the hero's queue (MainConstruction.cs).</summary>
    const int DemolishSeries = -2;

    ClearMarkSet _markSet = new();
    IGameActions _markActions;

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
        BindDemolishStrips(); // 0.49
        if (_world?.Player is { } p)
        {
            p.NodeMarked = id => _markSet.Has(id);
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
        if (!menu.IsOpen && DemolishOpenWindow()) return true; // 0.49: the building of the open window (MainDemolish49.cs)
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
        if (b == null || _state != State.Playing || _session == null || LeftToWorkers(b)) return;
        StartDemolishSeries();
        _autoQueue.RemoveAll(e => e.Site == b.Id);
        _autoQueue.Add(new AutoEntry { Site = b.Id, Await = Time.GetTicksMsec() + 4000 });
    }

    static bool MovePressed() =>
        UI.TextFocus.Pressed("move_forward") || UI.TextFocus.Pressed("move_back") || UI.TextFocus.Pressed("move_left") || UI.TextFocus.Pressed("move_right");
}
