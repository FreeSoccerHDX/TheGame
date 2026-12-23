using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;

namespace Gnomeworks.World;

/// <summary>
/// 0.30 military: commanding soldiers (part of the unit selection, <see cref="UnitView"/>).
/// <list type="bullet">
/// <item>Selecting (click, Shift-click, box) and right-click orders work as for workers: ground = move,
///   enemy = attack (soldiers also units of factions at war; the authority checks war and PvP); 0.34: an own
///   tower = the Bogenschützen climb in.</item>
/// <item>"troop_patrol" (T, 0.34): every left click on the ground adds a patrol point, right click or Enter finishes
///   (without points it cancels); the soldiers walk the points in a loop.</item>
/// <item>"troop_hold" (G): Stellung halten on / off (0.34: a flag apart from the stance).</item>
/// <item>"troop_stance" (V): Angreifen → Verteidigen → Fliehen → Standhaft (0.34; also the row "Haltung" of the panel).</item>
/// <item>Ctrl+1–9 stores the selection as a group, 1–9 selects it (only if the group has living own units;
///   otherwise the key stays with the hero's abilities).</item>
/// <item>"Sammelpunkt setzen" in the troop window: the hero carries the flag (0.34), the next left click on the
///   ground sets the rally point, a right click or Esc cancels.</item>
/// </list>
/// 0.34: patrol routes (while placing and of selected patrolling soldiers) and the rally point of the open troop
/// building are drawn as dotted lines with flags (<see cref="TroopMarkers"/>); a hint follows the mouse while placing.
/// Everything goes to the authority as TroopCommand / UnitOrderCommand (it checks the team).
/// </summary>
public partial class UnitView
{
    // 0.43: keys from the bindings ("{key:…}", KeyText).
    public static string TroopHintText => KeyText.Resolve("{key:command}: hingehen / angreifen / Turm besetzen · Doppelklick: alle dieser Art · {key:troop_patrol} Patrouille · {key:troop_hold} Stellung halten · {key:troop_stance} Haltung · Strg+1–9 Gruppe speichern, 1–9 wählen");
    public static string PatrolHintText => KeyText.Resolve("Patrouille: {key:select} setzt Wegpunkte · {key:command} oder Enter: fertig · Esc bricht ab");
    public static string RallyHintText => KeyText.Resolve("Sammelpunkt: {key:select} auf den Boden setzt die Fahne · {key:command} oder Esc bricht ab");

    readonly Dictionary<int, List<long>> _groups = new();
    /// <summary>0.44, 0.49: the stored groups that still have an own unit, number and size (the tiles of DigitKeyHint44).</summary>
    public IReadOnlyList<(int Number, int Count)> Groups =>
        _groups.Select(kv => (Number: kv.Key, Count: kv.Value.Count(id => _store.Get(id) is { } u && u.Team == LocalTeam))).Where(g => g.Count > 0).OrderBy(g => g.Number).ToList();
    /// <summary>0.49: own soldiers are selected.</summary>
    public bool SoldiersSelected => _selected.Any(id => _store.Get(id) is { } u && u.Team == LocalTeam && MilitaryRules.IsSoldier(u));
    readonly List<(double X, double Z)> _patrolPoints = new();
    bool _patrolMode;
    TroopMarkers _troopMarkers;
    PanelContainer _cursorHint;
    Label _cursorHintText;
    double _markerRefresh;
    bool _flagCarried;

    /// <summary>The last troop command sent (tests).</summary>
    public TroopCommand LastTroopCommand { get; private set; }
    /// <summary>True while patrol points are being placed (tests).</summary>
    public bool PatrolMode => _patrolMode;
    /// <summary>0.34: patrol points placed so far (tests).</summary>
    public IReadOnlyList<(double X, double Z)> PatrolPoints => _patrolPoints;
    /// <summary>0.34: the dotted lines and flags (tests).</summary>
    public TroopMarkers Markers => _troopMarkers;
    /// <summary>0.34: the hint next to the mouse ("" = none; tests).</summary>
    public string CursorHint => _cursorHint?.Visible == true ? _cursorHintText.Text : "";
    /// <summary>0.34: the hero carries the rally flag (tests).</summary>
    public bool FlagCarried => _flagCarried;
    /// <summary>0.34 tests: the mouse position used for the markers and the cursor hint (null = the real mouse).</summary>
    public Vector2? MouseOverride { get; set; }

    Vector2 TroopMouse => MouseOverride ?? GetViewport().GetMousePosition();

    List<long> SelectedSoldiers() =>
        _selected.Select(_store.Get).Where(u => u != null && MilitaryRules.IsSoldier(u) && u.Team == LocalTeam).Select(u => u.Id).OrderBy(id => id).ToList();

