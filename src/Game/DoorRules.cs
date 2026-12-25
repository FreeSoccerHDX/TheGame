using System;
using System.Collections.Generic;
using System.Linq;

namespace Gnomeworks.Game;

/// <summary>
/// Doors stay usable (Godot-free; asked by GameAuthority.PlacementProblem and the build preview). The cells in front of a
/// door are free (EntranceRules.Cells) and lead somewhere: not into a pocket of fewer than <see cref="PocketCells"/> cells
/// between buildings, fences and walls (gates let people through). A tower picks its side itself: in a wall the one towards
/// its village, else the side the player chose if that is free, else the next free one; a wall drawn past it later turns
/// its door to another side. Only where no side is left the placement is refused.
/// </summary>
public static class DoorRules
{
    public const string TextTowerClosed = "Kein Platz für die Tür des Turms: alle Seiten sind zugebaut";

    /// <summary>A door in front of fewer connected free cells than this is shut in.</summary>
    public const int PocketCells = 24;
    /// <summary>Farthest a building can stand from a door whose pocket it closes (m).</summary>
    const double Reach = PocketCells / 2 + 1;
    /// <summary>The village around a tower: buildings within this distance (m) tell where the inside of its wall is.</summary>
    public const double HomeRadius = 60;

    /// <summary>Nobody walks through this building (not a path, field, stairs or gate).</summary>
    public static bool Blocks(BuildingDef def) =>
        def != null && !LevelRules.IsWalkable(def) && !DefenseRules.IsGate(def) && !WalkRules.Passes(WalkRules.TopOf(def), 0f);

    /// <summary>
    /// The cells around a spot that nobody can walk on. 0.51: its sets go back to the next check of the thread (Dispose): a wall
    /// line checks every cell, and each made 20–60 KB of garbage.
    /// </summary>
    sealed class Ground : IDisposable
    {
        [ThreadStatic] static Stack<HashSet<(int, int)>> _spare;
        [ThreadStatic] static Queue<(int X, int Z)> _next;
        static readonly (int X, int Z)[] Sides = { (1, 0), (-1, 0), (0, 1), (0, -1) };

        readonly HashSet<(int, int)> _closed = Rent();

        static HashSet<(int, int)> Rent() => _spare is { Count: > 0 } ? _spare.Pop() : new HashSet<(int, int)>();

        static void Return(HashSet<(int, int)> set)
        {
            set.Clear();
            (_spare ??= new()).Push(set);
        }

        public void Dispose() => Return(_closed);

        public Ground(IEnumerable<Building> near, BuildingDef replacedBy = null, Footprint? replacedAt = null)
        {
            foreach (var b in near)
            {
                var def = BuildingDatabase.Get(b.Def);
                if (b.Level != 0 || !Blocks(def)) continue;
                var f = b.GetFootprint(def);
                if (replacedAt is { } r && DefenseRules.Replaces(replacedBy, def) && f.Overlaps(r)) continue;
                Add(f);
            }
        }

        public void Add(Footprint f)
        {
            for (int z = f.Z0; z < f.Z1; z++)
            for (int x = f.X0; x < f.X1; x++) _closed.Add((x, z));
        }

        /// <summary>All cells in front of the door are free.</summary>
        public bool Free(List<(int X, int Z)> door)
        {
            foreach (var c in door)
                if (_closed.Contains(c)) return false;
            return true;
        }

        /// <summary>From the door one gets to at least <see cref="PocketCells"/> cells.</summary>
        public bool Open(List<(int X, int Z)> door)
        {
            var seen = Rent();
            var next = _next ??= new();
            next.Clear();
            foreach (var c in door)
                if (!_closed.Contains(c) && seen.Add(c)) next.Enqueue(c);
            while (next.Count > 0 && seen.Count < PocketCells)
            {
                var (x, z) = next.Dequeue();
                foreach (var (dx, dz) in Sides)
                    if (!_closed.Contains((x + dx, z + dz)) && seen.Add((x + dx, z + dz))) next.Enqueue((x + dx, z + dz));
            }
            bool open = seen.Count >= PocketCells;
            Return(seen);
            return open;
        }

        public bool Usable(Footprint f, int rotation)
        {
            var door = EntranceRules.Cells(f, rotation);
            return Free(door) && Open(door);
        }
    }

    static List<Building> Around(BuildingStore store, Footprint f) =>
        store.Near(f.CenterX, f.CenterZ, Reach + Math.Max(f.W, f.D));

    /// <summary>The turns of a tower that keep its footprint where it is: all four of a square one.</summary>
    static IEnumerable<int> Turns(Footprint f, int wanted)
    {
        wanted = ((wanted % 4) + 4) % 4;
        for (int k = 0; k < 4; k++)
            if (k % 2 == 0 || f.W == f.D) yield return (wanted + k) % 4;
    }

