using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks.UI;

// 0.39 the demolish tool ("Abreißen", key Entf):
// - A click (press and release within DragThreshold pixels) on a building tears it down. A second click takes it back.
// - A click on a tree or a rock marks it for the workers, again = mark off. Dragging draws a rectangle: every tree and rock
//   in it is marked; if all of them were marked already, the marks go. Umschalt held only removes marks.
// - A rectangle never touches buildings: those are only torn down by a click on each one. 0.49: with Strg it takes walls,
//   fences, paths and piers, and only those (BuildMenuRemoveLines49.cs).
// The clan's marks come from the server (ClearMarkSet); counts and "Alle Markierungen aufheben" stand in the tool's row.
public partial class BuildMenu
{
    /// <summary>Pixels the mouse moves before a press becomes a rectangle.</summary>
    const float DragThreshold = 8f;
    /// <summary>The rectangle reaches at most this far (metres) from its start on the ground.</summary>
    const double MarkReach = 120;

    Panel _markRect;
    readonly VBoxContainer _placeBox;
    HBoxContainer _markRow;
    Label _markHelp, _markCount;
    Button _markClear;
    ClearMarkSet _marks;
    bool _markDown, _markDrag, _markShift, _markOver, _markCtrl, _markDouble;
    Vector2 _markFrom;
    double _markScan;
    List<ResourceId> _markInRect = new();

    /// <summary>The marks of the local clan (Main sets the mirror of the server's events).</summary>
    public ClearMarkSet Marks
    {
        get => _marks;
        set
        {
            if (_marks != null) _marks.Changed -= UpdateMarkRow;
            _marks = value;
            if (_marks == null) return;
            _marks.Changed += UpdateMarkRow;
            UpdateMarkRow();
        }
    }

    /// <summary>Text of the count line ("" while hidden; tests).</summary>
    public string MarkCountText => _markRow?.IsVisibleInTree() == true ? _markCount.Text : "";
    /// <summary>Screen rectangle of "Alle Markierungen aufheben" (empty while hidden; tests).</summary>
    public Rect2 MarkClearRect => _markClear?.IsVisibleInTree() == true ? _markClear.GetGlobalRect() : new Rect2();
    /// <summary>Help text of the tool ("" while hidden; tests).</summary>
    public string MarkHelpText => _markHelp?.IsVisibleInTree() == true ? _markHelp.Text : "";

    void BuildMarkRow(Container col)
    {
        _markHelp = CraftingStyle.Text("", 13, UiTheme.TextDim);
        _markHelp.Name = "MarkHelp";
        _markHelp.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _markHelp.CustomMinimumSize = new Vector2(560, 0); // fits beside the open inventory at 1280 px
        _markHelp.AddThemeColorOverride("font_color", new Color(0.86f, 0.9f, 0.8f));
        _markHelp.Visible = false;
        col.AddChild(_markHelp);
        _markRow = CraftingStyle.Quiet(UiTheme.HBox(10));
        _markRow.Name = "MarkRow";
        _markRow.Visible = false;
        _markCount = CraftingStyle.Text("", 14, UiTheme.Text, bold: true);
        _markCount.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _markCount.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        _markRow.AddChild(_markCount);
        _markClear = BuildCard.Toggle("Alle Markierungen aufheben", "Nimmt alle Markierungen deines Clans weg.\nDie Arbeiter hören dort auf.");
        _markClear.CustomMinimumSize = new Vector2(250, 28);
        _removeButton.CustomMinimumSize = new Vector2(150, 28); // with the key
        _markClear.Pressed += () =>
        {
            AudioManager.Play(Sfx.UiClick);
            _session?.Actions?.Send(new MarkNodesCommand(MarkNodesCommand.Clear));
        };
        _markRow.AddChild(_markClear);
        col.AddChild(_markRow);
        _markRect = new Panel { Name = "MarkRect", MouseFilter = MouseFilterEnum.Ignore, Visible = false };
        AddChild(_markRect);
    }

    static StyleBox RectBox(Color c)
    {
        var box = new StyleBoxFlat { BgColor = new Color(c, 0.13f), BorderColor = new Color(c, 0.95f) };
        box.SetBorderWidthAll(2);
        return box;
    }

    static readonly StyleBox RectMark = RectBox(new Color(1f, 0.45f, 0.3f)), RectUnmark = RectBox(new Color(0.75f, 0.8f, 0.85f));

    /// <summary>Key of the tool as shown on its button and in hints ("Entf", "" if unbound).</summary>
    static string DemolishKey => InputSetup.DescribeAction("toggle_demolish", 0, true);

