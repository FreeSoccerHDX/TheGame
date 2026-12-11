using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using ModularSandbox.Core;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.UI;

namespace ModularSandbox;

// 0.30 clans (stage 49): every member controls everything like the leader. The multiplayer group "clan" (roles "clana"
// and "clanb" on their own dedicated server, tools/mp_test.ps1) and the tour step "clan" (scripted leader invites the
// local player; prompt, joining with travel, co-control, window, leave).
public partial class Main
{
    bool _clanDone;

    /// <summary>
    /// MP group "clan": Clara (clana) founds "Eichenbund" and places a chest with stone; she invites Bruno (clanb), who
    /// sees the prompt, accepts and travels to the clan. Bruno changes the clan's job priorities, starts research, takes
    /// stone out of Clara's chest and builds a chest: all accepted, and Clara sees it. Clara sees "[Eichenbund]" over
    /// Bruno. Clara kicks Bruno; then his attempts on the clan's chest are refused (non-member).
    /// </summary>
    async Task MpClan(string role, IPlayerDirectory dir)
    {
        bool a = role == "clana";
        const string ClanName = "Eichenbund";
        var notices = new List<string>();
        void OnEvent(GameEvent e)
        {
            if (e is not NoticeEvent n) return;
            notices.Add(n.Text);
            GD.Print($"[mp] clan notice: {n.Text}");
        }
        _session.Actions.EventReceived += OnEvent;
        try
        {
            await WaitFor(() => dir.Players.Count >= 2 || !InGame, 60);
            if (!InGame) return;
            var teams = _session.Teams;
            var village = _session.Village;
            var tech = _session.Tech;
            var p = _world.Player;
            var other = dir.Players.FirstOrDefault(pl => pl.NetId != dir.LocalNetId);
            string me = dir.Players.FirstOrDefault(pl => pl.NetId == dir.LocalNetId)?.PlayerId ?? GameSettings.Current.PlayerId;
            string cat = JobRules.Keys.First();
            var chestDef = BuildingDatabase.Get("building.chest");

            if (a)
            {
                _session.Actions.Send(new DiplomacyCommand("found", Name: ClanName));
                await WaitFor(() => !InGame || VillageRules.LocalTeam != VillageRules.DefaultTeam, 15);
                if (!InGame) return;
                int team = VillageRules.LocalTeam;
                // The leader's chest with stone in it.
                foreach (var c in chestDef.Cost) _session.Actions.Send(new DebugHeroItemsCommand(c.Item, c.Amount));
                _session.Actions.Send(new DebugHeroItemsCommand("item.stone", 6));
                await WaitFor(() => !InGame || (chestDef.Cost.All(c => _session.Inventory.Count(c.Item) >= c.Amount) && _session.Inventory.Count("item.stone") >= 6), 10);
                var chest = await MpPlace(chestDef);
                if (chest != null)
                {
                    int slot = Enumerable.Range(0, _session.Inventory.SlotCount).FirstOrDefault(i => _session.Inventory[i].Item == "item.stone");
                    _session.Actions.Send(new StorageTransferCommand(chest.Id, true, slot, -1, 0));
                    await WaitFor(() => !InGame || (_session.Buildings.Get(chest.Id)?.Storage?.Any(s => s.Item == "item.stone") ?? false), 6);
                }
                int prio0 = JobRules.Priority(village.JobsOf(team), JobRules.Parse(cat).Value);
                bool chestOk = chest != null && VillageRules.TeamOf(_session.Buildings.Get(chest.Id)) == team;
                GD.Print(Inv($"[mp] clan: founded team {team} '{teams.NameOf(team)}' leader={TeamRules.IsLeader(teams.Get(team), me)} chest #{chest?.Id ?? 0} with stone ok={team >= 2 && teams.NameOf(team) == ClanName && chestOk}"));

                // Invite Bruno (as from the player list).
                await WaitFor(() => !InGame || other != null, 5);
                if (other != null) _session.Actions.Send(new DiplomacyCommand("invite", Player: other.NetId));
                bool joined = await WaitFor(() => !InGame || teams.TeamOfPlayer(other?.PlayerId ?? "") == team, 40);
                if (!InGame) return;
                var remote = _world.Remotes?.Get(other?.NetId ?? 0);
                bool tag = await WaitFor(() => !InGame || remote?.ClanShown == ClanName, 10);
                GD.Print($"[mp] clan: member joined={joined} tag over the member='{remote?.ClanShown}' ok={joined && tag}");

                // What Bruno does shows up here.
                bool prio = await WaitFor(() => !InGame || JobRules.Priority(village.JobsOf(team), JobRules.Parse(cat).Value) != prio0, 40);
                bool research = await WaitFor(() => !InGame || tech.Of(team)?.Queue?.Count > 0 || tech.Of(team)?.Researched?.Count > 0, 30);
                bool taken = await WaitFor(() => !InGame || chest == null || !(_session.Buildings.Get(chest.Id)?.Storage?.Any(s => s.Item == "item.stone" && s.Count >= 6) ?? false), 30);
                bool built = await WaitFor(() => !InGame || _session.Buildings.All.Any(b => b.Def == chestDef.Id && b.Owner == other?.PlayerId && VillageRules.TeamOf(b) == team), 40);
                if (!InGame) return;
                GD.Print(Inv($"[mp] clan: leader sees the member's work: job priority {cat} {prio0}->{JobRules.Priority(village.JobsOf(team), JobRules.Parse(cat).Value)} research={research} chest emptied={taken} member's building={built} ok={prio && research && taken && built}"));

                // Kick: Bruno is no member any more.
                _session.Actions.Send(new DiplomacyCommand("kick", Target: other?.PlayerId));
                bool kicked = await WaitFor(() => !InGame || teams.TeamOfPlayer(other?.PlayerId ?? "") == VillageRules.DefaultTeam, 15);
                await Wait(8); // Bruno tries the clan's things now
                if (!InGame) return;
                bool chestStays = chest != null && _session.Buildings.Get(chest.Id) != null;
                GD.Print($"[mp] clan: kicked={kicked} members={teams.Get(team)?.Members.Count ?? 0} chest still there={chestStays} ok={kicked && chestStays}");
                var win = DiplomacyWindow.Find(_hud);
                win?.Open();
                await Frames(3);
                string text = win?.ShownText ?? "";
                win?.Close();
                GD.Print($"[mp] clan: window shows clan, rank and setting ok={text.Contains(ClanName) && text.Contains("Anführer") && text.Contains("[Mitglieder dürfen alles: an]")}");
            }
            else
            {
                // The invitation: prompt, accept with travel.
                bool invited = await WaitFor(() => !InGame || teams.Teams.Any(t => t.Invites.Contains(me)), 60);
                if (!InGame) return;
                var clan = teams.Teams.FirstOrDefault(t => t.Invites.Contains(me));
                await Frames(3);
                string prompt = ClanPrompt.Find(_hud)?.ShownText ?? "";
                GD.Print($"[mp] clan: invitation seen={invited} prompt='{prompt.Replace('\n', ' ')}' ok={invited && prompt.Contains($"Einladung in den Clan „{ClanName}“") && prompt.Contains("[Annehmen]")}");
                if (clan == null) return;
                _session.Actions.Send(new DiplomacyCommand("join", clan.Id, Travel: true));
                bool joined = await WaitFor(() => !InGame || VillageRules.LocalTeam == clan.Id, 15);
                await Wait(1);
                if (!InGame) return;
                int team = clan.Id;
                var tc = _session.Buildings.All.Where(b => b.Def == VillageRules.TownCenter && VillageRules.TeamOf(b) == team)
                    .OrderBy(b => b.GetFootprint().DistanceTo(p.WorldX, p.WorldZ)).FirstOrDefault();
                double near = tc?.GetFootprint().DistanceTo(p.WorldX, p.WorldZ) ?? 999;
                GD.Print(Inv($"[mp] clan: joined={joined} team {team} hero {near:0.0} m from the clan's town centre ok={joined && near < 15}"));

                // Job priorities of the clan (the founder's table).
                int prio0 = JobRules.Priority(village.JobsOf(team), JobRules.Parse(cat).Value);
                int want = prio0 == 0 ? 3 : 0;
                notices.Clear();
                _session.Actions.Send(new JobPriorityCommand(cat, want));
                bool prio = await WaitFor(() => !InGame || JobRules.Priority(village.JobsOf(team), JobRules.Parse(cat).Value) == want, 10);
                GD.Print(Inv($"[mp] clan: member changed job priority {cat} {prio0}->{JobRules.Priority(village.JobsOf(team), JobRules.Parse(cat).Value)} refused={notices.Contains(TeamRules.TextLeaderOnly) || notices.Contains(DiplomacyRules.TextNotYours)} ok={prio}"));

                // Research in the clan's town centre.
                var t0 = tech.Of(team);
                var def = TechDatabase.All.FirstOrDefault(d => d.WorkerLevel == 0 && TechRules.TechProblem(d, t0) == null && TechRules.BuildingOf(d.Id) == VillageRules.TownCenter) // 0.36: not the worker ladder
                          ?? TechDatabase.All.FirstOrDefault(d => d.WorkerLevel == 0 && TechRules.TechProblem(d, t0) == null);
                bool research = false;
                if (def != null)
                {
                    foreach (var c in TechRules.CostOf(def.Id)) _session.Actions.Send(new DebugGrantCommand(c.Item, c.Amount + 5));
                    await WaitFor(() => !InGame || TechRules.CostOf(def.Id).All(c => village.Count(team, c.Item) >= c.Amount), 10);
                    _session.Actions.Send(new ResearchCommand(def.Id));
                    research = await WaitFor(() => !InGame || tech.Of(team)?.Queue?.Any(j => j.Id == def.Id) == true || tech.Of(team)?.Has(def.Id) == true, 10);
                }
                GD.Print($"[mp] clan: member started research {def?.Id ?? "-"} ok={research}");

                // The leader's chest: walk there and take the stone.
                var chest = _session.Buildings.All.Where(b => b.Def == chestDef.Id && VillageRules.TeamOf(b) == team && b.Owner != me).OrderBy(b => b.Id).FirstOrDefault();
                bool took = false;
                if (chest != null)
                {
                    var center = StationRules.Center(chest, chestDef);
                    p.SetMoveTarget(center.X, center.Z + 1.6);
                    await WaitFor(() => !InGame || StationRules.Distance(chest, p.WorldX, p.WorldZ) < 2.5, 12);
                    p.ClearTarget();
                    await Wait(0.3);
                    int stone0 = _session.Inventory.Count("item.stone");
                    var from = _session.Buildings.Get(chest.Id)?.Storage?.FirstOrDefault(s => s.Item == "item.stone");
                    if (from != null) _session.Actions.Send(new StorageTransferCommand(chest.Id, false, from.Slot, -1, from.Count));
                    took = await WaitFor(() => !InGame || _session.Inventory.Count("item.stone") > stone0, 6);
                }
                GD.Print($"[mp] clan: member took from the leader's chest #{chest?.Id ?? 0} (owner {chest?.Owner}) stone={_session.Inventory.Count("item.stone")} ok={took}");

                // Build: a chest of the clan.
                foreach (var c in chestDef.Cost) _session.Actions.Send(new DebugHeroItemsCommand(c.Item, c.Amount));
                await WaitFor(() => !InGame || chestDef.Cost.All(c => _session.Inventory.Count(c.Item) >= c.Amount), 10);
                var mine = await MpPlace(chestDef);
                bool built = mine != null && VillageRules.TeamOf(_session.Buildings.Get(mine.Id)) == team;
                GD.Print($"[mp] clan: member built #{mine?.Id ?? 0} team={VillageRules.TeamOf(mine)} ok={built}");

                // Kicked: now a non-member; the clan's chest refuses him.
                bool kicked = await WaitFor(() => !InGame || VillageRules.LocalTeam == VillageRules.DefaultTeam, 40);
                if (!InGame) return;
                notices.Clear();
                if (chest != null)
                {
                    _session.Actions.Send(new DebugHeroItemsCommand("item.stone", 1));
                    await Wait(0.5);
                    int slot = Enumerable.Range(0, _session.Inventory.SlotCount).FirstOrDefault(i => _session.Inventory[i].Item == "item.stone");
                    _session.Actions.Send(new StorageTransferCommand(chest.Id, true, slot, -1, 0));
                }
                if (mine != null) _session.Actions.Send(new RemoveBuildingCommand(mine.Id));
                _session.Actions.Send(new JobPriorityCommand(cat, prio0));
                bool refused = await WaitFor(() => !InGame || notices.Count(n => n == DiplomacyRules.TextNotYours) >= (chest != null && mine != null ? 2 : 1), 8);
                await Wait(1);
                if (!InGame) return;
                bool clanPrioKept = JobRules.Priority(village.JobsOf(team), JobRules.Parse(cat).Value) == want;
                bool stillThere = mine == null || _session.Buildings.Get(mine.Id) != null;
                GD.Print($"[mp] clan: after the kick team={VillageRules.LocalTeam} refused={refused} building stays={stillThere} clan priorities untouched={clanPrioKept} ok={kicked && refused && stillThere && clanPrioKept}");
                await Wait(4); // Clara checks her window
            }
        }
        finally
        {
            _session.Actions.EventReceived -= OnEvent;
            _clanDone = true;
        }
    }

