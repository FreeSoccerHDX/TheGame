using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;

namespace Gnomeworks;

// 0.33 open list (agent E): world events per clan (tour step "clanevents", MP scenario "clanevents" of the events group)
// and foresters on worker levels 0-1 fetching saplings from felling bags (tour step "foresterbags").
public partial class Main
{
    bool _clanEventsDone;

    /// <summary>
    /// Tour step "clanevents": a scripted second player (net id 81, far away) founds "Waldbund" and gets its own wolf chain:
    /// the question is its clan's (the local card stays quiet, the local answer is refused), the bot answers and pays from
    /// its clan's stockpile, the wolves come to its village and the hides go to its stockpile. Then the local player's own
    /// question opens the card as before (single player unchanged). Prints "[auto] clanevents: … ok=…".
    /// </summary>
    async Task TourClanEvents(string dir)
    {
        const int Bot = 81;
        var p = _world?.Player;
        var panel = _hud != null ? EventPanel.Find(_hud) : null;
        var store = _session?.WorldEvents;
        if (p == null || _authority == null || panel == null || store == null || _session.Teams == null)
        {
            GD.Print("[auto] clanevents: setup ok=False");
            return;
        }
        var actions = _session.Actions;
        var village = _session.Village;
        var notices = new List<string>();
        void OnEvent(GameEvent e) { if (e is NoticeEvent n) notices.Add(n.Text); }
        actions.EventReceived += OnEvent;
        var mode0 = _authority.EnemyMode;
        _authority.EnemyMode = EnemyMode.Normal;
        int home = VillageRules.LocalTeam;
        try
        {
            actions.Send(new DebugEventCommand(null, "reset"));
            _authority.AddPlayer(Bot, new Inventory(24), p.WorldX + 160, p.WorldZ + 160);
            _authority.SetPlayerId(Bot, "tour-clanevents-bot");
            _authority.Handle(Bot, new DiplomacyCommand("found", Name: "Waldbund"));
            int bt = _authority.TeamOf(Bot);
            var btc = _session.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && VillageRules.TeamOf(b) == bt);
            _authority.Handle(Bot, new DebugGrantCommand("item.wood", 40));
            int homeWood = village.Count(home, "item.wood"), homeHides = village.Count(home, "item.hide");
            int clanWood = village.Count(bt, "item.wood");
            await Frames(2);

            // 1) The clan's question: not on the local card; the local answer is refused.
            _authority.Handle(Bot, new DebugEventCommand("event.wolf_tracks"));
            await Wait(0.6);
            var q = store.OpenQuestionOf(bt);
            bool quiet = panel.ShownTitle != "Wolfsspuren" && store.OpenQuestionOf(home) == null;
            if (q != null) actions.Send(new EventChoiceCommand(q.Id, 1));
            await Frames(3);
            bool refused = q != null && q.Open && notices.Contains(EventRules.TextOtherClan);
            GD.Print($"[auto] clanevents: clan {bt} '{_session.Teams.NameOf(bt)}' town centre {(btc == null ? "-" : $"#{btc.Id}")} question #{q?.Id ?? 0} team {q?.Team ?? 0}, local card quiet {quiet}, local answer refused {refused} ok={bt >= 2 && btc != null && q != null && q.Team == bt && quiet && refused}");
            if (q == null || btc == null) return;

            // 2) A clan member answers: the clan pays, the wolves come to the clan's village, the hides go to its stockpile.
            bool answered = _authority.DecideEvent(Bot, q.Id, 0);
            actions.Send(new DebugEventCommand(null, "due"));
            bool attack = await WaitFor(() => store.LogOf(bt).Any(e => e.Chain == q.Chain && e.Event == "event.wolf_attack_small"), 5);
            var at = store.LogOf(bt).LastOrDefault(e => e.Event == "event.wolf_attack_small");
            var bf = btc.GetFootprint();
            // 0.42: the pack appears out of sight (SpawnSafety, 90 m from footprints) and then roams towards the village, so
            // count it at the marker (as the MP check does) and clear it there.
            int wolvesThere = at == null ? 0 : _session.Units.All.Count(u => CombatRules.IsHostile(u) && u.Kind == CombatRules.Wolf && Dist(u.X, u.Z, at.X, at.Z) < 25);
            bool cardQuiet = panel.ShownTitle != "Wolfsangriff!";
            if (at != null) _authority.ClearEnemies(at.X, at.Z, 40, CombatRules.Wolf);
            bool reward = await WaitFor(() => store.LogOf(bt).Any(e => e.Chain == q.Chain && e.Event == "event.wolf_reward"), 6);
            GD.Print($"[auto] clanevents: clan answered={answered} wood {clanWood}->{village.Count(bt, "item.wood")} (home {homeWood}->{village.Count(home, "item.wood")}), attack at the clan's village wolves={wolvesThere} marker {(at == null ? "-" : Inv($"{Dist(at.X, at.Z, bf.CenterX, bf.CenterZ):0} m"))} from its town centre, local card quiet {cardQuiet}, reward hides clan {village.Count(bt, "item.hide")} home {homeHides}->{village.Count(home, "item.hide")} "
                     // 0.37 fix: the home village's workers keep delivering wood meanwhile (r37d: 263->270); the clan's cost
                     // must not come from there, so the home stock may only grow.
                     + $"ok={answered && village.Count(bt, "item.wood") == clanWood - 20 && village.Count(home, "item.wood") >= homeWood && attack && wolvesThere == 2 && at != null && Dist(at.X, at.Z, bf.CenterX, bf.CenterZ) < 70 + SpawnSafety.MaxPush && cardQuiet && reward && village.Count(bt, "item.hide") >= 6 && village.Count(home, "item.hide") == homeHides}");

            // 3) The local village's own question: the card opens as always (single player unchanged).
            actions.Send(new DebugEventCommand("event.festival"));
            bool own = await WaitFor(() => panel.ShownTitle == "Erntefest", 5);
            var oq = store.OpenQuestionOf(home);
            await Shot(dir, "clanevents_own_card");
            bool wasOpen = panel.LogOpen; // an earlier step may have left the chronicle open
            if (!wasOpen) panel.ToggleLog();
            else panel.Expand(); // 0.49: a question waits folded on its line, also with the chronicle on
            await Wait(0.4);
            var log = panel.ShownLog;
            await Shot(dir, "clanevents_chronik");
            if (!wasOpen) panel.ToggleLog();
            bool ownLog = log.Any(l => l.Contains("Erntefest")) && !log.Any(l => l.Contains("Wolf") || l.Contains("Rudel"));
            if (oq != null) panel.PressChoice(1);
            bool decided = await WaitFor(() => oq != null && store.Get(oq.Id)?.Chosen == 1, 5);
            GD.Print($"[auto] clanevents: own question '{oq?.Title}' team {oq?.Team ?? 0} card {own}, chronik [{string.Join(" | ", log)}] (no clan events) {ownLog}, answered {decided} ok={own && oq != null && EventRules.TeamOf(oq.Team) == home && ownLog && decided}");
        }
        finally
        {
            actions.EventReceived -= OnEvent;
            actions.Send(new DebugEventCommand(null, "reset"));
            _authority.Handle(Bot, new DiplomacyCommand("leave"));
            _authority.RemovePlayer(Bot);
            _authority.EnemyMode = mode0;
            await Wait(0.3);
        }
    }

