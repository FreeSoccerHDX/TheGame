using System;
using System.Collections.Generic;
using System.Linq;

namespace Gnomeworks.Game;

/// <summary>
/// 0.34 cave minimap ("fog of discovery"): which cells of a cave's layout a player has seen. One bit per layout cell
/// (CaveLayout.Width × Depth, row by row). The authority reveals the cells the hero can see (within
/// <see cref="CaveMapRules.RevealRadius"/>, not through walls; the wall cells that block the view are revealed too) and
/// sends the bits to that player only (CaveMapEvent); they are saved per player and cave in entities/caves.json.
/// </summary>
public static class CaveMapRules
{
    /// <summary>How far the hero sees in a cave (layout cells; 2 m each by default).</summary>
    public const int RevealRadius = 5;
    /// <summary>How often the authority reveals (seconds).</summary>
    public const double ScanSeconds = 0.25;

    public static int Cells(CaveLayout lay) => lay == null ? 0 : lay.Width * lay.Depth;

    public static byte[] New(CaveLayout lay) => new byte[(Cells(lay) + 7) / 8];

    public static bool Has(byte[] bits, int index) =>
        bits != null && index >= 0 && (index >> 3) < bits.Length && (bits[index >> 3] & (1 << (index & 7))) != 0;

    /// <summary>Is the cell (cx, cz) of the layout explored?</summary>
    public static bool Explored(CaveLayout lay, byte[] bits, int cx, int cz) =>
        lay != null && cx >= 0 && cz >= 0 && cx < lay.Width && cz < lay.Depth && Has(bits, cz * lay.Width + cx);

    static bool Set(byte[] bits, int index)
    {
        if (bits == null || index < 0 || (index >> 3) >= bits.Length) return false;
        byte mask = (byte)(1 << (index & 7));
        if ((bits[index >> 3] & mask) != 0) return false;
        bits[index >> 3] |= mask;
        return true;
    }

    /// <summary>Explored cells.</summary>
    public static int Count(byte[] bits)
    {
        int n = 0;
        if (bits == null) return 0;
        foreach (var b in bits)
        {
            int v = b;
            while (v != 0)
            {
                v &= v - 1;
                n++;
            }
        }
        return n;
    }

    /// <summary>Explored floor cells (how much of the cave was seen).</summary>
    public static int FloorCount(CaveLayout lay, byte[] bits)
    {
        if (lay == null || bits == null) return 0;
        int n = 0;
        for (int i = 0; i < Cells(lay); i++)
            if (lay.Floor[i] && Has(bits, i)) n++;
        return n;
    }

    /// <summary>
    /// Reveals what the hero sees from layout cell (cx, cz): every cell within <paramref name="radius"/> whose straight
    /// line from the hero crosses only floor cells (the blocking wall cell itself is seen). Returns the newly revealed cells.
    /// A hero outside the layout (margin) or on a wall cell reveals nothing.
    /// </summary>
    public static int Reveal(CaveLayout lay, byte[] bits, int cx, int cz, int radius = RevealRadius)
    {
        if (lay == null || bits == null || bits.Length * 8 < Cells(lay) || !lay.IsFloor(cx, cz)) return 0;
        int added = 0;
        int r2 = radius * radius;
        for (int dz = -radius; dz <= radius; dz++)
        for (int dx = -radius; dx <= radius; dx++)
        {
            if (dx * dx + dz * dz > r2) continue;
            int tx = cx + dx, tz = cz + dz;
            if (tx < 0 || tz < 0 || tx >= lay.Width || tz >= lay.Depth) continue;
            int index = tz * lay.Width + tx;
            if (Has(bits, index) || !Visible(lay, cx, cz, tx, tz)) continue;
            if (Set(bits, index)) added++;
        }
        return added;
    }