    /// <summary>
    /// Tour step "clan": a scripted leader (net id 78, far away) founds "Eichenbund" and invites the local player; the
    /// prompt shows (screenshot); the local player accepts with travel, lands at the clan's town centre, changes the
    /// clan's job priorities and takes water from the clan stock like the leader; the window shows clan, ranks and the
    /// setting (screenshot). The scripted leader switches "Mitglieder dürfen alles" off: managing is refused, using still
    /// works. The local player leaves the clan again (back to team 1, hero back home) and the scripted leader goes.
    /// </summary>
    async Task TourClan(string dir)
    {
        const int Bot = 78;
        var p = _world?.Player;
        if (p == null || _authority == null || _session?.Teams == null)
        {
            GD.Print("[auto] clan: setup ok=False");
            return;
        }
        var teams = _session.Teams;
        var village = _session.Village;
        var notices = new List<string>();
        void OnEvent(GameEvent e) { if (e is NoticeEvent n) notices.Add(n.Text); }
        _session.Actions.EventReceived += OnEvent;
        var win = DiplomacyWindow.Ensure(_hud, _session);
        var players0 = win.Players;
        double homeX = p.WorldX, homeZ = p.WorldZ;
        string me = GameSettings.Current.PlayerId;
        try
        {
            _authority.AddPlayer(Bot, null, p.WorldX - 160, p.WorldZ + 140);
            _authority.SetPlayerId(Bot, "tour-clan-bot");
            win.Players = () => new List<PlayerInfo>
            {
                new(NetConst.HostNetId, me, "Du", 0),
                new(Bot, "tour-clan-bot", "Clara", 4),
            };
            _authority.Handle(Bot, new DiplomacyCommand("found", Name: "Eichenbund"));
            int ct = _authority.TeamOf(Bot);
            _authority.Handle(Bot, new DiplomacyCommand("invite", Player: NetConst.HostNetId));
            await Frames(4);
            var prompt = ClanPrompt.Find(_hud);
            string shown = prompt?.ShownText ?? "";
            await Shot(dir, "clan_invite");
            GD.Print($"[auto] clan: invitation prompt '{shown.Replace('\n', ' ')}' ok={ct >= 2 && shown.Contains("Einladung in den Clan „Eichenbund“") && shown.Contains("[Annehmen]") && shown.Contains("[Ablehnen]")}");

            _session.Actions.Send(new DiplomacyCommand("join", ct, Travel: true));
            await Frames(6);
            await Wait(0.5);
            var tc = _session.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && VillageRules.TeamOf(b) == ct);
            double near = tc?.GetFootprint().DistanceTo(p.WorldX, p.WorldZ) ?? 999;
            bool joined = VillageRules.LocalTeam == ct;
            GD.Print(Inv($"[auto] clan: joined={joined} local team {VillageRules.LocalTeam}, hero {near:0.0} m from the clan's town centre, prompt gone={!(prompt?.ShownText ?? "").Contains("Einladung")} ok={joined && near < 15}"));

            // Like the leader: job priorities and the stock.
            string cat = JobRules.Keys.First();
            int prio0 = JobRules.Priority(village.JobsOf(ct), JobRules.Parse(cat).Value);
            int want = prio0 == 0 ? 3 : 0;
            _session.Actions.Send(new JobPriorityCommand(cat, want));
            if (tc != null) _session.Actions.Send(new VillageWithdrawCommand(tc.Id, "item.stone", 2));
            await Frames(3);
            bool prio = JobRules.Priority(village.JobsOf(ct), JobRules.Parse(cat).Value) == want;
            bool noRefusal = !notices.Contains(DiplomacyRules.TextNotYours) && !notices.Contains(TeamRules.TextLeaderOnly);
            GD.Print($"[auto] clan: member changed the clan's job priority {cat} {prio0}->{JobRules.Priority(village.JobsOf(ct), JobRules.Parse(cat).Value)} without refusal ok={prio && noRefusal}");

            win.Open();
            await Frames(4);
            string text = win.ShownText;
            await Shot(dir, "clan_window");
            bool winOk = text.Contains("Eichenbund") && text.Contains("Clara (Anführer)") && text.Contains("Du (Mitglied)") && text.Contains("[Zum Clan reisen]") && text.Contains("[Clan verlassen]");
            GD.Print($"[auto] clan: window shows clan and ranks ok={winOk}");

            // Ranks: the leader switches "Mitglieder dürfen alles" off.
            _authority.Handle(Bot, new DiplomacyCommand("setting", Name: "all-off"));
            notices.Clear();
            _session.Actions.Send(new JobPriorityCommand(cat, prio0));
            await Frames(3);
            bool limited = JobRules.Priority(village.JobsOf(ct), JobRules.Parse(cat).Value) == want && notices.Contains(TeamRules.TextLeaderOnly);
            string text2 = win.ShownText;
            _authority.Handle(Bot, new DiplomacyCommand("setting", Name: "all-on"));
            _session.Actions.Send(new JobPriorityCommand(cat, prio0));
            await Frames(3);
            bool equalAgain = JobRules.Priority(village.JobsOf(ct), JobRules.Parse(cat).Value) == prio0;
            GD.Print($"[auto] clan: setting off: member refused={limited}, text shown={text2.Contains("Nur der Anführer verwaltet")}; on again: member manages={equalAgain} ok={limited && equalAgain}");
            win.Close();

            // Leave: back to the Siedlergemeinschaft and home.
            _session.Actions.Send(new DiplomacyCommand("leave"));
            await Frames(3);
            bool left = VillageRules.LocalTeam == VillageRules.DefaultTeam;
            _world.TeleportPlayer(homeX, homeZ);
            _authority.UpdatePosition(NetConst.HostNetId, homeX, homeZ, false);
            await Frames(3);
            GD.Print($"[auto] clan: left the clan, local team {VillageRules.LocalTeam}, members left {teams.Get(ct)?.Members.Count ?? 0} ok={left && teams.Get(ct)?.Members.Count == 1}");
        }
        finally
        {
            _session.Actions.EventReceived -= OnEvent;
            win.Players = players0;
            if (VillageRules.LocalTeam != VillageRules.DefaultTeam) _session.Actions.Send(new DiplomacyCommand("leave"));
            _authority.RemovePlayer(Bot);
        }
    }
}
