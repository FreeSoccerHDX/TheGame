using System;
using System.Collections.Generic;

namespace Gnomeworks.Game;

// 0.14 defence (roadmap stage 34). Godot-free rules shared by the authority (GameAuthority.Defense.cs),
// the views and the core tests: palisade walls placed as a dragged line of 1×1 segments, gates that let
// the own side through and stop enemies, watchtowers whose garrison shoots arrows, hit points of buildings
// and their repair, and the "is this village walled in" flood fill the bandits use to pick a wall to break.

/// <summary>Defence part of a building type (data/buildings.json "defense").</summary>
public sealed class DefenseDef
{
    /// <summary>"wall" (palisade segment, placed as a line), "gate" (passable for the own side) or "tower" (arrows).</summary>
    public string Kind { get; set; }
    /// <summary>Tower: shooting range in metres (from the footprint centre).</summary>
    public float Range { get; set; } = 20f;
    /// <summary>Tower: damage of one arrow.</summary>
    public float Damage { get; set; } = 10f;
    /// <summary>Tower: seconds between two arrows of one archer.</summary>
    public float Seconds { get; set; } = 1.5f;
    /// <summary>0.31: material tier (0 = wood/palisade, 1 = stone). A wall of a higher tier is placed over lower walls and replaces them.</summary>
    public int Tier { get; set; }
    /// <summary>0.46: what a tower shoots: null = arrows, "cannon", "tesla" (LateTowerRules).</summary>
    public string Shot { get; set; }
    /// <summary>0.46 cannon: cannot hit closer than this (m); share of the damage for enemies within SplashRadius (m) of the ball.</summary>
    public float MinRange { get; set; }
    public float Splash { get; set; }
    public float SplashRadius { get; set; }
    /// <summary>0.46 Tesla: the flash jumps to so many more enemies, each within JumpRange (m) of the last, with JumpShare of its damage.</summary>
    public int Jumps { get; set; }
    public float JumpRange { get; set; }
    public float JumpShare { get; set; } = 1f;
}

/// <summary>Rules and numbers of walls, gates, towers and building hit points.</summary>
public static class DefenseRules
{
    public const string Palisade = "building.palisade", Gate = "building.gate", Watchtower = "building.watchtower";
    /// <summary>0.31 stone defence (age "Handwerk"): stone wall, stone gate, stone tower.</summary>
    /// <summary>0.36: the Flechtzaun (woven branches, tier −1: a palisade replaces it).</summary>
    public const string WattleFence = "building.wattle_fence";
    public const string StoneWall = "building.stone_wall", StoneGate = "building.stone_gate", StoneTower = "building.stone_tower";
    public const string KindWall = "wall", KindGate = "gate", KindTower = "tower";

    /// <summary>Most segments of one dragged wall line.</summary>
    public const int MaxWallSegments = 40;
    /// <summary>A full repair (from 0 to full health) costs this share of the building cost.</summary>
    public const float RepairShare = 0.5f;
    /// <summary>The town centre and platforms never drop below this health (damaged and out of order, not destroyed).</summary>
    public const float MinHealthOther = 1f;
    /// <summary>Health of a building type without "health" in the data: base plus per footprint cell.</summary>
    public const float BaseHealth = 60f, HealthPerCell = 30f;
    /// <summary>Radius (m) around a town centre in which the walls are looked at for "walled in".</summary>
    public const int EnclosureRadius = 60;
    /// <summary>Raiding bandits within this distance (m) of the town centre attack the village's buildings.</summary>
    public const double RaidBuildingRadius = 26;
    /// <summary>Building hits and arrows reach players within this distance (m).</summary>
    public const double EventRadius = 190;
    /// <summary>Notices about attacked or destroyed buildings at most this often (seconds of play).</summary>
    public const double NoticeInterval = 30;

    public const string TextWallHit = "Banditen greifen die Verteidigung an!";
    public const string TextDestroyed = "{0} wurde zerstört";
    public const string TextRepairMissing = "Für die Reparatur fehlt: {0}";
    /// <summary>0.49: a wall or gate over the wall of another clan.</summary>
    public const string TextForeign = "Im Weg: Mauer eines anderen Clans";

