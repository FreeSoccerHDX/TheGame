using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;

namespace Gnomeworks.World;

/// <summary>
/// Selecting and commanding units. The mouse scheme (ClickCommands): left selects and opens, right commands. Through
/// <see cref="PlayerCharacter.UnitInput"/> (before the hero):
/// <list type="bullet">
/// <item>"select" (left) on an own unit selects it (Shift: adds or removes it; double click: all of its kind on screen).
///   Pressed elsewhere and dragged farther than <see cref="DragThreshold"/> it draws a selection box (Shift adds).
///   Released without dragging it opens the building there or the card of the tree, rock, pile or enemy
///   (<see cref="LeftClick"/>); on bare ground it deselects. It never sends anybody anywhere.</item>
/// <item>"command" (right) with a selection gives an order: tree/rock = gather, construction site =
///   build, pile = haul to the drop-off, ground = move there (spread out). Without a selection, or with Alt, the
///   hero gets it (PlayerCommand.cs).</item>
/// <item>In a cave (first person) "select" strikes and uses (<see cref="PlayerCharacter.Interact"/>).</item>
/// <item>Esc deselects; "select_idle_workers" (.) or the HUD button selects the next idle worker and
///   pans the camera to it (<see cref="CameraRig.LookAway"/>; the hero moving or H returns).</item>
/// </list>
/// Orders go to the authority as <see cref="UnitOrderCommand"/>s.
/// </summary>
public partial class UnitView
{
    /// <summary>Pixels the mouse must move with the button held before a press becomes a box selection.</summary>
    public const float DragThreshold = 8f;

    readonly HashSet<long> _selected = new();
    /// <summary>0.53: a right click with units on a cave mouth (CaveView.CommandSoldiers; true = consumed).</summary>
    public Func<Vector2, IReadOnlyCollection<long>, bool> MouthCommand { get; set; }
    CanvasLayer _layer;
    UnitPanel _panel;
    bool _pressed, _dragging, _dragShift, _dragAll;
    Vector2 _dragStart, _dragEnd;
    double _panelRefresh;
    MeshInstance3D _orderMarker;
    double _orderMarkerTime;

    /// <summary>Selected unit ids (own team only).</summary>
    public IReadOnlyCollection<long> Selected => _selected;
    /// <summary>The last order sent (tests).</summary>
    public UnitOrderCommand LastOrder { get; private set; }
    /// <summary>The overlay (tests).</summary>
    public UnitPanel Panel => _panel;
    /// <summary>The card of the clicked tree, rock, pile, enemy or building (tests).</summary>
    public InfoCard Card { get; private set; }
    /// <summary>0.15: who got the last right click on the world (tests).</summary>
    public RightClickRoute LastRoute { get; private set; }
    /// <summary>True while a box is being dragged (tests).</summary>
    public bool Dragging => _dragging;

