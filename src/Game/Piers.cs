using System;
using System.Collections.Generic;

namespace Gnomeworks.Game;

// 0.40 piers ("Steg", agent W), Godot-free: single wooden cells drawn as a line (like a path) from the shore over the
// water. A finished cell is simply ground at PierRules.Deck for everybody who walks (PierDecks: the authority's GroundAt
// and the view's TileBuilder.SurfaceHeight ask it), so heroes, workers and soldiers need no extra walking rules. Boats see
// a pier as an obstacle (GameAuthority.Boats.cs), passengers get on and off there as on any shore.

/// <summary>Numbers, texts and the placement rule of piers.</summary>
public static class PierRules
{
    public const string Pier = "building.pier";
    /// <summary>Way kind in data/buildings.json.</summary>
    public const string Kind = "pier";
    /// <summary>Height of the deck above the water (m): one easy step up from a beach.</summary>
    public const float Deck = 0.35f;
    /// <summary>Deepest water it stands in (m).</summary>
    public const float MaxDepth = 5f;
    /// <summary>Ground next to its first cell people can come from (m above the water; a little wading is fine).</summary>
    public const float LandLow = -0.3f, LandHigh = 0.8f;
    /// <summary>Ground a builder stands on next to a site (wading to the waist).</summary>
    public const float StandLow = -1.0f;
    public const int DefaultWidth = 2;

    public const string TextNoShore = "Ein Steg beginnt am Ufer oder an einem anderen Steg";
    public const string TextOnLand = "Hier ist Land – ein Steg führt übers Wasser";
    public const string TextTooDeep = "Hier ist das Wasser zu tief für einen Steg (höchstens 5 m)";
    public const string TextHelp = "Steg: am Ufer beginnen, Linksklick halten und eine Linie übers Wasser ziehen. R wechselt die Breite.\nHeld und Einheiten laufen darüber; Schiffe legen daran an.";

    public static bool IsPier(BuildingDef def) => def?.Way?.Kind == Kind;
    public static bool IsPier(string defId) => IsPier(BuildingDatabase.Get(defId));

    /// <summary>Why the ground under a pier cell does not fit (null = it does). Land next to it: <see cref="Connected"/>.</summary>
    public static string GroundProblem(Footprint f, Func<double, double, float> ground)
    {
        if (ground == null) return null;
        float h = ground(f.CenterX, f.CenterZ);
        return !float.IsFinite(h) ? BuildRules.TextNoRoom : h >= Deck ? TextOnLand : h < -MaxDepth ? TextTooDeep : null;
    }

    static readonly (int X, int Z)[] Sides = { (1, 0), (-1, 0), (0, 1), (0, -1) };

    /// <summary>
    /// The cells of a drawn line that are connected to the shore or to a pier standing there (also a planned one), from
    /// the shore outward. <paramref name="free"/>: the cell itself may be built.
    /// </summary>
    public static List<(int X, int Z)> Connected(IReadOnlyList<(int X, int Z)> cells, Func<int, int, bool> free,
        Func<int, int, bool> pierAt, Func<double, double, float> ground)
    {
        var open = new HashSet<(int X, int Z)>();
        foreach (var c in cells)
            if (free(c.X, c.Z)) open.Add(c);
        var order = new List<(int X, int Z)>();
        var queue = new Queue<(int X, int Z)>();
        foreach (var c in cells)
        {
            if (!open.Contains(c)) continue;
            foreach (var (dx, dz) in Sides)
            {
                int nx = c.X + dx, nz = c.Z + dz;
                if (pierAt?.Invoke(nx, nz) != true)
                {
                    float h = ground?.Invoke(nx + 0.5, nz + 0.5) ?? 0f;
                    if (h < LandLow || h > LandHigh) continue;
                }
                open.Remove(c);
                queue.Enqueue(c);
                break;
            }
        }
        while (queue.Count > 0)
        {
            var c = queue.Dequeue();
            order.Add(c);
            foreach (var (dx, dz) in Sides)
                if (open.Remove((c.X + dx, c.Z + dz))) queue.Enqueue((c.X + dx, c.Z + dz));
        }
        return order;
    }

    /// <summary>Lookup for <see cref="Connected"/>: a pier (finished or planned) stands on the cell.</summary>
    public static Func<int, int, bool> CellsIn(BuildingStore store)
    {
        var set = new HashSet<(int, int)>();
        if (store != null)
            foreach (var b in store.All)
                if (IsPier(b.Def))
                    foreach (var c in b.GetFootprint().Cells()) set.Add(c);
        return (x, z) => set.Contains((x, z));
    }
}

/// <summary>
/// The cells of all finished piers: the ground there is at least <see cref="PierRules.Deck"/>. Rebuilt on the main thread
/// when the store changed; the set itself is replaced, never changed, so background tile builders may read it.
/// </summary>
public sealed class PierDecks
{
    /// <summary>Decks of the world on screen (TileBuilder.SurfaceHeight; set by WorldView).</summary>
    public static volatile PierDecks Shown;

    volatile HashSet<(int, int)> _cells;
    BuildingStore _store;
    long _version = -1;

    public bool Any => _cells != null;
    public int Count => _cells?.Count ?? 0;
    /// <summary>The cells now (null = no pier); not to be changed.</summary>
    public IReadOnlyCollection<(int X, int Z)> Cells => _cells;
    /// <summary>Counts changes of the set of cells.</summary>
    public int Revision { get; private set; }

    public PierDecks Refresh(BuildingStore store)
    {
        if (ReferenceEquals(store, _store) && (store?.Version ?? -1) == _version) return this;
        _store = store;
        _version = store?.Version ?? -1;
        HashSet<(int, int)> cells = null;
        if (store != null)
            foreach (var b in store.All)
            {
                if (b.Construction != null || !PierRules.IsPier(b.Def)) continue;
                cells ??= new HashSet<(int, int)>();
                foreach (var c in b.GetFootprint().Cells()) cells.Add(c);
            }
        if (cells == null ? _cells != null : _cells == null || !cells.SetEquals(_cells)) Revision++;
        _cells = cells;
        return this;
    }

    public bool Has(double x, double z) => _cells is { } c && c.Contains(((int)Math.Floor(x), (int)Math.Floor(z)));

    /// <summary>Walking height at (x, z) over ground <paramref name="ground"/>.</summary>
    public float Raise(double x, double z, float ground) => ground < PierRules.Deck && _cells != null && Has(x, z) ? PierRules.Deck : ground;
}
