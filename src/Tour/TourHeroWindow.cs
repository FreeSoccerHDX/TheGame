using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using ModularSandbox.Game;
using ModularSandbox.UI;

namespace ModularSandbox;

// 0.31 playtest feedback: the hero window (K) flickered and resized while the mouse moved over the values. Tour step
// "herowindow": the window has one size on every tab; moving the mouse over the value rows (pushed mouse motion) only
// highlights them (selection, explanation and size stay); a real click selects a value; on the skill tab a click on a
// skill shows its details in the fixed area below the trees, hovering another skill changes nothing. Prints
// "[auto] herowindow: … ok=…".
public partial class Main
{
    void MoveMouse(Vector2 position)
    {
        var p = UiScale.ToWindow(position);
        GetViewport().PushInput(new InputEventMouseMotion { Position = p, GlobalPosition = p });
    }

    async Task TourHeroWindow(string dir)
    {
        var w = CharacterWindow.Find(_hud);
        if (w == null || _session == null)
        {
            GD.Print("[auto] herowindow: setup ok=False (no character window)");
            return;
        }
        try
        {
            // 1) One size on every tab.
            w.Open();
            w.ShowTab(CharacterWindow.TabRunes);
            await Frames(4);
            var sizes = new List<Vector2> { w.PanelSize };
            foreach (int tab in new[] { CharacterWindow.TabEquipment, CharacterWindow.TabSkills, CharacterWindow.TabRunes })
            {
                Click(w.ButtonRect("Tab" + tab).GetCenter());
                await Frames(4);
                sizes.Add(w.PanelSize);
            }
            bool fixedTabs = w.Tab == CharacterWindow.TabRunes && sizes.All(s => s == sizes[0]);
            GD.Print($"[auto] herowindow: sizes per tab {string.Join(" ", sizes)} fixed={fixedTabs} ok={fixedTabs && sizes[0].X > 600}");

            // 2) Hover over every value row: highlight only (selection, explanation and size stay).
            w.Select(HeroStats.Damage);
            await Frames(3);
            string explain0 = w.ExplainText;
            var size0 = w.PanelSize;
            var rows = AttributeDatabase.For("hero").Select(d => d.Id).Concat(AttributeDatabase.For("worker").Select(d => d.Id)).ToList();
            bool steady = true;
            int hovered = 0;
            foreach (var id in rows)
            {
                var r = w.StatRowRect(id);
                if (r.Size.X <= 0) continue;
                MoveMouse(r.GetCenter());
                await Frames(2);
                hovered++;
                steady &= w.Selected == HeroStats.Damage && w.ExplainText == explain0 && w.PanelSize == size0;
            }
            var armorRect = w.StatRowRect(HeroStats.Armor);
            MoveMouse(armorRect.GetCenter());
            await Frames(2);
            await Shot(dir, "herowindow_hover");
            GD.Print($"[auto] herowindow: hovered {hovered} value rows, selection stays {w.Selected}, explanation and size unchanged {steady} ok={steady && hovered >= 5}");

            // 3) A real click selects a value: highlighted, its explanation in the fixed area, same size.
            Click(armorRect.GetCenter());
            await Frames(3);
            bool clicked = w.Selected == HeroStats.Armor && w.ExplainText != explain0 && w.PanelSize == size0;
            MoveMouse(w.StatRowRect(HeroStats.Damage).GetCenter());
            await Frames(2);
            clicked &= w.Selected == HeroStats.Armor;
            await Shot(dir, "herowindow_click");
            GD.Print($"[auto] herowindow: click selects {w.Selected}, hover elsewhere keeps it, size {w.PanelSize} ok={clicked}");

            // 4) Skill tab: click a skill = details below the trees; hovering another changes nothing.
            Click(w.ButtonRect("Tab" + CharacterWindow.TabSkills).GetCenter());
            await Frames(4);
            var nodes = SkillDatabase.Trees.SelectMany(t => t.Nodes).Select(n => n.Id).ToList();
            string first = nodes.FirstOrDefault(), second = nodes.Skip(1).FirstOrDefault();
            string detail0 = w.SkillDetailText;
            if (first != null) Click(w.NodeRect(first).GetCenter());
            await Frames(3);
            string detail1 = w.SkillDetailText;
            bool selected = first != null && w.SelectedNode == first && detail1 != detail0 && detail1.Contains("Status:");
            if (second != null) MoveMouse(w.NodeRect(second).GetCenter());
            await Frames(3);
            bool hoverKeeps = w.SelectedNode == first && w.SkillDetailText == detail1 && w.PanelSize == size0;
            await Shot(dir, "herowindow_skills");
            GD.Print($"[auto] herowindow: skill click {w.SelectedNode} details '{detail1.Replace('\n', '|')}', hover keeps it {hoverKeeps}, size {w.PanelSize} ok={selected && hoverKeeps}");
        }
        finally
        {
            w.Close();
        }
    }
}