    void ReadyControl()
    {
        _layer = new CanvasLayer { Name = "UnitUi", Layer = 9 };
        _panel = new UnitPanel { Name = "UnitPanel" };
        _panel.IdleClicked += SelectNextIdle;
        _panel.WaitingClicked += SelectNextWaiting; // 0.49 (UnitControlOrders49.cs)
        _panel.StopPressed += () => StopSelected();
        _panel.Food.Requested += (id, dir) => SendWorkerFood(id, dir); // 0.15 (UnitFoodGroup)
        _panel.Mind.Requested += cap => SendWorkerMind(cap); // 0.30 (UnitMindGroup)
        _panel.Mind.PorterRequested += on => SendPorterRole(on);
        ReadyTroopControl(); // 0.34: stance row, patrol and rally markers, cursor hint (UnitControlTroops.cs)
        _panel.CanGiveFood = u => WorkerFoodRules.FoodToGive(_view.Session?.Inventory, u) is { } it && WorkerFoodRules.SlotCapacity(it) > (u.FoodItem == it ? u.FoodCount : 0);
        _layer.AddChild(_panel);
        ReadyShipControl(); // 0.40 (UnitControlShips.cs)
        _layer.AddChild(Card = new InfoCard { World = _view }); // what the left click looks at
        AddChild(_layer);
        _orderMarker = new MeshInstance3D
        {
            Name = "OrderMarker",
            Mesh = new TorusMesh { InnerRadius = 0.5f, OuterRadius = 0.62f, Rings = 24, RingSegments = 4, Material = RingMaterial() },
            Visible = false,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddChild(_orderMarker);
    }

    void ProcessControl(double delta)
    {
        var player = _view.Player;
        if (player != null && player.UnitInput == null) player.UnitInput = HandleInput;
        _selected.RemoveWhere(id => _store.Get(id) == null);
        ProcessShips(); // 0.40 (UnitControlShips.cs)
        bool active = player != null && player.InputEnabled;
        if (_layer != null) _layer.Visible = active;
        if (!active && _pressed) EndDrag(false);
        _panelRefresh -= delta;
        if (_panelRefresh <= 0)
        {
            _panelRefresh = 0.2;
            RefreshPanel();
            RefreshShips(); // 0.40
        }
        if (_orderMarker.Visible)
        {
            _orderMarkerTime -= delta;
            float t = (float)Math.Max(0, _orderMarkerTime);
            _orderMarker.Scale = new Vector3(0.6f + t, 0.3f, 0.6f + t);
            if (_orderMarkerTime <= 0) _orderMarker.Visible = false;
        }
        ProcessTargets(delta); // 0.13: target lines and activity labels of the selection (UnitTargets.cs)
        ProcessTroopControl(delta); // 0.34: patrol and rally markers, the flag in the hero's hand, cursor hint (UnitControlTroops.cs)
    }

    // ---------------------------------------------------------------- input

    /// <summary>World input before the hero's (true = consumed).</summary>
    public bool HandleInput(InputEvent e)
    {
        var p = _view.Player;
        if (p == null || p.InBuildMode) return false;
        if (HandleTroopInput(e)) return true; // 0.30 military: rally point, patrol, hold, stance (UnitControlTroops.cs)
        if (e.IsActionPressed("select_idle_workers"))
        {
            SelectNextIdle();
            return true;
        }
        if (_selected.Count > 0 && e.IsActionPressed("unit_stop")) // 0.49 "Stopp" (UnitControlOrders49.cs)
        {
            StopSelected();
            return true;
        }
        if (e.IsActionPressed("select_next_villager")) // 0.36: all own villagers, also inside buildings (UnitControlVillagers.cs)
        {
            SelectNextVillager();
            return true;
        }
        if (e.IsActionPressed("attack_nearest")) // 0.14: the hero attacks the nearest enemy (UnitViewCombat)
            return AttackNearest(p);
        if (e.IsActionPressed("ui_cancel") && (_selected.Count > 0 || _ships.Count > 0 || p.InspectKey != null))
        {
            ClearSelected();
            p.StopInspecting();
            RefreshPanel();
            return true;
        }
        bool select = e.IsActionPressed("select");
        if (!select && !e.IsActionPressed("command")) return false;
        var at = p.ScreenOf(e);
        var keys = e as InputEventWithModifiers;
        if (select && NamedNoteAt(at) is not 0 and var named) // 0.49: "Platz belegt durch …" shows him
        {
            SelectOnly(named);
            SelectSound();
            return true;
        }
        _dragAll = keys?.CtrlPressed == true; // 0.49: a box with Ctrl takes everybody
        if (select) return PressSelect(p, at, keys?.ShiftPressed == true, e is InputEventMouseButton { DoubleClick: true });
        bool heroOnly = keys?.AltPressed == true;
        if (OrderShips(at, heroOnly)) return true; // go aboard, selected ships sail (UnitControlShips.cs)
        LastRoute = ControlRules.RouteRightClick(_selected.Count, heroOnly);
        if (LastRoute != RightClickRoute.Units) return false;
        if (MouthCommand?.Invoke(at, _selected) == true) return true; // 0.53: soldiers and a cave (CaveChests53.cs)
        Order(at, queue: keys?.ShiftPressed == true); // 0.49: Shift = after the current order
        return true;
    }

    /// <summary>"select" pressed: units and ships at once, everything else when the button comes up without a drag.</summary>
    bool PressSelect(PlayerCharacter p, Vector2 at, bool shift, bool twice)
    {
        var unit = PickClicked(at);
        if (p.InCave && unit != null && CombatRules.IsHostile(unit)) // first person: strike
        {
            p.StartAttack(unit.Id);
            return true;
        }
        if (unit != null && unit.Team == LocalTeam)
        {
            p.StopInspecting();
            if (twice)
            {
                SelectKindOnScreen(unit.Kind, shift);
                return true;
            }
            if (!shift) ClearSelected();
            if (shift && _selected.Contains(unit.Id)) _selected.Remove(unit.Id);
            else _selected.Add(unit.Id);
            RefreshPanel();
            SelectSound(); // 0.49
            return true;
        }
        if (p.InCave && (p.PickPile(at) != null || p.PickNode(at) != null)) return false; // pick up, strike (PlayerCharacter.Interact)
        if (unit == null && _selected.Count + _ships.Count > 0 && PicksHero(p, at)) // a click on the hero: the right click is his again
        {
            ClearSelected();
            RefreshPanel();
            return true;
        }
        if (unit == null && ClickShip(at, shift)) return true;
        _pressed = true;
        _dragging = false;
        _dragShift = shift;
        _dragStart = _dragEnd = at;
        return true;
    }

    /// <summary>
    /// The left click on the world, apart from units and ships: a building opens its window, a tree, rock, pile, enemy or
    /// building without a window shows its card, bare ground deselects. The hero stays where he is.
    /// </summary>
    public void LeftClick(Vector2 at, bool shift = false)
    {
        var p = _view.Player;
        if (p == null) return;
        if (!p.InCave)
        {
            bool covered = PickClicked(at) != null || p.PickPile(at) != null;
            if (!covered && p.PickBuilding(at) is { } b && p.OpenBuilding?.Invoke(b) == true)
            {
                p.StopInspecting();
                return;
            }
            if (p.InspectAt(at)) return;
        }
        if (shift) return;
        ClearSelected();
        RefreshPanel();
    }

    public override void _Input(InputEvent e)
    {
        if (HandleGroupKeys(e)) return; // 0.30 military: Ctrl+1–9 stores a group, 1–9 selects it (UnitControlTroops.cs)
        if (HandlePatrolEnter(e)) return; // 0.34: Enter finishes the patrol points (before the chat opens)
        if (!_pressed) return;
        if (e is InputEventMouseMotion mm)
        {
            _dragEnd = mm.Position;
            if (!_dragging && (_dragEnd - _dragStart).Length() > DragThreshold) _dragging = true;
            if (_dragging) _panel?.ShowRect(new Rect2(_dragStart, _dragEnd - _dragStart).Abs());
        }
        else if (e.IsActionReleased("select"))
        {
            if (e is InputEventMouse m) _dragEnd = m.Position;
            if (!_dragging && (_dragEnd - _dragStart).Length() > DragThreshold) _dragging = true;
            EndDrag(true);
        }
    }

    void EndDrag(bool apply)
    {
        bool dragging = _dragging;
        _pressed = false;
        _dragging = false;
        _panel?.ShowRect(null);
        if (!apply) return;
        if (dragging)
        {
            if (BoxSelect(new Rect2(_dragStart, _dragEnd - _dragStart).Abs(), _dragShift, _dragAll) > 0) SelectSound(); // 0.49
        }
        else LeftClick(_dragStart, _dragShift);
        RefreshPanel();
    }

    /// <summary>Pixels around the hero's figure (feet to head on screen) a click means him.</summary>
    public const float HeroPickRadius = 26f;

    /// <summary>0.34: the screen point lies on the local hero's figure (the line from his feet to his head, ± <see cref="HeroPickRadius"/>).</summary>
    public bool PicksHero(PlayerCharacter p, Vector2 screen)
    {
        var cam = _view.Rig?.Camera;
        if (cam == null || p == null || !p.IsInsideTree()) return false;
        var feet = p.GlobalPosition;
        var head = feet + new Vector3(0f, 1.8f, 0f);
        if (cam.IsPositionBehind(feet) || cam.IsPositionBehind(head)) return false;
        Vector2 a = cam.UnprojectPosition(feet), b = cam.UnprojectPosition(head);
        var ab = b - a;
        float t = ab.LengthSquared() < 1e-6f ? 0f : Mathf.Clamp((screen - a).Dot(ab) / ab.LengthSquared(), 0f, 1f);
        return screen.DistanceTo(a + ab * t) <= HeroPickRadius;
    }

    /// <summary>Something stands there that a click means (pile, building, tree, rock, sapling, water): no bare ground (tests).</summary>
    public static bool HeroTarget(PlayerCharacter p, Vector2 screen) =>
        p.PickPile(screen) != null || p.PickBuilding(screen) != null || p.PickNode(screen) != null || p.PickSapling(screen) != null
        || p.PickWater(screen, out _, out _);

    // ---------------------------------------------------------------- selection

    /// <summary>The unit drawn under a screen position (own or not), or null.</summary>
    public Unit PickUnit(Vector2 screen)
    {
        var cam = _view.Rig?.Camera;
        if (cam == null) return null;
        if (PickBody(screen) is { } body) return body; // 0.40: exactly under the pointer (UnitViewPick40.cs)
        Unit best = null;
        float bestD = float.MaxValue;
        SetSight(cam);
        var size = GetViewport().GetVisibleRect().Size;
        foreach (var s in _shown.Values)
        {
            if (!s.Visible) continue;
            var c = s.Pos + new Vector3(0f, 0.55f, 0f);
            if (!MayBeAt(c, screen, size)) continue;
            // 0.13: only units in view; one just in front of the camera plane but outside the view (below and
            // beside the camera on terraced ground) projects huge and would take every click.
            if (cam.IsPositionBehind(c) || !cam.IsPositionInFrustum(c)) continue;
            var sp = cam.UnprojectPosition(c);
            var top = cam.UnprojectPosition(c + new Vector3(0f, 0.7f, 0f));
            float radius = Mathf.Max(14f, (top - sp).Length() * 0.95f);
            float d = (sp - screen).Length();
            if (d <= radius && d < bestD)
            {
                bestD = d;
                best = s.Unit;
            }
        }
        return best;
    }

    /// <summary>
    /// Own units whose body lies inside a screen rectangle; <paramref name="add"/> keeps the selection. 0.49: soldiers and
    /// workers inside: only the soldiers (the workers go on with their work) unless <paramref name="all"/> (Ctrl) or the
    /// option is off (GameSettings.BoxPrefersSoldiers).
    /// </summary>
    public int BoxSelect(Rect2 rect, bool add, bool all = false)
    {
        var cam = _view.Rig?.Camera;
        if (cam == null) return 0;
        if (!add) _selected.Clear();
        var inside = new List<Unit>();
        foreach (var s in _shown.Values)
        {
            if (s.Unit.Team != LocalTeam || !s.Visible) continue;
            var c = s.Pos + new Vector3(0f, 0.55f, 0f);
            if (cam.IsPositionBehind(c) || !rect.Grow(6f).HasPoint(cam.UnprojectPosition(c))) continue;
            inside.Add(s.Unit);
        }
        if (!all && Core.GameSettings.Current.BoxPrefersSoldiers && inside.Exists(MilitaryRules.IsSoldier)) inside.RemoveAll(u => !MilitaryRules.IsSoldier(u));
        foreach (var u in inside) _selected.Add(u.Id);
        int n = inside.Count;
        if (n > 0 && !add) _ships.Clear();
        if (n == 0) SelectShips(ShipsIn(rect), add); // 0.40: ships when no unit is in the box
        RefreshPanel();
        return n;
    }

    /// <summary>Replaces the selection (own units only; tests and scripts).</summary>
    public void Select(IEnumerable<long> ids)
    {
        _selected.Clear(); _ships.Clear(); // 0.40
        foreach (long id in ids ?? Enumerable.Empty<long>())
            if (_store.Get(id) is { } u && u.Team == LocalTeam) _selected.Add(id);
        RefreshPanel();
    }


    /// <summary>Pans the camera to a unit for a moment (0.12, <see cref="CameraRig.LookAway"/>).</summary>
    public void LookAt(long id) =>
        _view.Rig?.LookAway(() => _shown.TryGetValue(id, out var s) && s.Visible ? s.Pos
            : _store.Get(id) is { } u ? new Vector3((float)(u.X - _view.OriginX), Mathf.Max(TileBuilder.SurfaceHeight(_view.Generator, u.X, u.Z), -0.5f), (float)(u.Z - _view.OriginZ)) : null);

    // ---------------------------------------------------------------- orders

    /// <summary>Order for the selected units at a screen position (see the file header); 0.49 <paramref name="queue"/>: after the current one. Returns the command or null.</summary>
    public UnitOrderCommand Order(Vector2 screen, bool queue = false)
    {
        var p = _view.Player;
        var actions = _view.Session?.Actions;
        if (p == null || actions == null || _selected.Count == 0) return null;
        if (OrderHeroAttack(screen)) return null; // 0.44: soldiers against a foreign hero at war (UnitControlHeroes44.cs)
        var ids = _selected.OrderBy(id => id).ToList();
        UnitOrderCommand cmd = null;
        double mx, mz;
        if (PickUnit(screen) is { } enemy && (CombatRules.IsHostile(enemy) || IsTroopOrderTarget(enemy))) // 0.14: attack the enemy; 0.30: soldiers also units of other factions (the authority checks war and PvP)
        {
            cmd = new UnitOrderCommand(ids, UnitOrder.Attack, enemy.X, enemy.Z, null, enemy.Id);
            (mx, mz) = (enemy.X, enemy.Z);
        }
        else if (p.PickPile(screen) is { } pile)
        {
            cmd = new UnitOrderCommand(ids, UnitOrder.Haul, pile.X, pile.Z, null, pile.Id);
            (mx, mz) = (pile.X, pile.Z);
        }
        else if (p.PickBuilding(screen) is { } b && !(b.Construction == null && PierRules.IsPier(b.Def))) // 0.40: a pier is ground to walk on
        {
            var f = b.GetFootprint();
            cmd = new UnitOrderCommand(ids, UnitOrder.Build, f.CenterX, f.CenterZ, null, b.Id);
            (mx, mz) = (f.CenterX, f.CenterZ);
        }
        else if (ConquestView.PickTarget(_view, _view.Session, screen, out double sx, out double sz) is { } siege && _selected.Any(id => _store.Get(id) is { } su && MilitaryRules.IsSoldier(su)))
        {
            // 0.34: soldiers besiege a bandit camp or a settlement building (the authority checks war and the ram; GameAuthority.Conquest.cs)
            cmd = new UnitOrderCommand(ids, UnitOrder.Build, sx, sz, null, siege);
            (mx, mz) = (sx, sz);
        }
        else if (p.PickNode(screen) is { } node && !_view.Session.Changes.IsDepleted(node.Id))
        {
            cmd = new UnitOrderCommand(ids, UnitOrder.Gather, node.X, node.Z, node.Id);
            (mx, mz) = (node.X, node.Z);
        }
        else if (_view.PickGround(screen, out double x, out double z))
        {
            cmd = new UnitOrderCommand(ids, UnitOrder.Move, x, z);
            (mx, mz) = (x, z);
        }
        else return null;
        if (queue) cmd = cmd with { Queue = true };
        SendOrder(cmd, mx, mz); // 0.49 (UnitControlOrders49.cs)
        return cmd;
    }

    /// <summary>0.15: "Geben" (dir +1: the best food of the inventory, up to the slot's room) or "Nehmen" (dir -1: all of it).</summary>
    public WorkerFoodCommand SendWorkerFood(long unitId, int dir)
    {
        var actions = _view.Session?.Actions;
        var u = _store.Get(unitId);
        if (actions == null || u == null) return null;
        WorkerFoodCommand cmd;
        if (dir > 0)
        {
            string item = WorkerFoodRules.FoodToGive(_view.Session.Inventory, u);
            if (item == null) return null;
            int room = WorkerFoodRules.SlotCapacity(item) - (u.FoodItem == item ? u.FoodCount : 0);
            cmd = new WorkerFoodCommand(unitId, item, Math.Max(1, room));
        }
        else cmd = new WorkerFoodCommand(unitId, u.FoodItem, -Math.Max(1, u.FoodCount));
        actions.Send(cmd);
        return cmd;
    }

    /// <summary>Makes the selected workers carriers or lets them do other work again.</summary>
    public TransportCommand SendPorterRole(bool on)
    {
        var actions = _view.Session?.Actions;
        var ids = _selected.Where(id => _store.Get(id) is { } u && u.Team == LocalTeam && u.Kind == UnitRules.Worker).ToList();
        if (actions == null || ids.Count == 0) return null;
        var cmd = new TransportCommand(TransportCommand.Role, Units: ids, Value: on ? 1 : 0);
        actions.Send(cmd);
        _panelRefresh = 0.2;
        return cmd;
    }

    /// <summary>0.30: holds the selected workers at a level (cap 0..2) or lets them use the village's level (-1).</summary>
    public WorkerMindCommand SendWorkerMind(int cap)
    {
        var actions = _view.Session?.Actions;
        var ids = _selected.Where(id => _store.Get(id) is { } u && u.Team == LocalTeam && !MilitaryRules.IsSoldier(u)).ToList(); // 0.34: soldiers have stances instead
        if (actions == null || ids.Count == 0) return null;
        var cmd = new WorkerMindCommand(ids, cap);
        actions.Send(cmd);
        _panelRefresh = 0.2;
        return cmd;
    }

    // ---------------------------------------------------------------- panel

    void RefreshPanel()
    {
        if (_panel == null) return;
        _panel.SetIdleCount(_store.All.Count(u => u.Team == LocalTeam && UnitRules.IsFree(u)), _store.All.Count(u => u.Team == LocalTeam && UnitRules.WaitsAtFullStore(u))); // 0.49: apart
        var units = _selected.Select(_store.Get).Where(u => u != null).ToList();
        if (units.Count == 0)
        {
            _panel.SetSelection(null, null);
            _panel.SetUnit(null, 0); // 0.13
            return;
        }
        // 0.13: one worker selected: its tool and carry slots; 0.45: with a handcart he carries more.
        _panel.Today = _view.Session?.Clock?.Day ?? 0; // 0.45 house bonus
        _panel.SetUnit(units.Count == 1 && !MilitaryRules.IsSoldier(units[0]) ? units[0] : null, CartRules.Capacity(
            UnitRules.CarryCapacityWith(_view.Session?.Tech?.Modifier(LocalTeam, TechRules.KeyCarry) ?? 0), units[0].Cart, _view.Session?.Tech?.Modifier(LocalTeam, CartRules.KeyLoad) ?? 0));
        string title = TroopSelectionTitle(units) ?? (units.Count == 1 ? GnomeNames.Full(units[0]) : $"{units.Count} Arbeiter ausgewählt"); // 0.30 military; 0.49: his name
        var jobs = units.GroupBy(UnitRules.StatusText).OrderByDescending(g => g.Count()).Select(g => units.Count == 1 ? g.Key : $"{g.Count()}× {g.Key}"); // 0.36: with the wait reason
        var reasons = units.Select(u => u.WaitReason).Where(r => !string.IsNullOrEmpty(r)).Distinct().Take(3)
            .Select(r => WaitReasons.Hint(r) is { } h ? $"{r}:\n{h}" : r);
        _panel.SetJobsTooltip(string.Join("\n\n", reasons), units.Select(u => NamedIn(u.WaitReason)).FirstOrDefault(n => n != null && !_selected.Contains(n.Id))); // 0.49: a click shows the gnome the reason names
        var loads = units.Where(u => u.CarryCount > 0).GroupBy(u => u.Carry).Select(g => ItemDatabase.Amount(g.Key, g.Sum(u => u.CarryCount)));
        string line = string.Join(" · ", jobs);
        string carry = string.Join(", ", loads);
        if (carry.Length > 0 && units.Count > 1) line += $" · trägt {carry}"; // 0.49: a single one shows it in his slots
        if (QueueRules.Text(units.MaxBy(QueueRules.Count)) is { } follows) line += $" · {follows}"; // 0.49
        if (units.Count == 1 && InsideText(units[0]) is { } inside) title += " · " + inside; // 0.36 (UnitControlVillagers.cs)
        // 0.17: the team's worker intelligence (skill tree "Führung") and the squads of the selection.
        var rules = _view.Session?.Village?.RulesOf(LocalTeam);
        int level = rules?.Level ?? IntelligenceRules.StartLevel;
        string intel = $"Arbeiter-{IntelligenceRules.LevelText(level)}";
        // 0.30: a held worker shows its own level; a selection says how many are held.
        if (units.Count == 1) intel = IntelligenceRules.UnitText(level, units[0].Mind);
        else if (units.Count(u => u.Mind != IntelligenceRules.MindTeam) is var heldCount and > 0) intel += $" · {heldCount} gehalten";
        var workers = units.Where(u => !MilitaryRules.IsSoldier(u)).ToList(); // 0.34: "Arbeiter-Stufe" only for workers – soldiers get "Haltung"
        var minds = workers.Select(u => u.Mind).Distinct().ToList();
        _panel.Mind.Visible = workers.Count > 0;
        _panel.Mind.Set(minds.Count == 1 ? minds[0] : null, level, workers.Count(u => u.Porter != 0), workers.Count, workers.Count(u => u.Mind != IntelligenceRules.MindTeam));
        RefreshStanceRow(units);
        _panel.SetSelection(title, line);
        var squads = units.Select(u => IntelligenceRules.SquadText(rules, u.Squad)).Where(t => t != null).Distinct().ToList();
        string squad = squads.Count > 0 ? string.Join(", ", squads) : null;
        if (squad != null) intel += " · " + squad;
        _panel.SetIntelligence(workers.Count > 0 ? intel : null, workers.Count > 0 ? squad : null); // 0.34: the worker intelligence means nothing to soldiers
        _panel.SetHint(TroopHint(units)); // 0.30 military
    }
}
