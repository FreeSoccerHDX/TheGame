using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.UI;

namespace ModularSandbox.World;

/// <summary>
/// 0.30 military: commanding soldiers (part of the unit selection, <see cref="UnitView"/>).
/// <list type="bullet">
/// <item>Selecting (click, Shift-click, box) and right-click orders work as for workers: ground = move,
///   enemy = attack (soldiers also units of factions at war; the authority checks war and PvP).</item>
/// <item>"troop_patrol" (T): the next right click on the ground patrols between here and there.</item>
/// <item>"troop_hold" (G): hold position (only fight what is in reach).</item>
/// <item>"troop_stance" (V): angriffslustig → defensiv → Stellung halten.</item>
/// <item>Ctrl+1–9 stores the selection as a group, 1–9 selects it (only if the group has living own units;
///   otherwise the key stays with the hero's abilities).</item>
/// <item>"Sammelpunkt setzen" in the troop window: the next right click on the ground sets the rally point.</item>
/// </list>
/// Everything goes to the authority as TroopCommand / UnitOrderCommand (it checks the team).
/// </summary>
public partial class UnitView
{
    public const string TroopHintText = "Rechtsklick: bewegen / angreifen · T Patrouille · G Stellung halten · V Haltung · Strg+1–9 Gruppe speichern, 1–9 wählen";
    public const string PatrolHintText = "Patrouille: Rechtsklick auf den Zielpunkt · Esc bricht ab";
    public const string RallyHintText = "Sammelpunkt: Rechtsklick auf den Boden · Esc bricht ab";

    readonly Dictionary<int, List<long>> _groups = new();
    bool _patrolMode;

    /// <summary>The last troop command sent (tests).</summary>
    public TroopCommand LastTroopCommand { get; private set; }
    /// <summary>True while the next right click sets a patrol (tests).</summary>
    public bool PatrolMode => _patrolMode;

    List<long> SelectedSoldiers() =>
        _selected.Select(_store.Get).Where(u => u != null && MilitaryRules.IsSoldier(u) && u.Team == LocalTeam).Select(u => u.Id).OrderBy(id => id).ToList();

    bool IsTroopOrderTarget(Unit target) =>
        target != null && target.Team > 0 && target.Team != LocalTeam && SelectedSoldiers().Count > 0;

    bool HandleTroopInput(InputEvent e)
    {
        if (e.IsActionPressed("ui_cancel") && (_patrolMode || TroopWindow.PendingRally != 0))
        {
            _patrolMode = false;
            TroopWindow.PendingRally = 0;
            RefreshPanel();
            return true;
        }
        if (e is InputEventMouseButton mb && e.IsActionPressed("move_to"))
        {
            if (TroopWindow.PendingRally != 0)
            {
                if (!_view.PickGround(mb.Position, out double x, out double z)) return true;
                SendTroops(new TroopCommand(null, "rally", x, z, TroopWindow.PendingRally));
                TroopWindow.PendingRally = 0;
                ShowMarker(x, z);
                RefreshPanel();
                return true;
            }
            if (_patrolMode)
            {
                _patrolMode = false;
                var ids = SelectedSoldiers();
                if (ids.Count > 0 && _view.PickGround(mb.Position, out double x, out double z))
                {
                    SendTroops(new TroopCommand(ids, "patrol", x, z));
                    ShowMarker(x, z);
                }
                RefreshPanel();
                return true;
            }
            return false;
        }
        if (e is InputEventKey { Echo: true }) return false;
        bool patrol = e.IsActionPressed("troop_patrol"), hold = e.IsActionPressed("troop_hold"), stance = e.IsActionPressed("troop_stance");
        if (!patrol && !hold && !stance) return false;
        var soldiers = SelectedSoldiers();
        if (soldiers.Count == 0) return false;
        if (patrol)
        {
            _patrolMode = true;
            RefreshPanel();
        }
        else if (hold) SendTroops(new TroopCommand(soldiers, "hold"));
        else
        {
            var first = _store.Get(soldiers[0]);
            int next = ((first?.Stance ?? 0) + 1) % 3;
            SendTroops(new TroopCommand(soldiers, "stance", Value: next));
        }
        return true;
    }

