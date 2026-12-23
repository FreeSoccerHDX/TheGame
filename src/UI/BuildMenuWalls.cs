using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks.UI;

// 0.14 walls in build mode: with a wall type chosen (palisade) the left button is held and dragged: a row of
// segment previews follows from the start cell to the cell under the cursor (green = will be built, red = blocked,
// too far or no material left), releasing sends one PlaceWallCommand for the line (the authority places every
// free cell as a segment of its own). 0.49: the tool stays chosen until a right click, the next line goes on at the last
// end (Snap), and the reasons of blocked cells stand at the mouse (LineProblems, BuildMenuHint49.cs).
public partial class BuildMenu
{
    bool _lineActive;
    int _lineX0, _lineZ0;
    readonly List<MeshInstance3D> _linePreview = new();
    StandardMaterial3D _lineOk, _lineBad;
    BoxMesh _lineMesh, _armMesh, _armDiagMesh;
    HashSet<(int X, int Z)> _standingCells;
    ulong _standingAt;
    /// <summary>0.36: cells of the drawn line whose preview is a joint (corner, diagonal step; tests).</summary>
    public int WallPreviewJoints { get; private set; }

    /// <summary>A wall type is chosen: clicks draw lines.</summary>
    bool WallMode => Current == Mode.Place && WayRules.IsLine(_selected); // 0.37: paths too
    /// <summary>Segments of the dragged line that will be built (green previews; tests).</summary>
    public int WallPreviewOk { get; private set; }
    /// <summary>Segments of the dragged line shown in all (tests).</summary>
    public int WallPreviewCount { get; private set; }
    /// <summary>0.42: preview pieces made again because the world changed (log, tests).</summary>
    public int WallPreviewRebuilt { get; private set; }
    /// <summary>0.42: pieces of the line preview that are visible in the current world (tests: the line can be seen).</summary>
    public int WallPreviewVisible => _linePreview.Count(mi => IsInstanceValid(mi) && mi.Visible && mi.IsInsideTree() && mi.GetParent() == _world?.Buildings)
        + (_pathPreview != null && IsInstanceValid(_pathPreview) && _pathPreview.Visible && _pathPreview.IsInsideTree() ? 1 : 0);
    /// <summary>0.31: wall lines sent from the build menu (tests).</summary>
    public int WallLinesSent { get; private set; }

    /// <summary>World input in wall mode (called first by HandleWorldInput): press starts the line, release places it.</summary>
    bool WallInput(InputEvent e)
    {
        if (!WallMode) return false;
        if (PathWidthInput(e)) return true; // 0.38: path width (BuildMenuPaths.cs)
        if (e.IsActionPressed("select"))
        {
            if (e is InputEventMouse m) _pointer = m.Position;
            UpdatePreview();
            if (_hasCell) BeginWallLine(_cellX, _cellZ);
            return true;
        }
        if (e.IsActionReleased("select") && _lineActive)
        {
            if (e is InputEventMouse m) _pointer = m.Position;
            UpdatePreview();
            EndWallLine(_hasCell ? _cellX : _lineX0, _hasCell ? _cellZ : _lineZ0);
            return true;
        }
        return false;
    }

    /// <summary>Starts a wall line at cell (x, z) (button pressed; tests).</summary>
    public void BeginWallLine(int x, int z)
    {
        if (!WallMode) return;
        _lineActive = true;
        _lineX0 = x;
        _lineZ0 = z;
    }

    /// <summary>0.49: the end of the last drawn line: the next one starts there when the press is close to it.</summary>
    (int X, int Z)? _lineEnd;
    /// <summary>A press this close (cells) to the last end goes on from it.</summary>
    const int SnapCells = 2;
    /// <summary>The cell under the mouse was moved onto the end of the last line (tests).</summary>
    public bool LineSnapped { get; private set; }
    /// <summary>What the drawn line does and why cells stay empty (null = nothing drawn; tests).</summary>
    public LineCheck Line { get; private set; }

    /// <summary>
    /// Ends the dragged line at cell (x, z) and sends it; null = sent, else the reason (nothing sent, told in the message
    /// feed too). The tool stays chosen (0.49).
    /// </summary>
    public string EndWallLine(int x, int z)
    {
        if (!_lineActive || _selected == null || _session?.Actions == null) return SiteRules.TextInvalid;
        _lineActive = false;
        var def = _selected;
        var check = CheckWallLine(def, _lineX0, _lineZ0, x, z);
        HideWallPreview();
        if (check.Ok == 0)
        {
            AudioManager.Play(Sfx.Denied);
            string problem = DefenseRules.LineNotice(def, 0, check.Problems, check.Missing);
            Told?.Invoke(problem);
            return problem;
        }
        // 0.31: the segments of the line count as placed by a click of one series: the hero builds them one after
        // another (Main.OnPlacedByClick); lines drawn one after the other join the same series. Recorded before sending
        // (single player answers within Send).
        if (!_seriesOpen)
        {
            _series++;
            _seriesOpen = true;
        }
        ulong at = Time.GetTicksMsec();
        foreach (var (cx, cz, _) in check.Cells) _clicked.Add((def.Id, cx, cz, 0, _series, at));
        _session.Actions.Send(WayRules.IsStrip(def) ? new PlaceWallCommand(def.Id, _lineX0, _lineZ0, x, z, PathWidth) : new PlaceWallCommand(def.Id, _lineX0, _lineZ0, x, z));
        WallLinesSent++;
        _lineEnd = DefenseRules.LineCells(_lineX0, _lineZ0, x, z)[^1];
        return null;
    }

