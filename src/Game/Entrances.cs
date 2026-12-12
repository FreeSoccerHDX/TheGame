using System;
using System.Collections.Generic;

namespace ModularSandbox.Game;

// Building entrances (0.15): houses, workplaces, stores, the town centre, the school and the mine have their
// door at the model front (−Z at rotation 0, MineRules.Front). The cell(s) right in front of the middle of the
// front side stay free: no other building or wall may be placed onto them, and a building is not placed with
// its entrance against another building — so workers can always get in. The build preview shows the
// entrance cells with an arrow (World/EntranceMarker.cs). Godot-free; checked in GameAuthority.PlacementProblem.

/// <summary>Which buildings have an entrance, where it is and the placement rule that keeps it free.</summary>
public static class EntranceRules
{
    public const string TextBlocksEntrance = "Versperrt den Eingang: {0}";
    public const string TextEntranceBlocked = "Der Eingang wäre versperrt";

    /// <summary>
    /// True for buildings people walk into or work at (population, store, trainer, workplace, inputs, mine,
    /// school); walls, gates, towers, stairs, platforms, walk-over fields and pastures, poles have none.
    /// </summary>
    public static bool HasEntrance(BuildingDef def)
    {
        if (def == null || def.Defense != null || def.Role != null || def.StepHeight > 0 || def.PowerRange > 0) return false;
        return def.Population > 0 || def.DropOff || def.WorkerSlots > 0 || def.Trains != null || def.Inputs != null
            || def.Mine != null || def.Id == "building.school"
            || def.Id == ForestryRules.WoodcutterHut; // 0.38: the Holzfällerhütte got a door (WoodcutterModels)
    }

    /// <summary>
    /// The entrance cells (lower corners) of a footprint turned by <paramref name="rotation"/>: the row just
    /// outside the front side, one cell for an odd side length, the two middle cells for an even one.
    /// </summary>
    public static List<(int X, int Z)> Cells(Footprint f, int rotation)
    {
        var cells = new List<(int, int)>(2);
        var (dx, dz) = MineRules.Front(rotation);
        if (dz != 0)
        {
            int z = dz < 0 ? f.Z0 - 1 : f.Z1;
            foreach (int x in Middle(f.X0, f.W)) cells.Add((x, z));
        }
        else
        {
            int x = dx < 0 ? f.X0 - 1 : f.X1;
            foreach (int z in Middle(f.Z0, f.D)) cells.Add((x, z));
        }
        return cells;
    }

    /// <summary>The entrance cells of a placed building (empty without an entrance).</summary>
    public static List<(int X, int Z)> CellsOf(Building b, BuildingDef def) =>
        b != null && HasEntrance(def) ? Cells(b.GetFootprint(def), b.Rotation) : new List<(int, int)>();

    static IEnumerable<int> Middle(int start, int length)
    {
        if (length % 2 == 1) yield return start + length / 2;
        else
        {
            yield return start + length / 2 - 1;
            yield return start + length / 2;
        }
    }

    static bool Covers(Footprint f, (int X, int Z) cell) => cell.X >= f.X0 && cell.X < f.X1 && cell.Z >= f.Z0 && cell.Z < f.Z1;

    /// <summary>
    /// Placing <paramref name="def"/> on footprint <paramref name="f"/> (rotation, level) next to the placed
    /// building <paramref name="other"/>: covers the other's entrance, or the new entrance would lie under the
    /// other building. Null = fine. Buildings on other levels do not count.
    /// </summary>
    public static string Problem(BuildingDef def, Footprint f, int rotation, int level, Building other, BuildingDef otherDef)
    {
        if (def == null || other == null || otherDef == null || other.Level != level) return null;
        if (HasEntrance(otherDef))
        {
            var of = other.GetFootprint(otherDef);
            foreach (var c in Cells(of, other.Rotation))
                if (Covers(f, c)) return string.Format(TextBlocksEntrance, otherDef.Name);
        }
        if (HasEntrance(def))
        {
            var of = other.GetFootprint(otherDef);
            foreach (var c in Cells(f, rotation))
                if (Covers(of, c)) return TextEntranceBlocked;
        }
        return null;
    }
}
