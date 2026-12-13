using System;
using System.Collections.Generic;
using System.Linq;

namespace ModularSandbox.Game;

// 0.40 (agent L): piles lying close together become one, so a battlefield or a clearing does not leave thousands of them.
// Nothing ever despawns: every item is kept with its count (and wear). Only the authority merges; the mirrors get the usual
// pile events. Rules:
//  - piles of the same kinds of items within MergeRadius join (a dropped stack joins a pile that already holds all its items);
//  - where DenseCount or more piles lie within DenseRadius, the same items join from farther away (DenseMergeRadius) and
//    any items within MergeRadius;
//  - never across a cliff, through a wall or into another level: MayJoin (set by the authority) checks the ground between;
//  - bags with saplings join only where many lie: each may sprout where its tree stood;
//  - goods the workers carry home and things they leave lying (weapons, tools) stay apart (SameClass), so both stay useful.
public sealed partial class PileStore
{
    /// <summary>Piles of the same items within this distance (m) become one.</summary>
    public const double MergeRadius = 2.5;
    /// <summary>The same where many piles lie (<see cref="DenseCount"/> within <see cref="DenseRadius"/>).</summary>
    public const double DenseMergeRadius = 5.0, DenseRadius = 8.0;
    public const int DenseCount = 16;

    const double WideCell = 16;
    readonly Dictionary<(long, long), List<ItemPile>> _wide = new();

    static (long, long) WideOf(double x, double z) => ((long)Math.Floor(x / WideCell), (long)Math.Floor(z / WideCell));

    /// <summary>May a pile at the first point move to the second (walkable straight line, same level)? Null = merging farther than <see cref="JoinRadius"/> is off (mirrors, tests).</summary>
    public Func<double, double, double, double, bool> MayJoin { get; set; }

    /// <summary>Do workers treat the item like the others of a pile (true = they carry it into the store)? Null = all the same.</summary>
    public Func<string, bool> IsGoods { get; set; }

    /// <summary>Piles merged into another one since the start (tests, bench).</summary>
    public int MergedCount { get; private set; }

    /// <summary>Piles in the cells a circle touches (a superset, no order).</summary>
    IEnumerable<ItemPile> Around(double x, double z, double radius)
    {
        if (!double.IsFinite(x) || !double.IsFinite(z) || !(radius >= 0)) return Enumerable.Empty<ItemPile>();
        var (x0, z0) = WideOf(x - radius, z - radius);
        var (x1, z1) = WideOf(x + radius, z + radius);
        if ((double)(x1 - x0 + 1) * (z1 - z0 + 1) > _wide.Count) return _piles;
        return Cells(x0, z0, x1, z1);
    }

    IEnumerable<ItemPile> Cells(long x0, long z0, long x1, long z1)
    {
        for (long gz = z0; gz <= z1; gz++)
        for (long gx = x0; gx <= x1; gx++)
            if (_wide.TryGetValue((gx, gz), out var list))
                foreach (var p in list) yield return p;
    }

    static double Dist2(ItemPile p, double x, double z) => (p.X - x) * (p.X - x) + (p.Z - z) * (p.Z - z);

    static bool Holds(ItemPile pile, string item)
    {
        foreach (var e in pile.Items)
            if (e != null && e.Count > 0 && e.Item == item) return true;
        return false;
    }

    bool SameClass(ItemPile pile, IEnumerable<string> items)
    {
        if (IsGoods == null) return true;
        bool? goods = null;
        foreach (var item in pile.Items.Where(e => e != null && e.Count > 0).Select(e => e.Item).Concat(items))
        {
            bool g = IsGoods(item);
            if (goods != null && goods != g) return false;
            goods = g;
        }
        return true;
    }

