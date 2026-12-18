using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.UI;

namespace Gnomeworks;

// 0.44 (agent F): the research window as tabs per age with a tree per tab. Tour step "research44".
public partial class Main
{
    /// <summary>
    /// Tour step "research44" (alone after workers, village): the town centre's research window shows one tab per age
    /// up to the next one (that one grey, later ages without a tab); the current tab is a tree: the age node, every
    /// tech of the page as a node, a line per prerequisite on the page, no nodes on top of each other; the nodes
    /// show erforscht / verfügbar / gesperrt. A real click on a node shows its details (costs, time, "Erforschen"),
    /// a real click there starts it: the node says "Läuft" with a progress bar; "Abbrechen" ends it again.
    /// Prints "[auto] research44: …".
    /// </summary>
    async Task TourResearch44(string dir)
    {
        var tech = _session?.Tech;
        var store = _session?.Village;
        const int team = VillageRules.DefaultTeam;
        if (tech == null || store == null || _authority == null || TechDatabase.Ages.Count < 2)
        {
            GD.Print("[auto] research44: setup ok=False (no research data or authority)");
            return;
        }
        var w = ResearchWindow.Ensure(_hud, _session);
        try
        {
            // 1) Tabs: the ages so far and the next (grey), later ages hidden.
            w.Open();
            await Frames(4);
            int now = TechRules.AgeIndex(tech.Of(team));
            var shownTabs = TechDatabase.Ages.Where(a => w.TabRect(a.Id).Size.X > 0).Select(a => a.Index).ToList();
            var want = TechDatabase.Ages.Where(a => a.Index <= now + 1).Select(a => a.Index).ToList();
            var next = TechDatabase.Ages.FirstOrDefault(a => a.Index == now + 1);
            bool grey = next == null || (w.TabGrey(next.Id) && TechDatabase.Ages.Where(a => a.Index <= now).All(a => !w.TabGrey(a.Id)));
            bool tabsOk = shownTabs.SequenceEqual(want) && grey;
            GD.Print($"[auto] research44: age {now}, tabs {string.Join(" | ", w.TabTexts)}, next grey {grey} ok={tabsOk}");

            Click(w.TabRect(TechDatabase.Ages[0].Id).GetCenter());
            await Frames(3);
            await Shot(dir, "research44_first_age");

            // 2) The current tab is a tree: the age node and every tech of the page, lines to the prerequisites, no overlaps.
            var age = TechDatabase.Ages.First(a => a.Index == now);
            Click(w.TabRect(age.Id).GetCenter());
            await Frames(3);
            var techs = ResearchTree.TechsOf(VillageRules.TownCenter, age);
            var nodes = w.NodeIds;
            bool allNodes = nodes.Contains(age.Id) && techs.All(t => nodes.Contains(t.Id));
            var ids = techs.Select(t => t.Id).ToHashSet();
            int wantLines = techs.Sum(t => Math.Max(1, t.Requires.Count(ids.Contains)));
            bool lines = w.TreeEdges.Count == wantLines && techs.All(t => t.Requires.Where(ids.Contains).All(r => w.TreeEdges.Contains(new ResearchTreeEdge(r, t.Id))));
            var rects = nodes.Select(w.NodeRect).ToList();
            bool apart = rects.All(r => r.Size.X > 0);
            for (int i = 0; i < rects.Count && apart; i++)
                for (int j = i + 1; j < rects.Count; j++)
                    if (rects[i].Intersects(rects[j])) apart = false;
            GD.Print($"[auto] research44: tree of {age.Id}: {nodes.Count} nodes, {w.TreeEdges.Count}/{wantLines} lines, all {allNodes}, apart {apart} ok={allNodes && lines && apart}");

            // 3) States on the nodes (erforscht / verfügbar / gesperrt), as the rules say.
            var t0 = tech.Of(team);
            bool states = true;
            var seen = new HashSet<TechStatus>();
            foreach (var t in techs)
            {
                var st = TechRules.StatusOf(t, t0, out _);
                seen.Add(st);
                string s = w.NodeState(t.Id);
                bool ok = st switch
                {
                    TechStatus.Done => s.Contains("Erforscht"),
                    TechStatus.Available => s == "Verfügbar",
                    TechStatus.Locked => s == "Gesperrt",
                    _ => s.Length > 0,
                };
                if (!ok)
                {
                    states = false;
                    GD.Print($"[auto] research44: node {t.Id} says \"{s}\" for {st}");
                }
            }
            GD.Print($"[auto] research44: node states {string.Join(",", seen)} ok={states}");

            // 4) A real click on an available node shows its details; a real click on "Erforschen" starts it.
            var pick = techs.FirstOrDefault(t => TechRules.StatusOf(t, t0, out _) == TechStatus.Available);
            if (pick == null)
            {
                GD.Print("[auto] research44: no researchable tech on the page ok=False");
                return;
            }
            foreach (var c in pick.Cost)
            {
                if (c.Item == VillageRules.Food) _authority.VillageDeposit(team, "item.apple", c.Amount / 4 + 2);
                else store.Add(team, c.Item, c.Amount);
            }
            await Frames(3);
            var nodeRect = w.NodeRect(pick.Id);
            Click(nodeRect.GetCenter());
            await Frames(3);
            var texts = w.CardTexts(pick.Id);
            bool details = w.Selected == pick.Id && texts.Any(x => x.StartsWith("Dauer:")) && w.ButtonText(pick.Id) == "Erforschen";
            GD.Print($"[auto] research44: click on node {pick.Id} → selected {w.Selected}, details {texts.Count} lines ok={details}");
            await Shot(dir, "research44_tree");
            Click(w.ButtonRect(pick.Id).GetCenter());
            bool started = await WaitFor(() => tech.Of(team).Queue.Any(j => j.Id == pick.Id), 3);
            await Frames(4);
            string running = w.NodeState(pick.Id);
            bool bar = w.NodeRect(pick.Id).Size.X > 0 && w.NodeHasProgress(pick.Id);
            await Shot(dir, "research44_running");
            GD.Print($"[auto] research44: \"Erforschen\" queued {started}, node \"{running}\", bar {bar} ok={started && (running == "Läuft" || running.StartsWith("Wartet")) && bar}");
            Click(w.ButtonRect(pick.Id).GetCenter()); // "Abbrechen"
            bool cancelled = await WaitFor(() => tech.Of(team).Queue.All(j => j.Id != pick.Id), 3);
            GD.Print($"[auto] research44: \"Abbrechen\" {w.ButtonText(pick.Id) != "Abbrechen" || cancelled} ok={cancelled}");
        }
        finally
        {
            w.Close();
        }
    }
}