    /// <summary>
    /// Tour step "foresterbags": a forester on open ground with one worker held on level 1 ("Wiederholen"); a bag of a
    /// felled tree with sticks and 2 saplings lies 12 m away. The forester's worker fetches the saplings himself (no
    /// carriers on levels 0-1) and plants them; the sticks stay in the bag. Prints "[auto] foresterbags: … ok=…".
    /// </summary>
    async Task TourForesterBags(string dir)
    {
        var p = _world?.Player;
        var def = BuildingDatabase.Get(FoodRules.Forester);
        if (p == null || _authority == null || def == null)
        {
            GD.Print("[auto] foresterbags: setup ok=False");
            return;
        }
        var actions = _session.Actions;
        int team = VillageRules.LocalTeam;
        var changes = _session.Changes;
        long foresterId = 0, workerId = 0;
        var prio0 = new Dictionary<string, int>(JobRules.Keys.ToDictionary(k => k, k => _authority.JobPriority(team, JobRules.Parse(k).Value)));
        try
        {
            if (OpenGround(def, p.WorldX + 40, p.WorldZ + 30, 18, 200, noUnits: true) is not { } spot)
            {
                GD.Print("[auto] foresterbags: no open ground ok=False");
                return;
            }
            actions.Send(new DebugGrantCommand("item.wood", 200));
            actions.Send(new DebugGrantCommand("item.stone", 100));
            _world.TeleportPlayer(spot.X, spot.Z + 9); // placing needs the hero within reach
            await Wait(0.5);
            var notices = new List<string>();
            void OnNotice(GameEvent e) { if (e is NoticeEvent n) notices.Add(n.Text); }
            actions.EventReceived += OnNotice;
            var before = _session.Buildings.All.Select(b => b.Id).ToHashSet();
            actions.Send(new PlaceBuildingCommand(def.Id, (int)Math.Floor(spot.X), (int)Math.Floor(spot.Z), 0));
            await WaitFor(() => _session.Buildings.All.Any(b => b.Def == def.Id && !before.Contains(b.Id)), 3);
            actions.EventReceived -= OnNotice;
            var forester = _session.Buildings.All.FirstOrDefault(b => b.Def == def.Id && !before.Contains(b.Id));
            if (forester == null)
            {
                GD.Print($"[auto] foresterbags: forester not placed ({string.Join(" | ", notices)}) ok=False");
                return;
            }
            foresterId = forester.Id;
            if (forester.Construction != null) _authority.AddBuildWork(forester.Id, 1000);
            await Frames(3);
            _authority.SetJobPriorities(team, JobRules.OffPriorities); // nobody else hauls
            var f = forester.GetFootprint();
            var (acx, acz) = ForestryRules.AreaCentre(forester);
            var bag = _authority.Piles.Drop(acx + 12, acz + 2, new[] { new ItemStack("item.sticks", 4), new ItemStack(ForestryRules.SaplingConifer, 2) });
            if (bag != null) _authority.Sink?.Broadcast(new PileUpsertEvent(bag.Clone(), 0));
            workerId = _authority.SpawnWorker(team, f.CenterX, f.Z0 - 1.5);
            _authority.SetWorkerMind(NetConst.HostNetId, new List<long> { workerId }, 1); // "Wiederholen": no job board
            actions.Send(new UnitOrderCommand(new List<long> { workerId }, UnitOrder.Build, f.CenterX, f.CenterZ, null, forester.Id));
            int fetched = 0;
            void OnFetched(long b, long pile, int n) { if (b == forester.Id) fetched += n; }
            _authority.SaplingsFetched += OnFetched;
            var plantsBefore = changes.Find((id, s0) => s0.Plant != null).Select(kv => kv.Key).ToHashSet();
            List<TreePlant> Planted() => changes.Find((id, s) => s.Plant != null && !plantsBefore.Contains(id) && Dist(s.Plant.X, s.Plant.Z, acx, acz) <= FoodRules.ForestRange + 0.5)
                .Select(kv => kv.Value.Plant).ToList();
            _world.TeleportPlayer(acx + 6, acz + FoodRules.ForestRange + 6);
            _world.Rig.ZoomTo(40f, 55f);
            _world.Rig.SnapToTarget();
            await Wait(1.0);
            await Shot(dir, "foresterbags_bag");
            await WaitUntil(() => Planted().Count >= 2, 120);
            _authority.SaplingsFetched -= OnFetched;
            var left = _session.Piles?.Get(bag?.Id ?? 0);
            var planted = Planted();
            var u = _session.Units.Get(workerId);
            await Wait(1.0);
            await Shot(dir, "foresterbags_planted");
            bool sticksStay = left != null && left.Items.Count == 1 && left.Items[0].Item == "item.sticks";
            GD.Print($"[auto] foresterbags: worker level {(u == null ? -1 : _authority.WorkerLevel(u))} at the forester {u?.Order == UnitOrder.Work && u?.Target == forester.Id}, fetched {fetched} saplings from the bag, planted {planted.Count} conifers={planted.All(pl => pl.Conifer)}, sticks stay in the bag {sticksStay} ({_authority.FoodStatus(forester)}) ok={u != null && _authority.WorkerLevel(u) == 1 && fetched == 2 && planted.Count >= 2 && sticksStay}");
        }
        finally
        {
            _authority.SetJobPriorities(team, prio0);
            if (workerId != 0) _authority.RemoveUnit(workerId);
            if (foresterId != 0) actions.Send(new RemoveBuildingCommand(foresterId));
            await Wait(0.3);
        }
    }

