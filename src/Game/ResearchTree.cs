using System;
using System.Collections.Generic;
using System.Linq;

namespace Gnomeworks.Game;

/// <summary>0.44: one node of a research tree (a tech or the age advance) with its place on the page.</summary>
public sealed class ResearchTreeNode
{
    public string Id { get; init; }
    /// <summary>Column (0 = left; a node stands right of every node it needs).</summary>
    public int Column { get; set; }
    /// <summary>Position in its column (0 = top).</summary>
    public int Row { get; set; }
    public float X { get; set; }
    public float Y { get; set; }
}

/// <summary>0.44: a line of the tree: <see cref="To"/> needs <see cref="From"/> (or hangs at the age node).</summary>
public readonly record struct ResearchTreeEdge(string From, string To);

/// <summary>0.44: the laid-out tree of one age tab (nodes in columns, lines to the prerequisites).</summary>
public sealed class ResearchTreeLayout
{
    public List<ResearchTreeNode> Nodes { get; } = new();
    public List<ResearchTreeEdge> Edges { get; } = new();
    public float Width { get; set; }
    public float Height { get; set; }
    public ResearchTreeNode Get(string id) => Nodes.FirstOrDefault(n => n.Id == id);
}

/// <summary>
/// 0.44: layout of the research window's trees. Every age tab shows the techs of one building and age as a tree: the
/// age advance (town centre) is the root on the left, a tech stands one column right of the latest tech of the same
/// page it needs; techs without a prerequisite on the page hang at the root (or start in column 0). Inside a column
/// the nodes are sorted by the rows of what they need (fewer crossing lines) and the columns are centred
/// vertically. No two nodes overlap; nothing here depends on the number of ages.
/// </summary>
public static class ResearchTree
{
    public const float NodeWidth = 220, NodeHeight = 70, GapX = 44, GapY = 14, Margin = 8;

    /// <summary>Lays out <paramref name="items"/> (id + prerequisite ids, in data order); <paramref name="root"/> = optional root id.</summary>
    public static ResearchTreeLayout Build(string root, IReadOnlyList<(string Id, IReadOnlyList<string> Requires)> items)
    {
        var layout = new ResearchTreeLayout();
        var ids = items.Select(i => i.Id).ToHashSet(StringComparer.Ordinal);
        var needs = items.ToDictionary(i => i.Id, i => (i.Requires ?? Array.Empty<string>()).Where(r => r != i.Id && ids.Contains(r)).Distinct().ToList(), StringComparer.Ordinal);
        int start = root != null ? 1 : 0;
        var depth = new Dictionary<string, int>(StringComparer.Ordinal);
        var busy = new HashSet<string>(StringComparer.Ordinal);
        int Depth(string id)
        {
            if (depth.TryGetValue(id, out int d)) return d;
            if (!busy.Add(id)) return start; // a cycle in the data: cut it
            d = start;
            foreach (var r in needs[id]) d = Math.Max(d, Depth(r) + 1);
            busy.Remove(id);
            return depth[id] = d;
        }
        var order = new Dictionary<string, int>(StringComparer.Ordinal);
        if (root != null)
        {
            layout.Nodes.Add(new ResearchTreeNode { Id = root, Column = 0 });
            order[root] = -1;
        }
        for (int i = 0; i < items.Count; i++)
        {
            if (order.ContainsKey(items[i].Id)) continue;
            order[items[i].Id] = i;
            layout.Nodes.Add(new ResearchTreeNode { Id = items[i].Id, Column = Depth(items[i].Id) });
        }
        foreach (var it in items)
        {
            var own = needs[it.Id];
            if (own.Count == 0 && root != null) layout.Edges.Add(new ResearchTreeEdge(root, it.Id));
            foreach (var r in own) layout.Edges.Add(new ResearchTreeEdge(r, it.Id));
        }
        // rows: column by column, sorted by the mean row of the nodes they need (barycentre)
        var rowOf = new Dictionary<string, int>(StringComparer.Ordinal);
        var columns = layout.Nodes.GroupBy(n => n.Column).OrderBy(g => g.Key).ToList();
        foreach (var col in columns)
        {
            var sorted = col.OrderBy(n =>
            {
                var from = layout.Edges.Where(e => e.To == n.Id && rowOf.ContainsKey(e.From)).Select(e => (double)rowOf[e.From]).ToList();
                return from.Count == 0 ? double.MaxValue / 2 + order[n.Id] : from.Average();
            }).ThenBy(n => order[n.Id]).ToList();
            for (int i = 0; i < sorted.Count; i++) rowOf[sorted[i].Id] = sorted[i].Row = i;
        }
        int tallest = columns.Count == 0 ? 0 : columns.Max(c => c.Count());
        int widest = columns.Count == 0 ? 0 : columns.Max(c => c.Key) + 1;
        foreach (var col in columns)
        {
            float shift = (tallest - col.Count()) * (NodeHeight + GapY) / 2f;
            foreach (var n in col)
            {
                n.X = Margin + n.Column * (NodeWidth + GapX);
                n.Y = Margin + shift + n.Row * (NodeHeight + GapY);
            }
        }
        layout.Width = widest == 0 ? 0 : Margin * 2 + widest * NodeWidth + (widest - 1) * GapX;
        layout.Height = tallest == 0 ? 0 : Margin * 2 + tallest * NodeHeight + (tallest - 1) * GapY;
        return layout;
    }

    /// <summary>The techs of one research building in one age (data order).</summary>
    public static List<TechDef> TechsOf(string building, AgeDef age) =>
        TechRules.TechsOf(building).Where(t => Math.Max(0, TechDatabase.AgeIndex(t.Age)) == age.Index).ToList();

    /// <summary>The tree of one age tab: the town centre has the age advance as root, the other buildings only techs.</summary>
    public static ResearchTreeLayout ForAge(string building, AgeDef age)
    {
        var techs = TechsOf(building, age);
        string root = building == VillageRules.TownCenter ? age.Id : null;
        return Build(root, techs.Select(t => (t.Id, (IReadOnlyList<string>)t.Requires)).ToList());
    }

    /// <summary>
    /// The age tabs of a research page (same rule as the build menu): every age up to the current one that has
    /// something here, then the next age (shown grey); later ages stay hidden. The town centre has every age.
    /// </summary>
    public static List<AgeDef> TabAges(string building, int currentAge)
    {
        bool town = building == VillageRules.TownCenter;
        var techs = TechRules.TechsOf(building);
        var used = TechDatabase.Ages.Where(a => town || techs.Any(t => Math.Max(0, TechDatabase.AgeIndex(t.Age)) == a.Index)).ToList();
        var list = used.Where(a => a.Index <= currentAge + 1).ToList();
        if (list.Count == 0 && used.Count > 0) list.Add(used[0]); // nothing yet: the first age with techs here (grey)
        return list.Count > 0 ? list : TechDatabase.Ages.Take(1).ToList();
    }
}
