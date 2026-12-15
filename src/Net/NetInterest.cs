using System;
using System.Collections.Generic;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.20 network interest management (docs/MULTIPLAYER.md "Interesse", docs/PERFORMANCE.md "0.20").
//
// Every remote player (guest) has an interest area: the 512 m save regions (ResourceId.RegionSize, the
// same squares as the region files of WorldChanges and the root tiles of the terrain streamer) whose
// rectangle lies within EnterRadius of its hero; a region stays in the area until it is farther than
// LeaveRadius (hysteresis, no flicker on a region border). Spatial events (node changes, piles, unit
// spawns, detail changes of buildings) go only to guests whose area holds their position; a region that
// enters the area is sent as a whole (InterestEvent: nodes, piles, buildings, units, removals included),
// a region that leaves it is forgotten by the client (piles, units). Global data (stockpiles, research,
// clock, factions, events, chat, admin, player list, terrain edits, removals) still goes to everybody.
// The host's own player and single player are untouched: their mirror is the authority itself.
// Godot-free (compiled into tools/CoreTests).

/// <summary>A 512 m save region (<see cref="ResourceId.RegionSize"/>): floor(x / 512), floor(z / 512).</summary>
public readonly record struct RegionKey(long X, long Z)
{
    public override string ToString() => $"{X},{Z}";
}

/// <summary>Where an event matters: everywhere (<see cref="Global"/>) or only in one region.</summary>
public readonly record struct InterestScope(bool Global, RegionKey Region)
{
    public static readonly InterestScope Everybody = new(true, default);
    public static InterestScope At(RegionKey region) => new(false, region);
}

/// <summary>Region math of the interest areas (pure functions).</summary>
public static class NetInterest
{
    public const int RegionSize = ResourceId.RegionSize;
    /// <summary>A region whose rectangle comes within this distance (m) of the hero enters the interest area.</summary>
    public const double EnterRadius = 1024;
    /// <summary>A region leaves the interest area when its rectangle is farther than this (m) from the hero.</summary>
    public const double LeaveRadius = 1280;
    /// <summary>Seconds between two checks of the interest areas (the hero moves at most ~3 m in between).</summary>
    public const double CheckInterval = 0.25;
    /// <summary>Movement of players outside a guest's area goes to it only this often (Hz; map and player list).</summary>
    public const int FarMoveRate = 1;

    public static long Floor(double v) => (long)Math.Floor(v / RegionSize);

    public static RegionKey RegionOf(double x, double z) =>
        new(double.IsFinite(x) ? Floor(x) : 0, double.IsFinite(z) ? Floor(z) : 0);

    /// <summary>Region of a resource node: the same as its region file (grid cell origin).</summary>
    public static RegionKey RegionOf(ResourceId id) => new(id.RegionX, id.RegionZ);

    /// <summary>Distance (m) from (x, z) to the rectangle of a region (0 inside).</summary>
    public static double Distance(RegionKey r, double x, double z)
    {
        double x0 = (double)r.X * RegionSize, z0 = (double)r.Z * RegionSize;
        double dx = x < x0 ? x0 - x : x > x0 + RegionSize ? x - (x0 + RegionSize) : 0;
        double dz = z < z0 ? z0 - z : z > z0 + RegionSize ? z - (z0 + RegionSize) : 0;
        return Math.Sqrt(dx * dx + dz * dz);
    }

    /// <summary>All regions whose rectangle lies within <paramref name="radius"/> of (x, z).</summary>
    public static List<RegionKey> Around(double x, double z, double radius)
    {
        var list = new List<RegionKey>();
        if (!double.IsFinite(x) || !double.IsFinite(z)) return list;
        long x0 = Floor(x - radius), x1 = Floor(x + radius), z0 = Floor(z - radius), z1 = Floor(z + radius);
        for (long rz = z0; rz <= z1; rz++)
            for (long rx = x0; rx <= x1; rx++)
            {
                var r = new RegionKey(rx, rz);
                if (Distance(r, x, z) <= radius) list.Add(r);
            }
        return list;
    }

    /// <summary>
    /// Moves an interest area with its hero at (x, z): regions within <see cref="EnterRadius"/> that are not in
    /// <paramref name="area"/> are added (and listed in <paramref name="entered"/>), regions farther than
    /// <see cref="LeaveRadius"/> are removed (listed in <paramref name="left"/>). True if anything changed.
    /// </summary>
    public static bool Update(HashSet<RegionKey> area, double x, double z, List<RegionKey> entered, List<RegionKey> left) =>
        Update(area, x, z, entered, left, false, 0, 0);

    /// <summary>
    /// 0.37: as above, plus the camera point (<paramref name="camX"/>, <paramref name="camZ"/>) when <paramref name="hasCam"/>:
    /// regions within CameraFocusRules.RegionRadius of it enter as well and stay until they are farther than that plus
    /// CameraFocusRules.RegionLeaveSlack from it (and farther than LeaveRadius from the hero).
    /// </summary>
    public static bool Update(HashSet<RegionKey> area, double x, double z, List<RegionKey> entered, List<RegionKey> left, bool hasCam, double camX, double camZ)
    {
        entered?.Clear();
        left?.Clear();
        if (area == null || !double.IsFinite(x) || !double.IsFinite(z)) return false;
        hasCam = hasCam && double.IsFinite(camX) && double.IsFinite(camZ);
        bool changed = false;
        List<RegionKey> drop = null;
        foreach (var r in area)
        {
            if (Distance(r, x, z) <= LeaveRadius) continue;
            if (hasCam && Distance(r, camX, camZ) <= CameraFocusRules.RegionRadius + CameraFocusRules.RegionLeaveSlack) continue;
            (drop ??= new List<RegionKey>()).Add(r);
        }
        if (drop != null)
        {
            foreach (var r in drop)
            {
                area.Remove(r);
                left?.Add(r);
            }
            changed = true;
        }
        foreach (var r in Around(x, z, EnterRadius))
        {
            if (!area.Add(r)) continue;
            entered?.Add(r);
            changed = true;
        }
        if (hasCam)
            foreach (var r in Around(camX, camZ, CameraFocusRules.RegionRadius))
            {
                if (!area.Add(r)) continue;
                entered?.Add(r);
                changed = true;
            }
        return changed;
    }

    /// <summary>
    /// What a far client needs to know of a building even outside its area (the map, research requirements,
    /// navigation): type, place, team, level and whether it is still a site or being upgraded. A change of this
    /// key goes to everybody; other changes (storage, machine, crafting, food, damage) only to the area.
    /// </summary>
    public static string CoarseKey(Building b) => b == null ? "" :
        FormattableString.Invariant($"{b.Def}|{b.X}|{b.Z}|{b.Rotation}|{b.Level}|{b.Team}|{b.Owner}|{b.Construction.HasValue}|{b.Tier}|{b.Upgrade.HasValue}|{b.PortalHome}|{b.PortalName}"); // 0.37: a portal's Heimportal goes to everybody; 0.42: its name too (map, target lists)
}
