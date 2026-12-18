using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.CoreTests;

/// <summary>
/// 0.44 (agent F): the research window shows one tree per age tab. The layout keeps nodes apart, puts every tech right of
/// what it needs and draws a line per prerequisite on the page; the tabs follow the build menu rule (up to the next age).
/// </summary>
public static class ResearchTree44Tests
{
    public static void Register(Action<string, Action> add)
    {
        add("0.44: research tree layout – columns follow the prerequisites, lines to every prerequisite on the page, no overlaps, cycles cut", Layout);
        add("0.44: research trees of every building and age (data) – no overlapping nodes, every line goes left to right, every node on the page", DataTrees);
        add("0.44: research tabs – every age up to the current one, the next one, later ages hidden (count from ages.json)", Tabs);
    }

    static void LoadData()
    {
        ItemDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "items.json")));
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        TechDatabase.LoadAgesFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "ages.json")));
        TechDatabase.LoadTechsFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "techs.json")));
    }

    static (string, IReadOnlyList<string>) N(string id, params string[] req) => (id, req);

    static bool Overlap(ResearchTreeNode a, ResearchTreeNode b) =>
        a.X < b.X + ResearchTree.NodeWidth && b.X < a.X + ResearchTree.NodeWidth && a.Y < b.Y + ResearchTree.NodeHeight && b.Y < a.Y + ResearchTree.NodeHeight;

    static void CheckLayout(ResearchTreeLayout l, string where)
    {
        for (int i = 0; i < l.Nodes.Count; i++)
            for (int j = i + 1; j < l.Nodes.Count; j++)
                Assert.False(Overlap(l.Nodes[i], l.Nodes[j]), $"{where}: {l.Nodes[i].Id} and {l.Nodes[j].Id} overlap");
        foreach (var e in l.Edges)
        {
            var from = l.Get(e.From);
            var to = l.Get(e.To);
            Assert.True(from != null && to != null, $"{where}: line {e.From} → {e.To} has both ends on the page");
            Assert.True(from.Column < to.Column && from.X + ResearchTree.NodeWidth < to.X, $"{where}: {e.To} stands right of {e.From}");
        }
        foreach (var n in l.Nodes)
            Assert.True(n.X >= 0 && n.Y >= 0 && n.X + ResearchTree.NodeWidth <= l.Width + 0.01f && n.Y + ResearchTree.NodeHeight <= l.Height + 0.01f,
                $"{where}: {n.Id} inside the page ({l.Width}×{l.Height})");
    }

    static void Layout()
    {
        var l = ResearchTree.Build("root", new[]
        {
            N("a"), N("b"), N("c", "a"), N("d", "a", "b"), N("e", "d", "outside"), N("f", "c", "e"),
        });
        CheckLayout(l, "sample");
        Assert.Equal(7, l.Nodes.Count, "root and six techs");
        Assert.Equal(0, l.Get("root").Column, "the age advance is the root on the left");
        Assert.Equal(1, l.Get("a").Column, "a tech without prerequisite hangs at the root");
        Assert.Equal(2, l.Get("d").Column, "d right of a and b");
        Assert.Equal(3, l.Get("e").Column, "e right of d (a prerequisite outside the page does not count)");
        Assert.Equal(4, l.Get("f").Column, "f right of the later of c and e");
        var edges = l.Edges.Select(e => $"{e.From}>{e.To}").ToHashSet();
        foreach (var want in new[] { "root>a", "root>b", "a>c", "a>d", "b>d", "d>e", "c>f", "e>f" })
            Assert.True(edges.Contains(want), $"line {want}");
        Assert.Equal(8, l.Edges.Count, "one line per prerequisite on the page plus the root lines");
        Assert.False(edges.Any(e => e.Contains("outside")), "no line to a tech of another page");

        var cycle = ResearchTree.Build(null, new[] { N("x", "y"), N("y", "x"), N("z") });
        Assert.Equal(3, cycle.Nodes.Count, "a cycle in the data still lays out every node");
        for (int i = 0; i < cycle.Nodes.Count; i++)
            for (int j = i + 1; j < cycle.Nodes.Count; j++)
                Assert.False(Overlap(cycle.Nodes[i], cycle.Nodes[j]), "cycle: no overlap");

        var empty = ResearchTree.Build(null, Array.Empty<(string, IReadOnlyList<string>)>());
        Assert.True(empty.Nodes.Count == 0 && empty.Width == 0 && empty.Height == 0, "an empty page has no size");
    }

    static void DataTrees()
    {
        LoadData();
        int pages = 0, lines = 0;
        foreach (var building in TechRules.ResearchBuildings())
            foreach (var age in TechDatabase.Ages)
            {
                var l = ResearchTree.ForAge(building, age);
                var techs = ResearchTree.TechsOf(building, age);
                if (techs.Count == 0 && building != VillageRules.TownCenter) continue;
                pages++;
                CheckLayout(l, $"{building} {age.Id}");
                foreach (var t in techs) Assert.True(l.Get(t.Id) != null, $"{t.Id} is a node of {building} {age.Id}");
                var ids = techs.Select(t => t.Id).ToHashSet();
                foreach (var t in techs)
                    foreach (var r in t.Requires.Where(ids.Contains))
                        Assert.True(l.Edges.Contains(new ResearchTreeEdge(r, t.Id)), $"line {r} → {t.Id}");
                if (building == VillageRules.TownCenter) Assert.True(l.Get(age.Id) != null, $"the town centre page of {age.Id} has the age node");
                lines += l.Edges.Count;
            }
        Assert.True(pages >= TechDatabase.Ages.Count, "every age has a town centre page at least");
        Assert.True(lines > 0, "the data has lines");
    }

    static void Tabs()
    {
        LoadData();
        int n = TechDatabase.Ages.Count;
        Assert.True(n >= 2, "ages.json has several ages");
        for (int current = 0; current < n; current++)
        {
            var tabs = ResearchTree.TabAges(VillageRules.TownCenter, current);
            Assert.Equal(Math.Min(n, current + 2), tabs.Count, $"town centre at age {current}: the ages so far and the next one");
            Assert.True(tabs.All(a => a.Index <= current + 1), $"age {current}: nothing after the next age");
        }
        foreach (var building in TechRules.ResearchBuildings())
        {
            var tabs = ResearchTree.TabAges(building, 0);
            Assert.True(tabs.Count >= 1, $"{building}: at least one tab");
            var used = TechRules.TechsOf(building).Select(t => Math.Max(0, TechDatabase.AgeIndex(t.Age))).Distinct().ToList();
            if (used.Count > 0 && used.Min() <= 1)
            {
                Assert.True(tabs.All(a => used.Contains(a.Index)), $"{building}: only ages with techs there");
                var later = used.Where(i => i > 1).ToList();
                Assert.True(tabs.All(a => !later.Contains(a.Index)), $"{building}: later ages hidden at the first age");
            }
        }
    }
}
