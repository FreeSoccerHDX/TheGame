using Gnomeworks.Game;

namespace Gnomeworks.World;

// Who the right click speaks to (hover hint, cursor, selection panel) and the double click: all of a kind on screen.
public partial class UnitView
{
    Unit _hoverUnit;

    /// <summary>The unit under the mouse, of any team (refreshed about 15 times a second).</summary>
    public Unit HoverUnit => _hoverUnit;

    /// <summary>Counts of the current selection.</summary>
    public Commanded Commanded
    {
        get
        {
            int workers = 0, soldiers = 0, archers = 0, rams = 0;
            foreach (long id in _selected)
            {
                if (_store.Get(id) is not { } u) continue;
                if (!MilitaryRules.IsSoldier(u))
                {
                    workers++;
                    continue;
                }
                soldiers++;
                if (MilitaryRules.CanGarrison(u)) archers++;
                if (MilitaryRules.IsSiege(u)) rams++;
            }
            return new Commanded(workers, soldiers, archers, rams, _ships.Count);
        }
    }

    /// <summary>Double click: selects all own units of the same kind in view; <paramref name="add"/> keeps the selection.</summary>
    public int SelectKindOnScreen(string kind, bool add)
    {
        var cam = _view.Rig?.Camera;
        if (cam == null) return 0;
        if (!add) ClearSelected();
        int n = 0;
        var screen = GetViewport().GetVisibleRect();
        foreach (var s in _shown.Values)
        {
            if (s.Unit.Team != LocalTeam || s.Unit.Kind != kind || !s.Visible) continue;
            var c = s.Pos + new Godot.Vector3(0f, 0.55f, 0f);
            if (cam.IsPositionBehind(c) || !screen.HasPoint(cam.UnprojectPosition(c))) continue;
            _selected.Add(s.Unit.Id);
            n++;
        }
        RefreshPanel();
        return n;
    }

    void ClearSelected()
    {
        _selected.Clear();
        _ships.Clear();
    }
}