    void UpdateMarkRow()
    {
        if (_markRow == null) return;
        bool on = Current == Mode.Remove;
        string key = DemolishKey;
        string label = key.Length > 0 ? $"Abreißen [{key}]" : "Abreißen";
        if (_removeButton.Text != label) _removeButton.Text = label;
        _markHelp.Visible = _markRow.Visible = on;
        ShowRows(); // 0.49 (BuildMenuCompact49.cs)
        if (!on) return;
        _markHelp.Text = "Gebäude: anklicken. Nochmal anklicken hält den Abriss an.\n"
            + "Mauern und Wege: mit Strg anklicken (oder doppelklicken) – die ganze Linie; mit Strg einen Rahmen ziehen – alle darin.\n"
            + "Bäume und Felsen: anklicken oder einen Rahmen ziehen – deine Arbeiter räumen sie weg.\n"
            + "Nochmal anklicken oder Umschalt halten: Markierung aufheben.";
        int n = _marks?.Count ?? 0;
        _markCount.Text = n == 0 ? "Nichts markiert" : $"Markiert: {ClearMarkRules.CountText(_marks.Ids)}" + (n >= ClearMarkRules.MaxPerTeam ? " (mehr geht nicht)" : "");
        _markClear.Visible = n > 0;
    }

    // ---------------------------------------------------------------- input

    /// <summary>World input of the demolish tool: press starts, release acts (click or rectangle).</summary>
    bool MarkInput(InputEvent e)
    {
        if (Current != Mode.Remove) return false;
        if (e.IsActionPressed("select"))
        {
            BeginMark(ScreenOf(e), ShiftOf(e), CtrlOf(e), e is InputEventMouseButton { DoubleClick: true });
            return true;
        }
        if (e.IsActionReleased("select") && _markDown)
        {
            EndMark(ScreenOf(e), ShiftOf(e));
            return true;
        }
        return false;
    }

    Vector2 ScreenOf(InputEvent e) => e is InputEventMouse m ? m.Position : PointerOverride ?? GetViewport().GetMousePosition();
    bool CtrlOf(InputEvent e) => CtrlOverride ?? (e is InputEventWithModifiers m ? m.CtrlPressed : Input.IsKeyPressed(Key.Ctrl));
    static bool ShiftOf(InputEvent e) => e is InputEventWithModifiers m ? m.ShiftPressed : Input.IsKeyPressed(Key.Shift);

    /// <summary>The button went down at a screen position (tests).</summary>
    public void BeginMark(Vector2 screen, bool shift = false, bool ctrl = false, bool twice = false)
    {
        _pointer = screen;
        _markFrom = screen;
        _markDown = true;
        _markDrag = false;
        _markShift = shift;
        _markCtrl = ctrl;
        _markDouble = twice;
        _markInRect.Clear();
        _linesInRect = new List<Building>();
    }

    /// <summary>The button went up: a click, or the rectangle from the start to here (tests).</summary>
    public void EndMark(Vector2 screen, bool shift = false)
    {
        bool drag = _markDrag || screen.DistanceTo(_markFrom) > DragThreshold;
        var from = _markFrom;
        bool ctrl = _markCtrl, twice = _markDouble;
        CancelMark();
        if (drag && ctrl) RemoveMany(LinesIn(from, screen)); // 0.49
        else if (drag) SendMarks(NodesIn(from, screen), shift);
        else ClickAt(screen, shift, ctrl, twice);
    }

    void CancelMark()
    {
        _markDown = _markDrag = _markCtrl = _markDouble = false;
        if (_markRect != null) _markRect.Visible = false;
    }

    void ClickAt(Vector2 screen, bool shift, bool ctrl, bool twice)
    {
        if (twice && !shift) // 0.49: the first click took one piece of a wall or path, the second the rest; elsewhere it does nothing
        {
            if (_clickedLine is { Count: > 1 } line) RemoveMany(line);
            _clickedLine = null;
            return;
        }
        _clickedLine = null;
        if (!shift && _world?.Buildings?.Pick(screen) is { } b)
        {
            bool piece = IsPiece(b) && VillageRules.TeamOf(b) == VillageRules.LocalTeam;
            var all = piece ? DemolishManyRules.LineOf(b, _session.Buildings) : null;
            if (ctrl && piece) RemoveMany(all);
            else if (ctrl) AudioManager.Play(Sfx.Denied);
            else if (RemoveBuilding(b) && piece && b.Demolish == null) _clickedLine = all;
        }
        else if (_world?.Player?.PickNode(screen) is { } node) SendMarks(new List<ResourceId> { node.Id }, shift);
        else AudioManager.Play(Sfx.Denied);
    }

    /// <summary>Sends what a click or a rectangle over these nodes does (ClearMarkRules.Plan).</summary>
    void SendMarks(List<ResourceId> nodes, bool shift)
    {
        var (remove, ids) = ClearMarkRules.Plan(nodes, Marked, shift);
        if (ids.Count == 0 || _session?.Actions == null)
        {
            AudioManager.Play(Sfx.Denied);
            return;
        }
        AudioManager.Play(Sfx.UiClick);
        _session.Actions.Send(new MarkNodesCommand(remove ? MarkNodesCommand.Unmark : MarkNodesCommand.Mark, ids));
    }

    bool Marked(ResourceId id) => _marks?.Has(id) == true;