    /// <summary>
    /// 0.49: the notice after a drawn line of <paramref name="def"/>: what stayed empty and why (null = the whole line stands);
    /// <paramref name="missing"/> = the material that ran out.
    /// </summary>
    public static string LineNotice(BuildingDef def, int placed, LineProblems blocked, string missing)
    {
        string name = def?.Name ?? "Linie", why = blocked?.Text();
        if (missing != null)
            return placed == 0 ? $"{name}: Es fehlt: {missing}" : placed == 1 ? $"{name}: Das Material reicht nur für 1 Feld – es fehlt: {missing}" : $"{name}: Das Material reicht nur für {placed} Felder – es fehlt: {missing}";
        if (placed == 0) return why == null ? $"{name}: Hier steht schon alles" : $"{name}: Nichts gebaut – {why}";
        return why == null ? null : $"{name}: {why}";
    }
    public const string TextRepair = "Reparieren";
    /// <summary>0.36: below this share of its health a building stops working until it is repaired.</summary>
    public const float WreckedShare = 0.2f;
    public const string TextWrecked = "Beschädigt – reparieren";
    public const string TextWreckedRefused = "{0} ist beschädigt (unter 20 %) – erst reparieren";

    public static bool IsWall(BuildingDef def) => def?.Defense?.Kind == KindWall;
    public static bool IsGate(BuildingDef def) => def?.Defense?.Kind == KindGate;
    public static bool IsTower(BuildingDef def) => def?.Defense?.Kind == KindTower;
    public static bool IsWall(string defId) => IsWall(BuildingDatabase.Get(defId));
    public static bool IsGate(string defId) => IsGate(BuildingDatabase.Get(defId));
    public static bool IsTower(string defId) => IsTower(BuildingDatabase.Get(defId));

    /// <summary>Walls, gates and towers: they fall when their health is gone (everything else only gets damaged).</summary>
    public static bool Destructible(BuildingDef def) => def?.Defense != null || PortalRules.IsPortal(def); // 0.37: portals can be destroyed too

    /// <summary>
    /// Height difference allowed across a footprint: palisade segments (1×1, stakes dug in) stand on any slope a
    /// walker can climb (1.6 m over a cell, NavWorld.MaxGrade 1.1 along the diagonal), else BuildRules.MaxSlope.
    /// </summary>
    public static float MaxSlope(BuildingDef def) => IsWall(def) || WayRules.IsPath(def) ? 1.6f : BuildRules.MaxSlope; // 0.37: paths go over slopes; 0.40: stone walls too (decks more than a step apart do not connect)

    /// <summary>Material tier of a defence building (0 = wood, 1 = stone; other buildings 0).</summary>
    public static int TierOf(BuildingDef def) => def?.Defense?.Tier ?? 0;

    /// <summary>
    /// A defence building placed over others replaces them (their cost goes back to the stockpile): a gate or a
    /// tower goes over wall segments of its tier or lower; 0.31: a wall goes over walls of a lower tier (stone over
    /// palisade = the upgrade in place), a gate over gates of a lower tier, a tower over towers of a lower tier.
    /// </summary>
    public static bool Replaces(BuildingDef placed, BuildingDef existing)
    {
        if (placed?.Defense == null || existing?.Defense == null) return false;
        int tp = TierOf(placed), te = TierOf(existing);
        if ((IsGate(placed) || IsTower(placed)) && IsWall(existing)) return te <= tp;
        if (IsWall(placed) && IsWall(existing)) return te < tp;
        if (IsGate(placed) && IsGate(existing)) return te < tp;
        if (IsTower(placed) && IsTower(existing)) return te < tp;
        return false;
    }

    /// <summary>Full health of a building type ("health" in the data, else from its footprint).</summary>
    public static float MaxHealth(BuildingDef def)
    {
        if (def == null) return BaseHealth;
        if (def.Health > 0f && float.IsFinite(def.Health)) return def.Health;
        return BaseHealth + HealthPerCell * ModelSizes.BalanceCells(def); // 0.37: the 0.36 footprint (bigger buildings, same balance)
    }

    public static float MaxHealth(Building b)
    {
        var def = BuildingDatabase.Get(b?.Def);
        return MaxHealth(def) * TowerRules.HealthFactor(b, def); // 0.31: upgraded watchtowers hold more
    }

    /// <summary>Health left (0..MaxHealth); Building.Damage is the health lost.</summary>
    public static float Health(Building b) => b == null ? 0f : Math.Max(0f, MaxHealth(b) - Math.Max(0f, b.Damage));

    /// <summary>Share of health left (0..1).</summary>
    public static float Fraction(Building b) => b == null ? 0f : Math.Clamp(Health(b) / Math.Max(1f, MaxHealth(b)), 0f, 1f);

    /// <summary>Lowest health a building can drop to: 0 (it falls), or <see cref="MinHealthOther"/> for the town centre and platforms (RuinRules.Falls).</summary>
    public static float MinHealth(BuildingDef def) => RuinRules.Falls(def) ? 0f : MinHealthOther;