    /// <summary>The pile that stacks with these items dropped at (x, z) join by the merge rules, or null.</summary>
    ItemPile FindMergeTarget(double x, double z, IReadOnlyList<ItemStack> stacks, ItemPile self = null)
    {
        if (MayJoin == null) return null;
        int around = 0;
        var near = new List<(double D2, ItemPile P)>();
        foreach (var p in Around(x, z, DenseRadius))
        {
            if (p == self) continue;
            double d2 = Dist2(p, x, z);
            if (d2 > DenseRadius * DenseRadius) continue;
            around++;
            if (d2 <= DenseMergeRadius * DenseMergeRadius) near.Add((d2, p));
        }
        if (near.Count == 0) return null;
        bool dense = around >= DenseCount;
        if (!dense)
            foreach (var s in stacks)
                if (ForestryRules.IsSapling(s.Item)) return null; // each bag may sprout where its tree stood (GameAuthority.Forestry.cs)
        near.Sort((a, b) => a.D2 != b.D2 ? a.D2.CompareTo(b.D2) : a.P.Id.CompareTo(b.P.Id));
        foreach (var (d2, p) in near)
        {
            bool close = d2 <= MergeRadius * MergeRadius;
            if (!close && !dense) break;
            bool same = true;
            foreach (var s in stacks)
                if (!Holds(p, s.Item)) same = false;
            if (!same && !(dense && close && SameClass(p, stacks.Select(s => s.Item)))) continue;
            if (MayJoin(x, z, p.X, p.Z)) return p;
        }
        return null;
    }

    /// <summary>A new pile right there without joining any other (tests: what an older save holds).</summary>
    public ItemPile PutApart(double x, double z, IEnumerable<ItemStack> stacks)
    {
        var pile = new ItemPile { Id = _nextId, X = x, Z = z };
        foreach (var s in stacks) AddTo(pile, s.Item, s.Count, s.Wear);
        return Upsert(pile);
    }

    readonly Queue<long> _mergeQueue = new();
    int _mergedAtStart = -1;
    long _addedAtStart = -1, _addedTotal;

    /// <summary>All piles were looked at, nothing was joined in that round and no pile came since: no need to look again at once.</summary>
    public bool MergeRoundDone => _mergeQueue.Count == 0 && _mergedAtStart == MergedCount && _addedAtStart == _addedTotal;

    /// <summary>
    /// Looks at up to <paramref name="budget"/> piles in turn (all of the world one after the other) and joins those that may by
    /// the merge rules: piles of older saves, or ones that came to lie close. The older pile (smaller id) stays.
    /// <paramref name="merged"/> gets each pair: the pile that is gone (its id) and the one that grew.
    /// </summary>
    public int MergeStep(int budget, Action<long, ItemPile> merged)
    {
        if (MayJoin == null || _piles.Count < 2) return 0;
        if (_mergeQueue.Count == 0)
        {
            (_mergedAtStart, _addedAtStart) = (MergedCount, _addedTotal);
            foreach (var p in _piles) _mergeQueue.Enqueue(p.Id);
        }
        int n = 0;
        while (budget-- > 0 && _mergeQueue.TryDequeue(out long id))
        {
            if (Get(id) is not { Items: { Count: > 0 } } pile) continue;
            var stacks = pile.Items.Where(e => e != null && e.Count > 0).Select(e => new ItemStack(e.Item, e.Count) { Wear = e.Wear }).ToList();
            if (FindMergeTarget(pile.X, pile.Z, stacks, pile) is not { } other) continue;
            var (keep, gone) = other.Id < pile.Id ? (other, pile) : (pile, other);
            foreach (var e in gone.Items)
                if (e != null && e.Count > 0) AddTo(keep, e.Item, e.Count, e.Wear);
            if (keep.SproutAt == 0) keep.SproutAt = gone.SproutAt;
            _piles.Remove(gone);
            Unindex(gone);
            _snapshot = null;
            RaiseRemoved(gone);
            RaiseChanged(keep);
            MergedCount++;
            n++;
            merged?.Invoke(gone.Id, keep);
        }
        return n;
    }
}
