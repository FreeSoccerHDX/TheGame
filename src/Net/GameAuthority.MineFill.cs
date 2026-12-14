using System.Collections.Generic;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

public sealed partial class GameAuthority
{
    readonly List<Building> _mineFillNear = new();

    /// <summary>
    /// True if a figure of <paramref name="radius"/> at (x, z) would stand in the solid rock fill of a mine (MineBodyRules
    /// boxes behind it). Nobody may be put there.
    /// </summary>
    public bool InMineFill(double x, double z, double radius)
    {
        if (Buildings == null || GroundAt == null) return false;
        Buildings.Near(x, z, MineBodyRules.MaxFill + MineBodyRules.Shoulder + radius + 1, _mineFillNear);
        foreach (var b in _mineFillNear)
        {
            var def = BuildingDatabase.Get(b.Def);
            if (def?.Mine == null) continue;
            foreach (var box in MineBodyRules.BoxesOf(b, def, GroundAt))
                if (box.Contains(x, z) || box.DistanceTo(x, z) < radius) return true;
        }
        return false;
    }
}