    /// <summary>
    /// The side a tower on footprint <paramref name="f"/> has its door on; -1 = none is usable.
    /// <paramref name="self"/>: the tower already stands there (its own cells do not count).
    /// </summary>
    public static int TowerSide(BuildingDef def, Footprint f, int wanted, int team, BuildingStore store, Func<double, double, float> groundAt = null, long self = 0)
    {
        if (store == null) return wanted;
        var near = Around(store, f);
        near.RemoveAll(b => b.Id == self);
        using var ground = new Ground(near, def, f);
        ground.Add(f);
        bool inWall = near.Any(b => b.Level == 0 && BuildingDatabase.Get(b.Def) is { Defense: not null } d && !DefenseRules.IsTower(d) && Touches(f, b.GetFootprint(d))
            && !(DefenseRules.Replaces(def, d) && b.GetFootprint(d).Overlaps(f)));
        var sides = Turns(f, wanted).Where(r => ground.Usable(f, r) && !(groundAt != null && EntranceRules.Cells(f, r).Any(c => !(groundAt(c.X + 0.5, c.Z + 0.5) > 0f)))).ToList();
        if (sides.Count == 0) return -1;
        if (!inWall && sides[0] == ((wanted % 4) + 4) % 4) return sides[0];
        if (Home(store, f, team) is not { } home) return sides[0];
        double hx = home.X - f.CenterX, hz = home.Z - f.CenterZ;
        int best = sides[0];
        double most = double.MinValue;
        foreach (int r in sides)
        {
            var (dx, dz) = MineRules.Front(r);
            double d = dx * hx + dz * hz;
            if (d > most + 1e-6) (best, most) = (r, d);
        }
        return best;
    }

    /// <summary>The middle of a team's village around a spot (its buildings with a door), else its nearest town centre; null = none.</summary>
    public static (double X, double Z)? Home(BuildingStore store, Footprint f, int team)
    {
        double x = 0, z = 0;
        int n = 0;
        foreach (var b in store.Near(f.CenterX, f.CenterZ, HomeRadius))
        {
            if (VillageRules.TeamOf(b) != team || BuildingDatabase.Get(b.Def) is not { } def || !EntranceRules.HasEntrance(def)) continue;
            var o = b.GetFootprint(def);
            if (o.DistanceTo(f.CenterX, f.CenterZ) > HomeRadius) continue;
            (x, z, n) = (x + o.CenterX, z + o.CenterZ, n + 1);
        }
        if (n > 0) return (x / n, z / n);
        return store.All.Where(b => b.Def == VillageRules.TownCenter && VillageRules.TeamOf(b) == team).Select(b => b.GetFootprint())
            .OrderBy(o => o.DistanceTo(f.CenterX, f.CenterZ)).Select(o => ((double, double)?)(o.CenterX, o.CenterZ)).FirstOrDefault();
    }

    static bool Touches(Footprint a, Footprint b) => a.X0 <= b.X1 && b.X0 <= a.X1 && a.Z0 <= b.Z1 && b.Z0 <= a.Z1;

    /// <summary>
    /// Why a new building would make a door unusable: its own (shut in; a tower: no free side), or one nearby that it
    /// shuts in or, for a tower, leaves without a free side. Null = fine. The cells right in front of other doors are
    /// EntranceRules.Problem.
    /// </summary>
    public static string Problem(BuildingDef def, Footprint f, int rotation, int level, BuildingStore store, Func<double, double, float> groundAt = null)
    {
        if (def == null || store == null || level != 0) return null;
        if (DefenseRules.IsTower(def) && TowerSide(def, f, rotation, 0, store, groundAt) < 0) return TextTowerClosed;
        if (!Blocks(def)) return null;
        bool entrance = EntranceRules.HasEntrance(def);
        var near = Around(store, f);
        Ground before = null, after = null;
        try
        {
            if (entrance)
            {
                after = With(near, def, f);
                if (!after.Open(EntranceRules.Cells(f, rotation))) return EntranceRules.TextEntranceBlocked;
            }
            return ShutIn(def, f, near, ref before, ref after);
        }
        finally
        {
            before?.Dispose();
            after?.Dispose();
        }
    }

    /// <summary>A door nearby that the new building shuts in.</summary>
    static string ShutIn(BuildingDef def, Footprint f, List<Building> near, ref Ground before, ref Ground after)
    {
        foreach (var b in near)
        {
            var bd = BuildingDatabase.Get(b.Def);
            if (b.Level != 0 || !EntranceRules.HasDoor(bd)) continue;
            var bf = b.GetFootprint(bd);
            if (bf.DistanceTo(f.CenterX, f.CenterZ) > Reach || (DefenseRules.Replaces(def, bd) && bf.Overlaps(f))) continue;
            after ??= With(near, def, f);
            bool tower = DefenseRules.IsTower(bd);
            if (Good(after, tower, bf, b.Rotation)) continue;
            before ??= new Ground(near);
            if (Good(before, tower, bf, b.Rotation)) return string.Format(EntranceRules.TextBlocksEntrance, bd.Name); // shut in before: not this one's fault
        }
        return null;
    }

    static bool Good(Ground g, bool tower, Footprint f, int rotation)
    {
        if (!tower) return g.Open(EntranceRules.Cells(f, rotation));
        foreach (int r in Turns(f, rotation))
            if (g.Usable(f, r)) return true;
        return false;
    }

    static Ground With(List<Building> near, BuildingDef def, Footprint f)
    {
        var g = new Ground(near, def, f);
        g.Add(f);
        return g;
    }
}
