using System;
using System.Collections.Generic;

namespace Gnomeworks.Game;

// Building entrances (0.15): houses, workplaces, stores, the town centre, the school and the mine have their
// door at the model front (−Z at rotation 0, MineRules.Front). The cell(s) right in front of the middle of the
// front side stay free: no other building or wall may be placed onto them, and a building is not placed with
// its entrance against another building — so workers can always get in. The build preview shows the
// entrance cells with an arrow (World/EntranceMarker.cs). Godot-free; checked in GameAuthority.PlacementProblem.
// 0.39: units really use that side (Spots; the authority's helper is src/Net/GameAuthority.Entrances.cs), and the
// Schießstand, Kaserne, Stall, Kriegsakademie, Labor and the portal have one as well.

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
        if (def == null || def.Defense != null && !CastleRules.IsCastle(def) /* 0.45: knights come out of the Burg's gate */ || def.Role != null || def.StepHeight > 0 || def.PowerRange > 0) return false;
        return def.Population > 0 || def.DropOff || def.WorkerSlots > 0 || def.Trains != null || def.Inputs != null
            || def.Mine != null || def.Id == "building.school"
            || def.Id == ForestryRules.WoodcutterHut // 0.38: the Holzfällerhütte got a door (WoodcutterModels)
            || MilitaryRules.TrainsTroops(def) // 0.39: soldiers come out of Kaserne, Schießstand and Stall
            || def.Id == WarAcademyRules.WarAcademy || def.Id == Laboratory || def.Id == PortalRules.Portal; // 0.39: every building with a door (or gate) has its front kept free
    }

    const string Laboratory = "building.laboratory";

    // ---------------------------------------------------------------- 0.39: where units go in and come out

    /// <summary>
    /// 0.39: buildings whose units use the front side: everything with an entrance and the towers (ladder or door at the
    /// front). A tower's front is no placement rule (it may stand in a wall line); see GameAuthority.Entrances.cs.
    /// </summary>
    public static bool HasDoor(BuildingDef def) => HasEntrance(def) || DefenseRules.IsTower(def);

    /// <summary>Distance of the first row of spots from the front (the unit's radius and a little air), and between the rows.</summary>
    public const double SpotGap = UnitRules.Radius + 0.45, RowGap = 0.5;
    /// <summary>Distance between two spots of a row.</summary>
    public const double LaneGap = 0.7;

    /// <summary>
    /// The spots in front of the front side of a footprint turned by <paramref name="rotation"/>, the middle first.
    /// Wide (stores: many workers hand in at once) = the whole front side in two rows; else two lanes at the door.
    /// </summary>
    public static List<(double X, double Z)> Spots(Footprint f, int rotation, bool wide)
    {
        var (dx, dz) = MineRules.Front(rotation);
        double half = (dx != 0 ? f.W : f.D) * 0.5, width = dx != 0 ? f.D : f.W;
        int lanes = wide ? Math.Max(1, (int)Math.Floor((width - 0.6) / LaneGap)) : 1; // steps beside the middle, both sides together
        var spots = new List<(double, double)>();
        for (int row = 0; row < 2; row++)
        for (int k = 0; k <= lanes; k++)
        {
            double s = (k + 1) / 2 * LaneGap * (k % 2 == 0 ? 1 : -1);
            if (Math.Abs(s) > width * 0.5) continue;
            double o = half + SpotGap + row * RowGap;
            spots.Add((f.CenterX + dx * o - dz * s, f.CenterZ + dz * o + dx * s));
        }
        return spots;
    }

    /// <summary>
    /// The point lies in front of the front side: at most <paramref name="depth"/> m away from it and beside its middle by
    /// no more than <paramref name="side"/> m (default: the length of the side and a little more).
    /// </summary>
    public static bool InFront(Footprint f, int rotation, double x, double z, double depth, double side = double.NaN)
    {
        var (dx, dz) = MineRules.Front(rotation);
        double half = (dx != 0 ? f.W : f.D) * 0.5, width = dx != 0 ? f.D : f.W;
        double o = (x - f.CenterX) * dx + (z - f.CenterZ) * dz - half;
        double s = Math.Abs((x - f.CenterX) * dz - (z - f.CenterZ) * dx);
        return o >= -0.05 && o <= depth && s <= (double.IsNaN(side) ? width * 0.5 + 0.5 : side);
    }

    /// <summary>A spot of the crowd that shelters at a building: a fan in front of its entrance, spread by the unit's id.</summary>
    public static (double X, double Z) ShelterSpot(Footprint f, int rotation, long id)
    {
        var (dx, dz) = MineRules.Front(rotation);
        double half = (dx != 0 ? f.W : f.D) * 0.5;
        double a = ((id * 0.6180339887) % 1.0 - 0.5) * Math.PI * 0.8, r = 1.2 + id % 6 * 0.7;
        double o = half + 0.4 + r * Math.Cos(a), s = (half + r) * Math.Sin(a);
        return (f.CenterX + dx * o - dz * s, f.CenterZ + dz * o + dx * s);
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
