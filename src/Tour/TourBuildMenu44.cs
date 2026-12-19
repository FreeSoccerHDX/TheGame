using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.UI;

namespace Gnomeworks;

// 0.44 (agent E): the build menu reordered – one card per group with a drop-down of the variants, the next age greyed.
public partial class Main
{
    /// <summary>
    /// Tour step "buildmenu44": in the first age the "Dorf" tab shows the school greyed ("ab Dorf") and hides the laboratory
    /// (two ages ahead); "Verteidigung" shows one card for the walls, its arrow opens the drop-down with the variants, a click
    /// there builds the stone wall and the group card shows it from then on; a left click on the card builds it again, a right
    /// click opens the drop-down, a press elsewhere closes it; SelectCategory(n) chooses the n-th tab. Prints "[auto] buildmenu44: … ok=…".
    /// </summary>
    async Task TourBuildMenu44(string dir)
    {
        var menu = _hud?.Build;
        if (menu == null || _session?.Tech == null || _world?.Player == null)
        {
            GD.Print("[auto] buildmenu44: setup ok=False");
            return;
        }
        int team = VillageRules.LocalTeam;
        string age0 = _session.Tech.Team(team).Age;
        try
        {
            if (_hud.Inventory.IsOpen) _hud.Inventory.Toggle(_session.Inventory);
            _session.Tech.Team(team).Age = "age.settlement";
            _session.Tech.Raise(team);
            await Frames(2);

            // 1) Ages: the next one greyed, later ones hidden (the tour gates the "Dorf" tab like a real game).
            menu.Open();
            menu.ShowCategory(VillageRules.Category);
            await Frames(3);
            string school = "building.school", lab = "building.laboratory";
            string schoolLock = menu.CardLock(school);
            bool schoolGrey = menu.VisibleEntries.Contains(school) && schoolLock == BuildMenuGroups.NextAgeText(TechRules.AgeName("age.village"));
            bool labHidden = menu.CardHidden(lab) && !menu.VisibleCards.Contains(lab) && menu.AgeHintShown;
            bool placeRefused = menu.CheckPlacement(BuildingDatabase.Get(school), (int)_world.Player.WorldX + 4, (int)_world.Player.WorldZ, 0) is { } why && why.StartsWith("Benötigt");
            await Shot(dir, "buildmenu44_ages");
            GD.Print($"[auto] buildmenu44: ages: school '{schoolLock}' shown {schoolGrey}, laboratory hidden {labHidden}, placing refused {placeRefused} ok={schoolGrey && labHidden && placeRefused}");

            // 2) One card per group, the drop-down of its variants.
            const string fence = DefenseRules.WattleFence;
            _session.Tech.Team(team).Age = BuildingDatabase.Get(DefenseRules.StoneWall).Age; // all three wall variants
            _session.Tech.Raise(team);
            menu.ShowCategory("Verteidigung");
            await Frames(3);
            var variants = menu.GroupVariants(fence);
            int wallCards = menu.VisibleEntries.Count(id => variants.Contains(id));
            string front0 = menu.GroupFront(fence);
            string wall = variants.LastOrDefault(v => v != front0) ?? DefenseRules.StoneWall; // a variant behind the card (earlier steps may have chosen one)
            bool oneCard = variants.Count == 3 && wallCards == 1 && variants.All(menu.VisibleCards.Contains) && BuildMenu.GroupName(wall) == "Mauer" && menu.VisibleEntries.Contains(front0);
            var arrow = menu.GroupArrowRect(fence);
            Click(arrow.GetCenter());
            await Frames(3);
            bool opened = arrow.Size.X > 0 && menu.GroupOpen(fence) && menu.DropCards.OrderBy(x => x).SequenceEqual(variants.OrderBy(x => x));
            await Shot(dir, "buildmenu44_drop");
            var wallRect = menu.CardRect(wall); // the card in the open drop-down
            Click(wallRect.GetCenter());
            await Frames(3);
            bool chosen = menu.Selected?.Id == wall && !menu.GroupOpen(fence) && menu.GroupFront(fence) == wall && menu.VisibleEntries.Contains(wall) && !menu.VisibleEntries.Contains(front0);
            GD.Print($"[auto] buildmenu44: groups: walls {variants.Count} variants on {wallCards} card {oneCard}, arrow opens {opened}, {BuildingDatabase.Get(wall)?.Name} chosen in the drop-down and remembered {chosen} ok={oneCard && opened && chosen}");

            // 3) A left click on the group card builds the remembered variant, a right click opens, a press elsewhere closes.
            menu.SetMode(BuildMenu.Mode.None);
            await Frames(2);
            var card = menu.CardRect(wall);
            Click(card.GetCenter());
            await Frames(3);
            bool again = menu.Selected?.Id == wall && !menu.GroupOpen(wall);
            menu.SetMode(BuildMenu.Mode.None);
            await Frames(3); // the panel lays out again without the build line
            Click(menu.CardRect(wall).GetCenter(), MouseButton.Right);
            await Frames(3);
            bool rightOpens = menu.GroupOpen(wall) && menu.Current == BuildMenu.Mode.None;
            Click(menu.PanelRect.Position + new Vector2(30, 18)); // the title "Bauen"
            await Frames(3);
            bool closes = !menu.GroupOpen(wall);
            GD.Print($"[auto] buildmenu44: card builds the remembered variant {again}, right click opens {rightOpens}, a press elsewhere closes {closes} ok={again && rightOpens && closes}");

            // 4) Tabs by number (agent D's number keys).
            var tabs = menu.ShownCategories;
            bool byNumber = tabs.Count > 1 && menu.SelectCategory(1) && menu.Category == tabs[1] && menu.SelectCategory(0) && menu.Category == tabs[0] && !menu.SelectCategory(tabs.Count);
            GD.Print($"[auto] buildmenu44: SelectCategory over {tabs.Count} tabs {byNumber} ok={byNumber}");
        }
        catch (Exception e)
        {
            GD.PushError($"[auto] buildmenu44 failed: {e}");
            GD.Print("[auto] buildmenu44: exception ok=False");
        }
        finally
        {
            if (menu.IsOpen) menu.Close();
            _session.Tech.Team(team).Age = age0;
            _session.Tech.Raise(team);
        }
    }
}