    /// <summary>
    /// MP scenario "clanevents" (roles eva and evb, a dedicated server): both found a clan and fire the wolf chain for it.
    /// Each sees only the own question on the card, tries to answer the other clan's (refused), answers the own one (the
    /// own clan pays), sees the attack at the own village and the reward in the own stockpile. Prints "[mp] clanevents: …".
    /// </summary>
    async Task MpClanEvents(string role, IPlayerDirectory dir)
    {
        bool a = role == "eva";
        var notices = new List<string>();
        void OnEvent(GameEvent e) { if (e is NoticeEvent n) notices.Add(n.Text); }
        _session.Actions.EventReceived += OnEvent;
        try
        {
            if (!await MpMeet49("clanevents", dir)) return; // 0.49
            var store = _session.WorldEvents;
            var village = _session.Village;
            var act = _session.Actions;
            act.Send(new DiplomacyCommand("found", Name: a ? "Waldbund" : "Seebund"));
            await WaitFor(() => !InGame || VillageRules.LocalTeam != VillageRules.DefaultTeam, 15);
            await WaitFor(() => !InGame || _session.Teams.Teams.Count >= 2, 30);
            if (!InGame) return;
            int mine = VillageRules.LocalTeam;
            int other = _session.Teams.Teams.Select(t => t.Id).FirstOrDefault(t => t != mine);
            act.Send(new DebugGrantCommand("item.wood", 40));
            await WaitFor(() => !InGame || village.Count(mine, "item.wood") >= 40, 15);
            int wood0 = village.Count(mine, "item.wood"), otherWood0 = village.Count(other, "item.wood");
            await Wait(1.0);
            act.Send(new DebugEventCommand("event.wolf_tracks"));
            bool own = await WaitFor(() => !InGame || store.OpenQuestionOf(mine)?.Event == "event.wolf_tracks", 10);
            bool otherSeen = await WaitFor(() => !InGame || store.LogOf(other).Any(e => e.Event == "event.wolf_tracks"), 10);
            if (!InGame) return;
            var q = store.OpenQuestionOf(mine);
            var oq = store.LogOf(other).FirstOrDefault(e => e.Event == "event.wolf_tracks");
            bool card = await WaitFor(() => !InGame || EventPanel.Find(_hud)?.ShownTitle == "Wolfsspuren", 3);
            GD.Print($"[mp] clanevents: team {mine} '{_session.Teams.NameOf(mine)}' own question #{q?.Id ?? 0} team {q?.Team ?? 0} card={card}, other clan's #{oq?.Id ?? 0} team {oq?.Team ?? 0} not on the card ok={own && q != null && q.Team == mine && card && otherSeen && oq != null && oq.Team == other && store.OpenQuestionOf(mine)?.Id == q.Id}");
            if (q == null) return;

            // The other clan's question: my answer is refused (it stays open or is the other clan's own decision).
            if (oq != null)
            {
                act.Send(new EventChoiceCommand(oq.Id, 1));
                bool notice = await WaitFor(() => !InGame || notices.Contains(EventRules.TextOtherClan), 6);
                var o2 = store.Get(oq.Id);
                GD.Print($"[mp] clanevents: answer to the other clan's #{oq.Id} refused notice={notice} chosen={o2?.Chosen} by=#{o2?.ChosenBy} self #{act.LocalNetId} ok={notice && o2 != null && o2.ChosenBy != act.LocalNetId}");
            }
            await Wait(1.0);
            bool pressed = EventPanel.Find(_hud)?.PressChoice(0) == true;
            if (!pressed) act.Send(new EventChoiceCommand(q.Id, 0));
            bool decided = await WaitFor(() => !InGame || store.Get(q.Id)?.Chosen == 0, 8);
            await WaitFor(() => !InGame || village.Count(mine, "item.wood") == wood0 - 20, 5);
            if (!InGame) return;
            var d = store.Get(q.Id);
            GD.Print($"[mp] clanevents: answered #{q.Id} by #{d?.ChosenBy} self #{act.LocalNetId} pressed={pressed} wood {wood0}->{village.Count(mine, "item.wood")} ok={decided && d?.ChosenBy == act.LocalNetId && village.Count(mine, "item.wood") == wood0 - 20}");

            // Follow-up at the own village, then the reward in the own stockpile.
            await Wait(2.0); // both answered
            act.Send(new DebugEventCommand(null, "due"));
            bool attack = await WaitFor(() => !InGame || store.LogOf(mine).Any(e => e.Chain == q.Chain && e.Event == "event.wolf_attack_small"), 10);
            if (!InGame) return;
            var at = store.LogOf(mine).LastOrDefault(e => e.Chain == q.Chain && e.Event == "event.wolf_attack_small");
            var tc = _session.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && VillageRules.TeamOf(b) == mine);
            var tf = tc?.GetFootprint();
            double dist = at == null || tf == null ? -1 : Dist(at.X, at.Z, tf.Value.CenterX, tf.Value.CenterZ);
            bool wolves = await WaitFor(() => !InGame || (at != null && _session.Units.All.Count(u => CombatRules.IsHostile(u) && u.Kind == CombatRules.Wolf && Dist(u.X, u.Z, at.X, at.Z) < 25) >= 2), 8);
            GD.Print(Inv($"[mp] clanevents: follow-up #{at?.Id ?? 0} team {at?.Team ?? 0} {dist:0} m from the own town centre wolves={wolves} ok={attack && at?.Team == mine && dist > 30 && dist < 70 + SpawnSafety.MaxPush && wolves}"));
            int hides0 = village.Count(mine, "item.hide");
            await Wait(1.0);
            if (at != null) act.Send(new DebugSpawnEnemyCommand(CombatRules.Wolf, at.X, at.Z, 0));
            bool reward = await WaitFor(() => !InGame || store.LogOf(mine).Any(e => e.Chain == q.Chain && e.Event == "event.wolf_reward"), 12);
            await WaitFor(() => !InGame || village.Count(mine, "item.hide") >= hides0 + 6, 5);
            if (!InGame) return;
            GD.Print($"[mp] clanevents: reward hides {hides0}->{village.Count(mine, "item.hide")} chain steps {store.LogOf(mine).Count(e => e.Chain == q.Chain)} other clan's wood {otherWood0}->{village.Count(other, "item.wood")} ok={reward && village.Count(mine, "item.hide") == hides0 + 6 && store.LogOf(mine).Count(e => e.Chain == q.Chain) == 3}");
            await Wait(3.0); // the other client finishes too
        }
        finally
        {
            _session.Actions.EventReceived -= OnEvent;
            _clanEventsDone = true;
        }
    }
}