    /// <summary>A finished building that lost at least one hit point: workers and the hero can repair it.</summary>
    public static bool NeedsRepair(Building b) => b != null && b.Construction == null && b.Damage >= 1f;

    /// <summary>
    /// 0.36: a finished building below <see cref="WreckedShare"/> of its health does not work (no production, no
    /// storage access, no training or research, towers do not shoot) until it is repaired. Walls and gates keep
    /// blocking and opening: they have nothing else to do.
    /// </summary>
    public static bool Wrecked(Building b)
    {
        if (b == null || b.Construction != null || !(b.Damage >= 1f)) return false;
        var def = BuildingDatabase.Get(b.Def);
        if (def == null || IsWall(def) || IsGate(def)) return false;
        return Fraction(b) < WreckedShare;
    }

    /// <summary>
    /// A click of the hero on this building repairs it (instead of using it): damaged walls, gates and towers, and
    /// damaged buildings that have nothing else to do by hand; 0.36: every building below 20 % (Wrecked).
    /// </summary>
    public static bool HeroRepairs(Building b)
    {
        if (!NeedsRepair(b)) return false;
        var def = BuildingDatabase.Get(b.Def);
        return (Destructible(def) && !PortalRules.IsPortal(def)) || Wrecked(b) || // 0.37: a scratched portal opens its window (workers repair it; below 20 % the click repairs)
             ((BuildingUseRules.UseOf(def) is BuildingUse.None or BuildingUse.Power or BuildingUse.Waypoint) && !HeroWorkRules.CanWork(def) && !BuildingUseRules.InfoWindow(def)); // 0.16: power buildings too; 0.38: a house or Holzfällerhütte opens its window (Shift + click repairs)
    }

    /// <summary>Health a second of repair work gives back: the whole building in about its build time (at least 5).</summary>
    public static float RepairPerSecond(BuildingDef def) => Math.Max(5f, MaxHealth(def) / Math.Max(4f, VillageRules.BuildSeconds(def)));

    /// <summary>Material a repair of <paramref name="health"/> hit points costs (fractions; the authority takes whole items as they add up).</summary>
    public static IEnumerable<(string Item, double Amount)> RepairCost(BuildingDef def, float health)
    {
        if (def?.Cost == null || health <= 0) yield break;
        double share = RepairShare * health / Math.Max(1f, MaxHealth(def));
        foreach (var c in def.Cost)
            if (c != null && c.Amount > 0 && !string.IsNullOrEmpty(c.Item)) yield return (c.Item, c.Amount * share);
    }

    /// <summary>
    /// Buildings an enemy cannot walk through (its path search and the "walled in" check): everything that blocks
    /// a walker (no platform or stairs), gates included. <paramref name="friendly"/> = a walker of a player team:
    /// gates let it through.
    /// </summary>
    public static bool Blocks(BuildingDef def, bool friendly)
    {
        if (def == null) return true;
        if (LevelRules.IsWalkable(def)) return false;
        if (WalkRules.Passes(WalkRules.TopOf(def), 0f)) return false;
        return !(friendly && IsGate(def));
    }

    /// <summary>
    /// Cells of a wall line from (x0, z0) to (x1, z1) (Bresenham, 8-connected: diagonal neighbours touch at a
    /// corner, which a walker cannot squeeze through), at most <paramref name="max"/> cells.
    /// </summary>
    public static List<(int X, int Z)> LineCells(int x0, int z0, int x1, int z1, int max = MaxWallSegments)
    {
        var cells = new List<(int, int)>();
        int dx = Math.Abs(x1 - x0), dz = -Math.Abs(z1 - z0);
        int sx = x0 < x1 ? 1 : -1, sz = z0 < z1 ? 1 : -1;
        int err = dx + dz;
        int x = x0, z = z0;
        while (cells.Count < Math.Max(1, max))
        {
            cells.Add((x, z));
            if (x == x1 && z == z1) break;
            int e2 = 2 * err;
            if (e2 >= dz)
            {
                err += dz;
                x += sx;
            }
            if (e2 <= dx)
            {
                err += dx;
                z += sz;
            }
        }
        return cells;
    }

