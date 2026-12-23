using System.Linq;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.World;

/// <summary>Who a right click on the map sent (0.42).</summary>
public enum MapOrderResult { None, Units, Hero }

// 0.42 (playtest: "a right click on the map should send the hero or the units there"): the big map and the minimap
// send the selected units to the clicked point (UnitOrder.Move), without a selection the hero walks there (his path
// search, "Kein Weg gefunden" when there is none). Ctrl + right click on the big map still looks there (free camera).
public partial class UnitView
{
    /// <summary>The last order from the map (tests).</summary>
    public MapOrderResult LastMapOrder { get; private set; }

    /// <summary>A right click on the map at the world position (x, z): the selection moves there, else the hero.</summary>
    public MapOrderResult OrderFromMap(double x, double z, bool queue = false)
    {
        var p = _view.Player;
        var gen = _view.Generator;
        if (p == null || (gen != null && !gen.InBounds(x, z))) return LastMapOrder = MapOrderResult.None;
        var actions = _view.Session?.Actions;
        if (_selected.Count > 0 && actions != null)
        {
            var ids = _selected.OrderBy(id => id).ToList();
            SendOrder(new UnitOrderCommand(ids, UnitOrder.Move, x, z, Queue: queue), x, z); // 0.49: marker and sound as in the world; Shift = after the current order
            return LastMapOrder = MapOrderResult.Units;
        }
        if (!p.WalkFromMap(x, z)) return LastMapOrder = MapOrderResult.None;
        Core.AudioManager.Play(Core.Sfx.UiClick);
        return LastMapOrder = MapOrderResult.Hero;
    }
}

public partial class PlayerCharacter
{
    /// <summary>0.42: the hero walks to a point picked on the map (like a right click on bare ground); false = he can not now.</summary>
    public bool WalkFromMap(double x, double z)
    {
        if (_session == null || !InputEnabled || InCave || Ship != null || InBuildMode) return false;
        StopAttack();
        StopCurrentJob();
        if (_buildSite != 0) EndBuildWork();
        if (_heroWorkId != 0) EndHeroWork();
        _clickHeld = false;
        WalkTo(x, z, -1, notify: true);
        return true;
    }
}