    /// <summary>
    /// Trees and rocks whose foot lies in the screen rectangle, nearest to its start first. At most MaxPerRect that would be
    /// changed (marks that are there already do not use up the limit while others are still to be marked).
    /// </summary>
    List<ResourceId> NodesIn(Vector2 a, Vector2 b)
    {
        _markOver = false;
        var cam = _world?.Rig?.Camera;
        var field = _world?.Resources;
        if (cam == null || field == null || _session == null) return new List<ResourceId>();
        var rect = new Rect2(a, Vector2.Zero).Expand(b);
        double sx = _world.FocusWorldX, sz = _world.FocusWorldZ;
        if (_world.PickGround(a, out double gx, out double gz)) (sx, sz) = (gx, gz);
        // The ground below the corners bounds the search; a corner above the horizon counts as MarkReach.
        double r = 0;
        foreach (var c in new[] { rect.Position, rect.End, new Vector2(rect.Position.X, rect.End.Y), new Vector2(rect.End.X, rect.Position.Y) })
            r = Math.Max(r, _world.PickGround(c, out double cx, out double cz) ? Math.Sqrt((cx - sx) * (cx - sx) + (cz - sz) * (cz - sz)) + 3 : MarkReach);
        var hits = new List<(double D, ResourceId Id)>();
        foreach (var n in field.Near(sx, sz, Math.Min(r, MarkReach)))
        {
            if (_session.Changes.TryGet(n.Id, out var s) && ForestryRules.IsSapling(s)) continue;
            var at = new Vector3((float)(n.X - _world.OriginX), n.Ground + 0.4f, (float)(n.Z - _world.OriginZ));
            if (cam.IsPositionBehind(at) || !rect.HasPoint(cam.UnprojectPosition(at))) continue;
            hits.Add(((n.X - sx) * (n.X - sx) + (n.Z - sz) * (n.Z - sz), n.Id));
        }
        var all = hits.OrderBy(h => h.D).Select(h => h.Id).ToList();
        var open = all.Where(id => !Marked(id)).ToList();
        _markOver = (open.Count > 0 ? open.Count : all.Count) > ClearMarkRules.MaxPerRect;
        return open.Count > 0 ? open.Take(ClearMarkRules.MaxPerRect).Concat(all.Where(Marked)).ToList() : all.Take(ClearMarkRules.MaxPerRect).ToList();
    }

    /// <summary>Every frame in the demolish tool: the rectangle follows the mouse, the nodes in it are counted a few times a second.</summary>
    void TickMarks(double delta)
    {
        TickRemoveLine(); // 0.49
        if (!_markDown) return;
        if (PointerOverride == null && !Input.IsActionPressed("select") && !Input.IsMouseButtonPressed(MouseButton.Left))
        {
            CancelMark(); // the release went elsewhere (window lost the focus)
            return;
        }
        if (!_markDrag && _pointer.DistanceTo(_markFrom) <= DragThreshold) return;
        bool shift = Input.IsKeyPressed(Key.Shift);
        if (!_markDrag) _markScan = 0;
        _markDrag = true;
        _markScan -= delta;
        if (_markScan <= 0)
        {
            _markScan = 0.15;
            if (_markCtrl) _linesInRect = LinesIn(_markFrom, _pointer); // 0.49
            else _markInRect = NodesIn(_markFrom, _pointer);
        }
        _markShift = shift;
        var (remove, ids) = ClearMarkRules.Plan(_markInRect, Marked, shift);
        _markRect.AddThemeStyleboxOverride("panel", shift || (remove && ids.Count > 0) ? RectUnmark : RectMark);
        // Screen (viewport) coordinates → this control's coordinates (UI scaling).
        var inv = GetGlobalTransformWithCanvas().AffineInverse();
        Vector2 a = inv * _markFrom, b = inv * _pointer;
        _markRect.Position = new Vector2(Mathf.Min(a.X, b.X), Mathf.Min(a.Y, b.Y));
        _markRect.Size = (b - a).Abs();
        _markRect.Visible = true;
    }

    /// <summary>Text at the mouse while a rectangle is dragged (null = none).</summary>
    string MarkHint()
    {
        if (!_markDrag || Current != Mode.Remove) return null;
        if (_markCtrl) return _linesInRect.Count == 0 ? "Keine Mauern oder Wege im Rahmen" : AllRunning(_linesInRect) ? $"Abriss anhalten: {DemolishManyRules.CountText(_linesInRect.Count)}" : $"Abreißen: {DemolishManyRules.CountText(_linesInRect.Count)}"; // 0.49
        var (remove, ids) = ClearMarkRules.Plan(_markInRect, Marked, _markShift);
        if (ids.Count == 0) return _markShift ? "Keine Markierung im Rahmen" : "Keine Bäume oder Felsen im Rahmen";
        return (remove ? "Markierung aufheben: " : "Markieren: ") + ClearMarkRules.CountText(ids)
            + (_markOver ? $"\nhöchstens {ClearMarkRules.MaxPerRect} auf einmal" : "");
    }
}