    /// <summary>
    /// The enemy a tower shoots at: the nearest of <paramref name="enemies"/> within <paramref name="range"/> of
    /// (x, z), or null.
    /// </summary>
    public static Unit TowerTarget(double x, double z, double range, IEnumerable<Unit> enemies)
    {
        Unit best = null;
        double bestD = range * range;
        foreach (var u in enemies ?? Array.Empty<Unit>())
        {
            if (u == null) continue;
            double d = (u.X - x) * (u.X - x) + (u.Z - z) * (u.Z - z);
            if (d <= bestD)
            {
                bestD = d;
                best = u;
            }
        }
        return best;
    }

    /// <summary>Seconds between two arrows of a tower with <paramref name="archers"/> in it (a second archer shoots too).</summary>
    public static double ShotSeconds(DefenseDef d, int archers) => Math.Max(0.3, (d?.Seconds ?? 1.5f) / Math.Max(1, archers));
}

/// <summary>
/// 0.31 wall joints: which neighbours a wall segment reaches out to. A segment draws an arm towards every
/// neighbouring cell that holds a wall, gate or tower (any tier, sites too); towards a diagonal neighbour only
/// when neither of the two cells between holds one (a staircase of a drawn diagonal line, no triangles at
/// corners). A lone segment or a line end gets the straight piece along its rotation. Directions are world
/// directions (+X east, +Z south), bit i = <see cref="Dirs"/>[i]. Godot-free (views and core tests).
/// </summary>
public static class WallJoin
{
    public const int E = 1, SE = 2, S = 4, SW = 8, W = 16, NW = 32, N = 64, NE = 128;
    public static readonly (int Dx, int Dz)[] Dirs = { (1, 0), (1, 1), (0, 1), (-1, 1), (-1, 0), (-1, -1), (0, -1), (1, -1) };

    /// <summary>True for directions 1, 3, 5, 7 (diagonal arms, √2 long).</summary>
    public static bool Diagonal(int dir) => (dir & 1) == 1;

    /// <summary>Arms of the segment at (x, z): <paramref name="connects"/> says whether a cell holds a joining defence building.</summary>
    public static int Mask(int x, int z, int rotation, Func<int, int, bool> connects)
    {
        int mask = 0;
        if (connects != null)
        {
            for (int d = 0; d < 8; d += 2)
                if (connects(x + Dirs[d].Dx, z + Dirs[d].Dz)) mask |= 1 << d;
            for (int d = 1; d < 8; d += 2)
            {
                var (dx, dz) = Dirs[d];
                if (connects(x + dx, z + dz) && !connects(x + dx, z) && !connects(x, z + dz)) mask |= 1 << d;
            }
        }
        if (mask == 0) return rotation % 2 == 1 ? N | S : E | W;
        // A line end: straight through (the open end looks like the old segment).
        for (int d = 0; d < 8; d++)
            if (mask == 1 << d) return mask | 1 << ((d + 4) % 8);
        return mask;
    }

    /// <summary>The straight pieces (the plain segment model): east–west or north–south only.</summary>
    public static bool Straight(int mask) => mask == (E | W) || mask == (N | S);

    /// <summary>Number of arms.</summary>
    public static int Arms(int mask)
    {
        int n = 0;
        for (int d = 0; d < 8; d++) if ((mask & 1 << d) != 0) n++;
        return n;
    }

    /// <summary>Cells of a footprint that hold defence buildings (wall, gate, tower) of the store, level 0 (helper for views and tests).</summary>
    public static HashSet<(int X, int Z)> Cells(IEnumerable<Building> buildings)
    {
        var set = new HashSet<(int, int)>();
        foreach (var b in buildings ?? Array.Empty<Building>())
        {
            if (b == null || b.Level != 0) continue;
            var def = BuildingDatabase.Get(b.Def);
            if (def?.Defense == null) continue;
            foreach (var c in b.GetFootprint(def).Cells()) set.Add(c);
        }
        return set;
    }

