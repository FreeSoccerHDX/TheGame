using System;
using System.Collections.Generic;

namespace ModularSandbox.Game;

// 0.38 paths ("Wege und Ebenen", playtest): a drawn path line may be 1–4 cells wide, diagonal steps of the line are
// filled (no zig-zag of cells that only touch at a corner) and the look blends into the ground around it:
// - PathLines: the cells a drawn line covers (authority, build preview and tests use the same list).
// - PathLook: what the view draws around the real path cells: a soft edge into a free neighbour cell and, where two
//   path cells meet at a free cell's corner (a turn or a diagonal touch), a gravel chamfer across that corner. "Free"
//   = no other building stands on the cell; visual only (the speed bonus stays on the path cells).

/// <summary>0.38: cells of a drawn path line (width, diagonal fill).</summary>
public static class PathLines
{
    public const int MinWidth = 1, MaxWidth = 4;
    /// <summary>Most cells one drawn path line may cover (the authority places at most this many).</summary>
    public const int MaxCells = 240;

    public static int ClampWidth(int width) => Math.Clamp(width, MinWidth, MaxWidth);

    /// <summary>Offsets across the line of <paramref name="width"/> around a line cell (1: 0; 2: 0..1; 3: −1..1; 4: −1..2).</summary>
    public static (int Lo, int Hi) Span(int width)
    {
        width = ClampWidth(width);
        int lo = -(width - 1) / 2;
        return (lo, lo + width - 1);
    }

    /// <summary>
    /// The cells of a path line from (x0, z0) to (x1, z1) of <paramref name="width"/>: every cell of the drawn line
    /// (DefenseRules.LineCells) grown across the line to the width, plus the cell beside every diagonal step (grown as
    /// well), so the strip is continuous along its edges. In line order, without repeats, at most <see cref="MaxCells"/>.
    /// </summary>
    public static List<(int X, int Z)> Cells(int x0, int z0, int x1, int z1, int width)
    {
        var line = DefenseRules.LineCells(x0, z0, x1, z1);
        var (lo, hi) = Span(width);
        bool alongX = Math.Abs(x1 - x0) >= Math.Abs(z1 - z0); // the strip grows across the line, not along it
        var seen = new HashSet<(int, int)>();
        var list = new List<(int X, int Z)>();
        void Square(int cx, int cz)
        {
            for (int o = lo; o <= hi; o++)
            {
                var c = alongX ? (cx, cz + o) : (cx + o, cz);
                if (list.Count < MaxCells && seen.Add(c)) list.Add(c);
            }
        }
        for (int i = 0; i < line.Count; i++)
        {
            var (cx, cz) = line[i];
            if (i > 0)
            {
                var (px, pz) = line[i - 1];
                if (px != cx && pz != cz) Square(cx, pz); // the diagonal step: the cell beside it (the corner fill)
            }
            Square(cx, cz);
        }
        return list;
    }

    /// <summary>Corner fill cells of a line of width 1 (the cells beside its diagonal steps; tests, logs).</summary>
    public static List<(int X, int Z)> FillCells(int x0, int z0, int x1, int z1)
    {
        var line = DefenseRules.LineCells(x0, z0, x1, z1);
        var list = new List<(int X, int Z)>();
        for (int i = 1; i < line.Count; i++)
            if (line[i - 1].X != line[i].X && line[i - 1].Z != line[i].Z) list.Add((line[i].X, line[i - 1].Z));
        return list;
    }
}

/// <summary>0.38: the soft look around path cells (view; Godot-free so the core tests check it).</summary>
public static class PathLook
{
    /// <summary>Sides of a cell: 0 = −Z (north), 1 = +X (east), 2 = +Z (south), 3 = −X (west).</summary>
    public static readonly (int X, int Z)[] Sides = { (0, -1), (1, 0), (0, 1), (-1, 0) };
    /// <summary>Corners of a cell: 0 = (−X, −Z), 1 = (+X, −Z), 2 = (+X, +Z), 3 = (−X, +Z).</summary>
    public static readonly (int X, int Z)[] Corners = { (-1, -1), (1, -1), (1, 1), (-1, 1) };

    /// <summary>How far (m) the soft edge reaches into a free neighbour cell.</summary>
    public const float EdgeReach = 0.45f;

    /// <summary>
    /// Path cell (x, z) gets a soft edge towards side <paramref name="side"/>: the neighbour there is no path and free.
    /// </summary>
    public static bool Edge(Func<int, int, bool> isPath, Func<int, int, bool> isFree, int x, int z, int side)
    {
        var (dx, dz) = Sides[side & 3];
        return isPath(x, z) && !isPath(x + dx, z + dz) && isFree(x + dx, z + dz);
    }

    /// <summary>
    /// Free non-path cell (x, z) gets a gravel chamfer at corner <paramref name="corner"/>: both cells beside that corner
    /// (along X and along Z) are path cells: an inner turn, or two path cells touching only diagonally across it.
    /// </summary>
    public static bool Chamfer(Func<int, int, bool> isPath, Func<int, int, bool> isFree, int x, int z, int corner)
    {
        if (isPath(x, z) || !isFree(x, z)) return false;
        var (cx, cz) = Corners[corner & 3];
        return isPath(x + cx, z) && isPath(x, z + cz);
    }

    /// <summary>
    /// Outer corner of path cell (x, z) towards <paramref name="corner"/>: both sides there get a soft edge and the
    /// diagonal neighbour is free and no path: a rounded fade fills the corner between the two edges.
    /// </summary>
    public static bool OuterCorner(Func<int, int, bool> isPath, Func<int, int, bool> isFree, int x, int z, int corner)
    {
        var (cx, cz) = Corners[corner & 3];
        int sx = cx > 0 ? 1 : 3, sz = cz > 0 ? 2 : 0;
        return Edge(isPath, isFree, x, z, sx) && Edge(isPath, isFree, x, z, sz) && !isPath(x + cx, z + cz) && isFree(x + cx, z + cz);
    }
}