    /// <summary>A right click while drawing drops the line, the tool stays chosen (0.49).</summary>
    bool CancelLine()
    {
        if (!_lineActive) return false;
        _lineActive = false;
        HideWallPreview();
        return true;
    }

    /// <summary>A message for the feed: a line that built nothing, nothing to take back (Main).</summary>
    public event Action<string> Told;

    /// <summary>Per cell of the line: will it be built (free or to be cleared, in reach, still paid for), and why not?</summary>
    LineCheck CheckWallLine(BuildingDef def, int x0, int z0, int x1, int z1)
    {
        var check = new LineCheck { TooLong = Math.Max(Math.Abs(x1 - x0), Math.Abs(z1 - z0)) + 1 > DefenseRules.MaxWallSegments };
        int afford = int.MaxValue, wanted = 0;
        foreach (var c in def.Cost)
            afford = Math.Min(afford, BuildRules.Have(c.Item, _session.Inventory, Stock) / Math.Max(1, c.Amount));
        int rotation = Math.Abs(x1 - x0) >= Math.Abs(z1 - z0) ? 0 : 1;
        var line = LineCellsOf(def, x0, z0, x1, z1);
        // 0.40: a pier starts at the shore (PierRules.Connected, as in the authority).
        var pier = !PierRules.IsPier(def) ? null : PierRules.Connected(line, (x, z) => CheckSpot(def, x, z, rotation, true, 0, Cache) == null,
            PierRules.CellsIn(_session.Buildings), (x, z) => _world.Generator.Height(x, z)).ToHashSet();
        foreach (var (cx, cz) in line)
        {
            var f = Footprint.Of(def, cx, cz, rotation);
            if (GameAuthority.LinePieceThere(_session.Buildings, def, f, VillageRules.LocalTeam)) // 0.49: drawn on from there
            {
                check.Standing++;
                continue;
            }
            // Without the cost: the running count decides that here. 0.40: from memory.
            string problem = CheckSpot(def, cx, cz, rotation, false, 0, Cache, out var info);
            if (problem == null && pier != null && !pier.Contains((cx, cz))) problem = PierRules.TextNoShore;
            if (problem != null)
            {
                check.Problems.Add(problem);
                if (info != null) check.Blockers.Add(info);
            }
            else
            {
                wanted++;
                if (info != null) check.Clears.AddRange(info.Nodes);
            }
            bool good = problem == null && check.Ok < afford;
            if (good) check.Ok++;
            check.Cells.Add((cx, cz, good));
        }
        if (wanted > check.Ok) check.Missing = PayRules.ShortText(def.Cost, Purse, wanted); // of the whole line
        return check;
    }