    bool IsTroopOrderTarget(Unit target) =>
        target != null && target.Team > 0 && target.Team != LocalTeam && SelectedSoldiers().Count > 0;

    void ReadyTroopControl()
    {
        _panel.Stance.StanceRequested += s =>
        {
            var ids = SelectedSoldiers();
            if (ids.Count > 0) SendTroops(new TroopCommand(ids, "stance", Value: (int)s));
            _panelRefresh = 0.15;
        };
        _panel.Stance.HoldRequested += on =>
        {
            var ids = SelectedSoldiers();
            if (ids.Count > 0) SendTroops(new TroopCommand(ids, "hold", Value: on ? 0 : 1));
            _panelRefresh = 0.15;
        };
        _panel.Stance.PatrolRequested += StartPatrol;
        _troopMarkers = new TroopMarkers { Name = "TroopMarkers" };
        AddChild(_troopMarkers);
        _cursorHint = new PanelContainer { Name = "CursorHint", MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
        _cursorHint.AddThemeStyleboxOverride("panel", UiTheme.Box(new Color(0.04f, 0.08f, 0.11f, 0.88f), 6, new Color(1f, 0.82f, 0.35f, 0.7f), 1, 8, 4));
        _cursorHintText = UiTheme.Label("", 13, UiTheme.Text);
        _cursorHintText.MouseFilter = Control.MouseFilterEnum.Ignore;
        _cursorHint.AddChild(_cursorHintText);
        _panel.AddChild(_cursorHint);
    }

    bool HandleTroopInput(InputEvent e)
    {
        if (e.IsActionPressed("ui_cancel") && (_patrolMode || TroopWindow.PendingRally != 0))
        {
            _patrolMode = false;
            _patrolPoints.Clear();
            TroopWindow.PendingRally = 0;
            RefreshPanel();
            return true;
        }
        if (e is InputEventMouseButton mb && (e.IsActionPressed("command") || e.IsActionPressed("select")))
        {
            bool left = e.IsActionPressed("select");
            if (TroopWindow.PendingRally != 0)
            {
                if (!left)
                {
                    TroopWindow.PendingRally = 0;
                    RefreshPanel();
                    return true;
                }
                if (!_view.PickGround(mb.Position, out double x, out double z)) return true;
                SendTroops(new TroopCommand(null, "rally", x, z, TroopWindow.PendingRally));
                TroopWindow.PendingRally = 0;
                ShowMarker(x, z);
                _markerRefresh = 0;
                RefreshPanel();
                return true;
            }
            if (_patrolMode)
            {
                if (left)
                {
                    if (_view.PickGround(mb.Position, out double x, out double z)) AddPatrolPoint(x, z);
                    return true;
                }
                FinishPatrol(); // without points: cancels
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
            if (_patrolMode) FinishPatrol(); // T again finishes too
            else StartPatrol();
        }
        else if (hold)
        {
            bool all = soldiers.All(id => MilitaryRules.Holds(_store.Get(id)));
            SendTroops(new TroopCommand(soldiers, "hold", Value: all ? 1 : 0)); // 0.34: G toggles
        }
        else
        {
            var next = MilitaryRules.NextStance(MilitaryRules.StanceOf(_store.Get(soldiers[0])));
            SendTroops(new TroopCommand(soldiers, "stance", Value: (int)next));
        }
        _panelRefresh = 0.15;
        return true;
    }

    /// <summary>0.34: Enter finishes the patrol points (from _Input, before the chat takes Enter).</summary>
    bool HandlePatrolEnter(InputEvent e)
    {
        if (!_patrolMode || e is not InputEventKey { Pressed: true, Echo: false } k) return false;
        if (k.Keycode is not (Key.Enter or Key.KpEnter)) return false;
        if (GetViewport()?.GuiGetFocusOwner() is LineEdit or TextEdit) return false;
        FinishPatrol();
        GetViewport().SetInputAsHandled();
        return true;
    }

    /// <summary>0.34: starts placing patrol points for the selected soldiers.</summary>
    public void StartPatrol()
    {
        if (SelectedSoldiers().Count == 0) return;
        TroopWindow.PendingRally = 0;
        _patrolMode = true;
        _patrolPoints.Clear();
        _markerRefresh = 0;
        RefreshPanel();
    }

    /// <summary>0.34: adds a patrol point (tests; the mouse uses it too). False = not placing, too close or too many.</summary>
    public bool AddPatrolPoint(double x, double z)
    {
        if (!_patrolMode || !double.IsFinite(x) || !double.IsFinite(z) || _patrolPoints.Count >= MilitaryRules.MaxPatrolPoints) return false;
        if (_patrolPoints.Count > 0 && Math.Abs(_patrolPoints[^1].X - x) < MilitaryRules.MinPatrolSpacing && Math.Abs(_patrolPoints[^1].Z - z) < MilitaryRules.MinPatrolSpacing) return false;
        _patrolPoints.Add((x, z));
        ShowMarker(x, z);
        _markerRefresh = 0;
        RefreshPanel();
        return true;
    }

    /// <summary>0.34: sends the patrol (one point: between here and there; more: a loop) and leaves the placing mode.</summary>
    public TroopCommand FinishPatrol()
    {
        _patrolMode = false;
        var ids = SelectedSoldiers();
        TroopCommand c = null;
        if (ids.Count > 0 && _patrolPoints.Count > 0)
        {
            var flat = new List<double>();
            foreach (var (x, z) in _patrolPoints) flat.AddRange(new[] { x, z });
            c = new TroopCommand(ids, "patrol", _patrolPoints[0].X, _patrolPoints[0].Z, Points: flat);
            SendTroops(c);
        }
        _patrolPoints.Clear();
        _markerRefresh = 0;
        RefreshPanel();
        return c;
    }

    /// <summary>Ctrl+digit stores, digit selects a group (true = consumed).</summary>
    bool HandleGroupKeys(InputEvent e)
    {
        if (e is not InputEventKey { Pressed: true, Echo: false } k || k.AltPressed) return false;
        if (DigitKeyHint.Mode != DigitKeyMode.TroopGroups) return false; // 0.44: one rule for 1–9 (DigitKeyRules): cave/first person weapons, build menu tabs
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
        if (k.ShiftPressed || !SelectGroup(n)) return false;
        GetViewport().SetInputAsHandled();
        return true;
    }

    /// <summary>Selects a stored group (number key, 0.49: click on its tile); false = nobody of it is left.</summary>
    public bool SelectGroup(int n)
    {
        if (!_groups.TryGetValue(n, out var ids)) return false;
        var alive = ids.Where(id => _store.Get(id) is { } u && u.Team == LocalTeam).ToList();
        if (alive.Count == 0) return false;
        _selected.Clear(); _ships.Clear(); // 0.40
        foreach (long id in alive) _selected.Add(id);
        RefreshPanel();
        return true;
    }

    void SendTroops(TroopCommand c)
    {
        var actions = _view.Session?.Actions;
        if (actions == null) return;
        actions.Send(c);
        LastTroopCommand = c;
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
        return t;
    }

    /// <summary>0.34: the row "Haltung" (only when soldiers are selected).</summary>
    void RefreshStanceRow(List<Unit> units)
    {
        var soldiers = units.Where(u => MilitaryRules.IsSoldier(u) && u.Team == LocalTeam).ToList();
        _panel.Stance.Visible = soldiers.Count > 0;
        if (soldiers.Count == 0) return;
        var stances = soldiers.Select(MilitaryRules.StanceOf).Distinct().ToList();
        var holds = soldiers.Select(MilitaryRules.Holds).Distinct().ToList();
        _panel.Stance.Set(stances.Count == 1 ? stances[0] : null, holds.Count == 1 ? holds[0] : null, _patrolMode);
    }

    string TroopHint(List<Unit> units)
    {
        if (TroopWindow.PendingRally != 0) return RallyHintText;
        if (!units.Any(MilitaryRules.IsSoldier)) return null;
        return _patrolMode ? PatrolHintText : TroopHintText;
    }

    // ---------------------------------------------------------------- 0.34 markers, flag, cursor hint

    void ProcessTroopControl(double delta)
    {
        if (_troopMarkers == null) return;
        bool active = _view.Player is { InputEnabled: true };
        if (_patrolMode && SelectedSoldiers().Count == 0)
        {
            _patrolMode = false;
            _patrolPoints.Clear();
        }
        // The hero carries the rally flag while it is being moved.
        bool carry = TroopWindow.PendingRally != 0 && _view.Player != null;
        if (carry != _flagCarried)
        {
            _flagCarried = carry;
            _view.Player?.HeroModel?.SetCarriedFlag(carry);
        }
        // The hint next to the mouse.
        string hint = !active ? "" : TroopWindow.PendingRally != 0 ? "Sammelpunkt: Linksklick setzt die Fahne · Rechtsklick oder Esc bricht ab"
            : _patrolMode ? (_patrolPoints.Count == 0 ? "Patrouille: Linksklick setzt den ersten Wegpunkt · Rechtsklick oder Esc bricht ab"
                : $"Patrouille: {_patrolPoints.Count} Wegpunkt{(_patrolPoints.Count == 1 ? "" : "e")} · Linksklick: weiterer Punkt · Rechtsklick oder Enter: fertig")
            : "";
        _cursorHint.Visible = hint.Length > 0;
        if (hint.Length > 0)
        {
            _cursorHintText.Text = hint;
            var inv = _panel.GetGlobalTransformWithCanvas().AffineInverse();
            var mouse = inv * TroopMouse;
            var size = _cursorHint.GetCombinedMinimumSize();
            var room = _panel.Size;
            _cursorHint.Size = size;
            _cursorHint.Position = new Vector2(Mathf.Min(mouse.X + 22f, room.X - size.X - 4f), Mathf.Min(mouse.Y + 20f, room.Y - size.Y - 4f));
        }
        _markerRefresh -= delta;
        bool following = _patrolMode || TroopWindow.PendingRally != 0;
        if (_markerRefresh > 0 && !following) return;
        _markerRefresh = following ? 0.05 : 0.25;
        RebuildTroopMarkers(active);
    }

    void RebuildTroopMarkers(bool active)
    {
        _troopMarkers.Begin(_view);
        if (active)
        {
            bool mouseOnGround = _view.PickGround(TroopMouse, out double mx, out double mz);
            // Patrol points being placed (and a line to the mouse).
            if (_patrolMode)
            {
                var pts = new List<(double X, double Z)>(_patrolPoints);
                if (pts.Count > 1) _troopMarkers.Path(pts, loop: true, TroopMarkers.PatrolColor, flags: true, faintClose: true);
                else if (pts.Count == 1) _troopMarkers.Flag(pts[0].X, pts[0].Z, TroopMarkers.PatrolColor);
                if (mouseOnGround && pts.Count > 0) _troopMarkers.Path(new List<(double, double)> { pts[^1], (mx, mz) }, loop: false, TroopMarkers.PatrolGhost, flags: false);
                if (mouseOnGround) _troopMarkers.Point(mx, mz, TroopMarkers.PatrolGhost);
            }
            // Patrol routes of the selected soldiers: a group's routes (formation offsets apart) show as one averaged route.
            var groups = new List<(List<(double X, double Z)> Sum, int N)>();
            foreach (var u in _selected.Select(_store.Get).Where(u => u != null && u.Team == LocalTeam && u.Order is UnitOrder.Patrol or UnitOrder.Flee).OrderBy(u => u.Id))
            {
                var route = u.Order == UnitOrder.Patrol ? MilitaryRules.PatrolRoute(u) : u.Patrol is { Length: >= 2 } ? MilitaryRules.PatrolRoute(new Unit { Order = UnitOrder.Patrol, Patrol = u.Patrol }) : null;
                if (route == null || route.Count < 1) continue;
                int g = groups.FindIndex(gr => gr.Sum.Count == route.Count
                    && gr.Sum.Select((p, i) => (p.X / gr.N - route[i].Item1) * (p.X / gr.N - route[i].Item1) + (p.Z / gr.N - route[i].Item2) * (p.Z / gr.N - route[i].Item2)).All(d2 => d2 < 16));
                if (g < 0)
                {
                    if (groups.Count < 4) groups.Add((route.Select(p => (p.Item1, p.Item2)).ToList(), 1));
                    continue;
                }
                var (sum, n) = groups[g];
                for (int i = 0; i < sum.Count; i++) sum[i] = (sum[i].X + route[i].Item1, sum[i].Z + route[i].Item2);
                groups[g] = (sum, n + 1);
            }
            foreach (var (sum, n) in groups)
            {
                var route = sum.Select(p => (p.X / n, p.Z / n)).ToList();
                _troopMarkers.Path(route, loop: route.Count > 2, TroopMarkers.PatrolColor, flags: true);
            }
            // Rally point of the open troop building, or the one being moved.
            long rallyBuilding = TroopWindow.PendingRally != 0 ? TroopWindow.PendingRally : TroopWindow.OpenBuilding;
            var b = rallyBuilding != 0 ? _view.Session?.Buildings?.Get(rallyBuilding) : null;
            if (b != null)
            {
                var f = b.GetFootprint();
                var from = (f.CenterX, (double)f.Z1 + 0.6);
                if (TroopWindow.PendingRally != 0)
                {
                    if (mouseOnGround) _troopMarkers.Path(new List<(double, double)> { from, (mx, mz) }, loop: false, TroopMarkers.RallyGhost, flags: false);
                    if (mouseOnGround) _troopMarkers.Point(mx, mz, TroopMarkers.RallyColor);
                }
                else if (b.Troops is { Rally: true } q)
                {
                    _troopMarkers.Path(new List<(double, double)> { from, (q.RallyX, q.RallyZ) }, loop: false, TroopMarkers.RallyColor, flags: false);
                    _troopMarkers.Flag(q.RallyX, q.RallyZ, TroopMarkers.RallyColor);
                }
            }
        }
        _troopMarkers.End();
    }
}