    /// <summary>Straight line between two cell centres over floor cells only (the end cell may be a wall).</summary>
    public static bool Visible(CaveLayout lay, int x0, int z0, int x1, int z1)
    {
        int steps = Math.Max(Math.Abs(x1 - x0), Math.Abs(z1 - z0)) * 3;
        for (int i = 1; i < steps; i++)
        {
            double t = (double)i / steps;
            int x = (int)Math.Floor(x0 + 0.5 + (x1 - x0) * t), z = (int)Math.Floor(z0 + 0.5 + (z1 - z0) * t);
            if (x == x1 && z == z1) break;
            if (!lay.IsFloor(x, z)) return false;
        }
        return true;
    }

    public static string Encode(byte[] bits) => bits == null ? "" : Convert.ToBase64String(bits);

    /// <summary>Bits from <see cref="Encode"/> for a layout (wrong or broken text = nothing explored; other lengths are fitted).</summary>
    public static byte[] Decode(string text, CaveLayout lay)
    {
        var bits = New(lay);
        if (string.IsNullOrEmpty(text)) return bits;
        try
        {
            var raw = Convert.FromBase64String(text);
            Array.Copy(raw, bits, Math.Min(raw.Length, bits.Length));
        }
        catch (FormatException)
        {
        }
        return bits;
    }
}

/// <summary>One player's explored cells of one cave (entities/caves.json, "maps").</summary>
public sealed class CaveMapData
{
    public string Player { get; set; } = "";
    public int Cave { get; set; }
    /// <summary>Base64 of the bits (CaveMapRules.Encode).</summary>
    public string Cells { get; set; } = "";
}

/// <summary>The explored cells per player (stable player id) and cave (authority side; saved with the cave states).</summary>
public sealed class CaveMapStore
{
    readonly Dictionary<string, Dictionary<int, byte[]>> _maps = new(StringComparer.Ordinal);

    public int Count => _maps.Values.Sum(m => m.Count);

    /// <summary>The bits of a player's cave, or null if never entered.</summary>
    public byte[] Get(string player, int cave) =>
        _maps.TryGetValue(player ?? "", out var m) && m.TryGetValue(cave, out var b) ? b : null;

    /// <summary>0.49: anybody was in the cave (its state forgets that when the guardian returns).</summary>
    public bool AnyOf(int cave) => _maps.Values.Any(m => m.TryGetValue(cave, out var b) && CaveMapRules.Count(b) > 0);

    /// <summary>The bits of a player's cave (created empty for the layout on first use; fitted if the layout changed).</summary>
    public byte[] Of(string player, int cave, CaveLayout lay)
    {
        player ??= "";
        if (!_maps.TryGetValue(player, out var m)) _maps[player] = m = new Dictionary<int, byte[]>();
        int length = (CaveMapRules.Cells(lay) + 7) / 8;
        if (!m.TryGetValue(cave, out var b) || b.Length != length)
        {
            var fresh = CaveMapRules.New(lay);
            if (b != null) Array.Copy(b, fresh, Math.Min(b.Length, fresh.Length));
            m[cave] = b = fresh;
        }
        return b;
    }

    public void Clear() => _maps.Clear();

    public List<CaveMapData> ToData() => _maps
        .OrderBy(p => p.Key, StringComparer.Ordinal)
        .SelectMany(p => p.Value.OrderBy(c => c.Key).Where(c => CaveMapRules.Count(c.Value) > 0)
            .Select(c => new CaveMapData { Player = p.Key, Cave = c.Key, Cells = CaveMapRules.Encode(c.Value) }))
        .ToList();

    /// <summary>Loads saved maps (raw bytes; fitted to the layout on first use by <see cref="Of"/>).</summary>
    public void LoadData(IEnumerable<CaveMapData> data)
    {
        _maps.Clear();
        foreach (var d in data ?? Enumerable.Empty<CaveMapData>())
        {
            if (d == null || string.IsNullOrEmpty(d.Cells)) continue;
            byte[] raw;
            try
            {
                raw = Convert.FromBase64String(d.Cells);
            }
            catch (FormatException)
            {
                continue;
            }
            string player = d.Player ?? "";
            if (!_maps.TryGetValue(player, out var m)) _maps[player] = m = new Dictionary<int, byte[]>();
            m[d.Cave] = raw;
        }
    }
}
