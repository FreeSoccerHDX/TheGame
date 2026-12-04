using System;
using System.Collections.Generic;

namespace ModularSandbox.Game;

/// <summary>
/// Cellars (level −1): a cellar entrance ("building.cellar", a connector on level 0 with
/// connectsTo −1) digs a room one level below the ground. Its stairs go down along its front
/// direction to the room floor (stairs bottom − LevelRules.Height). The room is the footprint grown
/// by one cell on every side and by two more cells in front. Buildings on level −1 may only stand
/// inside cellar rooms; the room floor is a walking surface on level −1 whose edges are walls.
/// Godot-free (authority, build preview, walking, view).
/// </summary>
public static class CellarRules
{
    public const string TextRoomOverlap = "Zu nah an einem anderen Keller";

    /// <summary>True for a connector leading down (the cellar entrance).</summary>
    public static bool IsCellar(BuildingDef def) => LevelRules.IsConnector(def) && def.ConnectsTo is { } to && to < 0;

    /// <summary>The room cells of a cellar entrance with this footprint and rotation.</summary>
    public static Footprint Room(Footprint f, int rotation)
    {
        var (fx, fz) = LevelRules.Front(rotation);
        int x0 = f.X0 - 1, z0 = f.Z0 - 1, x1 = f.X1 + 1, z1 = f.Z1 + 1;
        if (fx < 0) x0 -= 2;
        if (fx > 0) x1 += 2;
        if (fz < 0) z0 -= 2;
        if (fz > 0) z1 += 2;
        return new Footprint(x0, z0, x1 - x0, z1 - z0);
    }

    public static Footprint Room(Building b, BuildingDef def) => Room(b.GetFootprint(def), b.Rotation);

    /// <summary>Every cellar entrance in the store with its definition.</summary>
    public static IEnumerable<(Building B, BuildingDef Def)> All(BuildingStore store)
    {
        if (store == null) yield break;
        foreach (var b in store.All)
        {
            var def = BuildingDatabase.Get(b.Def);
            if (IsCellar(def)) yield return (b, def);
        }
    }

    /// <summary>True if every cell of the footprint lies inside some cellar room.</summary>
    public static bool Covers(BuildingStore store, Footprint f)
    {
        foreach (var (cx, cz) in f.Cells())
        {
            bool inside = false;
            foreach (var (b, def) in All(store))
            {
                var r = Room(b, def);
                if (cx >= r.X0 && cx < r.X1 && cz >= r.Z0 && cz < r.Z1)
                {
                    inside = true;
                    break;
                }
            }
            if (!inside) return false;
        }
        return true;
    }

    /// <summary>Placement problem of a new cellar entrance (its room must not overlap another room), or null.</summary>
    public static string Problem(BuildingDef def, int x, int z, int rotation, BuildingStore store)
    {
        var room = Room(Footprint.Of(def, x, z, rotation), rotation);
        foreach (var (b, bdef) in All(store))
            if (Room(b, bdef).Overlaps(room)) return TextRoomOverlap;
        return null;
    }

    /// <summary>Floor height of a cellar room (the lower end of its stairs).</summary>
    public static float Floor(BuildingStore store, Building cellar, BuildingDef def, Func<double, double, float> groundAt) =>
        LevelRules.StairEnds(store, cellar, def, groundAt).Top;

    /// <summary>Floor height of the cellar room containing (x, z), or null.</summary>
    public static float? FloorAt(BuildingStore store, Func<double, double, float> groundAt, double x, double z)
    {
        foreach (var (b, def) in All(store))
            if (Room(b, def).Contains(x, z)) return Floor(store, b, def, groundAt);
        return null;
    }

    /// <summary>Adds the room floors at (x, z) as level −1 walking surfaces (used by LevelRules.StepTo).</summary>
    public static void AddFloors(BuildingStore store, Func<double, double, float> groundAt, double x, double z, List<LevelRules.Surface> candidates)
    {
        foreach (var (b, def) in All(store))
        {
            // Not under the stairs themselves (their slope is the surface there).
            var f = b.GetFootprint(def);
            if (x > f.X0 && x < f.X1 && z > f.Z0 && z < f.Z1) continue;
            if (Room(b, def).Contains(x, z)) candidates.Add(new LevelRules.Surface(def.ConnectsTo ?? -1, Floor(store, b, def, groundAt), true));
        }
    }

    /// <summary>True if (x, z) lies in a cellar room (walking there follows the level rules).</summary>
    public static bool InRoom(BuildingStore store, double x, double z)
    {
        foreach (var (b, def) in All(store))
            if (Room(b, def).Contains(x, z)) return true;
        return false;
    }

    public const string TextNotEmpty = "Der Keller ist nicht leer";

    /// <summary>Why this building cannot be removed (a cellar entrance with buildings on −1 in its room), or null.</summary>
    public static string RemoveProblem(BuildingStore store, Building building)
    {
        var def = BuildingDatabase.Get(building?.Def);
        if (store == null || !IsCellar(def)) return null;
        var room = Room(building, def);
        foreach (var b in store.All)
            if (b.Level < 0 && b.Id != building.Id && b.GetFootprint(BuildingDatabase.Get(b.Def)).Overlaps(room)) return TextNotEmpty;
        return null;
    }

    /// <summary>The cellar entrance whose room contains (x, z), or null.</summary>
    public static Building At(BuildingStore store, double x, double z)
    {
        foreach (var (b, def) in All(store))
            if (Room(b, def).Contains(x, z)) return b;
        return null;
    }
}