    /// <summary>Build preview in wall mode (instead of the single ghost): the line from the start cell, or the cell under the cursor.</summary>
    void UpdateWallPreview()
    {
        var view = _world?.Buildings;
        Vector2 screen = PointerOverride ?? GetViewport().GetMousePosition();
        view?.HideGhost();
        if (view == null || IsPointerOver || !_world.PickGround(screen, out double wx, out double wz))
        {
            HideWallPreview();
            return;
        }
        var (x, z) = Footprint.OriginFor(_selected, 0, wx, wz);
        LineSnapped = !_lineActive && _lineEnd is { } end && Math.Abs(end.X - x) <= SnapCells && Math.Abs(end.Z - z) <= SnapCells;
        if (LineSnapped) (x, z) = _lineEnd.Value;
        _cellX = x;
        _cellZ = z;
        _hasCell = true;
        int x0 = _lineActive ? _lineX0 : x, z0 = _lineActive ? _lineZ0 : z;
        var check = Line = CheckWallLine(_selected, x0, z0, x, z);
        var cells = check.Cells;
        int ok = check.Ok;
        if (cells.Count == 0 && !_lineActive) cells.Add((x, z, true)); // over an own piece: a line may start there
        if (LineShown(x0, z0, x, z, cells)) return; // 0.40: the same line as in the last frame (BuildMenuPreview40.cs)
        view.ShowObstacles(check.Blockers, check.Clears); // 0.49 (BuildingViewObstacle49.cs)
        view.WarmSite(_selected);
        if (WayRules.IsStrip(_selected))
        {
            UpdatePathPreview(view, ok, cells); // 0.38: paths are marked on the ground (BuildMenuPaths.cs)
            return;
        }
        int rotation = Math.Abs(x - x0) >= Math.Abs(z - z0) ? 0 : 1;
        _lineOk ??= new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, };
        _lineBad ??= new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, };
        _lineOk.AlbedoColor = MapPaint.Good with { A = 0.45f }; // 0.49: may change in the options
        _lineBad.AlbedoColor = MapPaint.Bad with { A = 0.45f };
        // 0.36: every cell shows a post and an arm towards each neighbour of the line or of walls, gates and towers
        // standing there (WallJoin.Mask, as the built segments): diagonal lines and corners join without gaps.
        _lineMesh ??= new BoxMesh { Size = new Vector3(0.36f, 2.0f, 0.36f) };
        _armMesh ??= new BoxMesh { Size = new Vector3(0.52f, 2.0f, 0.34f) };
        _armDiagMesh ??= new BoxMesh { Size = new Vector3(0.7272f, 2.0f, 0.34f) };
        var lineSet = new HashSet<(int, int)>();
        foreach (var (cx, cz, _) in cells) lineSet.Add((cx, cz));
        var standing = StandingDefenseCells();
        bool Connects(int cx, int cz) => lineSet.Contains((cx, cz)) || standing.Contains((cx, cz));
        int used = 0, joints = 0;
        foreach (var (cx, cz, good) in cells)
        {
            int mask = WallJoin.Mask(cx, cz, rotation, Connects);
            if (!WallJoin.Straight(mask)) joints++;
            float g = Mathf.Max(TileBuilder.SurfaceHeight(_world.Generator, cx + 0.5, cz + 0.5), 0f);
            var centre = new Vector3((float)(cx + 0.5 - _world.OriginX), g + 1.0f, (float)(cz + 0.5 - _world.OriginZ));
            var mat = good ? _lineOk : _lineBad;
            LinePiece(view, used++, _lineMesh, centre, 0f, mat);
            for (int d = 0; d < 8; d++)
            {
                if ((mask & 1 << d) == 0) continue;
                var (dx, dz) = WallJoin.Dirs[d];
                bool diag = WallJoin.Diagonal(d);
                float len = diag ? 0.7072f : 0.5f;
                var dir = new Vector3(dx, 0f, dz).Normalized();
                LinePiece(view, used++, diag ? _armDiagMesh : _armMesh, centre + dir * (len * 0.5f), Mathf.Atan2(-dz, dx), mat);
            }
        }
        for (int i = used; i < _linePreview.Count; i++)
            if (IsInstanceValid(_linePreview[i])) _linePreview[i].Visible = false;
        WallPreviewJoints = joints;
        WallPreviewOk = ok;
        WallPreviewCount = cells.Count;
        // 0.31: every material of the line (stone walls cost stone and planks).
        string costText = string.Join(", ", _selected.Cost.Where(c => c != null && c.Amount > 0).Select(c => $"{ok * c.Amount} {ItemDatabase.NameOf(c.Item)}"));
        SetStatus(_lineActive
            ? $"{_selected.Name}: {ok} von {cells.Count} Abschnitten · {costText} · loslassen: bauen · Rechtsklick: verwerfen"
            : $"{_selected.Name} · Linksklick halten und ziehen · Rechtsklick: fertig", ok == 0 && _lineActive); // 0.40
    }

    /// <summary>One box of the line preview (pooled).</summary>
    void LinePiece(Node parent, int index, Mesh mesh, Vector3 position, float yaw, Material mat)
    {
        while (_linePreview.Count <= index)
        {
            var created = new MeshInstance3D { Name = "WallPreview", CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            parent.AddChild(created);
            _linePreview.Add(created);
        }
        var mi = _linePreview[index];
        // 0.42: the pieces hang under the world's BuildingView; a new world (a client joining, a reload) freed them
        // and the line stayed invisible: a freed or foreign piece is made again under the current view.
        if (!IsInstanceValid(mi) || mi.GetParent() != parent)
        {
            if (IsInstanceValid(mi)) mi.QueueFree();
            mi = new MeshInstance3D { Name = "WallPreview", CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            parent.AddChild(mi);
            _linePreview[index] = mi;
            WallPreviewRebuilt++;
        }
        mi.Mesh = mesh;
        mi.Position = position;
        mi.Rotation = new Vector3(0f, yaw, 0f);
        mi.MaterialOverride = mat;
        mi.Visible = true;
    }

    /// <summary>Cells of the walls, gates and towers standing on level 0 (cached for half a second while drawing).</summary>
    HashSet<(int X, int Z)> StandingDefenseCells()
    {
        ulong now = Time.GetTicksMsec();
        if (_standingCells == null || now - _standingAt > 500)
        {
            _standingCells = WallJoin.Cells(_session?.Buildings?.All);
            _standingAt = now;
        }
        return _standingCells;
    }

    void HideWallPreview()
    {
        HidePathPreview(); // 0.38
        Line = null;
        if (_world?.Buildings is { } view && IsInstanceValid(view)) view.HideObstacle(); // 0.49
        foreach (var mi in _linePreview)
            if (IsInstanceValid(mi)) mi.Visible = false;
        WallPreviewOk = WallPreviewCount = WallPreviewJoints = 0;
        _lineKey = null; // 0.40
    }
}
