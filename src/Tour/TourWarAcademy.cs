using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;

namespace Gnomeworks;

// 0.37: the Kriegsakademie (src/Game/WarAcademy.cs): tour step "academy" and the multiplayer step MpWarAcademy
// (role "a", group "academy" in tools/mp_test.ps1).
public partial class Main
{
    /// <summary>
    /// Tour step "academy" (after workers, village): age Dorf; the build menu lists the Kriegsakademie in "Verteidigung";
    /// the hero places one through the build menu (paid from his bag) on free level ground, its model stands. A click
    /// opens its research page as a tree (rows Truppenarten … Held, one column per age, all military techs; screenshots
    /// at 1600×900 and 1280×720). A Kaserne beside it only trains: its window's "Forschung" opens the academy's page; a
    /// military tech sent to the Kaserne is refused. "Lederpanzer" (real click) is researched in the academy. An old
    /// save's job in the Kaserne moves to the academy with its progress. Prints "[auto] academy: … ok=…".
    /// </summary>
    async Task TourWarAcademy(string dir)
    {
        var p = _world?.Player;
        var tech = _session?.Tech;
        const int team = VillageRules.DefaultTeam;
        const string Leather = "tech.leather_armour", Fletching = "tech.fletching";
        var me = NetConst.HostNetId;
        var tc = _session?.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Construction == null && VillageRules.TeamOf(b) == team);
        var adef = BuildingDatabase.Get(WarAcademyRules.WarAcademy);
        if (p == null || _authority == null || tc == null || tech == null || adef == null)
        {
            GD.Print("[auto] academy: setup ok=False (no player, authority, town centre or Kriegsakademie)");
            return;
        }
        string age0 = tech.Team(team).Age;
        var had = tech.Team(team).Researched.ToList();
        var placed = new List<long>();
        var notices = new List<string>();
        void OnEvent(GameEvent e)
        {
            if (e is NoticeEvent n) notices.Add(n.Text);
        }
        _session.Actions.EventReceived += OnEvent;
        var window = GetWindow();
        var size0 = window.Size;
        try
        {
            // 0) Dorf age, Lederpanzer and Befiederte Pfeile not yet researched; the build menu card.
            _authority.Handle(me, new DebugTroopsCommand("age", "age.village"));
            if (TechRules.AgeIndex(tech.Of(team)) < TechDatabase.AgeIndex("age.village")) tech.Team(team).Age = "age.village";
            tech.Team(team).Researched.Remove(Leather);
            tech.Team(team).Researched.Remove(Fletching);
            tech.Team(team).Queue.RemoveAll(j => j.Id is Leather or Fletching);
            tech.Raise(team);
            bool inMenu = BuildMenu.CategoryOf(adef) == "Verteidigung" && _authority.BuildingLocked(team, adef) == null;
            foreach (var c in adef.Cost)
                if (_session.Inventory.Count(c.Item) < c.Amount) _session.Actions.Send(new DebugHeroItemsCommand(c.Item, c.Amount - _session.Inventory.Count(c.Item)));
            await Frames(3); // the placement check also wants the cost in the bag
            var bdef = BuildingDatabase.Get(MilitaryRules.Barracks);
            var tf = tc.GetFootprint();
            if (OpenGround(adef, tf.CenterX - 24, tf.CenterZ + 20, 8, 180, noUnits: true) is not { } g)
            {
                GD.Print("[auto] academy: free ground ok=False");
                return;
            }
            int gx = (int)Math.Floor(g.X), gz = (int)Math.Floor(g.Z);
            int ax = gx - 7, az = gz - 1, kx = gx + 1, kz = gz - 1; // academy (0.39: 6×6) and Kaserne (5×5) side by side
            bool cellsOk = _hud.Build.CheckPlacement(adef, ax, az, 0, true, 0) == null && _hud.Build.CheckPlacement(bdef, kx, kz, 0, true, 0) == null;
            _world.TeleportPlayer(gx + 0.5, gz + 5.5);
            _world.Rig.SnapToTarget();
            await Wait(0.6);
            int Wood() => _session.Inventory.Count("item.wood") + (_session.Village?.Count(team, "item.wood") ?? 0); // bag first or stockpile
            int wood0 = Wood();
            _hud.Build.Select(adef.Id);
            string problem = _hud.Build.PlaceAt(ax, az);
            _hud.Build.SetMode(BuildMenu.Mode.None);
            Building academy = null;
            await WaitFor(() => (academy = _session.Buildings.All.FirstOrDefault(b => b.Def == adef.Id && b.X == ax && b.Z == az)) != null, 5);
            if (academy != null) placed.Add(academy.Id);
            bool paid = Wood() <= wood0 - adef.Cost.Where(c => c.Item == "item.wood").Sum(c => c.Amount);
            await WaitFor(() => academy?.Construction == null, 5);
            var rig = _world.Rig;
            _world.TeleportPlayer(ax + 3, az - 4.5); // north of the academy: its front (door, swords, dummy) faces −Z
            rig.RotateTo(Mathf.Pi); // looking south at the front
            rig.ZoomTo(17f, 36f);
            rig.SnapToTarget();
            await WaitUntil(() => _world.Terrain.IsSettled, 15);
            await Wait(0.6);
            bool model = academy != null && _world.Buildings.NodeOf(academy.Id)?.GetNodeOrNull("Model") != null;
            await Shot(dir, "academy_model");
            GD.Print($"[auto] academy: build menu Verteidigung {inMenu}, cells free {cellsOk}, placed #{academy?.Id} ({problem ?? "ok"}), paid {paid}, model {model} ok={inMenu && cellsOk && academy != null && academy.Construction == null && paid && model}");
            if (academy == null) return;

            // 1) A click opens the research page as a tree: every military tech, the seven branches, no age tabs.
            var w = ResearchWindow.Ensure(_hud, _session);
            UseBuildingNow(academy);
            await Frames(6);
            var all = WarAcademyRules.Techs().Select(t => t.Id).OrderBy(x => x, StringComparer.Ordinal).ToList();
            var shown = w.ShownTechs.OrderBy(x => x, StringComparer.Ordinal).ToList();
            bool tree = w.IsOpen && w.Building == adef.Id && w.BuildingId == academy.Id && w.IsTree && all.SequenceEqual(shown)
                        && w.TreeRows.SequenceEqual(WarAcademyRules.UsedBranches()) && w.TreeRows.Count == 7;
            bool cards = w.ButtonText(Leather) == "Erforschen" && w.CardTexts("tech.crossbows").Any(t => t.Contains(TechRules.AgeName(TechDatabase.Get("tech.crossbows").Age)) || t.Contains("Langbögen"));
            await Shot(dir, "academy_tree");
            var screen = GetViewport().GetVisibleRect().Size;
            var pr = w.PanelRect;
            bool fits = pr.Position.X >= 0 && pr.End.X <= screen.X && pr.End.Y <= screen.Y;
            window.Size = new Vector2I(1280, 720);
            await Wait(0.5);
            screen = GetViewport().GetVisibleRect().Size;
            pr = w.PanelRect;
            bool fits720 = pr.Position.X >= 0 && pr.End.X <= screen.X && pr.End.Y <= screen.Y;
            await Shot(dir, "academy_tree_720p");
            window.Size = size0;
            await Wait(0.4);
            GD.Print($"[auto] academy: tree {tree} ({shown.Count}/{all.Count} techs, rows {string.Join(", ", w.TreeRows)}), cards {cards}, fits {fits} / 720p {fits720} ok={tree && cards && fits && fits720}");
            w.Close();
            await Frames(2);

            // 2) A Kaserne only trains: its "Forschung" opens the academy's page; a military tech sent to it is refused.
            var barracks = _session.Buildings.Add(new Building { Def = MilitaryRules.Barracks, X = kx, Z = kz, Team = team, Owner = GameSettings.Current.PlayerId });
            placed.Add(barracks.Id);
            await Frames(3);
            UseBuildingNow(barracks);
            await Wait(0.4);
            var troops = TroopWindow.Find(_hud);
            bool troopWindow = troops != null && troops.IsOpen && TroopWindow.OpenBuilding == barracks.Id && !TechRules.IsResearchBuilding(barracks.Def);
            if (troopWindow) Click(troops.ResearchRect.GetCenter());
            await Frames(5);
            bool viaButton = w.IsOpen && w.Building == adef.Id;
            w.Close();
            _authority.VillageDeposit(team, "item.wood", 200);
            _authority.VillageDeposit(team, "item.stone", 120);
            _authority.VillageDeposit(team, "item.bread", 120);
            await Frames(2);
            notices.Clear();
            _session.Actions.Send(new ResearchCommand(Leather, barracks.Id));
            await Frames(3);
            bool refused = !tech.Of(team).Queue.Any(j => j.Id == Leather) && notices.Any(n => n.Contains("nur im Gebäude „Kriegsakademie“"));
            GD.Print($"[auto] academy: Kaserne troop window {troopWindow}, its Forschung opens the academy {viaButton}, research in the Kaserne refused {refused} ({notices.LastOrDefault()}) ok={troopWindow && viaButton && refused}");

            // 3) "Lederpanzer" researched in the academy (real click in the tree, time skipped).
            UseBuildingNow(academy);
            await Frames(5);
            w.ShowEntry(Leather);
            await Frames(3);
            if (w.IsOpen) Click(w.ButtonRect(Leather).GetCenter());
            await Frames(5);
            var job = tech.Of(team).Queue.FirstOrDefault(j => j.Id == Leather);
            bool atAcademy = job != null && job.BuildingId == academy.Id;
            await Shot(dir, "academy_research");
            for (int i = 0; i < 4 && !tech.Of(team).Has(Leather); i++)
            {
                _authority.Handle(me, new DebugTroopsCommand("research", Value: 60));
                await Wait(0.3);
            }
            bool researched = await WaitFor(() => tech.Of(team).Has(Leather), 8);
            await Frames(4);
            bool doneCard = w.CardTexts(Leather).Any(t => t.Contains("Erforscht"));
            GD.Print($"[auto] academy: Lederpanzer queued in the academy {atAcademy}, researched {researched}, card {doneCard}, armour {_authority.Modifier(team, MilitaryRules.KeyArmour):0} ok={atAcademy && researched && doneCard}");
            w.Close();

        }
        catch (Exception e)
        {
            GD.Print($"[auto] academy: failed {e.Message} ok=False");
        }
        finally
        {
            _session.Actions.EventReceived -= OnEvent;
            window.Size = size0;
            TroopWindow.Find(_hud)?.Close();
            ResearchWindow.Find(_hud)?.Close();
            var t = tech.Team(team);
            t.Queue.RemoveAll(j => j.Id is Leather or Fletching);
            foreach (var id in new[] { Leather, Fletching })
                if (!had.Contains(id)) t.Researched.Remove(id);
            t.Age = age0;
            tech.Raise(team);
            foreach (long id in placed) _authority.Buildings.Remove(id);
        }
        GD.Print("[auto] academy: done");
    }

    /// <summary>
    /// 0.37 MP (role "a", group "academy"): the client places a Kriegsakademie through the build menu (server confirms,
    /// hero pays), puts up a Kaserne (debug), sends "Befiederte Pfeile" to the Kaserne (refused by the server with a German
    /// notice, logged as "[tech] … refused research"), then to the academy: queued there, finished (debug time), and the
    /// tech arrives in the client's mirror. Prints "[mp] academy: … ok=…".
    /// </summary>
    async Task MpWarAcademy()
    {
        const string Fletching = "tech.fletching";
        try
        {
            var p = _world.Player;
            int team = VillageRules.LocalTeam;
            var adef = BuildingDatabase.Get(WarAcademyRules.WarAcademy);
            var notices = new List<string>();
            void OnEvent(GameEvent e)
            {
                if (e is NoticeEvent n) notices.Add(n.Text);
            }
            _session.Actions.EventReceived += OnEvent;
            try
            {
                // The academy's own age and the one the tech needs: not left to an earlier step.
                var tech = TechDatabase.Get(Fletching);
                string age = TechDatabase.AgeIndex(tech.Age) > TechDatabase.AgeIndex("age.village") ? tech.Age : "age.village";
                _session.Actions.Send(new DebugTroopsCommand("age", age));
                foreach (string need in tech.Requires) _session.Actions.Send(new DebugTroopsCommand("unlock", need));
                foreach (var c in adef.Cost)
                    if (_session.Inventory.Count(c.Item) < c.Amount) _session.Actions.Send(new DebugHeroItemsCommand(c.Item, c.Amount - _session.Inventory.Count(c.Item)));
                await WaitFor(() => !InGame || adef.Cost.All(c => _session.Inventory.Count(c.Item) >= c.Amount) && TechRules.AgeIndex(_session.Tech.Of(team)) >= TechDatabase.AgeIndex(age), 8);
                if (!InGame) return;
                var before = _session.Buildings.All.Where(b => b.Def == adef.Id).Select(b => b.Id).ToHashSet();
                var academy = await MpPlace(adef); // null also when the cost came from the village stockpile, not the bag
                if (academy == null)
                    await WaitFor(() => !InGame || (academy = _session.Buildings.All.FirstOrDefault(b => b.Def == adef.Id && !before.Contains(b.Id) && VillageRules.TeamOf(b) == team)) != null, 5);
                if (academy == null)
                {
                    GD.Print("[mp] academy: placed via the build menu False ok=False");
                    return;
                }
                bool finished = await WaitFor(() => !InGame || _session.Buildings.Get(academy.Id)?.Construction == null, 8);
                int kx = academy.X, kz = academy.Z + 7;
                _session.Actions.Send(new DebugTroopsCommand("building", MilitaryRules.Barracks, kx, kz));
                Building barracks = null;
                await WaitFor(() => !InGame || (barracks = _session.Buildings.All.FirstOrDefault(b => b.Def == MilitaryRules.Barracks && b.X == kx && b.Z == kz)) != null, 8);
                foreach (var (item, n) in new[] { ("item.wood", 150), ("item.stone", 80) })
                    _session.Actions.Send(new DebugGrantCommand(item, n));
                foreach (var c in tech.Cost) _session.Actions.Send(new DebugGrantCommand(c.Item, c.Amount));
                await WaitFor(() => !InGame || tech.Cost.All(c => _session.Village.Count(team, c.Item) >= c.Amount), 8);
                if (!InGame || barracks == null)
                {
                    GD.Print("[mp] academy: Kaserne missing ok=False");
                    return;
                }
                bool had = _session.Tech.Of(team).Has(Fletching);
                int n0 = notices.Count;
                if (!had) _session.Actions.Send(new ResearchCommand(Fletching, barracks.Id));
                bool refused = had || await WaitFor(() => !InGame || notices.Skip(n0).Any(n => n.Contains("Kriegsakademie")), 8);
                bool notQueued = !_session.Tech.Of(team).Queue.Any(j => j.Id == Fletching && j.BuildingId == barracks.Id);
                if (!had) _session.Actions.Send(new ResearchCommand(Fletching, academy.Id));
                bool queued = had || await WaitFor(() => !InGame || _session.Tech.Of(team).Queue.Any(j => j.Id == Fletching && j.BuildingId == academy.Id), 8);
                for (int i = 0; i < 4 && !_session.Tech.Of(team).Has(Fletching); i++)
                {
                    _session.Actions.Send(new DebugTroopsCommand("research", Value: 60));
                    await Wait(0.6);
                }
                bool researched = await WaitFor(() => !InGame || _session.Tech.Of(team).Has(Fletching), 10);
                GD.Print($"[mp] academy: placed #{academy.Id} finished {finished}, Kaserne #{barracks.Id} refused {refused} not queued {notQueued}, queued at the academy {queued}, researched {researched} (age {_session.Tech.Of(team).Age}, last notice: {notices.LastOrDefault()}) ok={finished && refused && notQueued && queued && researched}");
            }
            finally
            {
                _session.Actions.EventReceived -= OnEvent;
            }
        }
        catch (Exception e)
        {
            GD.Print($"[mp] academy: failed {e.Message} ok=False");
        }
    }
}
