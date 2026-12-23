using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.UI;

// 0.49 the demolish tool on walls and paths: Strg + click (or a double click) takes the whole joined wall or path, Strg + a
// frame every own wall, fence, path and pier piece in it – nothing else. The pieces are shown red with their number before
// the click. If all of them are being torn down already, the same click stops that.
public partial class BuildMenu
{
    /// <summary>Test hook: Strg held (null = the keyboard).</summary>
    public bool? CtrlOverride { get; set; }

    bool Ctrl => CtrlOverride ?? Input.IsKeyPressed(Key.Ctrl);

    readonly List<Building> _removeLine = new();
    (long, long, bool) _removeLineKey;
    /// <summary>The wall of the last click: a double click takes the rest of it.</summary>
    List<Building> _clickedLine;

    static bool IsPiece(Building b) => WayRules.IsLine(BuildingDatabase.Get(b?.Def));

    /// <summary>Every frame in the demolish tool: which pieces Strg would take right now.</summary>
    void TickRemoveLine()
    {
        List<Building> now = null;
        if (_markDrag) now = _markCtrl ? _linesInRect : null;
        else if (Ctrl && !IsPointerOver && _world?.Buildings?.Pick(_pointer) is { } b && IsPiece(b) && VillageRules.TeamOf(b) == VillageRules.LocalTeam)
        {
            var key = (b.Id, _session.Buildings.LayoutVersion, true);
            if (key != _removeLineKey)
            {
                _removeLineKey = key;
                _removeLine.Clear();
                _removeLine.AddRange(DemolishManyRules.LineOf(b, _session.Buildings));
            }
            now = _removeLine;
        }
        if (now != _removeLine) _removeLineKey = default;
        _removeShown = now;
        _world?.Buildings?.ShowRemoval(now);
    }

    List<Building> _removeShown;
    List<Building> _linesInRect = new();

    void HideRemoveLine()
    {
        _removeShown = null;
        _removeLineKey = default;
        if (_world?.Buildings is { } view && IsInstanceValid(view)) view.ShowRemoval(null);
    }

    /// <summary>"Ganze Linie: 27 Felder abreißen" at the mouse (null = Strg is not held over a wall or path).</summary>
    string LineRemoveHint()
    {
        if (Current != Mode.Remove || _markDrag || _removeShown is not { Count: > 0 } line) return null;
        string count = DemolishManyRules.CountText(line.Count);
        return AllRunning(line) ? $"Ganze Linie: Abriss anhalten ({count})" : $"Ganze Linie abreißen: {count}";
    }

    bool AllRunning(List<Building> line) => line.All(b => _session?.Buildings.Get(b.Id) is { Construction: null, Demolish: not null });

    /// <summary>Tears these pieces down, or stops it when all are being torn down already. False = nothing sent.</summary>
    public bool RemoveMany(List<Building> pieces)
    {
        var there = (pieces ?? new List<Building>()).Select(b => _session?.Buildings.Get(b.Id)).Where(b => b != null).Take(DemolishManyRules.Max).ToList();
        if (there.Count == 0 || _session?.Actions == null)
        {
            AudioManager.Play(Sfx.Denied);
            return false;
        }
        var ids = there.Select(b => b.Id).ToList();
        AudioManager.Play(Sfx.UiClick);
        if (AllRunning(there))
        {
            _session.Actions.Send(new RemoveBuildingsCommand(ids, Cancel: true));
            return true;
        }
        var finished = there.Where(b => b.Construction == null && b.Demolish == null).ToList();
        _session.Actions.Send(new RemoveBuildingsCommand(ids));
        NoteDone(finished.Select(b => b.Id).ToList(), true);
        foreach (var b in finished) DemolishRequested?.Invoke(b);
        return true;
    }

    /// <summary>Own wall, fence, path and pier pieces whose foot lies in the screen rectangle.</summary>
    List<Building> LinesIn(Vector2 a, Vector2 b)
    {
        var list = new List<Building>();
        if (_world?.Rig?.Camera is not { } cam || _session == null) return list;
        var rect = new Rect2(a, Vector2.Zero).Expand(b);
        foreach (var piece in _session.Buildings.Near(_world.FocusWorldX, _world.FocusWorldZ, MarkReach))
        {
            if (!IsPiece(piece) || VillageRules.TeamOf(piece) != VillageRules.LocalTeam) continue;
            var f = piece.GetFootprint();
            float y = Mathf.Max(Gnomeworks.World.TileBuilder.SurfaceHeight(_world.Generator, f.CenterX, f.CenterZ), 0f);
            var at = new Vector3((float)(f.CenterX - _world.OriginX), y + 0.2f, (float)(f.CenterZ - _world.OriginZ));
            if (!cam.IsPositionBehind(at) && rect.HasPoint(cam.UnprojectPosition(at))) list.Add(piece);
        }
        return list.Count <= DemolishManyRules.Max ? list : list.GetRange(0, DemolishManyRules.Max);
    }
}