    /// <summary>Ctrl+digit stores, digit selects a group (true = consumed).</summary>
    bool HandleGroupKeys(InputEvent e)
    {
        if (e is not InputEventKey { Pressed: true, Echo: false } k || k.AltPressed) return false;
        var player = _view.Player;
        if (player == null || !player.InputEnabled || player.InBuildMode) return false;
        if (GetViewport()?.GuiGetFocusOwner() is LineEdit or TextEdit) return false;
        var key = k.PhysicalKeycode != Key.None ? k.PhysicalKeycode : k.Keycode;
        int n = key >= Key.Key1 && key <= Key.Key9 ? (int)(key - Key.Key1) + 1 : 0;
        if (n == 0) return false;
        if (k.CtrlPressed)
        {
            var own = _selected.Where(id => _store.Get(id) is { } u && u.Team == LocalTeam).OrderBy(id => id).ToList();
            if (own.Count == 0) return false;
            _groups[n] = own;
            GetViewport().SetInputAsHandled();
            return true;
        }
        if (k.ShiftPressed || !_groups.TryGetValue(n, out var ids)) return false;
        var alive = ids.Where(id => _store.Get(id) is { } u && u.Team == LocalTeam).ToList();
        if (alive.Count == 0) return false;
        _selected.Clear();
        foreach (long id in alive) _selected.Add(id);
        RefreshPanel();
        GetViewport().SetInputAsHandled();
        return true;
    }

    /// <summary>Stores a group without keys (tests).</summary>
    public void StoreGroup(int n, IEnumerable<long> ids) => _groups[n] = ids.ToList();

    /// <summary>Selects a stored group; false if empty (tests).</summary>
    public bool SelectGroup(int n)
    {
        if (!_groups.TryGetValue(n, out var ids)) return false;
        Select(ids);
        return _selected.Count > 0;
    }

    void SendTroops(TroopCommand c)
    {
        var actions = _view.Session?.Actions;
        if (actions == null) return;
        actions.Send(c);
        LastTroopCommand = c;
    }

    /// <summary>Sends a troop command for the selected soldiers (tests: "hold", "stance", "patrol", "stop").</summary>
    public TroopCommand CommandSelectedTroops(string op, double x = 0, double z = 0, int value = 0)
    {
        var ids = SelectedSoldiers();
        if (ids.Count == 0) return null;
        var c = new TroopCommand(ids, op, x, z, 0, value);
        SendTroops(c);
        return c;
    }

    void ShowMarker(double x, double z)
    {
        float ground = Mathf.Max(TileBuilder.SurfaceHeight(_view.Generator, x, z), 0f);
        _orderMarker.Position = new Vector3((float)(x - _view.OriginX), ground + 0.1f, (float)(z - _view.OriginZ));
        _orderMarker.Visible = true;
        _orderMarkerTime = 0.5;
    }

    /// <summary>Panel title when the selection holds soldiers ("3 Soldaten ausgewählt (2 Arbeiter)"), else null.</summary>
    string TroopSelectionTitle(List<Unit> units)
    {
        int soldiers = units.Count(MilitaryRules.IsSoldier);
        if (soldiers == 0) return null;
        int workers = units.Count - soldiers;
        string t = soldiers == 1 ? "1 Soldat ausgewählt" : $"{soldiers} Soldaten ausgewählt";
        if (workers > 0) t += workers == 1 ? " (und 1 Arbeiter)" : $" (und {workers} Arbeiter)";
        var u = units.First(MilitaryRules.IsSoldier);
        if (soldiers == 1) t += $" · {MilitaryRules.RankText(u)} · {Math.Ceiling(CombatRules.MaxHealth(u) - u.Damage)}/{Math.Ceiling(CombatRules.MaxHealth(u))} Leben";
        var stances = units.Where(MilitaryRules.IsSoldier).Select(x => (TroopStance)x.Stance).Distinct().ToList();
        t += " · Haltung: " + (stances.Count == 1 ? MilitaryRules.StanceText(stances[0]) : "gemischt");
        return t;
    }

    string TroopHint(List<Unit> units)
    {
        if (TroopWindow.PendingRally != 0) return RallyHintText;
        if (!units.Any(MilitaryRules.IsSoldier)) return null;
        return _patrolMode ? PatrolHintText : TroopHintText;
    }
}