    /// <summary>
    /// Own wall sites that continue a line from <paramref name="from"/>: the unfinished wall, gate and tower sites of
    /// the team reachable from it over neighbouring defence buildings (finished ones bridge), at most
    /// <paramref name="steps"/> cells away, nearest along the chain first (the hero builds them one after another).
    /// </summary>
    public static List<Building> LineSites(Building from, IEnumerable<Building> buildings, int team, int steps = DefenseRules.MaxWallSegments * 2)
    {
        var result = new List<Building>();
        if (from == null) return result;
        var byCell = new Dictionary<(int, int), Building>();
        foreach (var b in buildings ?? Array.Empty<Building>())
        {
            if (b == null || b.Level != 0) continue;
            var def = BuildingDatabase.Get(b.Def);
            if (def?.Defense == null) continue;
            foreach (var c in b.GetFootprint(def).Cells()) byCell[c] = b;
        }
        var seen = new HashSet<long> { from.Id };
        var queue = new Queue<((int, int) Cell, int Depth)>();
        foreach (var c in from.GetFootprint().Cells()) queue.Enqueue((c, 0));
        var visited = new HashSet<(int, int)>(from.GetFootprint().Cells());
        while (queue.Count > 0)
        {
            var ((cx, cz), depth) = queue.Dequeue();
            if (depth >= steps) continue;
            foreach (var (dx, dz) in Dirs)
            {
                var n = (cx + dx, cz + dz);
                if (!visited.Add(n) || !byCell.TryGetValue(n, out var nb)) continue;
                queue.Enqueue((n, depth + 1));
                if (!seen.Add(nb.Id)) continue;
                if (nb.Construction != null && VillageRules.TeamOf(nb) == team) result.Add(nb);
            }
        }
        return result;
    }
}

/// <summary>
/// "Walled in" around a town centre (0.14): a 4-connected flood fill on the 1 m grid from the town centre out to
/// <see cref="DefenseRules.EnclosureRadius"/>, where every building an enemy cannot pass (walls, closed gates,
/// houses …) blocks. If the fill cannot reach the edge of the square, the village is enclosed: enemies outside
/// cannot reach anybody inside and break through the nearest wall or gate instead. Trees, rocks, water and cliffs
/// are not taken into account (a ring closed only by a tree counts as open; the bandits then walk up to it).
/// </summary>
public sealed class Enclosure
{
    public long TownCentre { get; init; }
    public int Team { get; init; }
    public int X0 { get; init; }
    public int Z0 { get; init; }
    public int Size { get; init; }
    /// <summary>True when the fill did not reach the edge: the village is walled in.</summary>
    public bool Enclosed { get; init; }
    /// <summary>Cells reached by the fill (only kept when enclosed).</summary>
    public bool[] Inside { get; init; }

    /// <summary>True if (x, z) lies inside the walls (always false when not enclosed).</summary>
    public bool Contains(double x, double z)
    {
        if (!Enclosed || Inside == null) return false;
        int ix = (int)Math.Floor(x) - X0, iz = (int)Math.Floor(z) - Z0;
        if (ix < 0 || iz < 0 || ix >= Size || iz >= Size) return false;
        return Inside[iz * Size + ix];
    }

    /// <summary>Flood fill around a town centre over the given buildings (see the class summary).</summary>
    public static Enclosure Compute(Building townCentre, IEnumerable<Building> buildings, int radius = DefenseRules.EnclosureRadius)
    {
        var tf = townCentre.GetFootprint();
        int cx = (int)Math.Floor(tf.CenterX), cz = (int)Math.Floor(tf.CenterZ);
        int size = radius * 2 + 1, x0 = cx - radius, z0 = cz - radius;
        var blocked = new bool[size * size];
        foreach (var b in buildings ?? Array.Empty<Building>())
        {
            if (b == null || b.Id == townCentre.Id || b.Level != 0) continue;
            var def = BuildingDatabase.Get(b.Def);
            if (!DefenseRules.Blocks(def, friendly: false)) continue;
            var f = b.GetFootprint(def);
            if (f.X1 <= x0 || f.Z1 <= z0 || f.X0 >= x0 + size || f.Z0 >= z0 + size) continue;
            for (int z = Math.Max(f.Z0, z0); z < Math.Min(f.Z1, z0 + size); z++)
            for (int x = Math.Max(f.X0, x0); x < Math.Min(f.X1, x0 + size); x++)
                blocked[(z - z0) * size + (x - x0)] = true;
        }
        var inside = new bool[size * size];
        var queue = new Queue<int>();
        int start = (cz - z0) * size + (cx - x0);
        inside[start] = true;
        queue.Enqueue(start);
        bool open = false;
        while (queue.Count > 0)
        {
            int i = queue.Dequeue();
            int ix = i % size, iz = i / size;
            if (ix == 0 || iz == 0 || ix == size - 1 || iz == size - 1)
            {
                open = true;
                break;
            }
            foreach (int n in new[] { i - 1, i + 1, i - size, i + size })
            {
                if (inside[n] || blocked[n]) continue;
                inside[n] = true;
                queue.Enqueue(n);
            }
        }
        return new Enclosure
        {
            TownCentre = townCentre.Id, Team = VillageRules.TeamOf(townCentre), X0 = x0, Z0 = z0, Size = size,
            Enclosed = !open, Inside = open ? null : inside,
        };
    }
}
